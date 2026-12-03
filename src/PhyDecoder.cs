// Full decode of the 802.11 information elements an access point advertises in its beacon / probe response:
// HT (Wi-Fi 4), VHT (Wi-Fi 5), HE (Wi-Fi 6/6E), EHT (Wi-Fi 7), rates, multi-link, power, security, QoS and raw data.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;

namespace WifiBssidConnector
{
    internal enum Tone { Normal, Good, Muted, Bad, Warn, Accent }

    internal class PhyRow
    {
        public string Name, Value;
        public Tone Tone;
    }

    internal class PhySection
    {
        public string Title;
        public string Badge = "";
        public Tone BadgeTone = Tone.Muted;
        public bool Supported = true;
        public readonly List<PhyRow> Rows = new List<PhyRow>();

        public PhySection(string title) { Title = title; }

        public PhySection Add(string name, string value, Tone tone = Tone.Normal)
        {
            Rows.Add(new PhyRow { Name = name, Value = value, Tone = tone });
            return this;
        }

        public PhySection Flag(string name, bool yes)
        {
            return Add(name, yes ? "Yes" : "No", yes ? Tone.Good : Tone.Muted);
        }
    }

    internal class HeroItem
    {
        public string Label, Value, Sub;
        public Color Color;
    }

    internal class PhyReport
    {
        public BssInfo Bss;
        public PhyVisual Visual;
        public readonly List<HeroItem> Hero = new List<HeroItem>();
        public readonly List<PhySection> Sections = new List<PhySection>();

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("PHY DETAILS  -  " + (Bss.Ssid.Length > 0 ? Bss.Ssid : "<hidden>") + "  /  " + Bss.Bssid);
            sb.AppendLine(new string('=', 64));
            foreach (var h in Hero) sb.AppendLine(string.Format("{0,-28}: {1}  {2}", h.Label, h.Value, h.Sub));
            foreach (var s in Sections)
            {
                sb.AppendLine();
                sb.AppendLine("== " + s.Title + (s.Badge.Length > 0 ? "  (" + s.Badge + ")" : "") + " ==");
                foreach (var r in s.Rows) sb.AppendLine(string.Format("{0,-34}: {1}", r.Name, r.Value));
            }
            return sb.ToString();
        }
    }

    internal static class PhyDecoder
    {
        private class Ie
        {
            public int Id;
            public int Ext = -1;
            public int Off;   // start of body (after the extension id for extension elements)
            public int Len;   // body length
        }

        private static readonly string[][] Mcs =
        {
            new[] { "BPSK", "1/2" }, new[] { "QPSK", "1/2" }, new[] { "QPSK", "3/4" }, new[] { "16-QAM", "1/2" },
            new[] { "16-QAM", "3/4" }, new[] { "64-QAM", "2/3" }, new[] { "64-QAM", "3/4" }, new[] { "64-QAM", "5/6" },
            new[] { "256-QAM", "3/4" }, new[] { "256-QAM", "5/6" }, new[] { "1024-QAM", "3/4" }, new[] { "1024-QAM", "5/6" },
            new[] { "4096-QAM", "3/4" }, new[] { "4096-QAM", "5/6" }
        };
        private static readonly int[] McsBits = { 1, 2, 2, 4, 4, 6, 6, 6, 8, 8, 10, 10, 12, 12 };
        private static readonly double[] McsRate = { 0.5, 0.5, 0.75, 0.5, 0.75, 2.0 / 3, 0.75, 5.0 / 6, 0.75, 5.0 / 6, 0.75, 5.0 / 6, 0.75, 5.0 / 6 };

        // ------------------------------------------------------------------ public entry

        public static PhyReport Decode(BssInfo b, ConnectionInfo live)
        {
            var ie = b.Ies ?? new byte[0];
            var list = Split(ie);
            var r = new PhyReport { Bss = b };

            var ht = Find(list, 45);
            var htOp = Find(list, 61);
            var vht = Find(list, 191);
            var vhtOp = Find(list, 192);
            var he = FindExt(list, 35);
            var heOp = FindExt(list, 36);
            var eht = FindExt(list, 108);
            var ehtOp = FindExt(list, 106);

            // Max data rates
            int nssAp;
            string modAp;
            double apMax = MaxRate(b, ie, ht, vht, he, eht, 8, out nssAp, out modAp);
            int nss2;
            string mod2;
            double cli2 = MaxRate(b, ie, ht, vht, he, eht, 2, out nss2, out mod2);

            r.Hero.Add(new HeroItem { Label = "Standard", Value = b.Standard, Sub = b.Band + "  ·  ch " + b.Channel, Color = Theme.Accent });
            r.Hero.Add(new HeroItem { Label = "Max PHY rate (AP)", Value = FormatRate(apMax), Sub = nssAp + " stream(s) · " + b.WidthMHz + " MHz", Color = Theme.Purple });
            r.Hero.Add(new HeroItem { Label = "Max for a 2x2 client", Value = FormatRate(cli2), Sub = "typical laptop / phone", Color = Theme.Good });
            r.Hero.Add(new HeroItem { Label = "Channel width", Value = b.WidthMHz + " MHz", Sub = "centre " + (b.CenterFreqMHz > 0 ? b.CenterFreqMHz : b.FreqMHz) + " MHz", Color = Theme.Accent });
            r.Hero.Add(new HeroItem { Label = "Top modulation", Value = modAp, Sub = "highest MCS advertised", Color = Theme.Warn });
            r.Hero.Add(new HeroItem { Label = "Signal", Value = b.Rssi + " dBm", Sub = Theme.SignalWord(b.Rssi) + " · " + b.LinkQuality + "%", Color = Theme.SignalColor(b.Rssi) });

            if (live != null) r.Sections.Add(LiveSection(b, live));
            r.Sections.Add(Overview(b, ie, list));
            r.Sections.Add(Legacy(b, ie, list));
            r.Sections.Add(HtSection(ie, ht, htOp));
            r.Sections.Add(VhtSection(ie, vht, vhtOp));
            r.Sections.Add(HeSection(b, ie, he, heOp));
            r.Sections.Add(EhtSection(ie, eht, ehtOp, he));
            var ml = MultiLinkSection(ie, list);
            if (ml != null) r.Sections.Add(ml);
            var rnr = NeighborSection(ie, list);
            if (rnr != null) r.Sections.Add(rnr);
            r.Sections.Add(PowerSection(b, ie, list));
            r.Sections.Add(SecuritySection(b, ie, list));
            var wmm = WmmSection(ie, list);
            if (wmm != null) r.Sections.Add(wmm);
            r.Sections.Add(ManagementSection(b, ie, list));
            r.Sections.Add(DeviceSection(b, ie, list));
            r.Sections.Add(RawSection(ie, list));
            int nss1;
            string mod1;
            double cli1 = MaxRate(b, ie, ht, vht, he, eht, 1, out nss1, out mod1);
            r.Visual = PhyVisualBuilder.Build(b, r, live, apMax, cli2, cli1, nssAp, modAp);
            return r;
        }

        public static string FormatRate(double mbps)
        {
            if (mbps <= 0) return "-";
            if (mbps >= 1000) return (mbps / 1000).ToString("0.00") + " Gbps";
            return mbps.ToString(mbps < 100 ? "0.#" : "0") + " Mbps";
        }

        // ------------------------------------------------------------------ element helpers

        private static List<Ie> Split(byte[] ie)
        {
            var l = new List<Ie>();
            int i = 0;
            while (i + 2 <= ie.Length)
            {
                int id = ie[i], len = ie[i + 1], s = i + 2;
                if (s + len > ie.Length) break;
                var e = new Ie { Id = id, Off = s, Len = len };
                if (id == 255 && len >= 1) { e.Ext = ie[s]; e.Off = s + 1; e.Len = len - 1; }
                l.Add(e);
                i = s + len;
            }
            return l;
        }

        private static Ie Find(List<Ie> l, int id) { return l.FirstOrDefault(e => e.Id == id && e.Ext < 0); }
        private static Ie FindExt(List<Ie> l, int ext) { return l.FirstOrDefault(e => e.Id == 255 && e.Ext == ext); }

        private static IEnumerable<Ie> Vendor(List<Ie> l, byte[] ie, int o0, int o1, int o2, int type)
        {
            return l.Where(e => e.Id == 221 && e.Len >= 4 && ie[e.Off] == o0 && ie[e.Off + 1] == o1 && ie[e.Off + 2] == o2 && (type < 0 || ie[e.Off + 3] == type));
        }

        private static bool Bit(byte[] a, int off, int bit)
        {
            return ((a[off + bit / 8] >> (bit % 8)) & 1) != 0;
        }

        private static int Bits(byte[] a, int off, int start, int count)
        {
            int v = 0;
            for (int i = 0; i < count; i++) if (Bit(a, off, start + i)) v |= 1 << i;
            return v;
        }

        private static int U16(byte[] a, int off) { return a[off] | (a[off + 1] << 8); }

        private static string Hex(byte[] a, int off, int len)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < len; i++) { if (i > 0) sb.Append(' '); sb.Append(a[off + i].ToString("x2")); }
            return sb.ToString();
        }

        private static string Mac(byte[] a, int off)
        {
            return string.Join(":", Enumerable.Range(0, 6).Select(i => a[off + i].ToString("x2")).ToArray());
        }

        private static string McsText(int mcs)
        {
            return "MCS " + mcs + " (" + Mcs[mcs][0] + " " + Mcs[mcs][1] + ")";
        }

        private static string Width(int code, string[] names) { return code < names.Length ? names[code] : "code " + code; }

        // ------------------------------------------------------------------ rates

        /// <summary>Data rate in Mbps. family: "HT"/"VHT" (OFDM 3.2 us symbols) or "HE"/"EHT" (12.8 us symbols).</summary>
        public static double Rate(string family, int width, int mcs, int nss, double giUs)
        {
            bool newGen = family == "HE" || family == "EHT";
            int nsd;
            if (!newGen) nsd = width <= 20 ? 52 : width == 40 ? 108 : width == 80 ? 234 : 468;
            else nsd = width <= 20 ? 234 : width == 40 ? 468 : width == 80 ? 980 : width == 160 ? 1960 : 3920;
            double tsym = (newGen ? 12.8 : 3.2) + giUs;
            return nss * nsd * McsBits[mcs] * McsRate[mcs] / tsym;
        }

        private static int MaxMcsFromVhtCode(int code) { return code == 0 ? 7 : code == 1 ? 8 : code == 2 ? 9 : -1; }
        private static int MaxMcsFromHeCode(int code) { return code == 0 ? 7 : code == 1 ? 9 : code == 2 ? 11 : -1; }

        private static double MaxRate(BssInfo b, byte[] ie, Ie ht, Ie vht, Ie he, Ie eht, int nssCap, out int nssUsed, out string topMod)
        {
            nssUsed = 1;
            topMod = "-";
            int w = b.WidthMHz;
            double best = 0;

            if (eht != null && he != null && he.Len >= 17 && eht.Len >= 11)
            {
                var blocks = EhtMcsBlocks(ie, he, eht);
                int wantKey = w >= 320 ? 320 : w >= 160 ? 160 : 80;
                var blk = blocks.Where(x => x.Key <= wantKey).OrderByDescending(x => x.Key).FirstOrDefault();
                if (blk.Value != null)
                {
                    int rateWidth = blk.Key == 80 ? Math.Min(w, 80) : blk.Key;
                    int[] maxNss = blk.Value; // nss for MCS 0-9, 10-11, 12-13
                    int[] top = { 9, 11, 13 };
                    for (int g = 0; g < 3; g++)
                    {
                        int n = Math.Min(maxNss[g], nssCap);
                        if (n <= 0) continue;
                        double rate = Rate("EHT", rateWidth, top[g], n, 0.8);
                        if (rate > best) { best = rate; nssUsed = n; topMod = Mcs[top[g]][0]; }
                    }
                }
                if (best > 0) return best;
            }
            if (he != null && he.Len >= 21)
            {
                int mapOff = he.Off + 17;
                int map = U16(ie, mapOff);                       // Rx <= 80 MHz
                if (w >= 160 && Bit(ie, he.Off + 6, 3) && he.Len >= 25) map = U16(ie, mapOff + 4);
                for (int n = 1; n <= Math.Min(8, nssCap); n++)
                {
                    int mcs = MaxMcsFromHeCode((map >> (2 * (n - 1))) & 3);
                    if (mcs < 0) continue;
                    double rate = Rate("HE", Math.Min(w, 160), mcs, n, 0.8);
                    if (rate > best) { best = rate; nssUsed = n; topMod = Mcs[mcs][0]; }
                }
                if (best > 0) return best;
            }
            if (vht != null && vht.Len >= 12)
            {
                int capOff = vht.Off;
                bool sgi = w >= 160 ? Bit(ie, capOff, 6) : w == 80 ? Bit(ie, capOff, 5) : (ht != null && Bit(ie, ht.Off, w == 40 ? 6 : 5));
                int map = U16(ie, vht.Off + 4);
                for (int n = 1; n <= Math.Min(8, nssCap); n++)
                {
                    int mcs = MaxMcsFromVhtCode((map >> (2 * (n - 1))) & 3);
                    if (mcs < 0) continue;
                    double rate = Rate("VHT", Math.Min(w, 160), mcs, n, sgi ? 0.4 : 0.8);
                    if (rate > best) { best = rate; nssUsed = n; topMod = Mcs[mcs][0]; }
                }
                if (best > 0) return best;
            }
            if (ht != null && ht.Len >= 7)
            {
                bool sgi = Bit(ie, ht.Off, w >= 40 ? 6 : 5);
                int streams = 0;
                for (int k = 0; k < 4; k++) if (ie[ht.Off + 3 + k] != 0) streams = k + 1;
                int n = Math.Min(Math.Max(1, streams), nssCap);
                nssUsed = n;
                topMod = "64-QAM";
                return Rate("HT", Math.Min(w, 40), 7, n, sgi ? 0.4 : 0.8);
            }
            // legacy
            double legacy = LegacyRates(ie, Split(ie)).Select(x => x.Key).DefaultIfEmpty(0).Max();
            topMod = legacy > 11 ? "64-QAM" : "DSSS/CCK";
            return legacy;
        }

        /// <summary>EHT MCS/NSS blocks: width -> {max NSS for MCS 0-9, 10-11, 12-13}.</summary>
        private static List<KeyValuePair<int, int[]>> EhtMcsBlocks(byte[] ie, Ie he, Ie eht)
        {
            var res = new List<KeyValuePair<int, int[]>>();
            int heHas160 = he != null && he.Len >= 17 && Bit(ie, he.Off + 6, 3) ? 1 : 0;
            bool has320 = Bit(ie, eht.Off + 2, 1);
            int p = eht.Off + 2 + 9;
            int end = eht.Off + eht.Len;
            var widths = new List<int> { 80 };
            if (heHas160 == 1) widths.Add(160);
            if (has320) widths.Add(320);
            foreach (int w in widths)
            {
                if (p + 3 > end) break;
                var n = new int[3];
                for (int g = 0; g < 3; g++) n[g] = Math.Max(ie[p + g] & 0x0F, ie[p + g] >> 4);
                res.Add(new KeyValuePair<int, int[]>(w, n));
                p += 3;
            }
            return res;
        }

        private static List<KeyValuePair<double, bool>> LegacyRates(byte[] ie, List<Ie> list)
        {
            var rates = new List<KeyValuePair<double, bool>>();
            foreach (var e in list.Where(x => (x.Id == 1 || x.Id == 50) && x.Ext < 0))
                for (int i = 0; i < e.Len; i++)
                {
                    int v = ie[e.Off + i];
                    int rate = v & 0x7F;
                    if (rate >= 120) continue; // BSS membership selector
                    rates.Add(new KeyValuePair<double, bool>(rate * 0.5, (v & 0x80) != 0));
                }
            return rates;
        }

        // ------------------------------------------------------------------ sections

        private static PhySection LiveSection(BssInfo b, ConnectionInfo c)
        {
            var s = new PhySection("Live link (connected now)") { Badge = "connected", BadgeTone = Tone.Good };
            s.Add("PHY in use", Native.PhyName(c.PhyType), Tone.Accent);
            s.Add("Rx rate", (c.RxKbps / 1000.0).ToString("0.#") + " Mbps");
            s.Add("Tx rate", (c.TxKbps / 1000.0).ToString("0.#") + " Mbps");
            s.Add("Signal quality", c.SignalQuality + " %");
            string fam = c.PhyType == 11 ? "EHT" : c.PhyType == 10 ? "HE" : c.PhyType == 8 ? "VHT" : c.PhyType == 7 ? "HT" : null;
            if (fam != null)
            {
                s.Add("Rx setting (estimated)", Infer(fam, b.WidthMHz, c.RxKbps / 1000.0));
                s.Add("Tx setting (estimated)", Infer(fam, b.WidthMHz, c.TxKbps / 1000.0));
                s.Add("Note", "Windows only reports the rate; MCS/streams/GI are worked out from it", Tone.Muted);
            }
            return s;
        }

        /// <summary>Finds the width/streams/MCS/GI combinations that produce exactly this rate.</summary>
        private static string Infer(string fam, int maxWidth, double mbps)
        {
            if (mbps <= 0) return "-";
            var hits = new List<string>();
            int maxMcs = fam == "EHT" ? 13 : fam == "HE" ? 11 : fam == "VHT" ? 9 : 7;
            double[] gis = (fam == "HE" || fam == "EHT") ? new[] { 0.8, 1.6, 3.2 } : new[] { 0.8, 0.4 };
            var widths = new[] { 320, 160, 80, 40, 20 }.Where(w => w <= Math.Max(20, maxWidth) && (fam != "HT" || w <= 40) && (fam != "VHT" || w <= 160) && (fam != "HE" || w <= 160));
            foreach (int w in widths)
                for (int n = 1; n <= 4; n++)
                    for (int m = 0; m <= maxMcs; m++)
                        foreach (double gi in gis)
                        {
                            double r = Rate(fam, w, m, n, gi);
                            if (Math.Abs(r - mbps) < 0.6)
                                hits.Add(string.Format("{0} MHz, {1} stream{2}, {3}, GI {4} us", w, n, n > 1 ? "s" : "",
                                    fam == "HT" ? "MCS " + (8 * (n - 1) + m) + " (" + Mcs[m][0] + " " + Mcs[m][1] + ")" : McsText(m), gi));
                        }
            if (hits.Count == 0) return "no exact match (rate may be averaged)";
            return string.Join("  |  ", hits.Take(2).ToArray());
        }

        private static PhySection Overview(BssInfo b, byte[] ie, List<Ie> list)
        {
            var s = new PhySection("Channel & BSS") { Badge = b.Band, BadgeTone = Tone.Accent };
            s.Add("SSID", b.Ssid.Length > 0 ? b.Ssid : "<hidden>");
            s.Add("BSSID", b.Bssid);
            s.Add("Band", b.Band, Tone.Accent);
            s.Add("Primary channel", b.Channel + "  (" + b.FreqMHz + " MHz)");
            s.Add("Operating width", b.WidthMHz + " MHz", Tone.Accent);
            int center = b.CenterFreqMHz > 0 ? b.CenterFreqMHz : b.FreqMHz;
            s.Add("Centre frequency", center + " MHz" + (b.CenterChannel > 0 ? "  (centre channel " + b.CenterChannel + ")" : ""));
            s.Add("Covers", (center - b.WidthMHz / 2) + " - " + (center + b.WidthMHz / 2) + " MHz");
            if (b.WidthMHz == 40 && b.HtSecondaryOffset != 0) s.Add("Secondary 20 MHz", b.HtSecondaryOffset == 1 ? "above primary" : "below primary");
            if (b.Band == "5 GHz") s.Add("DFS (radar) channel", (b.Channel >= 52 && b.Channel <= 144) ? "Yes" : "No", (b.Channel >= 52 && b.Channel <= 144) ? Tone.Warn : Tone.Muted);
            s.Add("Signal", b.Rssi + " dBm  (" + Theme.SignalWord(b.Rssi) + ", quality " + b.LinkQuality + "%)", Theme.SignalColor(b.Rssi) == Theme.Good ? Tone.Good : Theme.SignalColor(b.Rssi) == Theme.Warn ? Tone.Warn : Tone.Bad);
            s.Add("WLAN PHY type", Native.PhyName(b.PhyType));
            s.Add("Beacon interval", b.BeaconTu + " TU  (" + (b.BeaconTu * 1.024).ToString("0.#") + " ms)");
            var tim = Find(list, 5);
            if (tim != null && tim.Len >= 2) s.Add("DTIM period", ie[tim.Off + 1] + " beacon(s)");
            if (b.TsfUs > 0)
            {
                var t = TimeSpan.FromTicks((long)Math.Min(b.TsfUs, (ulong)(long.MaxValue / 10)) * 10);
                s.Add("AP uptime (TSF)", string.Format("{0}d {1:00}h {2:00}m", (int)t.TotalDays, t.Hours, t.Minutes));
            }
            int cap = b.Capability;
            var caps = new List<string>();
            if ((cap & 0x0001) != 0) caps.Add("ESS");
            if ((cap & 0x0010) != 0) caps.Add("Privacy");
            if ((cap & 0x0020) != 0) caps.Add("Short preamble");
            if ((cap & 0x0100) != 0) caps.Add("Spectrum mgmt");
            if ((cap & 0x0200) != 0) caps.Add("QoS");
            if ((cap & 0x0400) != 0) caps.Add("Short slot");
            if ((cap & 0x0800) != 0) caps.Add("APSD");
            if ((cap & 0x1000) != 0) caps.Add("Radio measurement");
            s.Add("Capability flags", "0x" + cap.ToString("x4") + "  " + string.Join(", ", caps.ToArray()));
            var load = Find(list, 11);
            if (load != null && load.Len >= 5)
            {
                int util = (int)Math.Round(ie[load.Off + 2] * 100.0 / 255);
                s.Add("Associated clients", U16(ie, load.Off).ToString());
                s.Add("Channel utilisation", util + " %", util < 50 ? Tone.Good : util < 80 ? Tone.Warn : Tone.Bad);
                s.Add("Admission capacity", (U16(ie, load.Off + 3) * 32) + " us/s");
            }
            return s;
        }

        private static PhySection Legacy(BssInfo b, byte[] ie, List<Ie> list)
        {
            var s = new PhySection("Legacy rates (802.11a/b/g)");
            var rates = LegacyRates(ie, list);
            s.Badge = rates.Count > 0 ? "up to " + rates.Max(x => x.Key) + " Mbps" : "";
            s.Add("Supported rates", rates.Count > 0 ? string.Join(", ", rates.Select(x => x.Key.ToString("0.#")).ToArray()) + " Mbps" : "-");
            s.Add("Basic (mandatory) rates", rates.Any(x => x.Value) ? string.Join(", ", rates.Where(x => x.Value).Select(x => x.Key.ToString("0.#")).ToArray()) + " Mbps" : "-",
                rates.Any(x => x.Value && x.Key < 6) ? Tone.Warn : Tone.Normal);
            if (rates.Any(x => x.Value && x.Key < 6)) s.Add("Note", "802.11b rates are mandatory - slow legacy clients allowed", Tone.Warn);
            var selectors = new List<string>();
            foreach (var e in list.Where(x => (x.Id == 1 || x.Id == 50) && x.Ext < 0))
                for (int i = 0; i < e.Len; i++)
                {
                    int v = ie[e.Off + i] & 0x7F;
                    if (v == 127) selectors.Add("HT PHY required");
                    else if (v == 126) selectors.Add("VHT PHY required");
                    else if (v == 123) selectors.Add("SAE hash-to-element only");
                    else if (v == 122) selectors.Add("HE PHY required");
                }
            if (selectors.Count > 0) s.Add("Membership selectors", string.Join(", ", selectors.ToArray()), Tone.Accent);
            var erp = Find(list, 42);
            if (erp != null && erp.Len >= 1)
            {
                int v = ie[erp.Off];
                s.Add("ERP: non-ERP (11b) present", (v & 1) != 0 ? "Yes" : "No", (v & 1) != 0 ? Tone.Warn : Tone.Muted);
                s.Add("ERP: protection in use", (v & 2) != 0 ? "Yes" : "No", (v & 2) != 0 ? Tone.Warn : Tone.Muted);
                s.Add("ERP: long preamble required", (v & 4) != 0 ? "Yes" : "No");
            }
            s.Add("Short preamble", (b.Capability & 0x20) != 0 ? "Yes" : "No", (b.Capability & 0x20) != 0 ? Tone.Good : Tone.Muted);
            s.Add("Short slot time", (b.Capability & 0x400) != 0 ? "Yes" : "No", (b.Capability & 0x400) != 0 ? Tone.Good : Tone.Muted);
            return s;
        }

        private static PhySection NotAdvertised(string title)
        {
            var s = new PhySection(title) { Supported = false, Badge = "not advertised", BadgeTone = Tone.Muted };
            s.Add("Status", "This access point does not advertise this standard", Tone.Muted);
            return s;
        }

        private static PhySection HtSection(byte[] ie, Ie ht, Ie op)
        {
            if (ht == null || ht.Len < 26) return NotAdvertised("Wi-Fi 4 · HT (802.11n)");
            var s = new PhySection("Wi-Fi 4 · HT (802.11n)") { Badge = "supported", BadgeTone = Tone.Good };
            int o = ht.Off;
            s.Add("Channel widths", Bit(ie, o, 1) ? "20 / 40 MHz" : "20 MHz only");
            int streams = 0;
            for (int k = 0; k < 4; k++) if (ie[o + 3 + k] != 0) streams = k + 1;
            s.Add("Spatial streams (Rx)", streams.ToString(), Tone.Accent);
            for (int k = 0; k < streams; k++) s.Add("  " + (k + 1) + " stream" + (k > 0 ? "s" : ""), "MCS " + (8 * k) + "-" + (8 * k + 7));
            if (Bit(ie, o + 3, 32)) s.Add("MCS 32 (40 MHz dup.)", "Yes");
            int highest = U16(ie, o + 3 + 10) & 0x3FF;
            if (highest > 0) s.Add("Highest Rx data rate", highest + " Mbps");
            s.Flag("Short GI 20 MHz", Bit(ie, o, 5));
            s.Flag("Short GI 40 MHz", Bit(ie, o, 6));
            s.Flag("LDPC coding", Bit(ie, o, 0));
            s.Flag("Tx STBC", Bit(ie, o, 7));
            int rxStbc = Bits(ie, o, 8, 2);
            s.Add("Rx STBC", rxStbc == 0 ? "No" : rxStbc + " stream(s)", rxStbc > 0 ? Tone.Good : Tone.Muted);
            s.Flag("HT-Greenfield", Bit(ie, o, 4));
            int sm = Bits(ie, o, 2, 2);
            s.Add("SM power save", sm == 0 ? "Static" : sm == 1 ? "Dynamic" : sm == 3 ? "Disabled" : "Reserved");
            s.Add("Max A-MSDU", Bit(ie, o, 11) ? "7935 bytes" : "3839 bytes");
            s.Flag("DSSS/CCK in 40 MHz", Bit(ie, o, 12));
            s.Flag("40 MHz intolerant", Bit(ie, o, 14));
            int ampduExp = ie[o + 2] & 3;
            s.Add("Max A-MPDU", ((1 << (13 + ampduExp)) - 1) + " bytes");
            int spacing = (ie[o + 2] >> 2) & 7;
            s.Add("Min MPDU spacing", spacing == 0 ? "no restriction" : new[] { "", "1/4", "1/2", "1", "2", "4", "8", "16" }[spacing] + " us");
            s.Add("TxBF capabilities", "0x" + (ie[o + 21] | (ie[o + 22] << 8) | (ie[o + 23] << 16) | (ie[o + 24] << 24)).ToString("x8"), Tone.Muted);
            if (op != null && op.Len >= 6)
            {
                int p = op.Off;
                s.Add("Op: primary channel", ie[p].ToString(), Tone.Accent);
                int sec = ie[p + 1] & 3;
                s.Add("Op: secondary channel", sec == 1 ? "above" : sec == 3 ? "below" : "none");
                s.Add("Op: STA channel width", (ie[p + 1] & 4) != 0 ? "any (40 MHz allowed)" : "20 MHz");
                s.Flag("Op: RIFS", (ie[p + 1] & 8) != 0);
                int prot = ie[p + 2] & 3;
                s.Add("Op: HT protection", new[] { "None", "Non-member present", "20 MHz", "Non-HT mixed" }[prot], prot == 0 ? Tone.Good : Tone.Warn);
                s.Add("Op: non-greenfield STAs", (ie[p + 2] & 4) != 0 ? "present" : "none");
                s.Add("Op: OBSS non-HT", (ie[p + 2] & 0x10) != 0 ? "present" : "none");
            }
            return s;
        }

        private static string VhtMapText(int map, Func<int, int> decode)
        {
            var parts = new List<string>();
            for (int n = 1; n <= 8; n++)
            {
                int m = decode((map >> (2 * (n - 1))) & 3);
                if (m >= 0) parts.Add(n + "SS: 0-" + m);
            }
            return parts.Count > 0 ? string.Join(",  ", parts.ToArray()) : "none";
        }

        private static int CountStreams(int map)
        {
            int n = 0;
            for (int k = 0; k < 8; k++) if (((map >> (2 * k)) & 3) != 3) n = k + 1;
            return n;
        }

        private static PhySection VhtSection(byte[] ie, Ie vht, Ie op)
        {
            if (vht == null || vht.Len < 12) return NotAdvertised("Wi-Fi 5 · VHT (802.11ac)");
            var s = new PhySection("Wi-Fi 5 · VHT (802.11ac)") { Badge = "supported", BadgeTone = Tone.Good };
            int o = vht.Off;
            int bw = Bits(ie, o, 2, 2);
            s.Add("Channel widths", bw == 0 ? "20 / 40 / 80 MHz" : bw == 1 ? "up to 160 MHz" : "160 and 80+80 MHz");
            int rx = U16(ie, o + 4), tx = U16(ie, o + 8);
            s.Add("Spatial streams (Rx / Tx)", CountStreams(rx) + " / " + CountStreams(tx), Tone.Accent);
            s.Add("Rx MCS per stream", VhtMapText(rx, MaxMcsFromVhtCode));
            s.Add("Tx MCS per stream", VhtMapText(tx, MaxMcsFromVhtCode));
            int rxHigh = U16(ie, o + 6) & 0x1FFF, txHigh = U16(ie, o + 10) & 0x1FFF;
            if (rxHigh > 0 || txHigh > 0) s.Add("Highest long-GI rate Rx / Tx", rxHigh + " / " + txHigh + " Mbps");
            s.Flag("Short GI 80 MHz", Bit(ie, o, 5));
            s.Flag("Short GI 160 / 80+80", Bit(ie, o, 6));
            s.Flag("Rx LDPC", Bit(ie, o, 4));
            s.Flag("Tx STBC", Bit(ie, o, 7));
            int rxStbc = Bits(ie, o, 8, 3);
            s.Add("Rx STBC", rxStbc == 0 ? "No" : rxStbc + " stream(s)", rxStbc > 0 ? Tone.Good : Tone.Muted);
            s.Flag("SU beamformer", Bit(ie, o, 11));
            s.Flag("SU beamformee", Bit(ie, o, 12));
            s.Flag("MU beamformer (MU-MIMO)", Bit(ie, o, 19));
            s.Flag("MU beamformee", Bit(ie, o, 20));
            s.Add("Beamformee STS", (Bits(ie, o, 13, 3) + 1).ToString());
            s.Add("Sounding dimensions", (Bits(ie, o, 16, 3) + 1).ToString());
            s.Flag("TXOP power save", Bit(ie, o, 21));
            s.Flag("+HTC-VHT", Bit(ie, o, 22));
            int mpdu = Bits(ie, o, 0, 2);
            s.Add("Max MPDU length", mpdu == 0 ? "3895" : mpdu == 1 ? "7991" : "11454");
            s.Add("Max A-MPDU", ((1L << (13 + Bits(ie, o, 23, 3))) - 1) + " bytes");
            int la = Bits(ie, o, 26, 2);
            s.Add("Link adaptation", la == 0 ? "No" : la == 2 ? "Unsolicited" : la == 3 ? "Both" : "Reserved");
            s.Add("Extended NSS BW support", Bits(ie, o, 30, 2).ToString());
            if (op != null && op.Len >= 3)
            {
                int w = ie[op.Off];
                s.Add("Op: channel width", w == 0 ? "20 / 40 MHz" : w == 1 ? (ie[op.Off + 2] != 0 ? "80 / 160 / 80+80 MHz" : "80 MHz") : w == 2 ? "160 MHz (old)" : "80+80 MHz (old)", Tone.Accent);
                s.Add("Op: centre segment 0 / 1", "ch " + ie[op.Off + 1] + " / ch " + ie[op.Off + 2]);
                if (op.Len >= 5) s.Add("Op: basic MCS set", VhtMapText(U16(ie, op.Off + 3), MaxMcsFromVhtCode));
            }
            return s;
        }

        private static PhySection HeSection(BssInfo b, byte[] ie, Ie he, Ie op)
        {
            string title = b.Band == "6 GHz" ? "Wi-Fi 6E · HE (802.11ax)" : "Wi-Fi 6 · HE (802.11ax)";
            if (he == null || he.Len < 21) return NotAdvertised(title);
            var s = new PhySection(title) { Badge = "supported", BadgeTone = Tone.Good };
            int mac = he.Off, phy = he.Off + 6;
            var widths = new List<string>();
            if (Bit(ie, phy, 1)) widths.Add("40 MHz in 2.4 GHz");
            if (Bit(ie, phy, 2)) widths.Add("40/80 MHz in 5/6 GHz");
            if (Bit(ie, phy, 3)) widths.Add("160 MHz");
            if (Bit(ie, phy, 4)) widths.Add("80+80 MHz");
            s.Add("Channel widths", widths.Count > 0 ? string.Join(", ", widths.ToArray()) : "20 MHz only");
            int p = he.Off + 17, end = he.Off + he.Len;
            int rx80 = U16(ie, p), tx80 = U16(ie, p + 2);
            s.Add("Spatial streams (Rx / Tx)", CountStreams(rx80) + " / " + CountStreams(tx80), Tone.Accent);
            s.Add("MCS <= 80 MHz (Rx)", VhtMapText(rx80, MaxMcsFromHeCode));
            s.Add("MCS <= 80 MHz (Tx)", VhtMapText(tx80, MaxMcsFromHeCode));
            p += 4;
            if (Bit(ie, phy, 3) && p + 4 <= end) { s.Add("MCS 160 MHz (Rx / Tx)", VhtMapText(U16(ie, p), MaxMcsFromHeCode) + "  /  " + VhtMapText(U16(ie, p + 2), MaxMcsFromHeCode)); p += 4; }
            if (Bit(ie, phy, 4) && p + 4 <= end) { s.Add("MCS 80+80 MHz (Rx / Tx)", VhtMapText(U16(ie, p), MaxMcsFromHeCode) + "  /  " + VhtMapText(U16(ie, p + 2), MaxMcsFromHeCode)); p += 4; }
            bool qam1024 = Enumerable.Range(0, 8).Any(k => ((rx80 >> (2 * k)) & 3) == 2);
            s.Add("1024-QAM (MCS 10-11)", qam1024 ? "Yes" : "No", qam1024 ? Tone.Good : Tone.Muted);
            s.Flag("OFDMA (UL MU) - always in HE", true);
            s.Flag("SU beamformer", Bit(ie, phy, 31));
            s.Flag("SU beamformee", Bit(ie, phy, 32));
            s.Flag("MU beamformer (DL MU-MIMO)", Bit(ie, phy, 33));
            s.Add("Beamformee STS <=80 / >80", (Bits(ie, phy, 34, 3) + 1) + " / " + (Bits(ie, phy, 37, 3) + 1));
            s.Add("Sounding dims <=80 / >80", (Bits(ie, phy, 40, 3) + 1) + " / " + (Bits(ie, phy, 43, 3) + 1));
            s.Flag("Full-BW UL MU-MIMO", Bit(ie, phy, 22));
            s.Flag("Partial-BW UL MU-MIMO", Bit(ie, phy, 23));
            s.Flag("LDPC in payload", Bit(ie, phy, 13));
            s.Flag("STBC Tx / Rx <=80", Bit(ie, phy, 18) && Bit(ie, phy, 19));
            s.Flag("Doppler Tx / Rx", Bit(ie, phy, 20) || Bit(ie, phy, 21));
            s.Flag("PPE thresholds present", Bit(ie, phy, 55));
            s.Flag("TWT requester", Bit(ie, mac, 1));
            s.Flag("TWT responder (target wake time)", Bit(ie, mac, 2));
            s.Flag("Broadcast TWT", Bit(ie, mac, 20));
            s.Flag("+HTC-HE", Bit(ie, mac, 0));
            s.Flag("OM control", Bit(ie, mac, 25));
            if (op != null && op.Len >= 6)
            {
                int o = op.Off;
                int prm = ie[o] | (ie[o + 1] << 8) | (ie[o + 2] << 16);
                int color = ie[o + 3] & 0x3F;
                bool colorOff = (ie[o + 3] & 0x80) != 0;
                s.Add("Op: BSS colour", colorOff ? color + " (disabled)" : color.ToString(), Tone.Accent);
                s.Add("Op: default PE duration", (prm & 7) * 4 + " us");
                s.Flag("Op: TWT required", (prm & (1 << 3)) != 0);
                int rts = (prm >> 4) & 0x3FF;
                s.Add("Op: TXOP RTS threshold", rts == 1023 ? "disabled" : rts == 0 ? "0 (RTS/CTS for every TXOP)" : (rts * 32) + " us");
                s.Flag("Op: co-hosted BSS (multiple BSSID)", (prm & (1 << 15)) != 0);
                s.Flag("Op: ER SU disabled", (prm & (1 << 16)) != 0);
                s.Add("Op: basic HE-MCS", VhtMapText(U16(ie, o + 4), MaxMcsFromHeCode));
                int q = o + 6;
                if ((prm & (1 << 14)) != 0) q += 3;
                if ((prm & (1 << 15)) != 0) q += 1;
                if ((prm & (1 << 17)) != 0 && q + 5 <= o + op.Len)
                {
                    int ctl = ie[q + 1];
                    s.Add("6 GHz: primary channel", ie[q].ToString(), Tone.Accent);
                    s.Add("6 GHz: channel width", new[] { "20", "40", "80", "160 / 80+80" }[ctl & 3] + " MHz");
                    s.Add("6 GHz: centre ch 0 / 1", ie[q + 2] + " / " + ie[q + 3]);
                    s.Flag("6 GHz: duplicate beacon", (ctl & 4) != 0);
                    int reg = (ctl >> 3) & 7;
                    s.Add("6 GHz: AP power type", reg == 0 ? "Low-power indoor (LPI)" : reg == 1 ? "Standard power (SP)" : reg == 2 ? "Very low power (VLP)" : "code " + reg, Tone.Accent);
                    s.Add("6 GHz: min rate", ie[q + 4] + " Mbps");
                }
            }
            return s;
        }

        private static PhySection EhtSection(byte[] ie, Ie eht, Ie op, Ie he)
        {
            if (eht == null || eht.Len < 11) return NotAdvertised("Wi-Fi 7 · EHT (802.11be)");
            var s = new PhySection("Wi-Fi 7 · EHT (802.11be)") { Badge = "supported", BadgeTone = Tone.Good };
            int phy = eht.Off + 2;
            bool w320 = Bit(ie, phy, 1);
            s.Add("320 MHz in 6 GHz", w320 ? "Yes" : "No", w320 ? Tone.Good : Tone.Muted);
            var blocks = EhtMcsBlocks(ie, he, eht);
            int maxN = 0;
            bool qam4k = false;
            foreach (var blk in blocks)
            {
                var n = blk.Value;
                maxN = Math.Max(maxN, n.Max());
                if (n[2] > 0) qam4k = true;
                s.Add("MCS/NSS " + (blk.Key == 80 ? "<= 80" : blk.Key.ToString()) + " MHz",
                    string.Format("MCS 0-9: {0}SS,  10-11: {1}SS,  12-13: {2}SS", n[0], n[1], n[2]));
            }
            s.Add("Max spatial streams", maxN.ToString(), Tone.Accent);
            s.Add("4096-QAM (MCS 12-13)", qam4k ? "Yes" : "No", qam4k ? Tone.Good : Tone.Muted);
            s.Flag("SU beamformer", Bit(ie, phy, 5));
            s.Flag("SU beamformee", Bit(ie, phy, 6));
            s.Add("Beamformee SS <=80 / 160 / 320", (Bits(ie, phy, 7, 3) + 1) + " / " + (Bits(ie, phy, 10, 3) + 1) + " / " + (Bits(ie, phy, 13, 3) + 1));
            s.Flag("Partial-BW UL MU-MIMO", Bit(ie, phy, 4));
            s.Flag("Partial-BW DL MU-MIMO", Bit(ie, phy, 32));
            s.Add("EHT MAC capabilities", "0x" + U16(ie, eht.Off).ToString("x4"), Tone.Muted);
            if (op != null && op.Len >= 5)
            {
                int o = op.Off;
                int prm = ie[o];
                s.Add("Op: basic EHT-MCS/NSS", Hex(ie, o + 1, 4), Tone.Muted);
                if ((prm & 1) != 0 && op.Len >= 8)
                {
                    int ctl = ie[o + 5] & 7;
                    s.Add("Op: channel width", new[] { "20", "40", "80", "160", "320" }[Math.Min(ctl, 4)] + " MHz", Tone.Accent);
                    s.Add("Op: centre ch 0 / 1", ie[o + 6] + " / " + ie[o + 7]);
                    if ((prm & 2) != 0 && op.Len >= 10)
                    {
                        int bm = U16(ie, o + 8);
                        var off = Enumerable.Range(0, 16).Where(i => ((bm >> i) & 1) != 0).Select(i => "#" + (i + 1)).ToArray();
                        s.Add("Op: punctured 20 MHz subchannels", off.Length > 0 ? string.Join(", ", off) + "  (lowest frequency = #1)" : "none", off.Length > 0 ? Tone.Warn : Tone.Good);
                    }
                    else s.Add("Op: punctured subchannels", "none", Tone.Good);
                }
            }
            return s;
        }

        private static PhySection MultiLinkSection(byte[] ie, List<Ie> list)
        {
            var ml = FindExt(list, 107);
            if (ml == null || ml.Len < 3) return null;
            var s = new PhySection("Wi-Fi 7 multi-link (MLO)") { Badge = "MLD", BadgeTone = Tone.Accent };
            int o = ml.Off, end = ml.Off + ml.Len;
            int ctl = U16(ie, o);
            int type = ctl & 7, presence = ctl >> 4;
            s.Add("Element type", type == 0 ? "Basic" : type == 1 ? "Probe request" : type == 2 ? "Reconfiguration" : "type " + type);
            if (type != 0) return s;
            int ci = o + 2;
            int ciLen = ie[ci];
            int q = ci + 1;
            if (q + 6 > end) return s;
            s.Add("MLD MAC address", Mac(ie, q), Tone.Accent);
            q += 6;
            if ((presence & 1) != 0 && q < end) { s.Add("This link ID", (ie[q] & 0x0F).ToString(), Tone.Accent); q += 1; }
            if ((presence & 2) != 0) q += 1;
            if ((presence & 4) != 0) q += 2;
            if ((presence & 8) != 0 && q + 2 <= end)
            {
                int eml = U16(ie, q);
                s.Flag("EMLSR (enhanced single radio)", (eml & 1) != 0);
                s.Flag("EMLMR (enhanced multi radio)", (eml & 0x80) != 0);
                q += 2;
            }
            if ((presence & 16) != 0 && q + 2 <= end)
            {
                int mld = U16(ie, q);
                s.Add("Max simultaneous links", ((mld & 0x0F) + 1).ToString(), Tone.Accent);
                int tid = (mld >> 5) & 3;
                s.Add("TID-to-link mapping", tid == 0 ? "Not supported" : tid == 1 ? "All TIDs to same link set" : "Any mapping");
                q += 2;
            }
            if ((presence & 32) != 0 && q < end) { s.Add("AP MLD ID", ie[q].ToString()); }
            // per-STA profiles (other affiliated links)
            int p = ci + ciLen;
            var links = new List<string>();
            while (p + 2 <= end)
            {
                int sid = ie[p], slen = ie[p + 1];
                if (p + 2 + slen > end) break;
                if (sid == 0 && slen >= 2) links.Add("link " + (ie[p + 2] & 0x0F));
                p += 2 + slen;
            }
            if (links.Count > 0) s.Add("Profiles in beacon", string.Join(", ", links.ToArray()));
            s.Add("Other links", "see 'Neighbour / co-located APs'", Tone.Muted);
            return s;
        }

        private static string OpClassBand(int opClass)
        {
            if (opClass >= 81 && opClass <= 84) return "2.4 GHz";
            if (opClass >= 115 && opClass <= 130) return "5 GHz";
            if (opClass >= 131 && opClass <= 137) return "6 GHz";
            return "op class " + opClass;
        }

        private static PhySection NeighborSection(byte[] ie, List<Ie> list)
        {
            var rnrs = list.Where(e => e.Id == 201 && e.Ext < 0).ToList();
            if (rnrs.Count == 0) return null;
            var s = new PhySection("Neighbour / co-located APs (RNR)");
            int count = 0;
            foreach (var e in rnrs)
            {
                int p = e.Off, end = e.Off + e.Len;
                while (p + 4 <= end)
                {
                    int h0 = ie[p], tlen = ie[p + 1];
                    int n = (h0 >> 4) + 1;
                    int opClass = ie[p + 2], ch = ie[p + 3];
                    p += 4;
                    for (int k = 0; k < n && p + tlen <= end; k++, p += tlen)
                    {
                        string band = OpClassBand(opClass);
                        string bssid = tlen >= 7 ? Mac(ie, p + 1) : "(no BSSID)";
                        string extra = "";
                        if (tlen >= 16) extra = "  ·  MLD " + ie[p + 13] + " link " + (ie[p + 14] & 0x0F);
                        int bpOff = tlen >= 12 ? 11 : tlen == 8 || tlen == 9 ? 7 : -1;
                        if (bpOff > 0 && (ie[p + bpOff] & 0x40) != 0) extra += "  ·  co-located";
                        count++;
                        s.Add(band + "  ch " + ch, bssid + extra, band == "6 GHz" ? Tone.Accent : Tone.Normal);
                    }
                    if (p > end) break;
                }
            }
            s.Badge = count + " listed";
            s.BadgeTone = Tone.Accent;
            return s;
        }

        private static PhySection PowerSection(BssInfo b, byte[] ie, List<Ie> list)
        {
            var s = new PhySection("Power & regulatory");
            var c = Find(list, 7);
            if (c != null && c.Len >= 3)
            {
                string cc = System.Text.Encoding.ASCII.GetString(ie, c.Off, 2);
                char env = (char)ie[c.Off + 2];
                s.Add("Country", cc + (env == 'I' ? "  (indoor)" : env == 'O' ? "  (outdoor)" : ""), Tone.Accent);
                for (int p = c.Off + 3; p + 3 <= c.Off + c.Len; p += 3)
                {
                    if (ie[p] >= 201) continue; // operating extension triplet
                    int first = ie[p], num = ie[p + 1];
                    int step = b.Band == "2.4 GHz" ? 1 : 4;
                    s.Add("  ch " + first + (num > 1 ? "-" + (first + (num - 1) * step) : ""), "max " + (sbyte)ie[p + 2] + " dBm");
                }
            }
            else s.Add("Country", "not advertised", Tone.Muted);
            var pc = Find(list, 32);
            if (pc != null && pc.Len >= 1) s.Add("Power constraint", ie[pc.Off] + " dB below regulatory max");
            var tpc = Find(list, 35);
            if (tpc != null && tpc.Len >= 2) s.Add("AP transmit power (TPC)", (sbyte)ie[tpc.Off] + " dBm  (link margin " + (sbyte)ie[tpc.Off + 1] + " dB)", Tone.Accent);
            foreach (var e in list.Where(x => x.Id == 195 && x.Ext < 0))
            {
                int info = ie[e.Off];
                int cnt = (info & 7) + 1;
                int interp = (info >> 3) & 7;
                string[] interpNames = { "local EIRP", "local EIRP PSD", "regulatory client EIRP", "regulatory client EIRP PSD" };
                string[] bws = { "20", "40", "80", "160", "320" };
                var vals = new List<string>();
                for (int k = 0; k < cnt && k + 1 < e.Len; k++)
                    vals.Add((k < bws.Length ? bws[k] : "?") + " MHz: " + ((sbyte)ie[e.Off + 1 + k] / 2.0).ToString("0.#") + (interp % 2 == 1 ? " dBm/MHz" : " dBm"));
                s.Add("Tx power envelope (" + (interp < 4 ? interpNames[interp] : "code " + interp) + ")", string.Join(",  ", vals.ToArray()));
            }
            var csa = Find(list, 37);
            if (csa != null && csa.Len >= 3) s.Add("Channel switch announced", "to ch " + ie[csa.Off + 1] + " in " + ie[csa.Off + 2] + " beacons", Tone.Warn);
            s.Flag("Spectrum management (802.11h)", (b.Capability & 0x100) != 0);
            if (b.Band == "5 GHz") s.Add("DFS / radar detection", (b.Channel >= 52 && b.Channel <= 144) ? "Required on this channel" : "Not needed on this channel", (b.Channel >= 52 && b.Channel <= 144) ? Tone.Warn : Tone.Muted);
            return s;
        }

        private static string Cipher(int t)
        {
            switch (t)
            {
                case 1: return "WEP-40";
                case 2: return "TKIP";
                case 4: return "CCMP-128 (AES)";
                case 5: return "WEP-104";
                case 6: return "BIP-CMAC-128";
                case 7: return "Group traffic not allowed";
                case 8: return "GCMP-128";
                case 9: return "GCMP-256";
                case 10: return "CCMP-256";
                case 11: return "BIP-GMAC-128";
                case 12: return "BIP-GMAC-256";
                case 13: return "BIP-CMAC-256";
                default: return "suite " + t;
            }
        }

        private static string Akm(int t)
        {
            switch (t)
            {
                case 1: return "802.1X (Enterprise)";
                case 2: return "PSK (WPA2-Personal)";
                case 3: return "FT-802.1X";
                case 4: return "FT-PSK";
                case 5: return "802.1X-SHA256";
                case 6: return "PSK-SHA256";
                case 8: return "SAE (WPA3-Personal)";
                case 9: return "FT-SAE";
                case 11: return "Suite-B";
                case 12: return "Suite-B-192 (WPA3-Ent 192)";
                case 13: return "FT-802.1X-SHA384";
                case 18: return "OWE (Enhanced Open)";
                case 24: return "SAE-EXT-KEY (WPA3, Wi-Fi 7)";
                case 25: return "FT-SAE-EXT-KEY";
                default: return "AKM " + t;
            }
        }

        private static PhySection SecuritySection(BssInfo b, byte[] ie, List<Ie> list)
        {
            var s = new PhySection("Security") { Badge = b.Security, BadgeTone = b.Security.Contains("WPA3") ? Tone.Good : b.Security == "Open" || b.Security == "WEP" ? Tone.Bad : Tone.Accent };
            var rsn = Find(list, 48);
            if (rsn == null || rsn.Len < 2)
            {
                s.Add("RSN (WPA2/WPA3)", "not present", Tone.Muted);
                s.Add("Privacy bit", (b.Capability & 0x10) != 0 ? "set (WEP / WPA1)" : "not set (open)", (b.Capability & 0x10) != 0 ? Tone.Warn : Tone.Bad);
            }
            else
            {
                int p = rsn.Off, end = rsn.Off + rsn.Len;
                s.Add("RSN version", U16(ie, p).ToString());
                p += 2;
                if (p + 4 <= end) { s.Add("Group cipher", Cipher(ie[p + 3])); p += 4; }
                if (p + 2 <= end)
                {
                    int n = U16(ie, p); p += 2;
                    var l = new List<string>();
                    for (int k = 0; k < n && p + 4 <= end; k++, p += 4) l.Add(Cipher(ie[p + 3]));
                    s.Add("Pairwise ciphers", string.Join(", ", l.ToArray()), Tone.Accent);
                }
                if (p + 2 <= end)
                {
                    int n = U16(ie, p); p += 2;
                    var l = new List<string>();
                    for (int k = 0; k < n && p + 4 <= end; k++, p += 4)
                        l.Add(ie[p] == 0x00 && ie[p + 1] == 0x0F && ie[p + 2] == 0xAC ? Akm(ie[p + 3]) : "vendor " + Hex(ie, p, 4));
                    s.Add("Key management (AKM)", string.Join(", ", l.ToArray()), Tone.Accent);
                }
                if (p + 2 <= end)
                {
                    int cap = U16(ie, p); p += 2;
                    s.Add("PMF (802.11w)", (cap & 0x40) != 0 ? "Required" : (cap & 0x80) != 0 ? "Capable" : "Not supported",
                        (cap & 0x40) != 0 ? Tone.Good : (cap & 0x80) != 0 ? Tone.Normal : Tone.Warn);
                    s.Flag("Pre-authentication", (cap & 1) != 0);
                    int[] rc = { 1, 2, 4, 16 };
                    s.Add("PTKSA / GTKSA replay counters", rc[(cap >> 2) & 3] + " / " + rc[(cap >> 4) & 3]);
                    s.Flag("SPP A-MSDU capable", (cap & 0x400) != 0);
                    s.Flag("Extended key ID", (cap & 0x2000) != 0);
                    s.Flag("OCV (operating channel validation)", (cap & 0x4000) != 0);
                }
                if (p + 2 <= end) { int n = U16(ie, p); p += 2 + 16 * n; }
                if (p + 4 <= end) s.Add("Group management cipher", Cipher(ie[p + 3]));
            }
            var rsnx = Find(list, 244);
            if (rsnx != null && rsnx.Len >= 1)
            {
                s.Flag("SAE hash-to-element (H2E)", (ie[rsnx.Off] & 0x20) != 0);
                s.Flag("Protected TWT", (ie[rsnx.Off] & 0x10) != 0);
            }
            if (Vendor(list, ie, 0x00, 0x50, 0xF2, 1).Any()) s.Add("WPA (v1) element", "present - legacy TKIP mode allowed", Tone.Warn);
            return s;
        }

        private static PhySection WmmSection(byte[] ie, List<Ie> list)
        {
            var e = Vendor(list, ie, 0x00, 0x50, 0xF2, 2).FirstOrDefault(x => x.Len >= 24 && ie[x.Off + 4] == 1);
            if (e == null) return null;
            var s = new PhySection("QoS (WMM / 802.11e)") { Badge = "WMM", BadgeTone = Tone.Accent };
            int qos = ie[e.Off + 6];
            s.Flag("U-APSD (power save)", (qos & 0x80) != 0);
            s.Add("Parameter set count", (qos & 0x0F).ToString(), Tone.Muted);
            string[] acNames = { "Best effort (BE)", "Background (BK)", "Video (VI)", "Voice (VO)" };
            for (int k = 0; k < 4; k++)
            {
                int p = e.Off + 8 + 4 * k;
                int aci = (ie[p] >> 5) & 3;
                int aifsn = ie[p] & 0x0F;
                bool acm = (ie[p] & 0x10) != 0;
                int ecwMin = ie[p + 1] & 0x0F, ecwMax = ie[p + 1] >> 4;
                int txop = U16(ie, p + 2) * 32;
                s.Add(acNames[aci], string.Format("AIFSN {0}, CW {1}-{2}, TXOP {3}{4}", aifsn, (1 << ecwMin) - 1, (1 << ecwMax) - 1,
                    txop == 0 ? "-" : (txop / 1000.0).ToString("0.###") + " ms", acm ? ", admission control" : ""));
            }
            return s;
        }

        private static PhySection ManagementSection(BssInfo b, byte[] ie, List<Ie> list)
        {
            var s = new PhySection("Roaming & management") { Badge = "11k/v/r: " + b.Amendments, BadgeTone = b.Amendments == "-" ? Tone.Muted : Tone.Accent };
            var md = Find(list, 54);
            if (md != null && md.Len >= 3)
            {
                s.Add("802.11r fast transition", "Mobility domain 0x" + U16(ie, md.Off).ToString("x4"), Tone.Good);
                s.Flag("FT over DS", (ie[md.Off + 2] & 1) != 0);
            }
            else s.Add("802.11r fast transition", "No", Tone.Muted);
            var rm = Find(list, 70);
            if (rm != null && rm.Len >= 5)
            {
                s.Add("802.11k radio measurement", "Yes", Tone.Good);
                s.Flag("  Neighbour report", Bit(ie, rm.Off, 1));
                s.Flag("  Link measurement", Bit(ie, rm.Off, 0));
                s.Flag("  Beacon report (passive/active/table)", Bit(ie, rm.Off, 4) || Bit(ie, rm.Off, 5) || Bit(ie, rm.Off, 6));
            }
            else s.Add("802.11k radio measurement", "No", Tone.Muted);
            var ext = Find(list, 127);
            if (ext != null)
            {
                var names = new Dictionary<int, string>
                {
                    { 0, "20/40 BSS coexistence" }, { 2, "Extended channel switching" }, { 12, "Proxy ARP" },
                    { 19, "BSS transition (802.11v)" }, { 22, "Multiple BSSID" }, { 31, "Interworking (Hotspot 2.0)" },
                    { 46, "WNM notification" }, { 62, "Operating mode notification" }, { 70, "FTM responder (Wi-Fi location)" },
                    { 71, "FTM initiator" }, { 77, "TWT requester" }, { 78, "TWT responder" },
                    { 81, "SAE password identifiers" }, { 82, "SAE passwords used exclusively" }
                };
                var on = names.Where(kv => kv.Key / 8 < ext.Len && Bit(ie, ext.Off, kv.Key)).Select(kv => kv.Value).ToArray();
                s.Add("Extended capabilities", on.Length > 0 ? string.Join(", ", on) : "none of the common ones");
            }
            var mbo = Vendor(list, ie, 0x50, 0x6F, 0x9A, 0x16).Any();
            s.Flag("MBO / OCE (agile multiband)", mbo);
            return s;
        }

        private static PhySection DeviceSection(BssInfo b, byte[] ie, List<Ie> list)
        {
            var s = new PhySection("Device info");
            var wps = Vendor(list, ie, 0x00, 0x50, 0xF2, 4).FirstOrDefault();
            if (wps != null)
            {
                int p = wps.Off + 4, end = wps.Off + wps.Len;
                var names = new Dictionary<int, string> { { 0x1021, "Manufacturer" }, { 0x1023, "Model name" }, { 0x1024, "Model number" }, { 0x1011, "Device name" } };
                while (p + 4 <= end)
                {
                    int t = (ie[p] << 8) | ie[p + 1], l = (ie[p + 2] << 8) | ie[p + 3];
                    if (p + 4 + l > end) break;
                    string label;
                    if (names.TryGetValue(t, out label) && l > 0)
                        s.Add(label, System.Text.Encoding.UTF8.GetString(ie, p + 4, l).Trim('\0', ' '), Tone.Accent);
                    else if (t == 0x1044 && l >= 1)
                        s.Add("WPS state", ie[p + 4] == 2 ? "Configured" : "Not configured", ie[p + 4] == 2 ? Tone.Normal : Tone.Warn);
                    p += 4 + l;
                }
                s.Add("WPS", "enabled", Tone.Warn);
            }
            else s.Add("WPS", "not advertised", Tone.Muted);
            var vendors = new Dictionary<string, string>
            {
                { "0050F2", "Microsoft (WPA/WMM/WPS)" }, { "001018", "Broadcom" }, { "00904C", "Broadcom" }, { "00037F", "Qualcomm Atheros" },
                { "8CFDF0", "Qualcomm" }, { "000CE7", "MediaTek" }, { "000C43", "MediaTek / Ralink" }, { "506F9A", "Wi-Fi Alliance" },
                { "0017F2", "Apple" }, { "000B86", "Aruba" }, { "004096", "Cisco" }, { "00E04C", "Realtek" }, { "001392", "Ruckus" }, { "00156D", "Ubiquiti" }
            };
            var vs = new List<string>();
            foreach (var e in list.Where(x => x.Id == 221 && x.Len >= 3))
            {
                string oui = ie[e.Off].ToString("X2") + ie[e.Off + 1].ToString("X2") + ie[e.Off + 2].ToString("X2");
                string name;
                string label = (vendors.TryGetValue(oui, out name) ? name : oui.Substring(0, 2) + ":" + oui.Substring(2, 2) + ":" + oui.Substring(4, 2)) +
                               (e.Len >= 4 ? " type " + ie[e.Off + 3] : "");
                if (!vs.Contains(label)) vs.Add(label);
            }
            s.Add("Vendor elements", vs.Count > 0 ? string.Join(",  ", vs.ToArray()) : "none");
            if (b.Chipset.Length > 0) s.Add("Chipset hint", b.Chipset, Tone.Accent);
            s.Add("BSSID type", (b.BssidBytes[0] & 0x02) != 0 ? "Locally administered (virtual / secondary SSID)" : "Globally unique (hardware MAC)");
            return s;
        }

        private static readonly Dictionary<int, string> IeNames = new Dictionary<int, string>
        {
            { 0, "SSID" }, { 1, "Supported Rates" }, { 3, "DS Parameter Set" }, { 5, "TIM" }, { 7, "Country" }, { 11, "BSS Load" },
            { 6, "IBSS Parameter Set" }, { 32, "Power Constraint" }, { 33, "Power Capability" }, { 36, "Supported Channels" },
            { 40, "Quiet" }, { 51, "AP Channel Report" }, { 52, "Neighbor Report" }, { 55, "Fast BSS Transition" },
            { 56, "Timeout Interval" }, { 60, "Extended Channel Switch" }, { 62, "Secondary Channel Offset" },
            { 66, "Measurement Pilot" }, { 67, "BSS Admission Capacity" }, { 68, "BSS AC Access Delay" }, { 69, "Time Advertisement" },
            { 113, "Mesh Configuration" }, { 114, "Mesh ID" }, { 133, "Cisco CCX (AP name)" }, { 150, "Cisco Vendor" },
            { 196, "Channel Switch Wrapper" }, { 197, "AID" }, { 198, "Quiet Channel" }, { 35, "TPC Report" }, { 37, "Channel Switch" }, { 42, "ERP" }, { 45, "HT Capabilities" },
            { 48, "RSN" }, { 50, "Extended Rates" }, { 54, "Mobility Domain" }, { 59, "Supported Operating Classes" },
            { 61, "HT Operation" }, { 70, "RM Enabled Capabilities" }, { 71, "Multiple BSSID" }, { 72, "20/40 Coexistence" },
            { 74, "OBSS Scan Parameters" }, { 107, "Interworking" }, { 108, "Advertisement Protocol" }, { 111, "Roaming Consortium" },
            { 127, "Extended Capabilities" }, { 191, "VHT Capabilities" }, { 192, "VHT Operation" }, { 195, "Tx Power Envelope" },
            { 199, "Operating Mode Notification" }, { 201, "Reduced Neighbor Report" }, { 221, "Vendor Specific" }, { 244, "RSN Extension" }
        };

        private static readonly Dictionary<int, string> ExtNames = new Dictionary<int, string>
        {
            { 35, "HE Capabilities" }, { 36, "HE Operation" }, { 37, "UORA Parameter Set" }, { 38, "MU EDCA Parameter Set" },
            { 39, "Spatial Reuse Parameter Set" }, { 55, "Multiple BSSID Configuration" }, { 59, "HE 6 GHz Band Capabilities" },
            { 106, "EHT Operation" }, { 107, "Multi-Link" }, { 108, "EHT Capabilities" }
        };

        private static PhySection RawSection(byte[] ie, List<Ie> list)
        {
            var s = new PhySection("Raw information elements") { Badge = list.Count + " elements, " + ie.Length + " bytes", BadgeTone = Tone.Muted };
            foreach (var e in list)
            {
                string name;
                if (e.Ext >= 0) name = "255/" + e.Ext + "  " + (ExtNames.TryGetValue(e.Ext, out name) ? name : "Extension");
                else name = e.Id + "  " + (IeNames.TryGetValue(e.Id, out name) ? name : "Element");
                s.Add(name + "  (" + e.Len + " B)", e.Len > 0 ? Hex(ie, e.Off, e.Len) : "(empty)", Tone.Muted);
            }
            return s;
        }
    }
}
