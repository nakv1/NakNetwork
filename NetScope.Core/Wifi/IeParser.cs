using System.Text;
using NetScope.Core.Models;

namespace NetScope.Core.Wifi;

public sealed class ParsedIeData
{
    public string? Ssid { get; set; }
    public bool IsHiddenSsid { get; set; }
    public int? DsChannel { get; set; }
    public string CountryCode { get; set; } = string.Empty;

    public int? StationsCount { get; set; }
    public double? ChannelUtilizationPercent { get; set; }

    public bool HasHt { get; set; }
    public bool HtSupports40Mhz { get; set; }
    public int HtStreams { get; set; } = 1;
    public int? HtPrimaryChannel { get; set; }
    public int HtSecondaryOffset { get; set; } // 0 = none, 1 = above, 3 = below

    public bool HasVht { get; set; }
    public int VhtChannelWidthCode { get; set; } // 0 = 20/40, 1 = 80, 2 = 160, 3 = 80+80
    public int VhtCenterFreq0 { get; set; }
    public int VhtCenterFreq1 { get; set; }
    public int VhtStreams { get; set; } = 1;

    public bool HasHe { get; set; } // 802.11ax (Wi-Fi 6)
    public bool HasEht { get; set; } // 802.11be (Wi-Fi 7)

    public bool HasWpa1 { get; set; }
    public bool HasRsn { get; set; }
    public bool HasWpa2Psk { get; set; }
    public bool HasWpa3Sae { get; set; }
    public bool HasEnterprise { get; set; }
    public bool HasTkip { get; set; }
    public bool HasCcmp { get; set; }
    public bool HasGcmp { get; set; }

    public bool? WpsConfigured { get; set; }
    public string WpsManufacturer { get; set; } = string.Empty;
    public string WpsModelName { get; set; } = string.Empty;
    public string WpsModelNumber { get; set; } = string.Empty;
    public string WpsDeviceName { get; set; } = string.Empty;

    public int ElementsCount { get; set; }
}

/// <summary>
/// Декодер сырых 802.11 Information Elements (TLV) из ответа WlanGetNetworkBssList.
/// </summary>
public static class IeParser
{
    public static ParsedIeData Parse(ReadOnlySpan<byte> ieBytes)
    {
        var result = new ParsedIeData();
        int offset = 0;

        while (offset + 2 <= ieBytes.Length)
        {
            byte id = ieBytes[offset];
            byte len = ieBytes[offset + 1];
            offset += 2;

            if (offset + len > ieBytes.Length)
                break;

            ReadOnlySpan<byte> payload = ieBytes.Slice(offset, len);
            offset += len;
            result.ElementsCount++;

            switch (id)
            {
                case 0: // SSID
                    ParseSsid(payload, result);
                    break;
                case 3: // DS Parameter Set
                    if (payload.Length >= 1)
                        result.DsChannel = payload[0];
                    break;
                case 7: // Country
                    ParseCountry(payload, result);
                    break;
                case 11: // BSS Load
                    ParseBssLoad(payload, result);
                    break;
                case 45: // HT Capabilities (802.11n)
                    ParseHtCapabilities(payload, result);
                    break;
                case 61: // HT Operation (802.11n)
                    ParseHtOperation(payload, result);
                    break;
                case 48: // RSN (WPA2/WPA3)
                    ParseRsn(payload, result);
                    break;
                case 191: // VHT Capabilities (802.11ac)
                    ParseVhtCapabilities(payload, result);
                    break;
                case 192: // VHT Operation (802.11ac)
                    ParseVhtOperation(payload, result);
                    break;
                case 221: // Vendor Specific (WPA1, WPS, etc.)
                    ParseVendorSpecific(payload, result);
                    break;
                case 255: // Extension Element (HE 802.11ax, EHT 802.11be)
                    ParseExtension(payload, result);
                    break;
            }
        }

        return result;
    }

