namespace NetScope.Core.Wifi;

public static class OuiDatabase
{
    private static readonly Dictionary<string, (string Vendor, bool IsIoT)> PrefixMap = new(StringComparer.OrdinalIgnoreCase)
    {
        // TP-Link
        ["AC:15:A2"] = ("TP-Link", false),
        ["C0:25:E9"] = ("TP-Link", false),
        ["98:03:8E"] = ("TP-Link", false),
        ["CC:BA:BD"] = ("TP-Link", false),
        ["FE:BA:BD"] = ("TP-Link (Mesh/Guest)", false),
        ["C0:3A:55"] = ("TP-Link", false),
        ["F2:3A:55"] = ("TP-Link (Mesh/Guest)", false),
        ["84:D8:1B"] = ("TP-Link", false),
        ["18:A6:F7"] = ("TP-Link", false),
        ["14:CC:20"] = ("TP-Link", false),
        ["3C:52:A1"] = ("TP-Link", false),
        ["50:C7:BF"] = ("TP-Link", false),
        ["B0:95:75"] = ("TP-Link", false),
        ["E8:48:B8"] = ("TP-Link", false),
        ["74:DA:88"] = ("TP-Link", false),
        ["D8:0D:17"] = ("TP-Link", false),
        ["A8:42:A1"] = ("TP-Link", false),
        ["9C:A2:F4"] = ("TP-Link", false),
        ["34:60:F9"] = ("TP-Link", false),
        ["6C:5A:B0"] = ("TP-Link", false),

        // Keenetic / ZyXEL
        ["50:FF:20"] = ("Keenetic", false),
        ["52:FF:20"] = ("Keenetic (Guest)", false),
        ["E4:18:6B"] = ("Keenetic", false),
        ["CC:5D:4E"] = ("ZyXEL / Keenetic", false),

        // Espressif (ESP32 / ESP8266 - умный дом и IoT)
        ["40:4C:CA"] = ("Espressif (IoT/ESP)", true),
        ["48:E7:29"] = ("Espressif (IoT/ESP)", true),
        ["24:0A:C4"] = ("Espressif (IoT/ESP)", true),
        ["30:AE:A4"] = ("Espressif (IoT/ESP)", true),
        ["84:CC:A8"] = ("Espressif (IoT/ESP)", true),
        ["A4:CF:12"] = ("Espressif (IoT/ESP)", true),
        ["C4:4F:33"] = ("Espressif (IoT/ESP)", true),
        ["EC:FA:BC"] = ("Espressif (IoT/ESP)", true),
        ["CC:50:E3"] = ("Espressif (IoT/ESP)", true),
        ["DC:4F:22"] = ("Espressif (IoT/ESP)", true),
        ["F4:CF:A2"] = ("Espressif (IoT/ESP)", true),
        ["7C:9E:BD"] = ("Espressif (IoT/ESP)", true),
        ["94:B9:7E"] = ("Espressif (IoT/ESP)", true),
        ["E8:DB:84"] = ("Espressif (IoT/ESP)", true),

        // Xiaomi / Roborock / Aqara / 70mai
        ["A4:A9:30"] = ("Xiaomi", false),
        ["7C:49:EB"] = ("Xiaomi / Roborock", true),
        ["34:CE:00"] = ("Xiaomi", false),
        ["64:09:80"] = ("Xiaomi", false),
        ["78:11:DC"] = ("Xiaomi", false),
        ["9C:9D:7E"] = ("Xiaomi", false),
        ["28:D1:27"] = ("Xiaomi", false),
        ["94:FF:7D"] = ("AltoBeam (70mai/IoT)", true),
        ["CC:B8:5E"] = ("70mai / IoT", true),

        // Huawei / Honor
        ["78:C5:F8"] = ("Huawei", false),
        ["00:E0:FC"] = ("Huawei", false),
        ["48:46:FB"] = ("Huawei", false),
        ["AC:E2:15"] = ("Huawei", false),
        ["D4:6A:A8"] = ("Huawei", false),
        ["BC:2B:02"] = ("China Dragon (IoT/Cam)", true),

        // Sagemcom / ZTE / Sercomm / ISP роутеры (Ростелеком / Билайн / МТС)
        ["54:64:D9"] = ("Sagemcom", false),
        ["90:72:82"] = ("Sagemcom", false),
        ["18:1E:78"] = ("Sagemcom", false),
        ["C8:91:F9"] = ("Sagemcom", false),
        ["5C:3A:3D"] = ("ZTE", false),
        ["20:E8:82"] = ("ZTE", false),
        ["D4:72:26"] = ("ZTE", false),
        ["7C:13:1D"] = ("Sernet / Beeline", false),
        ["7E:13:1D"] = ("Sernet / Beeline", false),
        ["48:29:E4"] = ("Eltex / Rostelecom", false),
        ["D8:AF:81"] = ("Eltex / Rostelecom", false),
        ["A8:F9:4B"] = ("Eltex", false),
        ["E0:D9:E3"] = ("Eltex", false),

        // Cudy / MikroTik / ASUS / D-Link / Netgear / Ubiquiti / Tenda / Mercusys
        ["80:AF:CA"] = ("Cudy", false),
        ["04:F4:1C"] = ("MikroTik", false),
        ["06:F4:1C"] = ("MikroTik (Virtual)", false),
        ["48:A9:8A"] = ("MikroTik", false),
        ["D4:01:C3"] = ("MikroTik", false),
        ["CC:2D:E0"] = ("MikroTik", false),
        ["04:D4:C4"] = ("ASUS", false),
        ["2C:FD:A1"] = ("ASUS", false),
        ["B0:6E:BF"] = ("ASUS", false),
        ["FC:34:97"] = ("ASUS", false),
        ["08:62:66"] = ("ASUS", false),
        ["1C:7E:E5"] = ("D-Link", false),
        ["B0:C5:54"] = ("D-Link", false),
        ["C8:BE:19"] = ("D-Link", false),
        ["28:C6:8E"] = ("Netgear", false),
        ["A0:04:60"] = ("Netgear", false),
        ["74:83:C2"] = ("Ubiquiti", false),
        ["F0:9F:C2"] = ("Ubiquiti", false),
        ["D8:32:14"] = ("Tenda", false),
        ["C8:3A:35"] = ("Tenda", false),
        ["30:B5:C2"] = ("Mercusys / TP-Link", false),

        // Клиентские карты / ПК / Смартфоны
        ["00:E0:4C"] = ("Realtek", false),
        ["10:7B:44"] = ("Realtek / ASUS", false),
        ["B4:B6:86"] = ("Intel", false),
        ["3C:F0:11"] = ("Intel", false),
        ["8C:8D:28"] = ("Intel", false),
        ["F0:18:98"] = ("Apple", false),
        ["A4:83:E7"] = ("Apple", false),
        ["28:6A:BA"] = ("Apple", false),
        ["D0:22:BE"] = ("Samsung", false),
        ["50:01:BB"] = ("Samsung", false),
        ["70:3A:CB"] = ("Google", false),
        ["B8:27:EB"] = ("Raspberry Pi", true),
        ["DC:A6:32"] = ("Raspberry Pi", true),
        ["E4:5F:01"] = ("Raspberry Pi", true),
        ["68:57:2D"] = ("Tuya Smart (IoT)", true),
        ["D8:F1:5B"] = ("Tuya / Espressif (IoT)", true),
        ["00:15:5D"] = ("Microsoft Hyper-V", false),
        ["08:00:27"] = ("Oracle VirtualBox", false),
    };

