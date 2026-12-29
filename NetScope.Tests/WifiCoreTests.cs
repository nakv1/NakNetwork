using System.Text;
using NetScope.Core.Models;
using NetScope.Core.Wifi;
using Xunit;

namespace NetScope.Tests;

public sealed class WifiCoreTests
{
    [Fact]
    public void IeParser_ParsesWifi6_Vht80_Country_BssLoad_RsnWpa2Wpa3_AndWpsModel()
    {
        var bytes = new List<byte>();

        // IE 0: SSID "TP-Link_0358_5G"
        AddIe(bytes, 0, Encoding.UTF8.GetBytes("TP-Link_0358_5G"));

        // IE 7: Country "DE"
        AddIe(bytes, 7, [(byte)'D', (byte)'E', 0x20, 36, 4, 23]);

        // IE 11: BSS Load (5 stations, 64/255 utilization -> ~25.1%)
        AddIe(bytes, 11, [0x05, 0x00, 64, 0x00, 0x00]);

        // IE 48: RSN (WPA2-PSK + WPA3-SAE, CCMP)
        AddIe(bytes, 48,
        [
            0x01, 0x00, // version
            0x00, 0x0F, 0xAC, 0x04, // group cipher CCMP
            0x01, 0x00, // 1 pairwise
            0x00, 0x0F, 0xAC, 0x04, // pairwise CCMP
            0x02, 0x00, // 2 AKMs
            0x00, 0x0F, 0xAC, 0x02, // PSK
            0x00, 0x0F, 0xAC, 0x08  // SAE (WPA3)
        ]);

        // IE 191: VHT Capabilities (2 streams supported: bits 0..3 != 3, bits 4..15 = 3)
        byte[] vhtCap = new byte[12];
        vhtCap[4] = 0xFA; // 1111_1010 -> stream 1 = 2, stream 2 = 2, stream 3 = 3, stream 4 = 3
        vhtCap[5] = 0xFF;
        AddIe(bytes, 191, vhtCap);

        // IE 192: VHT Operation (width = 1 -> 80 MHz, center freq = 42 -> range 34-50)
        AddIe(bytes, 192, [0x01, 42, 0x00, 0x00, 0x00]);

        // IE 255: HE Capabilities (Ext ID 35 -> 802.11ax)
        AddIe(bytes, 255, [35, 0x00, 0x00, 0x00]);

        // IE 221: WPS Vendor Specific with Model Name "Archer AX50" and State = Configured (2)
        var wps = new List<byte> { 0x00, 0x50, 0xF2, 0x04 };
        AddWpsAttr(wps, 0x1044, [0x02]);
        AddWpsAttr(wps, 0x1023, Encoding.ASCII.GetBytes("Archer AX50"));
        AddIe(bytes, 221, wps.ToArray());

        var parsed = IeParser.Parse(bytes.ToArray());
        var net = new WifiNetworkInfo { FrequencyMhz = 5180, Bssid = "AC:15:A2:46:03:56" };
        IeParser.ApplyToNetwork(net, parsed, 0x0011, 36, WifiBand.Band5GHz);

        Assert.Equal("TP-Link_0358_5G", net.Ssid);
        Assert.False(net.IsHidden);
        Assert.Equal("DE", net.CountryCode);
        Assert.Equal(5, net.StationsCount);
        Assert.Equal(25.1, net.ChannelUtilizationPercent);
        Assert.Equal(80, net.ChannelWidthMhz);
        Assert.Equal("34 - 50", net.ChannelRangeLabel);
        Assert.Equal("Wi-Fi 6", net.WifiGeneration);
        Assert.Equal("WPA2/WPA3-PSK", net.Security);
        Assert.Equal("CCMP", net.Cipher);
        Assert.True(net.WpsConfigured);
        Assert.Equal("Archer AX50", net.RouterModel);
        Assert.False(net.IsDfs);
    }

    [Fact]
    public void IeParser_Parses24GhzHt40Above()
    {
        var bytes = new List<byte>();
        AddIe(bytes, 0, Encoding.UTF8.GetBytes("Home24"));
        AddIe(bytes, 61, [2, 0x01, 0, 0, 0, 0]); // primary ch 2, secondary above (1)

        var parsed = IeParser.Parse(bytes.ToArray());
        var net = new WifiNetworkInfo { FrequencyMhz = 2417 };
        IeParser.ApplyToNetwork(net, parsed, 0x0000, 2, WifiBand.Band24GHz);

        Assert.Equal(40, net.ChannelWidthMhz);
        Assert.Equal(1, net.ChannelRangeStart);
        Assert.Equal(8, net.ChannelRangeEnd);
        Assert.Equal("Open", net.Security);
    }

    [Fact]
    public void ChannelAdvisor_SmartHomeMode_NeverRecommendsDfsChannels()
    {
        var nets = new List<WifiNetworkInfo>
        {
            new()
            {
                Ssid = "MyRouter_5G", Bssid = "AC:15:A2:46:03:56", Band = WifiBand.Band5GHz,
                Channel = 36, ChannelWidthMhz = 80, ChannelRangeStart = 34, ChannelRangeEnd = 50,
                RssiDbm = -60, IsConnected = true
            },
            new()
            {
                Ssid = "LoudNeighbor_5G", Bssid = "CC:BA:BD:78:42:6B", Band = WifiBand.Band5GHz,
                Channel = 36, ChannelWidthMhz = 80, ChannelRangeStart = 34, ChannelRangeEnd = 50,
                RssiDbm = -52
            },
            new()
            {
                Ssid = "Another_5G", Bssid = "98:03:8E:2D:5D:22", Band = WifiBand.Band5GHz,
                Channel = 48, ChannelWidthMhz = 80, ChannelRangeStart = 34, ChannelRangeEnd = 50,
                RssiDbm = -62
            }
        };

        var report = ChannelAdvisor.Analyze(nets, new ChannelAdviceOptions { SmartHomeCompatibilityMode = true });

        Assert.NotNull(report.Band5);
        Assert.False(report.Band5!.RecommendedIsDfs);
        Assert.True(report.Band5.RecommendedChannel < 52 || report.Band5.RecommendedChannel > 144);
    }

