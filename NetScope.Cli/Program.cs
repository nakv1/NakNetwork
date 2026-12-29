using System.Text;
using System.Text.Json;
using NetScope.Core.Diagnostics;
using NetScope.Core.Models;
using NetScope.Core.Network;
using NetScope.Core.Wifi;

Console.OutputEncoding = Encoding.UTF8;

var jsonOptions = new JsonSerializerOptions { WriteIndented = true };

string command = "wifi";
string[] cmdArgs = args;

if (args.Length > 0 && !args[0].StartsWith("-", StringComparison.Ordinal))
{
    command = args[0].ToLowerInvariant();
    cmdArgs = args[1..];
}
else if (args.Contains("--help", StringComparer.OrdinalIgnoreCase) || args.Contains("-h", StringComparer.OrdinalIgnoreCase))
{
    command = "help";
}

bool asJson = cmdArgs.Contains("--json", StringComparer.OrdinalIgnoreCase);

switch (command)
{
    case "help":
    case "-h":
    case "--help":
        PrintHelp();
        return;

    case "wifi":
        RunWifi(cmdArgs, asJson, jsonOptions);
        return;

    case "diagnose":
        await RunDiagnoseAsync(asJson, jsonOptions);
        return;

    case "fix":
        await RunFixAsync(cmdArgs, asJson, jsonOptions);
        return;

    case "mtr":
        await RunMtrAsync(cmdArgs, asJson, jsonOptions);
        return;

    case "dns":
        await RunDnsAsync(cmdArgs, asJson, jsonOptions);
        return;

    case "lan":
        await RunLanAsync(cmdArgs, asJson, jsonOptions);
        return;

    case "bufferbloat":
        await RunBufferbloatAsync(cmdArgs, asJson, jsonOptions);
        return;

    case "apps":
        await RunAppsAsync(cmdArgs, asJson, jsonOptions);
        return;

    case "report":
        await RunReportAsync(cmdArgs, jsonOptions);
        return;

    default:
        Console.WriteLine($"Неизвестная команда: {command}");
        Console.WriteLine();
        PrintHelp();
        Environment.ExitCode = 1;
        return;
}

static void PrintHelp()
{
    Console.WriteLine("NetScope CLI - диагностика Wi-Fi и сети Windows");
    Console.WriteLine();
    Console.WriteLine("Команды:");
    Console.WriteLine("  wifi [--active] [--allow-dfs] [--json]               Сканирование Wi-Fi и советник каналов (по умолчанию)");
    Console.WriteLine("  diagnose [--json]                                    Системная диагностика ПК (RSC, фильтры, питание, VPN, TCP)");
    Console.WriteLine("  fix [--list] [--snapshots] [--apply <id>] [--rollback <id|last>] [--json]");
    Console.WriteLine("                                                       Просмотр, применение и откат безопасных исправлений");
    Console.WriteLine("  mtr [host] [--hops 20] [--rounds 5] [--no-dns] [--json]");
    Console.WriteLine("                                                       Живая трассировка MTR (по умолчанию 1.1.1.1)");
    Console.WriteLine("  dns [--domain example.com] [--rounds 3] [--json]     DNS-бенчмарк (текущий DNS, Cloudflare, Google, Quad9, Яндекс)");
    Console.WriteLine("  lan [--no-ping] [--no-dns] [--json]                  Сканер устройств в локальной сети (ARP/ICMP + OUI)");
    Console.WriteLine("  bufferbloat [--host 1.1.1.1] [--seconds 6] [--streams 3] [--json]");
    Console.WriteLine("                                                       Тест просадки пинга под нагрузкой (Bufferbloat)");
    Console.WriteLine("  apps [--all] [--sample-ms 600] [--json]              Список программ, использующих сеть сейчас");
    Console.WriteLine("  report [--out netscope-report.json] [--active]       Экспорт сводного сетевого отчёта в JSON-файл");
}

