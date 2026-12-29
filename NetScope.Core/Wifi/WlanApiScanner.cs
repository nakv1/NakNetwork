using System.Runtime.InteropServices;
using System.Text;
using NetScope.Core.Models;

namespace NetScope.Core.Wifi;

/// <summary>
/// Нативный сканер Wi-Fi поверх Windows Native Wifi API (wlanapi.dll).
/// </summary>
public sealed class WlanApiScanner
{
    private const uint ErrorSuccess = 0;
    private const uint ErrorAccessDenied = 5;
    private const uint WlanClientVersionVista = 2;
    private const int WlanIntfOpcodeCurrentConnection = 7;
    private const int WlanIntfOpcodeChannelNumber = 8;
    private const uint WlanNotificationSourceNone = 0;
    private const uint WlanNotificationSourceAcm = 0x00000008;
    private const uint WlanNotificationAcmScanComplete = 7;
    private const uint WlanNotificationAcmScanFail = 8;

    public WifiScanResult Scan(bool triggerActiveScan = false, int activeScanTimeoutMs = 4500)
    {
        var result = new WifiScanResult { TimestampUtc = DateTime.UtcNow };

        if (!OperatingSystem.IsWindows())
        {
            result.ErrorMessage = "Нативный Wi-Fi сканер работает только в Windows.";
            return result;
        }

        IntPtr clientHandle = IntPtr.Zero;
        IntPtr interfaceListPtr = IntPtr.Zero;

        try
        {
            uint openCode = WlanOpenHandle(WlanClientVersionVista, IntPtr.Zero, out _, out clientHandle);
            if (openCode != ErrorSuccess)
            {
                result.LocationPermissionDenied = openCode == ErrorAccessDenied;
                result.ErrorMessage = openCode == ErrorAccessDenied
                    ? "Windows заблокировала доступ к Wi-Fi данным (проверь разрешение «Местоположение» в Параметрах)."
                    : $"Не удалось открыть WLAN API (код {openCode}). Возможно, служба автонастройки WLAN отключена.";
                return result;
            }

            uint enumCode = WlanEnumInterfaces(clientHandle, IntPtr.Zero, out interfaceListPtr);
            if (enumCode != ErrorSuccess || interfaceListPtr == IntPtr.Zero)
            {
                result.ErrorMessage = $"Не удалось получить список Wi-Fi адаптеров (код {enumCode}).";
                return result;
            }

            int count = Marshal.ReadInt32(interfaceListPtr, 0);
            int entrySize = Marshal.SizeOf<WlanInterfaceInfoNative>();
            IntPtr entryPtr = IntPtr.Add(interfaceListPtr, 8);

            var allNetworks = new Dictionary<string, WifiNetworkInfo>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < count; i++)
            {
                var nativeIf = Marshal.PtrToStructure<WlanInterfaceInfoNative>(IntPtr.Add(entryPtr, i * entrySize));
                var iface = new WifiInterfaceInfo
                {
                    InterfaceGuid = nativeIf.InterfaceGuid,
                    Description = nativeIf.strInterfaceDescription.Trim(),
                    State = FormatInterfaceState(nativeIf.isState)
                };

                QueryCurrentConnection(clientHandle, nativeIf.InterfaceGuid, iface, result);
                result.Interfaces.Add(iface);

                if (triggerActiveScan)
                {
                    PerformActiveScanAndWait(clientHandle, nativeIf.InterfaceGuid, activeScanTimeoutMs);
                }

                ReadBssList(clientHandle, nativeIf.InterfaceGuid, iface.ConnectedBssid, allNetworks, result);
            }

            result.Networks = allNetworks.Values
                .OrderByDescending(n => n.IsConnected)
                .ThenByDescending(n => n.RssiDbm)
                .ToList();

            return result;
        }
        catch (DllNotFoundException)
        {
            result.ErrorMessage = "Библиотека wlanapi.dll не найдена (на ПК нет беспроводного стека Windows).";
            return result;
        }
        catch (Exception ex)
        {
            result.ErrorMessage = $"Ошибка при сканировании Wi-Fi: {ex.Message}";
            return result;
        }
        finally
        {
            if (interfaceListPtr != IntPtr.Zero)
                WlanFreeMemory(interfaceListPtr);
            if (clientHandle != IntPtr.Zero)
                _ = WlanCloseHandle(clientHandle, IntPtr.Zero);
        }
    }

    private static void PerformActiveScanAndWait(IntPtr clientHandle, Guid interfaceGuid, int timeoutMs)
    {
        using var completed = new ManualResetEventSlim(false);
        WlanNotificationCallback callback = (ref WlanNotificationDataNative data, IntPtr _) =>
        {
            if (data.NotificationSource == WlanNotificationSourceAcm
                && data.InterfaceGuid == interfaceGuid
                && (data.NotificationCode == WlanNotificationAcmScanComplete || data.NotificationCode == WlanNotificationAcmScanFail))
            {
                completed.Set();
            }
        };

        uint regCode = WlanRegisterNotification(
            clientHandle,
            WlanNotificationSourceAcm,
            true,
            callback,
            IntPtr.Zero,
            IntPtr.Zero,
            out _);

        try
        {
            uint scanCode = WlanScan(clientHandle, ref interfaceGuid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (scanCode == ErrorSuccess && timeoutMs > 0)
            {
                if (regCode == ErrorSuccess)
                    completed.Wait(timeoutMs);
                else
                    Thread.Sleep(Math.Min(timeoutMs, 2500));
            }
        }
        finally
        {
            if (regCode == ErrorSuccess)
            {
                _ = WlanRegisterNotification(
                    clientHandle,
                    WlanNotificationSourceNone,
                    true,
                    null,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    out _);
            }
            GC.KeepAlive(callback);
        }
    }

    private static void QueryCurrentConnection(
        IntPtr clientHandle,
        Guid interfaceGuid,
        WifiInterfaceInfo iface,
        WifiScanResult scanResult)
    {
        IntPtr dataPtr = IntPtr.Zero;
        try
        {
            uint code = WlanQueryInterface(
                clientHandle,
                ref interfaceGuid,
                WlanIntfOpcodeCurrentConnection,
                IntPtr.Zero,
                out uint dataSize,
                out dataPtr,
                IntPtr.Zero);

            if (code == ErrorAccessDenied)
            {
                scanResult.LocationPermissionDenied = true;
                return;
            }

            if (code == ErrorSuccess && dataPtr != IntPtr.Zero && dataSize >= Marshal.SizeOf<WlanConnectionAttributesNative>())
            {
                var attrs = Marshal.PtrToStructure<WlanConnectionAttributesNative>(dataPtr);
                iface.ProfileName = attrs.strProfileName.Trim();
                iface.ConnectedSsid = DecodeSsid(attrs.wlanAssociationAttributes.dot11Ssid);
                iface.ConnectedBssid = FormatMac(attrs.wlanAssociationAttributes.dot11Bssid);
                iface.SignalQuality = (int)attrs.wlanAssociationAttributes.wlanSignalQuality;
                iface.RxRateMbps = Math.Round(attrs.wlanAssociationAttributes.ulRxRate / 1000.0, 1);
                iface.TxRateMbps = Math.Round(attrs.wlanAssociationAttributes.ulTxRate / 1000.0, 1);
                iface.PhyType = FormatPhyType(attrs.wlanAssociationAttributes.dot11PhyType);
            }
        }
        finally
        {
            if (dataPtr != IntPtr.Zero)
                WlanFreeMemory(dataPtr);
        }

        IntPtr chPtr = IntPtr.Zero;
        try
        {
            uint chCode = WlanQueryInterface(
                clientHandle,
                ref interfaceGuid,
                WlanIntfOpcodeChannelNumber,
                IntPtr.Zero,
                out uint chSize,
                out chPtr,
                IntPtr.Zero);

            if (chCode == ErrorSuccess && chPtr != IntPtr.Zero && chSize >= 4)
            {
                iface.Channel = Marshal.ReadInt32(chPtr);
                iface.Band = IeParser.ChannelToBand(iface.Channel, 0);
            }
        }
        finally
        {
            if (chPtr != IntPtr.Zero)
                WlanFreeMemory(chPtr);
        }
    }

    private static void ReadBssList(
        IntPtr clientHandle,
        Guid interfaceGuid,
        string connectedBssid,
        Dictionary<string, WifiNetworkInfo> target,
        WifiScanResult scanResult)
    {
        IntPtr bssListPtr = IntPtr.Zero;
        try
        {
            uint code = WlanGetNetworkBssList(
                clientHandle,
                ref interfaceGuid,
                IntPtr.Zero,
                3, // dot11_BSS_type_any
                false,
                IntPtr.Zero,
                out bssListPtr);

            if (code == ErrorAccessDenied)
            {
                scanResult.LocationPermissionDenied = true;
                scanResult.ErrorMessage ??=
                    "Windows 11 заблокировала список соседних Wi-Fi. Включи «Службы определения местоположения» и доступ для классических приложений.";
                return;
            }

            if (code != ErrorSuccess || bssListPtr == IntPtr.Zero)
                return;

            int count = Marshal.ReadInt32(bssListPtr, 4);
            int entrySize = Marshal.SizeOf<WlanBssEntryNative>();
            IntPtr firstEntryPtr = IntPtr.Add(bssListPtr, 8);

            for (int i = 0; i < count; i++)
            {
                IntPtr currentEntryPtr = IntPtr.Add(firstEntryPtr, i * entrySize);
                var entry = Marshal.PtrToStructure<WlanBssEntryNative>(currentEntryPtr);

                string bssid = FormatMac(entry.dot11Bssid);
                string ssid = DecodeSsid(entry.dot11Ssid);
                int freqMhz = (int)(entry.ulChCenterFrequency / 1000);
                int baseChannel = IeParser.FrequencyToChannel(freqMhz);
                WifiBand band = IeParser.ChannelToBand(baseChannel, freqMhz);
                var (vendor, isIoT) = OuiDatabase.Lookup(bssid);

                var info = new WifiNetworkInfo
                {
                    Ssid = ssid,
                    IsHidden = string.IsNullOrEmpty(ssid),
                    Bssid = bssid,
                    Vendor = vendor,
                    IsKnownIoTVendor = isIoT,
                    RssiDbm = entry.lRssi,
                    SignalQuality = (int)entry.uLinkQuality,
                    FrequencyMhz = freqMhz,
                    Band = band,
                    Channel = baseChannel,
                    PhyType = FormatPhyType(entry.dot11BssPhyType),
                    BssType = entry.dot11BssType == 2 ? "Ad-Hoc" : "Infrastructure",
                    IsConnected = !string.IsNullOrEmpty(connectedBssid)
                        && string.Equals(connectedBssid, bssid, StringComparison.OrdinalIgnoreCase)
                };

                if (entry.ulIeSize > 0 && entry.ulIeSize < 65536)
                {
                    byte[] ieBuffer = new byte[entry.ulIeSize];
                    Marshal.Copy(IntPtr.Add(currentEntryPtr, (int)entry.ulIeOffset), ieBuffer, 0, (int)entry.ulIeSize);
                    var parsed = IeParser.Parse(ieBuffer);
                    IeParser.ApplyToNetwork(info, parsed, entry.usCapabilityInformation, baseChannel, band);

                    if (info.Vendor == "Неизвестно" && !string.IsNullOrWhiteSpace(parsed.WpsManufacturer))
                        info.Vendor = parsed.WpsManufacturer;
                }
                else
                {
                    IeParser.ApplyToNetwork(info, new ParsedIeData(), entry.usCapabilityInformation, baseChannel, band);
                }

                // Дедупликация по BSSID (оставляем более сильный/актуальный скан)
                if (!target.TryGetValue(bssid, out var existing) || info.RssiDbm > existing.RssiDbm || info.IsConnected)
                {
                    target[bssid] = info;
                }
            }
        }
        finally
        {
            if (bssListPtr != IntPtr.Zero)
                WlanFreeMemory(bssListPtr);
        }
    }

    private static string DecodeSsid(Dot11Ssid ssid)
    {
        if (ssid.uSSIDLength == 0 || ssid.ucSSID == null)
            return string.Empty;

        int len = (int)Math.Min(ssid.uSSIDLength, (uint)ssid.ucSSID.Length);
        bool allZero = true;
        for (int i = 0; i < len; i++)
        {
            if (ssid.ucSSID[i] != 0)
            {
                allZero = false;
                break;
            }
        }

        return allZero ? string.Empty : Encoding.UTF8.GetString(ssid.ucSSID, 0, len).TrimEnd('\0');
    }

    private static string FormatMac(byte[]? mac)
    {
        if (mac == null || mac.Length < 6)
            return string.Empty;
        return $"{mac[0]:X2}:{mac[1]:X2}:{mac[2]:X2}:{mac[3]:X2}:{mac[4]:X2}:{mac[5]:X2}";
    }

    private static string FormatInterfaceState(int state) => state switch
    {
        0 => "Не готов",
        1 => "Подключён",
        2 => "Ad-Hoc сеть создана",
        3 => "Отключение...",
        4 => "Отключён",
        5 => "Подключение...",
        6 => "Обнаружение...",
        7 => "Аутентификация...",
        _ => $"Состояние {state}"
    };

    private static string FormatPhyType(uint phyType) => phyType switch
    {
        1 => "802.11 FHSS",
        2 => "802.11b",
        3 => "802.11 IR",
        4 => "802.11a",
        5 => "802.11b",
        6 => "802.11g",
        7 => "802.11n",
        8 => "802.11ac",
        9 => "802.11ad",
        10 => "802.11ax",
        11 => "802.11be",
        _ => "802.11"
    };

    #region P/Invoke wlanapi.dll

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(
        uint dwClientVersion,
        IntPtr pReserved,
        out uint pdwNegotiatedVersion,
        out IntPtr phClientHandle);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr hClientHandle, IntPtr pReserved);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr pMemory);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(
        IntPtr hClientHandle,
        IntPtr pReserved,
        out IntPtr ppInterfaceList);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void WlanNotificationCallback(ref WlanNotificationDataNative data, IntPtr context);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanRegisterNotification(
        IntPtr hClientHandle,
        uint dwNotifSource,
        [MarshalAs(UnmanagedType.Bool)] bool bIgnoreDuplicate,
        WlanNotificationCallback? funcCallback,
        IntPtr pCallbackContext,
        IntPtr pReserved,
        out uint pdwPrevNotifSource);

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanNotificationDataNative
    {
        public uint NotificationSource;
        public uint NotificationCode;
        public Guid InterfaceGuid;
        public uint dwDataSize;
        public IntPtr pData;
    }

    [DllImport("wlanapi.dll")]
    private static extern uint WlanScan(
        IntPtr hClientHandle,
        ref Guid pInterfaceGuid,
        IntPtr pDot11Ssid,
        IntPtr pIeData,
        IntPtr pReserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanQueryInterface(
        IntPtr hClientHandle,
        ref Guid pInterfaceGuid,
        int opCode,
        IntPtr pReserved,
        out uint pdwDataSize,
        out IntPtr ppData,
        IntPtr pWlanOpcodeValueType);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanGetNetworkBssList(
        IntPtr hClientHandle,
        ref Guid pInterfaceGuid,
        IntPtr pDot11Ssid,
        int dot11BssType,
        [MarshalAs(UnmanagedType.Bool)] bool bSecurityEnabled,
        IntPtr pReserved,
        out IntPtr ppWlanBssList);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WlanInterfaceInfoNative
    {
        public Guid InterfaceGuid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strInterfaceDescription;
        public int isState;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Dot11Ssid
    {
        public uint uSSIDLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] ucSSID;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanRateSetNative
    {
        public uint uRateSetLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 126)]
        public ushort[] usRateSet;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanBssEntryNative
    {
        public Dot11Ssid dot11Ssid;
        public uint uPhyId;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
        public byte[] dot11Bssid;
        public int dot11BssType;
        public uint dot11BssPhyType;
        public int lRssi;
        public uint uLinkQuality;
        public byte bInRegDomain; // BOOLEAN = 1 байт в wlanapi.h
        public ushort usBeaconPeriod;
        public ulong ullTimestamp;
        public ulong ullHostTimestamp;
        public ushort usCapabilityInformation;
        public uint ulChCenterFrequency;
        public WlanRateSetNative wlanRateSet;
        public uint ulIeOffset;
        public uint ulIeSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanAssociationAttributesNative
    {
        public Dot11Ssid dot11Ssid;
        public int dot11BssType;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
        public byte[] dot11Bssid;
        public uint dot11PhyType;
        public uint uDot11PhyIndex;
        public uint wlanSignalQuality;
        public uint ulRxRate;
        public uint ulTxRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WlanSecurityAttributesNative
    {
        public int bSecurityEnabled;
        public int bOneXEnabled;
        public uint dot11AuthAlgorithm;
        public uint dot11CipherAlgorithm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WlanConnectionAttributesNative
    {
        public int isState;
        public int wlanConnectionMode;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strProfileName;
        public WlanAssociationAttributesNative wlanAssociationAttributes;
        public WlanSecurityAttributesNative wlanSecurityAttributes;
    }

    #endregion
}
