// Native Windows WLAN API (wlanapi.dll) wrapper.
// Written for C# 5 so it compiles with the csc.exe that ships with Windows (.NET Framework 4.x).

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Threading;

namespace WifiBssidConnector
{
    internal static class Native
    {
        public const uint WLAN_NOTIFICATION_SOURCE_ACM = 0x08;
        public const int ERROR_ACCESS_DENIED = 5;
        public const int ERROR_INVALID_STATE = 0x139F;

        // ACM notification codes
        public const uint ACM_SCAN_COMPLETE = 7;
        public const uint ACM_SCAN_FAIL = 8;
        public const uint ACM_CONNECTION_COMPLETE = 10;
        public const uint ACM_CONNECTION_ATTEMPT_FAIL = 11;

        // WLAN_INTF_OPCODE
        public const int OPCODE_INTERFACE_STATE = 6;
        public const int OPCODE_CURRENT_CONNECTION = 7;
        public const int OPCODE_CHANNEL_NUMBER = 8;
        public const int OPCODE_RSSI = 0x10000102;

        [StructLayout(LayoutKind.Sequential)]
        public struct WLAN_NOTIFICATION_DATA
        {
            public uint NotificationSource;
            public uint NotificationCode;
            public Guid InterfaceGuid;
            public uint dwDataSize;
            public IntPtr pData;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        public delegate void WlanNotificationCallback(ref WLAN_NOTIFICATION_DATA data, IntPtr context);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WLAN_CONNECTION_PARAMETERS
        {
            public int wlanConnectionMode;          // 0 = wlan_connection_mode_profile
            [MarshalAs(UnmanagedType.LPWStr)]
            public string strProfile;
            public IntPtr pDot11Ssid;
            public IntPtr pDesiredBssidList;        // DOT11_BSSID_LIST* -> pins the connection to these BSSIDs
            public int dot11BssType;                // 1 = infrastructure
            public uint dwFlags;
        }

        [DllImport("wlanapi.dll")]
        public static extern int WlanOpenHandle(uint dwClientVersion, IntPtr pReserved, out uint pdwNegotiatedVersion, out IntPtr phClientHandle);

        [DllImport("wlanapi.dll")]
        public static extern int WlanCloseHandle(IntPtr hClientHandle, IntPtr pReserved);

        [DllImport("wlanapi.dll")]
        public static extern void WlanFreeMemory(IntPtr pMemory);

        [DllImport("wlanapi.dll")]
        public static extern int WlanEnumInterfaces(IntPtr hClientHandle, IntPtr pReserved, out IntPtr ppInterfaceList);

        [DllImport("wlanapi.dll")]
        public static extern int WlanScan(IntPtr hClientHandle, ref Guid pInterfaceGuid, IntPtr pDot11Ssid, IntPtr pIeData, IntPtr pReserved);

        [DllImport("wlanapi.dll")]
        public static extern int WlanGetNetworkBssList(IntPtr hClientHandle, ref Guid pInterfaceGuid, IntPtr pDot11Ssid,
            int dot11BssType, bool bSecurityEnabled, IntPtr pReserved, out IntPtr ppWlanBssList);

        [DllImport("wlanapi.dll")]
        public static extern int WlanGetAvailableNetworkList(IntPtr hClientHandle, ref Guid pInterfaceGuid, uint dwFlags,
            IntPtr pReserved, out IntPtr ppAvailableNetworkList);

        [DllImport("wlanapi.dll")]
        public static extern int WlanConnect(IntPtr hClientHandle, ref Guid pInterfaceGuid, ref WLAN_CONNECTION_PARAMETERS pConnectionParameters, IntPtr pReserved);

        [DllImport("wlanapi.dll")]
        public static extern int WlanDisconnect(IntPtr hClientHandle, ref Guid pInterfaceGuid, IntPtr pReserved);

        [DllImport("wlanapi.dll")]
        public static extern int WlanQueryInterface(IntPtr hClientHandle, ref Guid pInterfaceGuid, int opCode, IntPtr pReserved,
            out int pdwDataSize, out IntPtr ppData, out int pWlanOpcodeValueType);

        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
        public static extern int WlanSetProfile(IntPtr hClientHandle, ref Guid pInterfaceGuid, uint dwFlags,
            [MarshalAs(UnmanagedType.LPWStr)] string strProfileXml, [MarshalAs(UnmanagedType.LPWStr)] string strAllUserProfileSecurity,
            bool bOverwrite, IntPtr pReserved, out uint pdwReasonCode);

        [DllImport("wlanapi.dll")]
        public static extern int WlanRegisterNotification(IntPtr hClientHandle, uint dwNotifSource, bool bIgnoreDuplicate,
            WlanNotificationCallback funcCallback, IntPtr pCallbackContext, IntPtr pReserved, out uint pdwPrevNotifSource);

        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
        public static extern int WlanReasonCodeToString(uint dwReasonCode, int dwBufferSize, StringBuilder pStringBuffer, IntPtr pReserved);

        public static void Check(int err, string what)
        {
            if (err != 0) throw new WlanException(err, what);
        }