static void RunWifi(string[] cmdArgs, bool asJson, JsonSerializerOptions jsonOptions)
{
    bool activeScan = cmdArgs.Contains("--active", StringComparer.OrdinalIgnoreCase);
    bool allowDfs = cmdArgs.Contains("--allow-dfs", StringComparer.OrdinalIgnoreCase);

    var scanner = new WlanApiScanner();
    var scan = scanner.Scan(triggerActiveScan: activeScan);

    var advice = ChannelAdvisor.Analyze(
        scan.Networks,
        new ChannelAdviceOptions
        {
            SmartHomeCompatibilityMode = !allowDfs,
            ConnectedBssid = scan.Interfaces.FirstOrDefault(i => !string.IsNullOrEmpty(i.ConnectedBssid))?.ConnectedBssid
        });

    if (asJson)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { scan, advice }, jsonOptions));
        return;
    }

    Console.WriteLine("============================================================");
    Console.WriteLine("  NetScope CLI - Нативный Wi-Fi анализатор и советник");
    Console.WriteLine("============================================================");

    if (scan.LocationPermissionDenied)
        Console.WriteLine("[!] Windows заблокировала доступ к Wi-Fi (проверь Местоположение в Параметрах).");

    if (!string.IsNullOrEmpty(scan.ErrorMessage))
        Console.WriteLine($"[Ошибка] {scan.ErrorMessage}");

    foreach (var iface in scan.Interfaces)
    {
        Console.WriteLine($"Адаптер: {iface.Description}");
        Console.WriteLine($"  Статус: {iface.State} | Сеть: {iface.ConnectedSsid} ({iface.ConnectedBssid})");
        Console.WriteLine($"  Канал: {iface.Channel} | Сигнал: {iface.SignalQuality}% | Линк: RX {iface.RxRateMbps} / TX {iface.TxRateMbps} Мбит/с | {iface.PhyType}");
    }

    Console.WriteLine();
    Console.WriteLine($"Найдено точек доступа: {scan.Networks.Count}");
    Console.WriteLine($"{"SSID",-24} {"BSSID",-18} {"RSSI",5} {"Кач",4} {"Диап",5} {"Кан",4} {"Шир",5} {"Диапазон",9} {"Стандарт",-15} {"Стр",3} {"Защита",-20} {"Производитель"}");
    Console.WriteLine(new string('-', 138));

    foreach (var n in scan.Networks)
    {
        string ssid = n.IsHidden ? "<Скрытая>" : n.Ssid;
        if (ssid.Length > 23) ssid = ssid[..20] + "...";
        string mark = n.IsConnected ? "*" : (n.IsOwnCompanionDevice ? "+" : " ");
        string bandStr = n.Band switch
        {
            WifiBand.Band24GHz => "2.4G",
            WifiBand.Band5GHz => "5G",
            WifiBand.Band6GHz => "6G",
            _ => "?"
        };
        string modelSuffix = string.IsNullOrWhiteSpace(n.RouterModel) ? "" : $" [{n.RouterModel}]";
        string secFlag = n.Security is "Open" or "WEP" ? "!" : (n.WpsConfigured == true ? " (WPS)" : "");
        Console.WriteLine(
            $"{mark}{ssid,-23} {n.Bssid,-18} {n.RssiDbm,5} {n.SignalQuality,3}% {bandStr,-5} {n.Channel,4} {n.ChannelWidthMhz,4}M {n.ChannelRangeLabel,-9} {n.PhyType,-15} {n.CountryCode,-3} {n.Security + secFlag,-20} {n.Vendor}{modelSuffix}");
    }

    Console.WriteLine();
    Console.WriteLine("------------------------------------------------------------");
    Console.WriteLine($"Умный советник каналов (Режим «Умный дом / без DFS»: {(advice.SmartHomeCompatibilityMode ? "ВКЛ" : "ВЫКЛ")})");
    Console.WriteLine("------------------------------------------------------------");

    PrintBandAdvice("2.4 ГГц", advice.Band24);
    PrintBandAdvice("5 ГГц", advice.Band5);
}

