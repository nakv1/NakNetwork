using NetScope.Core.Models;

namespace NetScope.Core.Wifi;

/// <summary>
/// Умный расчёт загруженности каналов и подбор настроек роутера с учётом RSSI,
/// ширины полосы, совместимости с умным домом (без DFS) и собственных IoT-спутников.
/// </summary>
public static class ChannelAdvisor
{
    private static readonly int[] NonOverlapping24 = [1, 6, 11];
    private static readonly int[] NonDfs5 = [36, 40, 44, 48, 149, 153, 157, 161];
    private static readonly int[] Dfs5 = [52, 56, 60, 64, 100, 104, 108, 112, 116, 132, 136, 140];

    public static ChannelAdviceReport Analyze(
        IReadOnlyList<WifiNetworkInfo> networks,
        ChannelAdviceOptions? options = null)
    {
        options ??= new ChannelAdviceOptions();

        var report = new ChannelAdviceReport
        {
            SmartHomeCompatibilityMode = options.SmartHomeCompatibilityMode
        };

        var (own24, own5) = IdentifyOwnNetworks(networks, options);

        // Выявляем свои IoT-спутники (например, Espressif на том же канале, что свой 2.4 роутер)
        var companions = DetectCompanionDevices(networks, own24);
        report.DetectedCompanionDevices = companions;
        var companionBssids = new HashSet<string>(companions.Select(c => c.Bssid), StringComparer.OrdinalIgnoreCase);
        foreach (var net in networks)
        {
            net.IsOwnCompanionDevice = companionBssids.Contains(net.Bssid);
        }

        // Все BSSID нашего роутера исключаем из расчёта помех
        var ownBssids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (own24 != null) ownBssids.Add(own24.Bssid);
        if (own5 != null) ownBssids.Add(own5.Bssid);
        foreach (var c in companions) ownBssids.Add(c.Bssid);

        var nets24 = networks.Where(n => n.Band == WifiBand.Band24GHz).ToList();
        var nets5 = networks.Where(n => n.Band == WifiBand.Band5GHz).ToList();

        if (nets24.Count > 0)
            report.Band24 = Analyze24GHz(nets24, own24, ownBssids, companions);

        if (nets5.Count > 0)
            report.Band5 = Analyze5GHz(nets5, own5, ownBssids, options);

        DetectBandSteeringAndRepeaters(networks, own24, own5, report);

        return report;
    }

    private static void DetectBandSteeringAndRepeaters(
        IReadOnlyList<WifiNetworkInfo> networks,
        WifiNetworkInfo? own24,
        WifiNetworkInfo? own5,
        ChannelAdviceReport report)
    {
        // 1. Склеенные 2,4 и 5 ГГц под одним именем (Band Steering / Smart Connect)
        if (own24 != null && own5 != null
            && !own24.IsHidden && !own5.IsHidden
            && string.Equals(own24.Ssid, own5.Ssid, StringComparison.OrdinalIgnoreCase))
        {
            report.BandSteeringDetected = true;
            if (own24.IsConnected)
            {
                report.RouterHints.Add(
                    $"Сеть «{own24.Ssid}» объединяет 2,4 и 5 ГГц в одно имя (Band Steering), и сейчас ПК сидит на более медленном 2,4 ГГц (хотя 5 ГГц доступен с сигналом {own5.RssiDbm} dBm). Рекомендуется разделить имена сетей в роутере (добавить _5G).");
            }
            else
            {
                report.RouterHints.Add(
                    $"Сеть «{own5.Ssid}» использует общее имя для 2,4 и 5 ГГц (Band Steering / Smart Connect). Если телефоны или ноутбук периодически проседают по скорости, лучше разделить диапазоны на два имени.");
            }
        }

        // 2. Повторяющиеся SSID на разных физических точках (репитеры / Mesh)
        string? primarySsid = own5?.Ssid ?? own24?.Ssid;
        if (!string.IsNullOrWhiteSpace(primarySsid))
        {
            var sameSsidNodes = networks
                .Where(n => !n.IsHidden && string.Equals(n.Ssid, primarySsid, StringComparison.OrdinalIgnoreCase))
                .ToList();

            // Считаем сколько разных физических устройств вещают это имя
            var physicalClusters = new List<WifiNetworkInfo>();
            foreach (var node in sameSsidNodes)
            {
                if (!physicalClusters.Any(p => OuiDatabase.IsSamePhysicalDevice(p.Bssid, node.Bssid)))
                    physicalClusters.Add(node);
            }

            if (physicalClusters.Count >= 2)
            {
                report.MeshOrRepeaterDetected = true;
                report.RouterHints.Add(
                    $"Обнаружено несколько точек с именем «{primarySsid}» ({physicalClusters.Count} устройства - репитер или Mesh). Чтобы узлы не отваливались, закрепи на основном роутере постоянный не-DFS канал и отключи автовыбор канала.");
            }
        }
    }