        public static string ReasonText(uint reason)
        {
            if (reason == 0) return "success";
            var sb = new StringBuilder(1024);
            if (WlanReasonCodeToString(reason, sb.Capacity, sb, IntPtr.Zero) == 0) return sb.ToString();
            return "reason code " + reason;
        }

        public static string StateName(int s)
        {
            switch (s)
            {
                case 0: return "Not ready";
                case 1: return "Connected";
                case 2: return "Ad-hoc formed";
                case 3: return "Disconnecting";
                case 4: return "Disconnected";
                case 5: return "Associating";
                case 6: return "Discovering";
                case 7: return "Authenticating";
                default: return "State " + s;
            }
        }

        public static string PhyName(int p)
        {
            switch (p)
            {
                case 2: return "802.11 (DSSS)";
                case 4: return "802.11a";
                case 5: return "802.11b";
                case 6: return "802.11g";
                case 7: return "802.11n (Wi-Fi 4)";
                case 8: return "802.11ac (Wi-Fi 5)";
                case 9: return "802.11ad";
                case 10: return "802.11ax (Wi-Fi 6/6E)";
                case 11: return "802.11be (Wi-Fi 7)";
                default: return "PHY " + p;
            }
        }

        public static string AuthName(int a)
        {
            switch (a)
            {
                case 1: return "Open";
                case 2: return "Shared key (WEP)";
                case 3: return "WPA-Enterprise";
                case 4: return "WPA-Personal";
                case 5: return "WPA-None";
                case 6: return "WPA2-Enterprise";
                case 7: return "WPA2-Personal";
                case 8: return "WPA3-Enterprise 192-bit";
                case 9: return "WPA3-Personal (SAE)";
                case 10: return "OWE (Enhanced Open)";
                case 11: return "WPA3-Enterprise";
                default: return "Auth " + a;
            }
        }

        public static string CipherName(int c)
        {
            switch (c)
            {
                case 0: return "None";
                case 1: return "WEP-40";
                case 2: return "TKIP";
                case 4: return "CCMP (AES)";
                case 5: return "WEP-104";
                case 6: return "BIP";
                case 8: return "GCMP";
                case 9: return "GCMP-256";
                case 10: return "CCMP-256";
                case 0x100: return "WEP";
                default: return "Cipher " + c;
            }
        }
    }

    public class WlanException : Exception
    {
        public readonly int ErrorCode;
        public WlanException(int code, string what)
            : base(what + " failed: " + new Win32Exception(code).Message + " (error " + code + ")")
        {
            ErrorCode = code;
        }
    }

    public class WlanInterfaceInfo
    {
        public Guid Id;
        public string Description;
        public int State;
        public string Name;
        public string Mac;
    }

    public class AvailableNetwork
    {
        public string SsidKey;
        public string ProfileName;
        public bool SecurityEnabled;
        public int Auth;
        public int Cipher;
        public uint Flags;
    }

    public class ConnectionInfo
    {
        public int State;
        public string Profile;
        public string Ssid;
        public string Bssid;
        public int PhyType;
        public int SignalQuality;
        public uint RxKbps;
        public uint TxKbps;
        public bool SecurityEnabled;
        public bool OneX;
        public int Auth;
        public int Cipher;
    }

    public class ConnectOutcome
    {
        public bool NotificationReceived;
        public uint NotificationCode;
        public uint Reason;
        public string ReasonText;
    }

    /// <summary>One access point (BSSID) seen by the scan, with the information elements decoded.</summary>
    public class BssInfo
    {
        public string Ssid = "";
        public string SsidKey = "";
        public byte[] SsidBytes = new byte[0];
        public byte[] BssidBytes = new byte[6];
        public string Bssid = "";
        public int Rssi;
        public int LinkQuality;
        public int FreqMHz;
        public int Channel;
        public string Band = "";
        public int WidthMHz = 20;
        public int CenterFreqMHz;    // centre of the whole (bonded) channel, for the channel map
        public int CenterChannel;    // from VHT/HE/EHT operation elements, 0 = unknown
        public int HtSecondaryOffset; // 1 = secondary above, 3 = below
        public int PhyType;
        public string Standard = "";
        public int Streams;
        public string Security = "Open";
        public string Cipher = "";
        public string Pmf = "No";
        public int Stations = -1;
        public int ChannelUtil = -1;
        public bool Dot11k, Dot11v, Dot11r, Mlo, Wps;
        public string Country = "";
        public int BeaconTu;
        public ulong TsfUs;
        public string Chipset = "";
        public ushort Capability;
        public byte[] Ies = new byte[0];   // raw information elements from the beacon / probe response
        public bool HasHt, HasVht, HasHe, HasEht;
        public bool HasRsn, HasSae, HasPsk, HasEnterprise, HasEnterprise192, HasOwe, HasWpa1, Wpa1Psk;

        public string Amendments
        {
            get
            {
                var l = new List<string>();
                if (Dot11k) l.Add("k");
                if (Dot11v) l.Add("v");
                if (Dot11r) l.Add("r");
                return l.Count == 0 ? "-" : string.Join("/", l.ToArray());
            }
        }
    }