    [Fact]
    public void ChannelAdvisor_DetectsOwnEspressifCompanionAndAvoidsCrowded24Channels()
    {
        var nets = new List<WifiNetworkInfo>
        {
            new()
            {
                Ssid = "TP-Link_0358", Bssid = "AC:15:A2:46:03:57", Band = WifiBand.Band24GHz,
                Channel = 2, ChannelWidthMhz = 40, ChannelRangeStart = 1, ChannelRangeEnd = 6,
                RssiDbm = -56, Vendor = "TP-Link", IsConnected = true
            },
            // Свой IoT прибор Espressif на том же 2-м канале
            new()
            {
                Ssid = "", IsHidden = true, Bssid = "40:4C:CA:70:4A:68", Band = WifiBand.Band24GHz,
                Channel = 2, ChannelWidthMhz = 40, ChannelRangeStart = 1, ChannelRangeEnd = 8,
                RssiDbm = -52, Vendor = "Espressif (IoT/ESP)", IsKnownIoTVendor = true, Security = "Open"
            },
            // Громкие соседи на каналах 1, 4 и 6
            new()
            {
                Ssid = "Neighbor1", Bssid = "54:64:D9:B5:2A:D3", Band = WifiBand.Band24GHz,
                Channel = 1, ChannelWidthMhz = 40, ChannelRangeStart = 1, ChannelRangeEnd = 7,
                RssiDbm = -55
            },
            new()
            {
                Ssid = "Neighbor4", Bssid = "C0:25:E9:B5:26:7E", Band = WifiBand.Band24GHz,
                Channel = 4, ChannelWidthMhz = 40, ChannelRangeStart = 2, ChannelRangeEnd = 10,
                RssiDbm = -50
            },
            new()
            {
                Ssid = "Neighbor6", Bssid = "98:03:8E:2D:5D:20", Band = WifiBand.Band24GHz,
                Channel = 6, ChannelWidthMhz = 40, ChannelRangeStart = 2, ChannelRangeEnd = 10,
                RssiDbm = -54
            }
        };

        var report = ChannelAdvisor.Analyze(nets);

        Assert.Single(report.DetectedCompanionDevices);
        Assert.Equal("40:4C:CA:70:4A:68", report.DetectedCompanionDevices[0].Bssid);
        Assert.NotNull(report.Band24);
        Assert.Equal(11, report.Band24!.RecommendedChannel);
        Assert.Equal(20, report.Band24.RecommendedWidthMhz);
        Assert.True(report.Band24.ShouldChange);
    }

    [Fact]
    public void ChannelAdvisor_DetectsBandSteeringAndMeshRepeaters()
    {
        var nets = new List<WifiNetworkInfo>
        {
            new()
            {
                Ssid = "KeeneticHome", Bssid = "50:FF:20:F2:DE:F5", Band = WifiBand.Band24GHz,
                Channel = 6, ChannelWidthMhz = 20, RssiDbm = -58, IsConnected = true
            },
            new()
            {
                Ssid = "KeeneticHome", Bssid = "50:FF:20:F2:DE:F6", Band = WifiBand.Band5GHz,
                Channel = 36, ChannelWidthMhz = 80, RssiDbm = -62
            },
            // Второй физический узел (репитер / Mesh) с тем же именем
            new()
            {
                Ssid = "KeeneticHome", Bssid = "E4:18:6B:11:22:33", Band = WifiBand.Band24GHz,
                Channel = 11, ChannelWidthMhz = 20, RssiDbm = -72
            }
        };

        var report = ChannelAdvisor.Analyze(nets);

        Assert.True(report.BandSteeringDetected);
        Assert.True(report.MeshOrRepeaterDetected);
        Assert.Equal(2, report.RouterHints.Count);
    }

    [Fact]
    public void OuiDatabase_IdentifiesVendorsAndSamePhysicalRouter()
    {
        Assert.Equal("TP-Link", OuiDatabase.Lookup("AC-15-A2-46-03-57").Vendor);
        Assert.True(OuiDatabase.Lookup("40:4C:CA:70:4A:68").IsIoT);
        Assert.True(OuiDatabase.IsSamePhysicalDevice("AC:15:A2:46:03:57", "AC:15:A2:46:03:56"));
        Assert.False(OuiDatabase.IsSamePhysicalDevice("AC:15:A2:46:03:57", "CC:BA:BD:78:42:6B"));
    }

    private static void AddIe(List<byte> target, byte id, byte[] payload)
    {
        target.Add(id);
        target.Add((byte)payload.Length);
        target.AddRange(payload);
    }

    private static void AddWpsAttr(List<byte> target, ushort type, byte[] value)
    {
        target.Add((byte)(type >> 8));
        target.Add((byte)(type & 0xFF));
        target.Add((byte)(value.Length >> 8));
        target.Add((byte)(value.Length & 0xFF));
        target.AddRange(value);
    }
}