    public static (string Vendor, bool IsIoT) Lookup(string? macAddress)
    {
        if (string.IsNullOrWhiteSpace(macAddress))
            return ("Неизвестно", false);

        string normalized = NormalizeMac(macAddress);
        if (normalized.Length < 8)
            return ("Неизвестно", false);

        string prefix = normalized[..8];
        if (PrefixMap.TryGetValue(prefix, out var entry))
            return entry;

        // Проверка locally-administered MAC (часто виртуальный/гостевой BSSID: бит 0x02 в первом байте)
        if (byte.TryParse(prefix[..2], System.Globalization.NumberStyles.HexNumber, null, out byte firstByte)
            && (firstByte & 0x02) != 0)
        {
            // Пробуем найти базовый OUI, сняв локальный бит 0x02
            string basePrefix = $"{(firstByte & ~0x02):X2}{prefix[2..]}";
            if (PrefixMap.TryGetValue(basePrefix, out var baseEntry))
                return ($"{baseEntry.Vendor} (Вирт./Гостевой)", baseEntry.IsIoT);
            return ("Локальный / Скрытый MAC", false);
        }

        return ("Неизвестно", false);
    }

    public static string NormalizeMac(string mac)
    {
        var hex = new List<char>(12);
        foreach (char c in mac)
        {
            if (Uri.IsHexDigit(c))
                hex.Add(char.ToUpperInvariant(c));
        }

        if (hex.Count < 6)
            return mac.Trim().ToUpperInvariant();

        var pairs = new List<string>(6);
        for (int i = 0; i + 1 < hex.Count && pairs.Count < 6; i += 2)
        {
            pairs.Add($"{hex[i]}{hex[i + 1]}");
        }

        return string.Join(':', pairs);
    }

    /// <summary>
    /// Проверяет, принадлежат ли два BSSID одному физическому роутеру (совпадают первые 5 байт MAC).
    /// </summary>
    public static bool IsSamePhysicalDevice(string? macA, string? macB)
    {
        if (string.IsNullOrWhiteSpace(macA) || string.IsNullOrWhiteSpace(macB))
            return false;

        string a = NormalizeMac(macA);
        string b = NormalizeMac(macB);
        if (a.Length != 17 || b.Length != 17)
            return false;

        // Первые 5 октетов "AA:BB:CC:DD:EE" (длина 14), либо локальный бит в первом байте отличается
        if (!string.Equals(a[3..14], b[3..14], StringComparison.OrdinalIgnoreCase))
            return false;

        byte a0 = Convert.ToByte(a[..2], 16);
        byte b0 = Convert.ToByte(b[..2], 16);
        if ((a0 & ~0x02) != (b0 & ~0x02))
            return false;

        byte a5 = Convert.ToByte(a[15..17], 16);
        byte b5 = Convert.ToByte(b[15..17], 16);
        return Math.Abs(a5 - b5) <= 8;
    }
}