    private static (WifiNetworkInfo? Own24, WifiNetworkInfo? Own5) IdentifyOwnNetworks(
        IReadOnlyList<WifiNetworkInfo> networks,
        ChannelAdviceOptions options)
    {
        WifiNetworkInfo? connected = networks.FirstOrDefault(n =>
            n.IsConnected || (!string.IsNullOrEmpty(options.ConnectedBssid)
                && string.Equals(n.Bssid, options.ConnectedBssid, StringComparison.OrdinalIgnoreCase)));

        WifiNetworkInfo? own24 = !string.IsNullOrWhiteSpace(options.PreferredOwnSsid24)
            ? networks.FirstOrDefault(n => n.Band == WifiBand.Band24GHz
                && string.Equals(n.Ssid, options.PreferredOwnSsid24, StringComparison.OrdinalIgnoreCase))
            : null;

        WifiNetworkInfo? own5 = !string.IsNullOrWhiteSpace(options.PreferredOwnSsid5)
            ? networks.FirstOrDefault(n => n.Band == WifiBand.Band5GHz
                && string.Equals(n.Ssid, options.PreferredOwnSsid5, StringComparison.OrdinalIgnoreCase))
            : null;

        if (connected != null)
        {
            if (connected.Band == WifiBand.Band24GHz && own24 == null)
                own24 = connected;
            else if (connected.Band == WifiBand.Band5GHz && own5 == null)
                own5 = connected;

            // Ищем парный диапазон того же физического роутера по MAC (±8 на последнем байте) или по имени
            if (own24 == null)
            {
                own24 = networks
                    .Where(n => n.Band == WifiBand.Band24GHz && OuiDatabase.IsSamePhysicalDevice(n.Bssid, connected.Bssid))
                    .OrderByDescending(n => n.RssiDbm)
                    .FirstOrDefault();
            }

            if (own5 == null)
            {
                own5 = networks
                    .Where(n => n.Band == WifiBand.Band5GHz && OuiDatabase.IsSamePhysicalDevice(n.Bssid, connected.Bssid))
                    .OrderByDescending(n => n.RssiDbm)
                    .FirstOrDefault();
            }
        }

        return (own24, own5);
    }

    private static List<WifiNetworkInfo> DetectCompanionDevices(
        IReadOnlyList<WifiNetworkInfo> networks,
        WifiNetworkInfo? own24)
    {
        var result = new List<WifiNetworkInfo>();
        if (own24 == null || own24.Channel <= 0)
            return result;

        foreach (var net in networks)
        {
            if (net.Band != WifiBand.Band24GHz) continue;
            if (string.Equals(net.Bssid, own24.Bssid, StringComparison.OrdinalIgnoreCase)) continue;

            // Устройство умного дома (Espressif/Tuya/Xiaomi IoT) со скрытым или открытым AP
            // на том же канале, что и наш роутер, и с достаточно сильным сигналом (рядом с нами)
            bool isIoT = net.IsKnownIoTVendor || net.Vendor.Contains("Espressif", StringComparison.OrdinalIgnoreCase);
            bool sameChannel = net.Channel == own24.Channel;
            bool openOrHidden = net.IsHidden || net.Security == "Open";
            bool nearUs = net.RssiDbm >= -72;

            if (isIoT && sameChannel && openOrHidden && nearUs)
            {
                result.Add(net);
            }
        }

        return result;
    }

    private static BandRecommendation Analyze24GHz(
        List<WifiNetworkInfo> nets24,
        WifiNetworkInfo? own24,
        HashSet<string> ownBssids,
        List<WifiNetworkInfo> companions)
    {
        var neighbors = nets24.Where(n => !ownBssids.Contains(n.Bssid)).ToList();
        var scores = new List<ChannelScore>();

        for (int ch = 1; ch <= 13; ch++)
        {
            scores.Add(EvaluateChannel24(ch, neighbors));
        }

        // Рекомендуем строго из непересекающейся тройки 1, 6, 11
        var best = scores
            .Where(s => NonOverlapping24.Contains(s.Channel))
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.InterferenceWeight)
            .First();

