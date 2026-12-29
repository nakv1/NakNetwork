using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NetScope.Core.Models;

namespace NetScope.Core.Network;

public sealed class DualPingSample
{
    public int Sequence { get; set; }
    public string TimestampLocal { get; set; } = string.Empty;
    public string RouterTarget { get; set; } = string.Empty;
    public string InternetTarget { get; set; } = string.Empty;
    public double? RouterMs { get; set; }
    public double? InternetMs { get; set; }
    public double RouterLossPercent { get; set; }
    public double InternetLossPercent { get; set; }
    public double? RouterAvgMs { get; set; }
    public double? InternetAvgMs { get; set; }
    public double? RouterJitterMs { get; set; }
    public double? InternetJitterMs { get; set; }
    public string Verdict { get; set; } = string.Empty;
    public string VerdictCode { get; set; } = "ok"; // "ok" | "wifi" | "isp" | "both"
}

public sealed class GameServerPingItem
{
    public string Id { get; set; } = string.Empty;
    public string Game { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public string Method { get; set; } = "ICMP";
    public int Sent { get; set; }
    public int Received { get; set; }
    public double LossPercent { get; set; }
    public double? MinMs { get; set; }
    public double? AvgMs { get; set; }
    public double? MaxMs { get; set; }
    public double? JitterMs { get; set; }
}

public sealed class GamePingBenchmarkResult
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public List<GameServerPingItem> Servers { get; set; } = new();
    public string? BestServerLabel { get; set; }
}

/// <summary>
/// 1) Двойной живой график «Роутер vs Интернет» (ловец микрофризов в духе PingPlotter).
/// 2) Честная проверка пинга, джиттера и потерь до популярных игровых и голосовых серверов.
/// </summary>
public sealed class LivePingMonitor
{
    private static readonly byte[] Payload = "NakNetLivePing"u8.ToArray();

    private static readonly (string Id, string Game, string Region, string Host, int TcpPort)[] GamePresets =
    [
        ("cs2-sto", "CS2 / Dota 2", "Stockholm (EU North)", "155.133.252.1", 443),
        ("cs2-fra", "CS2 / Dota 2", "Frankfurt (EU West)", "155.133.226.68", 443),
        ("cs2-waw", "CS2 / Dota 2", "Warsaw (EU East)", "155.133.230.34", 443),
        ("val-fra", "Valorant", "Frankfurt (EU)", "162.249.72.1", 443),
        ("discord", "Discord", "Voice / Gateway", "discord.com", 443),
        ("twitch", "Twitch", "EU Ingest / Web", "twitch.tv", 443),
        ("yandex", "Яндекс / РФ", "Москва (РФ)", "77.88.8.8", 443),
        ("cloudflare", "Cloudflare", "Anycast Edge", "1.1.1.1", 443)
    ];