    public static void ApplyToNetwork(
        WifiNetworkInfo network,
        ParsedIeData ie,
        ushort capabilityInfo,
        int baseChannel,
        WifiBand band)
    {
        network.InformationElementsCount = ie.ElementsCount;

        if (!string.IsNullOrEmpty(ie.Ssid))
        {
            network.Ssid = ie.Ssid;
            network.IsHidden = ie.IsHiddenSsid;
        }
        else if (string.IsNullOrEmpty(network.Ssid))
        {
            network.IsHidden = true;
        }

        int channel = baseChannel > 0
            ? baseChannel
            : (ie.HtPrimaryChannel ?? ie.DsChannel ?? FrequencyToChannel(network.FrequencyMhz));
        network.Channel = channel;
        network.Band = band != WifiBand.Unknown ? band : ChannelToBand(channel, network.FrequencyMhz);
        network.IsDfs = network.Band == WifiBand.Band5GHz && channel >= 52 && channel <= 144;

        if (!string.IsNullOrEmpty(ie.CountryCode))
            network.CountryCode = ie.CountryCode;

        network.StationsCount = ie.StationsCount;
        network.ChannelUtilizationPercent = ie.ChannelUtilizationPercent;
        network.WpsConfigured = ie.WpsConfigured;
        network.WpsManufacturer = ie.WpsManufacturer;
        network.RouterModel = BuildRouterModel(ie);

        // Определяем реальную ширину канала и диапазон каналов
        var (widthMhz, rangeStart, rangeEnd) = ComputeChannelWidthAndRange(channel, network.Band, ie);
        network.ChannelWidthMhz = widthMhz;
        network.ChannelRangeStart = rangeStart;
        network.ChannelRangeEnd = rangeEnd;

        // Поколение Wi-Fi и PHY
        (network.PhyType, network.WifiGeneration) = DeterminePhyAndGeneration(network.Band, ie, network.PhyType);

        // Безопасность и шифрование
        (network.Security, network.Cipher) = DetermineSecurity(ie, capabilityInfo);

        // Оценка максимальной канальной скорости (приближённая к таблице WifiInfoView)
        network.MaxSpeedMbps = EstimateMaxSpeedMbps(network.Band, widthMhz, ie);
    }

    public static int FrequencyToChannel(int freqMhz)
    {
        if (freqMhz == 2484) return 14;
        if (freqMhz >= 2412 && freqMhz <= 2472) return (freqMhz - 2407) / 5;
        if (freqMhz >= 5180 && freqMhz <= 5885) return (freqMhz - 5000) / 5;
        if (freqMhz >= 5955 && freqMhz <= 7115) return (freqMhz - 5950) / 5;
        return 0;
    }

    public static WifiBand ChannelToBand(int channel, int freqMhz)
    {
        if (freqMhz >= 5925) return WifiBand.Band6GHz;
        if (freqMhz >= 4900) return WifiBand.Band5GHz;
        if (freqMhz >= 2400 && freqMhz <= 2500) return WifiBand.Band24GHz;

        if (channel >= 1 && channel <= 14) return WifiBand.Band24GHz;
        if (channel >= 32 && channel <= 177) return WifiBand.Band5GHz;
        return WifiBand.Unknown;
    }

    private static void ParseSsid(ReadOnlySpan<byte> payload, ParsedIeData result)
    {
        if (payload.Length == 0)
        {
            result.IsHiddenSsid = true;
            result.Ssid = string.Empty;
            return;
        }

        bool allZeros = true;
        foreach (byte b in payload)
        {
            if (b != 0)
            {
                allZeros = false;
                break;
            }
        }

        if (allZeros)
        {
            result.IsHiddenSsid = true;
            result.Ssid = string.Empty;
            return;
        }

        result.Ssid = Encoding.UTF8.GetString(payload).TrimEnd('\0');
        result.IsHiddenSsid = string.IsNullOrEmpty(result.Ssid);
    }

    private static void ParseCountry(ReadOnlySpan<byte> payload, ParsedIeData result)
    {
        if (payload.Length < 2) return;
        char c0 = (char)payload[0];
        char c1 = (char)payload[1];
        if (char.IsLetter(c0) && char.IsLetter(c1))
            result.CountryCode = $"{char.ToUpperInvariant(c0)}{char.ToUpperInvariant(c1)}";
    }

    private static void ParseBssLoad(ReadOnlySpan<byte> payload, ParsedIeData result)
    {
        if (payload.Length < 5) return;
        int stations = payload[0] | (payload[1] << 8);
        byte utilRaw = payload[2];
        result.StationsCount = stations;
        result.ChannelUtilizationPercent = Math.Round(utilRaw / 255.0 * 100.0, 1);
    }