        // Ширина полосы на 2.4 ГГц: 40 МГц допустима только если в эфире почти нет соседей
        int strongNeighbors = neighbors.Count(n => n.RssiDbm >= -80);
        int recommendedWidth = strongNeighbors <= 1 ? 40 : 20;

        ChannelScore? currentScore = own24 is { Channel: >= 1 and <= 13 }
            ? scores.FirstOrDefault(s => s.Channel == own24.Channel)
            : null;

        bool widthMismatch = own24 != null && own24.ChannelWidthMhz != recommendedWidth;
        bool nonStandardChannel = own24 != null && !NonOverlapping24.Contains(own24.Channel);
        bool significantlyBetter = currentScore != null && (best.Score - currentScore.Score) >= 8;
        bool shouldChange = own24 == null || widthMismatch || nonStandardChannel || significantlyBetter;

        var rec = new BandRecommendation
        {
            Band = WifiBand.Band24GHz,
            OwnSsid = own24?.Ssid,
            OwnBssid = own24?.Bssid,
            CurrentChannel = own24?.Channel,
            CurrentWidthMhz = own24?.ChannelWidthMhz,
            CurrentRssiDbm = own24?.RssiDbm,
            CurrentChannelScore = currentScore?.Score,
            RecommendedChannel = best.Channel,
            RecommendedWidthMhz = recommendedWidth,
            RecommendedChannelScore = best.Score,
            RecommendedIsDfs = false,
            ShouldChange = shouldChange,
            ChannelScores = scores
        };

        if (own24 != null && own24.ChannelWidthMhz > 20 && recommendedWidth == 20)
        {
            rec.Reasons.Add(
                $"Сейчас стоит ширина {own24.ChannelWidthMhz} МГц (диапазон {own24.ChannelRangeLabel}) - в многоквартирном доме она собирает помехи сразу от {neighbors.Count(n => RangesOverlap(own24.ChannelRangeStart, own24.ChannelRangeEnd, n.ChannelRangeStart, n.ChannelRangeEnd))} соседних сетей. Сужение до 20 МГц резко снизит коллизии.");
        }

        if (nonStandardChannel && own24 != null)
        {
            rec.Reasons.Add(
                $"Текущий канал {own24.Channel} промежуточный и перекрывается сразу с двумя стандартными каналами. Для 2,4 ГГц лучше использовать 1, 6 или 11.");
        }

        rec.Reasons.Add(
            $"Канал {best.Channel} сейчас самый чистый из тройки 1/6/11 (оценка {best.Score}/100, пересечений: {best.OverlappingNetworksCount}, самый громкий сосед: {(best.OverlappingNetworksCount > 0 ? $"{best.StrongestNeighborRssiDbm} dBm" : "нет")}).");

        if (companions.Count > 0)
        {
            rec.Warnings.Add(
                $"Обнаружен ваш прибор умного дома ({companions[0].Vendor}, MAC {companions[0].Bssid}) на текущем канале {own24?.Channel} ({companions[0].RssiDbm} dBm). Он автоматически переедет вслед за роутером и не мешает выбору канала.");
        }

        rec.Summary = shouldChange
            ? $"Выстави канал {best.Channel} и ширину {recommendedWidth} МГц (сейчас: {(own24 != null ? $"канал {own24.Channel} / {own24.ChannelWidthMhz} МГц" : "не определено")})."
            : $"На 2,4 ГГц всё настроено оптимально (канал {own24?.Channel}, ширина {own24?.ChannelWidthMhz} МГц).";

