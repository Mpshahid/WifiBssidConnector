// Live throughput of a network adapter: real bytes in/out per second from the adapter's own counters
// (like Task Manager), not the link rate the radio negotiated.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows.Forms;

namespace WifiBssidConnector
{
    internal class ThroughputView : DarkControl
    {
        private class Sample { public DateTime T; public double Down, Up; }   // bits per second

        private class Nic
        {
            public string Id, Name, Desc;
            public NetworkInterfaceType Type;
            public bool Up, Disabled;
            public long Speed;
            public long LastRx, LastTx, StartRx, StartTx;
            public double LastTick;
            public readonly List<Sample> Hist = new List<Sample>();
        }

        private static readonly Color DownCol = Color.FromArgb(56, 189, 248);
        private static readonly Color UpCol = Color.FromArgb(52, 211, 153);
        private static readonly int[] Windows = { 60, 300, 900 };
        private static readonly string[] WindowNames = { "1 min", "5 min", "15 min" };

        private readonly Dictionary<string, Nic> nics = new Dictionary<string, Nic>(StringComparer.OrdinalIgnoreCase);
        private readonly Timer timer = new Timer { Interval = 1000 };
        private readonly Stopwatch clock = Stopwatch.StartNew();
        // adapters being shown: one = full view with tiles; 2-9 = a grid of charts
        private List<string> selIds = new List<string>();
        private const int MaxCharts = 9;
        private string selectedId
        {
            get { return selIds.Count > 0 ? selIds[0] : null; }
            set { selIds = value == null ? new List<string>() : new List<string> { value }; }
        }
        private bool IsSel(string id) { return selIds.Any(x => x.Equals(id, StringComparison.OrdinalIgnoreCase)); }
        private readonly List<RectangleF> gridPlots = new List<RectangleF>();
        private readonly List<KeyValuePair<RectangleF, Nic>> gridEnable = new List<KeyValuePair<RectangleF, Nic>>();
        private float chipsBottom;
        private int windowSec = 60;
        private Point mouse = new Point(-1, -1);
        private readonly List<KeyValuePair<RectangleF, string>> nicRects = new List<KeyValuePair<RectangleF, string>>();
        private readonly RectangleF[] winRects = new RectangleF[3];
        private RectangleF plot;

        /// <summary>Small version: just the chart with a one-line legend (used beside the Connection tiles).</summary>
        public bool Compact;

        /// <summary>Raised with the adapter's name and GUID when the user clicks Enable on a turned-off adapter.</summary>
        public event Action<string, Guid, bool> EnableRequested;
        public bool Enabling;
        public event Action SelectionChanged;
        private RectangleF enableRect;

        public ThroughputView(float scale) : base(scale)
        {
            timer.Tick += delegate { SampleAll(); };
            SampleAll();
            timer.Start();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Stop(); timer.Dispose(); }
            base.Dispose(disposing);
        }

        /// <summary>Show the adapter with this WLAN interface GUID (the same GUID Windows uses for the network adapter).</summary>
        public void SetAdapter(Guid id)
        {
            selectedId = id.ToString("B");
            Invalidate();
        }

        public string SelectedName
        {
            get
            {
                if (!Compact && selIds.Count > 1) return selIds.Count + " adapters";
                Nic n = Current;
                return n == null ? "" : n.Name;
            }
        }

        private Nic Current
        {
            get
            {
                Nic n;
                return selectedId != null && nics.TryGetValue(selectedId, out n) ? n : null;
            }
        }

        // ================================================================== sampling

