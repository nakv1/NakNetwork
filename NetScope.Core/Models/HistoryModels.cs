namespace NetScope.Core.Models;

public sealed class MeasurementRecord
{
    public string Id { get; set; } = string.Empty;
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string Label { get; set; } = string.Empty;
    public string Tag { get; set; } = "snapshot"; // "before" | "after" | "snapshot"

    public int? HealthScore { get; set; }
    public int? ActiveIssuesCount { get; set; }
    public bool? VpnActive { get; set; }

    public string? WifiSsid { get; set; }
    public string? WifiBssid { get; set; }
    public WifiBand WifiBand { get; set; } = WifiBand.Unknown;
    public int? WifiChannel { get; set; }
    public int? WifiWidthMhz { get; set; }
    public int? WifiRssiDbm { get; set; }
    public double? WifiLinkRxMbps { get; set; }
    public double? WifiLinkTxMbps { get; set; }

    public double? IdlePingMs { get; set; }
    public double? LoadedPingMs { get; set; }
    public double? BufferbloatIncreaseMs { get; set; }
    public string? BufferbloatGrade { get; set; }
    public double? DownloadMbps { get; set; }
    public double? UploadMbps { get; set; }

    public string? DnsFastestServer { get; set; }
    public double? DnsFastestMs { get; set; }

    public string Notes { get; set; } = string.Empty;
}

public sealed class MeasurementDeltaItem
{
    public string Metric { get; set; } = string.Empty;
    public string BeforeText { get; set; } = "-";
    public string AfterText { get; set; } = "-";
    public string DeltaText { get; set; } = "-";
    public bool? Improved { get; set; }
}

public sealed class MeasurementComparison
{
    public MeasurementRecord Before { get; set; } = new();
    public MeasurementRecord After { get; set; } = new();
    public List<MeasurementDeltaItem> Items { get; set; } = new();
    public string Summary { get; set; } = string.Empty;
}
