using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using NetScope.Core.Diagnostics;
using NetScope.Core.Models;

namespace NetScope.Core.Network;

/// <summary>
/// Показывает, какие программы на ПК сейчас используют сеть (активные TCP/UDP соединения)
/// и текущую общую загрузку активного сетевого адаптера (Мбит/с).
/// </summary>
public sealed class NetworkProcessMonitor
{
    public async Task<NetworkAppsSnapshot> CaptureAsync(
        int trafficSampleMs = 600,
        bool includeListeningOnly = false,
        CancellationToken ct = default)
    {
        var snapshot = new NetworkAppsSnapshot { TimestampUtc = DateTime.UtcNow };

        if (!OperatingSystem.IsWindows())
        {
            snapshot.ErrorMessage = "Просмотр активных соединений процессов поддерживается только в Windows.";
            return snapshot;
        }

        Task<InterfaceTrafficSample?> trafficTask = trafficSampleMs > 0
            ? SampleActiveInterfaceTrafficAsync(trafficSampleMs, ct)
            : Task.FromResult<InterfaceTrafficSample?>(null);

        var entries = new List<NetworkConnectionEntry>();
        try
        {
            entries.AddRange(ReadTcpTableIpv4());
            entries.AddRange(ReadTcpTableIpv6());
            entries.AddRange(ReadUdpTableIpv4());
            entries.AddRange(ReadUdpTableIpv6());
        }
        catch (Exception ex)
        {
            snapshot.ErrorMessage = $"Ошибка чтения сетевых таблиц Windows: {ex.Message}";
        }

        var processCache = new Dictionary<int, (string Name, string Path)>();
        (string Name, string Path) ResolveProcess(int pid)
        {
            if (processCache.TryGetValue(pid, out var cached))
                return cached;

            var info = LookupProcessInfo(pid);
            processCache[pid] = info;
            return info;
        }

        snapshot.TotalTcpConnections = entries.Count(e => e.Protocol.StartsWith("TCP", StringComparison.Ordinal));
        snapshot.TotalEstablished = entries.Count(e => e.State == "ESTABLISHED");
        snapshot.TotalUdpEndpoints = entries.Count(e => e.Protocol.StartsWith("UDP", StringComparison.Ordinal));
        snapshot.Apps = AggregateConnections(entries, ResolveProcess, includeListeningOnly);
        snapshot.ActiveInterfaceTraffic = await trafficTask.ConfigureAwait(false);

        return snapshot;
    }

