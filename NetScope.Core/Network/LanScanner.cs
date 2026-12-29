using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using NetScope.Core.Diagnostics;
using NetScope.Core.Models;
using NetScope.Core.Wifi;

namespace NetScope.Core.Network;

/// <summary>
/// Быстрый сканер локальной сети (LAN): нативное L2 ARP-обнаружение (SendARP, iphlpapi.dll)
/// с привязкой к физическому локальному интерфейсу (не перехватывается VPN/TUN и находит
/// даже устройства с закрытым ICMP-фаерволом) + замер пинга и определение производителей OUI.
/// </summary>
public sealed class LanScanner
{
    private static readonly byte[] PingPayload = "NetScopeLan"u8.ToArray();

    public async Task<LanScanResult> ScanAsync(
        bool skipActiveProbe = false,
        bool resolveHostnames = true,
        int pingTimeoutMs = 350,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var result = new LanScanResult { TimestampUtc = DateTime.UtcNow };

        var selected = SelectPrimaryLocalInterface();
        if (selected == null)
        {
            result.ErrorMessage = "Не найден активный локальный сетевой интерфейс IPv4 со шлюзом.";
            return result;
        }

        result.AdapterName = selected.AdapterName;
        result.LocalIp = selected.LocalIp.ToString();
        result.SubnetMask = selected.SubnetMask.ToString();
        result.GatewayIp = selected.GatewayIp?.ToString() ?? string.Empty;

        var (subnetCidr, hostsToScan, networkUint, maskUint) = CalculateScanRange(selected.LocalIp, selected.SubnetMask);
        result.SubnetCidr = subnetCidr;

        var discoveredMacs = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // 1. Активный L2 ARP-опрос через SendARP (привязан к srcIp локального адаптера - обходит VPN/TUN)
        // Используем выделенные лёгкие потоки (без голодания ThreadPool), чтобы /24 проходила за ~3-5 секунд.
        if (!skipActiveProbe && OperatingSystem.IsWindows() && hostsToScan.Count > 0)
        {
            uint srcIpAddr = IpToNetworkOrderUint(selected.LocalIp);
            await ProbeSubnetWithSendArpAsync(hostsToScan, srcIpAddr, discoveredMacs, ct).ConfigureAwait(false);
        }

        // 2. Дополняем из кэша нативной ARP-таблицы Windows
        var arpEntries = ReadWindowsArpTable();
        foreach (var arp in arpEntries)
        {
            if (arp.Mac == "00:00:00:00:00:00" || arp.Mac == "FF:FF:FF:FF:FF:FF")
                continue;

            uint ipVal = IpToUint(arp.Ip);
            if ((ipVal & maskUint) != networkUint)
                continue;

            if (IsBroadcastOrMulticast(arp.Ip, networkUint, maskUint))
                continue;

            discoveredMacs.TryAdd(arp.Ip.ToString(), arp.Mac);
        }

        var devicesByIp = new Dictionary<string, LanDeviceInfo>(StringComparer.OrdinalIgnoreCase);

        // Добавляем текущий ПК
        var (localVendor, localIoT) = OuiDatabase.Lookup(selected.MacAddress);
        devicesByIp[result.LocalIp] = new LanDeviceInfo
        {
            IpAddress = result.LocalIp,
            MacAddress = selected.MacAddress,
            Vendor = localVendor,
            IsIoT = localIoT,
            Hostname = Environment.MachineName,
            IsLocalHost = true,
            IsGateway = string.Equals(result.LocalIp, result.GatewayIp, StringComparison.OrdinalIgnoreCase),
            PingMs = 0,
            IsReachable = true,
            Source = "Local"
        };

        foreach (var (ipStr, mac) in discoveredMacs)
        {
            if (devicesByIp.ContainsKey(ipStr))
                continue;

            var (vendor, isIoT) = OuiDatabase.Lookup(mac);
            devicesByIp[ipStr] = new LanDeviceInfo
            {
                IpAddress = ipStr,
                MacAddress = mac,
                Vendor = vendor,
                IsIoT = isIoT,
                IsGateway = string.Equals(ipStr, result.GatewayIp, StringComparison.OrdinalIgnoreCase),
                IsLocalHost = false,
                IsReachable = true,
                Source = "ARP"
            };
        }

        var deviceList = devicesByIp.Values
            .OrderByDescending(d => d.IsGateway)
            .ThenByDescending(d => d.IsLocalHost)
            .ThenBy(d => IpToUint(IPAddress.Parse(d.IpAddress)))
            .ToList();

        // 3. Быстрый замер пинга и (опционально) имён ТОЛЬКО для реально найденных устройств
        var remoteDevices = deviceList.Where(d => !d.IsLocalHost).ToList();
        if (remoteDevices.Count > 0)
        {
            var enrichTasks = remoteDevices.Select(async device =>
            {
                if (!skipActiveProbe && IPAddress.TryParse(device.IpAddress, out var ip))
                {
                    var rtt = await TryPingHostAsync(ip, pingTimeoutMs).ConfigureAwait(false);
                    if (rtt.HasValue)
                    {
                        device.PingMs = rtt.Value;
                        device.Source = "ARP + ICMP";
                    }
                }

                if (resolveHostnames && string.IsNullOrEmpty(device.Hostname))
                {
                    device.Hostname = await TryResolveHostnameAsync(device.IpAddress, 350, ct).ConfigureAwait(false);
                }
            });

            await Task.WhenAll(enrichTasks).ConfigureAwait(false);
        }

        sw.Stop();
        result.DurationMs = sw.ElapsedMilliseconds;
        result.Devices = deviceList;
        return result;
    }

