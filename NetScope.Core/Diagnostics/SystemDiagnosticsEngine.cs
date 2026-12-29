using NetScope.Core.Models;

namespace NetScope.Core.Diagnostics;

/// <summary>
/// Анализатор состояния сетевого стека Windows: выявляет реальные причины потерь скорости,
/// скачков пинга и проблем со сканированием Wi-Fi без плацебо-твиков.
/// </summary>
public static class SystemDiagnosticsEngine
{
    public static async Task<SystemDiagnosticsReport> RunAsync(
        WifiBand? knownActiveWifiBand = null,
        ICommandExecutor? executor = null,
        CancellationToken ct = default)
    {
        var probe = new WindowsSystemProbe(executor);
        var snapshot = await probe.CollectAsync(knownActiveWifiBand, ct).ConfigureAwait(false);
        return Evaluate(snapshot);
    }

    public static SystemDiagnosticsReport Evaluate(SystemDiagnosticsSnapshot snapshot)
    {
        var primaryWifi = snapshot.Adapters.FirstOrDefault(a => a.IsWifi && a.IsUp)
            ?? snapshot.Adapters.FirstOrDefault(a => a.IsWifi);

        var report = new SystemDiagnosticsReport
        {
            TimestampUtc = DateTime.UtcNow,
            IsAdministrator = snapshot.IsAdministrator,
            MachineName = snapshot.MachineName,
            OsVersion = snapshot.OsVersion,
            PrimaryWifiAdapterName = primaryWifi?.Name,
            PrimaryWifiAdapterDescription = primaryWifi?.Description,
            Adapters = snapshot.Adapters,
            RscStates = snapshot.RscStates,
            Bindings = snapshot.Bindings,
            DefaultRoutes = snapshot.DefaultRoutes,
            WifiPower = snapshot.WifiPower,
            TcpGlobal = snapshot.TcpGlobal,
            LocationPermission = snapshot.LocationPermission,
            Bluetooth = snapshot.Bluetooth,
            Errors = new List<string>(snapshot.ProbeWarnings)
        };

        EvaluateRsc(snapshot, primaryWifi, report);
        EvaluateBindings(snapshot, primaryWifi, report);
        EvaluateWifiPower(snapshot, primaryWifi, report);
        EvaluateBluetooth(snapshot, primaryWifi, report);
        EvaluateVpnAndRoutes(snapshot, report);
        EvaluateTcpAutoTuning(snapshot, report);
        EvaluateDeliveryOptimization(snapshot, report);
        EvaluateLocationPermission(snapshot, report);

        // Итоговая честная оценка состояния ПК (0..100)
        int score = 100;
        foreach (var check in report.Checks)
        {
            if (check.Severity == DiagnosticSeverity.Critical)
                score -= 25;
            else if (check.Severity == DiagnosticSeverity.Warning)
                score -= 10;
        }

        report.HealthScore = Math.Clamp(score, 0, 100);

        int criticalCount = report.Checks.Count(c => c.Severity == DiagnosticSeverity.Critical);
        int warningCount = report.Checks.Count(c => c.Severity == DiagnosticSeverity.Warning);

        report.OverallSummary = (criticalCount, warningCount) switch
        {
            ( > 0, _) => $"Найдены критические узкие места на ПК ({criticalCount} крит., {warningCount} предупр.) - они напрямую режут скорость или повышают пинг.",
            (0, > 0) => $"Критических проблем нет, но есть {warningCount} заметных фактора, на которые стоит обратить внимание.",
            _ => "Сетевые настройки Windows и адаптера в отличном состоянии - системных тормозов не найдено."
        };

        return report;
    }