static void PrintBandAdvice(string title, BandRecommendation? rec)
{
    if (rec == null)
    {
        Console.WriteLine($"[{title}] Нет данных.");
        return;
    }

    Console.WriteLine($"[{title}] Сеть: {rec.OwnSsid ?? "не определена"} | Итог: {rec.Summary}");
    foreach (var r in rec.Reasons)
        Console.WriteLine($"  + {r}");
    foreach (var w in rec.Warnings)
        Console.WriteLine($"  ! {w}");
}

static async Task RunDiagnoseAsync(bool asJson, JsonSerializerOptions jsonOptions)
{
    var report = await SystemDiagnosticsEngine.RunAsync();

    if (asJson)
    {
        Console.WriteLine(JsonSerializer.Serialize(report, jsonOptions));
        return;
    }

    Console.WriteLine("============================================================");
    Console.WriteLine("  NetScope CLI - Системная диагностика сети ПК");
    Console.WriteLine("============================================================");
    Console.WriteLine($"ПК: {report.MachineName} | Админ: {(report.IsAdministrator ? "Да" : "Нет")} | Оценка: {report.HealthScore}/100");
    if (!string.IsNullOrEmpty(report.PrimaryWifiAdapterName))
        Console.WriteLine($"Основной Wi-Fi: {report.PrimaryWifiAdapterName} ({report.PrimaryWifiAdapterDescription})");
    Console.WriteLine($"Итог: {report.OverallSummary}");
    Console.WriteLine();

    foreach (var check in report.Checks)
    {
        string badge = check.Severity switch
        {
            DiagnosticSeverity.Critical => "[КРИТ]",
            DiagnosticSeverity.Warning => "[ВНИМ]",
            DiagnosticSeverity.Info => "[ИНФО]",
            _ => "[ OK ]"
        };
        Console.WriteLine($"{badge} {check.Title}");
        Console.WriteLine($"       {check.Summary}");
        if (!string.IsNullOrWhiteSpace(check.Recommendation))
            Console.WriteLine($"       Совет: {check.Recommendation}");
        if (check.CanAutoFix && !string.IsNullOrEmpty(check.FixId))
            Console.WriteLine($"       Автофикс: NetScope.Cli fix --apply \"{check.FixId}\"");
    }

    if (report.DefaultRoutes.Count > 0)
    {
        Console.WriteLine();
        Console.WriteLine("Маршруты в интернет (0.0.0.0/0):");
        foreach (var r in report.DefaultRoutes)
        {
            string vpnTag = r.IsVpnOrTunnel ? " [VPN/TUN]" : "";
            Console.WriteLine($"  метрика {r.TotalMetric,5} | {r.InterfaceAlias,-22} | шлюз {r.NextHop}{vpnTag}");
        }
    }

    if (report.Errors.Count > 0)
    {
        Console.WriteLine();
        foreach (var err in report.Errors)
            Console.WriteLine($"[!] {err}");
    }
}