    public sealed class WlanClient : IDisposable
    {
        private IntPtr handle;
        private readonly Native.WlanNotificationCallback callback; // keep the delegate alive for native code
        private event Action<uint, Guid, IntPtr, uint> Notification;

        public WlanClient()
        {
            uint ver;
            Native.Check(Native.WlanOpenHandle(2, IntPtr.Zero, out ver, out handle), "WlanOpenHandle");
            callback = OnNotification;
            uint prev;
            Native.WlanRegisterNotification(handle, Native.WLAN_NOTIFICATION_SOURCE_ACM, true, callback, IntPtr.Zero, IntPtr.Zero, out prev);
        }

        private void OnNotification(ref Native.WLAN_NOTIFICATION_DATA d, IntPtr ctx)
        {
            var h = Notification;
            if (h != null)
            {
                try { h(d.NotificationCode, d.InterfaceGuid, d.pData, d.dwDataSize); }
                catch { /* never let exceptions cross into native code */ }
            }
        }

        public void Dispose()
        {
            if (handle != IntPtr.Zero)
            {
                Native.WlanCloseHandle(handle, IntPtr.Zero);
                handle = IntPtr.Zero;
            }
        }

        // ------------------------------------------------------------------ interfaces

        public List<WlanInterfaceInfo> GetInterfaces()
        {
            IntPtr list;
            Native.Check(Native.WlanEnumInterfaces(handle, IntPtr.Zero, out list), "WlanEnumInterfaces");
            var result = new List<WlanInterfaceInfo>();
            try
            {
                int count = Marshal.ReadInt32(list, 0);
                var nics = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < count; i++)
                {
                    IntPtr item = new IntPtr(list.ToInt64() + 8 + i * 532);
                    var bytes = new byte[16];
                    Marshal.Copy(item, bytes, 0, 16);
                    var info = new WlanInterfaceInfo();
                    info.Id = new Guid(bytes);
                    info.Description = Marshal.PtrToStringUni(new IntPtr(item.ToInt64() + 16));
                    info.State = Marshal.ReadInt32(item, 528);
                    var nic = nics.FirstOrDefault(n => string.Equals(n.Id, info.Id.ToString("B"), StringComparison.OrdinalIgnoreCase));
                    info.Name = nic != null ? nic.Name : info.Description;
                    info.Mac = nic != null ? FormatMac(nic.GetPhysicalAddress().GetAddressBytes()) : "";
                    result.Add(info);
                }
            }
            finally { Native.WlanFreeMemory(list); }
            return result;
        }

        public int GetInterfaceState(Guid g)
        {
            int v;
            return QueryInt(g, Native.OPCODE_INTERFACE_STATE, out v) ? v : -1;
        }

        private bool QueryInt(Guid g, int opcode, out int value)
        {
            value = 0;
            int size, type;
            IntPtr data;
            if (Native.WlanQueryInterface(handle, ref g, opcode, IntPtr.Zero, out size, out data, out type) != 0) return false;
            try { value = Marshal.ReadInt32(data); return true; }
            finally { Native.WlanFreeMemory(data); }
        }

        public int? GetChannel(Guid g)
        {
            int v;
            return QueryInt(g, Native.OPCODE_CHANNEL_NUMBER, out v) ? (int?)v : null;
        }

        public int? GetRssi(Guid g)
        {
            int v;
            return QueryInt(g, Native.OPCODE_RSSI, out v) ? (int?)v : null;
        }

        // ------------------------------------------------------------------ scanning

        /// <summary>Triggers a fresh scan and waits for it to finish. Returns false on timeout or scan failure.</summary>
        public bool Scan(Guid g, int timeoutMs)
        {
            using (var done = new ManualResetEvent(false))
            {
                bool ok = false;
                Action<uint, Guid, IntPtr, uint> h = (code, iface, data, size) =>
                {
                    if (iface != g) return;
                    if (code == Native.ACM_SCAN_COMPLETE || code == Native.ACM_SCAN_FAIL)
                    {
                        ok = code == Native.ACM_SCAN_COMPLETE;
                        try { done.Set(); } catch (ObjectDisposedException) { }
                    }
                };
                Notification += h;
                try
                {
                    Native.Check(Native.WlanScan(handle, ref g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero), "WlanScan");
                    return done.WaitOne(timeoutMs) && ok;
                }
                finally { Notification -= h; }
            }
        }

