using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using NetScope.Core.Models;

namespace NetScope.Core.Network;

/// <summary>
/// Честный DNS-бенчмарк: отправляет реальные UDP DNS-запросы (RFC 1035) к текущему системному DNS
/// и популярным публичным серверам (Cloudflare, Google, Quad9, Яндекс).
/// </summary>
public sealed class DnsBenchmark
{
    private static readonly (string Name, string Ip, string Note)[] BuiltinServers =
    [
        ("Cloudflare", "1.1.1.1", "Быстрый и приватный DNS без логирования запросов"),
        ("Google", "8.8.8.8", "Надёжный и широко поддерживаемый DNS-сервис"),
        ("Яндекс.DNS", "77.88.8.8", "Российские серверы с минимальным пингом по РФ"),
        ("OpenDNS", "208.67.222.222", "DNS от Cisco со встроенной защитой от фишинга"),
        ("Quad9", "9.9.9.9", "Фокус на безопасности с блокировкой угроз"),
        ("AdGuard DNS", "94.140.14.14", "Блокирует рекламу, трекеры и опасные сайты")
    ];

    public async Task<DnsBenchmarkResult> RunAsync(
        string testDomain = "example.com",
        int roundsPerServer = 3,
        int timeoutMs = 2000,
        CancellationToken ct = default)
    {
        string cleanDomain = string.IsNullOrWhiteSpace(testDomain) ? "example.com" : testDomain.Trim().TrimEnd('.');
        int rounds = Math.Clamp(roundsPerServer, 1, 10);
        var currentSystemDns = DetectCurrentSystemIpv4DnsServers();

        var servers = BuildServerList(currentSystemDns);
        var tasks = servers.Select(s => BenchmarkServerAsync(s, cleanDomain, rounds, timeoutMs, ct));
        var items = (await Task.WhenAll(tasks).ConfigureAwait(false))
            .OrderByDescending(i => i.QueriesSucceeded > 0)
            .ThenBy(i => i.LossPercent)
            .ThenBy(i => i.AvgMs ?? double.MaxValue)
            .ToList();

        var fastest = items.FirstOrDefault(i => i.QueriesSucceeded > 0);
        var currentBest = items.FirstOrDefault(i => i.IsSystemCurrent && i.QueriesSucceeded > 0);

        string recommendation = BuildRecommendation(fastest, currentBest, currentSystemDns);

        return new DnsBenchmarkResult
        {
            TimestampUtc = DateTime.UtcNow,
            TestDomain = cleanDomain,
            RoundsPerServer = rounds,
            CurrentSystemDnsServers = currentSystemDns,
            Results = items,
            FastestServerName = fastest?.ServerName,
            FastestServerIp = fastest?.IpAddress,
            Recommendation = recommendation
        };
    }

    public static List<string> DetectCurrentSystemIpv4DnsServers()
    {
        var result = new List<string>();
        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(ni => ni.OperationalStatus == OperationalStatus.Up
                    && ni.NetworkInterfaceType != NetworkInterfaceType.Loopback
                    && ni.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .OrderByDescending(ni => ni.GetIPProperties().GatewayAddresses
                    .Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork));

            foreach (var ni in interfaces)
            {
                var props = ni.GetIPProperties();
                foreach (var dns in props.DnsAddresses)
                {
                    if (dns.AddressFamily != AddressFamily.InterNetwork)
                        continue;
                    string ip = dns.ToString();
                    if (ip.StartsWith("127.", StringComparison.Ordinal))
                        continue;
                    if (!result.Contains(ip, StringComparer.OrdinalIgnoreCase))
                        result.Add(ip);
                }
            }
        }
        catch
        {
            // Возвращаем то, что удалось собрать
        }

