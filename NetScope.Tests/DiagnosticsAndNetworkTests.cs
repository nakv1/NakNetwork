using System.Net;
using NetScope.Core.Diagnostics;
using NetScope.Core.Models;
using NetScope.Core.Network;
using NetScope.Core.Updates;
using Xunit;

namespace NetScope.Tests;

public sealed class DiagnosticsAndNetworkTests
{
    [Fact]
    public void WindowsSystemProbe_ParsesRussianAndEnglishPowerCfg()
    {
        string ruScheme = "GUID схемы питания: 381b4222-f694-41f0-9685-ff5bb260df2e  (Сбалансированная)";
        string ruQuery = """
            Текущий индекс настройки питания от сети: 0x00000000
            Текущий индекс настройки питания от батарей: 0x00000002
            """;

        var ruState = WindowsSystemProbe.ParsePowerCfgOutput(ruScheme, ruQuery);
        Assert.Equal("381b4222-f694-41f0-9685-ff5bb260df2e", ruState.ActiveSchemeGuid);
        Assert.Equal("Сбалансированная", ruState.ActiveSchemeName);
        Assert.Equal(0, ruState.AcSettingIndex);
        Assert.Equal(2, ruState.DcSettingIndex);

        string enScheme = "Power Scheme GUID: 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (High performance)";
        string enQuery = """
            Current AC Power Setting Index: 0x00000001
            Current DC Power Setting Index: 0x00000003
            """;

        var enState = WindowsSystemProbe.ParsePowerCfgOutput(enScheme, enQuery);
        Assert.Equal("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", enState.ActiveSchemeGuid);
        Assert.Equal(1, enState.AcSettingIndex);
        Assert.Equal(3, enState.DcSettingIndex);
    }

    [Fact]
    public void WindowsSystemProbe_ParsesTcpGlobalOutput()
    {
        string output = """
            Receive-Side Scaling State          : enabled
            Receive Window Auto-Tuning Level    : disabled
            ECN Capability                      : disabled
            Receive Segment Coalescing State    : enabled
            """;

        var tcp = WindowsSystemProbe.ParseTcpGlobalOutput(output);
        Assert.Equal("disabled", tcp.AutoTuningLevel);
        Assert.Equal("enabled", tcp.RssState);
        Assert.Equal("enabled", tcp.GlobalRscState);
        Assert.Equal("disabled", tcp.EcnCapability);
    }