        public List<BssInfo> GetBssList(Guid g)
        {
            IntPtr list;
            // dot11_BSS_type_any = 3
            Native.Check(Native.WlanGetNetworkBssList(handle, ref g, IntPtr.Zero, 3, false, IntPtr.Zero, out list), "WlanGetNetworkBssList");
            var result = new List<BssInfo>();
            try
            {
                int count = Marshal.ReadInt32(list, 4);
                for (int i = 0; i < count; i++)
                {
                    IntPtr e = new IntPtr(list.ToInt64() + 8 + i * 360); // sizeof(WLAN_BSS_ENTRY) == 360
                    var b = new BssInfo();
                    int ssidLen = Math.Min(32, Marshal.ReadInt32(e, 0));
                    b.SsidBytes = new byte[ssidLen];
                    Marshal.Copy(new IntPtr(e.ToInt64() + 4), b.SsidBytes, 0, ssidLen);
                    b.Ssid = DecodeSsid(b.SsidBytes);
                    b.SsidKey = ToHex(b.SsidBytes);
                    Marshal.Copy(new IntPtr(e.ToInt64() + 40), b.BssidBytes, 0, 6);
                    b.Bssid = FormatMac(b.BssidBytes);
                    b.PhyType = Marshal.ReadInt32(e, 52);
                    b.Rssi = Marshal.ReadInt32(e, 56);
                    b.LinkQuality = Marshal.ReadInt32(e, 60);
                    b.BeaconTu = (ushort)Marshal.ReadInt16(e, 66);
                    b.TsfUs = (ulong)Marshal.ReadInt64(e, 72);
                    b.Capability = (ushort)Marshal.ReadInt16(e, 88);
                    b.FreqMHz = Marshal.ReadInt32(e, 92) / 1000;
                    int ieOffset = Marshal.ReadInt32(e, 352);
                    int ieSize = Marshal.ReadInt32(e, 356);
                    var ies = new byte[Math.Max(0, ieSize)];
                    if (ieSize > 0) Marshal.Copy(new IntPtr(e.ToInt64() + ieOffset), ies, 0, ieSize);

                    FillBandAndChannel(b);
                    b.Ies = ies;
                    IeParser.Parse(b, ies);
                    result.Add(b);
                }
            }
            finally { Native.WlanFreeMemory(list); }
            return result;
        }

        /// <summary>Available networks keyed by SSID hex; used to find saved profiles and default security.</summary>
        public Dictionary<string, AvailableNetwork> GetAvailableNetworks(Guid g)
        {
            IntPtr list;
            Native.Check(Native.WlanGetAvailableNetworkList(handle, ref g, 0, IntPtr.Zero, out list), "WlanGetAvailableNetworkList");
            var result = new Dictionary<string, AvailableNetwork>();
            try
            {
                int count = Marshal.ReadInt32(list, 0);
                for (int i = 0; i < count; i++)
                {
                    IntPtr e = new IntPtr(list.ToInt64() + 8 + i * 628); // sizeof(WLAN_AVAILABLE_NETWORK) == 628
                    var n = new AvailableNetwork();
                    n.ProfileName = Marshal.PtrToStringUni(e);
                    int len = Math.Min(32, Marshal.ReadInt32(e, 512));
                    var ssid = new byte[len];
                    Marshal.Copy(new IntPtr(e.ToInt64() + 516), ssid, 0, len);
                    n.SsidKey = ToHex(ssid);
                    n.SecurityEnabled = Marshal.ReadInt32(e, 608) != 0;
                    n.Auth = Marshal.ReadInt32(e, 612);
                    n.Cipher = Marshal.ReadInt32(e, 616);
                    n.Flags = (uint)Marshal.ReadInt32(e, 620);

                    AvailableNetwork existing;
                    if (!result.TryGetValue(n.SsidKey, out existing) || (string.IsNullOrEmpty(existing.ProfileName) && !string.IsNullOrEmpty(n.ProfileName)))
                        result[n.SsidKey] = n;
                }
            }
            finally { Native.WlanFreeMemory(list); }
            return result;
        }

        // ------------------------------------------------------------------ connection

        public ConnectionInfo QueryConnection(Guid g)
        {
            int size, type;
            IntPtr d;
            int err = Native.WlanQueryInterface(handle, ref g, Native.OPCODE_CURRENT_CONNECTION, IntPtr.Zero, out size, out d, out type);
            if (err != 0) return null; // not connected
            try
            {
                var c = new ConnectionInfo();
                c.State = Marshal.ReadInt32(d, 0);
                c.Profile = Marshal.PtrToStringUni(new IntPtr(d.ToInt64() + 8));
                int len = Math.Min(32, Marshal.ReadInt32(d, 520));
                var ssid = new byte[len];
                Marshal.Copy(new IntPtr(d.ToInt64() + 524), ssid, 0, len);
                c.Ssid = DecodeSsid(ssid);
                var bssid = new byte[6];
                Marshal.Copy(new IntPtr(d.ToInt64() + 560), bssid, 0, 6);
                c.Bssid = FormatMac(bssid);
                c.PhyType = Marshal.ReadInt32(d, 568);
                c.SignalQuality = Marshal.ReadInt32(d, 576);
                c.RxKbps = (uint)Marshal.ReadInt32(d, 580);
                c.TxKbps = (uint)Marshal.ReadInt32(d, 584);
                c.SecurityEnabled = Marshal.ReadInt32(d, 588) != 0;
                c.OneX = Marshal.ReadInt32(d, 592) != 0;
                c.Auth = Marshal.ReadInt32(d, 596);
                c.Cipher = Marshal.ReadInt32(d, 600);
                return c;
            }
            finally { Native.WlanFreeMemory(d); }
        }