static async Task RunFixAsync(string[] cmdArgs, bool asJson, JsonSerializerOptions jsonOptions)
{
    var fixManager = new FixManager();
    string? applyId = GetOptionValue(cmdArgs, "--apply");
    string? rollbackId = GetOptionValue(cmdArgs, "--rollback");

    if (!string.IsNullOrWhiteSpace(rollbackId))
    {
        var rb = await fixManager.RollbackAsync(rollbackId);
        if (asJson)
        {
            Console.WriteLine(JsonSerializer.Serialize(rb, jsonOptions));
            return;
        }

        Console.WriteLine(rb.Success ? $"[OK] {rb.Message}" : $"[Ошибка] {rb.Message}");
        if (!string.IsNullOrWhiteSpace(rb.ErrorMessage))
            Console.WriteLine($"Детали: {rb.ErrorMessage}");
        if (!rb.Success) Environment.ExitCode = 1;
        return;
    }

    if (!string.IsNullOrWhiteSpace(applyId))
    {
        var diag = await SystemDiagnosticsEngine.RunAsync();
        var fix = diag.AvailableFixes.FirstOrDefault(f => string.Equals(f.Id, applyId, StringComparison.OrdinalIgnoreCase));
        if (fix == null)
        {
            var notFound = new FixExecutionResult
            {
                Success = false,
                Message = $"Исправление «{applyId}» сейчас не требуется или не найдено. Запусти `fix --list` для списка доступных."
            };
            if (asJson) Console.WriteLine(JsonSerializer.Serialize(notFound, jsonOptions));
            else Console.WriteLine($"[!] {notFound.Message}");
            Environment.ExitCode = 1;
            return;
        }

        var exec = await fixManager.ApplyFixAsync(fix);
        if (asJson)
        {
            Console.WriteLine(JsonSerializer.Serialize(exec, jsonOptions));
            return;
        }

        Console.WriteLine(exec.Success ? $"[OK] {exec.Message}" : $"[Ошибка] {exec.Message}");
        if (!string.IsNullOrWhiteSpace(exec.ErrorMessage))
            Console.WriteLine($"Детали: {exec.ErrorMessage}");
        if (!exec.Success) Environment.ExitCode = 1;
        return;
    }

    var diagReport = await SystemDiagnosticsEngine.RunAsync();
    var snapshots = fixManager.GetSnapshots();

    if (asJson)
    {
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            isAdministrator = diagReport.IsAdministrator,
            journalPath = fixManager.JournalPath,
            availableFixes = diagReport.AvailableFixes,
            snapshots
        }, jsonOptions));
        return;
    }

    Console.WriteLine("============================================================");
    Console.WriteLine("  NetScope CLI - Безопасные исправления и журнал откатов");
    Console.WriteLine("============================================================");
    Console.WriteLine($"Журнал откатов: {fixManager.JournalPath}");
    Console.WriteLine($"Права администратора: {(diagReport.IsAdministrator ? "Да" : "Нет (для сетевых правок понадобится UAC)")}");
    Console.WriteLine();

    Console.WriteLine($"Рекомендуемые исправления сейчас: {diagReport.AvailableFixes.Count}");
    foreach (var f in diagReport.AvailableFixes)
    {
        Console.WriteLine($"  ID: {f.Id}");
        Console.WriteLine($"      {f.Title} - {f.ExpectedImpact}");
    }

    Console.WriteLine();
    Console.WriteLine($"История применённых исправлений (снимки отката): {snapshots.Count}");
    foreach (var s in snapshots)
    {
        string state = s.IsRolledBack ? $"ОТКАЧЕН {s.RolledBackUtc:yyyy-MM-dd HH:mm}" : "АКТИВЕН";
        Console.WriteLine($"  {s.SnapshotId} | {s.CreatedUtc:yyyy-MM-dd HH:mm} UTC | [{state}] | {s.FixTitle}");
    }
}