    private static void EvaluateRsc(
        SystemDiagnosticsSnapshot snapshot,
        NetworkAdapterInfo? primaryWifi,
        SystemDiagnosticsReport report)
    {
        var physicalRsc = snapshot.RscStates
            .Where(r => !r.IsVirtual)
            .ToList();

        if (physicalRsc.Count == 0)
        {
            report.Checks.Add(new DiagnosticCheck
            {
                Id = "rsc",
                Title = "Объединение пакетов (RSC)",
                Category = DiagnosticCategory.Rsc,
                Severity = DiagnosticSeverity.Info,
                Summary = "Данные RSC для физических адаптеров недоступны.",
                Details = "Драйвер адаптера не сообщает состояние Receive Segment Coalescing через Windows CIM."
            });
            return;
        }

        var enabledWifiRsc = physicalRsc.Where(r => r.IsWifi && (r.Ipv4Enabled || r.Ipv6Enabled)).ToList();
        var enabledEthRsc = physicalRsc.Where(r => !r.IsWifi && (r.Ipv4Enabled || r.Ipv6Enabled)).ToList();

        if (enabledWifiRsc.Count > 0)
        {
            foreach (var rsc in enabledWifiRsc)
            {
                string fixId = $"disable-rsc:{rsc.AdapterName}";
                bool isKnownBuggy = rsc.IsKnownProblematicChip;

                report.AvailableFixes.Add(new FixActionDescriptor
                {
                    Id = fixId,
                    Title = $"Отключить RSC на «{rsc.AdapterName}»",
                    Description = "Отключает Receive Segment Coalescing (IPv4/IPv6) на Wi-Fi адаптере через Disable-NetAdapterRsc с сохранением отката.",
                    ActionType = FixActionType.DisableAdapterRsc,
                    TargetAdapter = rsc.AdapterName,
                    RequiresAdmin = true,
                    ExpectedImpact = "Устраняет падение скорости Wi-Fi в 2-4 раза и рывки на адаптерах Realtek / Intel."
                });

                report.Checks.Add(new DiagnosticCheck
                {
                    Id = $"rsc:{rsc.AdapterName}",
                    Title = $"RSC на Wi-Fi ({rsc.AdapterName})",
                    Category = DiagnosticCategory.Rsc,
                    Severity = isKnownBuggy ? DiagnosticSeverity.Critical : DiagnosticSeverity.Warning,
                    Summary = isKnownBuggy
                        ? $"На адаптере {rsc.AdapterDescription} включён RSC - известная причина резкого падения скорости Wi-Fi."
                        : $"На Wi-Fi адаптере «{rsc.AdapterName}» включён RSC (IPv4={rsc.Ipv4Enabled}, IPv6={rsc.Ipv6Enabled}).",
                    Details = "Receive Segment Coalescing объединяет входящие пакеты в драйвере. На многих картах Realtek (8821CE/8822CE/8852) и части Intel это вызывает конфликт с Windows и режет скорость в 2-4 раза.",
                    Recommendation = "Отключи RSC на этом Wi-Fi адаптере и повторно проверь скорость.",
                    CanAutoFix = true,
                    FixId = fixId,
                    TechnicalData = new Dictionary<string, string>
                    {
                        ["Adapter"] = rsc.AdapterName,
                        ["Description"] = rsc.AdapterDescription,
                        ["IPv4Enabled"] = rsc.Ipv4Enabled.ToString(),
                        ["IPv6Enabled"] = rsc.Ipv6Enabled.ToString()
                    }
                });
            }
        }
        else if (enabledEthRsc.Count > 0)
        {
            var names = string.Join(", ", enabledEthRsc.Select(r => r.AdapterName));
            report.Checks.Add(new DiagnosticCheck
            {
                Id = "rsc",
                Title = "Объединение пакетов (RSC)",
                Category = DiagnosticCategory.Rsc,
                Severity = DiagnosticSeverity.Info,
                Summary = $"На Wi-Fi RSC отключён, но включён на проводном адаптере ({names}).",
                Details = "На проводном Ethernet RSC обычно не вызывает таких сильных просадок, как на Wi-Fi, но при проблемах с кабелем его тоже можно отключить."
            });
        }
        else
        {
            string targetDesc = primaryWifi != null ? primaryWifi.Name : "физических адаптерах";
            report.Checks.Add(new DiagnosticCheck
            {
                Id = "rsc",
                Title = "Объединение пакетов (RSC)",
                Category = DiagnosticCategory.Rsc,
                Severity = DiagnosticSeverity.Ok,
                Summary = $"RSC на {targetDesc} отключён - тормозов из-за склейки пакетов нет.",
                Details = "Receive Segment Coalescing не активен на физических сетевых картах."
            });
        }
    }

