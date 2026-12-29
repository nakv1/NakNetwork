using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NetScope.Core.Diagnostics;

namespace NetScope.Core.Network;

public sealed class AdapterDnsState
{
    public string AdapterName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsUp { get; set; }
    public bool IsVpn { get; set; }
    public bool IsVirtual { get; set; }
    public bool IsDhcp { get; set; }
    public List<string> DnsServers { get; set; } = new();
    public string ActivePresetId { get; set; } = "dhcp";
    public string ActivePresetName { get; set; } = "Авто (DHCP)";
}

public sealed class DnsApplyResult
{
    public bool Success { get; set; }
    public bool RequiresAdmin { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<string> UpdatedAdapters { get; set; } = new();
    public List<AdapterDnsState> CurrentStates { get; set; } = new();
}

/// <summary>
/// Чтение текущих DNS-настроек адаптеров и безопасное переключение DNS в 1 клик
/// (с защитой VPN-адаптеров по умолчанию и возвратом в DHCP).
/// </summary>
public sealed class DnsConfigService
{
    private static readonly (string Id, string Name, string Primary, string Secondary)[] Presets =
    [
        ("cloudflare", "Cloudflare", "1.1.1.1", "1.0.0.1"),
        ("google", "Google", "8.8.8.8", "8.8.4.4"),
        ("yandex", "Яндекс.DNS", "77.88.8.8", "77.88.8.1"),
        ("opendns", "OpenDNS", "208.67.222.222", "208.67.220.220"),
        ("quad9", "Quad9", "9.9.9.9", "149.112.112.112"),
        ("adguard", "AdGuard DNS", "94.140.14.14", "94.140.15.15")
    ];

    private readonly ICommandExecutor _executor;
    private readonly Func<bool> _isAdmin;

    public DnsConfigService(ICommandExecutor? executor = null, Func<bool>? isAdminProvider = null)
    {
        _executor = executor ?? new WindowsCommandExecutor();
        _isAdmin = isAdminProvider ?? WindowsSystemProbe.IsAdministrator;
    }

    public List<AdapterDnsState> GetAdapterDnsStates()
    {
        var list = new List<AdapterDnsState>();

        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up)
                continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback)
                continue;

            bool isVpn = WindowsSystemProbe.LooksLikeVpnOrTunnel(ni.Name, ni.Description);
            bool isVirtual = WindowsSystemProbe.LooksLikeVirtualAdapter(ni.Name, ni.Description);
            if (isVirtual && !isVpn)
                continue;

            if (!ni.Supports(NetworkInterfaceComponent.IPv4))
                continue;

            IPInterfaceProperties ipProps;
            try
            {
                ipProps = ni.GetIPProperties();
            }
            catch
            {
                continue;
            }

            var ipv4Dns = ipProps.DnsAddresses
                .Where(d => d.AddressFamily == AddressFamily.InterNetwork)
                .Select(d => d.ToString())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            IPv4InterfaceProperties? ipv4Props = null;
            try
            {
                ipv4Props = ipProps.GetIPv4Properties();
            }
            catch
            {
                // На части виртуальных/VPN-интерфейсов IPv4Properties может быть недоступен.
            }

