using System.Globalization;
using System.Text.Json;
using NetScope.Core.Models;

namespace NetScope.Core.History;

/// <summary>
/// Хранилище истории замеров «До / После» в %LocalAppData%\NetScope\history.json
/// с атомарным сохранением и честным сравнением метрик.
/// </summary>
public sealed class MeasurementHistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _storageDirectory;
    private readonly string _historyPath;

    public MeasurementHistoryStore(string? storageDirectory = null)
    {
        _storageDirectory = string.IsNullOrWhiteSpace(storageDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NetScope")
            : storageDirectory;
        _historyPath = Path.Combine(_storageDirectory, "history.json");
    }

    public string HistoryPath => _historyPath;

    public List<MeasurementRecord> GetAll()
    {
        if (!File.Exists(_historyPath))
            return new List<MeasurementRecord>();

        try
        {
            string json = File.ReadAllText(_historyPath);
            var list = JsonSerializer.Deserialize<List<MeasurementRecord>>(json) ?? new List<MeasurementRecord>();
            return list.OrderByDescending(r => r.TimestampUtc).ToList();
        }
        catch
        {
            return new List<MeasurementRecord>();
        }
    }

    public MeasurementRecord Add(MeasurementRecord record)
    {
        if (string.IsNullOrWhiteSpace(record.Id))
            record.Id = $"m-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        if (record.TimestampUtc == default)
            record.TimestampUtc = DateTime.UtcNow;
        if (string.IsNullOrWhiteSpace(record.Label))
            record.Label = $"Замер {DateTime.Now:dd.MM HH:mm}";

        var list = GetAll();
        list.Insert(0, record);

        // Ограничиваем историю разумным пределом (последние 100 записей)
        if (list.Count > 100)
            list = list.Take(100).ToList();

        SaveAll(list);
        return record;
    }

    public bool Delete(string id)
    {
        var list = GetAll();
        int removed = list.RemoveAll(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
            SaveAll(list);
        return removed > 0;
    }

    public static MeasurementRecord BuildFromLiveData(
        string label,
        string tag = "snapshot",
        WifiScanResult? wifi = null,
        SystemDiagnosticsReport? diagnostics = null,
        BufferbloatResult? bufferbloat = null,
        DnsBenchmarkResult? dns = null,
        SpeedTestResult? speedTest = null,
        string notes = "")
    {
        var connectedIface = wifi?.Interfaces.FirstOrDefault(i => !string.IsNullOrEmpty(i.ConnectedBssid));
        var connectedNet = wifi?.Networks.FirstOrDefault(n => n.IsConnected);
        var fastestDns = dns?.Results.FirstOrDefault(r => r.QueriesSucceeded > 0);

        int? issuesCount = diagnostics?.Checks.Count(c => c.Severity is DiagnosticSeverity.Critical or DiagnosticSeverity.Warning);
        bool? vpnActive = diagnostics?.DefaultRoutes.FirstOrDefault()?.IsVpnOrTunnel;

        return new MeasurementRecord
        {
            Id = $"m-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}",
            TimestampUtc = DateTime.UtcNow,
            Label = string.IsNullOrWhiteSpace(label) ? $"Замер {DateTime.Now:dd.MM HH:mm}" : label.Trim(),
            Tag = string.IsNullOrWhiteSpace(tag) ? "snapshot" : tag.Trim().ToLowerInvariant(),
            HealthScore = diagnostics?.HealthScore,
            ActiveIssuesCount = issuesCount,
            VpnActive = vpnActive,
            WifiSsid = connectedIface?.ConnectedSsid ?? connectedNet?.Ssid,
            WifiBssid = connectedIface?.ConnectedBssid ?? connectedNet?.Bssid,
            WifiBand = connectedNet?.Band ?? connectedIface?.Band ?? WifiBand.Unknown,
            WifiChannel = connectedNet?.Channel ?? (connectedIface is { Channel: > 0 } ? connectedIface.Channel : null),
            WifiWidthMhz = connectedNet?.ChannelWidthMhz,
            WifiRssiDbm = connectedNet?.RssiDbm,
            WifiLinkRxMbps = connectedIface is { RxRateMbps: > 0 } ? connectedIface.RxRateMbps : null,
            WifiLinkTxMbps = connectedIface is { TxRateMbps: > 0 } ? connectedIface.TxRateMbps : null,
            IdlePingMs = speedTest?.PingMs ?? bufferbloat?.IdlePingAvgMs,
            LoadedPingMs = bufferbloat?.LoadedPingAvgMs,
            BufferbloatIncreaseMs = bufferbloat?.LatencyIncreaseMs,
            BufferbloatGrade = bufferbloat?.Grade is { Length: > 0 } g && g != "-" ? g : null,
            DownloadMbps = speedTest?.DownloadMbps ?? bufferbloat?.EstimatedDownloadMbps,
            UploadMbps = speedTest?.UploadMbps,
            DnsFastestServer = fastestDns != null ? $"{fastestDns.ServerName} ({fastestDns.IpAddress})" : null,
            DnsFastestMs = fastestDns?.AvgMs,
            Notes = notes.Trim()
        };
    }

    public static MeasurementComparison Compare(MeasurementRecord before, MeasurementRecord after)
    {
        var items = new List<MeasurementDeltaItem>();

        AddHigherIsBetter(items, "Оценка системы", before.HealthScore, after.HealthScore, "б.");
        AddLowerIsBetter(items, "Активных проблем", before.ActiveIssuesCount, after.ActiveIssuesCount, "");
        AddHigherIsBetter(items, "Сигнал Wi-Fi (RSSI)", before.WifiRssiDbm, after.WifiRssiDbm, "dBm");
        AddHigherIsBetter(items, "Скорость линка RX", before.WifiLinkRxMbps, after.WifiLinkRxMbps, "Мбит/с");
        AddHigherIsBetter(items, "Скорость линка TX", before.WifiLinkTxMbps, after.WifiLinkTxMbps, "Мбит/с");
        AddHigherIsBetter(items, "Загрузка (Download)", before.DownloadMbps, after.DownloadMbps, "Мбит/с");
        AddHigherIsBetter(items, "Отдача (Upload)", before.UploadMbps, after.UploadMbps, "Мбит/с");
        AddLowerIsBetter(items, "Пинг в покое", before.IdlePingMs, after.IdlePingMs, "мс");
        AddLowerIsBetter(items, "Пинг под нагрузкой", before.LoadedPingMs, after.LoadedPingMs, "мс");
        AddLowerIsBetter(items, "Прирост Bufferbloat", before.BufferbloatIncreaseMs, after.BufferbloatIncreaseMs, "мс");
        AddLowerIsBetter(items, "Отклик DNS", before.DnsFastestMs, after.DnsFastestMs, "мс");

        int improvedCount = items.Count(i => i.Improved == true);
        int regressedCount = items.Count(i => i.Improved == false);

        string summary = (improvedCount, regressedCount) switch
        {
            (0, 0) => "Заметных изменений между замерами не зафиксировано.",
            ( > 0, 0) => $"Есть улучшения по {improvedCount} показателям без ухудшений.",
            (0, > 0) => $"Показатели ухудшились по {regressedCount} пунктам - стоит проверить изменения или откатить правку.",
            _ => $"Улучшилось показателей: {improvedCount}, ухудшилось: {regressedCount}."
        };

        return new MeasurementComparison
        {
            Before = before,
            After = after,
            Items = items,
            Summary = summary
        };
    }

    private static void AddHigherIsBetter(
        List<MeasurementDeltaItem> items,
        string metric,
        double? before,
        double? after,
        string unit)
    {
        if (!before.HasValue && !after.HasValue)
            return;

        double? diff = before.HasValue && after.HasValue ? Math.Round(after.Value - before.Value, 1) : null;
        bool? improved = diff.HasValue && Math.Abs(diff.Value) >= 0.5 ? diff.Value > 0 : null;

        items.Add(new MeasurementDeltaItem
        {
            Metric = metric,
            BeforeText = FormatValue(before, unit),
            AfterText = FormatValue(after, unit),
            DeltaText = FormatDelta(diff, unit),
            Improved = improved
        });
    }

    private static void AddLowerIsBetter(
        List<MeasurementDeltaItem> items,
        string metric,
        double? before,
        double? after,
        string unit)
    {
        if (!before.HasValue && !after.HasValue)
            return;

        double? diff = before.HasValue && after.HasValue ? Math.Round(after.Value - before.Value, 1) : null;
        bool? improved = diff.HasValue && Math.Abs(diff.Value) >= 0.5 ? diff.Value < 0 : null;

        items.Add(new MeasurementDeltaItem
        {
            Metric = metric,
            BeforeText = FormatValue(before, unit),
            AfterText = FormatValue(after, unit),
            DeltaText = FormatDelta(diff, unit),
            Improved = improved
        });
    }

    private static string FormatValue(double? value, string unit)
    {
        if (!value.HasValue) return "-";
        string num = value.Value.ToString("0.#", CultureInfo.InvariantCulture);
        return string.IsNullOrEmpty(unit) ? num : $"{num} {unit}";
    }

    private static string FormatDelta(double? diff, string unit)
    {
        if (!diff.HasValue) return "-";
        if (Math.Abs(diff.Value) < 0.1) return "0";
        string sign = diff.Value > 0 ? "+" : "";
        string num = diff.Value.ToString("0.#", CultureInfo.InvariantCulture);
        return string.IsNullOrEmpty(unit) ? $"{sign}{num}" : $"{sign}{num} {unit}";
    }

    private void SaveAll(List<MeasurementRecord> list)
    {
        Directory.CreateDirectory(_storageDirectory);
        string tmp = _historyPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(list, JsonOptions));
        File.Move(tmp, _historyPath, overwrite: true);
    }
}
