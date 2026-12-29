using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NetScope.Core.Models;

namespace NetScope.Core.Network;

/// <summary>
/// Живой MTR (My Traceroute): трассировка узлов + статистика задержки, джиттера и потерь
/// с умным различением реальных потерь и ICMP rate-limiting на транзитных роутерах.
/// </summary>
public sealed class MtrTracer
{
    private static readonly byte[] ProbePayload = "NetScopeMtrProbe0123456789ABCDEF"u8.ToArray();

    public async Task<MtrResult> RunAsync(
        MtrOptions options,
        IProgress<MtrResult>? progress = null,
        CancellationToken ct = default)
    {
        int maxHops = Math.Clamp(options.MaxHops, 1, 30);
        int rounds = Math.Clamp(options.Rounds, 1, 50);
        int timeoutMs = Math.Clamp(options.TimeoutMs, 300, 5000);

        var result = new MtrResult
        {
            TimestampUtc = DateTime.UtcNow,
            TargetHost = options.TargetHost.Trim(),
            TotalRounds = rounds
        };

        if (string.IsNullOrWhiteSpace(result.TargetHost))
        {
            result.ErrorMessage = "Не указан целевой адрес для MTR.";
            return result;
        }

        IPAddress? targetIp = await ResolveTargetIpv4OrAnyAsync(result.TargetHost, ct).ConfigureAwait(false);
        if (targetIp == null)
        {
            result.ErrorMessage = $"Не удалось разрешить адрес «{result.TargetHost}».";
            return result;
        }

        result.ResolvedIp = targetIp.ToString();

        // Раунд 1: параллельное обнаружение всех хопов TTL 1..maxHops
        var hopAccumulators = new Dictionary<int, HopAccumulator>();
        for (int ttl = 1; ttl <= maxHops; ttl++)
            hopAccumulators[ttl] = new HopAccumulator(ttl);

        var round1Probes = await ProbeTtlRangeAsync(targetIp, 1, maxHops, timeoutMs, ct).ConfigureAwait(false);
        int destinationHop = -1;
        int lastRespondingHop = 0;

        foreach (var probe in round1Probes)
        {
            hopAccumulators[probe.Ttl].Record(probe);
            if (probe.Responded)
            {
                lastRespondingHop = Math.Max(lastRespondingHop, probe.Ttl);
                if (probe.ReachedDestination && (destinationHop < 0 || probe.Ttl < destinationHop))
                    destinationHop = probe.Ttl;
            }
        }

        int effectiveMaxHop;
        if (destinationHop > 0)
        {
            effectiveMaxHop = destinationHop;
            result.ReachedDestination = true;
        }
        else if (lastRespondingHop > 0)
        {
            effectiveMaxHop = Math.Min(maxHops, lastRespondingHop + 2);
            result.ReachedDestination = false;
        }
        else
        {
            effectiveMaxHop = Math.Min(maxHops, 6);
            result.ReachedDestination = false;
        }

        result.RoundsCompleted = 1;
        UpdateResultHops(result, hopAccumulators, effectiveMaxHop, targetIp);
        progress?.Report(CloneSnapshot(result));

        // Остальные раунды: опрашиваем 1..effectiveMaxHop параллельно
        for (int round = 2; round <= rounds; round++)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(150, ct).ConfigureAwait(false);

            var probes = await ProbeTtlRangeAsync(targetIp, 1, effectiveMaxHop, timeoutMs, ct).ConfigureAwait(false);
            foreach (var probe in probes)
            {
                hopAccumulators[probe.Ttl].Record(probe);
                if (probe.ReachedDestination)
                {
                    result.ReachedDestination = true;
                    if (probe.Ttl < effectiveMaxHop)
                        effectiveMaxHop = probe.Ttl;
                }
            }

            result.RoundsCompleted = round;
            UpdateResultHops(result, hopAccumulators, effectiveMaxHop, targetIp);
            progress?.Report(CloneSnapshot(result));
        }

        // Параллельный reverse DNS для уникальных IP (с коротким таймаутом)
        if (options.ResolveHostnames)
        {
            await ResolveHopHostnamesAsync(result.Hops, ct).ConfigureAwait(false);
        }