    private static void EvaluateBindings(
        SystemDiagnosticsSnapshot snapshot,
        NetworkAdapterInfo? primaryWifi,
        SystemDiagnosticsReport report)
    {
        var activePhysicalNames = new HashSet<string>(
            snapshot.Adapters.Where(a => !a.IsVirtual && (a.IsUp || a.IsWifi)).Select(a => a.Name),
            StringComparer.OrdinalIgnoreCase);

        if (primaryWifi != null)
            activePhysicalNames.Add(primaryWifi.Name);

        var enabledBottlenecks = snapshot.Bindings
            .Where(b => b.Enabled && b.IsKnownBottleneck && activePhysicalNames.Contains(b.AdapterName))
            .ToList();

        if (enabledBottlenecks.Count == 0)
        {
            report.Checks.Add(new DiagnosticCheck
            {
                Id = "bindings",
                Title = "Сетевые фильтры адаптера (Npcap / VirtualBox)",
                Category = DiagnosticCategory.AdapterBindings,
                Severity = DiagnosticSeverity.Ok,
                Summary = "Лишние перехватчики пакетов (Npcap / VirtualBox) не привязаны к активным адаптерам.",
                Details = "Сторонние NDIS-фильтры не тормозят прохождение трафика."
            });
            return;
        }

        foreach (var binding in enabledBottlenecks)
        {
            bool isNpcap = binding.ComponentId.Contains("NPCAP", StringComparison.OrdinalIgnoreCase)
                || binding.DisplayName.Contains("Npcap", StringComparison.OrdinalIgnoreCase);
            bool isOnWifi = primaryWifi != null
                && string.Equals(binding.AdapterName, primaryWifi.Name, StringComparison.OrdinalIgnoreCase);

            string fixId = $"disable-binding:{binding.AdapterName}:{binding.ComponentId}";
            report.AvailableFixes.Add(new FixActionDescriptor
            {
                Id = fixId,
                Title = $"Отвязать «{binding.DisplayName}» от «{binding.AdapterName}»",
                Description = $"Отключает сетевую привязку {binding.ComponentId} на адаптере «{binding.AdapterName}» без удаления самой программы.",
                ActionType = FixActionType.DisableAdapterBinding,
                TargetAdapter = binding.AdapterName,
                ComponentId = binding.ComponentId,
                RequiresAdmin = true,
                ExpectedImpact = isNpcap
                    ? "Часто возвращает 30-50% потерянной скорости отдачи и снижает пинг на 5-15 мс."
                    : "Убирает лишний слой фильтрации NDIS-моста на Wi-Fi и стабилизирует задержку."
            });

            var severity = isNpcap && isOnWifi
                ? DiagnosticSeverity.Critical
                : DiagnosticSeverity.Warning;

            report.Checks.Add(new DiagnosticCheck
            {
                Id = $"binding:{binding.AdapterName}:{binding.ComponentId}",
                Title = $"Фильтр {binding.DisplayName} на «{binding.AdapterName}»",
                Category = DiagnosticCategory.AdapterBindings,
                Severity = severity,
                Summary = isNpcap
                    ? $"На адаптере «{binding.AdapterName}» висит активный драйвер-фильтр {binding.DisplayName}."
                    : $"К адаптеру «{binding.AdapterName}» привязан фильтр {binding.DisplayName}.",
                Details = isNpcap
                    ? "Фильтр Npcap (особенно Npcap Wi-Fi) пропускает через себя каждый пакет и на многих Wi-Fi адаптерах сильно режет скорость отдачи и добавляет задержку."
                    : "Фильтр сетевого моста VirtualBox добавляет лишнюю обработку в сетевой стек адаптера. Если ты не используешь режим «Сетевой мост» в VirtualBox через этот интерфейс, его безопаснее снять.",
                Recommendation = $"Сними галочку привязки «{binding.DisplayName}» с адаптера «{binding.AdapterName}» (саму программу удалять не нужно, всё можно вернуть назад).",
                CanAutoFix = true,
                FixId = fixId,
                TechnicalData = new Dictionary<string, string>
                {
                    ["Adapter"] = binding.AdapterName,
                    ["ComponentId"] = binding.ComponentId,
                    ["DisplayName"] = binding.DisplayName
                }
            });
        }
    }