    /// <summary>
    /// Быстрая серия из 4 ICMP-пингов до конкретного устройства в домашней сети (роутер, ТВ, приставка).
    /// </summary>
    public async Task<HostPingSummary> PingHostAsync(string host, int count = 4, int timeoutMs = 800, CancellationToken ct = default)
    {
        var summary = new HostPingSummary { Host = host, Sent = Math.Clamp(count, 1, 10) };
        if (string.IsNullOrWhiteSpace(host))
        {
            summary.ErrorMessage = "Не указан адрес устройства.";
            return summary;
        }

        var rtts = new List<double>();
        using var ping = new Ping();

        for (int i = 0; i < summary.Sent; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var sw = Stopwatch.StartNew();
                var reply = await ping.SendPingAsync(host, timeoutMs, PingPayload).ConfigureAwait(false);
                sw.Stop();
                if (reply.Status == IPStatus.Success)
                {
                    double ms = reply.RoundtripTime > 0 ? reply.RoundtripTime : Math.Round(sw.Elapsed.TotalMilliseconds, 1);
                    rtts.Add(ms);
                }
            }
            catch
            {
                // Таймаут или ICMP закрыт фаерволом устройства
            }

            if (i + 1 < summary.Sent)
                await Task.Delay(120, ct).ConfigureAwait(false);
        }

