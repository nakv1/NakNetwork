using NetScope.Core.History;
using NetScope.Core.Models;
using Xunit;

namespace NetScope.Tests;

public sealed class MeasurementHistoryTests
{
    [Fact]
    public void MeasurementHistoryStore_SavesLoadsDeletesAndComparesBeforeAfter()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "NetScopeHist_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new MeasurementHistoryStore(tempDir);

            var before = store.Add(new MeasurementRecord
            {
                Label = "До отключения RSC и Npcap",
                Tag = "before",
                TimestampUtc = DateTime.UtcNow.AddMinutes(-10),
                HealthScore = 50,
                ActiveIssuesCount = 2,
                WifiSsid = "TP-Link_0358_5G",
                WifiBand = WifiBand.Band5GHz,
                WifiChannel = 36,
                WifiRssiDbm = -60,
                WifiLinkRxMbps = 433.3,
                DownloadMbps = 25.0,
                IdlePingMs = 33.0,
                LoadedPingMs = 95.0,
                BufferbloatIncreaseMs = 62.0,
                DnsFastestMs = 42.0
            });

            var after = store.Add(new MeasurementRecord
            {
                Label = "После исправлений",
                Tag = "after",
                TimestampUtc = DateTime.UtcNow,
                HealthScore = 100,
                ActiveIssuesCount = 0,
                WifiSsid = "TP-Link_0358_5G",
                WifiBand = WifiBand.Band5GHz,
                WifiChannel = 36,
                WifiRssiDbm = -58,
                WifiLinkRxMbps = 433.3,
                DownloadMbps = 91.0,
                IdlePingMs = 24.0,
                LoadedPingMs = 30.0,
                BufferbloatIncreaseMs = 6.0,
                DnsFastestMs = 15.0
            });

            var all = store.GetAll();
            Assert.Equal(2, all.Count);
            Assert.Equal(after.Id, all[0].Id); // Новые сверху

            var cmp = MeasurementHistoryStore.Compare(before, after);
            Assert.Contains("улучшения", cmp.Summary, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(cmp.Items, i => i.Metric == "Оценка системы" && i.Improved == true && i.DeltaText == "+50 б.");
            Assert.Contains(cmp.Items, i => i.Metric == "Загрузка (Download)" && i.Improved == true && i.DeltaText == "+66 Мбит/с");
            Assert.Contains(cmp.Items, i => i.Metric == "Пинг в покое" && i.Improved == true && i.DeltaText == "-9 мс");

            Assert.True(store.Delete(before.Id));
            Assert.Single(store.GetAll());
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MeasurementHistoryStore_BuildFromLiveData_CapturesFieldsCleanly()
    {
        var wifi = new WifiScanResult
        {
            Interfaces =
            [
                new WifiInterfaceInfo
                {
                    ConnectedSsid = "Home_5G",
                    ConnectedBssid = "AC:15:A2:46:03:56",
                    Channel = 36,
                    Band = WifiBand.Band5GHz,
                    RxRateMbps = 433.3,
                    TxRateMbps = 433.3
                }
            ],
            Networks =
            [
                new WifiNetworkInfo
                {
                    Ssid = "Home_5G",
                    Bssid = "AC:15:A2:46:03:56",
                    Band = WifiBand.Band5GHz,
                    Channel = 36,
                    ChannelWidthMhz = 80,
                    RssiDbm = -55,
                    IsConnected = true
                }
            ]
        };

        var diag = new SystemDiagnosticsReport
        {
            HealthScore = 80,
            Checks = [new DiagnosticCheck { Severity = DiagnosticSeverity.Warning }],
            DefaultRoutes = [new DefaultRouteInfo { IsVpnOrTunnel = true }]
        };

        var rec = MeasurementHistoryStore.BuildFromLiveData("Тест До", "before", wifi, diag);

        Assert.Equal("Тест До", rec.Label);
        Assert.Equal("before", rec.Tag);
        Assert.Equal(80, rec.HealthScore);
        Assert.Equal(1, rec.ActiveIssuesCount);
        Assert.True(rec.VpnActive);
        Assert.Equal("Home_5G", rec.WifiSsid);
        Assert.Equal(-55, rec.WifiRssiDbm);
        Assert.Equal(80, rec.WifiWidthMhz);
    }
}