    private static void EvaluateWifiPower(
        SystemDiagnosticsSnapshot snapshot,
        NetworkAdapterInfo? primaryWifi,
        SystemDiagnosticsReport report)
    {
        if (primaryWifi == null)
            return;

        var power = snapshot.WifiPower;
        if (!power.AcSettingIndex.HasValue && !power.DcSettingIndex.HasValue)
        {
            report.Checks.Add(new DiagnosticCheck
            {
                Id = "wifi-power",
                Title = "Питание Wi-Fi адаптера",
                Category = DiagnosticCategory.Power,
                Severity = DiagnosticSeverity.Info,
                Summary = "Не удалось прочитать режим энергосбережения Wi-Fi из схемы питания Windows.",
                Details = $"Активная схема: {power.ActiveSchemeName}."
            });
            return;
        }

        bool acSuboptimal = power.AcSettingIndex.HasValue && power.AcSettingIndex.Value > 0;
        bool dcAggressive = power.DcSettingIndex.HasValue && power.DcSettingIndex.Value >= 2;

        if (acSuboptimal || dcAggressive)
        {
            const string fixId = "wifi-power-max";
            report.AvailableFixes.Add(new FixActionDescriptor
            {
                Id = fixId,
                Title = "Включить «Макс. производительность» для Wi-Fi",
                Description = "Устанавливает режим питания беспроводного адаптера 0 (Максимальная производительность) от сети и от батареи в текущей схеме питания.",
                ActionType = FixActionType.SetWifiPowerMaxPerformance,
                RequiresAdmin = false,
                ExpectedImpact = "Убирает периодические скачки пинга и «засыпание» Wi-Fi."
            });

            report.Checks.Add(new DiagnosticCheck
            {
                Id = "wifi-power",
                Title = "Питание Wi-Fi адаптера",
                Category = DiagnosticCategory.Power,
                Severity = acSuboptimal ? DiagnosticSeverity.Warning : DiagnosticSeverity.Info,
                Summary = $"В схеме «{power.ActiveSchemeName}» включено энергосбережение Wi-Fi (от сети: {power.AcSettingLabel}, от батареи: {power.DcSettingLabel}).",
                Details = "При среднем или максимальном энергосбережении Windows периодически снижает мощность радиомодуля, что вызывает микрофризы и скачки пинга.",
                Recommendation = "Переключи питание адаптера беспроводной сети в «Максимальная производительность».",
                CanAutoFix = true,
                FixId = fixId,
                TechnicalData = new Dictionary<string, string>
                {
                    ["SchemeGuid"] = power.ActiveSchemeGuid,
                    ["SchemeName"] = power.ActiveSchemeName,
                    ["AcIndex"] = power.AcSettingIndex?.ToString() ?? "-",
                    ["DcIndex"] = power.DcSettingIndex?.ToString() ?? "-"
                }
            });
        }
        else
        {
            report.Checks.Add(new DiagnosticCheck
            {
                Id = "wifi-power",
                Title = "Питание Wi-Fi адаптера",
                Category = DiagnosticCategory.Power,
                Severity = DiagnosticSeverity.Ok,
                Summary = $"Питание Wi-Fi настроено оптимально (от сети: {power.AcSettingLabel}, от батареи: {power.DcSettingLabel}).",
                Details = $"Активная схема питания: {power.ActiveSchemeName}."
            });
        }
    }