    [Fact]
    public void SystemDiagnosticsEngine_DetectsRealBottlenecksAndBuildsAutoFixes()
    {
        var snapshot = new SystemDiagnosticsSnapshot
        {
            IsAdministrator = false,
            MachineName = "TEST-PC",
            ActiveWifiBand = WifiBand.Band24GHz,
            Adapters =
            [
                new NetworkAdapterInfo
                {
                    Name = "Беспроводная сеть",
                    Description = "Realtek 8821CE Wireless LAN 802.11ac PCI-E NIC",
                    IsUp = true,
                    IsWifi = true,
                    IsHardware = true
                },
                new NetworkAdapterInfo
                {
                    Name = "happ-xray",
                    Description = "Wintun Userspace Tunnel",
                    IsUp = true,
                    IsVpn = true,
                    IsVirtual = true
                }
            ],
            RscStates =
            [
                new AdapterRscState
                {
                    AdapterName = "Беспроводная сеть",
                    AdapterDescription = "Realtek 8821CE Wireless LAN 802.11ac PCI-E NIC",
                    IsWifi = true,
                    Ipv4Enabled = true,
                    Ipv6Enabled = true,
                    IsKnownProblematicChip = true
                }
            ],
            Bindings =
            [
                new AdapterBindingInfo
                {
                    AdapterName = "Беспроводная сеть",
                    ComponentId = "INSECURE_NPCAP_WIFI",
                    DisplayName = "Npcap Packet Driver (NPCAP) (Wi-Fi)",
                    Enabled = true,
                    IsKnownBottleneck = true
                }
            ],
            DefaultRoutes =
            [
                new DefaultRouteInfo
                {
                    InterfaceIndex = 37,
                    InterfaceAlias = "happ-xray",
                    NextHop = "0.0.0.0",
                    RouteMetric = 0,
                    InterfaceMetric = 0,
                    IsVpnOrTunnel = true
                },
                new DefaultRouteInfo
                {
                    InterfaceIndex = 14,
                    InterfaceAlias = "Беспроводная сеть",
                    NextHop = "192.168.0.1",
                    RouteMetric = 0,
                    InterfaceMetric = 35,
                    IsVpnOrTunnel = false
                }
            ],
            WifiPower = new WifiPowerState
            {
                ActiveSchemeGuid = "381b4222-f694-41f0-9685-ff5bb260df2e",
                ActiveSchemeName = "Сбалансированная",
                AcSettingIndex = 2,
                AcSettingLabel = "Среднее энергосбережение",
                DcSettingIndex = 3,
                DcSettingLabel = "Максимальное энергосбережение"
            },
            TcpGlobal = new TcpGlobalState { AutoTuningLevel = "disabled" },
            LocationPermission = new LocationPermissionState
            {
                SystemConsent = "Allow",
                UserConsent = "Allow",
                DesktopAppsConsent = "Deny",
                IsAllowedForWifiScan = false
            },
            Bluetooth = new BluetoothAdapterState
            {
                HasActiveBluetooth = true,
                ActiveAdapters = ["Realtek Bluetooth Adapter"],
                IsSingleAntennaWifiCombo = true,
                ActiveWifiBand = WifiBand.Band24GHz
            }
        };

        var report = SystemDiagnosticsEngine.Evaluate(snapshot);

        Assert.Contains(report.Checks, c => c.Category == DiagnosticCategory.Rsc && c.Severity == DiagnosticSeverity.Critical && c.CanAutoFix);
        Assert.Contains(report.Checks, c => c.Category == DiagnosticCategory.AdapterBindings && c.Severity == DiagnosticSeverity.Critical && c.CanAutoFix);
        Assert.Contains(report.Checks, c => c.Category == DiagnosticCategory.Power && c.Severity == DiagnosticSeverity.Warning && c.CanAutoFix);
        Assert.Contains(report.Checks, c => c.Category == DiagnosticCategory.Bluetooth && c.Severity == DiagnosticSeverity.Warning);
        Assert.Contains(report.Checks, c => c.Category == DiagnosticCategory.VpnAndRoutes && c.Severity == DiagnosticSeverity.Warning);
        Assert.Contains(report.Checks, c => c.Category == DiagnosticCategory.TcpStack && c.Severity == DiagnosticSeverity.Warning && c.CanAutoFix);
        Assert.Contains(report.Checks, c => c.Category == DiagnosticCategory.Location && c.Severity == DiagnosticSeverity.Warning);
        Assert.Equal(4, report.AvailableFixes.Count);
        Assert.True(report.HealthScore <= 30);
    }