        result.Verdict = EvaluateVerdict(result.Hops, result.ReachedDestination);
        return result;
    }

    public static double? ComputeJitter(IReadOnlyList<double> rtts)
    {
        if (rtts.Count < 2)
            return null;

        double diffSum = 0;
        for (int i = 1; i < rtts.Count; i++)
        {
            diffSum += Math.Abs(rtts[i] - rtts[i - 1]);
        }

        return Math.Round(diffSum / (rtts.Count - 1), 1);
    }

    public static string EvaluateVerdict(IReadOnlyList<MtrHopStat> hops, bool reachedDestination)
    {
        if (hops.Count == 0)
            return "Не удалось получить ответы ни от одного узла маршрута.";

        var firstHop = hops.FirstOrDefault(h => h.Hop == 1);
        var lastHop = hops.LastOrDefault(h => h.IsDestination) ?? hops.Last();

        if (!reachedDestination)
        {
            if (firstHop != null && firstHop.LossPercent >= 50)
                return $"Нет стабильного ответа даже от первого узла (шлюз/роутер, потери {firstHop.LossPercent}%) - проверь Wi-Fi, кабель или роутер.";

            return "Конечный узел не ответил на ICMP (возможно, закрыт фаерволом или маршрут оборвался у провайдера).";
        }

        double destLoss = lastHop.LossPercent;
        double destAvg = lastHop.AvgMs ?? 0;

        if (destLoss == 0)
        {
            if (hops.Count == 1 && !IsPrivateOrLoopbackIp(lastHop.IpAddress) && (lastHop.MinMs ?? 99) < 2.0)
            {
                return $"Конечный узел ({lastHop.IpAddress}) ответил уже на 1-м шаге ({lastHop.MinMs} мс) - активный VPN/TUN-адаптер перехватывает ICMP локально, поэтому промежуточные узлы провайдера скрыты. Для реальной трассировки временно отключи VPN.";
            }

            bool intermediateLoss = hops.Any(h => !h.IsDestination && h.LossPercent >= 20 && !h.IsTimeoutOnly);
            string rateLimitNote = intermediateLoss
                ? " Потери на промежуточных узлах при 0% на конечном узле - это нормальное ограничение ICMP-ответов на маршрутизаторах провайдера."
                : string.Empty;

            if (firstHop is { AvgMs: > 25 })
                return $"Потерь до цели нет (средний пинг {destAvg} мс), но уже на первом узле задержка {firstHop.AvgMs} мс - узкое место в Wi-Fi или локальном роутере.{rateLimitNote}";

            return $"Маршрут стабильный: потерь до конечного узла нет, средний пинг {destAvg} мс (джиттер {lastHop.JitterMs ?? 0} мс).{rateLimitNote}";
        }

        // Есть реальные потери на конечном узле - ищем первый узел, с которого потери не прекращаются
        var lossOrigin = hops.FirstOrDefault(h => h.LossPercent >= 5);
        if (lossOrigin != null && lossOrigin.Hop == 1)
            return $"Потери ({lossOrigin.LossPercent}%) начинаются прямо на первом узле ({lossOrigin.IpAddress}) - проблема в Wi-Fi, кабеле или роутере.";

        if (lossOrigin != null && !lossOrigin.IsDestination)
            return $"Реальные потери ({destLoss}% на цели) начинаются с узла #{lossOrigin.Hop} ({lossOrigin.IpAddress}) - вероятно, проблема на магистрали провайдера или VPN.";

        return $"Потери пакетов ({destLoss}%) наблюдаются на конечном узле ({lastHop.IpAddress}), средний пинг {destAvg} мс.";
    }

    private static bool IsPrivateOrLoopbackIp(string ipStr)
    {
        if (!IPAddress.TryParse(ipStr, out var ip))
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

    private static async Task<IPAddress?> ResolveTargetIpv4OrAnyAsync(string host, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var parsed))
            return parsed;

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
            return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                ?? addresses.FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private static async Task<ProbeSample[]> ProbeTtlRangeAsync(
        IPAddress targetIp,
        int startTtl,
        int endTtl,
        int timeoutMs,
        CancellationToken ct)
    {
        var tasks = new List<Task<ProbeSample>>(endTtl - startTtl + 1);
        for (int ttl = startTtl; ttl <= endTtl; ttl++)
        {
            int capturedTtl = ttl;
            tasks.Add(SendSingleTtlProbeAsync(targetIp, capturedTtl, timeoutMs, ct));
        }

        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private static async Task<ProbeSample> SendSingleTtlProbeAsync(
        IPAddress targetIp,
        int ttl,
        int timeoutMs,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var ping = new Ping();
        var options = new PingOptions(ttl, dontFragment: true);
        var sw = Stopwatch.StartNew();
        try
        {
            var reply = await ping.SendPingAsync(targetIp, timeoutMs, ProbePayload, options).ConfigureAwait(false);
            sw.Stop();

            bool ok = reply.Status == IPStatus.Success || reply.Status == IPStatus.TtlExpired;
            if (!ok)
                return new ProbeSample(ttl, false, false, null, null);

            string? addr = reply.Address != null && !reply.Address.Equals(IPAddress.Any)
                ? reply.Address.ToString()
                : null;
            bool reached = reply.Status == IPStatus.Success
                || (reply.Address != null && reply.Address.Equals(targetIp));

            double rtt = reply.RoundtripTime > 0
                ? reply.RoundtripTime
                : Math.Round(sw.Elapsed.TotalMilliseconds, 1);

            return new ProbeSample(ttl, true, reached, addr, rtt);
        }
        catch
        {
            return new ProbeSample(ttl, false, false, null, null);
        }
    }

    private static void UpdateResultHops(
        MtrResult result,
        Dictionary<int, HopAccumulator> accumulators,
        int effectiveMaxHop,
        IPAddress targetIp)
    {
        string targetStr = targetIp.ToString();
        var list = new List<MtrHopStat>(effectiveMaxHop);
        for (int ttl = 1; ttl <= effectiveMaxHop; ttl++)
        {
            list.Add(accumulators[ttl].ToStat(targetStr));
        }
        result.Hops = list;
    }

    private static async Task ResolveHopHostnamesAsync(List<MtrHopStat> hops, CancellationToken ct)
    {
        var uniqueIps = hops
            .Where(h => !string.IsNullOrEmpty(h.IpAddress) && h.IpAddress != "*")
            .Select(h => h.IpAddress)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var resolved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var tasks = uniqueIps.Select(async ip =>
        {
            string host = await TryReverseDnsAsync(ip, 500, ct).ConfigureAwait(false);
            lock (resolved)
            {
                resolved[ip] = host;
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);

        foreach (var hop in hops)
        {
            if (resolved.TryGetValue(hop.IpAddress, out var host) && !string.IsNullOrEmpty(host))
                hop.Hostname = host;
        }
    }

    private static async Task<string> TryReverseDnsAsync(string ip, int timeoutMs, CancellationToken ct)
    {
        try
        {
            var lookupTask = Dns.GetHostEntryAsync(ip);
            var completed = await Task.WhenAny(lookupTask, Task.Delay(timeoutMs, ct)).ConfigureAwait(false);
            if (completed == lookupTask)
            {
                var entry = await lookupTask.ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(entry.HostName)
                    && !string.Equals(entry.HostName, ip, StringComparison.OrdinalIgnoreCase))
                {
                    return entry.HostName;
                }
            }
        }
        catch
        {
            // Reverse DNS часто отсутствует - это нормально
        }
        return string.Empty;
    }

    private static MtrResult CloneSnapshot(MtrResult src) => new()
    {
        TimestampUtc = src.TimestampUtc,
        TargetHost = src.TargetHost,
        ResolvedIp = src.ResolvedIp,
        RoundsCompleted = src.RoundsCompleted,
        TotalRounds = src.TotalRounds,
        ReachedDestination = src.ReachedDestination,
        Hops = src.Hops.Select(h => new MtrHopStat
        {
            Hop = h.Hop,
            IpAddress = h.IpAddress,
            Hostname = h.Hostname,
            Sent = h.Sent,
            Received = h.Received,
            LastMs = h.LastMs,
            MinMs = h.MinMs,
            AvgMs = h.AvgMs,
            MaxMs = h.MaxMs,
            JitterMs = h.JitterMs,
            IsDestination = h.IsDestination
        }).ToList(),
        Verdict = src.Verdict,
        ErrorMessage = src.ErrorMessage
    };

    private readonly record struct ProbeSample(int Ttl, bool Responded, bool ReachedDestination, string? IpAddress, double? RttMs);

    private sealed class HopAccumulator(int ttl)
    {
        private readonly List<double> _rtts = new();
        private string _ip = "*";
        private int _sent;
        private int _received;
        private bool _reachedDest;

        public void Record(ProbeSample sample)
        {
            _sent++;
            if (sample.Responded)
            {
                _received++;
                if (!string.IsNullOrEmpty(sample.IpAddress))
                    _ip = sample.IpAddress;
                if (sample.RttMs.HasValue)
                    _rtts.Add(sample.RttMs.Value);
                if (sample.ReachedDestination)
                    _reachedDest = true;
            }
        }

        public MtrHopStat ToStat(string targetIp) => new()
        {
            Hop = ttl,
            IpAddress = _ip,
            Sent = _sent,
            Received = _received,
            LastMs = _rtts.Count > 0 ? Math.Round(_rtts[^1], 1) : null,
            MinMs = _rtts.Count > 0 ? Math.Round(_rtts.Min(), 1) : null,
            AvgMs = _rtts.Count > 0 ? Math.Round(_rtts.Average(), 1) : null,
            MaxMs = _rtts.Count > 0 ? Math.Round(_rtts.Max(), 1) : null,
            JitterMs = ComputeJitter(_rtts),
            IsDestination = _reachedDest || string.Equals(_ip, targetIp, StringComparison.OrdinalIgnoreCase)
        };
    }
}