    private static void EvaluateBluetooth(
        SystemDiagnosticsSnapshot snapshot,
        NetworkAdapterInfo? primaryWifi,
        SystemDiagnosticsReport report)
    {
        if (primaryWifi == null)
            return;

        var bt = snapshot.Bluetooth;
        if (!bt.HasActiveBluetooth)
        {
            report.Checks.Add(new DiagnosticCheck
            {
                Id = "bluetooth",
                Title = "Влияние Bluetooth на Wi-Fi",
                Category = DiagnosticCategory.Bluetooth,
                Severity = DiagnosticSeverity.Ok,
                Summary = "Активных Bluetooth-адаптеров не обнаружено - конфликта с Wi-Fi нет."
            });
            return;
        }

        if (bt.IsSingleAntennaWifiCombo)
        {
            bool on24 = bt.ActiveWifiBand == WifiBand.Band24GHz;
            report.Checks.Add(new DiagnosticCheck
            {
                Id = "bluetooth",
                Title = "Bluetooth на одноантенной Wi-Fi карте",
                Category = DiagnosticCategory.Bluetooth,
                Severity = on24 ? DiagnosticSeverity.Warning : DiagnosticSeverity.Info,
                Summary = on24
                    ? $"Активен Bluetooth на одноантенной карте ({primaryWifi.Description}) при работе Wi-Fi на 2,4 ГГц."
                    : $"Активен Bluetooth на одноантенной карте ({primaryWifi.Description}), но сейчас ты на 5 ГГц - влияние минимально.",
                Details = "На одноантенных комбинированных модулях (например Realtek 8821CE) Wi-Fi 2,4 ГГц и Bluetooth делят одну антенну и общий радиодиапазон. При активных наушниках/мышке на 2,4 ГГц скорость может падать вдвое.",
                Recommendation = on24
                    ? "Переключись на сеть 5 ГГц (если роутер поддерживает) или временно отключи Bluetooth на время нагрузок/игр."
                    : "Держись на диапазоне 5 ГГц - так Bluetooth практически не мешает Wi-Fi.",
                TechnicalData = new Dictionary<string, string>
                {
                    ["WifiAdapter"] = primaryWifi.Description,
                    ["BluetoothAdapters"] = string.Join("; ", bt.ActiveAdapters),
                    ["ActiveWifiBand"] = bt.ActiveWifiBand.ToString()
                }
            });
        }
        else
        {
            report.Checks.Add(new DiagnosticCheck
            {
                Id = "bluetooth",
                Title = "Влияние Bluetooth на Wi-Fi",
                Category = DiagnosticCategory.Bluetooth,
                Severity = DiagnosticSeverity.Ok,
                Summary = "Bluetooth активен, но твой Wi-Fi адаптер не относится к проблемным одноантенным комбо-картам.",
                Details = $"Найдено адаптеров Bluetooth: {string.Join(", ", bt.ActiveAdapters)}."
            });
        }
    }

    private static void EvaluateVpnAndRoutes(
        SystemDiagnosticsSnapshot snapshot,
        SystemDiagnosticsReport report)
    {
        var activeVpnAdapters = snapshot.Adapters.Where(a => a.IsVpn && a.IsUp).ToList();
        var defaultRoutes = snapshot.DefaultRoutes.OrderBy(r => r.TotalMetric).ToList();
        var primaryRoute = defaultRoutes.FirstOrDefault();

        if (primaryRoute != null && primaryRoute.IsVpnOrTunnel)
        {
            var nextNonVpn = defaultRoutes.FirstOrDefault(r => !r.IsVpnOrTunnel);
            string compareText = nextNonVpn != null
                ? $" (метрика {primaryRoute.TotalMetric} против {nextNonVpn.TotalMetric} у «{nextNonVpn.InterfaceAlias}»)"
                : $" (метрика {primaryRoute.TotalMetric})";

            report.Checks.Add(new DiagnosticCheck
            {
                Id = "vpn-routes",
                Title = "Активный VPN / туннель и маршруты",
                Category = DiagnosticCategory.VpnAndRoutes,
                Severity = DiagnosticSeverity.Warning,
                Summary = $"Весь интернет-трафик сейчас идёт через VPN/туннель «{primaryRoute.InterfaceAlias}»{compareText}.",
                Details = $"Активные VPN-интерфейсы: {string.Join(", ", activeVpnAdapters.Select(v => v.Name))}. Любые замеры скорости, пинга, DNS и трассировки MTR сейчас отражают путь через туннель, а не чистый канал провайдера.",
                Recommendation = "Если замеряешь реальную скорость Wi-Fi и провайдера - временно отключи VPN, иначе результаты будут занижены и с повышенным пингом.",
                TechnicalData = new Dictionary<string, string>
                {
                    ["PrimaryRouteInterface"] = primaryRoute.InterfaceAlias,
                    ["PrimaryRouteMetric"] = primaryRoute.TotalMetric.ToString(),
                    ["ActiveVpnCount"] = activeVpnAdapters.Count.ToString()
                }
            });
        }
        else if (activeVpnAdapters.Count > 0)
        {
            string names = string.Join(", ", activeVpnAdapters.Select(a => a.Name));
            report.Checks.Add(new DiagnosticCheck
            {
                Id = "vpn-routes",
                Title = "Активный VPN / туннель и маршруты",
                Category = DiagnosticCategory.VpnAndRoutes,
                Severity = DiagnosticSeverity.Info,
                Summary = $"Подняты виртуальные VPN-интерфейсы ({names}), но основной маршрут в интернет идёт напрямую через «{primaryRoute?.InterfaceAlias ?? "-"}».",
                Details = "Основной трафик не заворачивается в VPN (у VPN-маршрутов более высокая метрика или нет маршрута 0.0.0.0/0)."
            });
        }
        else
        {
            report.Checks.Add(new DiagnosticCheck
            {
                Id = "vpn-routes",
                Title = "Активный VPN / туннель и маршруты",
                Category = DiagnosticCategory.VpnAndRoutes,
                Severity = DiagnosticSeverity.Ok,
                Summary = primaryRoute != null
                    ? $"Активных VPN-туннелей нет, основной маршрут идёт через «{primaryRoute.InterfaceAlias}» (шлюз {primaryRoute.NextHop}, метрика {primaryRoute.TotalMetric})."
                    : "Активных VPN-туннелей не обнаружено."
            });
        }
    }