    [Fact]
    public void SystemDiagnosticsEngine_ReportsFullHealth_WhenSystemIsClean()
    {
        var snapshot = new SystemDiagnosticsSnapshot
        {
            ActiveWifiBand = WifiBand.Band5GHz,
            Adapters =
            [
                new NetworkAdapterInfo
                {
                    Name = "Wi-Fi",
                    Description = "Realtek 8821CE Wireless LAN",
                    IsUp = true,
                    IsWifi = true,
                    IsHardware = true
                }
            ],
            RscStates =
            [
                new AdapterRscState { AdapterName = "Wi-Fi", IsWifi = true, Ipv4Enabled = false, Ipv6Enabled = false }
            ],
            Bindings = [],
            DefaultRoutes =
            [
                new DefaultRouteInfo { InterfaceAlias = "Wi-Fi", NextHop = "192.168.0.1", InterfaceMetric = 35 }
            ],
            WifiPower = new WifiPowerState
            {
                ActiveSchemeGuid = "381b4222-f694-41f0-9685-ff5bb260df2e",
                ActiveSchemeName = "Сбалансированная",
                AcSettingIndex = 0,
                AcSettingLabel = "Максимальная производительность",
                DcSettingIndex = 0,
                DcSettingLabel = "Максимальная производительность"
            },
            TcpGlobal = new TcpGlobalState { AutoTuningLevel = "normal" },
            LocationPermission = new LocationPermissionState { IsAllowedForWifiScan = true },
            Bluetooth = new BluetoothAdapterState { HasActiveBluetooth = false }
        };

        var report = SystemDiagnosticsEngine.Evaluate(snapshot);

        Assert.Equal(100, report.HealthScore);
        Assert.Empty(report.AvailableFixes);
        Assert.All(report.Checks, c => Assert.Equal(DiagnosticSeverity.Ok, c.Severity));
    }