        return rec;
    }

    private static BandRecommendation Analyze5GHz(
        List<WifiNetworkInfo> nets5,
        WifiNetworkInfo? own5,
        HashSet<string> ownBssids,
        ChannelAdviceOptions options)
    {
        var neighbors = nets5.Where(n => !ownBssids.Contains(n.Bssid)).ToList();

        // Оцениваем базовые не-DFS и популярные DFS каналы
        var candidates = NonDfs5.Concat(Dfs5).Distinct().OrderBy(c => c).ToList();
        var scores = new List<ChannelScore>();

        foreach (int ch in candidates)
        {
            bool isDfs = ch >= 52 && ch <= 144;
            bool allowed = !options.SmartHomeCompatibilityMode || !isDfs;
            scores.Add(EvaluateChannel5(ch, isDfs, allowed, neighbors));
        }

        // Для слабого сигнала (бетонные стены, RSSI < -76) отдаём приоритет нижним каналам 36-48,
        // так как более высокие частоты (149+ и DFS) заметно сильнее затухают в бетоне.
        bool weakSignalThroughWalls = own5 != null && own5.RssiDbm <= -76;

        var allowedScores = scores.Where(s => s.AllowedInCurrentMode).ToList();
        ChannelScore best;

        if (weakSignalThroughWalls)
        {
            // При слабом сигнале через стены не уходим на верхние 149+ без крайней нужды
            var lowerBand = allowedScores.Where(s => s.Channel <= 48).ToList();
            best = (lowerBand.Count > 0 ? lowerBand : allowedScores)
                .OrderByDescending(s => s.Score)
                .ThenBy(s => s.Channel)
                .First();
        }
        else
        {
            // Сначала проверяем нижние (36-48) - если они достаточно чистые (>= 75), берём их, иначе верхние не-DFS (149-161) или DFS
            best = allowedScores
                .OrderByDescending(s => s.Score)
                .ThenBy(s => s.IsDfs ? 1 : 0)
                .ThenBy(s => s.Channel)
                .First();
        }

        // Выбор ширины полосы для 5 ГГц
        int recommendedWidth = 80;
        if (weakSignalThroughWalls)
        {
            // При слабом сигнале -78..-85 dBm полоса 40 МГц часто стабильнее и меньше теряет пакеты
            recommendedWidth = own5!.RssiDbm <= -80 ? 40 : 80;
        }

        ChannelScore? currentScore = own5 != null
            ? scores.FirstOrDefault(s => s.Channel == own5.Channel)
            : null;

        bool currentIsUnsafeDfs = own5 != null && own5.IsDfs && options.SmartHomeCompatibilityMode;
        bool significantlyBetter = currentScore != null && (best.Score - currentScore.Score) >= 12;
        bool widthChangeNeeded = own5 != null && own5.ChannelWidthMhz != recommendedWidth && own5.ChannelWidthMhz < 40;
        bool shouldChange = own5 == null || currentIsUnsafeDfs || significantlyBetter || widthChangeNeeded;

        var rec = new BandRecommendation
        {
            Band = WifiBand.Band5GHz,
            OwnSsid = own5?.Ssid,
            OwnBssid = own5?.Bssid,
            CurrentChannel = own5?.Channel,
            CurrentWidthMhz = own5?.ChannelWidthMhz,
            CurrentRssiDbm = own5?.RssiDbm,
            CurrentChannelScore = currentScore?.Score,
            RecommendedChannel = best.Channel,
            RecommendedWidthMhz = recommendedWidth,
            RecommendedChannelScore = best.Score,
            RecommendedIsDfs = best.IsDfs,
            ShouldChange = shouldChange,
            ChannelScores = scores
        };

        if (options.SmartHomeCompatibilityMode)
        {
            rec.Reasons.Add(
                "Режим совместимости «Умный дом / ТВ» включён: DFS-каналы (52-140) исключены, чтобы телевизоры, колонки и старые гаджеты не теряли сеть 5 ГГц.");
        }

        if (currentIsUnsafeDfs && own5 != null)
        {
            rec.Warnings.Add(
                $"Сейчас роутер работает на DFS-канале {own5.Channel} - часть устройств может его не видеть, а при обнаружении радара сеть 5 ГГц будет пропадать на 60 секунд.");
        }

        if (weakSignalThroughWalls && own5 != null)
        {
            rec.Warnings.Add(
                $"До этой точки сигнал 5 ГГц слабый ({own5.RssiDbm} dBm) - стены сильно гасят частоту. Выбрана нижняя часть диапазона ({best.Channel} канал) для лучшей пробиваемости.");
        }

        if (best.Channel >= 149)
        {
            rec.Warnings.Add(
                "Убедись, что твой роутер (особенно в российской ревизии) поддерживает каналы 149-161. Если их нет в списке - используй 36 или 40 канал.");
        }

        rec.Reasons.Add(
            $"Лучший безопасный вариант - канал {best.Channel} (оценка {best.Score}/100, пересечений: {best.OverlappingNetworksCount}) с шириной {recommendedWidth} МГц.");

        rec.Summary = shouldChange
            ? $"Выстави канал {best.Channel} и ширину {recommendedWidth} МГц (без DFS)."
            : $"На 5 ГГц настройки хорошие: канал {own5?.Channel} / {own5?.ChannelWidthMhz} МГц (оценка {currentScore?.Score ?? best.Score}/100).";

        return rec;
    }

    private static ChannelScore EvaluateChannel24(int channel, List<WifiNetworkInfo> neighbors)
    {
        int candStart = Math.Max(1, channel - 2);
        int candEnd = Math.Min(14, channel + 2);

        double totalWeight = 0;
        int direct = 0;
        int overlap = 0;
        int strongestRssi = -100;

        foreach (var net in neighbors)
        {
            if (net.Channel <= 0) continue;

            int netStart = net.ChannelRangeStart > 0 ? net.ChannelRangeStart : Math.Max(1, net.Channel - 2);
            int netEnd = net.ChannelRangeEnd > 0 ? net.ChannelRangeEnd : Math.Min(14, net.Channel + 2);

            if (!RangesOverlap(candStart, candEnd, netStart, netEnd))
                continue;

            overlap++;
            if (net.Channel == channel)
                direct++;

            if (net.RssiDbm > strongestRssi)
                strongestRssi = net.RssiDbm;

            // Вес по мощности сигнала (сосед -50 dBm весит кратно сильнее, чем -85 dBm)
            double signalWeight = RssiToWeight(net.RssiDbm);

            // Частичное перекрытие в 2.4 ГГц (Adjacent Channel Interference) особенно вредно
            double overlapFactor = net.Channel == channel ? 1.0 : 0.85;
            if (net.ChannelWidthMhz >= 40)
                overlapFactor *= 1.15;

            totalWeight += signalWeight * overlapFactor;
        }

        int score = WeightToScore(totalWeight);
        return new ChannelScore
        {
            Channel = channel,
            Band = WifiBand.Band24GHz,
            IsDfs = false,
            AllowedInCurrentMode = true,
            Score = score,
            DirectNetworksCount = direct,
            OverlappingNetworksCount = overlap,
            StrongestNeighborRssiDbm = strongestRssi,
            InterferenceWeight = Math.Round(totalWeight, 2)
        };
    }

    private static ChannelScore EvaluateChannel5(
        int channel,
        bool isDfs,
        bool allowed,
        List<WifiNetworkInfo> neighbors)
    {
        // Для сравнения оцениваем, попадает ли канал в занятый 20/40/80 МГц блок соседей
        int candStart = channel - 2;
        int candEnd = channel + 2;

        double totalWeight = 0;
        int direct = 0;
        int overlap = 0;
        int strongestRssi = -100;

        foreach (var net in neighbors)
        {
            if (net.Channel <= 0) continue;

            int netStart = net.ChannelRangeStart > 0 ? net.ChannelRangeStart : net.Channel - 2;
            int netEnd = net.ChannelRangeEnd > 0 ? net.ChannelRangeEnd : net.Channel + 2;

            if (!RangesOverlap(candStart, candEnd, netStart, netEnd))
                continue;

            overlap++;
            if (net.Channel == channel)
                direct++;

            if (net.RssiDbm > strongestRssi)
                strongestRssi = net.RssiDbm;

            double signalWeight = RssiToWeight(net.RssiDbm);
            // На своём же первичном канале (маяки лоб-в-лоб) штраф чуть выше, чем на вторичном участке 80 МГц полосы
            double overlapFactor = net.Channel == channel ? 1.0 : 0.65;
            totalWeight += signalWeight * overlapFactor;
        }

        int score = WeightToScore(totalWeight);
        return new ChannelScore
        {
            Channel = channel,
            Band = WifiBand.Band5GHz,
            IsDfs = isDfs,
            AllowedInCurrentMode = allowed,
            Score = score,
            DirectNetworksCount = direct,
            OverlappingNetworksCount = overlap,
            StrongestNeighborRssiDbm = strongestRssi,
            InterferenceWeight = Math.Round(totalWeight, 2)
        };
    }

    private static bool RangesOverlap(int startA, int endA, int startB, int endB)
        => startA <= endB && startB <= endA;

    private static double RssiToWeight(int rssiDbm)
    {
        // -95 dBm -> ~0.3, -85 dBm -> ~1.4, -75 dBm -> ~4.5, -65 dBm -> ~14, -55 dBm -> ~32, -45 dBm -> ~60
        double clamped = Math.Clamp(rssiDbm, -95, -40);
        double normalized = (clamped + 95.0) / 55.0; // 0..1
        return Math.Pow(normalized, 2.6) * 65.0 + 0.3;
    }

    private static int WeightToScore(double weight)
    {
        // Плавная шкала 0..100 (0 помех -> 100, сильная пробка -> 5..25)
        double score = 100.0 / (1.0 + weight / 28.0);
        return (int)Math.Clamp(Math.Round(score), 0, 100);
    }
}
