using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using NetScope.Core.Models;

namespace NetScope.Core.Network;

/// <summary>
/// Честный встроенный тест скорости (Download + Upload + Ping + Jitter).
/// Без выдуманных цифр: при недоступности сервера загрузки/отдачи честно сообщает об этом.
/// </summary>
public sealed class SpeedTester
{
    private const string ProbeUrl = "https://www.cloudflare.com/cdn-cgi/trace";
    private const string UploadUrl = "https://speed.cloudflare.com/__up";
    private static readonly string[] DownloadUrls =
    [
        "https://speed.cloudflare.com/__down?bytes=25000000",
        "https://fsn1-speed.hetzner.com/100MB.bin",
        "https://nbg1-speed.hetzner.com/100MB.bin"
    ];

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(5),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    public async Task<SpeedTestResult> RunAsync(
        int downloadSeconds = 5,
        int uploadSeconds = 4,
        CancellationToken ct = default)
    {
        var result = new SpeedTestResult { TimestampUtc = DateTime.UtcNow };

        // 1. Замер пинга и джиттера (автообход локального перехвата ICMP в VPN/TUN)
        var (pingMs, jitterMs, probeMethod) = await MeasureLatencyAsync(ct).ConfigureAwait(false);
        result.PingMs = pingMs;
        result.JitterMs = jitterMs;
        result.ProbeMethod = probeMethod;

        // 2. Замер Download (3 параллельных потока)
        var (dlMbps, dlBytes) = await MeasureDownloadAsync(Math.Clamp(downloadSeconds, 3, 12), 3, ct).ConfigureAwait(false);
        result.DownloadBytes = dlBytes;
        result.DownloadMbps = dlBytes >= 64_000 ? dlMbps : null;

        // 3. Замер Upload (2 параллельных потока POST на Cloudflare __up)
        var (ulMbps, ulBytes) = await MeasureUploadAsync(Math.Clamp(uploadSeconds, 2, 10), 2, ct).ConfigureAwait(false);
        result.UploadBytes = ulBytes;
        result.UploadMbps = ulBytes >= 64_000 ? ulMbps : null;

        if (!result.DownloadMbps.HasValue && !result.UploadMbps.HasValue)
        {
            result.ErrorMessage = "Не удалось подключиться к тестовым серверам скорости (проверь интернет или VPN).";
            return result;
        }

        string dlText = result.DownloadMbps.HasValue ? $"{result.DownloadMbps:0.0} Мбит/с" : "не измерено";
        string ulText = result.UploadMbps.HasValue ? $"{result.UploadMbps:0.0} Мбит/с" : "не измерено";
        string pingText = result.PingMs.HasValue ? $"{result.PingMs:0.0} мс" : "-";
        result.Verdict = $"Приём: {dlText}, отдача: {ulText}, пинг: {pingText} ({result.ProbeMethod}).";
        return result;
    }

    private static async Task<(double? PingMs, double? JitterMs, string Method)> MeasureLatencyAsync(CancellationToken ct)
    {
        var rtts = new List<double>();
        for (int i = 0; i < 6; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var ping = new Ping();
            try
            {
                var sw = Stopwatch.StartNew();
                var reply = await ping.SendPingAsync("1.1.1.1", 1200).ConfigureAwait(false);
                sw.Stop();
                if (reply.Status == IPStatus.Success)
                    rtts.Add(reply.RoundtripTime > 0 ? reply.RoundtripTime : Math.Round(sw.Elapsed.TotalMilliseconds, 1));
            }
            catch
            {
                // Пропуск одного пакета
            }
            if (i < 5) await Task.Delay(100, ct).ConfigureAwait(false);
        }

        if (rtts.Count >= 2 && rtts.Min() >= 1.5)
        {
            return (Math.Round(rtts.Average(), 1), MtrTracer.ComputeJitter(rtts) ?? 0, "ICMP");
        }

        // Если внешний IP ответил < 1.5 мс (VPN/TUN перехват) или ICMP закрыт - меряем HTTP RTT
        var httpRtts = new List<double>();
        // Прогрев TLS
        _ = await SingleHttpLatencyAsync(ct).ConfigureAwait(false);
        for (int i = 0; i < 5; i++)
        {
            ct.ThrowIfCancellationRequested();
            var ms = await SingleHttpLatencyAsync(ct).ConfigureAwait(false);
            if (ms.HasValue) httpRtts.Add(ms.Value);
            if (i < 4) await Task.Delay(100, ct).ConfigureAwait(false);
        }

        if (httpRtts.Count > 0)
            return (Math.Round(httpRtts.Average(), 1), MtrTracer.ComputeJitter(httpRtts) ?? 0, "HTTP (через VPN/обход ICMP)");

        return (null, null, "Нет ответа");
    }

    private static async Task<double?> SingleHttpLatencyAsync(CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, ProbeUrl);
            req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) NakNetwork/0.5");
            var sw = Stopwatch.StartNew();
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            sw.Stop();
            if (resp.IsSuccessStatusCode)
                return Math.Round(sw.Elapsed.TotalMilliseconds, 1);
        }
        catch
        {
            // ignore
        }
        return null;
    }

    private static async Task<(double Mbps, long Bytes)> MeasureDownloadAsync(int seconds, int streams, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));

        long totalBytes = 0;
        var sw = Stopwatch.StartNew();

        var tasks = Enumerable.Range(0, streams).Select(async idx =>
        {
            byte[] buf = new byte[65536];
            int attempt = 0;
            while (!cts.IsCancellationRequested && attempt < DownloadUrls.Length * 2)
            {
                string url = DownloadUrls[(idx + attempt) % DownloadUrls.Length];
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) NakNetwork/0.5");
                    using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        attempt++;
                        continue;
                    }

                    await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
                    while (!cts.IsCancellationRequested)
                    {
                        int n = await stream.ReadAsync(buf, cts.Token).ConfigureAwait(false);
                        if (n <= 0) break;
                        Interlocked.Add(ref totalBytes, n);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    attempt++;
                }
            }
        });

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Обычное завершение по таймеру
        }

        sw.Stop();
        double sec = Math.Max(0.4, sw.Elapsed.TotalSeconds);
        double mbps = Math.Round((totalBytes * 8.0) / (sec * 1_000_000.0), 1);
        return (mbps, totalBytes);
    }

    private static async Task<(double Mbps, long Bytes)> MeasureUploadAsync(int seconds, int streams, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));

        // Один общий буфер 1 МБ случайных байт (не сжимается)
        byte[] chunk = new byte[1024 * 1024];
        Random.Shared.NextBytes(chunk);

        long totalBytes = 0;
        var sw = Stopwatch.StartNew();

        var tasks = Enumerable.Range(0, streams).Select(async _ =>
        {
            int failures = 0;
            while (!cts.IsCancellationRequested && failures < 3)
            {
                try
                {
                    using var content = new ByteArrayContent(chunk);
                    using var req = new HttpRequestMessage(HttpMethod.Post, UploadUrl) { Content = content };
                    req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) NakNetwork/0.5");
                    using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode || resp.StatusCode == HttpStatusCode.NoContent)
                    {
                        Interlocked.Add(ref totalBytes, chunk.Length);
                    }
                    else
                    {
                        failures++;
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    failures++;
                }
            }
        });

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Штатное завершение по таймеру
        }

        sw.Stop();
        double sec = Math.Max(0.4, sw.Elapsed.TotalSeconds);
        double mbps = Math.Round((totalBytes * 8.0) / (sec * 1_000_000.0), 1);
        return (mbps, totalBytes);
    }
}
