using System.Text.Json;
using NetScope.Core.Models;

namespace NetScope.Core.Diagnostics;

/// <summary>
/// Безопасное применение сетевых исправлений с предварительным снимком «До»
/// и честным откатом через %LocalAppData%\NetScope\rollback-log.json.
/// </summary>
public sealed class FixManager
{
    private const string WifiPowerSubgroupGuid = "19cbb8fa-5279-450e-9fac-8a3d5fedd0c1";
    private const string WifiPowerSettingGuid = "12bbebe6-58d6-4636-95bb-3217ef867c1a";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly HashSet<string> ValidTcpAutoTuningValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "disabled", "highlyrestricted", "restricted", "normal", "experimental"
    };

    private readonly ICommandExecutor _executor;
    private readonly string _storageDirectory;
    private readonly string _journalPath;
    private readonly Func<bool> _isAdminProvider;

    public FixManager(
        ICommandExecutor? executor = null,
        string? storageDirectory = null,
        Func<bool>? isAdminProvider = null)
    {
        _executor = executor ?? new WindowsCommandExecutor();
        _storageDirectory = string.IsNullOrWhiteSpace(storageDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NetScope")
            : storageDirectory;
        _journalPath = Path.Combine(_storageDirectory, "rollback-log.json");
        _isAdminProvider = isAdminProvider ?? WindowsSystemProbe.IsAdministrator;
    }

    public string JournalPath => _journalPath;

    public List<FixSnapshot> GetSnapshots()
    {
        if (!File.Exists(_journalPath))
            return new List<FixSnapshot>();

        try
        {
            string json = File.ReadAllText(_journalPath);
            return JsonSerializer.Deserialize<List<FixSnapshot>>(json) ?? new List<FixSnapshot>();
        }
        catch
        {
            return new List<FixSnapshot>();
        }
    }

    public async Task<FixExecutionResult> ApplyFixAsync(FixActionDescriptor fix, CancellationToken ct = default)
    {
        if (fix.RequiresAdmin && !_isAdminProvider())
        {
            return new FixExecutionResult
            {
                Success = false,
                RequiresAdmin = true,
                Message = "Для применения этого исправления нужны права администратора (UAC)."
            };
        }

        return fix.ActionType switch
        {
            FixActionType.DisableAdapterRsc => await ApplyRscFixAsync(fix, enable: false, ct).ConfigureAwait(false),
            FixActionType.EnableAdapterRsc => await ApplyRscFixAsync(fix, enable: true, ct).ConfigureAwait(false),
            FixActionType.DisableAdapterBinding => await ApplyBindingFixAsync(fix, enable: false, ct).ConfigureAwait(false),
            FixActionType.EnableAdapterBinding => await ApplyBindingFixAsync(fix, enable: true, ct).ConfigureAwait(false),
            FixActionType.SetWifiPowerMaxPerformance => await ApplyWifiPowerMaxAsync(fix, ct).ConfigureAwait(false),
            FixActionType.SetTcpAutoTuningNormal => await ApplyTcpAutoTuningNormalAsync(fix, ct).ConfigureAwait(false),
            FixActionType.DisableDeliveryOptimizationP2P => await ApplyDeliveryOptimizationP2PAsync(fix, ct).ConfigureAwait(false),
            _ => new FixExecutionResult
            {
                Success = false,
                Message = $"Неизвестный тип исправления: {fix.ActionType}."
            }
        };
    }

    public async Task<FixExecutionResult> RollbackAsync(string snapshotId, CancellationToken ct = default)
    {
        var snapshots = GetSnapshots();
        FixSnapshot? snapshot = string.Equals(snapshotId, "last", StringComparison.OrdinalIgnoreCase)
            ? snapshots.LastOrDefault(s => !s.IsRolledBack)
            : snapshots.FirstOrDefault(s => string.Equals(s.SnapshotId, snapshotId, StringComparison.OrdinalIgnoreCase));

        if (snapshot == null)
        {
            return new FixExecutionResult
            {
                Success = false,
                Message = string.Equals(snapshotId, "last", StringComparison.OrdinalIgnoreCase)
                    ? "Нет активных снимков для отката."
                    : $"Снимок «{snapshotId}» не найден в журнале откатов."
            };
        }

        if (snapshot.IsRolledBack)
        {
            return new FixExecutionResult
            {
                Success = false,
                SnapshotId = snapshot.SnapshotId,
                Message = $"Снимок «{snapshot.SnapshotId}» уже был откачен ранее ({snapshot.RolledBackUtc:u})."
            };
        }

        bool needsAdmin = snapshot.ActionType != FixActionType.SetWifiPowerMaxPerformance;
        if (needsAdmin && !_isAdminProvider())
        {
            return new FixExecutionResult
            {
                Success = false,
                RequiresAdmin = true,
                SnapshotId = snapshot.SnapshotId,
                Message = "Для отката этого исправления нужны права администратора (UAC)."
            };
        }

        CommandResult cmd = snapshot.ActionType switch
        {
            FixActionType.DisableAdapterRsc or FixActionType.EnableAdapterRsc =>
                await RollbackRscAsync(snapshot, ct).ConfigureAwait(false),
            FixActionType.DisableAdapterBinding or FixActionType.EnableAdapterBinding =>
                await RollbackBindingAsync(snapshot, ct).ConfigureAwait(false),
            FixActionType.SetWifiPowerMaxPerformance =>
                await RollbackWifiPowerAsync(snapshot, ct).ConfigureAwait(false),
            FixActionType.SetTcpAutoTuningNormal =>
                await RollbackTcpAutoTuningAsync(snapshot, ct).ConfigureAwait(false),
            FixActionType.SetAdapterDns =>
                await RollbackDnsAsync(snapshot, ct).ConfigureAwait(false),
            FixActionType.DisableDeliveryOptimizationP2P =>
                await RollbackDeliveryOptimizationAsync(snapshot, ct).ConfigureAwait(false),
            _ => new CommandResult(-1, string.Empty, "Неподдерживаемый тип снимка.")
        };

        if (cmd.ExitCode != 0)
        {
            return new FixExecutionResult
            {
                Success = false,
                SnapshotId = snapshot.SnapshotId,
                Message = $"Не удалось откатить «{snapshot.FixTitle}».",
                CommandOutput = cmd.StandardOutput,
                ErrorMessage = string.IsNullOrWhiteSpace(cmd.StandardError) ? $"Код выхода: {cmd.ExitCode}" : cmd.StandardError
            };
        }

        snapshot.IsRolledBack = true;
        snapshot.RolledBackUtc = DateTime.UtcNow;
        SaveSnapshots(snapshots);

        return new FixExecutionResult
        {
            Success = true,
            SnapshotId = snapshot.SnapshotId,
            Message = $"Откат «{snapshot.FixTitle}» выполнен - прежние настройки восстановлены.",
            CommandOutput = cmd.StandardOutput
        };
    }

    private async Task<FixExecutionResult> ApplyRscFixAsync(FixActionDescriptor fix, bool enable, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(fix.TargetAdapter))
            return new FixExecutionResult { Success = false, Message = "Не указано имя сетевого адаптера для RSC." };

        string escaped = EscapePsSingleQuotes(fix.TargetAdapter);
        var beforeCmd = await _executor.RunPowerShellAsync(
            $"Get-NetAdapterRsc -Name '{escaped}' | Select-Object IPv4Enabled, IPv6Enabled | ConvertTo-Json -Compress",
            ct: ct).ConfigureAwait(false);

        bool prevV4 = true;
        bool prevV6 = true;
        if (beforeCmd.ExitCode == 0 && !string.IsNullOrWhiteSpace(beforeCmd.StandardOutput))
        {
            TryParseBoolProps(beforeCmd.StandardOutput, "IPv4Enabled", "IPv6Enabled", out prevV4, out prevV6);
        }

        string cmdlet = enable ? "Enable-NetAdapterRsc" : "Disable-NetAdapterRsc";
        var applyCmd = await _executor.RunPowerShellAsync(
            $"$ErrorActionPreference = 'Stop'; {cmdlet} -Name '{escaped}' -IPv4 -IPv6",
            ct: ct).ConfigureAwait(false);

        if (applyCmd.ExitCode != 0)
        {
            return new FixExecutionResult
            {
                Success = false,
                Message = $"Не удалось изменить RSC на адаптере «{fix.TargetAdapter}».",
                CommandOutput = applyCmd.StandardOutput,
                ErrorMessage = applyCmd.StandardError
            };
        }

        var snapshot = RecordSnapshot(
            fix,
            previousState: new Dictionary<string, string>
            {
                ["IPv4Enabled"] = prevV4.ToString(),
                ["IPv6Enabled"] = prevV6.ToString()
            },
            appliedState: new Dictionary<string, string>
            {
                ["IPv4Enabled"] = enable.ToString(),
                ["IPv6Enabled"] = enable.ToString()
            });

        return new FixExecutionResult
        {
            Success = true,
            SnapshotId = snapshot.SnapshotId,
            Message = enable
                ? $"RSC на адаптере «{fix.TargetAdapter}» включён (снимок отката: {snapshot.SnapshotId})."
                : $"RSC на адаптере «{fix.TargetAdapter}» отключён (снимок отката: {snapshot.SnapshotId}).",
            CommandOutput = applyCmd.StandardOutput
        };
    }

    private async Task<CommandResult> RollbackRscAsync(FixSnapshot snapshot, CancellationToken ct)
    {
        string escaped = EscapePsSingleQuotes(snapshot.TargetAdapter ?? string.Empty);
        bool restoreV4 = !snapshot.PreviousState.TryGetValue("IPv4Enabled", out var v4) || bool.Parse(v4);
        bool restoreV6 = !snapshot.PreviousState.TryGetValue("IPv6Enabled", out var v6) || bool.Parse(v6);

        string v4Cmd = restoreV4
            ? $"Enable-NetAdapterRsc -Name '{escaped}' -IPv4"
            : $"Disable-NetAdapterRsc -Name '{escaped}' -IPv4";
        string v6Cmd = restoreV6
            ? $"Enable-NetAdapterRsc -Name '{escaped}' -IPv6"
            : $"Disable-NetAdapterRsc -Name '{escaped}' -IPv6";

        return await _executor.RunPowerShellAsync(
            $"$ErrorActionPreference = 'Stop'; {v4Cmd}; {v6Cmd}",
            ct: ct).ConfigureAwait(false);
    }

    private async Task<FixExecutionResult> ApplyBindingFixAsync(FixActionDescriptor fix, bool enable, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(fix.TargetAdapter) || string.IsNullOrWhiteSpace(fix.ComponentId))
            return new FixExecutionResult { Success = false, Message = "Не указан адаптер или ComponentId фильтра." };

        string escapedAdapter = EscapePsSingleQuotes(fix.TargetAdapter);
        string escapedComp = EscapePsSingleQuotes(fix.ComponentId);

        var beforeCmd = await _executor.RunPowerShellAsync(
            $"Get-NetAdapterBinding -Name '{escapedAdapter}' -ComponentID '{escapedComp}' | Select-Object Enabled | ConvertTo-Json -Compress",
            ct: ct).ConfigureAwait(false);

        bool prevEnabled = !enable;
        if (beforeCmd.ExitCode == 0 && !string.IsNullOrWhiteSpace(beforeCmd.StandardOutput))
        {
            TryParseSingleBool(beforeCmd.StandardOutput, "Enabled", out prevEnabled);
        }

        string cmdlet = enable ? "Enable-NetAdapterBinding" : "Disable-NetAdapterBinding";
        var applyCmd = await _executor.RunPowerShellAsync(
            $"$ErrorActionPreference = 'Stop'; {cmdlet} -Name '{escapedAdapter}' -ComponentID '{escapedComp}'",
            ct: ct).ConfigureAwait(false);

        if (applyCmd.ExitCode != 0)
        {
            return new FixExecutionResult
            {
                Success = false,
                Message = $"Не удалось изменить привязку «{fix.ComponentId}» на адаптере «{fix.TargetAdapter}».",
                CommandOutput = applyCmd.StandardOutput,
                ErrorMessage = applyCmd.StandardError
            };
        }

        var snapshot = RecordSnapshot(
            fix,
            previousState: new Dictionary<string, string>
            {
                ["Enabled"] = prevEnabled.ToString()
            },
            appliedState: new Dictionary<string, string>
            {
                ["Enabled"] = enable.ToString()
            });

        return new FixExecutionResult
        {
            Success = true,
            SnapshotId = snapshot.SnapshotId,
            Message = enable
                ? $"Фильтр «{fix.ComponentId}» включён на «{fix.TargetAdapter}» (снимок: {snapshot.SnapshotId})."
                : $"Фильтр «{fix.ComponentId}» отвязан от «{fix.TargetAdapter}» (снимок: {snapshot.SnapshotId}).",
            CommandOutput = applyCmd.StandardOutput
        };
    }

    private async Task<CommandResult> RollbackBindingAsync(FixSnapshot snapshot, CancellationToken ct)
    {
        string escapedAdapter = EscapePsSingleQuotes(snapshot.TargetAdapter ?? string.Empty);
        string escapedComp = EscapePsSingleQuotes(snapshot.ComponentId ?? string.Empty);
        bool restoreEnabled = !snapshot.PreviousState.TryGetValue("Enabled", out var en) || bool.Parse(en);

        string cmdlet = restoreEnabled ? "Enable-NetAdapterBinding" : "Disable-NetAdapterBinding";
        return await _executor.RunPowerShellAsync(
            $"$ErrorActionPreference = 'Stop'; {cmdlet} -Name '{escapedAdapter}' -ComponentID '{escapedComp}'",
            ct: ct).ConfigureAwait(false);
    }

    private async Task<FixExecutionResult> ApplyWifiPowerMaxAsync(FixActionDescriptor fix, CancellationToken ct)
    {
        var queryBefore = await _executor.RunPowerShellAsync(
            $"$s = (powercfg /getactivescheme 2>&1) -join \"`n\"; " +
            $"$q = (powercfg /query SCHEME_CURRENT {WifiPowerSubgroupGuid} {WifiPowerSettingGuid} 2>&1) -join \"`n\"; " +
            $"[PSCustomObject]@{{ scheme = $s; query = $q }} | ConvertTo-Json -Compress",
            ct: ct).ConfigureAwait(false);

        WifiPowerState prev = new();
        if (queryBefore.ExitCode == 0 && !string.IsNullOrWhiteSpace(queryBefore.StandardOutput))
        {
            try
            {
                using var doc = JsonDocument.Parse(ExtractJsonObject(queryBefore.StandardOutput));
                string schemeStr = doc.RootElement.TryGetProperty("scheme", out var sEl) ? sEl.GetString() ?? "" : "";
                string queryStr = doc.RootElement.TryGetProperty("query", out var qEl) ? qEl.GetString() ?? "" : "";
                prev = WindowsSystemProbe.ParsePowerCfgOutput(schemeStr, queryStr);
            }
            catch
            {
                // Продолжим с SCHEME_CURRENT
            }
        }

        string schemeTarget = string.IsNullOrWhiteSpace(prev.ActiveSchemeGuid) ? "SCHEME_CURRENT" : prev.ActiveSchemeGuid;
        string applyScript =
            $"$ErrorActionPreference = 'Stop'\n" +
            $"powercfg /setacvalueindex {schemeTarget} {WifiPowerSubgroupGuid} {WifiPowerSettingGuid} 0\n" +
            $"if ($LASTEXITCODE -ne 0) {{ exit $LASTEXITCODE }}\n" +
            $"powercfg /setdcvalueindex {schemeTarget} {WifiPowerSubgroupGuid} {WifiPowerSettingGuid} 0\n" +
            $"if ($LASTEXITCODE -ne 0) {{ exit $LASTEXITCODE }}\n" +
            $"powercfg /setactive {schemeTarget}\n" +
            $"exit $LASTEXITCODE";

        var applyCmd = await _executor.RunPowerShellAsync(applyScript, ct: ct).ConfigureAwait(false);
        if (applyCmd.ExitCode != 0)
        {
            return new FixExecutionResult
            {
                Success = false,
                Message = "Не удалось изменить схему питания Wi-Fi.",
                CommandOutput = applyCmd.StandardOutput,
                ErrorMessage = applyCmd.StandardError
            };
        }

        var snapshot = RecordSnapshot(
            fix,
            previousState: new Dictionary<string, string>
            {
                ["SchemeGuid"] = schemeTarget,
                ["AcIndex"] = (prev.AcSettingIndex ?? 0).ToString(),
                ["DcIndex"] = (prev.DcSettingIndex ?? 1).ToString()
            },
            appliedState: new Dictionary<string, string>
            {
                ["SchemeGuid"] = schemeTarget,
                ["AcIndex"] = "0",
                ["DcIndex"] = "0"
            });

        return new FixExecutionResult
        {
            Success = true,
            SnapshotId = snapshot.SnapshotId,
            Message = $"Питание Wi-Fi переведено в «Максимальная производительность» (снимок: {snapshot.SnapshotId}).",
            CommandOutput = applyCmd.StandardOutput
        };
    }

    private async Task<CommandResult> RollbackWifiPowerAsync(FixSnapshot snapshot, CancellationToken ct)
    {
        string schemeGuid = snapshot.PreviousState.TryGetValue("SchemeGuid", out var sg) && !string.IsNullOrWhiteSpace(sg)
            ? sg
            : "SCHEME_CURRENT";
        int acIdx = snapshot.PreviousState.TryGetValue("AcIndex", out var ac) && int.TryParse(ac, out int acNum) ? Math.Clamp(acNum, 0, 3) : 0;
        int dcIdx = snapshot.PreviousState.TryGetValue("DcIndex", out var dc) && int.TryParse(dc, out int dcNum) ? Math.Clamp(dcNum, 0, 3) : 1;

        string script =
            $"powercfg /setacvalueindex {schemeGuid} {WifiPowerSubgroupGuid} {WifiPowerSettingGuid} {acIdx}\n" +
            $"if ($LASTEXITCODE -ne 0) {{ exit $LASTEXITCODE }}\n" +
            $"powercfg /setdcvalueindex {schemeGuid} {WifiPowerSubgroupGuid} {WifiPowerSettingGuid} {dcIdx}\n" +
            $"if ($LASTEXITCODE -ne 0) {{ exit $LASTEXITCODE }}\n" +
            $"powercfg /setactive {schemeGuid}\n" +
            $"exit $LASTEXITCODE";

        return await _executor.RunPowerShellAsync(script, ct: ct).ConfigureAwait(false);
    }

    private async Task<FixExecutionResult> ApplyTcpAutoTuningNormalAsync(FixActionDescriptor fix, CancellationToken ct)
    {
        var beforeCmd = await _executor.RunPowerShellAsync("(netsh int tcp show global 2>&1) -join \"`n\"", ct: ct).ConfigureAwait(false);
        string prevLevel = "normal";
        if (beforeCmd.ExitCode == 0)
        {
            var parsed = WindowsSystemProbe.ParseTcpGlobalOutput(beforeCmd.StandardOutput);
            if (ValidTcpAutoTuningValues.Contains(parsed.AutoTuningLevel))
                prevLevel = parsed.AutoTuningLevel;
        }

        var applyCmd = await _executor.RunPowerShellAsync(
            "netsh int tcp set global autotuninglevel=normal; exit $LASTEXITCODE",
            ct: ct).ConfigureAwait(false);

        if (applyCmd.ExitCode != 0)
        {
            return new FixExecutionResult
            {
                Success = false,
                Message = "Не удалось вернуть TCP Auto-Tuning в режим normal.",
                CommandOutput = applyCmd.StandardOutput,
                ErrorMessage = applyCmd.StandardError
            };
        }

        var snapshot = RecordSnapshot(
            fix,
            previousState: new Dictionary<string, string> { ["AutoTuningLevel"] = prevLevel },
            appliedState: new Dictionary<string, string> { ["AutoTuningLevel"] = "normal" });

        return new FixExecutionResult
        {
            Success = true,
            SnapshotId = snapshot.SnapshotId,
            Message = $"TCP Auto-Tuning установлен в normal (прежнее значение: {prevLevel}, снимок: {snapshot.SnapshotId}).",
            CommandOutput = applyCmd.StandardOutput
        };
    }

    private async Task<CommandResult> RollbackTcpAutoTuningAsync(FixSnapshot snapshot, CancellationToken ct)
    {
        string prevLevel = snapshot.PreviousState.TryGetValue("AutoTuningLevel", out var lvl)
            && ValidTcpAutoTuningValues.Contains(lvl)
                ? lvl
                : "normal";

        return await _executor.RunPowerShellAsync(
            $"netsh int tcp set global autotuninglevel={prevLevel}; exit $LASTEXITCODE",
            ct: ct).ConfigureAwait(false);
    }

    private FixSnapshot RecordSnapshot(
        FixActionDescriptor fix,
        Dictionary<string, string> previousState,
        Dictionary<string, string> appliedState)
    {
        var snapshot = new FixSnapshot
        {
            SnapshotId = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}",
            CreatedUtc = DateTime.UtcNow,
            FixId = fix.Id,
            FixTitle = fix.Title,
            ActionType = fix.ActionType,
            TargetAdapter = fix.TargetAdapter,
            ComponentId = fix.ComponentId,
            PreviousState = previousState,
            AppliedState = appliedState
        };

        var list = GetSnapshots();
        list.Add(snapshot);
        SaveSnapshots(list);
        return snapshot;
    }

    private void SaveSnapshots(List<FixSnapshot> snapshots)
    {
        Directory.CreateDirectory(_storageDirectory);
        string tmpPath = _journalPath + ".tmp";
        string json = JsonSerializer.Serialize(snapshots, JsonOptions);
        File.WriteAllText(tmpPath, json);
        File.Move(tmpPath, _journalPath, overwrite: true);
    }

    private static string EscapePsSingleQuotes(string input)
        => input.Replace("'", "''");

    private static string ExtractJsonObject(string raw)
    {
        int objIdx = raw.IndexOf('{');
        int arrIdx = raw.IndexOf('[');
        int idx = (objIdx, arrIdx) switch
        {
            ( >= 0, >= 0) => Math.Min(objIdx, arrIdx),
            ( >= 0, < 0) => objIdx,
            ( < 0, >= 0) => arrIdx,
            _ => -1
        };
        return idx > 0 ? raw[idx..] : raw;
    }

    private static void TryParseBoolProps(string rawJson, string propA, string propB, out bool valA, out bool valB)
    {
        valA = true;
        valB = true;
        try
        {
            using var doc = JsonDocument.Parse(ExtractJsonObject(rawJson));
            var el = doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0
                ? doc.RootElement[0]
                : doc.RootElement;

            if (el.TryGetProperty(propA, out var a) && (a.ValueKind == JsonValueKind.True || a.ValueKind == JsonValueKind.False))
                valA = a.GetBoolean();
            if (el.TryGetProperty(propB, out var b) && (b.ValueKind == JsonValueKind.True || b.ValueKind == JsonValueKind.False))
                valB = b.GetBoolean();
        }
        catch
        {
            // Оставляем безопасные значения по умолчанию
        }
    }

    public void RecordExternalSnapshot(FixSnapshot snapshot)
    {
        var snapshots = GetSnapshots();
        snapshots.Add(snapshot);
        SaveSnapshots(snapshots);
    }

    private async Task<CommandResult> RollbackDnsAsync(FixSnapshot snapshot, CancellationToken ct)
    {
        var lines = new List<string> { "$ErrorActionPreference = 'Stop'" };
        foreach (var (adapter, prevValue) in snapshot.PreviousState)
        {
            string escaped = EscapePsSingleQuotes(adapter);
            if (string.IsNullOrWhiteSpace(prevValue) || string.Equals(prevValue, "DHCP", StringComparison.OrdinalIgnoreCase))
            {
                lines.Add($"Set-DnsClientServerAddress -InterfaceAlias '{escaped}' -ResetServerAddresses");
            }
            else
            {
                var ips = prevValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                string arr = string.Join(",", ips.Select(ip => $"'{EscapePsSingleQuotes(ip)}'"));
                lines.Add($"Set-DnsClientServerAddress -InterfaceAlias '{escaped}' -ServerAddresses @({arr})");
            }
        }
        lines.Add("ipconfig /flushdns | Out-Null");
        return await _executor.RunPowerShellAsync(string.Join("\n", lines), timeoutMs: 15000, ct).ConfigureAwait(false);
    }

    private async Task<FixExecutionResult> ApplyDeliveryOptimizationP2PAsync(FixActionDescriptor fix, CancellationToken ct)
    {
        int? prevMode = WindowsSystemProbe.ReadDeliveryOptimizationMode();
        const string regPath = @"HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Config";
        string script = $"New-Item -Path '{regPath}' -Force | Out-Null; Set-ItemProperty -Path '{regPath}' -Name 'DODownloadMode' -Type DWord -Value 0";

        var cmd = await _executor.RunPowerShellAsync(script, timeoutMs: 12000, ct).ConfigureAwait(false);
        if (cmd.ExitCode != 0)
        {
            return new FixExecutionResult
            {
                Success = false,
                Message = "Не удалось отключить P2P-раздачу обновлений Windows.",
                ErrorMessage = cmd.StandardError
            };
        }

        var snapshot = new FixSnapshot
        {
            SnapshotId = $"do-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}",
            CreatedUtc = DateTime.UtcNow,
            FixId = fix.Id,
            FixTitle = fix.Title,
            ActionType = FixActionType.DisableDeliveryOptimizationP2P,
            PreviousState = new Dictionary<string, string>
            {
                ["DODownloadMode"] = prevMode.HasValue ? prevMode.Value.ToString() : "MISSING"
            },
            AppliedState = new Dictionary<string, string>
            {
                ["DODownloadMode"] = "0"
            }
        };

        RecordExternalSnapshot(snapshot);
        return new FixExecutionResult
        {
            Success = true,
            SnapshotId = snapshot.SnapshotId,
            Message = "P2P-раздача обновлений Windows в интернет отключена (режим только HTTP). Изменение сохранено в журнал откатов."
        };
    }

    private async Task<CommandResult> RollbackDeliveryOptimizationAsync(FixSnapshot snapshot, CancellationToken ct)
    {
        const string regPath = @"HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Config";
        string prev = snapshot.PreviousState.GetValueOrDefault("DODownloadMode", "MISSING");
        string script = int.TryParse(prev, out int prevVal)
            ? $"New-Item -Path '{regPath}' -Force | Out-Null; Set-ItemProperty -Path '{regPath}' -Name 'DODownloadMode' -Type DWord -Value {prevVal}"
            : $"Remove-ItemProperty -Path '{regPath}' -Name 'DODownloadMode' -ErrorAction SilentlyContinue";

        return await _executor.RunPowerShellAsync(script, timeoutMs: 12000, ct).ConfigureAwait(false);
    }

    private static void TryParseSingleBool(string rawJson, string prop, out bool value)
    {
        value = true;
        try
        {
            using var doc = JsonDocument.Parse(ExtractJsonObject(rawJson));
            var el = doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0
                ? doc.RootElement[0]
                : doc.RootElement;

            if (el.TryGetProperty(prop, out var p) && (p.ValueKind == JsonValueKind.True || p.ValueKind == JsonValueKind.False))
                value = p.GetBoolean();
        }
        catch
        {
            // Оставляем безопасное значение по умолчанию
        }
    }
}