    private static void EvaluateTcpAutoTuning(
        SystemDiagnosticsSnapshot snapshot,
        SystemDiagnosticsReport report)
    {
        string level = snapshot.TcpGlobal.AutoTuningLevel;
        if (string.Equals(level, "normal", StringComparison.OrdinalIgnoreCase))
        {
            report.Checks.Add(new DiagnosticCheck
            {
                Id = "tcp-autotuning",
                Title = "TCP Auto-Tuning (окно приёма Windows)",
                Category = DiagnosticCategory.TcpStack,
                Severity = DiagnosticSeverity.Ok,
                Summary = "TCP Auto-Tuning работает в штатном режиме (normal).",
                Details = $"RSS: {snapshot.TcpGlobal.RssState}, ECN: {snapshot.TcpGlobal.EcnCapability}."
            });
            return;
        }

        if (string.Equals(level, "disabled", StringComparison.OrdinalIgnoreCase)
            || string.Equals(level, "restricted", StringComparison.OrdinalIgnoreCase)
            || string.Equals(level, "highlyrestricted", StringComparison.OrdinalIgnoreCase))
        {
            const string fixId = "tcp-autotuning-normal";
            report.AvailableFixes.Add(new FixActionDescriptor
            {
                Id = fixId,
                Title = "Вернуть TCP Auto-Tuning в режим normal",
                Description = "Выполняет netsh int tcp set global autotuninglevel=normal (стандартное значение Windows).",
                ActionType = FixActionType.SetTcpAutoTuningNormal,
                RequiresAdmin = true,
                ExpectedImpact = "Снимает искусственное ограничение скорости скачивания при высоком пинге."
            });

            report.Checks.Add(new DiagnosticCheck
            {
                Id = "tcp-autotuning",
                Title = "TCP Auto-Tuning (окно приёма Windows)",
                Category = DiagnosticCategory.TcpStack,
                Severity = string.Equals(level, "disabled", StringComparison.OrdinalIgnoreCase)
                    ? DiagnosticSeverity.Warning
                    : DiagnosticSeverity.Info,
                Summary = $"TCP Auto-Tuning установлен в «{level}» вместо стандартного «normal».",
                Details = "Отключение автонастройки окна TCP (часто после «ускорителей» интернета) искусственно режет скорость загрузки с удалённых серверов.",
                Recommendation = "Верни стандартный режим normal.",
                CanAutoFix = true,
                FixId = fixId
            });
        }
        else
        {
            report.Checks.Add(new DiagnosticCheck
            {
                Id = "tcp-autotuning",
                Title = "TCP Auto-Tuning (окно приёма Windows)",
                Category = DiagnosticCategory.TcpStack,
                Severity = DiagnosticSeverity.Info,
                Summary = $"Текущий режим TCP Auto-Tuning: {level}."
            });
        }
    }