    private static void ParseHtCapabilities(ReadOnlySpan<byte> payload, ParsedIeData result)
    {
        if (payload.Length < 26) return;
        result.HasHt = true;
        ushort htCapInfo = (ushort)(payload[0] | (payload[1] << 8));
        result.HtSupports40Mhz = (htCapInfo & 0x0002) != 0;

        // MCS set bytes 3..6 соответствуют потокам 1..4
        int streams = 1;
        if (payload[6] != 0) streams = 4;
        else if (payload[5] != 0) streams = 3;
        else if (payload[4] != 0) streams = 2;
        result.HtStreams = streams;
    }

    private static void ParseHtOperation(ReadOnlySpan<byte> payload, ParsedIeData result)
    {
        if (payload.Length < 2) return;
        result.HasHt = true;
        result.HtPrimaryChannel = payload[0];
        result.HtSecondaryOffset = payload[1] & 0x03; // 0=none, 1=above, 3=below
    }

    private static void ParseVhtCapabilities(ReadOnlySpan<byte> payload, ParsedIeData result)
    {
        if (payload.Length < 12) return;
        result.HasVht = true;
        // Rx VHT-MCS Map: bytes 4..5 (2 бита на поток, 3 = не поддерживается)
        ushort rxMcsMap = (ushort)(payload[4] | (payload[5] << 8));
        int streams = 1;
        for (int s = 0; s < 8; s++)
        {
            int code = (rxMcsMap >> (s * 2)) & 0x03;
            if (code != 3) streams = s + 1;
        }
        result.VhtStreams = streams;
    }

    private static void ParseVhtOperation(ReadOnlySpan<byte> payload, ParsedIeData result)
    {
        if (payload.Length < 3) return;
        result.HasVht = true;
        result.VhtChannelWidthCode = payload[0];
        result.VhtCenterFreq0 = payload[1];
        result.VhtCenterFreq1 = payload[2];
    }

    private static void ParseExtension(ReadOnlySpan<byte> payload, ParsedIeData result)
    {
        if (payload.Length < 1) return;
        byte extId = payload[0];
        if (extId == 35 || extId == 36)
            result.HasHe = true;
        else if (extId == 106 || extId == 108)
            result.HasEht = true;
    }

    private static void ParseRsn(ReadOnlySpan<byte> payload, ParsedIeData result)
    {
        if (payload.Length < 8) return;
        result.HasRsn = true;
        int pos = 2; // version (2 bytes)

        // Group Data Cipher Suite (4 bytes)
        if (pos + 4 > payload.Length) return;
        RecordCipherSuite(payload.Slice(pos, 4), result);
        pos += 4;

        // Pairwise Cipher Suite Count (2 bytes)
        if (pos + 2 > payload.Length) return;
        int pairwiseCount = payload[pos] | (payload[pos + 1] << 8);
        pos += 2;

        for (int i = 0; i < pairwiseCount && pos + 4 <= payload.Length; i++)
        {
            RecordCipherSuite(payload.Slice(pos, 4), result);
            pos += 4;
        }

        // AKM Suite Count (2 bytes)
        if (pos + 2 > payload.Length) return;
        int akmCount = payload[pos] | (payload[pos + 1] << 8);
        pos += 2;

        for (int i = 0; i < akmCount && pos + 4 <= payload.Length; i++)
        {
            var akm = payload.Slice(pos, 4);
            if (akm[0] == 0x00 && akm[1] == 0x0F && akm[2] == 0xAC)
            {
                switch (akm[3])
                {
                    case 1:
                    case 3:
                    case 5:
                        result.HasEnterprise = true;
                        break;
                    case 2:
                    case 4:
                    case 6:
                        result.HasWpa2Psk = true;
                        break;
                    case 8:
                    case 9:
                        result.HasWpa3Sae = true;
                        break;
                }
            }
            pos += 4;
        }
    }

    private static void RecordCipherSuite(ReadOnlySpan<byte> suite, ParsedIeData result)
    {
        if (suite.Length < 4) return;
        if (suite[0] == 0x00 && suite[1] == 0x0F && suite[2] == 0xAC)
        {
            switch (suite[3])
            {
                case 2:
                    result.HasTkip = true;
                    break;
                case 4:
                case 10:
                    result.HasCcmp = true;
                    break;
                case 8:
                case 9:
                    result.HasGcmp = true;
                    break;
            }
        }
    }