    [Fact]
    public async Task FixManager_EnforcesAdmin_SavesSnapshot_AndRestoresExactPreviousState()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "NetScopeTests_" + Guid.NewGuid().ToString("N"));
        try
        {
            var fakeExec = new FakeCommandExecutor();
            var nonAdminManager = new FixManager(fakeExec, tempDir, () => false);

            var rscFix = new FixActionDescriptor
            {
                Id = "disable-rsc:Беспроводная сеть",
                Title = "Отключить RSC на «Беспроводная сеть»",
                ActionType = FixActionType.DisableAdapterRsc,
                TargetAdapter = "Беспроводная сеть",
                RequiresAdmin = true
            };

            // Без прав администратора команда не выполняется
            var denied = await nonAdminManager.ApplyFixAsync(rscFix);
            Assert.False(denied.Success);
            Assert.True(denied.RequiresAdmin);
            Assert.Empty(fakeExec.ExecutedScripts);

            // С правами администратора: снимаем состояние «До» (IPv4=true, IPv6=false), применяем и откатываем
            fakeExec.NextPowerShellResults.Enqueue(new CommandResult(0, """{"IPv4Enabled":true,"IPv6Enabled":false}""", ""));
            fakeExec.NextPowerShellResults.Enqueue(new CommandResult(0, "", "")); // Disable-NetAdapterRsc
            fakeExec.NextPowerShellResults.Enqueue(new CommandResult(0, "", "")); // Rollback

            var adminManager = new FixManager(fakeExec, tempDir, () => true);
            var applied = await adminManager.ApplyFixAsync(rscFix);

            Assert.True(applied.Success);
            Assert.NotNull(applied.SnapshotId);
            Assert.True(File.Exists(adminManager.JournalPath));

            var snapshots = adminManager.GetSnapshots();
            Assert.Single(snapshots);
            Assert.Equal("True", snapshots[0].PreviousState["IPv4Enabled"]);
            Assert.Equal("False", snapshots[0].PreviousState["IPv6Enabled"]);
            Assert.False(snapshots[0].IsRolledBack);

            var rolledBack = await adminManager.RollbackAsync("last");
            Assert.True(rolledBack.Success);

            string rollbackScript = fakeExec.ExecutedScripts[^1];
            Assert.Contains("Enable-NetAdapterRsc -Name 'Беспроводная сеть' -IPv4", rollbackScript);
            Assert.Contains("Disable-NetAdapterRsc -Name 'Беспроводная сеть' -IPv6", rollbackScript);

            var afterRollback = adminManager.GetSnapshots();
            Assert.True(afterRollback[0].IsRolledBack);
            Assert.NotNull(afterRollback[0].RolledBackUtc);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void DnsBenchmark_BuildsQueryAndParsesCompressedResponse()
    {
        ushort txId = 0x4A2B;
        byte[] query = DnsBenchmark.BuildDnsQueryPacket("example.com", txId);

        Assert.True(query.Length > 12);
        Assert.Equal(0x4A, query[0]);
        Assert.Equal(0x2B, query[1]);

        // Формируем валидный DNS-ответ с одним A-ответом 93.184.216.34 и сжатым указателем 0xC0 0x0C
        var response = new List<byte>(query);
        response[2] = 0x81; // QR=1, RD=1
        response[3] = 0x80; // RA=1, RCODE=0
        response[7] = 0x01; // ANCOUNT=1
        response.AddRange([0xC0, 0x0C]); // Name pointer -> offset 12
        response.AddRange([0x00, 0x01]); // TYPE A
        response.AddRange([0x00, 0x01]); // CLASS IN
        response.AddRange([0x00, 0x00, 0x00, 0x3C]); // TTL 60
        response.AddRange([0x00, 0x04]); // RDLENGTH 4
        response.AddRange([93, 184, 216, 34]); // 93.184.216.34

        var (valid, rcode, ips) = DnsBenchmark.ParseDnsResponse(response.ToArray(), txId);
        Assert.True(valid);
        Assert.Equal(0, rcode);
        Assert.Single(ips);
        Assert.Equal("93.184.216.34", ips[0]);

        // Неверный Transaction ID отклоняется
        var (wrongValid, _, _) = DnsBenchmark.ParseDnsResponse(response.ToArray(), 0x1111);
        Assert.False(wrongValid);
    }

    [Fact]
    public void MtrTracer_ComputesJitterAndDistinguishesIcmpRateLimiting()
    {
        double? jitter = MtrTracer.ComputeJitter([10.0, 14.0, 12.0, 18.0]);
        // |14-10|=4, |12-14|=2, |18-12|=6 -> avg = 4.0
        Assert.Equal(4.0, jitter);

        var hopsWithRateLimit = new List<MtrHopStat>
        {
            new() { Hop = 1, IpAddress = "192.168.0.1", Sent = 5, Received = 5, AvgMs = 2.1 },
            new() { Hop = 2, IpAddress = "10.0.0.1", Sent = 5, Received = 2, AvgMs = 15.0 }, // 60% loss на промежуточном узле
            new() { Hop = 3, IpAddress = "1.1.1.1", Sent = 5, Received = 5, AvgMs = 24.0, JitterMs = 1.2, IsDestination = true }
        };

        string verdict = MtrTracer.EvaluateVerdict(hopsWithRateLimit, reachedDestination: true);
        Assert.Contains("Маршрут стабильный", verdict);
        Assert.Contains("ограничение ICMP", verdict);

        var hopsWithRouterLoss = new List<MtrHopStat>
        {
            new() { Hop = 1, IpAddress = "192.168.0.1", Sent = 5, Received = 3, AvgMs = 12.0 },
            new() { Hop = 2, IpAddress = "1.1.1.1", Sent = 5, Received = 3, AvgMs = 30.0, IsDestination = true }
        };

        string routerVerdict = MtrTracer.EvaluateVerdict(hopsWithRouterLoss, reachedDestination: true);
        Assert.Contains("первом узле", routerVerdict);

        var hopsWithVpnLocalIcmp = new List<MtrHopStat>
        {
            new() { Hop = 1, IpAddress = "1.1.1.1", Sent = 3, Received = 3, MinMs = 0.8, AvgMs = 1.2, IsDestination = true }
        };

        string vpnVerdict = MtrTracer.EvaluateVerdict(hopsWithVpnLocalIcmp, reachedDestination: true);
        Assert.Contains("VPN/TUN", vpnVerdict);
    }

    [Fact]
    public void LanScanner_CalculatesSubnetRangeAndCapsLargeNetworksTo24()
    {
        var (cidr24, hosts24, _, _) = LanScanner.CalculateScanRange(
            IPAddress.Parse("192.168.0.177"),
            IPAddress.Parse("255.255.255.0"));

        Assert.Equal("192.168.0.0/24", cidr24);
        Assert.Equal(253, hosts24.Count); // 254 - 1 (локальный IP)
        Assert.DoesNotContain(IPAddress.Parse("192.168.0.177"), hosts24);
        Assert.Contains(IPAddress.Parse("192.168.0.1"), hosts24);

        var (cidr16, hosts16, _, _) = LanScanner.CalculateScanRange(
            IPAddress.Parse("10.20.30.40"),
            IPAddress.Parse("255.255.0.0"));

        Assert.Equal("10.20.0.0/16", cidr16);
        Assert.Equal(253, hosts16.Count); // Безопасное ограничение /24 вокруг локального IP
    }

    [Fact]
    public void BufferbloatTester_GradesLatencyIncreaseAccurately()
    {
        Assert.Equal("A+", BufferbloatTester.GradeLatencyIncrease(3.2).Grade);
        Assert.Equal("A", BufferbloatTester.GradeLatencyIncrease(18.5).Grade);
        Assert.Equal("B", BufferbloatTester.GradeLatencyIncrease(45.0).Grade);
        Assert.Equal("C", BufferbloatTester.GradeLatencyIncrease(120.0).Grade);
        Assert.Equal("D", BufferbloatTester.GradeLatencyIncrease(280.0).Grade);
        Assert.Equal("F", BufferbloatTester.GradeLatencyIncrease(520.0).Grade);
    }

    [Fact]
    public void NetworkProcessMonitor_AggregatesAndSortsActiveApps()
    {
        var entries = new List<NetworkConnectionEntry>
        {
            new() { Protocol = "TCP", LocalAddress = "192.168.0.177", LocalPort = 51000, RemoteAddress = "142.250.74.46", RemotePort = 443, State = "ESTABLISHED", ProcessId = 100 },
            new() { Protocol = "TCP", LocalAddress = "192.168.0.177", LocalPort = 51001, RemoteAddress = "1.1.1.1", RemotePort = 443, State = "ESTABLISHED", ProcessId = 100 },
            new() { Protocol = "TCP", LocalAddress = "127.0.0.1", LocalPort = 52000, RemoteAddress = "127.0.0.1", RemotePort = 9000, State = "ESTABLISHED", ProcessId = 150 },
            new() { Protocol = "TCP", LocalAddress = "127.0.0.1", LocalPort = 52001, RemoteAddress = "127.0.0.1", RemotePort = 9001, State = "ESTABLISHED", ProcessId = 150 },
            new() { Protocol = "TCP", LocalAddress = "127.0.0.1", LocalPort = 52002, RemoteAddress = "127.0.0.1", RemotePort = 9002, State = "ESTABLISHED", ProcessId = 150 },
            new() { Protocol = "UDP", LocalAddress = "0.0.0.0", LocalPort = 5353, RemoteAddress = "*", State = "UDP", ProcessId = 200 },
            new() { Protocol = "TCP", LocalAddress = "0.0.0.0", LocalPort = 8080, RemoteAddress = "0.0.0.0", State = "LISTEN", ProcessId = 300 }
        };

        (string Name, string Path) Resolver(int pid) => pid switch
        {
            100 => ("chrome", @"C:\Program Files\Google\Chrome\chrome.exe"),
            150 => ("localipc", @"C:\app\localipc.exe"),
            200 => ("discord", @"C:\Users\nak\AppData\Local\Discord\discord.exe"),
            300 => ("myserver", @"C:\srv\myserver.exe"),
            _ => ("unknown", "")
        };

        var activeOnly = NetworkProcessMonitor.AggregateConnections(entries, Resolver, includeListeningOnly: false);
        Assert.Equal(3, activeOnly.Count);
        Assert.Equal("chrome", activeOnly[0].ProcessName); // внешние соединения важнее локального 127.0.0.1
        Assert.Equal(2, activeOnly[0].ExternalConnections);
        Assert.Equal(2, activeOnly[0].EstablishedConnections);
        Assert.Equal(2, activeOnly[0].UniqueRemoteHostsCount);
        Assert.Equal("localipc", activeOnly[1].ProcessName);
        Assert.Equal(0, activeOnly[1].ExternalConnections);

        var withListening = NetworkProcessMonitor.AggregateConnections(entries, Resolver, includeListeningOnly: true);
        Assert.Equal(4, withListening.Count);
        Assert.Contains(withListening, a => a.ProcessName == "myserver" && a.ListeningPorts.Contains(8080));
    }

    [Fact]
    public void NetworkEventLogAnalyzer_ClassifiesNcsiDns_VBoxDriver_AndPortExhaustion()
    {
        string raw = """
            [
              {"t":"29.12 17:07:29","src":"NCSI","id":4042,"msg":"Изменение возможности: Локальная, ChangeReason: SuspectDnsProbeFailed"},
              {"t":"29.12 14:28:43","src":"VBoxNetLwf","id":12,"msg":"Драйвер обнаружил внутреннюю ошибку драйвера"},
              {"t":"29.12 16:10:38","src":"Tcpip","id":4266,"msg":"Не удалось выделить UDP-порт"}
            ]
            """;

        var rep = new NetworkEventsReport();
        NetworkEventLogAnalyzer.ParseEventsJson(raw, rep);

        Assert.Equal(1, rep.DnsProbeFailuresCount);
        Assert.Equal(1, rep.DriverErrorsCount);
        Assert.Equal(1, rep.PortExhaustionCount);
        Assert.Equal(3, rep.Events.Count);
        Assert.Contains("NCSI", rep.Summary);
        Assert.True(DnsConfigService.IsValidIpv4("1.1.1.1"));
        Assert.False(DnsConfigService.IsValidIpv4("999.1.1.1"));
    }

    [Fact]
    public void NetworkEventLogAnalyzer_SortsAcrossMonthAndYearBoundariesChronologically()
    {
        string raw = """
            [
              {"t":"31.12 23:55:00","ts":"2026-12-31T20:55:00.0000000Z","src":"VBoxNetLwf","id":12,"msg":"Драйвер обнаружил внутреннюю ошибку драйвера"},
              {"t":"01.01 00:05:00","ts":"2027-01-01T21:05:00.0000000Z","src":"NCSI","id":4042,"msg":"ChangeReason: SuspectDnsProbeFailed"}
            ]
            """;

        var rep = new NetworkEventsReport();
        NetworkEventLogAnalyzer.ParseEventsJson(raw, rep);

        Assert.Equal(2, rep.Events.Count);
        Assert.Equal("01.01 00:05:00", rep.Events[0].TimestampLocal);
        Assert.Equal("31.12 23:55:00", rep.Events[1].TimestampLocal);
    }

    [Fact]
    public void DnsConfigService_DetectsManualCustomDnsVsDhcpCorrectly()
    {
        // Ручной DNS провайдера/корпоративный (NameServer не пустой) - не должен считаться Авто (DHCP)
        var (isDhcpManual, presetManual, _) = DnsConfigService.ResolveDnsMode(["77.88.8.2"], "77.88.8.2");
        Assert.False(isDhcpManual);
        Assert.Equal("custom", presetManual);

        // Пустой NameServer + роутерный DNS -> настоящий Авто (DHCP)
        var (isDhcpAuto, presetAuto, _) = DnsConfigService.ResolveDnsMode(["192.168.0.1"], null);
        Assert.True(isDhcpAuto);
        Assert.Equal("dhcp", presetAuto);

        // Известный пресет Cloudflare
        var (isDhcpCf, presetCf, nameCf) = DnsConfigService.ResolveDnsMode(["1.1.1.1", "1.0.0.1"], "1.1.1.1,1.0.0.1");
        Assert.False(isDhcpCf);
        Assert.Equal("cloudflare", presetCf);
        Assert.Equal("Cloudflare", nameCf);
    }

    [Fact]
    public void AppUpdateService_ParsesLatestRelease_ComparesVersions_AndExtractsNotes()
    {
        string releaseJson = """
            {
              "tag_name": "v1.1.0",
              "html_url": "https://github.com/nakv1/NakNetwork/releases/tag/v1.1.0",
              "body": "## Обновление\n- **Английский язык:** полная локализация RU / EN.\n- Двойной график `Роутер vs Интернет`.\n",
              "assets": [
                { "name": "NakNetwork.exe", "browser_download_url": "https://github.com/nakv1/NakNetwork/releases/download/v1.1.0/NakNetwork.exe" },
                { "name": "NakNetwork.exe.sha256", "browser_download_url": "https://github.com/nakv1/NakNetwork/releases/download/v1.1.0/NakNetwork.exe.sha256" }
              ]
            }
            """;

        var newer = AppUpdateService.ParseLatestReleaseJson(releaseJson, "1.0.1", canSelfUpdate: true);
        Assert.True(newer.Checked);
        Assert.True(newer.Available);
        Assert.Equal("1.0.1", newer.CurrentVersion);
        Assert.Equal("1.1.0", newer.LatestVersion);
        Assert.EndsWith("NakNetwork.exe", newer.ExeDownloadUrl);
        Assert.EndsWith("NakNetwork.exe.sha256", newer.ShaDownloadUrl);
        Assert.Equal(2, newer.ReleaseNotes.Count);
        Assert.Equal("Английский язык: полная локализация RU / EN.", newer.ReleaseNotes[0]);

        var same = AppUpdateService.ParseLatestReleaseJson(releaseJson, "1.1.0", canSelfUpdate: true);
        Assert.True(same.Checked);
        Assert.False(same.Available);
    }

    [Fact]
    public void SystemDiagnosticsEngine_DetectsDeliveryOptimizationP2P_AndDualPingVerdictWorks()
    {
        var snap = new SystemDiagnosticsSnapshot
        {
            DeliveryOptimizationMode = 3 // LAN + Internet P2P
        };

        var report = SystemDiagnosticsEngine.Evaluate(snap);
        var doCheck = report.Checks.FirstOrDefault(c => c.Id == "delivery-optimization-p2p");
        Assert.NotNull(doCheck);
        Assert.Equal(DiagnosticSeverity.Warning, doCheck!.Severity);
        Assert.True(doCheck.CanAutoFix);
        Assert.Equal("disable-delivery-p2p", doCheck.FixId);

        // Dual ping verdicts: flat router + spiking internet -> ISP; spiking both -> Wi-Fi/Router
        var (ispCode, _) = LivePingMonitor.EvaluateDualPingVerdict([1.5, 2.0, 1.8, 2.1], [20, 22, 135, 21], 0, 0);
        Assert.Equal("isp", ispCode);

        var (wifiCode, _) = LivePingMonitor.EvaluateDualPingVerdict([2, 3, 95, 2], [22, 24, 120, 23], 0, 0);
        Assert.Equal("wifi", wifiCode);

        var (okCode, _) = LivePingMonitor.EvaluateDualPingVerdict([1.5, 1.8, 2.0, 1.9], [21, 22, 23, 21], 0, 0);
        Assert.Equal("ok", okCode);
    }

    private sealed class FakeCommandExecutor : ICommandExecutor
    {
        public Queue<CommandResult> NextPowerShellResults { get; } = new();
        public List<string> ExecutedScripts { get; } = new();

        public Task<CommandResult> RunPowerShellAsync(string script, int timeoutMs = 15000, CancellationToken ct = default)
        {
            ExecutedScripts.Add(script);
            var res = NextPowerShellResults.Count > 0
                ? NextPowerShellResults.Dequeue()
                : new CommandResult(0, "", "");
            return Task.FromResult(res);
        }

        public Task<CommandResult> RunExecutableAsync(string fileName, string arguments, int timeoutMs = 15000, CancellationToken ct = default)
        {
            ExecutedScripts.Add($"{fileName} {arguments}");
            return Task.FromResult(new CommandResult(0, "", ""));
        }
    }
}
