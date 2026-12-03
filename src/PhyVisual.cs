// Summary data for the graphical overview at the top of the PHY details view.

using System;
using System.Collections.Generic;
using System.Linq;

namespace WifiBssidConnector
{
    internal enum FeatureState { Yes, Partial, No, Warn }

    internal class PhyFeature
    {
        public string Group, Name, Detail, Help;
        public FeatureState State;
    }

    internal class PhyVisual
    {
        public BssInfo Bss;
        public double ApMax, Client2, Client1, Expected2, LiveRx, LiveTx;
        public bool Live;
        public int Nss, MaxNss = 8;
        public string Family = "";            // HT / VHT / HE / EHT / legacy
        public int ApModIndex;                // index into Ladder of the AP's best modulation
        public int SignalModIndex = -1;       // best modulation the current signal can sustain
        public int SignalMcs = -1;
        public string ExpectedNote = "";
        public readonly List<PhyFeature> Features = new List<PhyFeature>();

        public static readonly string[] Ladder = { "BPSK", "QPSK", "16-QAM", "64-QAM", "256-QAM", "1024-QAM", "4096-QAM" };
        public static readonly int[] LadderBits = { 1, 2, 4, 6, 8, 10, 12 };
        public static readonly string[] LadderGen = { "", "", "", "Wi-Fi 4", "Wi-Fi 5", "Wi-Fi 6", "Wi-Fi 7" };

    }

