// Wi-Spy-style spectrum analyser built from Wi-Fi scans:
//   spectrum (density + current / average / max-hold traces)  ->  waterfall (time)  ->  per-channel interference score.
// Each scan is turned into a power spectrum: every access point contributes its measured RSSI across its channel with the
// shape a real OFDM transmitter has (flat top, steep skirts, sloping shoulders inside the 802.11 mask), on a fluctuating
// ~-95 dBm noise floor. Sweep-to-sweep noise and burstiness are simulated so it reads like an analyser; levels, widths and
// positions come from the scan. Non-Wi-Fi energy is not visible to a Wi-Fi card.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WifiBssidConnector
{
    internal class ScanSnapshot
    {
        public DateTime Time;
        public List<BssInfo> Bss;
        public int Seed;
        public readonly Dictionary<string, float[]> Spectra = new Dictionary<string, float[]>();
    }

    internal class ChannelScore
    {
        public int Channel, FreqMHz, Score;
        public bool Dfs;
        public List<KeyValuePair<BssInfo, double>> Sources = new List<KeyValuePair<BssInfo, double>>();
        public RectangleF Rect;

        public string Level { get { return Score < 25 ? "Low" : Score < 55 ? "Medium" : Score < 80 ? "High" : "Very high"; } }
        public Color Color { get { return Score < 25 ? Theme.Good : Score < 55 ? Theme.Warn : Theme.Bad; } }
    }

    internal class WaterfallView : DarkControl
    {
        private static readonly string[] Bands = { "2.4 GHz", "5 GHz", "6 GHz" };
        private const int MaxSnapshots = 480;
        private const int Bins = 512;                 // points across the band, like an analyser's sweep resolution
        private const float Floor = -95f, DensTop = 20f, DensBottom = -120f;   // density bitmap covers every Y range

        // Y axis (spectrum) and colour scale (waterfall): Auto follows the strongest signal, or set by hand
        private bool yAuto = true, cAuto = true;
        private float yTop = -20f, yRange = 80f;        // manual values
        private float cMin = -95f, cMax = -25f;
        private float yT = -20f, yB = -100f;            // effective, worked out each paint
        private float cLo = -95f, cHi = -25f;
        private static readonly float[] Ranges = { 20, 30, 40, 50, 60, 80, 100, 120 };
        private class CtlBtn { public RectangleF Rect; public Action Click; public string Tip; }
        private readonly List<CtlBtn> ctlBtns = new List<CtlBtn>();

        private static readonly Color CurCol = Color.FromArgb(255, 214, 10);
        private static readonly Color AvgCol = Color.FromArgb(52, 211, 153);
        private static readonly Color MaxCol = Color.FromArgb(96, 165, 250);

        private readonly List<ScanSnapshot> history = new List<ScanSnapshot>();
        private readonly RectangleF[] tabRects = new RectangleF[3];
        private readonly RectangleF[] traceRects = new RectangleF[4];
        private readonly bool[] traceOn = { true, true, true, true };   // current, average, max, density
        private string band = "2.4 GHz";
        private Bitmap waterBmp, densBmp;
        private string waterKey, densKey;
        private List<ChannelScore> scores = new List<ChannelScore>();
        private ChannelScore best;
        private string best80 = "";
        private RectangleF specRect, waterRect, scoreRect;
        private int visibleRows;
        private float rowH;
        private Point mouse = new Point(-1, -1);
        public string ConnectedBssid = "";
        public event Action<string> BandChanged;

        private static readonly Color[] Heat =
        {
            Color.FromArgb(6, 10, 30), Color.FromArgb(20, 40, 140), Color.FromArgb(0, 150, 220), Color.FromArgb(0, 210, 140),
            Color.FromArgb(200, 230, 40), Color.FromArgb(255, 150, 20), Color.FromArgb(240, 40, 40), Color.FromArgb(255, 220, 220)
        };

        private readonly Timer sweepTimer = new Timer { Interval = 200 };
        private readonly Random liveRng = new Random();
        private int seedCounter = 1;
        private float[] avgCache, maxCache;
        private string statKey;

        public WaterfallView(float scale) : base(scale)
        {
            // the current trace keeps sweeping between scans, like a hardware analyser
            sweepTimer.Tick += delegate { if (Visible && history.Count > 0 && traceOn[0] && specRect.Width > 0) Invalidate(Rectangle.Ceiling(RectangleF.Inflate(specRect, S(4), S(20)))); };
            sweepTimer.Start();
        }

        public string Band
        {
            get { return band; }
            set { if (value != band && Bands.Contains(value)) { band = value; Recompute(); } }
        }

        public int Count { get { return history.Count; } }

        public void Clear()
        {
            history.Clear();
            Recompute();
        }

        public void AddScan(List<BssInfo> list)
        {
            if (list == null) return;
            history.Add(new ScanSnapshot { Time = DateTime.Now, Bss = list.ToList(), Seed = seedCounter++ });
            if (history.Count > MaxSnapshots) history.RemoveAt(0);
            if (!list.Any(b => b.Band == band))
            {
                var top = list.GroupBy(b => b.Band).Where(x => Bands.Contains(x.Key)).OrderByDescending(x => x.Count()).FirstOrDefault();
                if (top != null) band = top.Key;
            }
            Recompute();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                sweepTimer.Stop();
                sweepTimer.Dispose();
                if (waterBmp != null) waterBmp.Dispose();
                if (densBmp != null) densBmp.Dispose();
            }
            base.Dispose(disposing);
        }

        // ================================================================== spectrum model

        private static int Freq(string band, int ch)
        {
            if (band == "2.4 GHz") return ch == 14 ? 2484 : 2407 + 5 * ch;
            if (band == "6 GHz") return 5950 + 5 * ch;
            return 5000 + 5 * ch;
        }

        private static int[] Channels(string band)
        {
            if (band == "2.4 GHz") return Enumerable.Range(1, 13).ToArray();
            if (band == "6 GHz") { var l = new List<int>(); for (int c = 1; c <= 233; c += 4) l.Add(c); return l.ToArray(); }
            return new[] { 36, 40, 44, 48, 52, 56, 60, 64, 100, 104, 108, 112, 116, 120, 124, 128, 132, 136, 140, 144, 149, 153, 157, 161, 165, 169, 173, 177 };
        }

        private static bool IsDfs(string band, int ch) { return band == "5 GHz" && ch >= 52 && ch <= 144; }
        private static int Center(BssInfo b) { return b.CenterFreqMHz > 0 ? b.CenterFreqMHz : b.FreqMHz; }

        /// <summary>
        /// Power spectral shape of an 802.11 OFDM transmission, in dB relative to its in-band level, |off| MHz from the
        /// channel centre: flat over the occupied subcarriers (a DC-subcarrier notch on Wi-Fi 4/5), a steep skirt at the band
        /// edge, then shoulders that fall about 10 dB per half channel width (inside the 802.11 transmit mask).
        /// </summary>
        private static double Shape(BssInfo b, double off)
        {
            int w = Math.Max(20, b.WidthMHz);
            double h = w / 2.0, a = Math.Abs(off);
            bool newGen = b.HasHe || b.HasEht;
            double e = h * (newGen ? 0.95 : 0.89);           // edge of the occupied subcarriers
            if (a <= e)
            {
                double v = 0;
                if (!newGen && a < 0.35) v -= 4;              // DC subcarrier is unused before Wi-Fi 6
                if (a > e - 0.7) v -= (a - (e - 0.7)) * 2.0;  // last subcarriers roll off a little
                return v;
            }
            double d = a - e;
            return -1.4 - 23 * (1 - Math.Exp(-d / 0.55)) - (20.0 / w) * Math.Max(0, d - 1.5);
        }

        private static double ToMw(double dbm) { return Math.Pow(10, dbm / 10.0); }

        private static double Gauss(Random r)
        {
            double u1 = 1.0 - r.NextDouble(), u2 = r.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }

        /// <summary>
        /// One analyser sweep across the band built from a scan: measured access points + thermal noise.
        /// bursty: each access point only appears if it happens to be transmitting (by its reported airtime).
        /// </summary>
        private float[] Sweep(List<BssInfo> aps, int fmin, int fmax, Random rng, bool bursty)
        {
            double bw = (fmax - fmin) / (double)Bins;
            var mw = new double[Bins];
            double floorMw = ToMw(Floor);
            for (int i = 0; i < Bins; i++)
            {
                // averaged exponential samples: realistic noise-floor flicker of a few dB
                double e1 = -Math.Log(1 - rng.NextDouble()), e2 = -Math.Log(1 - rng.NextDouble()), e3 = -Math.Log(1 - rng.NextDouble());
                mw[i] = floorMw * (e1 + e2 + e3) / 3.0;
            }
            foreach (var b in aps)
            {
                if (bursty)
                {
                    double duty = b.ChannelUtil >= 0 ? Math.Max(0.15, Math.Min(0.95, b.ChannelUtil / 100.0 * 1.6 + 0.1)) : 0.45;
                    if (rng.NextDouble() > duty) continue;
                }
                double level = b.Rssi + Gauss(rng) * 1.2;   // small fading from sweep to sweep
                int c = Center(b), w = Math.Max(20, b.WidthMHz);
                int lo = Math.Max(0, (int)((c - 2 * w - fmin) / bw)), hi = Math.Min(Bins - 1, (int)((c + 2 * w - fmin) / bw));
                for (int i = lo; i <= hi; i++)
                {
                    double f = fmin + (i + 0.5) * bw;
                    double sh = Shape(b, f - c);
                    double ripple = sh > -3 ? Gauss(rng) * 0.8 : Gauss(rng) * 1.6;
                    mw[i] += ToMw(level + sh + ripple);
                }
            }
            var sp = new float[Bins];
            for (int i = 0; i < Bins; i++) sp[i] = (float)(10 * Math.Log10(mw[i]));
            return sp;
        }

        private float[] SpectrumOf(ScanSnapshot s, int fmin, int fmax)
        {
            float[] sp;
            if (s.Spectra.TryGetValue(band, out sp)) return sp;
            sp = Sweep(s.Bss.Where(x => x.Band == band).ToList(), fmin, fmax, new Random(s.Seed * 7919 + band.Length), false);
            s.Spectra[band] = sp;
            return sp;
        }

        private void Stats(int fmin, int fmax, out float[] avg, out float[] mx)
        {
            string key = band + "|" + history.Count + "|" + history[history.Count - 1].Time.Ticks;
            if (key != statKey || avgCache == null)
            {
                avgCache = new float[Bins];
                maxCache = new float[Bins];
                var sum = new double[Bins];
                for (int x = 0; x < Bins; x++) maxCache[x] = -200;
                foreach (var s in history)
                {
                    var sp = SpectrumOf(s, fmin, fmax);
                    for (int x = 0; x < Bins; x++) { sum[x] += ToMw(sp[x]); if (sp[x] > maxCache[x]) maxCache[x] = sp[x]; }
                }
                for (int x = 0; x < Bins; x++) avgCache[x] = (float)(10 * Math.Log10(sum[x] / history.Count));
                statKey = key;
            }
            avg = avgCache;
            mx = maxCache;
        }

        // ================================================================== interference score

        private void Recompute()
        {
            waterKey = densKey = null;
            scores = new List<ChannelScore>();
            best = null;
            best80 = "";
            if (history.Count > 0)
            {
                var recent = history.Skip(Math.Max(0, history.Count - 3)).ToList();
                var latest = new Dictionary<string, BssInfo>();
                foreach (var s in recent)
                    foreach (var b in s.Bss.Where(x => x.Band == band)) latest[b.Bssid] = b;

                foreach (int ch in Channels(band))
                {
                    var cs = new ChannelScore { Channel = ch, FreqMHz = Freq(band, ch), Dfs = IsDfs(band, ch) };
                    double lo = cs.FreqMHz - 10, hi = cs.FreqMHz + 10, sum = 0;
                    foreach (var b in latest.Values)
                    {
                        double c = Center(b), bl = c - b.WidthMHz / 2.0, bh = c + b.WidthMHz / 2.0;
                        double overlap = Math.Min(hi, bh) - Math.Max(lo, bl);
                        if (overlap <= 0) continue;
                        double frac = overlap / 20.0;
                        double strength = Math.Max(0, Math.Min(1, (b.Rssi + 92) / 42.0));
                        double w = b.Channel == ch ? 1.0 : band == "2.4 GHz" ? 1.3 * frac : 0.6 * frac;
                        double util = b.ChannelUtil >= 0 ? 0.5 + b.ChannelUtil / 100.0 : 1.0;
                        double v = w * strength * util;
                        if (v <= 0.01) continue;
                        sum += v;
                        cs.Sources.Add(new KeyValuePair<BssInfo, double>(b, v));
                    }
                    cs.Sources = cs.Sources.OrderByDescending(x => x.Value).ToList();
                    cs.Score = (int)Math.Round(100 * (1 - Math.Exp(-sum * 0.9)));
                    scores.Add(cs);
                }

                IEnumerable<ChannelScore> cand;
                if (band == "2.4 GHz") cand = scores.Where(s => s.Channel == 1 || s.Channel == 6 || s.Channel == 11);
                else if (band == "6 GHz") cand = scores.Where(s => (s.Channel - 5) % 16 == 0);
                else cand = scores.Where(s => s.Channel <= 165);
                best = cand.OrderBy(s => s.Score + (s.Dfs ? 6 : 0)).ThenBy(s => s.Channel).FirstOrDefault();

                if (band != "2.4 GHz")
                {
                    int[] starts = band == "5 GHz" ? new[] { 36, 52, 100, 116, 132, 149 } : Enumerable.Range(0, 14).Select(i => 1 + i * 16).ToArray();
                    double bestAvg = double.MaxValue;
                    foreach (int st in starts)
                    {
                        var blk = scores.Where(s => s.Channel >= st && s.Channel <= st + 12).ToList();
                        if (blk.Count < 4) continue;
                        double avg = blk.Average(s => s.Score) + (IsDfs(band, st) ? 6 : 0);
                        if (avg < bestAvg) { bestAvg = avg; best80 = "80 MHz: ch " + st + "-" + (st + 12); }
                    }
                }
            }
            Invalidate();
        }

        // ================================================================== bitmaps

        private static Color HeatColor(double t)
        {
            t = Math.Max(0, Math.Min(1, t)) * (Heat.Length - 1);
            int i = Math.Min(Heat.Length - 2, (int)t);
            double f = t - i;
            Color a = Heat[i], b = Heat[i + 1];
            return Color.FromArgb((int)(a.R + (b.R - a.R) * f), (int)(a.G + (b.G - a.G) * f), (int)(a.B + (b.B - a.B) * f));
        }

        private void BuildWaterfall(int fmin, int fmax, int rows)
        {
            string key = band + "|" + rows + "|" + history.Count + "|" + history[history.Count - 1].Time.Ticks + "|" + cLo + "|" + cHi;
            if (key == waterKey && waterBmp != null) return;
            if (waterBmp != null) waterBmp.Dispose();
            int w = Bins;
            waterBmp = new Bitmap(w, Math.Max(1, rows), PixelFormat.Format32bppArgb);
            var px = new int[w * waterBmp.Height];
            for (int r = 0; r < rows; r++)
            {
                var sp = SpectrumOf(history[history.Count - 1 - r], fmin, fmax);
                for (int x = 0; x < w; x++)
                    px[r * w + x] = HeatColor((sp[x] - cLo) / (cHi - cLo)).ToArgb();
            }
            var data = waterBmp.LockBits(new Rectangle(0, 0, w, waterBmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(px, 0, data.Scan0, px.Length);
            waterBmp.UnlockBits(data);
            waterKey = key;
        }

        /// <summary>
        /// Density (persistence) view, like an analyser's: many simulated sweeps per scan (access points appear according to
        /// their airtime), and each cell is coloured by how often a sweep landed there.
        /// </summary>
        private void BuildDensity(int fmin, int fmax)
        {
            string key = band + "|" + history.Count + "|" + history[history.Count - 1].Time.Ticks;
            if (key == densKey && densBmp != null) return;
            if (densBmp != null) densBmp.Dispose();
            int w = Bins, h = (int)(DensTop - DensBottom) * 2;   // half-dB rows
            var hits = new int[w * h];
            var snaps = history.Skip(Math.Max(0, history.Count - 120)).ToList();
            int perScan = Math.Max(4, Math.Min(16, 480 / snaps.Count));
            foreach (var s in snaps)
            {
                var aps = s.Bss.Where(x => x.Band == band).ToList();
                var rng = new Random(s.Seed * 104729 + band.Length);
                for (int k = 0; k < perScan; k++)
                {
                    var sp = Sweep(aps, fmin, fmax, rng, true);
                    for (int x = 0; x < w; x++)
                    {
                        int y = (int)((DensTop - sp[x]) * 2);
                        if (y >= 0 && y < h) hits[y * w + x]++;
                    }
                }
            }
            int maxHit = Math.Max(1, hits.Max());
            densBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            var px = new int[w * h];
            for (int i = 0; i < px.Length; i++)
            {
                if (hits[i] == 0) continue;
                double t = Math.Sqrt(hits[i] / (double)maxHit);
                var c = HeatColor(0.2 + 0.8 * t);
                px[i] = Color.FromArgb((int)(90 + 165 * Math.Min(1, t * 1.4)), c).ToArgb();
            }
            var data = densBmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(px, 0, data.Scan0, px.Length);
            densBmp.UnlockBits(data);
            densKey = key;
        }

        // ================================================================== input

        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.Location;
            Cursor = tabRects.Concat(traceRects).Concat(ctlBtns.Select(c => c.Rect)).Any(t => t.Contains(e.Location)) ? Cursors.Hand : specRect.Contains(e.Location) || waterRect.Contains(e.Location) ? Cursors.Cross : Cursors.Default;
            Invalidate();
            base.OnMouseMove(e);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            if (CanFocus && Form.ActiveForm == FindForm()) Focus();   // so the mouse wheel reaches the analyser
            base.OnMouseEnter(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int dir = e.Delta > 0 ? 1 : -1;
            bool ctrl = (ModifierKeys & Keys.Control) != 0;
            if (specRect.Contains(e.Location)) { if (ctrl) ZoomY(dir); else ShiftY(5 * dir); }
            else if (waterRect.Contains(e.Location)) { if (ctrl) Contrast(dir); else Bright(3 * dir); }
            base.OnMouseWheel(e);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            if (ctlBtns.Any(c => c.Rect.Contains(e.Location))) return;
            if (specRect.Contains(e.Location)) { yAuto = true; Invalidate(); }
            else if (waterRect.Contains(e.Location)) { cAuto = true; Invalidate(); }
            base.OnMouseDoubleClick(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            mouse = new Point(-1, -1);
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            var cb = ctlBtns.FirstOrDefault(c => c.Rect.Contains(e.Location));
            if (cb != null) { cb.Click(); return; }
            for (int i = 0; i < 3; i++)
                if (tabRects[i].Contains(e.Location))
                {
                    Band = Bands[i];
                    if (BandChanged != null) BandChanged(band);
                    return;
                }
            for (int i = 0; i < 4; i++)
                if (traceRects[i].Contains(e.Location)) { traceOn[i] = !traceOn[i]; Invalidate(); return; }
            base.OnMouseClick(e);
        }

        // ================================================================== paint

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Smooth(g);
            g.Clear(BackColor);

            int fmin, fmax, baseF;
            int[] ticks;
            SpectrumChart.Domain(band, out fmin, out fmax, out ticks, out baseF);
            float left = S(46), right = Width - S(14);
            float top = S(40), bottom = Height - S(30);
            float scoreH = S(40), gap = S(8);
            float avail = bottom - top - scoreH - gap * 2 - S(16);
            if (avail < S(80) || right - left < 80) return;
            specRect = new RectangleF(left, top + S(16), right - left, avail * 0.56f);
            waterRect = new RectangleF(left, specRect.Bottom + gap, right - left, avail * 0.44f);
            scoreRect = new RectangleF(left, waterRect.Bottom + gap, right - left, scoreH);
            Func<double, float> X = f => left + (float)((f - fmin) / (double)(fmax - fmin)) * (right - left);
            // effective Y range and colour scale
            float[] avgS = null, mxS = null;
            if (history.Count > 0) Stats(fmin, fmax, out avgS, out mxS);
            float peak = mxS != null && mxS.Length > 0 ? mxS.Max() : -60f;
            if (yAuto) { yT = Math.Max(-50f, Math.Min(20f, (float)Math.Ceiling((peak + 8) / 10) * 10)); yB = -100f; }
            else { yT = yTop; yB = yTop - yRange; }
            if (cAuto) { cLo = Floor; cHi = Math.Max(cLo + 30f, (float)Math.Ceiling(peak / 5) * 5); }
            else { cLo = cMin; cHi = cMax; }
            Func<double, float> Yu = dbm => specRect.Top + (float)((yT - dbm) / (yT - yB)) * specRect.Height;
            Func<double, float> Y = dbm => Yu(Math.Max(yB, Math.Min(yT, dbm)));

            using (var small = Theme.Font(8f))
            using (var bold = Theme.SemiBold(8.5f))
            using (var mutedB = new SolidBrush(Theme.Muted))
            using (var textB = new SolidBrush(Theme.Text))
            using (var gridP = new Pen(Theme.Alpha(Theme.GridLine, 200)))
            {
                DrawHeader(g, small, bold);

                // ---------------- spectrum plot
                using (var bg = new SolidBrush(Color.FromArgb(8, 10, 16))) g.FillRectangle(bg, specRect);
                if (band == "5 GHz")
                    using (var b = new SolidBrush(Theme.Alpha(Theme.Warn, 14))) g.FillRectangle(b, X(5250), specRect.Top, X(5730) - X(5250), specRect.Height);
                float span = yT - yB;
                int step = span <= 30 ? 5 : span <= 80 ? 10 : 20;
                bool labelAll = specRect.Height / (span / step) >= S(16);
                for (int db = (int)Math.Floor(yT / step) * step; db >= yB; db -= step)
                {
                    float y = Y(db);
                    g.DrawLine(gridP, left, y, right, y);
                    if (labelAll || db % (step * 2) == 0)
                    {
                        string s = db.ToString();
                        var sz = g.MeasureString(s, small);
                        g.DrawString(s, small, mutedB, left - sz.Width - S(4), y - sz.Height / 2);
                    }
                }
                foreach (int ch in ticks)
                {
                    float x = X(Freq(band, ch));
                    g.DrawLine(gridP, x, specRect.Top, x, specRect.Bottom);
                    g.DrawLine(gridP, x, waterRect.Top, x, waterRect.Bottom);
                    string s = ch.ToString();
                    var sz = g.MeasureString(s, small);
                    g.DrawString(s, small, mutedB, x - sz.Width / 2, specRect.Top - sz.Height - S(1));
                }
                g.DrawString("dBm", small, mutedB, S(6), specRect.Top - S(26));

                int n = history.Count;
                if (n == 0)
                {
                    string s = "Waiting for the first scan...";
                    var sz = g.MeasureString(s, small);
                    g.DrawString(s, small, mutedB, specRect.Left + (specRect.Width - sz.Width) / 2, specRect.Top + (specRect.Height - sz.Height) / 2);
                }
                else
                {
                    double binW = (fmax - fmin) / (double)Bins;
                    var cur = Sweep(history[n - 1].Bss.Where(b => b.Band == band).ToList(), fmin, fmax, liveRng, false);
                    float[] avg = avgS, mx = mxS;

                    // density / persistence
                    if (traceOn[3])
                    {
                        BuildDensity(fmin, fmax);
                        var om = g.InterpolationMode; var op = g.PixelOffsetMode;
                        g.InterpolationMode = InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.SetClip(specRect);
                        g.DrawImage(densBmp, new RectangleF(left, Yu(DensTop), right - left, Yu(DensBottom) - Yu(DensTop)), new RectangleF(0, 0, densBmp.Width, densBmp.Height), GraphicsUnit.Pixel);
                        g.ResetClip();
                        g.InterpolationMode = om; g.PixelOffsetMode = op;
                    }
                    g.SetClip(specRect);
                    if (traceOn[2]) DrawTrace(g, mx, fmin, binW, X, Y, MaxCol, S(1.3f), false);
                    if (traceOn[1]) DrawTrace(g, avg, fmin, binW, X, Y, AvgCol, S(1.5f), false);
                    if (traceOn[0]) DrawTrace(g, cur, fmin, binW, X, Y, CurCol, S(1.8f), true);
                    using (var fp = new Pen(Theme.Alpha(Theme.Muted, 90)) { DashStyle = DashStyle.Dot }) g.DrawLine(fp, left, Y(Floor), right, Y(Floor));
                    g.ResetClip();
                    g.DrawString("noise floor", small, mutedB, right - g.MeasureString("noise floor", small).Width - S(4), Y(Floor) - S(14));
                    DrawApLabels(g, small, X, Y);

                    // ---------------- waterfall
                    using (var wb = new SolidBrush(Heat[0])) g.FillRectangle(wb, waterRect);
                    rowH = Math.Max(S(2), Math.Min(S(12), waterRect.Height / Math.Max(n, 24)));
                    visibleRows = Math.Min(n, (int)(waterRect.Height / rowH));
                    BuildWaterfall(fmin, fmax, visibleRows);
                    var om2 = g.InterpolationMode; var op2 = g.PixelOffsetMode;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(waterBmp, new RectangleF(left, waterRect.Top, waterRect.Width, visibleRows * rowH), new RectangleF(0, 0, waterBmp.Width, waterBmp.Height), GraphicsUnit.Pixel);
                    g.InterpolationMode = om2; g.PixelOffsetMode = op2;
                    foreach (int ch in ticks)
                        using (var tp = new Pen(Color.FromArgb(40, 255, 255, 255))) g.DrawLine(tp, X(Freq(band, ch)), waterRect.Top, X(Freq(band, ch)), waterRect.Bottom);
                    var now = history[n - 1].Time;
                    float lastY = -1000;
                    for (int r = 0; r < visibleRows; r++)
                    {
                        float y = waterRect.Top + r * rowH;
                        if (y - lastY < S(24)) continue;
                        var age = now - history[n - 1 - r].Time;
                        string s = r == 0 ? "now" : age.TotalMinutes >= 1 ? "-" + age.TotalMinutes.ToString("0.#") + "m" : "-" + (int)age.TotalSeconds + "s";
                        var sz = g.MeasureString(s, small);
                        g.DrawString(s, small, mutedB, left - sz.Width - S(4), y);
                        lastY = y;
                    }
                }
                using (var bp = new Pen(Theme.Border)) { g.DrawRectangle(bp, specRect.X, specRect.Y, specRect.Width, specRect.Height); g.DrawRectangle(bp, waterRect.X, waterRect.Y, waterRect.Width, waterRect.Height); }

                // ---------------- interference score strip
                ChannelScore hotBar = DrawScores(g, small, mutedB, textB, X, fmin);

                // bottom axis
                foreach (int ch in ticks)
                {
                    float x = X(Freq(band, ch));
                    string s = ch.ToString();
                    var sz = g.MeasureString(s, small);
                    g.DrawString(s, small, mutedB, x - sz.Width / 2, scoreRect.Bottom + S(2));
                }
                g.DrawString("Channel", small, mutedB, S(4), scoreRect.Bottom + S(2));
                g.DrawString("Modelled from Wi-Fi scans (RSSI + 802.11 spectral mask). Non-Wi-Fi energy is not measured.", small, mutedB,
                    new RectangleF(left, scoreRect.Bottom + S(15), right - left - S(150), S(14)), new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter });
                var lg = new RectangleF(right - S(100), scoreRect.Bottom + S(18), S(64), S(7));
                using (var lb = new LinearGradientBrush(lg, Heat[0], Heat[Heat.Length - 1], LinearGradientMode.Horizontal))
                {
                    lb.InterpolationColors = new ColorBlend { Colors = Heat, Positions = Enumerable.Range(0, Heat.Length).Select(i => i / (float)(Heat.Length - 1)).ToArray() };
                    g.FillRectangle(lb, lg);
                }
                string loS = ((int)cLo).ToString(), hiS = ((int)cHi).ToString();
                g.DrawString(loS, small, mutedB, lg.Left - g.MeasureString(loS, small).Width, lg.Top - S(5));
                g.DrawString(hiS, small, mutedB, lg.Right + S(1), lg.Top - S(5));

                // ---------------- scale controls
                ctlBtns.Clear();
                DrawControls(g, small, specRect, (yAuto ? "Auto  " : "") + "Ref " + (int)yT + " dBm  ·  " + step + " dB/div", true);
                if (n > 0) DrawControls(g, small, waterRect, (cAuto ? "Auto  " : "") + "Colours " + (int)cLo + " to " + (int)cHi + " dBm", false);

                // ---------------- hover
                if (hotBar != null) DrawBarTip(g, hotBar);
                else if (n > 0 && (specRect.Contains(mouse) || waterRect.Contains(mouse)) && !ctlBtns.Any(c => RectangleF.Inflate(c.Rect, S(40), S(6)).Contains(mouse))) DrawCursor(g, small, fmin, fmax, X, Y);
            }
        }

        private void DrawHeader(Graphics g, Font small, Font bold)
        {
            // trace toggles
            string[] names = { "Current", "Average", "Max hold", "Density" };
            Color[] cols = { CurCol, AvgCol, MaxCol, Theme.Purple };
            float x = S(4);
            for (int i = 0; i < 4; i++)
            {
                var sz = g.MeasureString(names[i], small);
                var r = new RectangleF(x, S(8), sz.Width + S(26), S(22));
                traceRects[i] = r;
                bool hov = r.Contains(mouse);
                using (var path = Theme.RoundRect(r, S(11)))
                {
                    using (var b = new SolidBrush(traceOn[i] ? Theme.Alpha(cols[i], 30) : hov ? Theme.Hover : Theme.Surface2)) g.FillPath(b, path);
                    using (var p = new Pen(traceOn[i] ? Theme.Alpha(cols[i], 160) : Theme.Border)) g.DrawPath(p, path);
                }
                using (var b = new SolidBrush(traceOn[i] ? cols[i] : Theme.Muted))
                {
                    if (i < 3) using (var p = new Pen(b, S(2.2f))) g.DrawLine(p, r.X + S(8), r.Y + r.Height / 2, r.X + S(18), r.Y + r.Height / 2);
                    else g.FillRectangle(b, r.X + S(8), r.Y + S(7), S(10), S(8));
                    g.DrawString(names[i], small, traceOn[i] ? Brushes.White : b, r.X + S(21), r.Y + (r.Height - sz.Height) / 2);
                }
                x = r.Right + S(6);
            }
            if (best != null)
            {
                string s = "Best channel " + best.Channel + " (" + best.Score + "/100)" + (best80.Length > 0 ? "  ·  " + best80 : "");
                using (var gb = new SolidBrush(Theme.Good)) g.DrawString(s, bold, gb, x + S(10), S(11));
            }

            // band tabs
            var latest = history.Count > 0 ? history[history.Count - 1].Bss : new List<BssInfo>();
            using (var tf = Theme.SemiBold(9f))
            {
                float tx = Width - S(14);
                for (int i = 2; i >= 0; i--)
                {
                    int count = latest.Count(b => b.Band == Bands[i]);
                    string label = Bands[i] + "  " + count;
                    var sz = g.MeasureString(label, tf);
                    var r = new RectangleF(tx - sz.Width - S(18), S(6), sz.Width + S(18), S(24));
                    tabRects[i] = r;
                    tx = r.X - S(6);
                    bool on = Bands[i] == band;
                    bool hov = r.Contains(mouse);
                    using (var path = Theme.RoundRect(r, S(12)))
                    {
                        using (var b = new SolidBrush(on ? Theme.Selection : hov ? Theme.Hover : Theme.Surface2)) g.FillPath(b, path);
                        using (var p = new Pen(on ? Theme.Accent : Theme.Border)) g.DrawPath(p, path);
                    }
                    using (var b = new SolidBrush(on ? Theme.Accent : count > 0 ? Theme.Text : Theme.Muted))
                        g.DrawString(label, tf, b, r.X + S(9), r.Y + (r.Height - sz.Height) / 2);
                }
            }
        }

        // ---------------------------------------------------------------- scale controls

        private void FreezeY()
        {
            if (!yAuto) return;
            yAuto = false;
            yTop = yT;
            yRange = Ranges.OrderBy(r => Math.Abs(r - (yT - yB))).First();
        }

        private void FreezeC()
        {
            if (!cAuto) return;
            cAuto = false;
            cMin = cLo; cMax = cHi;
        }

        private void ShiftY(float db) { FreezeY(); yTop = Math.Max(-60f, Math.Min(20f, yTop + db)); Invalidate(); }

        private void ZoomY(int dir)   // +1 = zoom in (fewer dB), -1 = zoom out
        {
            FreezeY();
            int i = Array.IndexOf(Ranges, yRange);
            if (i < 0) i = Array.IndexOf(Ranges, 80f);
            i = Math.Max(0, Math.Min(Ranges.Length - 1, i - dir));
            float mid = yTop - yRange / 2;          // keep the middle of the view where it is
            yRange = Ranges[i];
            yTop = Math.Max(-60f, Math.Min(20f, (float)Math.Round((mid + yRange / 2) / 5) * 5));
            Invalidate();
        }

        private void Bright(float db) { FreezeC(); if (cMin - db >= -130 && cMax - db <= 20) { cMin -= db; cMax -= db; } Invalidate(); }

        private void Contrast(int dir)  // +1 = more contrast (narrower dB span)
        {
            FreezeC();
            float span = cMax - cMin;
            if (dir > 0 && span >= 16) { cMin += 3; cMax -= 3; }
            if (dir < 0 && span <= 114) { cMin -= 3; cMax += 3; }
            Invalidate();
        }

        private void DrawControls(Graphics g, Font small, RectangleF area, string info, bool spectrum)
        {
            // items: null = gap, string = label, int = button glyph
            var items = new List<object>();
            var tips = new List<string>();
            var acts = new List<Action>();
            if (spectrum)
            {
                items.AddRange(new object[] { "Level", 0, 1, null, "Zoom", 2, 3, null, 4 });
                tips.AddRange(new[] { "Move the scale up: see stronger signals (mouse wheel)", "Move the scale down: see weaker signals (mouse wheel)",
                                      "Zoom out: show more dB (Ctrl + mouse wheel)", "Zoom in: show fewer dB, more detail (Ctrl + mouse wheel)",
                                      "Fit the scale to the strongest signal automatically (double-click the plot)" });
                acts.AddRange(new Action[] { () => ShiftY(5), () => ShiftY(-5), () => ZoomY(-1), () => ZoomY(1), () => { yAuto = true; Invalidate(); } });
            }
            else
            {
                items.AddRange(new object[] { "Brightness", 2, 3, null, "Contrast", 2, 3, null, 4 });
                tips.AddRange(new[] { "Darker: weak signals fade into the background (mouse wheel)", "Brighter: weak signals show up more (mouse wheel)",
                                      "Less contrast: wider dB range per colour sweep (Ctrl + mouse wheel)", "More contrast: narrower dB range, small differences stand out (Ctrl + mouse wheel)",
                                      "Colours from the noise floor to the strongest signal automatically (double-click the waterfall)" });
                acts.AddRange(new Action[] { () => Bright(-3), () => Bright(3), () => Contrast(-1), () => Contrast(1), () => { cAuto = true; Invalidate(); } });
            }
            float bs = S(18), pad = S(5);
            var infoSz = g.MeasureString(info, small);
            float w = pad + infoSz.Width + S(8);
            foreach (var it in items)
            {
                if (it == null) w += S(6);
                else if (it is string) w += g.MeasureString((string)it, small).Width + S(2);
                else w += (int)it == 4 ? S(38) : bs + S(2);
            }
            w += pad;
            var box = new RectangleF(area.Right - w - S(4), area.Top + S(4), w, bs + pad * 2 - S(2));
            using (var bp = Theme.RoundRect(box, S(5)))
            {
                using (var bb = new SolidBrush(Color.FromArgb(215, 12, 15, 24))) g.FillPath(bb, bp);
                using (var pp = new Pen(Theme.Border)) g.DrawPath(pp, bp);
            }
            float cy = box.Top + box.Height / 2;
            float x = box.Left + pad;
            using (var mb = new SolidBrush(Theme.Muted))
            using (var ib = new SolidBrush(spectrum ? CurCol : Theme.Text))
            {
                g.DrawString(info, small, ib, x, cy - infoSz.Height / 2);
                x += infoSz.Width + S(8);
                int bi = 0;
                foreach (var it in items)
                {
                    if (it == null) { x += S(6); continue; }
                    if (it is string)
                    {
                        var sz = g.MeasureString((string)it, small);
                        g.DrawString((string)it, small, mb, x, cy - sz.Height / 2);
                        x += sz.Width + S(2);
                        continue;
                    }
                    int glyph = (int)it;
                    float bw = glyph == 4 ? S(36) : bs;
                    var r = new RectangleF(x, cy - bs / 2, bw, bs);
                    bool on = glyph == 4 && (spectrum ? yAuto : cAuto);
                    bool hov = r.Contains(mouse);
                    using (var rp = Theme.RoundRect(r, S(4)))
                    {
                        using (var rb = new SolidBrush(on ? Theme.Selection : hov ? Theme.Hover : Theme.Surface2)) g.FillPath(rb, rp);
                        using (var rpen = new Pen(on ? Theme.Accent : hov ? Theme.Alpha(Theme.Accent, 150) : Theme.Border)) g.DrawPath(rpen, rp);
                    }
                    var gc = on ? Theme.Accent : hov ? Color.White : Theme.Text;
                    float mx = r.X + r.Width / 2, my = r.Y + r.Height / 2;
                    using (var gb = new SolidBrush(gc))
                    using (var gp = new Pen(gc, S(1.6f)))
                    {
                        if (glyph == 0) g.FillPolygon(gb, new[] { new PointF(mx - S(4.5f), my + S(2.5f)), new PointF(mx + S(4.5f), my + S(2.5f)), new PointF(mx, my - S(3)) });
                        else if (glyph == 1) g.FillPolygon(gb, new[] { new PointF(mx - S(4.5f), my - S(2.5f)), new PointF(mx + S(4.5f), my - S(2.5f)), new PointF(mx, my + S(3)) });
                        else if (glyph == 2) g.DrawLine(gp, mx - S(4), my, mx + S(4), my);
                        else if (glyph == 3) { g.DrawLine(gp, mx - S(4), my, mx + S(4), my); g.DrawLine(gp, mx, my - S(4), mx, my + S(4)); }
                        else
                        {
                            var sz = g.MeasureString("Auto", small);
                            g.DrawString("Auto", small, gb, mx - sz.Width / 2, my - sz.Height / 2);
                        }
                    }
                    ctlBtns.Add(new CtlBtn { Rect = r, Click = acts[bi], Tip = tips[bi] });
                    bi++;
                    x += bw + S(2);
                }
            }
            // tooltip for the hovered button
            var hot = ctlBtns.FirstOrDefault(c => c.Rect.Contains(mouse));
            if (hot != null && area.Contains(hot.Rect.Location))
            {
                var sz = g.MeasureString(hot.Tip, small);
                var tr = new RectangleF(Math.Max(area.Left + S(2), Math.Min(hot.Rect.X - sz.Width / 2, area.Right - sz.Width - S(12))), box.Bottom + S(4), sz.Width + S(10), sz.Height + S(6));
                using (var tp = Theme.RoundRect(tr, S(4)))
                {
                    using (var tb = new SolidBrush(Color.FromArgb(240, 20, 24, 34))) g.FillPath(tb, tp);
                    using (var tpen = new Pen(Theme.Border)) g.DrawPath(tpen, tp);
                }
                using (var tt = new SolidBrush(Theme.Text)) g.DrawString(hot.Tip, small, tt, tr.X + S(5), tr.Y + S(3));
            }
        }

        private static void DrawTrace(Graphics g, float[] sp, int fmin, double binW, Func<double, float> X, Func<double, float> Y, Color c, float width, bool fill)
        {
            int n = sp.Length;
            var pts = new PointF[n];
            for (int i = 0; i < n; i++) pts[i] = new PointF(X(fmin + (i + 0.5) * binW), Y(sp[i]));
            if (fill)
            {
                var poly = new List<PointF>(pts);
                poly.Add(new PointF(pts[n - 1].X, Y(-1000)));
                poly.Add(new PointF(pts[0].X, Y(-1000)));
                using (var b = new SolidBrush(Color.FromArgb(28, c))) g.FillPolygon(b, poly.ToArray());
            }
            using (var p = new Pen(c, width) { LineJoin = LineJoin.Round }) g.DrawLines(p, pts);
        }

        private void DrawApLabels(Graphics g, Font small, Func<double, float> X, Func<double, float> Y)
        {
            var aps = history[history.Count - 1].Bss.Where(b => b.Band == band).OrderByDescending(b => b.Rssi).ToList();
            var used = new List<RectangleF>();
            foreach (var b in aps)
            {
                string s = (b.Ssid.Length > 0 ? b.Ssid : "<hidden>") + "  " + b.Rssi;
                var sz = g.MeasureString(s, small);
                float cx = X(Center(b));
                var r = new RectangleF(cx - sz.Width / 2, Y(b.Rssi) - sz.Height - S(3), sz.Width, sz.Height);
                if (r.Top < specRect.Top) r.Y = specRect.Top + S(1);
                if (r.Left < specRect.Left) r.X = specRect.Left + S(1);
                if (r.Right > specRect.Right) r.X = specRect.Right - r.Width - S(1);
                bool clash = used.Any(u => u.IntersectsWith(RectangleF.Inflate(r, S(2), 0)));
                if (clash)
                {
                    r.Y -= sz.Height;
                    if (r.Top < specRect.Top || used.Any(u => u.IntersectsWith(r))) continue;
                }
                used.Add(r);
                using (var bb = new SolidBrush(Color.FromArgb(170, 8, 10, 16))) g.FillRectangle(bb, r);
                using (var tb = new SolidBrush(Theme.SsidColor(b.SsidKey))) g.DrawString(s, small, tb, r.X, r.Y);
                if (b.Bssid == ConnectedBssid)
                    using (var cb = new SolidBrush(Theme.Good)) g.FillEllipse(cb, cx - S(3), Y(b.Rssi) - S(3), S(6), S(6));
            }
        }

        private ChannelScore DrawScores(Graphics g, Font small, Brush mutedB, Brush textB, Func<double, float> X, int fmin)
        {
            using (var sb = new SolidBrush(Theme.Surface2)) g.FillRectangle(sb, scoreRect);
            g.DrawString("Busy", small, mutedB, S(6), scoreRect.Top + S(4));
            g.DrawString("0-100", small, mutedB, S(6), scoreRect.Top + S(18));
            float spacing = band == "2.4 GHz" ? 5 : 20;
            float bw = Math.Max(S(3), (X(fmin + spacing) - X(fmin)) * 0.72f);
            ChannelScore hot = null;
            foreach (var cs in scores)
            {
                float cx = X(cs.FreqMHz);
                float h = Math.Max(S(2), (scoreRect.Height - S(4)) * cs.Score / 100f);
                cs.Rect = new RectangleF(cx - bw / 2, scoreRect.Bottom - h, bw, h);
                var hit = new RectangleF(cx - bw / 2, scoreRect.Top, bw, scoreRect.Height);
                bool hov = hit.Contains(mouse);
                if (hov) hot = cs;
                using (var b = new SolidBrush(Theme.Alpha(cs.Color, hov ? 255 : 185))) g.FillRectangle(b, cs.Rect);
                if (best != null && cs.Channel == best.Channel)
                    using (var p = new Pen(Theme.Good, S(1.6f))) g.DrawRectangle(p, hit.X - S(1), hit.Y, hit.Width + S(2), hit.Height);
                if (bw > S(20) && cs.Score > 0)
                {
                    string v = cs.Score.ToString();
                    var vs = g.MeasureString(v, small);
                    float vy = cs.Rect.Top - vs.Height < scoreRect.Top ? cs.Rect.Top + S(1) : cs.Rect.Top - vs.Height;
                    g.DrawString(v, small, textB, cx - vs.Width / 2, vy);
                }
            }
            return hot;
        }

        private void DrawCursor(Graphics g, Font small, int fmin, int fmax, Func<double, float> X, Func<double, float> Y)
        {
            int n = history.Count;
            double f = fmin + (mouse.X - specRect.Left) / specRect.Width * (fmax - fmin);
            int idx = Math.Max(0, Math.Min(Bins - 1, (int)((f - fmin) / ((fmax - fmin) / (double)Bins))));
            int ch = band == "2.4 GHz" ? (int)Math.Round((f - 2407) / 5) : band == "6 GHz" ? (int)Math.Round((f - 5950) / 5) : (int)Math.Round((f - 5000) / 5);
            using (var p = new Pen(Color.FromArgb(140, 255, 255, 255)) { DashStyle = DashStyle.Dash })
            {
                g.DrawLine(p, mouse.X, specRect.Top, mouse.X, specRect.Bottom);
                g.DrawLine(p, mouse.X, waterRect.Top, mouse.X, waterRect.Bottom);
            }
            ScanSnapshot snap = history[n - 1];
            if (waterRect.Contains(mouse))
            {
                int r = (int)((mouse.Y - waterRect.Top) / rowH);
                if (r >= 0 && r < visibleRows) snap = history[n - 1 - r];
                using (var p = new Pen(Color.FromArgb(120, 255, 255, 255))) g.DrawRectangle(p, waterRect.Left, waterRect.Top + Math.Max(0, Math.Min(visibleRows - 1, r)) * rowH, waterRect.Width, rowH);
            }
            var sp = SpectrumOf(snap, fmin, fmax);
            float mx = -200; double sum = 0;
            foreach (var s in history) { var q = SpectrumOf(s, fmin, fmax); sum += ToMw(q[idx]); if (q[idx] > mx) mx = q[idx]; }
            float avg = (float)(10 * Math.Log10(sum / n));
            using (var cb = new SolidBrush(CurCol)) g.FillEllipse(cb, mouse.X - S(3), Y(sp[idx]) - S(3), S(6), S(6));

            var lines = new List<KeyValuePair<string, Color>>();
            var age = (int)(DateTime.Now - snap.Time).TotalSeconds;
            lines.Add(new KeyValuePair<string, Color>((int)f + " MHz  ·  ch ~" + ch + "   ·   " + snap.Time.ToString("HH:mm:ss") + " (" + (age < 90 ? age + " s" : age / 60 + " min") + " ago)", Theme.Accent));
            lines.Add(new KeyValuePair<string, Color>("Level " + sp[idx].ToString("0") + " dBm", CurCol));
            lines.Add(new KeyValuePair<string, Color>("Average " + avg.ToString("0") + " dBm   ·   Max " + mx.ToString("0") + " dBm  (" + n + " scans)", Theme.Text));
            var here = snap.Bss.Where(b => b.Band == band && Math.Abs(f - Center(b)) <= b.WidthMHz / 2.0 + 1)
                           .OrderByDescending(b => b.Rssi).ToList();
            if (here.Count == 0) lines.Add(new KeyValuePair<string, Color>("No access point's channel covers this frequency", Theme.Muted));
            foreach (var b in here.Take(6))
                lines.Add(new KeyValuePair<string, Color>((b.Ssid.Length > 0 ? b.Ssid : "<hidden>") + "   " + b.Rssi + " dBm   ch " + b.Channel + "/" + b.WidthMHz + " MHz" + (b.Bssid == ConnectedBssid ? "   (connected)" : ""), Theme.SsidColor(b.SsidKey)));
            if (here.Count > 6) lines.Add(new KeyValuePair<string, Color>("+ " + (here.Count - 6) + " more", Theme.Muted));
            DrawTip(g, lines);
        }

        private void DrawBarTip(Graphics g, ChannelScore cs)
        {
            var lines = new List<KeyValuePair<string, Color>>();
            lines.Add(new KeyValuePair<string, Color>("Channel " + cs.Channel + "  ·  " + cs.FreqMHz + " MHz" + (cs.Dfs ? "  ·  DFS" : ""), Theme.Accent));
            lines.Add(new KeyValuePair<string, Color>("Interference " + cs.Score + "/100  (" + cs.Level + ")", cs.Color));
            if (cs.Sources.Count == 0) lines.Add(new KeyValuePair<string, Color>("No access points heard on this channel", Theme.Muted));
            foreach (var kv in cs.Sources.Take(6))
            {
                var b = kv.Key;
                string how = b.Channel == cs.Channel ? "same channel" : band == "2.4 GHz" ? "overlapping" : "wide channel overlaps";
                lines.Add(new KeyValuePair<string, Color>((b.Ssid.Length > 0 ? b.Ssid : "<hidden>") + "   " + b.Rssi + " dBm   ch " + b.Channel + "/" + b.WidthMHz + "   " + how +
                    (b.ChannelUtil >= 0 ? "   load " + b.ChannelUtil + "%" : ""), Theme.SsidColor(b.SsidKey)));
            }
            if (cs.Sources.Count > 6) lines.Add(new KeyValuePair<string, Color>("+ " + (cs.Sources.Count - 6) + " more", Theme.Muted));
            DrawTip(g, lines);
        }

        private void DrawTip(Graphics g, List<KeyValuePair<string, Color>> lines)
        {
            using (var f = Theme.Font(8.5f))
            {
                float w = 0, h = S(12);
                var sizes = lines.Select(l => g.MeasureString(l.Key, f)).ToList();
                foreach (var s in sizes) { w = Math.Max(w, s.Width); h += s.Height; }
                w += S(20);
                float x = mouse.X + S(14), y = mouse.Y + S(14);
                if (x + w > Width - S(4)) x = mouse.X - w - S(10);
                if (y + h > Height - S(4)) y = Math.Max(S(4), mouse.Y - h - S(10));
                var box = new RectangleF(Math.Max(S(4), x), y, w, h);
                using (var path = Theme.RoundRect(box, S(7)))
                {
                    using (var bg = new SolidBrush(Color.FromArgb(240, Theme.Bg))) g.FillPath(bg, path);
                    using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, path);
                }
                float ty = box.Y + S(6);
                for (int i = 0; i < lines.Count; i++)
                {
                    using (var b = new SolidBrush(lines[i].Value)) g.DrawString(lines[i].Key, f, b, box.X + S(10), ty);
                    ty += sizes[i].Height;
                }
            }
        }
    }
}
