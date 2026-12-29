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
    private static readonly string[] LatencyProbeUrls =
    [
        "https://ya.ru/generate_204",
        "https://www.msftconnecttest.com/connecttest.txt",
        "https://connectivitycheck.gstatic.com/generate_204",
        "https://www.cloudflare.com/cdn-cgi/trace"
    ];

    private static readonly (string Label, string Url, int ChunkBytes)[] UploadTargets =
    [
        ("Cloudflare", "https://speed.cloudflare.com/__up", 1024 * 1024),
        ("HTTPBin", "https://httpbin.org/post", 256 * 1024),
        ("Postman Echo", "https://postman-echo.com/post", 256 * 1024)
    ];

    private static readonly (string Label, string Url)[] DownloadTargets =
    [
        ("Hetzner Helsinki", "https://hel1-speed.hetzner.com/100MB.bin"),
        ("Hetzner Falkenstein", "https://fsn1-speed.hetzner.com/100MB.bin"),
        ("Cloudflare Edge", "https://speed.cloudflare.com/__down?bytes=25000000"),
        ("Hetzner Nuremberg", "https://nbg1-speed.hetzner.com/100MB.bin")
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

        // 2. Замер Download (3 параллельных потока, с автообходом недоступных серверов)
        var (dlMbps, dlBytes, dlServer) = await MeasureDownloadAsync(Math.Clamp(downloadSeconds, 3, 12), 3, ct).ConfigureAwait(false);
        result.DownloadBytes = dlBytes;
        result.DownloadMbps = dlBytes >= 64_000 ? dlMbps : null;
        if (!string.IsNullOrEmpty(dlServer))
            result.ServerLabel = dlServer;

        // 3. Замер Upload (2 параллельных потока с запасными узлами)
        var (ulMbps, ulBytes) = await MeasureUploadAsync(Math.Clamp(uploadSeconds, 2, 10), 2, ct).ConfigureAwait(false);
        result.UploadBytes = ulBytes;
        result.UploadMbps = ulBytes >= 64_000 ? ulMbps : null;

        if (!result.DownloadMbps.HasValue && !result.UploadMbps.HasValue)
        {
            result.ErrorMessage = "Не удалось подключиться к тестовым серверам скорости (проверь интернет или VPN).";
            return result;
        }

        string dlText = result.DownloadMbps.HasValue ? $"{result.DownloadMbps:0.0} Мбит/с" : "не измерено";
        string ulText = result.UploadMbps.HasValue ? $"{result.UploadMbps:0.0} Мбит/с" : "сервер отдачи недоступен";
        string pingText = result.PingMs.HasValue ? $"{result.PingMs:0.0} мс" : "-";
        result.Verdict = $"Приём: {dlText}, отдача: {ulText}, пинг: {pingText} ({result.ProbeMethod}).";
        return result;
    }

    private static async Task<(double? PingMs, double? JitterMs, string Method)> MeasureLatencyAsync(CancellationToken ct)
    {
        var rtts = new List<double>();
        string[] icmpTargets = ["77.88.8.8", "1.1.1.1"];
        foreach (string icmpHost in icmpTargets)
        {
            rtts.Clear();
            for (int i = 0; i < 5; i++)
            {
                ct.ThrowIfCancellationRequested();
                using var ping = new Ping();
                try
                {
                    var sw = Stopwatch.StartNew();
                    var reply = await ping.SendPingAsync(icmpHost, 1200).ConfigureAwait(false);
                    sw.Stop();
                    if (reply.Status == IPStatus.Success)
                        rtts.Add(reply.RoundtripTime > 0 ? reply.RoundtripTime : Math.Round(sw.Elapsed.TotalMilliseconds, 1));
                }
                catch
                {
                    // Пропуск одного пакета
                }
                if (i < 4) await Task.Delay(90, ct).ConfigureAwait(false);
            }

            if (rtts.Count >= 2)
                break;
        }

        if (rtts.Count >= 2 && rtts.Min() >= 1.5)
        {
            return (Math.Round(rtts.Average(), 1), MtrTracer.ComputeJitter(rtts) ?? 0, "ICMP");
        }

        // Если внешний IP ответил < 1.5 мс (VPN/TUN перехват) или ICMP закрыт - меряем HTTP RTT по первому доступному узлу
        string? workingUrl = null;
        foreach (string url in LatencyProbeUrls)
        {
            var probe = await SingleHttpLatencyAsync(url, ct).ConfigureAwait(false);
            if (probe.HasValue)
            {
                workingUrl = url;
                break;
            }
        }

        if (workingUrl != null)
        {
            var httpRtts = new List<double>();
            for (int i = 0; i < 5; i++)
            {
                ct.ThrowIfCancellationRequested();
                var ms = await SingleHttpLatencyAsync(workingUrl, ct).ConfigureAwait(false);
                if (ms.HasValue) httpRtts.Add(ms.Value);
                if (i < 4) await Task.Delay(100, ct).ConfigureAwait(false);
            }

            if (httpRtts.Count > 0)
                return (Math.Round(httpRtts.Average(), 1), MtrTracer.ComputeJitter(httpRtts) ?? 0, "HTTP (обход ICMP/VPN)");
        }

        return (null, null, "Нет ответа");
    }

    private static async Task<double?> SingleHttpLatencyAsync(string url, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) NakNetwork/1.0");
            var sw = Stopwatch.StartNew();
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            sw.Stop();
            if (resp.IsSuccessStatusCode || resp.StatusCode == HttpStatusCode.NoContent)
                return Math.Round(sw.Elapsed.TotalMilliseconds, 1);
        }
        catch
        {
            // ignore
        }
        return null;
    }

    private static async Task<(double Mbps, long Bytes, string ServerLabel)> MeasureDownloadAsync(int seconds, int streams, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));

        long totalBytes = 0;
        string? activeServer = null;
        var sw = Stopwatch.StartNew();

        var tasks = Enumerable.Range(0, streams).Select(async idx =>
        {
            byte[] buf = new byte[65536];
            int attempt = 0;
            while (!cts.IsCancellationRequested && attempt < DownloadTargets.Length * 2)
            {
                var target = DownloadTargets[(idx + attempt) % DownloadTargets.Length];
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, target.Url);
                    req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) NakNetwork/1.0");
                    using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        attempt++;
                        continue;
                    }

                    Interlocked.CompareExchange(ref activeServer, target.Label, null);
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
        return (mbps, totalBytes, activeServer ?? "Авто");
    }

    private static async Task<(double Mbps, long Bytes)> MeasureUploadAsync(int seconds, int streams, CancellationToken ct)
    {
        // Находим первый доступный узел отдачи (Cloudflare -> HTTPBin -> Postman Echo)
        (string Label, string Url, int ChunkBytes)? chosen = null;
        byte[] probeChunk = new byte[32 * 1024];
        Random.Shared.NextBytes(probeChunk);

        foreach (var target in UploadTargets)
        {
            try
            {
                using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                probeCts.CancelAfter(TimeSpan.FromSeconds(3));
                using var content = new ByteArrayContent(probeChunk);
                using var req = new HttpRequestMessage(HttpMethod.Post, target.Url) { Content = content };
                req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) NakNetwork/1.0");
                using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, probeCts.Token).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode || resp.StatusCode == HttpStatusCode.NoContent)
                {
                    chosen = target;
                    break;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Пробуем следующий запасной узел отдачи
            }
        }

        if (chosen == null)
            return (0, 0);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));

        byte[] chunk = new byte[chosen.Value.ChunkBytes];
        Random.Shared.NextBytes(chunk);
        string uploadUrl = chosen.Value.Url;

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
                    using var req = new HttpRequestMessage(HttpMethod.Post, uploadUrl) { Content = content };
                    req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) NakNetwork/1.0");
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