        public void SetProfile(Guid g, string xml)
        {
            uint reason;
            int err = Native.WlanSetProfile(handle, ref g, 0, xml, null, true, IntPtr.Zero, out reason);
            if (err != 0)
                throw new InvalidOperationException("Windows rejected the Wi-Fi profile: " + new Win32Exception(err).Message +
                                                    (reason != 0 ? " (" + Native.ReasonText(reason) + ")" : ""));
        }

        public void Disconnect(Guid g)
        {
            Native.Check(Native.WlanDisconnect(handle, ref g, IntPtr.Zero), "WlanDisconnect");
        }

        /// <summary>
        /// Connects using the given profile but restricts Windows to the one BSSID (DOT11_BSSID_LIST in
        /// WLAN_CONNECTION_PARAMETERS.pDesiredBssidList). Blocks until Windows reports success/failure or timeout.
        /// </summary>
        /// <summary>Drops the current association (if any) and waits until the adapter reports "disconnected".</summary>
        public void DisconnectAndWait(Guid g, int timeoutMs)
        {
            int state = GetInterfaceState(g);
            if (state == 1 || state == 5 || state == 6 || state == 7)
            {
                Native.WlanDisconnect(handle, ref g, IntPtr.Zero);
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < timeoutMs && GetInterfaceState(g) != 4) Thread.Sleep(150);
            }
        }

        public ConnectOutcome ConnectToBssid(Guid g, string profile, byte[] ssid, byte[] bssid, int timeoutMs)
        {
            // Drop the current association first, otherwise Windows may treat a same-SSID request as "already connected".
            DisconnectAndWait(g, 5000);

            IntPtr pSsid = Marshal.AllocHGlobal(36);
            IntPtr pList = Marshal.AllocHGlobal(20);
            var outcome = new ConnectOutcome();
            try
            {
                // DOT11_SSID { ULONG uSSIDLength; UCHAR ucSSID[32]; }
                var ssidBuf = new byte[36];
                BitConverter.GetBytes(ssid.Length).CopyTo(ssidBuf, 0);
                Array.Copy(ssid, 0, ssidBuf, 4, Math.Min(32, ssid.Length));
                Marshal.Copy(ssidBuf, 0, pSsid, 36);

                // DOT11_BSSID_LIST { NDIS_OBJECT_HEADER {Type=0x80, Revision=1, Size=20}; uNumOfEntries=1; uTotalNumOfEntries=1; BSSIDs[1] }
                var listBuf = new byte[20];
                listBuf[0] = 0x80;
                listBuf[1] = 1;
                BitConverter.GetBytes((ushort)20).CopyTo(listBuf, 2);
                BitConverter.GetBytes(1).CopyTo(listBuf, 4);
                BitConverter.GetBytes(1).CopyTo(listBuf, 8);
                Array.Copy(bssid, 0, listBuf, 12, 6);
                Marshal.Copy(listBuf, 0, pList, 20);

                var p = new Native.WLAN_CONNECTION_PARAMETERS();
                p.wlanConnectionMode = 0;
                p.strProfile = profile;
                p.pDot11Ssid = pSsid;
                p.pDesiredBssidList = pList;
                p.dot11BssType = 1;
                p.dwFlags = 0;

                using (var done = new ManualResetEvent(false))
                {
                    Action<uint, Guid, IntPtr, uint> h = (code, iface, data, size) =>
                    {
                        if (iface != g) return;
                        if (code == Native.ACM_CONNECTION_COMPLETE || code == Native.ACM_CONNECTION_ATTEMPT_FAIL)
                        {
                            outcome.NotificationCode = code;
                            // WLAN_CONNECTION_NOTIFICATION_DATA.wlanReasonCode is at offset 560
                            if (data != IntPtr.Zero && size >= 564) outcome.Reason = (uint)Marshal.ReadInt32(data, 560);
                            try { done.Set(); } catch (ObjectDisposedException) { }
                        }
                    };
                    Notification += h;
                    try
                    {
                        Native.Check(Native.WlanConnect(handle, ref g, ref p, IntPtr.Zero), "WlanConnect");
                        outcome.NotificationReceived = done.WaitOne(timeoutMs);
                    }
                    finally { Notification -= h; }
                }
                outcome.ReasonText = Native.ReasonText(outcome.Reason);
            }
            finally
            {
                Marshal.FreeHGlobal(pSsid);
                Marshal.FreeHGlobal(pList);
            }
            return outcome;
        }

        // ------------------------------------------------------------------ helpers

        private static void FillBandAndChannel(BssInfo b)
        {
            int f = b.FreqMHz;
            if (f >= 2400 && f < 2500)
            {
                b.Band = "2.4 GHz";
                b.Channel = f == 2484 ? 14 : (f - 2407) / 5;
            }
            else if (f >= 4900 && f < 5925)
            {
                b.Band = "5 GHz";
                b.Channel = (f - 5000) / 5;
            }
            else if (f >= 5925 && f < 7200)
            {
                b.Band = "6 GHz";
                b.Channel = f == 5935 ? 2 : (f - 5950) / 5;
            }
            else
            {
                b.Band = f + " MHz";
            }
        }

        public static string FormatMac(byte[] b)
        {
            if (b == null || b.Length == 0) return "";
            return string.Join(":", b.Select(x => x.ToString("x2")).ToArray());
        }