        private void SampleAll()
        {
            NetworkInterface[] all;
            try { all = NetworkInterface.GetAllNetworkInterfaces(); }
            catch { return; }
            double now = clock.Elapsed.TotalSeconds;
            var t = DateTime.Now;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ni in all)
            {
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                long rx, tx;
                try
                {
                    var st = ni.GetIPStatistics();
                    rx = st.BytesReceived;
                    tx = st.BytesSent;
                }
                catch { continue; }
                seen.Add(ni.Id);
                Nic n;
                if (!nics.TryGetValue(ni.Id, out n))
                {
                    n = new Nic { Id = ni.Id, StartRx = rx, StartTx = tx, LastRx = rx, LastTx = tx, LastTick = now };
                    nics[ni.Id] = n;
                }
                else
                {
                    double dt = now - n.LastTick;
                    if (dt > 0.2)
                    {
                        double down = Math.Max(0, rx - n.LastRx) * 8.0 / dt;
                        double up = Math.Max(0, tx - n.LastTx) * 8.0 / dt;
                        if (rx < n.LastRx || tx < n.LastTx) { n.StartRx = rx; n.StartTx = tx; down = up = 0; }   // counters reset
                        n.Hist.Add(new Sample { T = t, Down = down, Up = up });
                        n.LastRx = rx; n.LastTx = tx; n.LastTick = now;
                    }
                }
                n.Name = ni.Name;
                n.Desc = ni.Description;
                n.Type = ni.NetworkInterfaceType;
                n.Up = ni.OperationalStatus == OperationalStatus.Up;
                n.Disabled = false;
                try { n.Speed = ni.Speed; } catch { n.Speed = 0; }
                var cut = t.AddSeconds(-Windows[Windows.Length - 1] - 5);
                if (n.Hist.Count > 0 && n.Hist[0].T < cut) n.Hist.RemoveAll(s => s.T < cut);
            }
            // adapters turned off in Windows don't appear above; list them so they can be enabled from here
            foreach (var na in NetAdapters.Cached(10))
            {
                if (!na.Disabled) continue;
                string id = na.Id.ToString("B");
                if (seen.Contains(id)) continue;
                seen.Add(id);
                Nic n;
                if (!nics.TryGetValue(id, out n)) { n = new Nic { Id = id, LastTick = now }; nics[id] = n; }
                n.Name = na.Name;
                n.Desc = na.Description;
                n.Type = na.Wifi ? NetworkInterfaceType.Wireless80211 : NetworkInterfaceType.Ethernet;
                n.Up = false;
                n.Disabled = true;
                n.Speed = 0;
                n.Hist.Clear();
            }
            foreach (var gone in nics.Keys.Where(k => !seen.Contains(k)).ToList()) nics.Remove(gone);
            if (Visible) Invalidate();
        }

        // ================================================================== input

        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.Location;
            Cursor = nicRects.Any(r => r.Key.Contains(mouse)) || winRects.Any(r => r.Contains(mouse)) || enableRect.Contains(mouse) ? Cursors.Hand
                   : gridEnable.Any(r => r.Key.Contains(mouse)) ? Cursors.Hand
                   : plot.Contains(mouse) || gridPlots.Any(r => r.Contains(mouse)) ? Cursors.Cross : Cursors.Default;
            Invalidate();
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { mouse = new Point(-1, -1); Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (enableRect.Contains(e.Location) && !Enabling)
            {
                var c = Current;
                Guid gid;
                if (c != null && c.Disabled && EnableRequested != null && Guid.TryParse(c.Id, out gid))
                    EnableRequested(c.Name, gid, c.Type == NetworkInterfaceType.Wireless80211);
                return;
            }
            foreach (var ge in gridEnable)
                if (ge.Key.Contains(e.Location) && !Enabling)
                {
                    Guid gid2;
                    if (EnableRequested != null && Guid.TryParse(ge.Value.Id, out gid2))
                        EnableRequested(ge.Value.Name, gid2, ge.Value.Type == NetworkInterfaceType.Wireless80211);
                    return;
                }
            foreach (var r in nicRects)
                if (r.Key.Contains(e.Location))
                {
                    // chips are toggles: add or remove a chart (at least one stays, at most 9)
                    int i = selIds.FindIndex(x => x.Equals(r.Value, StringComparison.OrdinalIgnoreCase));
                    if (i >= 0) { if (selIds.Count > 1) selIds.RemoveAt(i); }
                    else if (selIds.Count < MaxCharts) selIds.Add(r.Value);
                    if (SelectionChanged != null) SelectionChanged();
                    Invalidate();
                    return;
                }
            for (int i = 0; i < winRects.Length; i++)
                if (winRects[i].Contains(e.Location)) { windowSec = Windows[i]; Invalidate(); return; }
            base.OnMouseClick(e);
        }

        // ================================================================== formatting

        internal static string Rate(double bps)
        {
            if (bps >= 1e9) return (bps / 1e9).ToString(bps >= 1e10 ? "0.0" : "0.00") + " Gbps";
            if (bps >= 1e6) return (bps / 1e6).ToString(bps >= 1e8 ? "0" : "0.0") + " Mbps";
            if (bps >= 1e3) return (bps / 1e3).ToString(bps >= 1e5 ? "0" : "0.0") + " Kbps";
            return bps.ToString("0") + " bps";
        }

        private static string Bytes(long b)
        {
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.00") + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0.0") + " MB";
            if (b >= 1L << 10) return (b / 1024.0).ToString("0") + " KB";
            return b + " B";
        }

        private static string Axis(double bps)
        {
            if (bps >= 1e9) return (bps / 1e9).ToString("0.#") + "G";
            if (bps >= 1e6) return (bps / 1e6).ToString("0.#") + "M";
            if (bps >= 1e3) return (bps / 1e3).ToString("0.#") + "K";
            return bps.ToString("0");
        }

        private static string TypeName(NetworkInterfaceType t)
        {
            switch (t)
            {
                case NetworkInterfaceType.Wireless80211: return "Wi-Fi";
                case NetworkInterfaceType.Ethernet: case NetworkInterfaceType.GigabitEthernet: case NetworkInterfaceType.FastEthernetT: return "Ethernet";
                case NetworkInterfaceType.Ppp: return "PPP";
                case NetworkInterfaceType.Wwanpp: case NetworkInterfaceType.Wwanpp2: return "Mobile";
                default: return Enum.IsDefined(typeof(NetworkInterfaceType), t) ? t.ToString() : "Virtual";
            }
        }

        // ================================================================== paint

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Smooth(g);
            g.Clear(BackColor);
            nicRects.Clear();
            float pad = S(4), W = Width - pad * 2;
            if (W < S(200) || Height < (Compact ? S(80) : S(160))) return;

            using (var small = Theme.Font(8f))
            using (var chipF = Theme.SemiBold(8.5f))
            {
                // ---- adapter chips (left) and time window (right)
                float wx = Width - pad;
                for (int i = Windows.Length - 1; i >= 0; i--)
                {
                    var sz = g.MeasureString(WindowNames[i], chipF);
                    var r = new RectangleF(wx - sz.Width - S(16), S(4), sz.Width + S(16), S(24));
                    winRects[i] = r;
                    Chip(g, r, WindowNames[i], chipF, Windows[i] == windowSec, null);
                    wx = r.X - S(5);
                }
                // connected adapters, turned-off ones, and the rest that Windows lists in its adapter list
                // (leaves out hidden helpers such as Wi-Fi Direct virtual adapters)
                var listed = new HashSet<string>(NetAdapters.Cached(10).Select(a => a.Id.ToString("B")), StringComparer.OrdinalIgnoreCase);
                var list = nics.Values
                    .Where(n => (listed.Count > 0 ? listed.Contains(n.Id) : n.Up || n.Disabled) || IsSel(n.Id))
                    .OrderBy(n => n.Up ? 1 : n.Disabled ? 2 : 3)
                    .ThenBy(n => n.Type == NetworkInterfaceType.Wireless80211 ? 0 : n.Type == NetworkInterfaceType.Ethernet ? 1 : 2)
                    .ThenBy(n => n.Name).ToList();
                float x = pad, cyChip = S(4);
                chipsBottom = S(28);
                if (Compact) list.Clear();
                foreach (var n in list)
                {
                    string label = n.Name + "  ·  " + (n.Disabled ? "off" : n.Up ? TypeName(n.Type) : TypeName(n.Type) + ", no link");
                    var sz = g.MeasureString(label, chipF);
                    float rowRight = cyChip < S(10) ? wx - S(10) : Width - pad;   // first row stops before the window chips
                    if (x + sz.Width + S(30) > rowRight && x > pad) { x = pad; cyChip += S(30); rowRight = Width - pad; }
                    var r = new RectangleF(x, cyChip, Math.Min(sz.Width + S(30), rowRight - x), S(24));
                    bool on = IsSel(n.Id);
                    Chip(g, r, label, chipF, on, n.Up ? Theme.Good : n.Disabled ? Theme.Bad : Theme.Muted);
                    nicRects.Add(new KeyValuePair<RectangleF, string>(r, n.Id));
                    x = r.Right + S(6);
                    chipsBottom = r.Bottom;
                }
                if (!Compact)
                    using (var hb = new SolidBrush(Theme.Muted))
                    {
                        string hint = selIds.Count > 1 ? selIds.Count + " charts  ·  click an adapter to add or remove it (up to " + MaxCharts + ")"
                                                       : "Click more adapters to compare them side by side (up to " + MaxCharts + ")";
                        g.DrawString(hint, small, hb, pad, chipsBottom + S(4));
                        chipsBottom += S(18);
                    }

                gridPlots.Clear();
                gridEnable.Clear();
                if (!Compact && selIds.Count > 1)
                {
                    DrawGrid(g, small, chipF, pad, W);
                    return;
                }

                var cur = Current;
                if (cur == null)
                {
                    using (var f = Theme.Font(10f))
                    using (var b = new SolidBrush(Theme.Muted))
                    {
                        string s = "Select an adapter to see its live throughput";
                        var sz = g.MeasureString(s, f);
                        g.DrawString(s, f, b, (Width - sz.Width) / 2, Height / 2f);
                    }
                    return;
                }

                enableRect = RectangleF.Empty;
                if (cur.Disabled)
                {
                    float cy = Compact ? Height / 2f - S(30) : chipsBottom + S(60);
                    using (var f = Theme.SemiBold(11f))
                    using (var f2 = Theme.Font(9f))
                    using (var tb = new SolidBrush(Theme.Text))
                    using (var mb = new SolidBrush(Theme.Muted))
                    {
                        string t1 = cur.Name + " is turned off";
                        string t2 = (cur.Desc ?? "") + "  -  enable it to use it and see its traffic. Windows will ask for administrator approval.";
                        var s1 = g.MeasureString(t1, f);
                        var s2 = g.MeasureString(t2, f2);
                        g.DrawString(t1, f, tb, (Width - s1.Width) / 2, cy);
                        g.DrawString(t2, f2, mb, Math.Max(pad, (Width - s2.Width) / 2), cy + S(24));
                        enableRect = new RectangleF(Width / 2f - S(70), cy + S(52), S(140), S(32));
                        bool hov = enableRect.Contains(mouse);
                        using (var bp = Theme.RoundRect(enableRect, S(6)))
                        using (var bb = new SolidBrush(Enabling ? Theme.Surface2 : hov ? Theme.AccentHover : Theme.Accent))
                            g.FillPath(bb, bp);
                        string bt = Enabling ? "Enabling..." : "Enable adapter";
                        var bs = g.MeasureString(bt, f);
                        using (var btb = new SolidBrush(Enabling ? Theme.Muted : Theme.Bg))
                            g.DrawString(bt, f, btb, enableRect.X + (enableRect.Width - bs.Width) / 2, enableRect.Y + (enableRect.Height - bs.Height) / 2);
                    }
                    return;
                }

                // ---- stats over the window
                var now = DateTime.Now;
                var vis = cur.Hist.Where(s => s.T >= now.AddSeconds(-windowSec - 1)).ToList();
                var last = cur.Hist.LastOrDefault();
                double dNow = last != null ? last.Down : 0, uNow = last != null ? last.Up : 0;
                double dPeak = vis.Count > 0 ? vis.Max(s => s.Down) : 0, uPeak = vis.Count > 0 ? vis.Max(s => s.Up) : 0;
                double dAvg = vis.Count > 0 ? vis.Average(s => s.Down) : 0, uAvg = vis.Count > 0 ? vis.Average(s => s.Up) : 0;
                string win = WindowNames[Array.IndexOf(Windows, windowSec)];

                float ty = Compact ? S(38) : chipsBottom + S(8), th = S(66), tg = S(8);
                var tiles = new[]
                {
                    new[] { "Download", Rate(dNow), cur.Speed > 0 ? (dNow / cur.Speed * 100).ToString(dNow / cur.Speed < 0.1 ? "0.0" : "0") + "% of link" : "" },
                    new[] { "Upload", Rate(uNow), cur.Speed > 0 ? (uNow / cur.Speed * 100).ToString(uNow / cur.Speed < 0.1 ? "0.0" : "0") + "% of link" : "" },
                    new[] { "Peak (" + win + ")", "↓ " + Rate(dPeak), "↑ " + Rate(uPeak) },
                    new[] { "Average (" + win + ")", "↓ " + Rate(dAvg), "↑ " + Rate(uAvg) },
                    new[] { "Data since app opened", "↓ " + Bytes(cur.LastRx - cur.StartRx), "↑ " + Bytes(cur.LastTx - cur.StartTx) },
                    new[] { "Adapter link speed", cur.Speed > 0 ? Rate(cur.Speed) : "-", cur.Desc ?? "" }
                };
                Color[] accents = { DownCol, UpCol, Theme.Purple, Theme.Warn, Theme.Accent, Theme.Muted };
                int tc = W > S(900) ? 6 : 3;
                int rows = Compact ? 0 : (tiles.Length + tc - 1) / tc;
                float tw = (W - tg * (tc - 1)) / tc;
                using (var lf = Theme.Font(7.5f))
                using (var bigF = Theme.SemiBold(15f))
                using (var midF = Theme.SemiBold(11f))
                {
                    for (int i = 0; i < (Compact ? 0 : tiles.Length); i++)
                    {
                        var r = new RectangleF(pad + (i % tc) * (tw + tg), ty + (i / tc) * (th + tg), tw, th);
                        using (var path = Theme.RoundRect(r, S(8)))
                        {
                            using (var b = new SolidBrush(Theme.Surface2)) g.FillPath(b, path);
                            using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
                        }
                        using (var ab = new SolidBrush(accents[i])) g.FillRectangle(ab, r.X + S(1), r.Y + S(10), S(3), r.Height - S(20));
                        var tf = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
                        using (var mb = new SolidBrush(Theme.Muted)) g.DrawString(tiles[i][0].ToUpperInvariant(), lf, mb, new RectangleF(r.X + S(14), r.Y + S(8), r.Width - S(20), S(14)), tf);
                        bool big = i < 2;
                        using (var vb = new SolidBrush(i < 2 ? accents[i] : Theme.Text))
                            g.DrawString(tiles[i][1], big ? bigF : midF, vb, new RectangleF(r.X + S(13), r.Y + S(22), r.Width - S(20), S(26)), tf);
                        using (var sb = new SolidBrush(i >= 2 && i <= 4 ? Theme.Text : Theme.Muted))
                            g.DrawString(tiles[i][2], i >= 2 && i <= 4 ? midF : small, sb, new RectangleF(r.X + S(14), r.Y + (big || i == 5 ? S(46) : S(42)), r.Width - S(20), S(20)), tf);
                    }
                }

                // ---- chart
                float top = Compact ? S(30) : ty + rows * (th + tg) + S(30);
                plot = new RectangleF(pad + S(46), top, W - S(56), Height - top - S(24));
                if (plot.Height < S(40)) return;
                using (var bg = new SolidBrush(Color.FromArgb(10, 12, 18))) g.FillRectangle(bg, plot);

                // legend
                float lx = plot.Left;
                var legend = new List<KeyValuePair<string, Color>> { new KeyValuePair<string, Color>("Download " + Rate(dNow), DownCol), new KeyValuePair<string, Color>("Upload " + Rate(uNow), UpCol) };
                if (Compact) legend.Add(new KeyValuePair<string, Color>("Peak ↓ " + Rate(dPeak) + "  ↑ " + Rate(uPeak), Theme.Purple));
                lx = Compact ? pad : lx;
                foreach (var it in legend)
                {
                    if (Compact && lx + g.MeasureString(it.Key, chipF).Width + S(12) > wx) break;
                    using (var b = new SolidBrush(it.Value)) g.FillEllipse(b, lx, top - S(19), S(8), S(8));
                    using (var tb = new SolidBrush(Theme.Text)) g.DrawString(it.Key, chipF, tb, lx + S(12), top - S(23));
                    lx += g.MeasureString(it.Key, chipF).Width + S(28);
                }
                if (!Compact)
                using (var mb = new SolidBrush(Theme.Muted))
                {
                    string note = "Real traffic through " + cur.Name + ", sampled every second";
                    var nsz = g.MeasureString(note, small);
                    g.DrawString(note, small, mb, plot.Right - nsz.Width, top - S(20));
                }

                double maxV = Math.Max(1e5, Math.Max(dPeak, uPeak) * 1.15);
                double raw = maxV / 4, mag = Math.Pow(10, Math.Floor(Math.Log10(raw))), nrm = raw / mag;
                double step = (nrm <= 1 ? 1 : nrm <= 2 ? 2 : nrm <= 5 ? 5 : 10) * mag;
                maxV = Math.Ceiling(maxV / step) * step;

                Func<DateTime, float> X = tm => plot.Right - (float)((now - tm).TotalSeconds / windowSec) * plot.Width;
                Func<double, float> Y = v => plot.Bottom - (float)(Math.Min(v, maxV) / maxV) * plot.Height;

                using (var gridP = new Pen(Theme.GridLine))
                using (var mb = new SolidBrush(Theme.Muted))
                {
                    for (double v = 0; v <= maxV + 1; v += step)
                    {
                        float y = Y(v);
                        g.DrawLine(gridP, plot.Left, y, plot.Right, y);
                        string s = Axis(v);
                        var sz = g.MeasureString(s, small);
                        g.DrawString(s, small, mb, plot.Left - sz.Width - S(4), y - sz.Height / 2);
                    }
                    if (!Compact) g.DrawString("bps", small, mb, pad, plot.Top - S(20));
                    int tstep = windowSec <= 60 ? 10 : windowSec <= 300 ? 60 : 180;
                    for (int sec = 0; sec <= windowSec; sec += tstep)
                    {
                        float xx = plot.Right - (float)sec / windowSec * plot.Width;
                        g.DrawLine(gridP, xx, plot.Top, xx, plot.Bottom);
                        string s = sec == 0 ? "now" : sec >= 60 ? "-" + (sec / 60) + "m" : "-" + sec + "s";
                        var sz = g.MeasureString(s, small);
                        g.DrawString(s, small, mb, Math.Max(plot.Left, xx - sz.Width / 2), plot.Bottom + S(4));
                    }
                }

                if (vis.Count >= 2)
                {
                    g.SetClip(plot);
                    var dp = vis.Select(s => new PointF(X(s.T), Y(s.Down))).ToArray();
                    var upPts = vis.Select(s => new PointF(X(s.T), Y(s.Up))).ToArray();
                    Area(g, dp, DownCol, S(2f));
                    Area(g, upPts, UpCol, S(1.7f));
                    g.ResetClip();
                }
                else
                {
                    using (var mb = new SolidBrush(Theme.Muted))
                    {
                        string s = "Collecting samples...";
                        var sz = g.MeasureString(s, chipF);
                        g.DrawString(s, chipF, mb, plot.Left + (plot.Width - sz.Width) / 2, plot.Top + (plot.Height - sz.Height) / 2);
                    }
                }
                using (var bp = new Pen(Theme.Border)) g.DrawRectangle(bp, plot.X, plot.Y, plot.Width, plot.Height);

                // crosshair
                if (plot.Contains(mouse) && vis.Count > 0)
                {
                    var near = vis.OrderBy(q => Math.Abs(X(q.T) - mouse.X)).First();
                    float xx = X(near.T);
                    using (var p = new Pen(Theme.Alpha(Theme.Text, 90))) g.DrawLine(p, xx, plot.Top, xx, plot.Bottom);
                    using (var b = new SolidBrush(DownCol)) g.FillEllipse(b, xx - S(3.5f), Y(near.Down) - S(3.5f), S(7), S(7));
                    using (var b = new SolidBrush(UpCol)) g.FillEllipse(b, xx - S(3.5f), Y(near.Up) - S(3.5f), S(7), S(7));
                    string s = string.Format("{0:HH:mm:ss}    ↓ {1}    ↑ {2}", near.T, Rate(near.Down), Rate(near.Up));
                    using (var f = Theme.Font(8.5f))
                    {
                        var sz = g.MeasureString(s, f);
                        float tx = Math.Min(Math.Max(plot.Left + S(4), xx - sz.Width / 2), plot.Right - sz.Width - S(14));
                        var r = new RectangleF(tx, plot.Top + S(6), sz.Width + S(10), sz.Height + S(6));
                        using (var path = Theme.RoundRect(r, S(5)))
                        using (var b = new SolidBrush(Color.FromArgb(235, 12, 14, 19)))
                        using (var bp = new Pen(Theme.Border))
                        {
                            g.FillPath(b, path);
                            g.DrawPath(bp, path);
                        }
                        using (var tb = new SolidBrush(Theme.Text)) g.DrawString(s, f, tb, r.X + S(5), r.Y + S(3));
                    }
                }
            }
        }

        // ---------------------------------------------------------------- grid of charts

        private void DrawGrid(Graphics g, Font small, Font chipF, float pad, float W)
        {
            var cells = new List<Nic>();
            foreach (var id in selIds) { Nic n; if (nics.TryGetValue(id, out n)) cells.Add(n); }
            if (cells.Count == 0) return;
            int cnt = cells.Count;
            int cols = cnt <= 2 ? cnt : cnt <= 4 ? 2 : 3;
            int rows = (cnt + cols - 1) / cols;
            float top = chipsBottom + S(6), gap = S(8);
            float cw = (W - gap * (cols - 1)) / cols;
            float ch = (Height - top - pad - gap * (rows - 1)) / rows;
            if (ch < S(70)) return;
            var now = DateTime.Now;
            for (int i = 0; i < cnt; i++)
            {
                var r = new RectangleF(pad + (i % cols) * (cw + gap), top + (i / cols) * (ch + gap), cw, ch);
                DrawCell(g, small, chipF, r, cells[i], now);
            }
        }

        private void DrawCell(Graphics g, Font small, Font chipF, RectangleF r, Nic n, DateTime now)
        {
            bool hov = r.Contains(mouse);
            using (var path = Theme.RoundRect(r, S(8)))
            {
                using (var b = new SolidBrush(Theme.Surface2)) g.FillPath(b, path);
                using (var p = new Pen(hov ? Theme.Alpha(Theme.Accent, 160) : Theme.Border)) g.DrawPath(p, path);
            }
            var vis = n.Hist.Where(s => s.T >= now.AddSeconds(-windowSec - 1)).ToList();
            var last = n.Hist.LastOrDefault();
            double dNow = last != null ? last.Down : 0, uNow = last != null ? last.Up : 0;
            double dPeak = vis.Count > 0 ? vis.Max(s => s.Down) : 0, uPeak = vis.Count > 0 ? vis.Max(s => s.Up) : 0;
            var fmt = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };

            // header: state dot, name, live values on the right
            using (var nameF = Theme.SemiBold(9.5f))
            using (var valF = Theme.SemiBold(10f))
            using (var tb = new SolidBrush(Theme.Text))
            using (var mb = new SolidBrush(Theme.Muted))
            {
                Color dot = n.Up ? Theme.Good : n.Disabled ? Theme.Bad : Theme.Muted;
                using (var db = new SolidBrush(dot)) g.FillEllipse(db, r.X + S(10), r.Y + S(13), S(7), S(7));
                string dl = "↓ " + Rate(dNow), ul = "↑ " + Rate(uNow);
                float uw = g.MeasureString(ul, valF).Width, dw = g.MeasureString(dl, valF).Width;
                float vx = r.Right - S(10) - uw;
                if (!n.Disabled)
                {
                    using (var ub = new SolidBrush(UpCol)) g.DrawString(ul, valF, ub, vx, r.Y + S(7));
                    using (var dbr = new SolidBrush(DownCol)) g.DrawString(dl, valF, dbr, vx - S(10) - dw, r.Y + S(7));
                }
                float nameRight = n.Disabled ? r.Right - S(10) : vx - S(16) - dw;
                g.DrawString(n.Name, nameF, tb, new RectangleF(r.X + S(22), r.Y + S(7), Math.Max(S(20), nameRight - r.X - S(22)), S(20)), fmt);
                string sub = n.Disabled ? "Turned off" : (TypeName(n.Type) + (n.Speed > 0 ? "  ·  link " + Rate(n.Speed) : "") +
                             "  ·  peak ↓ " + Rate(dPeak) + "  ↑ " + Rate(uPeak));
                g.DrawString(sub, small, mb, new RectangleF(r.X + S(22), r.Y + S(27), r.Width - S(32), S(16)), fmt);
            }

            if (n.Disabled)
            {
                var er = new RectangleF(r.X + r.Width / 2 - S(60), r.Y + r.Height / 2 - S(4), S(120), S(28));
                bool eh = er.Contains(mouse);
                using (var bp = Theme.RoundRect(er, S(6)))
                using (var bb = new SolidBrush(Enabling ? Theme.Surface : eh ? Theme.AccentHover : Theme.Accent))
                    g.FillPath(bb, bp);
                string bt = Enabling ? "Enabling..." : "Enable adapter";
                var bs = g.MeasureString(bt, chipF);
                using (var btb = new SolidBrush(Enabling ? Theme.Muted : Theme.Bg))
                    g.DrawString(bt, chipF, btb, er.X + (er.Width - bs.Width) / 2, er.Y + (er.Height - bs.Height) / 2);
                gridEnable.Add(new KeyValuePair<RectangleF, Nic>(er, n));
                return;
            }

            var pr = new RectangleF(r.X + S(44), r.Y + S(48), r.Width - S(54), r.Height - S(48) - S(22));
            if (pr.Height < S(24) || pr.Width < S(60)) return;
            gridPlots.Add(pr);
            using (var bg = new SolidBrush(Color.FromArgb(10, 12, 18))) g.FillRectangle(bg, pr);

            double maxV = Math.Max(1e5, Math.Max(dPeak, uPeak) * 1.15);
            double raw = maxV / 2, mag = Math.Pow(10, Math.Floor(Math.Log10(raw))), nrm = raw / mag;
            double step = (nrm <= 1 ? 1 : nrm <= 2 ? 2 : nrm <= 5 ? 5 : 10) * mag;
            maxV = Math.Ceiling(maxV / step) * step;
            Func<DateTime, float> X = tm => pr.Right - (float)((now - tm).TotalSeconds / windowSec) * pr.Width;
            Func<double, float> Y = v => pr.Bottom - (float)(Math.Min(v, maxV) / maxV) * pr.Height;
            using (var gridP = new Pen(Theme.GridLine))
            using (var mb = new SolidBrush(Theme.Muted))
            {
                for (double v = 0; v <= maxV + 1; v += step)
                {
                    float y = Y(v);
                    g.DrawLine(gridP, pr.Left, y, pr.Right, y);
                    string s = Axis(v);
                    var sz = g.MeasureString(s, small);
                    g.DrawString(s, small, mb, pr.Left - sz.Width - S(3), y - sz.Height / 2);
                }
                string wl = "-" + WindowNames[Array.IndexOf(Windows, windowSec)];
                g.DrawString(wl, small, mb, pr.Left, pr.Bottom + S(3));
                var nsz = g.MeasureString("now", small);
                g.DrawString("now", small, mb, pr.Right - nsz.Width, pr.Bottom + S(3));
            }
            if (vis.Count >= 2)
            {
                var keep = plot;
                plot = pr;                                  // Area() fills down to plot.Bottom
                g.SetClip(pr);
                Area(g, vis.Select(s => new PointF(X(s.T), Y(s.Down))).ToArray(), DownCol, S(1.7f));
                Area(g, vis.Select(s => new PointF(X(s.T), Y(s.Up))).ToArray(), UpCol, S(1.4f));
                g.ResetClip();
                plot = keep;
            }
            using (var bp = new Pen(Theme.Border)) g.DrawRectangle(bp, pr.X, pr.Y, pr.Width, pr.Height);

            if (pr.Contains(mouse) && vis.Count > 0)
            {
                var near = vis.OrderBy(q => Math.Abs(X(q.T) - mouse.X)).First();
                float xx = X(near.T);
                using (var p = new Pen(Theme.Alpha(Theme.Text, 90))) g.DrawLine(p, xx, pr.Top, xx, pr.Bottom);
                string s = string.Format("{0:HH:mm:ss}  ↓ {1}  ↑ {2}", near.T, Rate(near.Down), Rate(near.Up));
                var sz = g.MeasureString(s, small);
                float tx = Math.Min(Math.Max(pr.Left + S(2), xx - sz.Width / 2), pr.Right - sz.Width - S(10));
                var tr = new RectangleF(tx, pr.Top + S(4), sz.Width + S(8), sz.Height + S(4));
                using (var tp = Theme.RoundRect(tr, S(4)))
                using (var tbg = new SolidBrush(Color.FromArgb(235, 12, 14, 19)))
                using (var tpen = new Pen(Theme.Border)) { g.FillPath(tbg, tp); g.DrawPath(tpen, tp); }
                using (var tt = new SolidBrush(Theme.Text)) g.DrawString(s, small, tt, tr.X + S(4), tr.Y + S(2));
            }
        }

        private void Area(Graphics g, PointF[] pts, Color c, float width)
        {
            var poly = new List<PointF>(pts);
            poly.Add(new PointF(pts[pts.Length - 1].X, plot.Bottom));
            poly.Add(new PointF(pts[0].X, plot.Bottom));
            using (var br = new LinearGradientBrush(plot, Theme.Alpha(c, 80), Theme.Alpha(c, 5), LinearGradientMode.Vertical))
                g.FillPolygon(br, poly.ToArray());
            using (var p = new Pen(c, width) { LineJoin = LineJoin.Round }) g.DrawLines(p, pts);
        }

        private void Chip(Graphics g, RectangleF r, string text, Font f, bool on, Color? dot)
        {
            bool hov = r.Contains(mouse);
            using (var path = Theme.RoundRect(r, S(12)))
            {
                using (var b = new SolidBrush(on ? Theme.Selection : hov ? Theme.Hover : Theme.Surface2)) g.FillPath(b, path);
                using (var p = new Pen(on ? Theme.Accent : Theme.Border)) g.DrawPath(p, path);
            }
            float tx = r.X + S(8);
            if (dot.HasValue)
            {
                using (var b = new SolidBrush(dot.Value)) g.FillEllipse(b, r.X + S(10), r.Y + r.Height / 2 - S(3.5f), S(7), S(7));
                tx = r.X + S(22);
            }
            var sz = g.MeasureString(text, f);
            using (var b = new SolidBrush(on ? Theme.Accent : Theme.Text)) g.DrawString(text, f, b, tx, r.Y + (r.Height - sz.Height) / 2);
        }
    }
}
