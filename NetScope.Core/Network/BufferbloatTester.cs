using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using NetScope.Core.Models;

namespace NetScope.Core.Network;

/// <summary>
/// Тест просадки пинга под нагрузкой (Bufferbloat):
/// сравнивает задержку в покое и во время параллельной загрузки тестовых потоков.
/// Автоматически определяет локальный перехват ICMP (например, Wintun/VPN) и переключается
/// на реальный HTTP-зонд задержки, чтобы не показывать ложные 0 мс.
/// </summary>
public sealed class BufferbloatTester
{
    private static readonly string[] HttpProbeUrls =
    [
        "https://ya.ru/generate_204",
        "https://www.msftconnecttest.com/connecttest.txt",
        "https://connectivitycheck.gstatic.com/generate_204",
        "https://www.cloudflare.com/cdn-cgi/trace"
    ];

    private static readonly HttpClient DownloadHttp = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(4),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    private static readonly HttpClient ProbeHttp = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(3),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    })
    {
        Timeout = TimeSpan.FromSeconds(4)
    };

    public async Task<BufferbloatResult> RunAsync(
        BufferbloatOptions? options = null,
        CancellationToken ct = default)
    {
        options ??= new BufferbloatOptions();
        string target = string.IsNullOrWhiteSpace(options.PingTarget) ? "1.1.1.1" : options.PingTarget.Trim();
        int idleSamples = Math.Clamp(options.IdleSamples, 4, 20);
        int loadSeconds = Math.Clamp(options.LoadDurationSeconds, 3, 15);
        int streams = Math.Clamp(options.ParallelStreams, 1, 6);

        var result = new BufferbloatResult
        {
            TimestampUtc = DateTime.UtcNow,
            PingTarget = target,
            ProbeMethod = "ICMP"
        };

        // 1. Замер пинга в покое (ICMP). Если внешний IP отвечает < 1.5 мс - это локальный перехват TUN/VPN.
        bool useHttpProbe = false;
        string? activeHttpProbeUrl = null;
        var idleRtts = await MeasureIcmpPingsAsync(target, idleSamples, intervalMs: 150, ct).ConfigureAwait(false);
        bool externalTarget = !IsPrivateOrLoopbackTarget(target);

        if (idleRtts.Count < 2 || (externalTarget && idleRtts.Min() < 1.5))
        {
            useHttpProbe = true;
            result.ProbeMethod = "HTTP (обход локального перехвата ICMP)";
            var (probeUrl, httpIdle) = await MeasureHttpProbesAsync(Math.Min(idleSamples, 6), intervalMs: 150, ct).ConfigureAwait(false);
            activeHttpProbeUrl = probeUrl;
            idleRtts = httpIdle;
        }

        if (idleRtts.Count < 2)
        {
            result.ErrorMessage = $"Не удалось измерить базовую задержку до {target} (ни ICMP, ни HTTP-зонд не ответили).";
            return result;
        }

        result.IdlePingAvgMs = Math.Round(idleRtts.Average(), 1);
        result.IdlePingMinMs = Math.Round(idleRtts.Min(), 1);
        result.IdlePingMaxMs = Math.Round(idleRtts.Max(), 1);
        result.IdleJitterMs = MtrTracer.ComputeJitter(idleRtts) ?? 0;

        // 2. Создаём контролируемую нагрузку на скачивание и параллельно меряем задержку
        using var loadCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        loadCts.CancelAfter(TimeSpan.FromSeconds(loadSeconds));

        long totalBytesDownloaded = 0;
        var sw = Stopwatch.StartNew();

        var downloadTasks = Enumerable.Range(0, streams)
            .Select(streamIdx => RunDownloadWorkerAsync(
                options.DownloadTestUrls,
                streamIdx,
                bytes => Interlocked.Add(ref totalBytesDownloaded, bytes),
                loadCts.Token))
            .ToArray();

        // Даём потокам 600 мс на разгон TCP-окна
        try
        {
            await Task.Delay(600, loadCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Короткий интервал
        }

        var loadedRtts = new List<double>();
        while (!loadCts.IsCancellationRequested)
        {
            double? rtt = useHttpProbe && activeHttpProbeUrl != null
                ? await SingleHttpProbeAsync(activeHttpProbeUrl, loadCts.Token).ConfigureAwait(false)
                : await SingleIcmpPingAsync(target, 1500).ConfigureAwait(false);

            if (rtt.HasValue)
                loadedRtts.Add(rtt.Value);

            try
            {
                await Task.Delay(150, loadCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                break;
            }
        }

        try
        {
            await Task.WhenAll(downloadTasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Штатное завершение нагрузки по таймеру
        }

        sw.Stop();
        double elapsedSec = Math.Max(0.5, sw.Elapsed.TotalSeconds);
        double dlMbps = Math.Round((totalBytesDownloaded * 8.0) / (elapsedSec * 1_000_000.0), 1);
        result.EstimatedDownloadMbps = dlMbps;

        if (totalBytesDownloaded < 64_000)
        {
            result.ErrorMessage = "Не удалось создать нагрузку на канал (тестовые серверы недоступны или заблокированы).";
            result.Grade = "-";
            return result;
        }

        if (loadedRtts.Count < 2)
        {
            result.ErrorMessage = $"Под нагрузкой перестали проходить контрольные запросы до {target} (сильная перегрузка канала или блокировка).";
            result.Grade = "F";
            result.Verdict = "Под нагрузкой контрольные пакеты полностью терялись.";
            return result;
        }

        result.LoadedPingAvgMs = Math.Round(loadedRtts.Average(), 1);
        result.LoadedPingMaxMs = Math.Round(loadedRtts.Max(), 1);
        result.LoadedJitterMs = MtrTracer.ComputeJitter(loadedRtts) ?? 0;

        double increase = Math.Max(0, Math.Round(result.LoadedPingAvgMs.Value - result.IdlePingAvgMs.Value, 1));
        double peakIncrease = Math.Max(0, Math.Round(result.LoadedPingMaxMs.Value - result.IdlePingAvgMs.Value, 1));

        result.LatencyIncreaseMs = increase;
        result.PeakIncreaseMs = peakIncrease;

        var (grade, verdict) = GradeLatencyIncrease(increase);
        result.Grade = grade;
        string lowLoadNote = dlMbps < 5.0
            ? " Внимание: нагрузка получилась небольшой (~" + dlMbps + " Мбит/с, возможно влияет VPN) - при более высокой скорости просадка может быть сильнее."
            : string.Empty;

        result.Verdict = $"{verdict} (в покое {result.IdlePingAvgMs} мс -> под нагрузкой {result.LoadedPingAvgMs} мс, +{increase} мс при ~{dlMbps} Мбит/с).{lowLoadNote}";
        return result;
    }

    public static (string Grade, string Verdict) GradeLatencyIncrease(double increaseMs) => increaseMs switch
    {
        < 5 => ("A+", "Отлично - буферблоата почти нет, сеть держит нагрузку без роста задержки"),
        < 30 => ("A", "Хорошо - небольшой рост пинга под нагрузкой, игры и звонки работают стабильно"),
        < 60 => ("B", "Нормально - под полной загрузкой канала задержка заметно подрастает"),
        < 200 => ("C", "Заметный bufferbloat - при скачивании файлов возможны лаги в звонках и играх"),
        < 400 => ("D", "Сильный bufferbloat - роутер копит длинную очередь пакетов, поможет настройка QoS / SQM"),
        _ => ("F", "Критический bufferbloat - канал «захлёбывается» под нагрузкой, требуется настройка QoS на роутере")
    };

    private static bool IsPrivateOrLoopbackTarget(string target)
    {
        if (!IPAddress.TryParse(target, out var ip))
            return false;
        if (IPAddress.IsLoopback(ip))
            return true;
        byte[] b = ip.GetAddressBytes();
        if (b.Length != 4)
            return false;
        return b[0] == 10
            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168);
    }

    private static async Task<List<double>> MeasureIcmpPingsAsync(
        string target,
        int count,
        int intervalMs,
        CancellationToken ct)
    {
        var rtts = new List<double>(count);
        for (int i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var rtt = await SingleIcmpPingAsync(target, 1200).ConfigureAwait(false);
            if (rtt.HasValue)
                rtts.Add(rtt.Value);

            if (i + 1 < count)
                await Task.Delay(intervalMs, ct).ConfigureAwait(false);
        }
        return rtts;
    }

    private static async Task<double?> SingleIcmpPingAsync(string target, int timeoutMs)
    {
        using var ping = new Ping();
        try
        {
            var sw = Stopwatch.StartNew();
            var reply = await ping.SendPingAsync(target, timeoutMs).ConfigureAwait(false);
            sw.Stop();
            if (reply.Status == IPStatus.Success)
                return reply.RoundtripTime > 0 ? reply.RoundtripTime : Math.Round(sw.Elapsed.TotalMilliseconds, 1);
        }
        catch
        {
            // Одиночный пропуск не валит тест
        }
        return null;
    }

    private static async Task<(string? WorkingUrl, List<double> Rtts)> MeasureHttpProbesAsync(int count, int intervalMs, CancellationToken ct)
    {
        // Находим первый доступный HTTPS-узел (Яндекс -> Microsoft NCSI -> Google -> Cloudflare) и прогреваем TLS
        string? workingUrl = null;
        foreach (string url in HttpProbeUrls)
        {
            var warmup = await SingleHttpProbeAsync(url, ct).ConfigureAwait(false);
            if (warmup.HasValue)
            {
                workingUrl = url;
                break;
            }
        }

        var rtts = new List<double>(count);
        if (workingUrl == null)
            return (null, rtts);

        for (int i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var rtt = await SingleHttpProbeAsync(workingUrl, ct).ConfigureAwait(false);
            if (rtt.HasValue)
                rtts.Add(rtt.Value);

            if (i + 1 < count)
                await Task.Delay(intervalMs, ct).ConfigureAwait(false);
        }
        return (workingUrl, rtts);
    }

    private static async Task<double?> SingleHttpProbeAsync(string url, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("Mozilla/5.0 NakNetwork/1.1");
            var sw = Stopwatch.StartNew();
            using var resp = await ProbeHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            sw.Stop();
            if (resp.IsSuccessStatusCode || resp.StatusCode == HttpStatusCode.NoContent)
                return Math.Round(sw.Elapsed.TotalMilliseconds, 1);
        }
        catch
        {
            // Пропуск одного HTTP-зонда
        }
        return null;
    }

    private static async Task RunDownloadWorkerAsync(
        List<string> urls,
        int startIndex,
        Action<long> onBytesRead,
        CancellationToken ct)
    {
        byte[] buffer = new byte[65536];
        int urlIdx = startIndex;
        int attempts = 0;

        while (!ct.IsCancellationRequested && urls.Count > 0 && attempts < urls.Count * 2)
        {
            string url = urls[urlIdx % urls.Count];
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) NetScope/0.2");
                using var resp = await DownloadHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

                if (!resp.IsSuccessStatusCode)
                {
                    urlIdx++;
                    attempts++;
                    continue;
                }

                await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                while (!ct.IsCancellationRequested)
                {
                    int read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
                    if (read <= 0)
                        break;
                    onBytesRead(read);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                urlIdx++;
                attempts++;
            }
        }
    }
}