        public static string ToHex(byte[] b)
        {
            return string.Concat(b.Select(x => x.ToString("X2")).ToArray());
        }

        public static string DecodeSsid(byte[] b)
        {
            if (b.Length == 0) return "";
            try { return new UTF8Encoding(false, true).GetString(b); }
            catch { return Encoding.Default.GetString(b); }
        }
    }

    /// <summary>Decodes 802.11 information elements from beacons/probe responses.</summary>
    internal static class IeParser
    {
        private static readonly Dictionary<string, string> ChipsetOuis = new Dictionary<string, string>
        {
            { "001018", "Broadcom" }, { "00904C", "Broadcom" }, { "00037F", "Qualcomm" }, { "8CFDF0", "Qualcomm" },
            { "000CE7", "MediaTek" }, { "000C43", "MediaTek" }, { "00E04C", "Realtek" }, { "0017F2", "Apple" },
            { "000B86", "Aruba" }, { "004096", "Cisco" }, { "001392", "Ruckus" }, { "00156D", "Ubiquiti" }
        };

        public static void Parse(BssInfo b, byte[] ie)
        {
            var chips = new List<string>();
            int i = 0;
            while (i + 2 <= ie.Length)
            {
                int id = ie[i], len = ie[i + 1], s = i + 2;
                if (s + len > ie.Length) break;
                switch (id)
                {
                    case 7: // Country
                        if (len >= 2 && ie[s] >= 0x41 && ie[s] <= 0x5A) b.Country = Encoding.ASCII.GetString(ie, s, 2);
                        break;
                    case 11: // BSS Load
                        if (len >= 5)
                        {
                            b.Stations = ie[s] | (ie[s + 1] << 8);
                            b.ChannelUtil = (int)Math.Round(ie[s + 2] * 100.0 / 255);
                        }
                        break;
                    case 45: // HT capabilities
                        b.HasHt = true;
                        if (len >= 7)
                            for (int k = 0; k < 4; k++)
                                if (ie[s + 3 + k] != 0) b.Streams = Math.Max(b.Streams, k + 1);
                        break;
                    case 61: // HT operation
                        if (len >= 2 && (ie[s + 1] & 0x04) != 0)
                        {
                            b.HtSecondaryOffset = ie[s + 1] & 0x03;
                            SetWidth(b, 40, 0);
                        }
                        break;
                    case 191: // VHT capabilities
                        b.HasVht = true;
                        if (len >= 6) b.Streams = Math.Max(b.Streams, StreamsFromMap(ie[s + 4] | (ie[s + 5] << 8)));
                        break;
                    case 192: // VHT operation
                        if (len >= 3) VhtWidth(b, ie[s], ie[s + 1], ie[s + 2]);
                        break;
                    case 48: // RSN
                        b.HasRsn = true;
                        ParseRsn(b, ie, s, len);
                        break;
                    case 54: // Mobility domain -> 802.11r
                        b.Dot11r = true;
                        break;
                    case 70: // RM enabled capabilities -> 802.11k
                        b.Dot11k = true;
                        break;
                    case 127: // Extended capabilities, bit 19 = BSS transition -> 802.11v
                        if (len >= 3 && (ie[s + 2] & 0x08) != 0) b.Dot11v = true;
                        break;
                    case 221: // Vendor specific
                        if (len >= 4)
                        {
                            string oui = ie[s].ToString("X2") + ie[s + 1].ToString("X2") + ie[s + 2].ToString("X2");
                            int type = ie[s + 3];
                            if (oui == "0050F2" && type == 1) { b.HasWpa1 = true; ParseWpa1(b, ie, s + 4, len - 4); }
                            else if (oui == "0050F2" && type == 4) b.Wps = true;
                            string chip;
                            if (ChipsetOuis.TryGetValue(oui, out chip) && !chips.Contains(chip)) chips.Add(chip);
                        }
                        break;
                    case 255: // Element ID extension
                        if (len >= 1)
                        {
                            int ext = ie[s];
                            if (ext == 35) // HE capabilities: ext(1) + MAC cap(6) + PHY cap(11) + Rx MCS <=80 (2)
                            {
                                b.HasHe = true;
                                if (len >= 20) b.Streams = Math.Max(b.Streams, StreamsFromMap(ie[s + 18] | (ie[s + 19] << 8)));
                            }
                            else if (ext == 36) ParseHeOperation(b, ie, s + 1, s + len);
                            else if (ext == 106) ParseEhtOperation(b, ie, s + 1, s + len);
                            else if (ext == 107) b.Mlo = true;
                            else if (ext == 108) b.HasEht = true;
                        }
                        break;
                }
                i = s + len;
            }

            b.Chipset = string.Join(", ", chips.ToArray());
            b.Security = SecurityLabel(b);
            b.Standard = StandardLabel(b);

            int center = b.FreqMHz;
            if (b.CenterChannel > 0 && b.WidthMHz >= 40)
            {
                int baseF = b.Band == "6 GHz" ? 5950 : b.Band == "5 GHz" ? 5000 : 2407;
                center = baseF + 5 * b.CenterChannel;
            }
            else if (b.WidthMHz == 40)
            {
                if (b.HtSecondaryOffset == 1) center = b.FreqMHz + 10;
                else if (b.HtSecondaryOffset == 3) center = b.FreqMHz - 10;
            }
            if (Math.Abs(center - b.FreqMHz) > b.WidthMHz / 2) center = b.FreqMHz; // inconsistent data -> fall back
            b.CenterFreqMHz = center;
        }

        private static void SetWidth(BssInfo b, int w)
        {
            SetWidth(b, w, 0);
        }

        private static void SetWidth(BssInfo b, int w, int centerChannel)
        {
            if (w > b.WidthMHz) { b.WidthMHz = w; b.CenterChannel = centerChannel; }
            else if (w == b.WidthMHz && b.CenterChannel == 0) b.CenterChannel = centerChannel;
        }

        private static int StreamsFromMap(int map)
        {
            int n = 0;
            for (int k = 0; k < 8; k++)
                if (((map >> (2 * k)) & 3) != 3) n = k + 1;
            return n;
        }

        private static void VhtWidth(BssInfo b, int width, int seg0, int seg1)
        {
            if (width == 1)
            {
                if (seg1 != 0 && Math.Abs(seg1 - seg0) == 8) SetWidth(b, 160, seg1);
                else SetWidth(b, 80, seg0);
            }
            else if (width >= 2) SetWidth(b, 160, seg0);
        }

        private static void ParseHeOperation(BssInfo b, byte[] ie, int p, int end)
        {
            if (end - p < 6) return;
            int prm = ie[p] | (ie[p + 1] << 8) | (ie[p + 2] << 16);
            bool vhtInfo = (prm & (1 << 14)) != 0;
            bool cohosted = (prm & (1 << 15)) != 0;
            bool sixGhz = (prm & (1 << 17)) != 0;
            int q = p + 3 + 1 + 2; // params, BSS color, basic HE-MCS
            if (vhtInfo)
            {
                if (q + 3 <= end) VhtWidth(b, ie[q], ie[q + 1], ie[q + 2]);
                q += 3;
            }
            if (cohosted) q += 1;
            if (sixGhz && q + 5 <= end)
            {
                int ctl = ie[q + 1] & 0x03;
                int c0 = ie[q + 2], c1 = ie[q + 3];
                SetWidth(b, ctl == 0 ? 20 : ctl == 1 ? 40 : ctl == 2 ? 80 : 160, (ctl == 3 && c1 != 0) ? c1 : c0);
            }
        }

        private static void ParseEhtOperation(BssInfo b, byte[] ie, int p, int end)
        {
            if (end - p < 1) return;
            bool infoPresent = (ie[p] & 0x01) != 0;
            int q = p + 1 + 4; // params, basic EHT-MCS/NSS set
            if (infoPresent && q + 3 <= end)
            {
                int w = ie[q] & 0x07;
                int c0 = ie[q + 1], c1 = ie[q + 2];
                SetWidth(b, w == 0 ? 20 : w == 1 ? 40 : w == 2 ? 80 : w == 3 ? 160 : 320, (w >= 3 && c1 != 0) ? c1 : c0);
            }
        }

        private static string CipherSuite(int t)
        {
            switch (t)
            {
                case 1: return "WEP-40";
                case 2: return "TKIP";
                case 4: return "CCMP";
                case 5: return "WEP-104";
                case 8: return "GCMP";
                case 9: return "GCMP-256";
                case 10: return "CCMP-256";
                default: return "suite " + t;
            }
        }

        private static void ParseRsn(BssInfo b, byte[] ie, int s, int len)
        {
            int p = s, end = s + len;
            if (end - p < 6) return;
            p += 6; // version + group cipher
            var ciphers = new List<string>();
            if (end - p >= 2)
            {
                int pc = ie[p] | (ie[p + 1] << 8);
                p += 2;
                for (int k = 0; k < pc && p + 4 <= end; k++, p += 4)
                {
                    string c = CipherSuite(ie[p + 3]);
                    if (!ciphers.Contains(c)) ciphers.Add(c);
                }
            }
            b.Cipher = string.Join("/", ciphers.ToArray());
            if (end - p >= 2)
            {
                int ac = ie[p] | (ie[p + 1] << 8);
                p += 2;
                for (int k = 0; k < ac && p + 4 <= end; k++, p += 4)
                {
                    if (!(ie[p] == 0x00 && ie[p + 1] == 0x0F && ie[p + 2] == 0xAC)) continue;
                    switch (ie[p + 3])
                    {
                        case 1: case 3: case 5: b.HasEnterprise = true; break;
                        case 2: case 4: case 6: b.HasPsk = true; break;
                        case 8: case 9: case 24: case 25: b.HasSae = true; break;
                        case 12: case 13: b.HasEnterprise192 = true; break;
                        case 18: b.HasOwe = true; break;
                    }
                    int t = ie[p + 3];
                    if (t == 3 || t == 4 || t == 9 || t == 13 || t == 25) b.Dot11r = true; // fast transition AKMs
                }
            }
            if (end - p >= 2)
            {
                int cap = ie[p] | (ie[p + 1] << 8);
                b.Pmf = (cap & 0x40) != 0 ? "Required" : (cap & 0x80) != 0 ? "Capable" : "No";
            }
        }

        private static void ParseWpa1(BssInfo b, byte[] ie, int s, int len)
        {
            int p = s, end = s + len;
            if (end - p < 6) return;
            p += 6;
            if (end - p < 2) return;
            int pc = ie[p] | (ie[p + 1] << 8);
            p += 2 + pc * 4;
            if (end - p < 2) return;
            int ac = ie[p] | (ie[p + 1] << 8);
            p += 2;
            for (int k = 0; k < ac && p + 4 <= end; k++, p += 4)
                if (ie[p + 3] == 2) b.Wpa1Psk = true;
        }

        private static string SecurityLabel(BssInfo b)
        {
            string label;
            if (b.HasRsn)
            {
                if (b.HasSae && b.HasPsk) label = "WPA2/WPA3-Personal";
                else if (b.HasSae) label = "WPA3-Personal";
                else if (b.HasPsk) label = "WPA2-Personal";
                else if (b.HasEnterprise192) label = "WPA3-Enterprise 192";
                else if (b.HasEnterprise) label = b.Pmf == "Required" ? "WPA3-Enterprise" : "WPA2-Enterprise";
                else if (b.HasOwe) label = "OWE (Enhanced Open)";
                else label = "WPA2";
                if (b.HasWpa1) label = "WPA/" + label;
                return label;
            }
            if (b.HasWpa1) return b.Wpa1Psk ? "WPA-Personal" : "WPA-Enterprise";
            if ((b.Capability & 0x10) != 0) return "WEP";
            return "Open";
        }

        private static string StandardLabel(BssInfo b)
        {
            if (b.HasEht) return "Wi-Fi 7 (be)";
            if (b.HasHe) return b.Band == "6 GHz" ? "Wi-Fi 6E (ax)" : "Wi-Fi 6 (ax)";
            if (b.HasVht) return "Wi-Fi 5 (ac)";
            if (b.HasHt) return "Wi-Fi 4 (n)";
            switch (b.PhyType)
            {
                case 4: return "802.11a";
                case 5: return "802.11b";
                case 6: return "802.11g";
                default: return "Legacy";
            }
        }
    }

    /// <summary>Builds Windows WLAN profile XML for networks that have no saved profile yet.</summary>
    internal static class ProfileBuilder
    {
        /// <summary>Returns {authentication, encryption} pairs to try, best first, or null if unsupported.</summary>
        public static List<string[]> AuthOptions(BssInfo b, out string error)
        {
            error = null;
            var l = new List<string[]>();
            if (b.HasEnterprise || b.HasEnterprise192)
            {
                error = "This is an Enterprise (802.1X) network. Connect to it once using Windows Wi-Fi settings so a profile is saved, then use this app to pin the BSSID.";
                return null;
            }
            if (b.HasSae) l.Add(new[] { "WPA3SAE", "AES" });
            if (b.HasPsk) l.Add(new[] { "WPA2PSK", "AES" });
            if (l.Count == 0 && b.Wpa1Psk) l.Add(new[] { "WPAPSK", "TKIP" });
            if (l.Count == 0 && b.Security == "Open") l.Add(new[] { "open", "none" });
            if (l.Count == 0)
            {
                error = "Security type '" + b.Security + "' can't be set up from this app. Connect once using Windows Wi-Fi settings, then use this app to pin the BSSID.";
                return null;
            }
            return l;
        }

        public static string Build(string name, byte[] ssid, string auth, string enc, string key)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\"?>\n");
            sb.Append("<WLANProfile xmlns=\"http://www.microsoft.com/networking/WLAN/profile/v1\">\n");
            sb.Append("  <name>").Append(SecurityElement.Escape(name)).Append("</name>\n");
            sb.Append("  <SSIDConfig><SSID><hex>").Append(WlanClient.ToHex(ssid)).Append("</hex>");
            sb.Append("<name>").Append(SecurityElement.Escape(name)).Append("</name></SSID></SSIDConfig>\n");
            sb.Append("  <connectionType>ESS</connectionType>\n");
            sb.Append("  <connectionMode>manual</connectionMode>\n");
            sb.Append("  <MSM><security>\n");
            sb.Append("    <authEncryption><authentication>").Append(auth).Append("</authentication>");
            sb.Append("<encryption>").Append(enc).Append("</encryption><useOneX>false</useOneX></authEncryption>\n");
            if (auth != "open")
            {
                bool hexKey = key.Length == 64 && key.All(Uri.IsHexDigit);
                sb.Append("    <sharedKey><keyType>").Append(hexKey ? "networkKey" : "passPhrase").Append("</keyType>");
                sb.Append("<protected>false</protected><keyMaterial>").Append(SecurityElement.Escape(key)).Append("</keyMaterial></sharedKey>\n");
            }
            sb.Append("  </security></MSM>\n");
            sb.Append("</WLANProfile>");
            return sb.ToString();
        }
    }
}