    public static List<NetworkAppUsage> AggregateConnections(
        IReadOnlyList<NetworkConnectionEntry> entries,
        Func<int, (string Name, string Path)> processResolver,
        bool includeListeningOnly = false)
    {
        var apps = new List<NetworkAppUsage>();

        foreach (var group in entries.GroupBy(e => e.ProcessId))
        {
            int pid = group.Key;
            var tcp = group.Where(e => e.Protocol.StartsWith("TCP", StringComparison.Ordinal)).ToList();
            var udp = group.Where(e => e.Protocol.StartsWith("UDP", StringComparison.Ordinal)).ToList();

            int established = tcp.Count(e => e.State == "ESTABLISHED");
            var listeningPorts = tcp
                .Where(e => e.State == "LISTEN")
                .Select(e => e.LocalPort)
                .Distinct()
                .OrderBy(p => p)
                .Take(12)
                .ToList();

            var remoteEndpoints = tcp
                .Where(e => e.State == "ESTABLISHED"
                    && !string.IsNullOrEmpty(e.RemoteAddress)
                    && e.RemoteAddress != "0.0.0.0"
                    && e.RemoteAddress != "::")
                .OrderBy(e => IsLoopbackAddress(e.RemoteAddress) ? 1 : 0)
                .Select(e => $"{e.RemoteAddress}:{e.RemotePort}")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            int externalConnections = tcp.Count(e => e.State == "ESTABLISHED"
                && !string.IsNullOrEmpty(e.RemoteAddress)
                && e.RemoteAddress != "0.0.0.0"
                && e.RemoteAddress != "::"
                && !IsLoopbackAddress(e.RemoteAddress));

            int uniqueRemoteHosts = tcp
                .Where(e => e.State == "ESTABLISHED"
                    && !string.IsNullOrEmpty(e.RemoteAddress)
                    && e.RemoteAddress != "0.0.0.0"
                    && e.RemoteAddress != "::"
                    && !IsLoopbackAddress(e.RemoteAddress))
                .Select(e => e.RemoteAddress)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();

            if (!includeListeningOnly && established == 0 && udp.Count == 0)
                continue;

            var (name, path) = processResolver(pid);
            apps.Add(new NetworkAppUsage
            {
                ProcessId = pid,
                ProcessName = name,
                ExecutablePath = path,
                EstablishedConnections = established,
                ExternalConnections = externalConnections,
                TotalTcpConnections = tcp.Count,
                ListeningPortsCount = listeningPorts.Count,
                UdpEndpointsCount = udp.Count,
                UniqueRemoteHostsCount = uniqueRemoteHosts,
                SampleRemoteEndpoints = remoteEndpoints.Take(5).ToList(),
                ListeningPorts = listeningPorts
            });
        }

        return apps
            .OrderByDescending(a => a.ExternalConnections)
            .ThenByDescending(a => a.EstablishedConnections)
            .ThenByDescending(a => a.UniqueRemoteHostsCount)
            .ThenByDescending(a => a.UdpEndpointsCount)
            .ThenBy(a => a.ProcessName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsLoopbackAddress(string addr)
        => addr.StartsWith("127.", StringComparison.Ordinal) || addr == "::1";

    private static async Task<InterfaceTrafficSample?> SampleActiveInterfaceTrafficAsync(
        int sampleMs,
        CancellationToken ct)
    {
        var activeNic = NetworkInterface.GetAllNetworkInterfaces()
            .Where(ni => ni.OperationalStatus == OperationalStatus.Up
                && ni.NetworkInterfaceType is not NetworkInterfaceType.Loopback)
            .OrderByDescending(ni => !WindowsSystemProbe.LooksLikeVirtualAdapter(ni.Name, ni.Description)
                && !WindowsSystemProbe.LooksLikeVpnOrTunnel(ni.Name, ni.Description))
            .ThenByDescending(ni => ni.GetIPProperties().GatewayAddresses
                .Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            .FirstOrDefault();

        if (activeNic == null)
            return null;

        try
        {
            var before = activeNic.GetIPStatistics();
            var sw = Stopwatch.StartNew();
            await Task.Delay(sampleMs, ct).ConfigureAwait(false);
            var after = activeNic.GetIPStatistics();
            sw.Stop();

            long rx = Math.Max(0, after.BytesReceived - before.BytesReceived);
            long tx = Math.Max(0, after.BytesSent - before.BytesSent);
            double sec = Math.Max(0.1, sw.Elapsed.TotalSeconds);

            return new InterfaceTrafficSample
            {
                AdapterName = activeNic.Name,
                BytesReceivedInSample = rx,
                BytesSentInSample = tx,
                SampleDurationMs = (int)sw.ElapsedMilliseconds,
                DownloadMbps = Math.Round((rx * 8.0) / (sec * 1_000_000.0), 2),
                UploadMbps = Math.Round((tx * 8.0) / (sec * 1_000_000.0), 2)
            };
        }
        catch
        {
            return null;
        }
    }

    private static (string Name, string Path) LookupProcessInfo(int pid)
    {
        if (pid == 0) return ("System Idle", string.Empty);
        if (pid == 4) return ("System", string.Empty);

        try
        {
            using var proc = Process.GetProcessById(pid);
            string name = proc.ProcessName;
            string path = string.Empty;
            try
            {
                path = proc.MainModule?.FileName ?? string.Empty;
            }
            catch
            {
                // Без прав администратора путь системных процессов недоступен - это нормально
            }
            return (name, path);
        }
        catch
        {
            return ($"PID {pid}", string.Empty);
        }
    }

    private static int DecodePort(uint rawPort)
        => (int)(((rawPort & 0xFF) << 8) | ((rawPort >> 8) & 0xFF));

    private static string FormatTcpState(uint state) => state switch
    {
        1 => "CLOSED",
        2 => "LISTEN",
        3 => "SYN_SENT",
        4 => "SYN_RCVD",
        5 => "ESTABLISHED",
        6 => "FIN_WAIT1",
        7 => "FIN_WAIT2",
        8 => "CLOSE_WAIT",
        9 => "CLOSING",
        10 => "LAST_ACK",
        11 => "TIME_WAIT",
        12 => "DELETE_TCB",
        _ => $"STATE_{state}"
    };

    #region Native iphlpapi.dll TCP/UDP tables

    private const int AfInet = 2;
    private const int AfInet6 = 23;
    private const int TcpTableOwnerPidAll = 5;
    private const int UdpTableOwnerPid = 1;

    private static List<NetworkConnectionEntry> ReadTcpTableIpv4()
    {
        var list = new List<NetworkConnectionEntry>();
        int size = 0;
        _ = GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet, TcpTableOwnerPidAll, 0);
        if (size <= 0) return list;
        size += 4096;

        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, false, AfInet, TcpTableOwnerPidAll, 0) != 0)
                return list;

            int count = Marshal.ReadInt32(buf);
            IntPtr rowPtr = IntPtr.Add(buf, 4);
            int rowSize = Marshal.SizeOf<MibTcpRowOwnerPid>();

            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MibTcpRowOwnerPid>(IntPtr.Add(rowPtr, i * rowSize));
                list.Add(new NetworkConnectionEntry
                {
                    Protocol = "TCP",
                    LocalAddress = new IPAddress(row.localAddr).ToString(),
                    LocalPort = DecodePort(row.localPort),
                    RemoteAddress = new IPAddress(row.remoteAddr).ToString(),
                    RemotePort = DecodePort(row.remotePort),
                    State = FormatTcpState(row.state),
                    ProcessId = (int)row.owningPid
                });
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }

