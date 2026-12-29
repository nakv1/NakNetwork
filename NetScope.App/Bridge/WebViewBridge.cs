using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NetScope.App.Services;
using NetScope.Core.Diagnostics;
using NetScope.Core.History;
using NetScope.Core.Models;
using NetScope.Core.Network;
using NetScope.Core.Updates;
using NetScope.Core.Wifi;

namespace NetScope.App.Bridge;

public sealed class BridgeRequest
{
    public string Id { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public JsonElement Payload { get; set; }
}

public sealed class BridgeResponse
{
    public string Type { get; } = "response";
    public string Id { get; set; } = string.Empty;
    public bool Ok { get; set; }
    public object? Data { get; set; }
    public string? Error { get; set; }
}

public sealed class BridgeEvent
{
    public string Type { get; } = "event";
    public string Event { get; set; } = string.Empty;
    public object? Payload { get; set; }
}

public interface IHostWindowCallbacks
{
    void PostJsonMessage(string json);
    void ApplyTheme(string theme);
    void ApplyLanguage(string language);
    void RequestShutdown();
    Task<string?> ShowSaveReportDialogAsync(string defaultFileName);
    Task<string?> ShowSaveCsvDialogAsync(string defaultFileName);
}

/// <summary>
/// Безопасный мост JS <-> C# поверх WebView2 WebMessage (без открытых HTTP-портов).
/// Все тяжёлые сетевые операции выполняются в фоне и не блокируют окно WPF.
/// </summary>
public sealed class WebViewBridge : IDisposable
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly JsonSerializerOptions ExportJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private const string CurrentAppVersion = "1.1.0";

    private readonly IHostWindowCallbacks _host;
    private readonly AppSettingsStore _settingsStore;
    private readonly FixManager _fixManager;
    private readonly MeasurementHistoryStore _historyStore;
    private readonly StartupOptions _startupOptions;

    private readonly object _mtrLock = new();
    private CancellationTokenSource? _activeMtrCts;
    private readonly object _dualPingLock = new();
    private CancellationTokenSource? _activeDualPingCts;
    private UpdateCheckResult? _lastUpdateCheck;

    // Последние результаты для быстрого снимка «До / После» и отчёта
    private WifiScanResult? _lastWifiScan;
    private ChannelAdviceReport? _lastChannelAdvice;
    private SystemDiagnosticsReport? _lastDiagnostics;
    private DnsBenchmarkResult? _lastDns;
    private BufferbloatResult? _lastBufferbloat;
    private SpeedTestResult? _lastSpeedTest;

    public WebViewBridge(
        IHostWindowCallbacks host,
        AppSettingsStore? settingsStore = null,
        FixManager? fixManager = null,
        MeasurementHistoryStore? historyStore = null,
        StartupOptions? startupOptions = null)
    {
        _host = host;
        _settingsStore = settingsStore ?? new AppSettingsStore();
        _fixManager = fixManager ?? new FixManager();
        _historyStore = historyStore ?? new MeasurementHistoryStore();
        _startupOptions = startupOptions ?? App.StartupOptions;
    }

    public void HandleIncomingMessage(string rawJson)
    {
        BridgeRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<BridgeRequest>(rawJson, JsonOptions);
        }
        catch (Exception ex)
        {
            SendResponse(string.Empty, ok: false, data: null, error: $"Некорректный JSON-запрос моста: {ex.Message}");
            return;
        }