        summary.Received = rtts.Count;
        summary.LossPercent = Math.Round((summary.Sent - summary.Received) * 100.0 / summary.Sent, 0);
        if (rtts.Count > 0)
        {
            summary.MinMs = Math.Round(rtts.Min(), 1);
            summary.AvgMs = Math.Round(rtts.Average(), 1);
            summary.MaxMs = Math.Round(rtts.Max(), 1);
        }
        return summary;
    }

    /// <summary>
    /// Вычисляет список IP для сканирования, безопасно ограничивая диапазон до /24 вокруг локального IP.
    /// </summary>
    public static (string Cidr, List<IPAddress> Hosts, uint NetworkUint, uint MaskUint) CalculateScanRange(
        IPAddress localIp,
        IPAddress subnetMask)
    {
        uint ipUint = IpToUint(localIp);
        uint maskUint = IpToUint(subnetMask);
        int prefixLength = CountMaskBits(maskUint);

        uint actualNetwork = ipUint & maskUint;
        string cidr = $"{UintToIp(actualNetwork)}/{prefixLength}";

        // Ограничиваем перебор до /24 (макс. 254 хоста), чтобы не сканировать огромные /16 подсети
        uint scanMask = prefixLength < 24 ? 0xFFFFFF00u : maskUint;
        uint scanNetwork = ipUint & scanMask;
        uint scanBroadcast = scanNetwork | ~scanMask;

        var hosts = new List<IPAddress>();
        for (uint addr = scanNetwork + 1; addr < scanBroadcast; addr++)
        {
            if (addr == ipUint)
                continue;
            hosts.Add(UintToIp(addr));
        }

        return (cidr, hosts, actualNetwork, maskUint);
    }

    private sealed record LocalInterfaceSelection(
        string AdapterName,
        IPAddress LocalIp,
        IPAddress SubnetMask,
        IPAddress? GatewayIp,
        string MacAddress);

    private static LocalInterfaceSelection? SelectPrimaryLocalInterface()
    {
        var candidates = new List<(LocalInterfaceSelection Info, int Priority)>();

        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up)
                continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;

            var ipProps = ni.GetIPProperties();
            var unicast = ipProps.UnicastAddresses
                .FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork
                    && !IPAddress.IsLoopback(u.Address)
                    && !u.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal));

            if (unicast?.IPv4Mask == null)
                continue;

            var gateway = ipProps.GatewayAddresses
                .FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork
                    && !g.Address.Equals(IPAddress.Any))
                ?.Address;

            bool isVpn = WindowsSystemProbe.LooksLikeVpnOrTunnel(ni.Name, ni.Description);
            bool isVirtual = WindowsSystemProbe.LooksLikeVirtualAdapter(ni.Name, ni.Description);

            int priority = 0;
            if (!isVpn && !isVirtual) priority += 100;
            if (gateway != null) priority += 50;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet) priority += 25;

            var info = new LocalInterfaceSelection(
                ni.Name,
                unicast.Address,
                unicast.IPv4Mask,
                gateway,
                OuiDatabase.NormalizeMac(ni.GetPhysicalAddress().ToString()));

            candidates.Add((info, priority));
        }

        return candidates.OrderByDescending(c => c.Priority).FirstOrDefault().Info;
    }

    private static async Task<double?> TryPingHostAsync(IPAddress ip, int timeoutMs)
    {
        using var ping = new Ping();
        try
        {
            var sw = Stopwatch.StartNew();
            var reply = await ping.SendPingAsync(ip, timeoutMs, PingPayload).ConfigureAwait(false);
            sw.Stop();
            if (reply.Status == IPStatus.Success)
                return reply.RoundtripTime > 0 ? reply.RoundtripTime : Math.Round(sw.Elapsed.TotalMilliseconds, 1);
        }
        catch
        {
            // Игнорируем недоступные хосты
        }
        return null;
    }

    private static async Task<string> TryResolveHostnameAsync(string ip, int timeoutMs, CancellationToken ct)
    {
        try
        {
            var task = Dns.GetHostEntryAsync(ip);
            var done = await Task.WhenAny(task, Task.Delay(timeoutMs, ct)).ConfigureAwait(false);
            if (done == task)
            {
                var entry = await task.ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(entry.HostName)
                    && !string.Equals(entry.HostName, ip, StringComparison.OrdinalIgnoreCase))
                {
                    return entry.HostName;
                }
            }
        }
        catch
        {
            // Локальный DNS может не знать имя устройства
        }
        return string.Empty;
    }

    private static bool IsBroadcastOrMulticast(IPAddress ip, uint networkUint, uint maskUint)
    {
        byte[] b = ip.GetAddressBytes();
        if (b[0] >= 224)
            return true;

        uint val = IpToUint(ip);
        uint broadcast = networkUint | ~maskUint;
        return val == broadcast || val == networkUint;
    }

    private static uint IpToUint(IPAddress ip)
    {
        byte[] b = ip.GetAddressBytes();
        return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
    }

    private static uint IpToNetworkOrderUint(IPAddress ip)
    {
        byte[] b = ip.GetAddressBytes();
        return BitConverter.ToUInt32(b, 0);
    }

    private static IPAddress UintToIp(uint val) => new(
    [
        (byte)(val >> 24),
        (byte)((val >> 16) & 0xFF),
        (byte)((val >> 8) & 0xFF),
        (byte)(val & 0xFF)
    ]);

    private static int CountMaskBits(uint mask)
    {
        int count = 0;
        while (mask != 0)
        {
            count += (int)(mask & 1);
            mask >>= 1;
        }
        return count;
    }

    #region Native Windows ARP (iphlpapi.dll: SendARP + GetIpNetTable)

    private static Task ProbeSubnetWithSendArpAsync(
        List<IPAddress> hosts,
        uint srcIpNetOrder,
        ConcurrentDictionary<string, string> discoveredMacs,
        CancellationToken ct)
    {
        return Task.Run(() =>
        {
            // Безопасное число потоков (64) - быстро (~4-5 с) и без ARP-шторма на слабых ноутах и роутерах
            int workerCount = Math.Min(hosts.Count, 64);
            int nextIndex = -1;
            var threads = new Thread[workerCount];

            for (int w = 0; w < workerCount; w++)
            {
                var thread = new Thread(() =>
                {
                    while (!ct.IsCancellationRequested)
                    {
                        int idx = Interlocked.Increment(ref nextIndex);
                        if (idx >= hosts.Count)
                            break;

                        var ip = hosts[idx];
                        if (TrySendArp(ip, srcIpNetOrder, out string mac))
                            discoveredMacs[ip.ToString()] = mac;
                    }
                }, maxStackSize: 128 * 1024)
                {
                    IsBackground = true,
                    Name = $"NetScope-ARP-{w}"
                };

                threads[w] = thread;
                thread.Start();
            }

            foreach (var thread in threads)
                thread.Join();
        }, ct);
    }

    private static bool TrySendArp(IPAddress destIp, uint srcIpNetOrder, out string mac)
    {
        mac = string.Empty;
        byte[] macBytes = new byte[6];
        int len = macBytes.Length;
        uint destIpNetOrder = IpToNetworkOrderUint(destIp);

        int res = SendARP(destIpNetOrder, srcIpNetOrder, macBytes, ref len);
        if (res != 0 || len != 6)
            return false;

        string formatted = $"{macBytes[0]:X2}:{macBytes[1]:X2}:{macBytes[2]:X2}:{macBytes[3]:X2}:{macBytes[4]:X2}:{macBytes[5]:X2}";
        if (formatted == "00:00:00:00:00:00" || formatted == "FF:FF:FF:FF:FF:FF")
            return false;

        mac = formatted;
        return true;
    }

    private readonly record struct ArpEntry(IPAddress Ip, string Mac, uint EntryType);

    private static List<ArpEntry> ReadWindowsArpTable()
    {
        var entries = new List<ArpEntry>();
        if (!OperatingSystem.IsWindows())
            return entries;

        int bufferSize = 0;
        int res = GetIpNetTable(IntPtr.Zero, ref bufferSize, false);
        if (bufferSize <= 0)
            return entries;
        bufferSize += 2048;

        IntPtr buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            res = GetIpNetTable(buffer, ref bufferSize, false);
            if (res != 0)
                return entries;

            int count = Marshal.ReadInt32(buffer);
            IntPtr rowPtr = IntPtr.Add(buffer, 4);
            int rowSize = Marshal.SizeOf<MibIpNetRow>();

            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MibIpNetRow>(IntPtr.Add(rowPtr, i * rowSize));
                if (row.dwType == 2 /* Invalid */ || row.dwPhysAddrLen != 6)
                    continue;

                var ip = new IPAddress(row.dwAddr);
                string mac = $"{row.bPhysAddr0:X2}:{row.bPhysAddr1:X2}:{row.bPhysAddr2:X2}:{row.bPhysAddr3:X2}:{row.bPhysAddr4:X2}:{row.bPhysAddr5:X2}";
                entries.Add(new ArpEntry(ip, mac, row.dwType));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return entries;
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int SendARP(uint destIp, uint srcIp, byte[] pMacAddr, ref int phyAddrLen);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern int GetIpNetTable(IntPtr pIpNetTable, ref int pdwSize, [MarshalAs(UnmanagedType.Bool)] bool bOrder);

    [StructLayout(LayoutKind.Sequential)]
    private struct MibIpNetRow
    {
        public uint dwIndex;
        public uint dwPhysAddrLen;
        public byte bPhysAddr0;
        public byte bPhysAddr1;
        public byte bPhysAddr2;
        public byte bPhysAddr3;
        public byte bPhysAddr4;
        public byte bPhysAddr5;
        public byte bPhysAddr6;
        public byte bPhysAddr7;
        public uint dwAddr;
        public uint dwType;
    }

    #endregion
}