        return list;
    }

    private static List<NetworkConnectionEntry> ReadTcpTableIpv6()
    {
        var list = new List<NetworkConnectionEntry>();
        int size = 0;
        _ = GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet6, TcpTableOwnerPidAll, 0);
        if (size <= 0) return list;
        size += 4096;

        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, false, AfInet6, TcpTableOwnerPidAll, 0) != 0)
                return list;

            int count = Marshal.ReadInt32(buf);
            IntPtr rowPtr = IntPtr.Add(buf, 4);
            int rowSize = Marshal.SizeOf<MibTcp6RowOwnerPid>();

            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MibTcp6RowOwnerPid>(IntPtr.Add(rowPtr, i * rowSize));
                list.Add(new NetworkConnectionEntry
                {
                    Protocol = "TCPv6",
                    LocalAddress = new IPAddress(row.localAddr).ToString(),
                    LocalPort = DecodePort(row.localPort),
                    RemoteAddress = new IPAddress(row.remoteAddr).ToString(),
                    RemotePort = DecodePort(row.remotePort),
                    State = FormatTcpState(row.state),
                    ProcessId = (int)row.owningPid
                });
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }

        return list;
    }

    private static List<NetworkConnectionEntry> ReadUdpTableIpv4()
    {
        var list = new List<NetworkConnectionEntry>();
        int size = 0;
        _ = GetExtendedUdpTable(IntPtr.Zero, ref size, false, AfInet, UdpTableOwnerPid, 0);
        if (size <= 0) return list;
        size += 4096;

        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedUdpTable(buf, ref size, false, AfInet, UdpTableOwnerPid, 0) != 0)
                return list;

            int count = Marshal.ReadInt32(buf);
            IntPtr rowPtr = IntPtr.Add(buf, 4);
            int rowSize = Marshal.SizeOf<MibUdpRowOwnerPid>();

            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MibUdpRowOwnerPid>(IntPtr.Add(rowPtr, i * rowSize));
                list.Add(new NetworkConnectionEntry
                {
                    Protocol = "UDP",
                    LocalAddress = new IPAddress(row.localAddr).ToString(),
                    LocalPort = DecodePort(row.localPort),
                    RemoteAddress = "*",
                    RemotePort = 0,
                    State = "UDP",
                    ProcessId = (int)row.owningPid
                });
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }

        return list;
    }

    private static List<NetworkConnectionEntry> ReadUdpTableIpv6()
    {
        var list = new List<NetworkConnectionEntry>();
        int size = 0;
        _ = GetExtendedUdpTable(IntPtr.Zero, ref size, false, AfInet6, UdpTableOwnerPid, 0);
        if (size <= 0) return list;
        size += 4096;

        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedUdpTable(buf, ref size, false, AfInet6, UdpTableOwnerPid, 0) != 0)
                return list;

            int count = Marshal.ReadInt32(buf);
            IntPtr rowPtr = IntPtr.Add(buf, 4);
            int rowSize = Marshal.SizeOf<MibUdp6RowOwnerPid>();

            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MibUdp6RowOwnerPid>(IntPtr.Add(rowPtr, i * rowSize));
                list.Add(new NetworkConnectionEntry
                {
                    Protocol = "UDPv6",
                    LocalAddress = new IPAddress(row.localAddr).ToString(),
                    LocalPort = DecodePort(row.localPort),
                    RemoteAddress = "*",
                    RemotePort = 0,
                    State = "UDP",
                    ProcessId = (int)row.owningPid
                });
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }

        return list;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(
        IntPtr pTcpTable,
        ref int pdwSize,
        [MarshalAs(UnmanagedType.Bool)] bool bOrder,
        int ulAf,
        int tableClass,
        uint reserved);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedUdpTable(
        IntPtr pUdpTable,
        ref int pdwSize,
        [MarshalAs(UnmanagedType.Bool)] bool bOrder,
        int ulAf,
        int tableClass,
        uint reserved);

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRowOwnerPid
    {
        public uint state;
        public uint localAddr;
        public uint localPort;
        public uint remoteAddr;
        public uint remotePort;
        public uint owningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] localAddr;
        public uint localScopeId;
        public uint localPort;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] remoteAddr;
        public uint remoteScopeId;
        public uint remotePort;
        public uint state;
        public uint owningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibUdpRowOwnerPid
    {
        public uint localAddr;
        public uint localPort;
        public uint owningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibUdp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] localAddr;
        public uint localScopeId;
        public uint localPort;
        public uint owningPid;
    }

    #endregion
}