    public async Task RunDualMonitorAsync(
        string routerIp,
        string internetHost,
        int intervalMs,
        IProgress<DualPingSample> onSample,
        CancellationToken ct)
    {
        string routerTarget = string.IsNullOrWhiteSpace(routerIp) ? DetectGatewayIp() : routerIp.Trim();
        string inetTarget = string.IsNullOrWhiteSpace(internetHost) ? "77.88.8.8" : internetHost.Trim();
        int stepMs = Math.Clamp(intervalMs, 200, 2000);

        var routerHistory = new List<double?>();
        var inetHistory = new List<double?>();
        int seq = 0;

        // Если внешний ICMP перехватывается локальным VPN (<1.5 мс), автоматически переключаем внешний зонд на TCP:443
        bool useTcpForInternet = false;
        double? probe = await PingIcmpOnceAsync(inetTarget, 1000).ConfigureAwait(false);
        if (!probe.HasValue || probe.Value < 1.5)
        {
            double? tcpProbe = await PingTcpOnceAsync(inetTarget, 443, 1200, ct).ConfigureAwait(false);
            if (tcpProbe.HasValue)
                useTcpForInternet = true;
        }

        while (!ct.IsCancellationRequested)
        {
            var tickSw = Stopwatch.StartNew();
            seq++;

            var routerTask = string.IsNullOrWhiteSpace(routerTarget)
                ? Task.FromResult<double?>(null)
                : PingIcmpOnceAsync(routerTarget, 900);

            var inetTask = useTcpForInternet
                ? PingTcpOnceAsync(inetTarget, 443, 1100, ct)
                : PingIcmpOnceAsync(inetTarget, 1100);

            await Task.WhenAll(routerTask, inetTask).ConfigureAwait(false);

            double? rMs = routerTask.Result;
            double? iMs = inetTask.Result;

            routerHistory.Add(rMs);
            inetHistory.Add(iMs);
            if (routerHistory.Count > 120) routerHistory.RemoveAt(0);
            if (inetHistory.Count > 120) inetHistory.RemoveAt(0);

            var rOk = routerHistory.Where(x => x.HasValue).Select(x => x!.Value).ToList();
            var iOk = inetHistory.Where(x => x.HasValue).Select(x => x!.Value).ToList();

            double rLoss = Math.Round((routerHistory.Count - rOk.Count) * 100.0 / routerHistory.Count, 1);
            double iLoss = Math.Round((inetHistory.Count - iOk.Count) * 100.0 / inetHistory.Count, 1);
            double? rAvg = rOk.Count > 0 ? Math.Round(rOk.Average(), 1) : null;
            double? iAvg = iOk.Count > 0 ? Math.Round(iOk.Average(), 1) : null;
            double? rJit = MtrTracer.ComputeJitter(rOk);
            double? iJit = MtrTracer.ComputeJitter(iOk);

            var (code, verdict) = EvaluateDualPingVerdict(rOk, iOk, rLoss, iLoss);

            onSample.Report(new DualPingSample
            {
                Sequence = seq,
                TimestampLocal = DateTime.Now.ToString("HH:mm:ss"),
                RouterTarget = routerTarget,
                InternetTarget = inetTarget,
                RouterMs = rMs,
                InternetMs = iMs,
                RouterLossPercent = rLoss,
                InternetLossPercent = iLoss,
                RouterAvgMs = rAvg,
                InternetAvgMs = iAvg,
                RouterJitterMs = rJit,
                InternetJitterMs = iJit,
                VerdictCode = code,
                Verdict = verdict
            });

            int wait = Math.Max(50, stepMs - (int)tickSw.ElapsedMilliseconds);
            try
            {
                await Task.Delay(wait, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public static (string Code, string Verdict) EvaluateDualPingVerdict(
        IReadOnlyList<double> routerSamples,
        IReadOnlyList<double> internetSamples,
        double routerLossPct,
        double internetLossPct)
    {
        double rAvg = routerSamples.Count > 0 ? routerSamples.Average() : 0;
        double rMax = routerSamples.Count > 0 ? routerSamples.Max() : 0;
        double iAvg = internetSamples.Count > 0 ? internetSamples.Average() : 0;
        double iMax = internetSamples.Count > 0 ? internetSamples.Max() : 0;

        bool routerBad = routerSamples.Count >= 3 && (routerLossPct >= 5 || rMax > Math.Max(25, rAvg * 3.5) || rAvg > 15);
        bool internetBad = internetSamples.Count >= 3 && (internetLossPct >= 5 || (iMax - iAvg) > 45);

        if (routerBad && internetBad)
            return ("wifi", "Прыгают обе линии - источник лагов на участке Wi-Fi / роутер (помехи канала или слабый сигнал).");
        if (routerBad)
            return ("wifi", "Нестабильный пинг до домашнего роутера - проверь Wi-Fi канал, расстояние или адаптер.");
        if (internetBad)
            return ("isp", "До роутера линия ровная, а скачки идут снаружи - причина на стороне провайдера, VPN или внешнего маршрута.");
        return ("ok", "Обе линии ровные - микрофризов и потерь на участке ПК -> Роутер -> Интернет не замечено.");
    }

    public async Task<GamePingBenchmarkResult> RunGameServerPingAsync(int rounds = 4, CancellationToken ct = default)
    {
        int probes = Math.Clamp(rounds, 2, 8);
        var tasks = GamePresets.Select(p => ProbeSingleGameServerAsync(p.Id, p.Game, p.Region, p.Host, p.TcpPort, probes, ct));
        var items = (await Task.WhenAll(tasks).ConfigureAwait(false))
            .OrderBy(i => i.AvgMs ?? double.MaxValue)
            .ToList();

        var best = items.FirstOrDefault(i => i.AvgMs.HasValue && i.LossPercent < 50);
        return new GamePingBenchmarkResult
        {
            TimestampUtc = DateTime.UtcNow,
            Servers = items,
            BestServerLabel = best != null ? $"{best.Game} ({best.Region}) - {best.AvgMs:0.0} мс" : null
        };
    }

    private static async Task<GameServerPingItem> ProbeSingleGameServerAsync(
        string id,
        string game,
        string region,
        string host,
        int tcpPort,
        int rounds,
        CancellationToken ct)
    {
        var rtts = new List<double>();
        string method = "ICMP";

        // Сначала пробуем ICMP; если фильтруется или перехватывается локально VPN (<1.5 мс), идём через TCP:443
        double? firstIcmp = await PingIcmpOnceAsync(host, 1200).ConfigureAwait(false);
        bool useTcp = !firstIcmp.HasValue || firstIcmp.Value < 1.5;

        if (!useTcp && firstIcmp.HasValue)
        {
            rtts.Add(firstIcmp.Value);
            for (int i = 1; i < rounds; i++)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(110, ct).ConfigureAwait(false);
                var ms = await PingIcmpOnceAsync(host, 1200).ConfigureAwait(false);
                if (ms.HasValue) rtts.Add(ms.Value);
            }
        }
        else
        {
            method = "TCP:443";
            for (int i = 0; i < rounds; i++)
            {
                ct.ThrowIfCancellationRequested();
                var ms = await PingTcpOnceAsync(host, tcpPort, 1500, ct).ConfigureAwait(false);
                if (ms.HasValue) rtts.Add(ms.Value);
                if (i + 1 < rounds) await Task.Delay(110, ct).ConfigureAwait(false);
            }

            // Если TCP:443 закрыт на чисто игровом UDP IP (например CS2 relay), а ICMP всё же был <1.5 мс - честно вернём ICMP
            if (rtts.Count == 0 && firstIcmp.HasValue)
            {
                method = "ICMP (через VPN)";
                rtts.Add(firstIcmp.Value);
            }
        }

        double loss = Math.Round((rounds - rtts.Count) * 100.0 / rounds, 0);
        return new GameServerPingItem
        {
            Id = id,
            Game = game,
            Region = region,
            Host = host,
            Method = method,
            Sent = rounds,
            Received = rtts.Count,
            LossPercent = Math.Max(0, loss),
            MinMs = rtts.Count > 0 ? Math.Round(rtts.Min(), 1) : null,
            AvgMs = rtts.Count > 0 ? Math.Round(rtts.Average(), 1) : null,
            MaxMs = rtts.Count > 0 ? Math.Round(rtts.Max(), 1) : null,
            JitterMs = MtrTracer.ComputeJitter(rtts)
        };
    }

    private static async Task<double?> PingIcmpOnceAsync(string host, int timeoutMs)
    {
        using var ping = new Ping();
        try
        {
            var sw = Stopwatch.StartNew();
            var reply = await ping.SendPingAsync(host, timeoutMs, Payload).ConfigureAwait(false);
            sw.Stop();
            if (reply.Status == IPStatus.Success)
                return reply.RoundtripTime > 0 ? reply.RoundtripTime : Math.Round(sw.Elapsed.TotalMilliseconds, 1);
        }
        catch
        {
            // ignore
        }
        return null;
    }

    private static async Task<double?> PingTcpOnceAsync(string host, int port, int timeoutMs, CancellationToken ct)
    {
        using var tcp = new TcpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        try
        {
            var sw = Stopwatch.StartNew();
            await tcp.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
            sw.Stop();
            return Math.Round(sw.Elapsed.TotalMilliseconds, 1);
        }
        catch
        {
            return null;
        }
    }

    private static string DetectGatewayIp()
    {
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            var gw = ni.GetIPProperties().GatewayAddresses
                .FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any));
            if (gw != null)
                return gw.Address.ToString();
        }
        return string.Empty;
    }
}
