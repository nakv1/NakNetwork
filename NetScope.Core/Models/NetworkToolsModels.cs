namespace NetScope.Core.Models;

// ==================== MTR ====================

public sealed class MtrOptions
{
    public string TargetHost { get; set; } = "1.1.1.1";
    public int MaxHops { get; set; } = 20;
    public int Rounds { get; set; } = 5;
    public int TimeoutMs { get; set; } = 1200;
    public bool ResolveHostnames { get; set; } = true;
}

public sealed class MtrHopStat
{
    public int Hop { get; set; }
    public string IpAddress { get; set; } = "*";
    public string Hostname { get; set; } = string.Empty;
    public int Sent { get; set; }
    public int Received { get; set; }
    public int Lost => Math.Max(0, Sent - Received);
    public double LossPercent => Sent > 0 ? Math.Round(Lost * 100.0 / Sent, 1) : 0;
    public double? LastMs { get; set; }
    public double? MinMs { get; set; }
    public double? AvgMs { get; set; }
    public double? MaxMs { get; set; }
    public double? JitterMs { get; set; }
    public bool IsDestination { get; set; }
    public bool IsTimeoutOnly => Received == 0;
}

public sealed class MtrResult
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string TargetHost { get; set; } = string.Empty;
    public string ResolvedIp { get; set; } = string.Empty;
    public int RoundsCompleted { get; set; }
    public int TotalRounds { get; set; }
    public bool ReachedDestination { get; set; }
    public List<MtrHopStat> Hops { get; set; } = new();
    public string Verdict { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
}

// ==================== DNS Benchmark ====================

public sealed class DnsServerEntry
{
    public string Name { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public bool IsSystemCurrent { get; set; }
    public string Note { get; set; } = string.Empty;
}

public sealed class DnsBenchmarkItem
{
    public string ServerName { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public bool IsSystemCurrent { get; set; }
    public string Note { get; set; } = string.Empty;
    public int QueriesSent { get; set; }
    public int QueriesSucceeded { get; set; }
    public double LossPercent => QueriesSent > 0
        ? Math.Round((QueriesSent - QueriesSucceeded) * 100.0 / QueriesSent, 1)
        : 100.0;
    public double? MinMs { get; set; }
    public double? AvgMs { get; set; }
    public double? MaxMs { get; set; }
    public List<string> ResolvedIps { get; set; } = new();
    public string Status { get; set; } = "OK";
}

public sealed class DnsBenchmarkResult
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string TestDomain { get; set; } = "example.com";
    public int RoundsPerServer { get; set; } = 3;
    public List<string> CurrentSystemDnsServers { get; set; } = new();
    public List<DnsBenchmarkItem> Results { get; set; } = new();
    public string? FastestServerName { get; set; }
    public string? FastestServerIp { get; set; }
    public string Recommendation { get; set; } = string.Empty;
}

// ==================== LAN Scanner ====================

public sealed class LanDeviceInfo
{
    public string IpAddress { get; set; } = string.Empty;
    public string MacAddress { get; set; } = string.Empty;
    public string Vendor { get; set; } = "Неизвестно";
    public bool IsIoT { get; set; }
    public string Hostname { get; set; } = string.Empty;
    public bool IsGateway { get; set; }
    public bool IsLocalHost { get; set; }
    public double? PingMs { get; set; }
    public bool IsReachable { get; set; }
    public string Source { get; set; } = "ARP";
}

public sealed class LanScanResult
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string AdapterName { get; set; } = string.Empty;
    public string LocalIp { get; set; } = string.Empty;
    public string SubnetMask { get; set; } = string.Empty;
    public string SubnetCidr { get; set; } = string.Empty;
    public string GatewayIp { get; set; } = string.Empty;
    public long DurationMs { get; set; }
    public List<LanDeviceInfo> Devices { get; set; } = new();
    public string? ErrorMessage { get; set; }
}

// ==================== Bufferbloat ====================

public sealed class BufferbloatOptions
{
    public string PingTarget { get; set; } = "1.1.1.1";
    public int IdleSamples { get; set; } = 8;
    public int LoadDurationSeconds { get; set; } = 6;
    public int ParallelStreams { get; set; } = 3;
    public List<string> DownloadTestUrls { get; set; } =
    [
        "https://hel1-speed.hetzner.com/100MB.bin",
        "https://fsn1-speed.hetzner.com/100MB.bin",
        "https://speed.cloudflare.com/__down?bytes=25000000",
        "https://nbg1-speed.hetzner.com/100MB.bin"
    ];
}