static async Task RunMtrAsync(string[] cmdArgs, bool asJson, JsonSerializerOptions jsonOptions)
{
    string target = cmdArgs.FirstOrDefault(a => !a.StartsWith("-", StringComparison.Ordinal)) ?? "1.1.1.1";
    int maxHops = GetIntOption(cmdArgs, "--hops", 20);
    int rounds = GetIntOption(cmdArgs, "--rounds", 5);
    bool resolveDns = !cmdArgs.Contains("--no-dns", StringComparer.OrdinalIgnoreCase);

    if (!asJson)
        Console.WriteLine($"Запуск MTR до {target} (макс. узлов: {maxHops}, раундов: {rounds})...");

    var tracer = new MtrTracer();
    var result = await tracer.RunAsync(new MtrOptions
    {
        TargetHost = target,
        MaxHops = maxHops,
        Rounds = rounds,
        ResolveHostnames = resolveDns
    });

    if (asJson)
    {
        Console.WriteLine(JsonSerializer.Serialize(result, jsonOptions));
        return;
    }

    if (!string.IsNullOrEmpty(result.ErrorMessage))
    {
        Console.WriteLine($"[Ошибка] {result.ErrorMessage}");
        Environment.ExitCode = 1;
        return;
    }

    Console.WriteLine();
    Console.WriteLine($"MTR -> {result.TargetHost} ({result.ResolvedIp}) | Раундов: {result.RoundsCompleted}");
    Console.WriteLine($"{"#",3} {"IP адрес",-17} {"Потери",7} {"Отпр",5} {"Посл",7} {"Мин",7} {"Сред",7} {"Макс",7} {"Джит",7}  {"Имя узла"}");
    Console.WriteLine(new string('-', 104));

    foreach (var h in result.Hops)
    {
        Console.WriteLine(
            $"{h.Hop,3} {h.IpAddress,-17} {h.LossPercent,6:0.0}% {h.Sent,5} {FmtMs(h.LastMs),7} {FmtMs(h.MinMs),7} {FmtMs(h.AvgMs),7} {FmtMs(h.MaxMs),7} {FmtMs(h.JitterMs),7}  {h.Hostname}");
    }

    Console.WriteLine();
    Console.WriteLine($"Вывод: {result.Verdict}");
}

static async Task RunDnsAsync(string[] cmdArgs, bool asJson, JsonSerializerOptions jsonOptions)
{
    string domain = GetOptionValue(cmdArgs, "--domain") ?? "example.com";
    int rounds = GetIntOption(cmdArgs, "--rounds", 3);

    if (!asJson)
        Console.WriteLine($"DNS-бенчмарк (домен: {domain}, запросов на сервер: {rounds})...");

    var bench = new DnsBenchmark();
    var result = await bench.RunAsync(domain, rounds);

    if (asJson)
    {
        Console.WriteLine(JsonSerializer.Serialize(result, jsonOptions));
        return;
    }

    Console.WriteLine();
    Console.WriteLine($"{"DNS-сервер",-32} {"IP",-16} {"Отклик",8} {"Мин",7} {"Макс",7} {"Потери",7}  {"Статус"}");
    Console.WriteLine(new string('-', 95));

    foreach (var r in result.Results)
    {
        string mark = r.IsSystemCurrent ? "*" : " ";
        Console.WriteLine(
            $"{mark}{r.ServerName,-31} {r.IpAddress,-16} {FmtMs(r.AvgMs),8} {FmtMs(r.MinMs),7} {FmtMs(r.MaxMs),7} {r.LossPercent,6:0.0}%  {r.Status}");
    }

    Console.WriteLine();
    Console.WriteLine($"Совет: {result.Recommendation}");
}

static async Task RunLanAsync(string[] cmdArgs, bool asJson, JsonSerializerOptions jsonOptions)
{
    bool skipPing = cmdArgs.Contains("--no-ping", StringComparer.OrdinalIgnoreCase);
    bool resolveDns = !cmdArgs.Contains("--no-dns", StringComparer.OrdinalIgnoreCase);

    if (!asJson)
        Console.WriteLine("Сканирование локальной сети...");

    var scanner = new LanScanner();
    var result = await scanner.ScanAsync(skipActiveProbe: skipPing, resolveHostnames: resolveDns);

    if (asJson)
    {
        Console.WriteLine(JsonSerializer.Serialize(result, jsonOptions));
        return;
    }

    if (!string.IsNullOrEmpty(result.ErrorMessage))
    {
        Console.WriteLine($"[Ошибка] {result.ErrorMessage}");
        Environment.ExitCode = 1;
        return;
    }

    Console.WriteLine();
    Console.WriteLine($"Адаптер: {result.AdapterName} | Подсеть: {result.SubnetCidr} | Шлюз: {result.GatewayIp} | Время: {result.DurationMs} мс");
    Console.WriteLine($"Найдено устройств: {result.Devices.Count}");
    Console.WriteLine($"{"IP адрес",-16} {"MAC адрес",-18} {"Пинг",7} {"Роль",-9} {"Производитель",-26} {"Имя хоста"}");
    Console.WriteLine(new string('-', 104));

    foreach (var d in result.Devices)
    {
        string role = d.IsGateway ? "Роутер" : (d.IsLocalHost ? "Этот ПК" : (d.IsIoT ? "IoT" : "-"));
        string ping = d.PingMs.HasValue ? $"{d.PingMs.Value:0} мс" : "-";
        Console.WriteLine($"{d.IpAddress,-16} {(string.IsNullOrEmpty(d.MacAddress) ? "-" : d.MacAddress),-18} {ping,7} {role,-9} {d.Vendor,-26} {d.Hostname}");
    }
}

static async Task RunBufferbloatAsync(string[] cmdArgs, bool asJson, JsonSerializerOptions jsonOptions)
{
    string host = GetOptionValue(cmdArgs, "--host") ?? "1.1.1.1";
    int seconds = GetIntOption(cmdArgs, "--seconds", 6);
    int streams = GetIntOption(cmdArgs, "--streams", 3);

    if (!asJson)
        Console.WriteLine($"Тест Bufferbloat (пинг -> {host}, нагрузка {seconds} с в {streams} потока)...");

    var tester = new BufferbloatTester();
    var result = await tester.RunAsync(new BufferbloatOptions
    {
        PingTarget = host,
        LoadDurationSeconds = seconds,
        ParallelStreams = streams
    });

    if (asJson)
    {
        Console.WriteLine(JsonSerializer.Serialize(result, jsonOptions));
        return;
    }

    if (!string.IsNullOrEmpty(result.ErrorMessage))
    {
        Console.WriteLine($"[Ошибка] {result.ErrorMessage}");
        Environment.ExitCode = 1;
        return;
    }

    Console.WriteLine();
    Console.WriteLine($"Оценка Bufferbloat: {result.Grade} (метод замера: {result.ProbeMethod})");
    Console.WriteLine($"  В покое:      средн. {FmtMs(result.IdlePingAvgMs)} (мин {FmtMs(result.IdlePingMinMs)}, макс {FmtMs(result.IdlePingMaxMs)}, джиттер {FmtMs(result.IdleJitterMs)})");
    Console.WriteLine($"  Под нагрузкой: средн. {FmtMs(result.LoadedPingAvgMs)} (макс {FmtMs(result.LoadedPingMaxMs)}, джиттер {FmtMs(result.LoadedJitterMs)})");
    Console.WriteLine($"  Прирост пинга: +{FmtMs(result.LatencyIncreaseMs)} (пик +{FmtMs(result.PeakIncreaseMs)}) | Оценка загрузки: ~{result.EstimatedDownloadMbps} Мбит/с");
    Console.WriteLine($"  Итог: {result.Verdict}");
}

static async Task RunAppsAsync(string[] cmdArgs, bool asJson, JsonSerializerOptions jsonOptions)
{
    bool showAll = cmdArgs.Contains("--all", StringComparer.OrdinalIgnoreCase);
    int sampleMs = GetIntOption(cmdArgs, "--sample-ms", 600);

    var monitor = new NetworkProcessMonitor();
    var snapshot = await monitor.CaptureAsync(trafficSampleMs: sampleMs, includeListeningOnly: showAll);

    if (asJson)
    {
        Console.WriteLine(JsonSerializer.Serialize(snapshot, jsonOptions));
        return;
    }

    Console.WriteLine("============================================================");
    Console.WriteLine("  NetScope CLI - Программы, использующие сеть");
    Console.WriteLine("============================================================");

    if (snapshot.ActiveInterfaceTraffic is { } t)
    {
        Console.WriteLine($"Текущий трафик ({t.AdapterName}): приём {t.DownloadMbps:0.00} Мбит/с | отдача {t.UploadMbps:0.00} Мбит/с");
    }

    Console.WriteLine($"Всего соединений: TCP {snapshot.TotalTcpConnections} (активных {snapshot.TotalEstablished}), UDP {snapshot.TotalUdpEndpoints}");
    Console.WriteLine();
    Console.WriteLine($"{"Программа",-26} {"PID",7} {"Актив",6} {"TCP",5} {"UDP",5} {"Хостов",7}  {"Примеры удалённых адресов"}");
    Console.WriteLine(new string('-', 110));

    foreach (var app in snapshot.Apps.Take(showAll ? 60 : 25))
    {
        string name = app.ProcessName.Length > 25 ? app.ProcessName[..22] + "..." : app.ProcessName;
        string remotes = app.SampleRemoteEndpoints.Count > 0
            ? string.Join(", ", app.SampleRemoteEndpoints.Take(3))
            : (app.ListeningPorts.Count > 0 ? $"Слушает порты: {string.Join(", ", app.ListeningPorts.Take(5))}" : "-");
        Console.WriteLine($"{name,-26} {app.ProcessId,7} {app.EstablishedConnections,6} {app.TotalTcpConnections,5} {app.UdpEndpointsCount,5} {app.UniqueRemoteHostsCount,7}  {remotes}");
    }
}

static async Task RunReportAsync(string[] cmdArgs, JsonSerializerOptions jsonOptions)
{
    string outPath = GetOptionValue(cmdArgs, "--out")
        ?? Path.Combine(Environment.CurrentDirectory, $"netscope-report-{DateTime.Now:yyyyMMdd-HHmmss}.json");
    bool activeWifi = cmdArgs.Contains("--active", StringComparer.OrdinalIgnoreCase);

    Console.WriteLine("Сбор полного сетевого отчёта (Wi-Fi, диагностика ПК, DNS, LAN, активные программы)...");

    var wifiScan = new WlanApiScanner().Scan(triggerActiveScan: activeWifi);
    var connected = wifiScan.Interfaces.FirstOrDefault(i => !string.IsNullOrEmpty(i.ConnectedBssid));
    var advice = ChannelAdvisor.Analyze(wifiScan.Networks, new ChannelAdviceOptions
    {
        SmartHomeCompatibilityMode = true,
        ConnectedBssid = connected?.ConnectedBssid
    });

    var diagTask = SystemDiagnosticsEngine.RunAsync(connected?.Band);
    var dnsTask = new DnsBenchmark().RunAsync("example.com", roundsPerServer: 2);
    var lanTask = new LanScanner().ScanAsync(skipActiveProbe: false, resolveHostnames: true);
    var appsTask = new NetworkProcessMonitor().CaptureAsync(trafficSampleMs: 500);

    await Task.WhenAll(diagTask, dnsTask, lanTask, appsTask);

    var report = new NetScopeFullReport
    {
        GeneratedUtc = DateTime.UtcNow,
        WifiScan = wifiScan,
        ChannelAdvice = advice,
        SystemDiagnostics = await diagTask,
        DnsBenchmark = await dnsTask,
        LanScan = await lanTask,
        NetworkApps = await appsTask
    };

    string fullPath = Path.GetFullPath(outPath);
    string? dir = Path.GetDirectoryName(fullPath);
    if (!string.IsNullOrEmpty(dir))
        Directory.CreateDirectory(dir);

    await File.WriteAllTextAsync(fullPath, JsonSerializer.Serialize(report, jsonOptions), Encoding.UTF8);
    Console.WriteLine($"[OK] Отчёт сохранён: {fullPath}");
}

static string? GetOptionValue(string[] argsList, string flag)
{
    for (int i = 0; i < argsList.Length - 1; i++)
    {
        if (string.Equals(argsList[i], flag, StringComparison.OrdinalIgnoreCase))
            return argsList[i + 1];
    }
    return null;
}

static int GetIntOption(string[] argsList, string flag, int fallback)
{
    string? raw = GetOptionValue(argsList, flag);
    return int.TryParse(raw, out int value) ? value : fallback;
}

static string FmtMs(double? ms) => ms.HasValue ? $"{ms.Value:0.0}" : "-";