        if (request == null || string.IsNullOrWhiteSpace(request.Action))
        {
            SendResponse(request?.Id ?? string.Empty, ok: false, data: null, error: "Пустое действие запроса моста.");
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                object? result = await DispatchAsync(request.Action, request.Payload).ConfigureAwait(false);
                SendResponse(request.Id, ok: true, data: result, error: null);
            }
            catch (OperationCanceledException)
            {
                SendResponse(request.Id, ok: false, data: null, error: "Операция отменена.");
            }
            catch (Exception ex)
            {
                SendResponse(request.Id, ok: false, data: null, error: ex.Message);
            }
        });
    }

    private async Task<object?> DispatchAsync(string action, JsonElement payload)
    {
        return action switch
        {
            "app.getInfo" => HandleGetInfo(),
            "app.saveSettings" => HandleSaveSettings(payload),
            "app.openSystemTool" => HandleOpenSystemTool(payload),
            "app.openRouterAdmin" => HandleOpenRouterAdmin(payload),
            "app.openUrl" => HandleOpenUrl(payload),

            "update.check" => await HandleUpdateCheckAsync().ConfigureAwait(false),
            "update.notes" => await HandleUpdateNotesAsync(payload).ConfigureAwait(false),
            "update.install" => await HandleUpdateInstallAsync().ConfigureAwait(false),

            "wifi.scan" => HandleWifiScan(payload),

            "diagnostics.run" => await HandleDiagnosticsRunAsync().ConfigureAwait(false),
            "diagnostics.events" => await HandleDiagnosticsEventsAsync().ConfigureAwait(false),
            "dns.getAdapters" => new DnsConfigService().GetAdapterDnsStates(),
            "dns.apply" => await HandleDnsApplyAsync(payload).ConfigureAwait(false),
            "fix.listSnapshots" => _fixManager.GetSnapshots(),
            "fix.apply" => await HandleFixApplyAsync(payload).ConfigureAwait(false),
            "fix.rollback" => await HandleFixRollbackAsync(payload).ConfigureAwait(false),

            "network.mtr.start" => await HandleMtrStartAsync(payload).ConfigureAwait(false),
            "network.mtr.cancel" => HandleMtrCancel(),
            "network.dualPing.start" => HandleDualPingStart(payload),
            "network.dualPing.stop" => HandleDualPingStop(),
            "network.gamePing" => await HandleGamePingAsync(payload).ConfigureAwait(false),
            "network.dns" => await HandleDnsAsync(payload).ConfigureAwait(false),
            "network.lan" => await HandleLanAsync(payload).ConfigureAwait(false),
            "network.pingHost" => await HandlePingHostAsync(payload).ConfigureAwait(false),
            "network.bufferbloat" => await HandleBufferbloatAsync(payload).ConfigureAwait(false),
            "network.speedtest" => await HandleSpeedTestAsync(payload).ConfigureAwait(false),
            "network.lineCheck" => await HandleLineCheckAsync().ConfigureAwait(false),
            "network.repair" => await HandleRepairAsync(payload).ConfigureAwait(false),
            "network.apps" => await HandleAppsAsync(payload).ConfigureAwait(false),

            "history.list" => _historyStore.GetAll(),
            "history.save" => await HandleHistorySaveAsync(payload).ConfigureAwait(false),
            "history.delete" => HandleHistoryDelete(payload),
            "history.compare" => HandleHistoryCompare(payload),

            "report.export" => await HandleExportReportAsync(payload).ConfigureAwait(false),
            "report.exportCsv" => await HandleExportCsvAsync(payload).ConfigureAwait(false),

            _ => throw new InvalidOperationException($"Неизвестное действие моста: {action}")
        };
    }

    private object HandleGetInfo()
    {
        var settings = _settingsStore.Load();
        return new
        {
            version = CurrentAppVersion,
            machineName = Environment.MachineName,
            osVersion = Environment.OSVersion.VersionString,
            isAdministrator = ElevationService.IsAdministrator(),
            canSelfUpdate = AppUpdateService.CanSelfUpdate,
            wasJustUpdated = _startupOptions.WasJustUpdated,
            startupSection = _startupOptions.Section,
            rollbackJournalPath = _fixManager.JournalPath,
            historyPath = _historyStore.HistoryPath,
            settings
        };
    }

    private object HandleSaveSettings(JsonElement payload)
    {
        var current = _settingsStore.Load();
        string theme = GetString(payload, "theme", current.Theme);
        string palette = GetString(payload, "palette", current.Palette);
        string mode = GetString(payload, "mode", current.Mode);
        string language = GetString(payload, "language", current.Language);
        bool smartHome = GetBool(payload, "smartHomeNoDfs", current.SmartHomeNoDfs);

        var saved = _settingsStore.Save(new AppSettings
        {
            Theme = theme,
            Palette = palette,
            Mode = mode,
            Language = language,
            SmartHomeNoDfs = smartHome
        });

        _host.ApplyTheme(saved.Theme);
        _host.ApplyLanguage(saved.Language);
        return saved;
    }

    private static object HandleOpenSystemTool(JsonElement payload)
    {
        string target = GetString(payload, "target", string.Empty);
        var (opened, message) = ElevationService.OpenSystemTool(target);
        return new { opened, message };
    }

    private static object HandleOpenRouterAdmin(JsonElement payload)
    {
        string ip = GetString(payload, "ipAddress", string.Empty);
        var (opened, message) = ElevationService.OpenRouterAdmin(ip);
        return new { opened, message };
    }

    private static object HandleOpenUrl(JsonElement payload)
    {
        string url = GetString(payload, "url", string.Empty);
        var (opened, message) = ElevationService.OpenExternalUrl(url);
        return new { opened, message };
    }

    private async Task<UpdateCheckResult> HandleUpdateCheckAsync()
    {
        var res = await AppUpdateService.CheckAsync(CurrentAppVersion).ConfigureAwait(false);
        _lastUpdateCheck = res;
        return res;
    }

    private async Task<ReleaseNotesResult?> HandleUpdateNotesAsync(JsonElement payload)
    {
        string ver = GetString(payload, "version", CurrentAppVersion);
        return await AppUpdateService.GetNotesAsync(ver).ConfigureAwait(false);
    }

    private async Task<object> HandleUpdateInstallAsync()
    {
        var info = _lastUpdateCheck ?? await AppUpdateService.CheckAsync(CurrentAppVersion).ConfigureAwait(false);
        if (!info.Available)
        {
            return new { started = false, message = "Установлена актуальная версия." };
        }

        if (!AppUpdateService.CanSelfUpdate)
        {
            if (!string.IsNullOrWhiteSpace(info.ReleaseUrl))
                ElevationService.OpenExternalUrl(info.ReleaseUrl);
            return new { started = false, openedBrowser = true, message = "Открыта страница релиза на GitHub (самообновление работает в портативном NakNetwork.exe)." };
        }

        var progress = new Progress<UpdateProgressEvent>(p => SendEvent("update.progress", p));
        await AppUpdateService.InstallAsync(info, progress).ConfigureAwait(false);
        AppUpdateService.RestartUpdated();
        _ = Task.Delay(250).ContinueWith(_ => _host.RequestShutdown());

        return new { started = true, message = $"Установлена версия v{info.LatestVersion}, перезапускаю NakNetwork..." };
    }

    private object HandleWifiScan(JsonElement payload)
    {
        bool activeScan = GetBool(payload, "activeScan", false);
        bool allowDfs = GetBool(payload, "allowDfs", false);

        var scanner = new WlanApiScanner();
        var scan = scanner.Scan(triggerActiveScan: activeScan);

        var advice = ChannelAdvisor.Analyze(
            scan.Networks,
            new ChannelAdviceOptions
            {
                SmartHomeCompatibilityMode = !allowDfs,
                ConnectedBssid = scan.Interfaces.FirstOrDefault(i => !string.IsNullOrEmpty(i.ConnectedBssid))?.ConnectedBssid
            });

        _lastWifiScan = scan;
        _lastChannelAdvice = advice;

        return new { scan, advice };
    }

    private async Task<SystemDiagnosticsReport> HandleDiagnosticsRunAsync()
    {
        WifiBand? knownBand = _lastWifiScan?.Interfaces.FirstOrDefault(i => i.Band != WifiBand.Unknown)?.Band;
        var report = await SystemDiagnosticsEngine.RunAsync(knownBand).ConfigureAwait(false);
        _lastDiagnostics = report;
        return report;
    }

    private static Task<NetworkEventsReport> HandleDiagnosticsEventsAsync()
        => new NetworkEventLogAnalyzer().AnalyzeLast24HoursAsync();

    private Task<DnsApplyResult> HandleDnsApplyAsync(JsonElement payload)
    {
        string presetId = GetString(payload, "presetId", "dhcp");
        string targetScope = GetString(payload, "targetScope", "active-non-vpn");
        string? customPrimary = GetOptionalString(payload, "customPrimary");
        string? customSecondary = GetOptionalString(payload, "customSecondary");
        return new DnsConfigService(fixManager: _fixManager).ApplyDnsAsync(presetId, targetScope, customPrimary, customSecondary);
    }

    private async Task<FixExecutionResult> HandleFixApplyAsync(JsonElement payload)
    {
        string fixId = GetString(payload, "fixId", string.Empty);
        if (string.IsNullOrWhiteSpace(fixId))
            return new FixExecutionResult { Success = false, Message = "Не передан идентификатор исправления (fixId)." };

        var diag = _lastDiagnostics ?? await HandleDiagnosticsRunAsync().ConfigureAwait(false);
        var fix = diag.AvailableFixes.FirstOrDefault(f => string.Equals(f.Id, fixId, StringComparison.OrdinalIgnoreCase));

        if (fix == null)
        {
            // Обновим диагностику на случай, если список устарел
            diag = await HandleDiagnosticsRunAsync().ConfigureAwait(false);
            fix = diag.AvailableFixes.FirstOrDefault(f => string.Equals(f.Id, fixId, StringComparison.OrdinalIgnoreCase));
        }

        if (fix == null)
        {
            return new FixExecutionResult
            {
                Success = false,
                Message = $"Исправление «{fixId}» сейчас не требуется или уже применено."
            };
        }

        var exec = await _fixManager.ApplyFixAsync(fix).ConfigureAwait(false);
        if (exec.Success)
        {
            // Обновим кэш диагностики после успешной правки
            _ = await HandleDiagnosticsRunAsync().ConfigureAwait(false);
        }

        return exec;
    }

    private async Task<FixExecutionResult> HandleFixRollbackAsync(JsonElement payload)
    {
        string snapshotId = GetString(payload, "snapshotId", "last");
        var res = await _fixManager.RollbackAsync(snapshotId).ConfigureAwait(false);
        if (res.Success)
        {
            _ = await HandleDiagnosticsRunAsync().ConfigureAwait(false);
        }
        return res;
    }

    private async Task<MtrResult> HandleMtrStartAsync(JsonElement payload)
    {
        CancellationTokenSource cts;
        lock (_mtrLock)
        {
            _activeMtrCts?.Cancel();
            _activeMtrCts?.Dispose();
            _activeMtrCts = new CancellationTokenSource();
            cts = _activeMtrCts;
        }

        var options = new MtrOptions
        {
            TargetHost = GetString(payload, "targetHost", "1.1.1.1"),
            MaxHops = GetInt(payload, "maxHops", 20),
            Rounds = GetInt(payload, "rounds", 5),
            TimeoutMs = GetInt(payload, "timeoutMs", 1200),
            ResolveHostnames = GetBool(payload, "resolveHostnames", true)
        };

        var progress = new Progress<MtrResult>(snapshot => SendEvent("mtr.progress", snapshot));
        var tracer = new MtrTracer();
        return await tracer.RunAsync(options, progress, cts.Token).ConfigureAwait(false);
    }

    private object HandleMtrCancel()
    {
        lock (_mtrLock)
        {
            _activeMtrCts?.Cancel();
        }
        return new { canceled = true };
    }

    private object HandleDualPingStart(JsonElement payload)
    {
        CancellationTokenSource cts;
        lock (_dualPingLock)
        {
            _activeDualPingCts?.Cancel();
            _activeDualPingCts?.Dispose();
            _activeDualPingCts = new CancellationTokenSource();
            cts = _activeDualPingCts;
        }

        string routerIp = GetString(payload, "routerIp", string.Empty);
        string internetHost = GetString(payload, "internetHost", "77.88.8.8");
        int intervalMs = GetInt(payload, "intervalMs", 350);

        var progress = new Progress<DualPingSample>(sample => SendEvent("dualPing.sample", sample));
        _ = Task.Run(async () =>
        {
            try
            {
                await new LivePingMonitor().RunDualMonitorAsync(routerIp, internetHost, intervalMs, progress, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // штатная остановка
            }
            catch
            {
                // ignore
            }
        });

        return new { started = true };
    }

    private object HandleDualPingStop()
    {
        lock (_dualPingLock)
        {
            _activeDualPingCts?.Cancel();
        }
        return new { stopped = true };
    }

    private static Task<GamePingBenchmarkResult> HandleGamePingAsync(JsonElement payload)
    {
        int rounds = GetInt(payload, "rounds", 4);
        return new LivePingMonitor().RunGameServerPingAsync(rounds);
    }

    private async Task<DnsBenchmarkResult> HandleDnsAsync(JsonElement payload)
    {
        string domain = GetString(payload, "testDomain", "example.com");
        int rounds = GetInt(payload, "rounds", 3);
        var result = await new DnsBenchmark().RunAsync(domain, rounds).ConfigureAwait(false);
        _lastDns = result;
        return result;
    }

    private static Task<LanScanResult> HandleLanAsync(JsonElement payload)
    {
        bool skipActive = GetBool(payload, "skipActiveProbe", false);
        bool resolveHostnames = GetBool(payload, "resolveHostnames", true);
        return new LanScanner().ScanAsync(skipActiveProbe: skipActive, resolveHostnames: resolveHostnames);
    }

    private static Task<HostPingSummary> HandlePingHostAsync(JsonElement payload)
    {
        string host = GetString(payload, "host", string.Empty);
        int count = GetInt(payload, "count", 4);
        return new LanScanner().PingHostAsync(host, count);
    }

    private async Task<BufferbloatResult> HandleBufferbloatAsync(JsonElement payload)
    {
        var opts = new BufferbloatOptions
        {
            PingTarget = GetString(payload, "pingTarget", "1.1.1.1"),
            LoadDurationSeconds = GetInt(payload, "loadDurationSeconds", 6),
            ParallelStreams = GetInt(payload, "parallelStreams", 3)
        };
        var result = await new BufferbloatTester().RunAsync(opts).ConfigureAwait(false);
        _lastBufferbloat = result;
        return result;
    }

    private async Task<SpeedTestResult> HandleSpeedTestAsync(JsonElement payload)
    {
        int dlSec = GetInt(payload, "downloadSeconds", 5);
        int ulSec = GetInt(payload, "uploadSeconds", 4);
        var result = await new SpeedTester().RunAsync(dlSec, ulSec).ConfigureAwait(false);
        _lastSpeedTest = result;
        return result;
    }

    private static Task<LineCheckResult> HandleLineCheckAsync()
        => new LineDiagnosticService().RunAsync();

    private static Task<NetworkRepairResult> HandleRepairAsync(JsonElement payload)
    {
        string action = GetString(payload, "action", string.Empty);
        return new NetworkRepairService().ExecuteAsync(action);
    }

    private static Task<NetworkAppsSnapshot> HandleAppsAsync(JsonElement payload)
    {
        int sampleMs = GetInt(payload, "trafficSampleMs", 600);
        bool includeListeningOnly = GetBool(payload, "includeListeningOnly", false);
        return new NetworkProcessMonitor().CaptureAsync(sampleMs, includeListeningOnly);
    }

    private async Task<MeasurementRecord> HandleHistorySaveAsync(JsonElement payload)
    {
        bool captureCurrent = GetBool(payload, "captureCurrent", true);
        string label = GetString(payload, "label", string.Empty);
        string tag = GetString(payload, "tag", "snapshot");
        string notes = GetString(payload, "notes", string.Empty);

        if (!captureCurrent && payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("record", out var recEl))
        {
            var custom = JsonSerializer.Deserialize<MeasurementRecord>(recEl.GetRawText(), JsonOptions);
            if (custom != null)
                return _historyStore.Add(custom);
        }

        // Если свежих данных Wi-Fi / диагностики ещё нет, соберём быстро
        var wifi = _lastWifiScan ?? new WlanApiScanner().Scan(triggerActiveScan: false);
        var diag = _lastDiagnostics ?? await HandleDiagnosticsRunAsync().ConfigureAwait(false);

        var record = MeasurementHistoryStore.BuildFromLiveData(
            label: label,
            tag: tag,
            wifi: wifi,
            diagnostics: diag,
            bufferbloat: _lastBufferbloat,
            dns: _lastDns,
            speedTest: _lastSpeedTest,
            notes: notes);

        return _historyStore.Add(record);
    }

    private object HandleHistoryDelete(JsonElement payload)
    {
        string id = GetString(payload, "id", string.Empty);
        bool deleted = !string.IsNullOrWhiteSpace(id) && _historyStore.Delete(id);
        return new { deleted, id };
    }

    private MeasurementComparison HandleHistoryCompare(JsonElement payload)
    {
        string beforeId = GetString(payload, "beforeId", string.Empty);
        string afterId = GetString(payload, "afterId", string.Empty);
        var all = _historyStore.GetAll();

        var before = all.FirstOrDefault(r => string.Equals(r.Id, beforeId, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Замер «До» не найден в истории.");
        var after = all.FirstOrDefault(r => string.Equals(r.Id, afterId, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Замер «После» не найден в истории.");

        return MeasurementHistoryStore.Compare(before, after);
    }

    private async Task<object> HandleExportReportAsync(JsonElement payload)
    {
        string defaultName = $"naknetwork-report-{DateTime.Now:yyyyMMdd-HHmmss}.json";
        string? savePath = await _host.ShowSaveReportDialogAsync(defaultName).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(savePath))
        {
            return new { saved = false, canceled = true, path = (string?)null, sizeBytes = 0L };
        }

        bool activeWifi = GetBool(payload, "activeWifi", false);
        var wifiScan = _lastWifiScan != null && !activeWifi
            ? _lastWifiScan
            : new WlanApiScanner().Scan(triggerActiveScan: activeWifi);
        var connected = wifiScan.Interfaces.FirstOrDefault(i => !string.IsNullOrEmpty(i.ConnectedBssid));
        var advice = _lastChannelAdvice ?? ChannelAdvisor.Analyze(wifiScan.Networks, new ChannelAdviceOptions
        {
            SmartHomeCompatibilityMode = true,
            ConnectedBssid = connected?.ConnectedBssid
        });

        var diagTask = SystemDiagnosticsEngine.RunAsync(connected?.Band);
        var dnsTask = _lastDns != null
            ? Task.FromResult(_lastDns)
            : new DnsBenchmark().RunAsync("example.com", roundsPerServer: 2);
        var lanTask = new LanScanner().ScanAsync(skipActiveProbe: false, resolveHostnames: true);
        var appsTask = new NetworkProcessMonitor().CaptureAsync(trafficSampleMs: 500);

        await Task.WhenAll(diagTask, dnsTask, lanTask, appsTask).ConfigureAwait(false);

        var fullReport = new NetScopeFullReport
        {
            GeneratedUtc = DateTime.UtcNow,
            Version = CurrentAppVersion,
            WifiScan = wifiScan,
            ChannelAdvice = advice,
            SystemDiagnostics = await diagTask.ConfigureAwait(false),
            DnsBenchmark = await dnsTask.ConfigureAwait(false),
            LanScan = await lanTask.ConfigureAwait(false),
            NetworkApps = await appsTask.ConfigureAwait(false)
        };

        string json = JsonSerializer.Serialize(fullReport, ExportJsonOptions);
        await File.WriteAllTextAsync(savePath, json, Encoding.UTF8).ConfigureAwait(false);
        long sizeBytes = new FileInfo(savePath).Length;

        return new { saved = true, canceled = false, path = savePath, sizeBytes };
    }

    private async Task<object> HandleExportCsvAsync(JsonElement payload)
    {
        string defaultName = GetString(payload, "fileName", $"naknetwork-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        string content = GetString(payload, "content", string.Empty);

        string? savePath = await _host.ShowSaveCsvDialogAsync(defaultName).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(savePath))
            return new { saved = false, canceled = true, path = (string?)null };

        // UTF-8 с BOM, чтобы Excel в Windows сразу открывал кириллицу без кракозябр
        await File.WriteAllTextAsync(savePath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)).ConfigureAwait(false);
        return new { saved = true, canceled = false, path = savePath };
    }

    private void SendResponse(string id, bool ok, object? data, string? error)
    {
        var resp = new BridgeResponse
        {
            Id = id,
            Ok = ok,
            Data = data,
            Error = error
        };
        _host.PostJsonMessage(JsonSerializer.Serialize(resp, JsonOptions));
    }

    private void SendEvent(string eventName, object? payload)
    {
        var ev = new BridgeEvent
        {
            Event = eventName,
            Payload = payload
        };
        _host.PostJsonMessage(JsonSerializer.Serialize(ev, JsonOptions));
    }

    private static string GetString(JsonElement el, string prop, string fallback)
    {
        if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String)
            return v.GetString() ?? fallback;
        return fallback;
    }

    private static string? GetOptionalString(JsonElement el, string prop)
    {
        if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String)
            return v.GetString();
        return null;
    }

    private static bool GetBool(JsonElement el, string prop, bool fallback)
    {
        if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v))
        {
            if (v.ValueKind == JsonValueKind.True) return true;
            if (v.ValueKind == JsonValueKind.False) return false;
        }
        return fallback;
    }

    private static int GetInt(JsonElement el, string prop, int fallback)
    {
        if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int num))
            return num;
        return fallback;
    }

    public void Dispose()
    {
        lock (_mtrLock)
        {
            _activeMtrCts?.Cancel();
            _activeMtrCts?.Dispose();
            _activeMtrCts = null;
        }
        lock (_dualPingLock)
        {
            _activeDualPingCts?.Cancel();
            _activeDualPingCts?.Dispose();
            _activeDualPingCts = null;
        }
    }
}