    private static void ParseVendorSpecific(ReadOnlySpan<byte> payload, ParsedIeData result)
    {
        if (payload.Length < 4) return;

        // Microsoft OUI 00-50-F2
        if (payload[0] == 0x00 && payload[1] == 0x50 && payload[2] == 0xF2)
        {
            byte ouiType = payload[3];
            if (ouiType == 0x01)
            {
                result.HasWpa1 = true;
                // В WPA1 часто используется TKIP
                if (payload.Length >= 10 && payload[9] == 0x02)
                    result.HasTkip = true;
            }
            else if (ouiType == 0x04)
            {
                ParseWpsAttributes(payload[4..], result);
            }
        }
    }

    private static void ParseWpsAttributes(ReadOnlySpan<byte> wpsBytes, ParsedIeData result)
    {
        int pos = 0;
        while (pos + 4 <= wpsBytes.Length)
        {
            ushort attrType = (ushort)((wpsBytes[pos] << 8) | wpsBytes[pos + 1]);
            ushort attrLen = (ushort)((wpsBytes[pos + 2] << 8) | wpsBytes[pos + 3]);
            pos += 4;

            if (pos + attrLen > wpsBytes.Length)
                break;

            ReadOnlySpan<byte> data = wpsBytes.Slice(pos, attrLen);
            pos += attrLen;

            switch (attrType)
            {
                case 0x1044: // WPS State: 1 = Not Configured, 2 = Configured
                    if (data.Length >= 1)
                        result.WpsConfigured = data[0] == 2;
                    break;
                case 0x1021: // Manufacturer
                    result.WpsManufacturer = CleanAscii(data);
                    break;
                case 0x1023: // Model Name
                    result.WpsModelName = CleanAscii(data);
                    break;
                case 0x1024: // Model Number
                    result.WpsModelNumber = CleanAscii(data);
                    break;
                case 0x1011: // Device Name
                    result.WpsDeviceName = CleanAscii(data);
                    break;
            }
        }
    }

    private static string CleanAscii(ReadOnlySpan<byte> data)
    {
        string text = Encoding.UTF8.GetString(data).Trim('\0', ' ', '\r', '\n');
        return text;
    }

    private static string BuildRouterModel(ParsedIeData ie)
    {
        if (!string.IsNullOrWhiteSpace(ie.WpsModelName))
            return ie.WpsModelName;
        if (!string.IsNullOrWhiteSpace(ie.WpsModelNumber))
            return ie.WpsModelNumber;
        if (!string.IsNullOrWhiteSpace(ie.WpsDeviceName))
            return ie.WpsDeviceName;
        return string.Empty;
    }

    private static (int WidthMhz, int StartCh, int EndCh) ComputeChannelWidthAndRange(
        int primaryChannel,
        WifiBand band,
        ParsedIeData ie)
    {
        if (primaryChannel <= 0)
            return (20, 0, 0);

        if (band == WifiBand.Band5GHz || band == WifiBand.Band6GHz)
        {
            if (ie.HasVht)
            {
                if (ie.VhtChannelWidthCode == 2 || ie.VhtChannelWidthCode == 3)
                {
                    int center = ie.VhtCenterFreq0 > 0 ? ie.VhtCenterFreq0 : primaryChannel;
                    return (160, Math.Max(1, center - 16), center + 16);
                }

                if (ie.VhtChannelWidthCode == 1)
                {
                    int center = ie.VhtCenterFreq0 > 0 ? ie.VhtCenterFreq0 : primaryChannel;
                    return (80, Math.Max(1, center - 8), center + 8);
                }
            }

            if (ie.HasHt && ie.HtSecondaryOffset == 1)
                return (40, Math.Max(1, primaryChannel - 2), primaryChannel + 6);
            if (ie.HasHt && ie.HtSecondaryOffset == 3)
                return (40, Math.Max(1, primaryChannel - 6), primaryChannel + 2);

            return (20, Math.Max(1, primaryChannel - 2), primaryChannel + 2);
        }

        // Диапазон 2.4 ГГц: 20 МГц = ±2 канала вокруг центра, 40 МГц = основной ±2 плюс смежный ±4
        if (ie.HasHt && ie.HtSecondaryOffset == 1) // secondary above (+4)
            return (40, Math.Max(1, primaryChannel - 2), Math.Min(14, primaryChannel + 6));
        if (ie.HasHt && ie.HtSecondaryOffset == 3) // secondary below (-4)
            return (40, Math.Max(1, primaryChannel - 6), Math.Min(14, primaryChannel + 2));

        return (20, Math.Max(1, primaryChannel - 2), Math.Min(14, primaryChannel + 2));
    }