            bool hasGateway = ipProps.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork);
            if (!hasGateway && ipv4Dns.Count == 0 && !isVpn)
                continue;

            string primary = ipv4Dns.FirstOrDefault() ?? string.Empty;
            var matched = Presets.FirstOrDefault(p =>
                string.Equals(p.Primary, primary, StringComparison.OrdinalIgnoreCase)
                || string.Equals(p.Secondary, primary, StringComparison.OrdinalIgnoreCase));

            bool looksLikeRouterDns = primary.StartsWith("192.168.", StringComparison.Ordinal)
                || primary.StartsWith("10.", StringComparison.Ordinal)
                || primary.StartsWith("172.", StringComparison.Ordinal)
                || string.IsNullOrEmpty(primary);

            bool dhcpFlag = OperatingSystem.IsWindows() && ipv4Props != null ? ipv4Props.IsDhcpEnabled : true;
            bool isDhcp = string.IsNullOrEmpty(matched.Id) && (looksLikeRouterDns || dhcpFlag);

            string presetId = !string.IsNullOrEmpty(matched.Id)
                ? matched.Id
                : (isDhcp ? "dhcp" : "custom");

            string presetName = !string.IsNullOrEmpty(matched.Name)
                ? matched.Name
                : (isDhcp ? "Авто (DHCP)" : "Свой DNS");

            list.Add(new AdapterDnsState
            {
                AdapterName = ni.Name,
                Description = ni.Description,
                IsUp = true,
                IsVpn = isVpn,
                IsVirtual = isVirtual,
                IsDhcp = isDhcp,
                DnsServers = ipv4Dns,
                ActivePresetId = presetId,
                ActivePresetName = presetName
            });
        }

        return list
            .OrderBy(a => a.IsVpn ? 1 : 0)
            .ThenBy(a => a.AdapterName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<DnsApplyResult> ApplyDnsAsync(
        string presetId,
        string targetScope = "active-non-vpn",
        string? customPrimary = null,
        string? customSecondary = null,
        CancellationToken ct = default)
    {
        if (!_isAdmin())
        {
            return new DnsApplyResult
            {
                Success = false,
                RequiresAdmin = true,
                Message = "Для смены DNS-сервера нужны права администратора.",
                CurrentStates = GetAdapterDnsStates()
            };
        }

        var states = GetAdapterDnsStates();
        List<AdapterDnsState> targets;

        if (string.Equals(targetScope, "active-non-vpn", StringComparison.OrdinalIgnoreCase))
        {
            targets = states.Where(s => !s.IsVpn).ToList();
        }
        else if (string.Equals(targetScope, "all-active", StringComparison.OrdinalIgnoreCase))
        {
            targets = states.ToList();
        }
        else
        {
            targets = states.Where(s => string.Equals(s.AdapterName, targetScope, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (targets.Count == 0)
        {
            return new DnsApplyResult
            {
                Success = false,
                Message = "Не найдено подходящих активных адаптеров для применения DNS.",
                CurrentStates = states
            };
        }

        bool isReset = string.Equals(presetId, "dhcp", StringComparison.OrdinalIgnoreCase);
        var serversToSet = new List<string>();
        string label = "Автоматически (DHCP)";

        if (!isReset)
        {
            if (string.Equals(presetId, "custom", StringComparison.OrdinalIgnoreCase))
            {
                if (!IsValidIpv4(customPrimary))
                {
                    return new DnsApplyResult
                    {
                        Success = false,
                        Message = "Укажи корректный основной IPv4-адрес DNS (например 1.1.1.1).",
                        CurrentStates = states
                    };
                }
                serversToSet.Add(customPrimary!.Trim());
                if (!string.IsNullOrWhiteSpace(customSecondary))
                {
                    if (!IsValidIpv4(customSecondary))
                    {
                        return new DnsApplyResult
                        {
                            Success = false,
                            Message = "Некорректный запасной IPv4-адрес DNS.",
                            CurrentStates = states
                        };
                    }
                    serversToSet.Add(customSecondary.Trim());
                }
                label = $"Свой DNS ({string.Join(" / ", serversToSet)})";
            }
            else
            {
                var found = Presets.FirstOrDefault(p => string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase));
                if (string.IsNullOrEmpty(found.Id))
                {
                    return new DnsApplyResult
                    {
                        Success = false,
                        Message = $"Неизвестный DNS-профиль: {presetId}",
                        CurrentStates = states
                    };
                }
                serversToSet.Add(found.Primary);
                serversToSet.Add(found.Secondary);
                label = $"{found.Name} ({found.Primary} / {found.Secondary})";
            }
        }

        var scriptLines = new List<string> { "$ErrorActionPreference = 'Stop'" };
        var updatedNames = new List<string>();

        foreach (var adapter in targets)
        {
            string escaped = adapter.AdapterName.Replace("'", "''");
            if (isReset)
            {
                scriptLines.Add($"Set-DnsClientServerAddress -InterfaceAlias '{escaped}' -ResetServerAddresses");
            }
            else
            {
                string addrArray = string.Join(",", serversToSet.Select(ip => $"'{ip}'"));
                scriptLines.Add($"Set-DnsClientServerAddress -InterfaceAlias '{escaped}' -ServerAddresses @({addrArray})");
            }
            updatedNames.Add(adapter.AdapterName);
        }

        scriptLines.Add("ipconfig /flushdns | Out-Null");

        var cmd = await _executor.RunPowerShellAsync(string.Join("\n", scriptLines), timeoutMs: 15000, ct).ConfigureAwait(false);
        if (cmd.ExitCode != 0)
        {
            return new DnsApplyResult
            {
                Success = false,
                Message = $"Не удалось применить DNS: {(string.IsNullOrWhiteSpace(cmd.StandardError) ? cmd.StandardOutput : cmd.StandardError)}",
                CurrentStates = GetAdapterDnsStates()
            };
        }

        return new DnsApplyResult
        {
            Success = true,
            Message = $"Установлено {label} для: {string.Join(", ", updatedNames)} (кэш DNS очищен).",
            UpdatedAdapters = updatedNames,
            CurrentStates = GetAdapterDnsStates()
        };
    }

    public static bool IsValidIpv4(string? ip)
        => !string.IsNullOrWhiteSpace(ip)
            && IPAddress.TryParse(ip.Trim(), out var parsed)
            && parsed.AddressFamily == AddressFamily.InterNetwork;
}
