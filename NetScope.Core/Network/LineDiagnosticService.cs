using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NetScope.Core.Diagnostics;
using NetScope.Core.Models;
using NetScope.Core.Wifi;

namespace NetScope.Core.Network;

/// <summary>
/// Быстрая диагностика цепочки «ПК -> Роутер -> DNS -> Интернет» в 1 клик,
/// чтобы за 4-6 секунд честно показать, на каком звене проблема.
/// </summary>
public sealed class LineDiagnosticService
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(4)
    })
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    public async Task<LineCheckResult> RunAsync(CancellationToken ct = default)
    {
        var result = new LineCheckResult { TimestampUtc = DateTime.UtcNow };

        // 1. Звено «ПК и адаптер»
        var wifiScan = OperatingSystem.IsWindows() ? new WlanApiScanner().Scan(triggerActiveScan: false) : null;
        var wifiIface = wifiScan?.Interfaces.FirstOrDefault(i => !string.IsNullOrEmpty(i.ConnectedBssid));
        var (adapterName, gatewayIp, hasVpn) = DetectPrimaryAdapterAndGateway();
        result.GatewayIp = gatewayIp;

        if (wifiIface != null)
        {
            var net = wifiScan?.Networks.FirstOrDefault(n => n.IsConnected);
            string band = wifiIface.Band == WifiBand.Band5GHz ? "5 ГГц" : (wifiIface.Band == WifiBand.Band24GHz ? "2,4 ГГц" : "Wi-Fi");
            bool weak = (net != null && net.RssiDbm <= -78) || wifiIface.SignalQuality < 40;
            result.Steps.Add(new LineCheckStep
            {
                Id = "pc",
                Title = "1. Этот ПК и Wi-Fi",
                Status = weak ? "warn" : "ok",
                Metric = $"{band} · {wifiIface.RxRateMbps:0} Мбит/с",
                Detail = $"{wifiIface.ConnectedSsid} ({net?.RssiDbm ?? 0} dBm, {wifiIface.SignalQuality}%)" + (hasVpn ? " · Активен VPN" : "")
            });
        }
        else if (!string.IsNullOrEmpty(adapterName))
        {
            result.Steps.Add(new LineCheckStep
            {
                Id = "pc",
                Title = "1. Этот ПК и сеть",
                Status = "ok",
                Metric = adapterName,
                Detail = hasVpn ? "Проводное/активное подключение · Активен VPN" : "Сетевой адаптер активен"
            });
        }
        else
        {
            result.Steps.Add(new LineCheckStep
            {
                Id = "pc",
                Title = "1. Этот ПК и сеть",
                Status = "fail",
                Metric = "Нет сети",
                Detail = "Не найден активный сетевой интерфейс со шлюзом."
            });
        }

        // 2. Звено «Роутер (шлюз)»
        var routerStep = await CheckRouterAsync(gatewayIp, ct).ConfigureAwait(false);
        result.Steps.Add(routerStep);

        // 3. Звено «DNS»
        var dnsStep = await CheckDnsAsync(ct).ConfigureAwait(false);
        result.Steps.Add(dnsStep);

        // 4. Звено «Выход в интернет»
        var inetStep = await CheckInternetAsync(hasVpn, ct).ConfigureAwait(false);
        result.Steps.Add(inetStep);

        // Итоговый диагноз
        bool anyFail = result.Steps.Any(s => s.Status == "fail");
        bool anyWarn = result.Steps.Any(s => s.Status == "warn");
        result.OverallStatus = anyFail ? "fail" : (anyWarn ? "warn" : "ok");

        result.Verdict = BuildVerdict(result.Steps, hasVpn);
        return result;
    }

    private static (string AdapterName, string? GatewayIp, bool HasVpn) DetectPrimaryAdapterAndGateway()
    {
        string adapterName = string.Empty;
        string? gatewayIp = null;
        bool hasVpn = false;

        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback) continue;

            bool isVpn = WindowsSystemProbe.LooksLikeVpnOrTunnel(ni.Name, ni.Description);
            if (isVpn) hasVpn = true;

            bool isVirtual = WindowsSystemProbe.LooksLikeVirtualAdapter(ni.Name, ni.Description);
            var gw = ni.GetIPProperties().GatewayAddresses
                .FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))
                ?.Address.ToString();

            if (!isVpn && !isVirtual && !string.IsNullOrEmpty(gw))
            {
                adapterName = ni.Name;
                gatewayIp = gw;
            }
            else if (string.IsNullOrEmpty(gatewayIp) && !string.IsNullOrEmpty(gw))
            {
                adapterName = ni.Name;
                gatewayIp = gw;
            }
        }

        return (adapterName, gatewayIp, hasVpn);
    }

    private static async Task<LineCheckStep> CheckRouterAsync(string? gatewayIp, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(gatewayIp))
        {
            return new LineCheckStep
            {
                Id = "router",
                Title = "2. Домашний роутер",
                Status = "fail",
                Metric = "Нет шлюза",
                Detail = "Windows не получила IP шлюза от роутера (проверь Wi-Fi или DHCP)."
            };
        }

        var rtts = new List<double>();
        for (int i = 0; i < 4; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var ping = new Ping();
            try
            {
                var sw = Stopwatch.StartNew();
                var reply = await ping.SendPingAsync(gatewayIp, 1000).ConfigureAwait(false);
                sw.Stop();
                if (reply.Status == IPStatus.Success)
                    rtts.Add(reply.RoundtripTime > 0 ? reply.RoundtripTime : Math.Round(sw.Elapsed.TotalMilliseconds, 1));
            }
            catch
            {
                // ignore
            }
            if (i < 3) await Task.Delay(120, ct).ConfigureAwait(false);
        }

        if (rtts.Count == 0)
        {
            return new LineCheckStep
            {
                Id = "router",
                Title = "2. Домашний роутер",
                Status = "warn",
                Metric = gatewayIp,
                Detail = "Роутер не ответил на ICMP (возможно, ICMP перехватывается VPN или закрыт на роутере)."
            };
        }

        double avg = Math.Round(rtts.Average(), 1);
        int lost = 4 - rtts.Count;
        string status = lost >= 2 || avg > 25 ? "warn" : "ok";
        return new LineCheckStep
        {
            Id = "router",
            Title = "2. Домашний роутер",
            Status = status,
            Metric = $"{avg} мс",
            Detail = lost > 0
                ? $"Шлюз {gatewayIp} · потери {lost}/4 (возможны помехи Wi-Fi)"
                : $"Шлюз {gatewayIp} · 0% потерь"
        };
    }

    private static async Task<LineCheckStep> CheckDnsAsync(CancellationToken ct)
    {
        var bench = await new DnsBenchmark().RunAsync("example.com", roundsPerServer: 2, timeoutMs: 1600, ct).ConfigureAwait(false);
        var current = bench.Results.FirstOrDefault(r => r.IsSystemCurrent && r.QueriesSucceeded > 0);
        var best = bench.Results.FirstOrDefault(r => r.QueriesSucceeded > 0);

        if (best == null)
        {
            return new LineCheckStep
            {
                Id = "dns",
                Title = "3. DNS (открытие сайтов)",
                Status = "fail",
                Metric = "Нет ответа",
                Detail = "Ни системный, ни публичный DNS не ответили на запрос."
            };
        }

        if (current == null)
        {
            return new LineCheckStep
            {
                Id = "dns",
                Title = "3. DNS (открытие сайтов)",
                Status = "warn",
                Metric = $"{best.AvgMs:0.0} мс",
                Detail = $"Системный DNS не ответил, но публичный {best.ServerName} ({best.IpAddress}) работает."
            };
        }

        bool slow = (current.AvgMs ?? 0) > 120;
        return new LineCheckStep
        {
            Id = "dns",
            Title = "3. DNS (открытие сайтов)",
            Status = slow ? "warn" : "ok",
            Metric = $"{current.AvgMs:0.0} мс",
            Detail = $"Текущий {current.IpAddress} работает" + (best.IpAddress != current.IpAddress ? $" · лидер {best.ServerName} ({best.AvgMs:0.0} мс)" : "")
        };
    }

    private static async Task<LineCheckStep> CheckInternetAsync(bool hasVpn, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://www.cloudflare.com/cdn-cgi/trace");
            req.Headers.UserAgent.ParseAdd("Mozilla/5.0 NakNetwork/0.5");
            var sw = Stopwatch.StartNew();
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            sw.Stop();
            double ms = Math.Round(sw.Elapsed.TotalMilliseconds, 1);

            if (resp.IsSuccessStatusCode)
            {
                return new LineCheckStep
                {
                    Id = "internet",
                    Title = "4. Выход в интернет",
                    Status = hasVpn ? "warn" : (ms > 220 ? "warn" : "ok"),
                    Metric = $"{ms} мс",
                    Detail = hasVpn
                        ? "Интернет доступен (трафик идёт через активный VPN - это добавляет задержку)"
                        : "Прямое соединение с интернетом стабильно"
                };
            }
        }
        catch
        {
            // Fallback failed
        }

        return new LineCheckStep
        {
            Id = "internet",
            Title = "4. Выход в интернет",
            Status = "fail",
            Metric = "Недоступен",
            Detail = "Не удалось установить HTTPS-соединение с внешним сервером."
        };
    }

    private static string BuildVerdict(List<LineCheckStep> steps, bool hasVpn)
    {
        var pc = steps.FirstOrDefault(s => s.Id == "pc");
        var router = steps.FirstOrDefault(s => s.Id == "router");
        var dns = steps.FirstOrDefault(s => s.Id == "dns");
        var inet = steps.FirstOrDefault(s => s.Id == "internet");

        if (pc?.Status == "fail")
            return "Нет активного сетевого подключения на ПК - проверь Wi-Fi адаптер или кабель.";
        if (router?.Status == "fail")
            return "ПК не видит домашний роутер - перезагрузи роутер или переподключись к Wi-Fi.";
        if (inet?.Status == "fail" && router?.Status == "ok")
            return "Связь с роутером есть, но интернета снаружи нет - проблема на стороне провайдера, кабеля WAN или VPN.";
        if (dns?.Status == "fail")
            return "DNS не отвечает - сайты не будут открываться по имени. Попробуй сбросить DNS-кэш или прописать 1.1.1.1.";
        if (pc?.Status == "warn" || router?.Status == "warn")
            return "Замечено узкое место на участке «ПК - Роутер» (слабый сигнал или высокий пинг до роутера).";
        if (hasVpn)
            return "Линия исправна, но трафик идёт через VPN - для точной проверки тарифа и роутера временно отключи VPN.";

        return "Все 4 звена от ПК до интернета работают стабильно - явных разрывов на линии нет.";
    }
}