    internal static class PhyVisualBuilder
    {
        public static PhyVisual Build(BssInfo b, PhyReport r, ConnectionInfo live, double apMax, double cli2, double cli1, int nssAp, string modAp)
        {
            var v = new PhyVisual { Bss = b, ApMax = apMax, Client2 = cli2, Client1 = cli1, Nss = Math.Max(1, nssAp) };
            v.Family = b.HasEht ? "EHT" : b.HasHe ? "HE" : b.HasVht ? "VHT" : b.HasHt ? "HT" : "legacy";
            v.ApModIndex = Math.Max(0, Array.IndexOf(PhyVisual.Ladder, modAp));
            if (modAp == "DSSS/CCK") v.ApModIndex = 1;
            if (live != null)
            {
                v.Live = true;
                v.LiveRx = live.RxKbps / 1000.0;
                v.LiveTx = live.TxKbps / 1000.0;
            }

            // What the current signal level can carry (typical receiver sensitivity table, 2 streams)
            if (v.Family != "legacy")
            {
                int maxMcs = v.Family == "EHT" ? 13 : v.Family == "HE" ? 11 : v.Family == "VHT" ? 9 : 7;
                int capMod = v.ApModIndex;
                int width = Math.Min(b.WidthMHz, v.Family == "HT" ? 40 : v.Family == "EHT" ? 320 : 160);
                int penalty = width >= 320 ? 12 : width >= 160 ? 9 : width >= 80 ? 6 : width >= 40 ? 3 : 0;
                int best = -1;
                for (int m = 0; m <= maxMcs; m++)
                    if (b.Rssi >= Sens(m) + penalty && LadderOf(m) <= capMod) best = m;
                v.SignalMcs = best;
                if (best >= 0)
                {
                    v.SignalModIndex = LadderOf(best);
                    v.Expected2 = PhyDecoder.Rate(v.Family, width, best, Math.Min(2, v.Nss), 0.8);
                    v.ExpectedNote = "MCS " + best + " at " + b.Rssi + " dBm, " + width + " MHz";
                }
                else v.ExpectedNote = "signal too weak for " + width + " MHz";
            }

            // ---- feature checklist
            Func<string, bool> good = name => r.Sections.Any(s => s.Rows.Any(x => x.Name == name && x.Tone == Tone.Good));
            Func<string, PhyRow> row = name => r.Sections.SelectMany(s => s.Rows).FirstOrDefault(x => x.Name == name);

            Add(v, "Speed", "OFDMA", b.HasHe, "Wi-Fi 6+", "Splits the channel so many devices transmit at once. Cuts latency on busy networks.");
            Add(v, "Speed", "MU-MIMO", good("MU beamformer (MU-MIMO)") || good("MU beamformer (DL MU-MIMO)"), "",
                "Sends to several devices at the same moment using separate beams.");
            Add(v, "Speed", "Beamforming", good("SU beamformer"), "", "Focuses the signal toward your device for better range and speed.");
            Add(v, "Speed", "1024-QAM", good("1024-QAM (MCS 10-11)") || v.ApModIndex >= 5, "", "25% more data per symbol than 256-QAM. Needs a strong signal.");
            Add(v, "Speed", "4096-QAM", good("4096-QAM (MCS 12-13)"), "", "Wi-Fi 7: 20% more than 1024-QAM. Needs an excellent signal.");
            Add(v, "Speed", "160 MHz", b.WidthMHz >= 160 || good("160 MHz"), b.WidthMHz >= 160 ? "in use" : "",
                "Double-width channel: about twice the speed of 80 MHz.");
            Add(v, "Speed", "320 MHz", b.WidthMHz >= 320 || good("320 MHz in 6 GHz"), "", "Wi-Fi 7 super-wide channel, 6 GHz only.");
            Add(v, "Speed", "Multi-link", b.Mlo, "", "Wi-Fi 7 MLO: uses several bands at once for more speed and lower latency.");

            Add(v, "Efficiency", "Target wake time", good("TWT responder (target wake time)"), "", "Schedules wake-ups so phones and IoT devices save battery.");
            var colour = row("Op: BSS colour");
            Add(v, "Efficiency", "BSS colouring", colour != null && !colour.Value.Contains("disabled"), colour != null ? colour.Value : "",
                "Tags frames so devices can ignore busy neighbours on the same channel (spatial reuse).");
            Add(v, "Efficiency", "U-APSD", good("U-APSD (power save)"), "", "Power save for voice: phones sleep between packets.");
            Add(v, "Efficiency", "Short guard interval", r.Sections.Any(s => s.Rows.Any(x => x.Name.StartsWith("Short GI") && x.Tone == Tone.Good)) || b.HasHe, "",
                "Shorter pause between symbols: about 11% more speed.");

            bool open = b.Security == "Open";
            Add(v, "Security", "WPA3", b.HasSae || b.HasOwe || b.HasEnterprise192, b.HasSae ? "SAE" : b.HasOwe ? "OWE" : "",
                "Current Wi-Fi security. Resists password guessing and protects old traffic.");
            Add(v, "Security", "WPA2", b.HasPsk || (b.HasRsn && !b.HasSae), "", "Widely used AES security. Fine with a strong password.");
            Add(v, "Security", "Enterprise", b.HasEnterprise, "", "Per-user login (802.1X / RADIUS).");
            var pmf = row("PMF (802.11w)");
            var pf = new PhyFeature
            {
                Group = "Security", Name = "PMF", Help = "Protected management frames: blocks forged disconnect attacks.",
                Detail = pmf != null ? pmf.Value : "",
                State = pmf == null ? FeatureState.No : pmf.Value == "Required" ? FeatureState.Yes : pmf.Value == "Capable" ? FeatureState.Partial : FeatureState.No
            };
            v.Features.Add(pf);
            if (open) v.Features.Add(new PhyFeature { Group = "Security", Name = "No encryption", State = FeatureState.Warn, Help = "Anyone nearby can read the traffic." });
            if (b.HasWpa1) v.Features.Add(new PhyFeature { Group = "Security", Name = "WPA1/TKIP", State = FeatureState.Warn, Help = "Outdated security kept for very old devices. It weakens the network." });

            Add(v, "Roaming", "802.11k", b.Dot11k, "", "Gives devices a list of nearby APs so they roam smarter.");
            Add(v, "Roaming", "802.11v", b.Dot11v, "", "Lets the network suggest a better AP to your device.");
            Add(v, "Roaming", "802.11r", b.Dot11r, "", "Fast roaming: switching APs takes milliseconds.");
            Add(v, "Roaming", "WPS", b.Wps, "", "Push-button setup. Insecure; best switched off.");
            var wps = v.Features.Last();
            if (b.Wps) wps.State = FeatureState.Warn;
            return v;
        }

        // Typical receive level (dBm) a modern client needs per MCS at 20 MHz: noise floor ~-96 dBm plus the usual SNR for each MCS.
        // Wider channels need about 3 dB more per doubling.
        private static int Sens(int mcs) { return new[] { -91, -88, -85, -82, -79, -75, -73, -71, -67, -65, -62, -59, -56, -53 }[mcs]; }
        private static int LadderOf(int mcs) { return new[] { 0, 1, 1, 2, 2, 3, 3, 3, 4, 4, 5, 5, 6, 6 }[mcs]; }

        private static PhyFeature Add(PhyVisual v, string group, string name, bool yes, string detail, string help)
        {
            var f = new PhyFeature { Group = group, Name = name, State = yes ? FeatureState.Yes : FeatureState.No, Detail = detail, Help = help };
            v.Features.Add(f);
            return f;
        }
    }
}
