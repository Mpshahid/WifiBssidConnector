// Every network adapter Windows knows about, including disabled ones (which the WLAN API and
// NetworkInterface don't list), and turning an adapter on or off.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace WifiBssidConnector
{
    internal class NetAdapterInfo
    {
        public Guid Id;
        public string Name = "", Description = "", Mac = "";
        public bool Wifi, Disabled, Virtual;
    }

    internal static class NetAdapters
    {
        private static readonly object gate = new object();
        private static List<NetAdapterInfo> last = new List<NetAdapterInfo>();
        private static DateTime lastAt = DateTime.MinValue;
        private static bool running;

        /// <summary>
        /// The adapters shown in Control Panel > Network Connections (so hidden helpers and old device entries are
        /// left out), with their state. Blocks for a CIM query and a shell lookup.
        /// </summary>
        public static List<NetAdapterInfo> List()
        {
            var list = new List<NetAdapterInfo>();
            try
            {
                var scope = new ManagementScope(@"root\StandardCimv2");
                var q = new ObjectQuery("SELECT Name, InterfaceDescription, InterfaceGuid, PermanentAddress, State, InterfaceAdminStatus, " +
                                        "InterfaceOperationalStatus, NdisPhysicalMedium, Virtual FROM MSFT_NetAdapter");
                using (var s = new ManagementObjectSearcher(scope, q))
                using (var res = s.Get())
                {
                    foreach (ManagementObject o in res)
                    {
                        using (o)
                        {
                            uint op = ToU(o["InterfaceOperationalStatus"]);
                            uint state = ToU(o["State"]);
                            // State 3 = disabled in Windows. Operational status 6 = not present (unplugged or an old
                            // device entry), which Windows also reports as admin-down, so it must not count as disabled.
                            bool disabled = state == 3;
                            if (op == 6 && !disabled) continue;
                            Guid g;
                            if (!Guid.TryParse(Convert.ToString(o["InterfaceGuid"]), out g)) continue;
                            string mac = Convert.ToString(o["PermanentAddress"]) ?? "";
                            if (mac.Length == 12)
                                mac = string.Join(":", new[] { 0, 2, 4, 6, 8, 10 }.Select(i => mac.Substring(i, 2))).ToLowerInvariant();
                            list.Add(new NetAdapterInfo
                            {
                                Id = g,
                                Name = Convert.ToString(o["Name"]) ?? "",
                                Description = Convert.ToString(o["InterfaceDescription"]) ?? "",
                                Mac = mac,
                                Wifi = ToU(o["NdisPhysicalMedium"]) == 9,
                                Virtual = o["Virtual"] is bool && (bool)o["Virtual"],
                                Disabled = disabled
                            });
                        }
                    }
                }
            }
            catch { }
            list = OnlyShownInNetworkConnections(list);
            lock (gate) { last = list; lastAt = DateTime.Now; }
            return list;
        }

        /// <summary>
        /// Keeps the adapters that the Network Connections folder lists. Matches each folder item by connection
        /// name first, then by device name (the folder can show a newer name than the adapter reports).
        /// If the folder can't be read, the list is returned unchanged.
        /// </summary>
        private static List<NetAdapterInfo> OnlyShownInNetworkConnections(List<NetAdapterInfo> all)
        {
            var items = NetworkConnectionsFolder();
            if (items == null || items.Count == 0) return all;
            var keep = new List<NetAdapterInfo>();
            var byDevice = new List<KeyValuePair<string, string>>();
            foreach (var it in items)
            {
                var m = all.FirstOrDefault(a => !keep.Contains(a) && string.Equals(a.Name, it.Key, StringComparison.OrdinalIgnoreCase));
                if (m != null) keep.Add(m);
                else byDevice.Add(it);
            }
            foreach (var it in byDevice)
            {
                if (it.Value.Length == 0) continue;
                var cands = all.Where(a => !keep.Contains(a) && string.Equals(a.Description, it.Value, StringComparison.OrdinalIgnoreCase)).ToList();
                if (cands.Count == 1) keep.Add(cands[0]);
            }
            return all.Where(a => keep.Contains(a)).ToList();
        }

        /// <summary>(name, device name) of every item in the Network Connections shell folder, or null on failure.</summary>
        private static List<KeyValuePair<string, string>> NetworkConnectionsFolder()
        {
            List<KeyValuePair<string, string>> result = null;
            var th = new Thread(() =>
            {
                try
                {
                    var t = Type.GetTypeFromProgID("Shell.Application");
                    if (t == null) return;
                    object shell = Activator.CreateInstance(t);
                    object folder = t.InvokeMember("NameSpace", BindingFlags.InvokeMethod, null, shell, new object[] { 0x31 });   // CSIDL_CONNECTIONS
                    if (folder == null) return;
                    var ft = folder.GetType();
                    object fitems = ft.InvokeMember("Items", BindingFlags.InvokeMethod, null, folder, null);
                    var it = fitems.GetType();
                    int n = (int)it.InvokeMember("Count", BindingFlags.GetProperty, null, fitems, null);
                    var r = new List<KeyValuePair<string, string>>();
                    for (int i = 0; i < n; i++)
                    {
                        object item = it.InvokeMember("Item", BindingFlags.InvokeMethod, null, fitems, new object[] { i });
                        if (item == null) continue;
                        string name = Convert.ToString(item.GetType().InvokeMember("Name", BindingFlags.GetProperty, null, item, null)) ?? "";
                        string dev = Convert.ToString(ft.InvokeMember("GetDetailsOf", BindingFlags.InvokeMethod, null, folder, new object[] { item, 2 })) ?? "";
                        r.Add(new KeyValuePair<string, string>(name, dev));
                    }
                    result = r;
                }
                catch { result = null; }
            });
            th.SetApartmentState(ApartmentState.STA);
            th.IsBackground = true;
            th.Start();
            if (!th.Join(8000)) return null;
            return result;
        }

        /// <summary>The last list, refreshed in the background when it is older than maxAgeSec.</summary>
        public static List<NetAdapterInfo> Cached(double maxAgeSec)
        {
            lock (gate)
            {
                if (!running && (DateTime.Now - lastAt).TotalSeconds > maxAgeSec)
                {
                    running = true;
                    Task.Run(() => { try { List(); } finally { lock (gate) running = false; } });
                }
                return last;
            }
        }

        public static void Invalidate() { lock (gate) lastAt = DateTime.MinValue; }

        private static uint ToU(object v)
        {
            try { return v == null ? 0 : Convert.ToUInt32(v); } catch { return 0; }
        }

        /// <summary>
        /// Turns an adapter on or off with netsh. Windows asks for administrator approval (UAC).
        /// Returns null on success, otherwise a message for the user.
        /// </summary>
        public static Task<string> SetEnabledAsync(string name, bool enable)
        {
            return Task.Run(() =>
            {
                try
                {
                    var psi = new ProcessStartInfo("netsh", "interface set interface name=\"" + name.Replace("\"", "") + "\" admin=" + (enable ? "enabled" : "disabled"))
                    {
                        UseShellExecute = true,
                        Verb = "runas",
                        WindowStyle = ProcessWindowStyle.Hidden
                    };
                    using (var p = Process.Start(psi))
                    {
                        if (p == null) return "Couldn't start netsh.";
                        if (!p.WaitForExit(30000)) return "Windows took too long to " + (enable ? "enable" : "disable") + " " + name + ".";
                        if (p.ExitCode != 0) return "Windows couldn't " + (enable ? "enable" : "disable") + " " + name + " (netsh exit code " + p.ExitCode + ").";
                    }
                    Invalidate();
                    return (string)null;
                }
                catch (Win32Exception ex)
                {
                    if (ex.NativeErrorCode == 1223) return "Cancelled. Windows needs administrator approval to " + (enable ? "enable" : "disable") + " an adapter.";
                    return ex.Message;
                }
                catch (Exception ex) { return ex.Message; }
            });
        }
    }
}