public sealed class BufferbloatResult
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string PingTarget { get; set; } = string.Empty;
    public string ProbeMethod { get; set; } = "ICMP";
    public double? IdlePingAvgMs { get; set; }
    public double? IdlePingMinMs { get; set; }
    public double? IdlePingMaxMs { get; set; }
    public double? IdleJitterMs { get; set; }

    public double? LoadedPingAvgMs { get; set; }
    public double? LoadedPingMaxMs { get; set; }
    public double? LoadedJitterMs { get; set; }

    public double? LatencyIncreaseMs { get; set; }
    public double? PeakIncreaseMs { get; set; }
    public double? EstimatedDownloadMbps { get; set; }

    public string Grade { get; set; } = "-";
    public string Verdict { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
}

// ==================== Speedtest ====================

public sealed class SpeedTestResult
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string ServerLabel { get; set; } = "Cloudflare Speed";
    public string ProbeMethod { get; set; } = "ICMP";
    public double? PingMs { get; set; }
    public double? JitterMs { get; set; }
    public double? DownloadMbps { get; set; }
    public double? UploadMbps { get; set; }
    public long DownloadBytes { get; set; }
    public long UploadBytes { get; set; }
    public string Verdict { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
}

// ==================== Quick Line Check (Кто виноват?) ====================

public sealed class LineCheckStep
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Status { get; set; } = "ok"; // "ok" | "warn" | "fail"
    public string Metric { get; set; } = "-";
    public string Detail { get; set; } = string.Empty;
}

public sealed class LineCheckResult
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public List<LineCheckStep> Steps { get; set; } = new();
    public string OverallStatus { get; set; } = "ok"; // "ok" | "warn" | "fail"
    public string Verdict { get; set; } = string.Empty;
    public string? GatewayIp { get; set; }
}

public sealed class HostPingSummary
{
    public string Host { get; set; } = string.Empty;
    public int Sent { get; set; }
    public int Received { get; set; }
    public double LossPercent { get; set; }
    public double? MinMs { get; set; }
    public double? AvgMs { get; set; }
    public double? MaxMs { get; set; }
    public string? ErrorMessage { get; set; }
}

// ==================== Network Repair ====================

public sealed class NetworkRepairResult
{
    public bool Success { get; set; }
    public bool RequiresAdmin { get; set; }
    public bool RebootRecommended { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Output { get; set; } = string.Empty;
}

// ==================== Active Network Apps ====================

public sealed class NetworkConnectionEntry
{
    public string Protocol { get; set; } = "TCP";
    public string LocalAddress { get; set; } = string.Empty;
    public int LocalPort { get; set; }
    public string RemoteAddress { get; set; } = string.Empty;
    public int RemotePort { get; set; }
    public string State { get; set; } = string.Empty;
    public int ProcessId { get; set; }
}

public sealed class NetworkAppUsage
{
    public int ProcessId { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public int EstablishedConnections { get; set; }
    public int ExternalConnections { get; set; }
    public int TotalTcpConnections { get; set; }
    public int ListeningPortsCount { get; set; }
    public int UdpEndpointsCount { get; set; }
    public int UniqueRemoteHostsCount { get; set; }
    public List<string> SampleRemoteEndpoints { get; set; } = new();
    public List<int> ListeningPorts { get; set; } = new();
}

public sealed class InterfaceTrafficSample
{
    public string AdapterName { get; set; } = string.Empty;
    public double DownloadMbps { get; set; }
    public double UploadMbps { get; set; }
    public long BytesReceivedInSample { get; set; }
    public long BytesSentInSample { get; set; }
    public int SampleDurationMs { get; set; }
}

public sealed class NetworkAppsSnapshot
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public InterfaceTrafficSample? ActiveInterfaceTraffic { get; set; }
    public int TotalTcpConnections { get; set; }
    public int TotalEstablished { get; set; }
    public int TotalUdpEndpoints { get; set; }
    public List<NetworkAppUsage> Apps { get; set; } = new();
    public string? ErrorMessage { get; set; }
}

// ==================== Full Network Export Report ====================

public sealed class NetScopeFullReport
{
    public DateTime GeneratedUtc { get; set; } = DateTime.UtcNow;
    public string Version { get; set; } = "1.1.0";
    public WifiScanResult? WifiScan { get; set; }
    public ChannelAdviceReport? ChannelAdvice { get; set; }
    public SystemDiagnosticsReport? SystemDiagnostics { get; set; }
    public DnsBenchmarkResult? DnsBenchmark { get; set; }
    public LanScanResult? LanScan { get; set; }
    public NetworkAppsSnapshot? NetworkApps { get; set; }
}
