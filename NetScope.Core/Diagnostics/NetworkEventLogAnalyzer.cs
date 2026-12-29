using System.Text.Json;

namespace NetScope.Core.Diagnostics;

public sealed class NetworkIncidentEvent
{
    public string TimestampLocal { get; set; } = string.Empty;
    public DateTimeOffset? TimestampUtc { get; set; }
    public string Source { get; set; } = string.Empty;
    public int EventId { get; set; }
    public string Severity { get; set; } = "info"; // "crit" | "warn" | "info"
    public string Title { get; set; } = string.Empty;
    public string Explanation { get; set; } = string.Empty;
}

public sealed class NetworkEventsReport
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public int HoursAnalyzed { get; set; } = 24;
    public int DnsProbeFailuresCount { get; set; }
    public int DriverErrorsCount { get; set; }
    public int PortExhaustionCount { get; set; }
    public int WifiDisconnectsCount { get; set; }
    public string Summary { get; set; } = string.Empty;
    public List<NetworkIncidentEvent> Events { get; set; } = new();
}

/// <summary>
/// Анализатор реальных сетевых событий Windows за последние 24 часа:
/// находит причины «Без подключения к Интернету» (NCSI SuspectDnsProbeFailed),
/// падения фильтров/драйверов (VBoxNetLwf, Realtek), исчерпание портов (Tcpip 4231/4266)
/// и реальные отключения Wi-Fi (WLAN-AutoConfig 8003).
/// </summary>
public sealed class NetworkEventLogAnalyzer
{
    private readonly ICommandExecutor _executor;

    public NetworkEventLogAnalyzer(ICommandExecutor? executor = null)
    {
        _executor = executor ?? new WindowsCommandExecutor();
    }

