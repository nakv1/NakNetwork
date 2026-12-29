using System.Globalization;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NetScope.Core.Models;
using NetScope.Core.Wifi;

namespace NetScope.Core.Diagnostics;

/// <summary>
/// Сборщик системного состояния сети Windows (адаптеры, RSC, фильтры, питание, TCP, маршруты, Bluetooth, геолокация).
/// </summary>
public sealed class WindowsSystemProbe
{
    private const string WifiPowerSubgroupGuid = "19cbb8fa-5279-450e-9fac-8a3d5fedd0c1";
    private const string WifiPowerSettingGuid = "12bbebe6-58d6-4636-95bb-3217ef867c1a";

    private readonly ICommandExecutor _executor;

    public WindowsSystemProbe(ICommandExecutor? executor = null)
    {
        _executor = executor ?? new WindowsCommandExecutor();
    }

    public static bool IsAdministrator()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        IntPtr tokenHandle = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), 0x0008, out tokenHandle))
                return false;

            int elevation = 0;
            int size = Marshal.SizeOf<int>();
            bool ok = GetTokenInformation(tokenHandle, 20 /* TokenElevation */, ref elevation, size, out _);
            return ok && elevation != 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (tokenHandle != IntPtr.Zero)
                CloseHandle(tokenHandle);
        }
    }

    public async Task<SystemDiagnosticsSnapshot> CollectAsync(
        WifiBand? knownActiveWifiBand = null,
        CancellationToken ct = default)
    {
        var snapshot = new SystemDiagnosticsSnapshot
        {
            IsAdministrator = IsAdministrator(),
            MachineName = Environment.MachineName,
            OsVersion = Environment.OSVersion.VersionString,
            LocationPermission = ReadLocationPermission(),
            DeliveryOptimizationMode = ReadDeliveryOptimizationMode()
        };

        // Определяем текущий диапазон Wi-Fi (если не передан извне)
        if (knownActiveWifiBand.HasValue && knownActiveWifiBand.Value != WifiBand.Unknown)
        {
            snapshot.ActiveWifiBand = knownActiveWifiBand.Value;
        }
        else if (OperatingSystem.IsWindows())
        {
            try
            {
                var wifiScan = new WlanApiScanner().Scan(triggerActiveScan: false);
                var connected = wifiScan.Interfaces.FirstOrDefault(i => i.Band != WifiBand.Unknown);
                if (connected != null)
                    snapshot.ActiveWifiBand = connected.Band;
            }
            catch
            {
                // Не критично - продолжим диагностику
            }
        }

        // Базовые IP/шлюзы/DNS считываем мгновенно через .NET NetworkInterface
        var dotnetInterfaces = CollectDotNetInterfaces();

        if (!OperatingSystem.IsWindows())
        {
            snapshot.ProbeWarnings.Add("Системная диагностика Windows доступна только в ОС Windows.");
            return snapshot;
        }

        string psScript = $@"
$adapters = @(Get-NetAdapter | Select-Object Name, InterfaceDescription, Status, LinkSpeed, InterfaceGuid, InterfaceIndex, NdisPhysicalMedium, HardwareInterface, MacAddress)
$rsc = @(Get-NetAdapterRsc | Select-Object Name, IPv4Enabled, IPv6Enabled, IPv4OperationalState, IPv6OperationalState)
$bindings = @(Get-NetAdapterBinding | Where-Object {{ $_.ComponentID -notlike 'ms_*' }} | Select-Object Name, DisplayName, ComponentID, Enabled)
$routes = @(Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Select-Object InterfaceIndex, InterfaceAlias, NextHop, RouteMetric, InterfaceMetric)
$bt = @(Get-PnpDevice -Class Bluetooth -Status OK | Select-Object FriendlyName, Status)
$powerScheme = (powercfg /getactivescheme 2>&1) -join ""`n""
$powerWifi = (powercfg /query SCHEME_CURRENT {WifiPowerSubgroupGuid} {WifiPowerSettingGuid} 2>&1) -join ""`n""
$tcpGlobal = (netsh int tcp show global 2>&1) -join ""`n""

$out = [PSCustomObject]@{{
    adapters = $adapters
    rsc = $rsc
    bindings = $bindings
    routes = $routes
    bluetooth = $bt
    powerScheme = $powerScheme
    powerWifi = $powerWifi
    tcpGlobal = $tcpGlobal
}}
$out | ConvertTo-Json -Depth 4 -Compress
";

        var cmd = await _executor.RunPowerShellAsync(psScript, timeoutMs: 20000, ct).ConfigureAwait(false);
        if (cmd.TimedOut)
        {
            snapshot.ProbeWarnings.Add("Таймаут опроса параметров Windows (PowerShell/CIM не ответил за 20 с).");
            MergeFallbackDotNetAdapters(snapshot, dotnetInterfaces);
            return snapshot;
        }

        if (string.IsNullOrWhiteSpace(cmd.StandardOutput))
        {
            snapshot.ProbeWarnings.Add($"Не удалось прочитать сетевые параметры через PowerShell (код {cmd.ExitCode}): {cmd.StandardError}");
            MergeFallbackDotNetAdapters(snapshot, dotnetInterfaces);
            return snapshot;
        }

        try
        {
            ParseBatchedProbeJson(cmd.StandardOutput, snapshot, dotnetInterfaces);
        }
        catch (Exception ex)
        {
            snapshot.ProbeWarnings.Add($"Ошибка разбора системных данных: {ex.Message}");
            MergeFallbackDotNetAdapters(snapshot, dotnetInterfaces);
        }

        return snapshot;
    }

    public static void ParseBatchedProbeJson(
        string json,
        SystemDiagnosticsSnapshot snapshot,
        Dictionary<string, DotNetNicData>? dotnetInterfaces = null)
    {
        dotnetInterfaces ??= new Dictionary<string, DotNetNicData>(StringComparer.OrdinalIgnoreCase);

        // Отрезаем возможный текстовый шум до первого '{'
        int jsonStart = json.IndexOf('{');
        if (jsonStart > 0)
            json = json[jsonStart..];

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        // 1. Адаптеры
        var adapterByName = new Dictionary<string, NetworkAdapterInfo>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("adapters", out var adaptersEl))
        {
            foreach (var item in EnumerateElements(adaptersEl))
            {
                string name = GetStr(item, "Name");
                string desc = GetStr(item, "InterfaceDescription");
                string status = GetStr(item, "Status");
                string guid = GetStr(item, "InterfaceGuid");
                int ifIndex = GetInt(item, "InterfaceIndex");
                int medium = GetInt(item, "NdisPhysicalMedium");
                bool hw = GetBool(item, "HardwareInterface");
                string mac = OuiDatabase.NormalizeMac(GetStr(item, "MacAddress"));

                bool isWifi = medium == 9 || LooksLikeWifi(name, desc);
                bool isVpn = LooksLikeVpnOrTunnel(name, desc);
                bool isVirtual = !hw || isVpn || LooksLikeVirtualAdapter(name, desc);

                var info = new NetworkAdapterInfo
                {
                    Name = name,
                    Description = desc,
                    Status = status,
                    InterfaceIndex = ifIndex,
                    InterfaceGuid = guid,
                    MacAddress = mac,
                    LinkSpeed = GetStr(item, "LinkSpeed"),
                    IsUp = string.Equals(status, "Up", StringComparison.OrdinalIgnoreCase),
                    IsWifi = isWifi,
                    IsVpn = isVpn,
                    IsVirtual = isVirtual,
                    IsHardware = hw
                };

                if (TryFindDotNetNic(dotnetInterfaces, guid, name, out var nic))
                {
                    info.Ipv4Addresses = nic.Ipv4Addresses;
                    info.Gateways = nic.Gateways;
                    info.DnsServers = nic.DnsServers;
                    if (string.IsNullOrEmpty(info.MacAddress))
                        info.MacAddress = nic.MacAddress;
                }

                snapshot.Adapters.Add(info);
                if (!string.IsNullOrEmpty(name))
                    adapterByName[name] = info;
            }
        }

        // 2. RSC
        if (root.TryGetProperty("rsc", out var rscEl))
        {
            foreach (var item in EnumerateElements(rscEl))
            {
                string name = GetStr(item, "Name");
                adapterByName.TryGetValue(name, out var adapter);
                string desc = adapter?.Description ?? string.Empty;

                snapshot.RscStates.Add(new AdapterRscState
                {
                    AdapterName = name,
                    AdapterDescription = desc,
                    IsWifi = adapter?.IsWifi ?? LooksLikeWifi(name, desc),
                    IsVirtual = adapter?.IsVirtual ?? LooksLikeVirtualAdapter(name, desc),
                    Ipv4Enabled = GetBool(item, "IPv4Enabled"),
                    Ipv6Enabled = GetBool(item, "IPv6Enabled"),
                    Ipv4Operational = GetBool(item, "IPv4OperationalState"),
                    Ipv6Operational = GetBool(item, "IPv6OperationalState"),
                    IsKnownProblematicChip = IsKnownRscProblematicChip(desc)
                });
            }
        }

        // 3. Привязки / фильтры (Npcap, VirtualBox и т.п.)
        if (root.TryGetProperty("bindings", out var bindEl))
        {
            foreach (var item in EnumerateElements(bindEl))
            {
                string adapterName = GetStr(item, "Name");
                string compId = GetStr(item, "ComponentID");
                string disp = GetStr(item, "DisplayName");
                bool enabled = GetBool(item, "Enabled");

                snapshot.Bindings.Add(new AdapterBindingInfo
                {
                    AdapterName = adapterName,
                    ComponentId = compId,
                    DisplayName = disp,
                    Enabled = enabled,
                    IsKnownBottleneck = IsKnownBottleneckBinding(compId, disp)
                });
            }
        }

        // 4. Маршруты по умолчанию (0.0.0.0/0)
        if (root.TryGetProperty("routes", out var routesEl))
        {
            foreach (var item in EnumerateElements(routesEl))
            {
                string alias = GetStr(item, "InterfaceAlias");
                adapterByName.TryGetValue(alias, out var adapter);
                string desc = adapter?.Description ?? string.Empty;
                bool isVpn = (adapter?.IsVpn ?? false) || LooksLikeVpnOrTunnel(alias, desc);

                snapshot.DefaultRoutes.Add(new DefaultRouteInfo
                {
                    InterfaceIndex = GetInt(item, "InterfaceIndex"),
                    InterfaceAlias = alias,
                    NextHop = GetStr(item, "NextHop"),
                    RouteMetric = GetInt(item, "RouteMetric"),
                    InterfaceMetric = GetInt(item, "InterfaceMetric"),
                    IsVpnOrTunnel = isVpn
                });
            }

            snapshot.DefaultRoutes = snapshot.DefaultRoutes
                .OrderBy(r => r.TotalMetric)
                .ThenBy(r => r.InterfaceIndex)
                .ToList();
        }

        // 5. Bluetooth
        var btList = new List<string>();
        if (root.TryGetProperty("bluetooth", out var btEl))
        {
            foreach (var item in EnumerateElements(btEl))
            {
                string name = GetStr(item, "FriendlyName");
                if (!string.IsNullOrWhiteSpace(name) && !btList.Contains(name, StringComparer.OrdinalIgnoreCase))
                    btList.Add(name);
            }
        }

        var primaryWifi = snapshot.Adapters.FirstOrDefault(a => a.IsWifi && a.IsUp)
            ?? snapshot.Adapters.FirstOrDefault(a => a.IsWifi);

        snapshot.Bluetooth = new BluetoothAdapterState
        {
            HasActiveBluetooth = btList.Count > 0,
            ActiveAdapters = btList,
            IsSingleAntennaWifiCombo = primaryWifi != null && IsSingleAntennaComboCard(primaryWifi.Description),
            ActiveWifiBand = snapshot.ActiveWifiBand
        };

        // 6. Питание Wi-Fi (powercfg)
        string powerScheme = GetStr(root, "powerScheme");
        string powerWifi = GetStr(root, "powerWifi");
        snapshot.WifiPower = ParsePowerCfgOutput(powerScheme, powerWifi);

        // 7. TCP Global (netsh)
        string tcpGlobal = GetStr(root, "tcpGlobal");
        snapshot.TcpGlobal = ParseTcpGlobalOutput(tcpGlobal);
    }

    public static WifiPowerState ParsePowerCfgOutput(string schemeOutput, string queryOutput)
    {
        var state = new WifiPowerState();

        var guidMatch = Regex.Match(schemeOutput ?? string.Empty, @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})");
        if (guidMatch.Success)
            state.ActiveSchemeGuid = guidMatch.Groups[1].Value;

        var nameMatch = Regex.Match(schemeOutput ?? string.Empty, @"\(([^()]+)\)\s*$");
        if (nameMatch.Success)
            state.ActiveSchemeName = nameMatch.Groups[1].Value.Trim();

        if (!string.IsNullOrWhiteSpace(queryOutput))
        {
            // Ищем явные AC и DC индексы (работает для RU и EN Windows)
            var acMatch = Regex.Match(queryOutput, @"(?:Current AC Power Setting Index|от сети)\s*:\s*0x([0-9a-fA-F]+)", RegexOptions.IgnoreCase);
            var dcMatch = Regex.Match(queryOutput, @"(?:Current DC Power Setting Index|от батаре[йя])\s*:\s*0x([0-9a-fA-F]+)", RegexOptions.IgnoreCase);

            if (acMatch.Success && int.TryParse(acMatch.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int acVal))
                state.AcSettingIndex = acVal;

            if (dcMatch.Success && int.TryParse(dcMatch.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int dcVal))
                state.DcSettingIndex = dcVal;

            // Запасной вариант для других локалей Windows: последние два hex-значения 0x0000000X в блоке powercfg
            if (!state.AcSettingIndex.HasValue || !state.DcSettingIndex.HasValue)
            {
                var allHex = Regex.Matches(queryOutput, @"0x([0-9a-fA-F]{8})");
                if (allHex.Count >= 2)
                {
                    if (!state.AcSettingIndex.HasValue
                        && int.TryParse(allHex[^2].Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int acFallback))
                        state.AcSettingIndex = acFallback;

                    if (!state.DcSettingIndex.HasValue
                        && int.TryParse(allHex[^1].Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int dcFallback))
                        state.DcSettingIndex = dcFallback;
                }
            }
        }

        state.AcSettingLabel = FormatWifiPowerLevel(state.AcSettingIndex);
        state.DcSettingLabel = FormatWifiPowerLevel(state.DcSettingIndex);
        return state;
    }

    public static string FormatWifiPowerLevel(int? index) => index switch
    {
        0 => "Максимальная производительность",
        1 => "Минимальное энергосбережение",
        2 => "Среднее энергосбережение",
        3 => "Максимальное энергосбережение",
        _ => "Неизвестно"
    };

    public static TcpGlobalState ParseTcpGlobalOutput(string output)
    {
        var state = new TcpGlobalState();
        if (string.IsNullOrWhiteSpace(output))
            return state;

        foreach (string rawLine in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = rawLine.IndexOf(':');
            if (colon <= 0 || colon >= rawLine.Length - 1)
                continue;

            string key = rawLine[..colon].Trim();
            string val = rawLine[(colon + 1)..].Trim().ToLowerInvariant();

            if (key.Contains("Auto-Tuning", StringComparison.OrdinalIgnoreCase)
                || key.Contains("автонастройки окна", StringComparison.OrdinalIgnoreCase))
            {
                state.AutoTuningLevel = NormalizeTcpValue(val);
            }
            else if (key.Contains("Receive Segment Coalescing", StringComparison.OrdinalIgnoreCase)
                || key.Contains("объединения сегментов", StringComparison.OrdinalIgnoreCase))
            {
                state.GlobalRscState = NormalizeTcpValue(val);
            }
            else if (key.Contains("Receive-Side Scaling", StringComparison.OrdinalIgnoreCase)
                || key.Contains("масштабирования на стороне получения", StringComparison.OrdinalIgnoreCase))
            {
                state.RssState = NormalizeTcpValue(val);
            }
            else if (key.Contains("ECN", StringComparison.OrdinalIgnoreCase))
            {
                state.EcnCapability = NormalizeTcpValue(val);
            }
        }

        return state;
    }

    private static string NormalizeTcpValue(string value) => value switch
    {
        "включено" or "включён" => "enabled",
        "отключено" or "отключён" => "disabled",
        "обычный" or "нормальный" => "normal",
        "ограниченный" => "restricted",
        "строго ограниченный" => "highlyrestricted",
        "экспериментальный" => "experimental",
        _ => value
    };

    public static LocationPermissionState ReadLocationPermission()
    {
        var state = new LocationPermissionState();
        if (!OperatingSystem.IsWindows())
            return state;

        const string basePath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location";
        state.SystemConsent = ReadRegString(HkeyLocalMachine, basePath, "Value") ?? "NotSet";
        state.UserConsent = ReadRegString(HkeyCurrentUser, basePath, "Value") ?? "NotSet";
        state.DesktopAppsConsent = ReadRegString(HkeyCurrentUser, basePath + @"\NonPackaged", "Value") ?? "NotSet";

        bool anyDenied =
            string.Equals(state.SystemConsent, "Deny", StringComparison.OrdinalIgnoreCase)
            || string.Equals(state.UserConsent, "Deny", StringComparison.OrdinalIgnoreCase)
            || string.Equals(state.DesktopAppsConsent, "Deny", StringComparison.OrdinalIgnoreCase);

        state.IsAllowedForWifiScan = !anyDenied;
        return state;
    }

    public static bool IsKnownRscProblematicChip(string description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return false;

        return description.Contains("Realtek", StringComparison.OrdinalIgnoreCase)
            || description.Contains("Intel", StringComparison.OrdinalIgnoreCase)
            || description.Contains("8821", StringComparison.OrdinalIgnoreCase)
            || description.Contains("8822", StringComparison.OrdinalIgnoreCase)
            || description.Contains("8852", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSingleAntennaComboCard(string description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return false;

        string[] known1x1Chips = ["8821", "8723", "3160", "3165", "3168", "QCA9377", "AX101"];
        return known1x1Chips.Any(c => description.Contains(c, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsKnownBottleneckBinding(string componentId, string displayName)
    {
        return componentId.Contains("NPCAP", StringComparison.OrdinalIgnoreCase)
            || displayName.Contains("Npcap", StringComparison.OrdinalIgnoreCase)
            || componentId.Contains("VBoxNetLwf", StringComparison.OrdinalIgnoreCase)
            || displayName.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase);
    }

    public static bool LooksLikeWifi(string name, string description)
    {
        string combined = $"{name} {description}";
        return combined.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Wireless", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("802.11", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Беспроводн", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("WLAN", StringComparison.OrdinalIgnoreCase);
    }

    public static bool LooksLikeVpnOrTunnel(string name, string description)
    {
        string combined = $"{name} {description}";
        string[] markers =
        [
            "VPN", "Wintun", "WireGuard", "OpenVPN", "TAP-Windows", "Radmin",
            "Tailscale", "ZeroTier", "Tunnel", "TUN", "xray", "sing-box",
            "Happ", "Amnezia", "Clash", "NordLynx", "Proton", "AnyConnect", "Fortinet"
        ];
        return markers.Any(m => combined.Contains(m, StringComparison.OrdinalIgnoreCase));
    }

    public static bool LooksLikeVirtualAdapter(string name, string description)
    {
        string combined = $"{name} {description}";
        string[] markers =
        [
            "Hyper-V", "vEthernet", "VirtualBox", "VMware", "WSL",
            "Loopback", "Teredo", "WAN Miniport", "Wi-Fi Direct", "Kernel Debug"
        ];
        return markers.Any(m => combined.Contains(m, StringComparison.OrdinalIgnoreCase));
    }

    public sealed class DotNetNicData
    {
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Id { get; set; } = string.Empty;
        public string MacAddress { get; set; } = string.Empty;
        public bool IsUp { get; set; }
        public bool IsWifi { get; set; }
        public List<string> Ipv4Addresses { get; set; } = new();
        public List<string> Gateways { get; set; } = new();
        public List<string> DnsServers { get; set; } = new();
    }

    private static Dictionary<string, DotNetNicData> CollectDotNetInterfaces()
    {
        var map = new Dictionary<string, DotNetNicData>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                var ipProps = ni.GetIPProperties();
                var data = new DotNetNicData
                {
                    Id = ni.Id,
                    Name = ni.Name,
                    Description = ni.Description,
                    MacAddress = OuiDatabase.NormalizeMac(ni.GetPhysicalAddress().ToString()),
                    IsUp = ni.OperationalStatus == OperationalStatus.Up,
                    IsWifi = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
                    Ipv4Addresses = ipProps.UnicastAddresses
                        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                        .Select(a => a.Address.ToString())
                        .ToList(),
                    Gateways = ipProps.GatewayAddresses
                        .Where(g => g.Address.AddressFamily == AddressFamily.InterNetwork)
                        .Select(g => g.Address.ToString())
                        .ToList(),
                    DnsServers = ipProps.DnsAddresses
                        .Where(d => d.AddressFamily == AddressFamily.InterNetwork)
                        .Select(d => d.ToString())
                        .ToList()
                };

                if (!string.IsNullOrEmpty(ni.Id))
                    map[ni.Id] = data;
                if (!string.IsNullOrEmpty(ni.Name))
                    map[ni.Name] = data;
            }
        }
        catch
        {
            // Ошибка чтения интерфейсов не должна ронять диагностику
        }

        return map;
    }

    private static bool TryFindDotNetNic(
        Dictionary<string, DotNetNicData> map,
        string guid,
        string name,
        out DotNetNicData data)
    {
        if (!string.IsNullOrEmpty(guid) && map.TryGetValue(guid, out data!))
            return true;
        if (!string.IsNullOrEmpty(name) && map.TryGetValue(name, out data!))
            return true;
        data = null!;
        return false;
    }

    private static void MergeFallbackDotNetAdapters(
        SystemDiagnosticsSnapshot snapshot,
        Dictionary<string, DotNetNicData> dotnetInterfaces)
    {
        if (snapshot.Adapters.Count > 0)
            return;

        foreach (var nic in dotnetInterfaces.Values.DistinctBy(v => v.Id))
        {
            bool isVpn = LooksLikeVpnOrTunnel(nic.Name, nic.Description);
            snapshot.Adapters.Add(new NetworkAdapterInfo
            {
                Name = nic.Name,
                Description = nic.Description,
                Status = nic.IsUp ? "Up" : "Disconnected",
                InterfaceGuid = nic.Id,
                MacAddress = nic.MacAddress,
                IsUp = nic.IsUp,
                IsWifi = nic.IsWifi || LooksLikeWifi(nic.Name, nic.Description),
                IsVpn = isVpn,
                IsVirtual = isVpn || LooksLikeVirtualAdapter(nic.Name, nic.Description),
                IsHardware = !isVpn && !LooksLikeVirtualAdapter(nic.Name, nic.Description),
                Ipv4Addresses = nic.Ipv4Addresses,
                Gateways = nic.Gateways,
                DnsServers = nic.DnsServers
            });
        }
    }

    private static IEnumerable<JsonElement> EnumerateElements(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
                yield return item;
        }
        else if (el.ValueKind == JsonValueKind.Object)
        {
            yield return el;
        }
    }

    private static string GetStr(JsonElement el, string prop)
    {
        if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var val))
        {
            return val.ValueKind switch
            {
                JsonValueKind.String => val.GetString() ?? string.Empty,
                JsonValueKind.Number => val.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => string.Empty
            };
        }
        return string.Empty;
    }

    private static int GetInt(JsonElement el, string prop)
    {
        if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var val))
        {
            if (val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out int num))
                return num;
            if (val.ValueKind == JsonValueKind.String && int.TryParse(val.GetString(), out int parsed))
                return parsed;
        }
        return 0;
    }

    private static bool GetBool(JsonElement el, string prop)
    {
        if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var val))
        {
            if (val.ValueKind == JsonValueKind.True) return true;
            if (val.ValueKind == JsonValueKind.False) return false;
            if (val.ValueKind == JsonValueKind.Number) return val.GetInt32() != 0;
            if (val.ValueKind == JsonValueKind.String)
                return string.Equals(val.GetString(), "true", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    #region Native advapi32 / kernel32 P/Invoke

    private static readonly IntPtr HkeyCurrentUser = new(unchecked((int)0x80000001));
    private static readonly IntPtr HkeyLocalMachine = new(unchecked((int)0x80000002));
    private const int KeyRead = 0x20019;

    private static string? ReadRegString(IntPtr rootKey, string subKey, string valueName)
    {
        if (RegOpenKeyExW(rootKey, subKey, 0, KeyRead, out IntPtr hKey) != 0)
            return null;

        try
        {
            uint type = 0;
            uint size = 0;
            int querySize = RegQueryValueExW(hKey, valueName, IntPtr.Zero, ref type, null, ref size);
            if (querySize != 0 || size == 0 || size > 4096)
                return null;

            byte[] buffer = new byte[size];
            if (RegQueryValueExW(hKey, valueName, IntPtr.Zero, ref type, buffer, ref size) != 0)
                return null;

            if (type == 1 || type == 2) // REG_SZ or REG_EXPAND_SZ
                return Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0');

            return null;
        }
        finally
        {
            _ = RegCloseKey(hKey);
        }
    }

    public static int? ReadDeliveryOptimizationMode()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        int? policy = ReadRegDword(HkeyLocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode");
        if (policy.HasValue) return policy;

        int? cfg = ReadRegDword(HkeyLocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Config", "DODownloadMode");
        if (cfg.HasValue) return cfg;

        return ReadRegDword(HkeyLocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Settings", "DownloadMode");
    }

    private static int? ReadRegDword(IntPtr rootKey, string subKey, string valueName)
    {
        if (RegOpenKeyExW(rootKey, subKey, 0, KeyRead, out IntPtr hKey) != 0)
            return null;

        try
        {
            uint type = 0;
            uint size = 4;
            byte[] buffer = new byte[4];
            if (RegQueryValueExW(hKey, valueName, IntPtr.Zero, ref type, buffer, ref size) != 0)
                return null;

            if (type == 4 && size == 4) // REG_DWORD
                return BitConverter.ToInt32(buffer, 0);

            return null;
        }
        finally
        {
            _ = RegCloseKey(hKey);
        }
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        ref int tokenInformation,
        int tokenInformationLength,
        out int returnLength);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegOpenKeyExW(
        IntPtr hKey,
        string lpSubKey,
        uint ulOptions,
        int samDesired,
        out IntPtr phkResult);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegQueryValueExW(
        IntPtr hKey,
        string lpValueName,
        IntPtr lpReserved,
        ref uint lpType,
        byte[]? lpData,
        ref uint lpcbData);

    [DllImport("advapi32.dll")]
    private static extern int RegCloseKey(IntPtr hKey);

    #endregion
}