    private static (string PhyType, string Generation) DeterminePhyAndGeneration(
        WifiBand band,
        ParsedIeData ie,
        string fallbackPhy)
    {
        if (ie.HasEht)
            return (band == WifiBand.Band24GHz ? "802.11g/n/ax/be" : "802.11ac/ax/be", "Wi-Fi 7");
        if (ie.HasHe)
            return (band == WifiBand.Band24GHz ? "802.11g/n/ax" : "802.11n/ac/ax", "Wi-Fi 6");
        if (ie.HasVht)
            return (band == WifiBand.Band24GHz ? "802.11g/n/ac" : "802.11n/ac", "Wi-Fi 5");
        if (ie.HasHt)
            return (band == WifiBand.Band24GHz ? "802.11g/n" : "802.11a/n", "Wi-Fi 4");

        if (!string.IsNullOrWhiteSpace(fallbackPhy))
        {
            string gen = fallbackPhy.Contains("ax", StringComparison.OrdinalIgnoreCase) ? "Wi-Fi 6"
                : fallbackPhy.Contains("ac", StringComparison.OrdinalIgnoreCase) ? "Wi-Fi 5"
                : fallbackPhy.Contains("n", StringComparison.OrdinalIgnoreCase) ? "Wi-Fi 4"
                : "Legacy";
            return (fallbackPhy, gen);
        }

        return (band == WifiBand.Band5GHz ? "802.11a" : "802.11b/g", "Legacy");
    }

    private static (string Security, string Cipher) DetermineSecurity(ParsedIeData ie, ushort capabilityInfo)
    {
        bool privacyBit = (capabilityInfo & 0x0010) != 0;

        string security;
        if (ie.HasRsn)
        {
            if (ie.HasEnterprise)
                security = "WPA2/3-Enterprise";
            else if (ie.HasWpa3Sae && ie.HasWpa2Psk)
                security = "WPA2/WPA3-PSK";
            else if (ie.HasWpa3Sae)
                security = "WPA3-SAE";
            else if (ie.HasWpa1)
                security = "WPA/WPA2-PSK";
            else
                security = "WPA2-PSK";
        }
        else if (ie.HasWpa1)
        {
            security = "WPA-PSK";
        }
        else if (privacyBit)
        {
            security = "WEP";
        }
        else
        {
            security = "Open";
        }

        var ciphers = new List<string>(3);
        if (ie.HasTkip) ciphers.Add("TKIP");
        if (ie.HasCcmp) ciphers.Add("CCMP");
        if (ie.HasGcmp) ciphers.Add("GCMP");

        string cipher = ciphers.Count > 0
            ? string.Join("+", ciphers)
            : (security == "WEP" ? "WEP" : "None");

        return (security, cipher);
    }

    private static double EstimateMaxSpeedMbps(WifiBand band, int widthMhz, ParsedIeData ie)
    {
        int streams = Math.Max(1, Math.Max(ie.HtStreams, ie.VhtStreams));

        if (ie.HasHe)
        {
            double perStream = widthMhz switch
            {
                160 => 1201,
                80 => 600.4,
                40 => 286.8,
                _ => 143.4
            };
            return Math.Round(perStream * streams, 1);
        }

        if (ie.HasVht)
        {
            double perStream = widthMhz switch
            {
                160 => 866.7,
                80 => 433.3,
                40 => 200,
                _ => 86.7
            };
            return Math.Round(perStream * streams, 1);
        }

        if (ie.HasHt)
        {
            double perStream = widthMhz >= 40 ? 150 : 72.2;
            return Math.Round(perStream * streams, 1);
        }

        return band == WifiBand.Band24GHz ? 54 : 54;
    }
}