    public async Task<NetworkEventsReport> AnalyzeLast24HoursAsync(CancellationToken ct = default)
    {
        var report = new NetworkEventsReport { TimestampUtc = DateTime.UtcNow, HoursAnalyzed = 24 };
        if (!OperatingSystem.IsWindows())
        {
            report.Summary = "Анализ журналов Windows доступен только в Windows.";
            return report;
        }

        const string script = @"
$since = (Get-Date).AddHours(-24)
$items = New-Object System.Collections.Generic.List[object]

# 1. NCSI (провалы проверки интернета / DNS)
Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-NCSI/Operational'; StartTime=$since} -MaxEvents 40 -ErrorAction SilentlyContinue |
  Where-Object { $_.Message -match 'SuspectDnsProbeFailed|PassiveProbeFailed|ActiveProbeFailed|Локальная|Отсутствует' } |
  Select-Object -First 15 | ForEach-Object {
    $items.Add([PSCustomObject]@{
      t = $_.TimeCreated.ToString('dd.MM HH:mm:ss')
      ts = $_.TimeCreated.ToUniversalTime().ToString('o')
      src = 'NCSI'
      id = $_.Id
      msg = ($_.Message -split ""`n"")[0]
    })
  }

# 2. System (ошибки драйверов и исчерпание портов Tcpip 4231/4266)
Get-WinEvent -FilterHashtable @{LogName='System'; StartTime=$since} -ErrorAction SilentlyContinue |
  Where-Object { $_.Level -le 3 -and ($_.ProviderName -match 'VBoxNetLwf|rtw|Realtek|Netwtw|NDIS|Tcpip|Dhcp|DNS|NlaSvc|Wintun') } |
  Select-Object -First 20 | ForEach-Object {
    $items.Add([PSCustomObject]@{
      t = $_.TimeCreated.ToString('dd.MM HH:mm:ss')
      ts = $_.TimeCreated.ToUniversalTime().ToString('o')
      src = $_.ProviderName
      id = $_.Id
      msg = ($_.Message -split ""`n"")[0]
    })
  }

# 3. WLAN-AutoConfig (реальные отключения Wi-Fi 8002 / 8003)
Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-WLAN-AutoConfig/Operational'; StartTime=$since} -MaxEvents 40 -ErrorAction SilentlyContinue |
  Where-Object { $_.Id -in 8002, 8003 } |
  Select-Object -First 10 | ForEach-Object {
    $items.Add([PSCustomObject]@{
      t = $_.TimeCreated.ToString('dd.MM HH:mm:ss')
      ts = $_.TimeCreated.ToUniversalTime().ToString('o')
      src = 'WLAN'
      id = $_.Id
      msg = ($_.Message -split ""`n"")[0]
    })
  }

@($items) | ConvertTo-Json -Compress
";

        var cmd = await _executor.RunPowerShellAsync(script, timeoutMs: 15000, ct).ConfigureAwait(false);
        if (cmd.ExitCode != 0 || string.IsNullOrWhiteSpace(cmd.StandardOutput))
        {
            report.Summary = "Критических сетевых сбоев за последние 24 часа не зафиксировано.";
            return report;
        }

        try
        {
            ParseEventsJson(cmd.StandardOutput, report);
        }
        catch
        {
            report.Summary = "Не удалось разобрать события журнала Windows.";
        }

        return report;
    }

    public static void ParseEventsJson(string rawJson, NetworkEventsReport report)
    {
        int start = Math.Min(
            rawJson.IndexOf('[') is var a && a >= 0 ? a : int.MaxValue,
            rawJson.IndexOf('{') is var b && b >= 0 ? b : int.MaxValue);
        if (start == int.MaxValue)
            return;

        using var doc = JsonDocument.Parse(rawJson[start..]);
        var elements = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().ToList()
            : [doc.RootElement];

        foreach (var el in elements)
        {
            string t = el.TryGetProperty("t", out var tEl) ? tEl.GetString() ?? "" : "";
            string ts = el.TryGetProperty("ts", out var tsEl) ? tsEl.GetString() ?? "" : "";
            string src = el.TryGetProperty("src", out var sEl) ? sEl.GetString() ?? "" : "";
            int id = el.TryGetProperty("id", out var iEl) && iEl.TryGetInt32(out int n) ? n : 0;
            string msg = el.TryGetProperty("msg", out var mEl) ? mEl.GetString() ?? "" : "";

            var mapped = ClassifyEvent(t, src, id, msg);
            if (mapped == null) continue;

            if (!string.IsNullOrWhiteSpace(ts)
                && DateTimeOffset.TryParse(ts, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var parsedTs))
            {
                mapped.TimestampUtc = parsedTs;
            }
            else if (DateTime.TryParseExact(t, "dd.MM HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out var parsedLocal))
            {
                mapped.TimestampUtc = new DateTimeOffset(parsedLocal).ToUniversalTime();
            }

            report.Events.Add(mapped);
            if (src == "NCSI" && msg.Contains("SuspectDnsProbeFailed", StringComparison.OrdinalIgnoreCase))
                report.DnsProbeFailuresCount++;
            else if (src.Equals("Tcpip", StringComparison.OrdinalIgnoreCase) && (id == 4231 || id == 4266))
                report.PortExhaustionCount++;
            else if (src == "WLAN" && (id == 8002 || id == 8003))
                report.WifiDisconnectsCount++;
            else if (mapped.Severity is "crit" or "warn")
                report.DriverErrorsCount++;
        }

        report.Events = report.Events
            .OrderByDescending(e => e.TimestampUtc ?? DateTimeOffset.MinValue)
            .ThenByDescending(e => e.TimestampLocal, StringComparer.Ordinal)
            .Take(30)
            .ToList();

        var reasons = new List<string>();
        if (report.DnsProbeFailuresCount > 0)
            reasons.Add($"провалы DNS-проверки NCSI ({report.DnsProbeFailuresCount} раз - вызывает «Без подключения к Интернету»)");
        if (report.DriverErrorsCount > 0)
            reasons.Add($"ошибки сетевого драйвера/фильтра ({report.DriverErrorsCount} раз)");
        if (report.PortExhaustionCount > 0)
            reasons.Add($"нехватка TCP/UDP портов ({report.PortExhaustionCount} раз)");
        if (report.WifiDisconnectsCount > 0)
            reasons.Add($"отключения Wi-Fi ({report.WifiDisconnectsCount} раз)");

        report.Summary = reasons.Count > 0
            ? "За последние 24 часа найдены причины сбоев: " + string.Join("; ", reasons) + "."
            : "За последние 24 часа серьёзных сетевых сбоев в журналах Windows не зафиксировано.";
    }

    private static NetworkIncidentEvent? ClassifyEvent(string t, string src, int id, string msg)
    {
        if (src == "NCSI" && msg.Contains("SuspectDnsProbeFailed", StringComparison.OrdinalIgnoreCase))
        {
            return new NetworkIncidentEvent
            {
                TimestampLocal = t,
                Source = "NCSI",
                EventId = id,
                Severity = "warn",
                Title = "Windows пометила Wi-Fi как «Без подключения к Интернету» (сбой DNS)",
                Explanation = "DNS-проверка Windows не получила ответа (часто бывает, когда на Wi-Fi стоит DNS роутера при включённом VPN). Помогает переключение DNS на 1.1.1.1 или 77.88.8.8."
            };
        }

        if (src.Equals("VBoxNetLwf", StringComparison.OrdinalIgnoreCase))
        {
            return new NetworkIncidentEvent
            {
                TimestampLocal = t,
                Source = src,
                EventId = id,
                Severity = "crit",
                Title = "Внутренняя ошибка фильтра VirtualBox NDIS6 (VBoxNetLwf)",
                Explanation = "Фильтр моста VirtualBox на сетевом адаптере упал с ошибкой. Отвяжи его в разделе «Адаптер и ПК -> Проверки и фиксы»."
            };
        }

        if (src.Equals("Tcpip", StringComparison.OrdinalIgnoreCase) && (id == 4231 || id == 4266))
        {
            return new NetworkIncidentEvent
            {
                TimestampLocal = t,
                Source = "Tcpip",
                EventId = id,
                Severity = "warn",
                Title = id == 4266 ? "Закончились свободные UDP-порты Windows" : "Закончились свободные TCP-порты Windows",
                Explanation = "Какая-то программа или VPN открыла слишком много соединений - на 1-2 минуты перестают уходить новые запросы и DNS. Проверь «Домашняя сеть -> Программы в сети»."
            };
        }

        if (src == "WLAN" && id == 8003)
        {
            return new NetworkIncidentEvent
            {
                TimestampLocal = t,
                Source = "WLAN",
                EventId = id,
                Severity = "info",
                Title = "Отключение от сети Wi-Fi",
                Explanation = msg
            };
        }

        if (src == "WLAN" && id == 8002)
        {
            return new NetworkIncidentEvent
            {
                TimestampLocal = t,
                Source = "WLAN",
                EventId = id,
                Severity = "warn",
                Title = "Сбой подключения к Wi-Fi",
                Explanation = msg
            };
        }

        if (src != "NCSI")
        {
            return new NetworkIncidentEvent
            {
                TimestampLocal = t,
                Source = src,
                EventId = id,
                Severity = "warn",
                Title = $"Сетевое событие {src} (ID {id})",
                Explanation = msg
            };
        }

        return null;
    }
}
