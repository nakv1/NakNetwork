using System.Text.Json.Serialization;

namespace NetScope.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DiagnosticSeverity
{
    Ok = 0,
    Info = 1,
    Warning = 2,
    Critical = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DiagnosticCategory
{
    General = 0,
    Rsc = 1,
    AdapterBindings = 2,
    Power = 3,
    Bluetooth = 4,
    VpnAndRoutes = 5,
    TcpStack = 6,
    Location = 7,
    DeliveryOptimization = 8
}

public sealed class DiagnosticCheck
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public DiagnosticCategory Category { get; set; }
    public DiagnosticSeverity Severity { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public string Recommendation { get; set; } = string.Empty;
    public bool CanAutoFix { get; set; }
    public string? FixId { get; set; }
    public Dictionary<string, string> TechnicalData { get; set; } = new();
}

public sealed class NetworkAdapterInfo
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int InterfaceIndex { get; set; }
    public string InterfaceGuid { get; set; } = string.Empty;
    public string MacAddress { get; set; } = string.Empty;
    public string LinkSpeed { get; set; } = string.Empty;
    public bool IsUp { get; set; }
    public bool IsWifi { get; set; }
    public bool IsVirtual { get; set; }
    public bool IsVpn { get; set; }
    public bool IsHardware { get; set; }
    public List<string> Ipv4Addresses { get; set; } = new();
    public List<string> Gateways { get; set; } = new();
    public List<string> DnsServers { get; set; } = new();
}

public sealed class AdapterRscState
{
    public string AdapterName { get; set; } = string.Empty;
    public string AdapterDescription { get; set; } = string.Empty;
    public bool IsWifi { get; set; }
    public bool IsVirtual { get; set; }
    public bool Ipv4Enabled { get; set; }
    public bool Ipv6Enabled { get; set; }
    public bool Ipv4Operational { get; set; }
    public bool Ipv6Operational { get; set; }
    public bool IsKnownProblematicChip { get; set; }
}

public sealed class AdapterBindingInfo
{
    public string AdapterName { get; set; } = string.Empty;
    public string ComponentId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool Enabled { get; set; }
    public bool IsKnownBottleneck { get; set; }
}

public sealed class DefaultRouteInfo
{
    public int InterfaceIndex { get; set; }
    public string InterfaceAlias { get; set; } = string.Empty;
    public string NextHop { get; set; } = string.Empty;
    public int RouteMetric { get; set; }
    public int InterfaceMetric { get; set; }
    public int TotalMetric => RouteMetric + InterfaceMetric;
    public bool IsVpnOrTunnel { get; set; }
}

public sealed class WifiPowerState
{
    public string ActiveSchemeGuid { get; set; } = string.Empty;
    public string ActiveSchemeName { get; set; } = string.Empty;
    public int? AcSettingIndex { get; set; }
    public string AcSettingLabel { get; set; } = "Неизвестно";
    public int? DcSettingIndex { get; set; }
    public string DcSettingLabel { get; set; } = "Неизвестно";
}

public sealed class TcpGlobalState
{
    public string AutoTuningLevel { get; set; } = "unknown";
    public string GlobalRscState { get; set; } = "unknown";
    public string RssState { get; set; } = "unknown";
    public string EcnCapability { get; set; } = "unknown";
}

public sealed class LocationPermissionState
{
    public string SystemConsent { get; set; } = "Unknown";
    public string UserConsent { get; set; } = "Unknown";
    public string DesktopAppsConsent { get; set; } = "Unknown";
    public bool IsAllowedForWifiScan { get; set; } = true;
}

public sealed class BluetoothAdapterState
{
    public bool HasActiveBluetooth { get; set; }
    public List<string> ActiveAdapters { get; set; } = new();
    public bool IsSingleAntennaWifiCombo { get; set; }
    public WifiBand ActiveWifiBand { get; set; } = WifiBand.Unknown;
}

public sealed class SystemDiagnosticsSnapshot
{
    public bool IsAdministrator { get; set; }
    public string MachineName { get; set; } = string.Empty;
    public string OsVersion { get; set; } = string.Empty;
    public WifiBand ActiveWifiBand { get; set; } = WifiBand.Unknown;
    public List<NetworkAdapterInfo> Adapters { get; set; } = new();
    public List<AdapterRscState> RscStates { get; set; } = new();
    public List<AdapterBindingInfo> Bindings { get; set; } = new();
    public List<DefaultRouteInfo> DefaultRoutes { get; set; } = new();
    public WifiPowerState WifiPower { get; set; } = new();
    public TcpGlobalState TcpGlobal { get; set; } = new();
    public LocationPermissionState LocationPermission { get; set; } = new();
    public BluetoothAdapterState Bluetooth { get; set; } = new();
    /// <summary>
    /// Режим Delivery Optimization (DODownloadMode): 0=HTTP only, 1=LAN, 2=LAN+Group, 3=LAN+Internet P2P, 99=Simple, null=по умолчанию Windows.
    /// </summary>
    public int? DeliveryOptimizationMode { get; set; }
    public List<string> ProbeWarnings { get; set; } = new();
}

public sealed class SystemDiagnosticsReport
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public bool IsAdministrator { get; set; }
    public string MachineName { get; set; } = string.Empty;
    public string OsVersion { get; set; } = string.Empty;
    public int HealthScore { get; set; } = 100;
    public string OverallSummary { get; set; } = string.Empty;

    public string? PrimaryWifiAdapterName { get; set; }
    public string? PrimaryWifiAdapterDescription { get; set; }

    public List<NetworkAdapterInfo> Adapters { get; set; } = new();
    public List<AdapterRscState> RscStates { get; set; } = new();
    public List<AdapterBindingInfo> Bindings { get; set; } = new();
    public List<DefaultRouteInfo> DefaultRoutes { get; set; } = new();
    public WifiPowerState WifiPower { get; set; } = new();
    public TcpGlobalState TcpGlobal { get; set; } = new();
    public LocationPermissionState LocationPermission { get; set; } = new();
    public BluetoothAdapterState Bluetooth { get; set; } = new();

    public List<DiagnosticCheck> Checks { get; set; } = new();
    public List<FixActionDescriptor> AvailableFixes { get; set; } = new();
    public List<string> Errors { get; set; } = new();
}
