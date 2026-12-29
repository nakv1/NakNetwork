using System.Text.Json.Serialization;

namespace NetScope.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WifiBand
{
    Unknown = 0,
    Band24GHz = 1,
    Band5GHz = 2,
    Band6GHz = 3
}

public sealed class WifiNetworkInfo
{
    public string Ssid { get; set; } = string.Empty;
    public bool IsHidden { get; set; }
    public string Bssid { get; set; } = string.Empty;
    public string Vendor { get; set; } = string.Empty;
    public bool IsKnownIoTVendor { get; set; }

    public int RssiDbm { get; set; }
    public int SignalQuality { get; set; }

    public int FrequencyMhz { get; set; }
    public WifiBand Band { get; set; }
    public int Channel { get; set; }
    public int ChannelWidthMhz { get; set; } = 20;
    public int ChannelRangeStart { get; set; }
    public int ChannelRangeEnd { get; set; }
    public string ChannelRangeLabel =>
        ChannelRangeStart > 0 && ChannelRangeEnd > 0
            ? $"{ChannelRangeStart} - {ChannelRangeEnd}"
            : Channel > 0 ? Channel.ToString() : "-";

    public bool IsDfs { get; set; }

    public string PhyType { get; set; } = string.Empty;
    public string WifiGeneration { get; set; } = string.Empty;
    public double MaxSpeedMbps { get; set; }

    public string Security { get; set; } = "Open";
    public string Cipher { get; set; } = "None";
    public string CountryCode { get; set; } = string.Empty;

    public bool? WpsConfigured { get; set; }
    public string RouterModel { get; set; } = string.Empty;
    public string WpsManufacturer { get; set; } = string.Empty;

    public int? StationsCount { get; set; }
    public double? ChannelUtilizationPercent { get; set; }

    public bool IsConnected { get; set; }
    public bool IsOwnCompanionDevice { get; set; }
    public string BssType { get; set; } = "Infrastructure";
    public int InformationElementsCount { get; set; }
}

public sealed class WifiInterfaceInfo
{
    public Guid InterfaceGuid { get; set; }
    public string Description { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string ProfileName { get; set; } = string.Empty;
    public string ConnectedSsid { get; set; } = string.Empty;
    public string ConnectedBssid { get; set; } = string.Empty;
    public int SignalQuality { get; set; }
    public double RxRateMbps { get; set; }
    public double TxRateMbps { get; set; }
    public int Channel { get; set; }
    public string PhyType { get; set; } = string.Empty;
    public WifiBand Band { get; set; }
}

public sealed class WifiScanResult
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public List<WifiInterfaceInfo> Interfaces { get; set; } = new();
    public List<WifiNetworkInfo> Networks { get; set; } = new();
    public bool LocationPermissionDenied { get; set; }
    public string? ErrorMessage { get; set; }
}

public sealed class ChannelAdviceOptions
{
    /// <summary>
    /// При включении исключает DFS-каналы (52-144) для стабильной работы ТВ, колонок и умного дома.
    /// </summary>
    public bool SmartHomeCompatibilityMode { get; set; } = true;
    public string? PreferredOwnSsid24 { get; set; }
    public string? PreferredOwnSsid5 { get; set; }
    public string? ConnectedBssid { get; set; }
}

public sealed class ChannelScore
{
    public int Channel { get; set; }
    public WifiBand Band { get; set; }
    public bool IsDfs { get; set; }
    public bool AllowedInCurrentMode { get; set; } = true;
    public int Score { get; set; } // 0..100, где 100 - абсолютно чистый канал
    public int DirectNetworksCount { get; set; }
    public int OverlappingNetworksCount { get; set; }
    public int StrongestNeighborRssiDbm { get; set; } = -100;
    public double InterferenceWeight { get; set; }
}

public sealed class BandRecommendation
{
    public WifiBand Band { get; set; }
    public string? OwnSsid { get; set; }
    public string? OwnBssid { get; set; }
    public int? CurrentChannel { get; set; }
    public int? CurrentWidthMhz { get; set; }
    public int? CurrentRssiDbm { get; set; }
    public int? CurrentChannelScore { get; set; }

    public int RecommendedChannel { get; set; }
    public int RecommendedWidthMhz { get; set; }
    public int RecommendedChannelScore { get; set; }
    public bool RecommendedIsDfs { get; set; }
    public bool ShouldChange { get; set; }

    public string Summary { get; set; } = string.Empty;
    public List<string> Reasons { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public List<ChannelScore> ChannelScores { get; set; } = new();
}

public sealed class ChannelAdviceReport
{
    public bool SmartHomeCompatibilityMode { get; set; }
    public BandRecommendation? Band24 { get; set; }
    public BandRecommendation? Band5 { get; set; }
    public List<WifiNetworkInfo> DetectedCompanionDevices { get; set; } = new();
    public bool BandSteeringDetected { get; set; }
    public bool MeshOrRepeaterDetected { get; set; }
    public List<string> RouterHints { get; set; } = new();
}