        return result;
    }

    public static byte[] BuildDnsQueryPacket(string domain, ushort transactionId)
    {
        var packet = new List<byte>(64)
        {
            (byte)(transactionId >> 8),
            (byte)(transactionId & 0xFF),
            0x01, 0x00, // Standard query, Recursion Desired (RD=1)
            0x00, 0x01, // QDCOUNT = 1
            0x00, 0x00, // ANCOUNT = 0
            0x00, 0x00, // NSCOUNT = 0
            0x00, 0x00  // ARCOUNT = 0
        };

        foreach (string label in domain.Trim('.').Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            byte[] labelBytes = Encoding.ASCII.GetBytes(label);
            int len = Math.Min(labelBytes.Length, 63);
            packet.Add((byte)len);
            for (int i = 0; i < len; i++)
                packet.Add(labelBytes[i]);
        }

        packet.Add(0x00); // Конец QNAME
        packet.Add(0x00);
        packet.Add(0x01); // QTYPE = A (1)
        packet.Add(0x00);
        packet.Add(0x01); // QCLASS = IN (1)
        return packet.ToArray();
    }

    public static (bool Valid, int RCode, List<string> Ipv4Answers) ParseDnsResponse(
        byte[] data,
        ushort expectedTransactionId)
    {
        var ips = new List<string>();
        if (data.Length < 12)
            return (false, -1, ips);

        ushort txId = (ushort)((data[0] << 8) | data[1]);
        if (txId != expectedTransactionId)
            return (false, -1, ips);

        bool isResponse = (data[2] & 0x80) != 0;
        if (!isResponse)
            return (false, -1, ips);

        int rcode = data[3] & 0x0F;
        int qdCount = (data[4] << 8) | data[5];
        int anCount = (data[6] << 8) | data[7];

        int offset = 12;
        for (int q = 0; q < qdCount; q++)
        {
            if (!SkipDnsName(data, ref offset))
                return (true, rcode, ips);
            if (offset + 4 > data.Length)
                return (true, rcode, ips);
            offset += 4; // QTYPE + QCLASS
        }

        for (int a = 0; a < anCount; a++)
        {
            if (!SkipDnsName(data, ref offset))
                break;
            if (offset + 10 > data.Length)
                break;

            int type = (data[offset] << 8) | data[offset + 1];
            int rdLength = (data[offset + 8] << 8) | data[offset + 9];
            offset += 10;

            if (offset + rdLength > data.Length)
                break;

            if (type == 1 && rdLength == 4) // A record
            {
                ips.Add($"{data[offset]}.{data[offset + 1]}.{data[offset + 2]}.{data[offset + 3]}");
            }

            offset += rdLength;
        }

        return (true, rcode, ips);
    }

    private static bool SkipDnsName(byte[] data, ref int offset)
    {
        int guard = 0;
        while (offset < data.Length && guard++ < 128)
        {
            byte len = data[offset];
            if (len == 0)
            {
                offset++;
                return true;
            }

            if ((len & 0xC0) == 0xC0)
            {
                // Сжатый указатель на имя (2 байта)
                if (offset + 1 >= data.Length)
                    return false;
                offset += 2;
                return true;
            }

            offset += 1 + len;
        }

        return false;
    }

    private static List<DnsServerEntry> BuildServerList(List<string> currentSystemDns)
    {
        var list = new List<DnsServerEntry>();
        var addedIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Добавляем до 2 текущих системных DNS-серверов первыми
        int sysIdx = 1;
        foreach (string sysIp in currentSystemDns.Take(2))
        {
            var builtinMatch = BuiltinServers.FirstOrDefault(b => string.Equals(b.Ip, sysIp, StringComparison.OrdinalIgnoreCase));
            string name = !string.IsNullOrEmpty(builtinMatch.Name)
                ? $"{builtinMatch.Name} (текущий)"
                : sysIdx == 1 ? "Текущий DNS (система/роутер)" : $"Текущий DNS #{sysIdx}";
            string note = !string.IsNullOrEmpty(builtinMatch.Note) ? builtinMatch.Note : "Используется сейчас в Windows";

            list.Add(new DnsServerEntry
            {
                Name = name,
                IpAddress = sysIp,
                IsSystemCurrent = true,
                Note = note
            });
            addedIps.Add(sysIp);
            sysIdx++;
        }

        foreach (var (name, ip, note) in BuiltinServers)
        {
            if (addedIps.Add(ip))
            {
                list.Add(new DnsServerEntry
                {
                    Name = name,
                    IpAddress = ip,
                    IsSystemCurrent = false,
                    Note = note
                });
            }
        }

        return list;
    }

    private static async Task<DnsBenchmarkItem> BenchmarkServerAsync(
        DnsServerEntry server,
        string domain,
        int rounds,
        int timeoutMs,
        CancellationToken ct)
    {
        var item = new DnsBenchmarkItem
        {
            ServerName = server.Name,
            IpAddress = server.IpAddress,
            IsSystemCurrent = server.IsSystemCurrent,
            Note = server.Note,
            QueriesSent = rounds
        };

        var rtts = new List<double>();
        var resolvedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? lastError = null;

        for (int i = 0; i < rounds; i++)
        {
            ct.ThrowIfCancellationRequested();
            ushort txId = (ushort)Random.Shared.Next(1, 65535);
            byte[] query = BuildDnsQueryPacket(domain, txId);

            try
            {
                using var udp = new UdpClient(AddressFamily.InterNetwork);
                var endpoint = new IPEndPoint(IPAddress.Parse(server.IpAddress), 53);
                var sw = Stopwatch.StartNew();

                await udp.SendAsync(query, query.Length, endpoint).ConfigureAwait(false);

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(timeoutMs);

                var recv = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
                sw.Stop();

                var (valid, rcode, ips) = ParseDnsResponse(recv.Buffer, txId);
                if (valid && rcode == 0)
                {
                    item.QueriesSucceeded++;
                    rtts.Add(Math.Round(sw.Elapsed.TotalMilliseconds, 1));
                    foreach (var ip in ips)
                        resolvedSet.Add(ip);
                }
                else
                {
                    lastError = valid ? $"DNS RCODE={rcode}" : "Некорректный DNS-ответ";
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                lastError = "Таймаут";
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
            }
        }

        if (rtts.Count > 0)
        {
            item.MinMs = Math.Round(rtts.Min(), 1);
            item.AvgMs = Math.Round(rtts.Average(), 1);
            item.MaxMs = Math.Round(rtts.Max(), 1);
            item.ResolvedIps = resolvedSet.ToList();
            item.Status = item.QueriesSucceeded == rounds ? "OK" : "Частичные потери";
        }
        else
        {
            item.Status = lastError ?? "Нет ответа";
        }

        return item;
    }

    private static string BuildRecommendation(
        DnsBenchmarkItem? fastest,
        DnsBenchmarkItem? currentBest,
        List<string> currentSystemDns)
    {
        if (fastest == null)
            return "Ни один из проверенных DNS-серверов не ответил - проверь подключение к интернету или фаервол (порт UDP 53).";

        if (currentBest == null)
            return currentSystemDns.Count > 0
                ? $"Текущий системный DNS ({string.Join(", ", currentSystemDns)}) не ответил. Быстрее всего работает {fastest.ServerName} ({fastest.IpAddress}) - {fastest.AvgMs} мс."
                : $"Самый быстрый DNS - {fastest.ServerName} ({fastest.IpAddress}) со средним откликом {fastest.AvgMs} мс.";

        if (fastest.IsSystemCurrent)
            return $"Твой текущий DNS ({fastest.IpAddress}) уже самый быстрый ({fastest.AvgMs} мс) - менять не нужно.";

        double delta = (currentBest.AvgMs ?? 0) - (fastest.AvgMs ?? 0);
        if (delta < 8.0)
            return $"Текущий DNS ({currentBest.IpAddress}, {currentBest.AvgMs} мс) работает почти так же быстро, как лидер {fastest.ServerName} ({fastest.IpAddress}, {fastest.AvgMs} мс) - менять не обязательно.";

        return $"Лидер по скорости: {fastest.ServerName} ({fastest.IpAddress}) - {fastest.AvgMs} мс против {currentBest.AvgMs} мс у текущего DNS ({currentBest.IpAddress}).";
    }
}