    private static void EvaluateDeliveryOptimization(
        SystemDiagnosticsSnapshot snapshot,
        SystemDiagnosticsReport report)
    {
        int? mode = snapshot.DeliveryOptimizationMode;
        if (mode == 3)
        {
            const string fixId = "disable-delivery-p2p";
            report.AvailableFixes.Add(new FixActionDescriptor
            {
                Id = fixId,
                Title = "Отключить P2P-раздачу обновлений Windows в интернет",
                Description = "Переводит Delivery Optimization (DODownloadMode) в режим 0 (только HTTP), чтобы ПК не раздавал обновления чужим компьютерам в фоне.",
                ActionType = FixActionType.DisableDeliveryOptimizationP2P,
                RequiresAdmin = true,
                ExpectedImpact = "Убирает внезапные фоновые скачки пинга и забивание канала отдачи в играх и звонках."
            });

            report.Checks.Add(new DiagnosticCheck
            {
                Id = "delivery-optimization-p2p",
                Title = "P2P-раздача обновлений Windows (Delivery Optimization)",
                Category = DiagnosticCategory.DeliveryOptimization,
                Severity = DiagnosticSeverity.Warning,
                Summary = "Включена раздача обновлений Windows другим ПК через интернет (DODownloadMode = 3).",
                Details = "Служба Оптимизации доставки Windows может в фоне отдавать файлы обновлений по P2P, вызывая внезапные скачки пинга в играх и звонках.",
                Recommendation = "Отключи P2P-раздачу (режим только HTTP) - сами обновления Windows продолжат приходить штатно.",
                CanAutoFix = true,
                FixId = fixId,
                TechnicalData = new Dictionary<string, string> { ["DODownloadMode"] = "3 (LAN + Internet P2P)" }
            });
            return;
        }

        string modeDesc = mode switch
        {
            0 => "0 (только HTTP - P2P отключён)",
            1 => "1 (только локальная сеть)",
            2 => "2 (локальная сеть и группа)",
            99 => "99 (простой режим без P2P)",
            100 => "100 (обход Delivery Optimization)",
            null => "по умолчанию (внешняя P2P-раздача не включена)",
            _ => mode.Value.ToString()
        };

        report.Checks.Add(new DiagnosticCheck
        {
            Id = "delivery-optimization-p2p",
            Title = "P2P-раздача обновлений Windows (Delivery Optimization)",
            Category = DiagnosticCategory.DeliveryOptimization,
            Severity = DiagnosticSeverity.Ok,
            Summary = $"Внешняя P2P-раздача обновлений отключена - режим {modeDesc}.",
            Details = "Служба обновлений Windows не забивает канал отдачи фоновой раздачей в интернет."
        });
    }

    private static void EvaluateLocationPermission(
        SystemDiagnosticsSnapshot snapshot,
        SystemDiagnosticsReport report)
    {
        var loc = snapshot.LocationPermission;
        if (loc.IsAllowedForWifiScan)
        {
            report.Checks.Add(new DiagnosticCheck
            {
                Id = "location-permission",
                Title = "Доступ к местоположению (Windows 11 Wi-Fi)",
                Category = DiagnosticCategory.Location,
                Severity = DiagnosticSeverity.Ok,
                Summary = "Разрешения на доступ к Wi-Fi данным в Windows открыты.",
                Details = $"Система: {loc.SystemConsent}, пользователь: {loc.UserConsent}, классические приложения: {loc.DesktopAppsConsent}."
            });
        }
        else
        {
            report.Checks.Add(new DiagnosticCheck
            {
                Id = "location-permission",
                Title = "Доступ к местоположению (Windows 11 Wi-Fi)",
                Category = DiagnosticCategory.Location,
                Severity = DiagnosticSeverity.Warning,
                Summary = "Доступ к местоположению в Windows отключён - Windows 11 может блокировать список соседних Wi-Fi сетей.",
                Details = $"Система: {loc.SystemConsent}, пользователь: {loc.UserConsent}, классические приложения: {loc.DesktopAppsConsent}.",
                Recommendation = "Открой Параметры -> Конфиденциальность и защита -> Местоположение и включи доступ для классических приложений."
            });
        }
    }
}
