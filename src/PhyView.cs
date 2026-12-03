// Scrollable, custom-drawn view of a PhyReport:
//   headline tiles -> visual overview cards -> feature checklist -> detail sections grouped by category (collapsible).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace WifiBssidConnector
{
    internal class PhyView : DarkControl
    {
        private class Placed
        {
            public PhySection Sec;
            public RectangleF Rect;
            public List<float> RowHeights = new List<float>();
            public float NameW;
            public bool Collapsed;
            public float SubW;                              // width of one row column
            public List<int> Breaks = new List<int> { 0 }; // first row of each row column
        }

        private class Tip { public RectangleF Rect; public string Title, Text; }
        private class Cat { public string Title, Sub; public float Y; }

        private static readonly string[] CatTitles =
        {
            "Link & channel", "Speed capabilities by Wi-Fi generation", "Security, QoS & roaming", "Device & raw data"
        };
        private static readonly string[] CatSubs =
        {
            "How this AP is set up on the air, and your live link to it",
            "What each Wi-Fi generation's element advertises: streams, widths, MCS, beamforming",
            "How you log in, traffic priorities and features that help devices move between APs",
            "Manufacturer clues and every element of the beacon"
        };

        private PhyReport report;
        private readonly DarkScrollBar vbar;
        private int scroll, contentH;
        private List<Placed> placed = new List<Placed>();
        private List<RectangleF> heroRects = new List<RectangleF>();
        private readonly RectangleF[] visRects = new RectangleF[4];
        private RectangleF featRect;
        private readonly List<KeyValuePair<PhyFeature, RectangleF>> pills = new List<KeyValuePair<PhyFeature, RectangleF>>();
        private readonly List<KeyValuePair<string, float>> groupRows = new List<KeyValuePair<string, float>>();
        private readonly List<Cat> cats = new List<Cat>();
        private readonly List<KeyValuePair<RectangleF, string>> headers = new List<KeyValuePair<RectangleF, string>>();
        private readonly Dictionary<string, bool> collapseOverride = new Dictionary<string, bool>();
        private int layoutWidth = -1;
        private readonly List<Tip> tips = new List<Tip>();
        private Tip hoverTip;
        private Point mouse = new Point(-1, -1);
        private readonly Font fName, fValue, fMono, fTitle, fBadge, fHeroLabel, fHeroValue, fHeroSub, fCat, fSmall, fPill;

        public PhyView(float scale) : base(scale)
        {
            vbar = new DarkScrollBar(false, scale) { Dock = DockStyle.Right, Width = (int)S(10), Visible = false };
            vbar.ValueChanged += v => { scroll = v; hoverTip = null; Invalidate(); };
            Controls.Add(vbar);
            fName = Theme.Font(8.75f);
            fValue = Theme.Font(9f);
            fMono = new Font("Consolas", 8.5f);
            fTitle = Theme.SemiBold(10.5f);
            fBadge = Theme.SemiBold(8f);
            fHeroLabel = Theme.SemiBold(8f);
            fHeroValue = Theme.SemiBold(15f);
            fHeroSub = Theme.Font(8.5f);
            fCat = Theme.SemiBold(12.5f);
            fSmall = Theme.Font(8f);
            fPill = Theme.SemiBold(8.75f);
        }

        public PhyReport Report { get { return report; } }

        public void SetReport(PhyReport r, bool keepScroll)
        {
            report = r;
            if (!keepScroll) scroll = 0;
            layoutWidth = -1;
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (var f in new[] { fName, fValue, fMono, fTitle, fBadge, fHeroLabel, fHeroValue, fHeroSub, fCat, fSmall, fPill }) f.Dispose();
            }
            base.Dispose(disposing);
        }

        // ================================================================== input

        protected override void OnResize(EventArgs e)
        {
            layoutWidth = -1;
            base.OnResize(e);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            if (!Focused && FindForm() != null && FindForm().ContainsFocus) Focus();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.Location;
            Tip hit = null;
            var pt = new PointF(e.X, e.Y + scroll);
            foreach (var t in tips)
            {
                var r = t.Rect; r.Inflate(S(3), S(3));
                if (r.Contains(pt)) { hit = t; break; }
            }
            bool overHeader = headers.Any(h => h.Key.Contains(pt));
            Cursor = hit != null ? Cursors.Help : overHeader ? Cursors.Hand : Cursors.Default;
            if (hit != hoverTip) { hoverTip = hit; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            mouse = new Point(-1, -1);
            if (hoverTip != null) { hoverTip = null; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            base.OnMouseDown(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            var pt = new PointF(e.X, e.Y + scroll);
            foreach (var h in headers)
                if (h.Key.Contains(pt))
                {
                    var p = placed.FirstOrDefault(x => x.Sec.Title == h.Value);
                    if (p != null) collapseOverride[h.Value] = !p.Collapsed;
                    layoutWidth = -1;
                    Invalidate();
                    break;
                }
            base.OnMouseClick(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ScrollTo(scroll - (int)(e.Delta / 120.0 * S(70)));
            base.OnMouseWheel(e);
        }

        private void ScrollTo(int v)
        {
            scroll = Math.Max(0, Math.Min(v, Math.Max(0, contentH - Height)));
            hoverTip = null;
            vbar.SetRange(Math.Max(1, contentH), Math.Max(1, Height), scroll);
            Invalidate();
        }

        // ================================================================== helpers

        private static Color ToneColor(Tone t)
        {
            switch (t)
            {
                case Tone.Good: return Theme.Good;
                case Tone.Muted: return Theme.Muted;
                case Tone.Bad: return Theme.Bad;
                case Tone.Warn: return Theme.Warn;
                case Tone.Accent: return Theme.Accent;
                default: return Theme.Text;
            }
        }

        private static readonly StringFormat Wrap = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.Word };
        private static readonly StringFormat OneLine = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        private static readonly StringFormat Center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };

        private static int CatOf(string t)
        {
            if (t.StartsWith("Live") || t.StartsWith("Channel") || t.StartsWith("Power")) return 0;
            if (t.StartsWith("Legacy") || t.StartsWith("Wi-Fi")) return 1;
            if (t.StartsWith("Security") || t.StartsWith("QoS") || t.StartsWith("Roaming") || t.StartsWith("Neighbour")) return 2;
            return 3;
        }

        private bool IsCollapsed(PhySection s)
        {
            bool v;
            if (collapseOverride.TryGetValue(s.Title, out v)) return v;
            return s.Title.StartsWith("Raw") || !s.Supported;
        }

        private static bool IsYesNo(string v) { return v == "Yes" || v == "No"; }

        // ================================================================== layout

        private void DoLayout(Graphics g)
        {
            placed = new List<Placed>();
            heroRects = new List<RectangleF>();
            pills.Clear();
            groupRows.Clear();
            cats.Clear();
            float pad = S(4), gap = S(10);
            float W = Width - (int)S(14) - pad;
            float y = pad;

            // headline tiles
            int n = report.Hero.Count;
            int perRow = n;
            while (perRow > 1 && (W - gap * (perRow - 1)) / perRow < S(170)) perRow = (perRow + 1) / 2;
            float tileW = (W - gap * (perRow - 1)) / perRow, tileH = S(74);
            for (int i = 0; i < n; i++)
                heroRects.Add(new RectangleF(pad + (i % perRow) * (tileW + gap), y + (i / perRow) * (tileH + gap), tileW, tileH));
            y += ((n + perRow - 1) / perRow) * (tileH + gap);

            var v = report.Visual;
            if (v != null)
            {
                // visual cards
                int cols = W >= S(1180) ? 4 : W >= S(600) ? 2 : 1;
                float cw = (W - gap * (cols - 1)) / cols, ch = S(186);
                for (int i = 0; i < 4; i++)
                    visRects[i] = new RectangleF(pad + (i % cols) * (cw + gap), y + (i / cols) * (ch + gap), cw, ch);
                y += ((4 + cols - 1) / cols) * (ch + gap);

                // feature checklist
                float top = y, x0 = pad + S(118), right = pad + W - S(12);
                float ry = top + S(42);
                foreach (var grp in v.Features.Select(f => f.Group).Distinct().ToList())
                {
                    groupRows.Add(new KeyValuePair<string, float>(grp, ry));
                    float x = x0;
                    foreach (var f in v.Features.Where(f => f.Group == grp))
                    {
                        string text = PillText(f);
                        float w = g.MeasureString(text, fPill).Width + S(34);
                        if (x + w > right && x > x0) { x = x0; ry += S(30); }
                        pills.Add(new KeyValuePair<PhyFeature, RectangleF>(f, new RectangleF(x, ry, w, S(24))));
                        x += w + S(6);
                    }
                    ry += S(34);
                }
                featRect = new RectangleF(pad, top, W, ry - top + S(4));
                y = featRect.Bottom + gap + S(6);
            }

            // detail sections by category: open sections in balanced columns that use the full width,
            // folded ones as a compact row of chips underneath (so they don't leave empty column space)
            int mcols = Math.Max(1, (int)((W + gap) / (S(390) + gap)));
            for (int c = 0; c < CatTitles.Length; c++)
            {
                var secs = report.Sections.Where(s => CatOf(s.Title) == c).ToList();
                if (secs.Count == 0) continue;
                cats.Add(new Cat { Title = CatTitles[c], Sub = CatSubs[c], Y = y });
                y += S(46);

                var open = secs.Where(sec => !IsCollapsed(sec)).ToList();
                var folded = secs.Where(sec => IsCollapsed(sec)).ToList();
                if (open.Count > 0)
                {
                    float cost;
                    y = Arrange(g, open, y, mcols, pad, W, gap, placed, out cost);
                }
                if (folded.Count > 0)
                {
                    float x = pad;
                    foreach (var sec in folded)
                    {
                        string badge = sec.Badge.Length > 0 ? sec.Badge : sec.Rows.Count + " fields";
                        float w = S(26) + g.MeasureString(sec.Title, fTitle).Width + S(22) + g.MeasureString(badge, fBadge).Width + S(36);
                        w = Math.Min(w, W);
                        if (x + w > pad + W && x > pad) { x = pad; y += S(36) + S(8); }
                        placed.Add(new Placed { Sec = sec, Rect = new RectangleF(x, y, w, S(36)), Collapsed = true });
                        x += w + S(8);
                    }
                    y += S(36) + gap;
                }
                y += S(8);
            }
            contentH = (int)(y + pad);
            layoutWidth = Width;
            vbar.Visible = contentH > Height;
            scroll = Math.Max(0, Math.Min(scroll, Math.Max(0, contentH - Height)));
            vbar.SetRange(Math.Max(1, contentH), Math.Max(1, Height), scroll);
        }

        // Lay out open sections with as little empty space as possible. Option A: masonry columns.
        // Option B: the tallest section spans the full width with its rows split into side-by-side
        // columns, and the rest are arranged below. Picks whichever leaves less height + empty area.
        private float Arrange(Graphics g, List<PhySection> secs, float y, int mcols, float x0, float W, float gap,
                              List<Placed> outp, out float cost)
        {
            cost = 0;
            if (secs.Count == 0) return y;

            var a = new List<Placed>();
            int cols = Math.Min(mcols, secs.Count);
            float colW = (W - gap * (cols - 1)) / cols;
            var colY = Enumerable.Repeat(y, cols).ToArray();
            foreach (var sec in secs)
            {
                var p = MakePlaced(g, sec, colW, 1);
                int ci = Array.IndexOf(colY, colY.Min());
                p.Rect = new RectangleF(x0 + ci * (colW + gap), colY[ci], colW, p.Rect.Height);
                colY[ci] += p.Rect.Height + gap;
                a.Add(p);
            }
            float ya = colY.Max();
            float waste = 0;
            foreach (float cy in colY) waste += (ya - cy) * colW;
            float costA = ya - y + waste / W;

            if (mcols >= 2)
            {
                var tallest = a.OrderByDescending(p => p.Rect.Height).First().Sec;
                int k = Math.Min(mcols, (int)Math.Ceiling(tallest.Rows.Count / 3.0));
                var b = new List<Placed>();
                var top = MakePlaced(g, tallest, W, k);
                top.Rect = new RectangleF(x0, y, W, top.Rect.Height);
                b.Add(top);
                float restCost;
                float yb = Arrange(g, secs.Where(s => s != tallest).ToList(), y + top.Rect.Height + gap,
                                   mcols, x0, W, gap, b, out restCost);
                float costB = top.Rect.Height + gap + restCost;
                if (costB < costA - S(4))
                {
                    outp.AddRange(b);
                    cost = costB;
                    return yb;
                }
            }
            outp.AddRange(a);
            cost = costA;
            return ya;
        }

        // Measure a section at width w with its rows split into k side-by-side columns.
        private Placed MakePlaced(Graphics g, PhySection sec, float w, int k)
        {
            bool raw = sec.Title.StartsWith("Raw");
            if (raw) k = 1;
            k = Math.Max(1, Math.Min(k, sec.Rows.Count));
            float gutter = S(14);
            float subW = (w - gutter * (k - 1)) / k;
            float nameFrac = raw ? 0.36f : subW > S(700) ? 0.32f : 0.42f;
            var p = new Placed { Sec = sec, Collapsed = false, SubW = subW, NameW = Math.Min(subW * nameFrac, S(300)) };
            float valueW = subW - p.NameW - S(28);
            float total = 0;
            foreach (var r in sec.Rows)
            {
                float hn = g.MeasureString(r.Name, fName, (int)(p.NameW - S(24)), Wrap).Height;
                float vw = IsYesNo(r.Value) ? valueW - S(18) : valueW;
                float hv = g.MeasureString(r.Value ?? "", raw ? fMono : fValue, (int)vw, Wrap).Height;
                float rh = Math.Max(hn, hv) + S(7);
                p.RowHeights.Add(rh);
                total += rh;
            }
            // split rows into k columns of similar height, keeping their order
            float target = total / k, acc = 0;
            for (int i = 0; i < p.RowHeights.Count; i++)
            {
                if (p.Breaks.Count < k && i > p.Breaks[p.Breaks.Count - 1] && acc + p.RowHeights[i] / 2 > target * p.Breaks.Count)
                    p.Breaks.Add(i);
                acc += p.RowHeights[i];
            }
            float maxH = 0;
            for (int j = 0; j < p.Breaks.Count; j++)
            {
                int end = j + 1 < p.Breaks.Count ? p.Breaks[j + 1] : p.RowHeights.Count;
                float h = 0;
                for (int i = p.Breaks[j]; i < end; i++) h += p.RowHeights[i];
                maxH = Math.Max(maxH, h);
            }
            p.Rect = new RectangleF(0, 0, w, S(40) + maxH + S(8));
            return p;
        }

        private static string PillText(PhyFeature f)
        {
            return f.Name + (string.IsNullOrEmpty(f.Detail) || f.Detail == "Yes" ? "" : "  ·  " + f.Detail);
        }

        // ================================================================== paint

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Smooth(g);
            g.Clear(BackColor);
            if (report == null)
            {
                using (var f = Theme.Font(10.5f))
                using (var b = new SolidBrush(Theme.Muted))
                {
                    const string s = "Select an access point (BSSID) to see its full PHY details";
                    var sz = g.MeasureString(s, f);
                    g.DrawString(s, f, b, (Width - sz.Width) / 2, (Height - sz.Height) / 2);
                }
                return;
            }
            if (layoutWidth != Width) DoLayout(g);
            tips.Clear();
            headers.Clear();
            g.TranslateTransform(0, -scroll);

            DrawHero(g);
            var v = report.Visual;
            if (v != null)
            {
                if (OnScreen(visRects[0])) DrawSpeed(g, visRects[0], v);
                if (OnScreen(visRects[1])) DrawModulation(g, visRects[1], v);
                if (OnScreen(visRects[2])) DrawRadio(g, visRects[2], v);
                if (OnScreen(visRects[3])) DrawChannel(g, visRects[3], v);
                if (OnScreen(featRect)) DrawFeatures(g, v);
            }
            foreach (var c in cats)
            {
                if (c.Y > scroll + Height || c.Y + S(46) < scroll) continue;
                g.DrawString(c.Title, fCat, Brushes.White, S(4), c.Y + S(4));
                float tw = g.MeasureString(c.Title, fCat).Width;
                using (var mb = new SolidBrush(Theme.Muted)) g.DrawString(c.Sub, fSmall, mb, S(4) + tw + S(10), c.Y + S(10));
                using (var lp = new Pen(Theme.Alpha(Theme.Accent, 70))) g.DrawLine(lp, S(4), c.Y + S(34), Width - S(18), c.Y + S(34));
            }
            foreach (var p in placed)
                if (OnScreen(p.Rect)) DrawSection(g, p);

            g.ResetTransform();
            DrawTooltip(g);
        }

        private bool OnScreen(RectangleF r) { return !(r.Bottom < scroll || r.Top > scroll + Height); }

        private void Card(Graphics g, RectangleF r, string title, string help, Color accent)
        {
            using (var path = Theme.RoundRect(r, S(8)))
            {
                using (var bg = new SolidBrush(Theme.Surface2)) g.FillPath(bg, path);
                using (var pen = new Pen(Theme.Border)) g.DrawPath(pen, path);
            }
            using (var ab = new SolidBrush(accent)) g.FillRectangle(ab, r.X + S(12), r.Y + S(12), S(3), S(14));
            g.DrawString(title, fTitle, Brushes.White, r.X + S(20), r.Y + S(9));
            float tw = g.MeasureString(title, fTitle).Width;
            DrawInfoIcon(g, r.X + S(20) + tw + S(3), r.Y + S(12), title, help);
        }

        private void DrawHero(Graphics g)
        {
            for (int i = 0; i < heroRects.Count; i++)
            {
                var h = report.Hero[i];
                var r = heroRects[i];
                if (!OnScreen(r)) continue;
                using (var path = Theme.RoundRect(r, S(8)))
                {
                    using (var bg = new LinearGradientBrush(r, Theme.Alpha(h.Color, 38), Theme.Surface2, LinearGradientMode.ForwardDiagonal))
                        g.FillPath(bg, path);
                    using (var pen = new Pen(Theme.Alpha(h.Color, 90))) g.DrawPath(pen, path);
                }
                using (var mb = new SolidBrush(Theme.Muted))
                using (var vb = new SolidBrush(h.Color))
                {
                    g.DrawString(h.Label.ToUpperInvariant(), fHeroLabel, mb, new RectangleF(r.X + S(12), r.Y + S(8), r.Width - S(38), S(16)), OneLine);
                    g.DrawString(h.Value, fHeroValue, vb, new RectangleF(r.X + S(10), r.Y + S(23), r.Width - S(14), S(30)), OneLine);
                    DrawInfoIcon(g, r.Right - S(21), r.Y + S(8), h.Label, PhyHelp.Row(h.Label));
                    g.DrawString(h.Sub, fHeroSub, mb, new RectangleF(r.X + S(12), r.Bottom - S(22), r.Width - S(16), S(18)), OneLine);
                }
            }
        }

        // ---------------------------------------------------------------- speed bars

        private void DrawSpeed(Graphics g, RectangleF r, PhyVisual v)
        {
            Card(g, r, "Speed", "Theoretical top PHY (link) rates. The AP figure uses all its antennas; most laptops and phones have 2, some 1. "
                + "'At your signal' estimates what the current signal level supports. Real downloads are usually 50-70% of the link rate.", Theme.Purple);
            var rows = new List<Tuple<string, double, Color, string>>();
            rows.Add(Tuple.Create("Access point max", v.ApMax, Theme.Purple, v.Nss + "x" + v.Nss));
            rows.Add(Tuple.Create("2x2 device max", v.Client2, Theme.Good, "laptop / phone"));
            rows.Add(Tuple.Create("1x1 device max", v.Client1, Theme.Accent, "small / IoT"));
            if (v.Family != "legacy")
                rows.Add(Tuple.Create("At your signal (2x2)", v.Expected2, Theme.SignalColor(v.Bss.Rssi), v.ExpectedNote));
            if (v.Live)
            {
                rows.Add(Tuple.Create("Live Rx now", v.LiveRx, Theme.Accent, "connected"));
                rows.Add(Tuple.Create("Live Tx now", v.LiveTx, Theme.Good, "connected"));
            }
            double max = Math.Max(1, rows.Max(x => x.Item2)) * 1.02;
            float top = r.Y + S(42), bottom = r.Bottom - S(22);
            float rowH = Math.Min(S(26), (bottom - top) / rows.Count);
            float labelW = Math.Min(S(132), r.Width * 0.34f), valW = S(74);
            float bx = r.X + S(14) + labelW, bw = r.Width - S(28) - labelW - valW;
            using (var mb = new SolidBrush(Theme.Muted))
            using (var track = new SolidBrush(Theme.Alpha(Color.White, 10)))
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    float y = top + i * rowH;
                    g.DrawString(row.Item1, fName, mb, new RectangleF(r.X + S(14), y + (rowH - S(15)) / 2, labelW - S(4), S(16)), OneLine);
                    float bh = Math.Max(S(6), rowH * 0.46f);
                    var tr = new RectangleF(bx, y + (rowH - bh) / 2, bw, bh);
                    using (var tp = Theme.RoundRect(tr, bh / 2)) g.FillPath(track, tp);
                    float fw = (float)(bw * row.Item2 / max);
                    if (fw > 1)
                    {
                        var fr = new RectangleF(bx, tr.Y, Math.Max(bh, fw), bh);
                        using (var fp = Theme.RoundRect(fr, bh / 2))
                        using (var fb = new LinearGradientBrush(new RectangleF(fr.X - 1, fr.Y, fr.Width + 2, fr.Height), Theme.Alpha(row.Item3, 140), row.Item3, LinearGradientMode.Horizontal))
                            g.FillPath(fb, fp);
                    }
                    using (var vb = new SolidBrush(row.Item3))
                        g.DrawString(PhyDecoder.FormatRate(row.Item2), fBadge, vb, new RectangleF(bx + bw + S(6), y + (rowH - S(15)) / 2, valW, S(16)), OneLine);
                }
                g.DrawString("Theoretical link rates  ·  real throughput is usually 50-70% of these", fSmall, mb, new RectangleF(r.X + S(14), r.Bottom - S(20), r.Width - S(20), S(16)), OneLine);
            }
        }

        // ---------------------------------------------------------------- modulation ladder

        private void DrawModulation(Graphics g, RectangleF r, PhyVisual v)
        {
            Card(g, r, "Modulation", "How many bits each radio symbol carries. Denser QAM is faster but needs a cleaner, stronger signal. "
                + "Filled steps are what the AP supports; the outlined marker shows what your current signal level can sustain.", Theme.Warn);
            int n = PhyVisual.Ladder.Length;
            float left = r.X + S(16), right = r.Right - S(16);
            float top = r.Y + S(50), bottom = r.Bottom - S(48);
            float gap = S(6), cw = (right - left - gap * (n - 1)) / n;
            string[] shortName = { "BPSK", "QPSK", "16", "64", "256", "1024", "4096" };
            using (var mb = new SolidBrush(Theme.Muted))
            {
                for (int i = 0; i < n; i++)
                {
                    float frac = 0.14f + 0.86f * PhyVisual.LadderBits[i] / 12f;
                    float h = (bottom - top) * frac;
                    var cr = new RectangleF(left + i * (cw + gap), bottom - h, cw, h);
                    bool on = i <= v.ApModIndex;
                    Color c = Blend(Theme.Accent, Theme.Purple, i / (float)(n - 1));
                    using (var path = Theme.RoundRect(cr, S(4)))
                    {
                        if (on) using (var fb = new LinearGradientBrush(new RectangleF(cr.X, cr.Y - 1, cr.Width, cr.Height + 2), c, Theme.Alpha(c, 90), LinearGradientMode.Vertical)) g.FillPath(fb, path);
                        else using (var p = new Pen(Theme.Border) { DashStyle = DashStyle.Dash }) g.DrawPath(p, path);
                    }
                    using (var tb = new SolidBrush(on ? Theme.Bg : Theme.Muted))
                        g.DrawString(PhyVisual.LadderBits[i] + "b", fSmall, tb, new RectangleF(cr.X, cr.Bottom - S(18), cr.Width, S(16)), Center);
                    using (var lb = new SolidBrush(on ? Theme.Text : Theme.Muted))
                        g.DrawString(shortName[i], fBadge, lb, new RectangleF(cr.X - S(4), bottom + S(3), cr.Width + S(8), S(16)), Center);
                    if (i == v.SignalModIndex)
                    {
                        var sc = Theme.SignalColor(v.Bss.Rssi);
                        var mr = RectangleF.Inflate(cr, S(2.5f), S(2.5f));
                        using (var mp = Theme.RoundRect(mr, S(6)))
                        using (var pen = new Pen(sc, S(2)))
                            g.DrawPath(pen, mp);
                        using (var sb = new SolidBrush(sc))
                            g.DrawString("you", fBadge, sb, new RectangleF(cr.X - S(10), mr.Y - S(17), cr.Width + S(20), S(15)), Center);
                    }
                }
                string ap = "AP: up to " + PhyVisual.Ladder[v.ApModIndex];
                string you = v.SignalModIndex >= 0 ? "  ·  your " + v.Bss.Rssi + " dBm sustains ~" + PhyVisual.Ladder[v.SignalModIndex] + " (MCS " + v.SignalMcs + ")"
                           : v.Family == "legacy" ? "" : "  ·  signal too weak for wide-channel MCS";
                g.DrawString(ap + you, fSmall, mb, new RectangleF(r.X + S(14), r.Bottom - S(22), r.Width - S(20), S(16)), OneLine);
            }
        }

        private static Color Blend(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        // ---------------------------------------------------------------- generations, streams, width

        private void DrawRadio(Graphics g, RectangleF r, PhyVisual v)
        {
            Card(g, r, "Radio", "Which Wi-Fi generations the AP speaks, how many spatial streams (antenna chains) it has, and how wide its channel is.", Theme.Accent);
            var b = v.Bss;
            float lx = r.X + S(14), labelW = S(62), cx = lx + labelW, cwid = r.Right - S(14) - cx;
            using (var mb = new SolidBrush(Theme.Muted))
            {
                // generations
                string[] gens = { "4", "5", "6", "6E", "7" };
                string[] subs = { "n", "ac", "ax", "6 GHz", "be" };
                bool[] has = { b.HasHt, b.HasVht, b.HasHe, b.HasHe && b.Band == "6 GHz", b.HasEht };
                int topGen = Array.LastIndexOf(has, true);
                float y = r.Y + S(44);
                g.DrawString("Wi-Fi", fName, mb, lx, y + S(9));
                float gw = (cwid - S(4) * 4) / 5;
                for (int i = 0; i < 5; i++)
                {
                    var cr = new RectangleF(cx + i * (gw + S(4)), y, gw, S(36));
                    Color c = i == topGen ? Theme.Good : Theme.Accent;
                    using (var path = Theme.RoundRect(cr, S(6)))
                    {
                        using (var fb = new SolidBrush(has[i] ? Theme.Alpha(c, i == topGen ? 60 : 34) : Theme.Surface)) g.FillPath(fb, path);
                        using (var p = new Pen(has[i] ? c : Theme.Border)) g.DrawPath(p, path);
                    }
                    using (var tb = new SolidBrush(has[i] ? c : Theme.Muted))
                        g.DrawString(gens[i], fTitle, tb, new RectangleF(cr.X, cr.Y + S(1), cr.Width, S(20)), Center);
                    using (var sb = new SolidBrush(has[i] ? Theme.Text : Theme.Alpha(Theme.Muted, 160)))
                        g.DrawString(subs[i], fSmall, sb, new RectangleF(cr.X, cr.Y + S(18), cr.Width, S(16)), Center);
                }

                // spatial streams
                y = r.Y + S(92);
                g.DrawString("Streams", fName, mb, lx, y + S(8));
                int maxAnt = 8;
                float aw = Math.Min(S(22), (cwid - S(60)) / maxAnt);
                for (int i = 0; i < maxAnt; i++)
                {
                    bool on = i < v.Nss;
                    bool cli = i < 2;
                    float ax = cx + i * aw + aw / 2;
                    Color c = on ? (cli ? Theme.Good : Theme.Accent) : Theme.Alpha(Theme.Muted, 80);
                    using (var p = new Pen(c, S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawLine(p, ax, y + S(28), ax, y + S(8));
                        g.DrawLine(p, ax, y + S(8), ax - S(5), y + S(2));
                        g.DrawLine(p, ax, y + S(8), ax + S(5), y + S(2));
                    }
                }
                using (var tb = new SolidBrush(Theme.Text))
                    g.DrawString(v.Nss + "x" + v.Nss, fTitle, tb, cx + maxAnt * aw + S(6), y + S(5));
                g.DrawString("green = 2x2 device", fSmall, mb, new RectangleF(cx + maxAnt * aw + S(6), y + S(22), r.Right - (cx + maxAnt * aw + S(6)) - S(8), S(14)), OneLine);

                // width segments
                y = r.Y + S(138);
                g.DrawString("Width", fName, mb, lx, y + S(6));
                int[] widths = { 20, 40, 80, 160, 320 };
                float sw = (cwid - S(3) * 4) / 5;
                for (int i = 0; i < 5; i++)
                {
                    bool on = widths[i] <= b.WidthMHz;
                    var sr = new RectangleF(cx + i * (sw + S(3)), y, sw, S(26));
                    Color c = widths[i] == b.WidthMHz ? Theme.Good : Theme.Accent;
                    using (var path = Theme.RoundRect(sr, S(5)))
                    {
                        using (var fb = new SolidBrush(on ? Theme.Alpha(c, widths[i] == b.WidthMHz ? 90 : 45) : Theme.Surface)) g.FillPath(fb, path);
                        using (var p = new Pen(on ? c : Theme.Border)) g.DrawPath(p, path);
                    }
                    using (var tb = new SolidBrush(on ? Theme.Text : Theme.Muted))
                        g.DrawString(widths[i].ToString(), fBadge, tb, sr, Center);
                }
            }
        }

        // ---------------------------------------------------------------- channel position

        private void DrawChannel(Graphics g, RectangleF r, PhyVisual v)
        {
            var b = v.Bss;
            Card(g, r, "Channel position", "Where this AP sits in its band. The block is the whole channel it uses; the bright slice is the primary 20 MHz channel "
                + "where beacons are sent. Hatched area on 5 GHz = radar (DFS) channels.", Theme.Good);
            int fmin, fmax, baseF;
            int[] ticks;
            string band = b.Band == "5 GHz" || b.Band == "6 GHz" ? b.Band : "2.4 GHz";
            SpectrumChart.Domain(band, out fmin, out fmax, out ticks, out baseF);
            var strip = new RectangleF(r.X + S(14), r.Y + S(66), r.Width - S(28), S(36));
            Func<double, float> X = f => strip.Left + (float)((f - fmin) / (double)(fmax - fmin)) * strip.Width;
            using (var sb = new SolidBrush(Theme.Surface)) g.FillRectangle(sb, strip);
            if (band == "5 GHz")
                using (var hb = new HatchBrush(HatchStyle.WideUpwardDiagonal, Theme.Alpha(Theme.Warn, 50), Color.Transparent))
                    g.FillRectangle(hb, X(5250), strip.Y, X(5730) - X(5250), strip.Height);
            int center = b.CenterFreqMHz > 0 ? b.CenterFreqMHz : b.FreqMHz;
            float x1 = X(center - b.WidthMHz / 2.0), x2 = X(center + b.WidthMHz / 2.0);
            var blk = new RectangleF(x1, strip.Y + S(4), Math.Max(S(3), x2 - x1), strip.Height - S(8));
            using (var fb = new LinearGradientBrush(new RectangleF(blk.X, blk.Y - 1, blk.Width, blk.Height + 2), Theme.Alpha(Theme.Accent, 170), Theme.Alpha(Theme.Accent, 60), LinearGradientMode.Vertical))
                g.FillRectangle(fb, blk);
            float p1 = X(b.FreqMHz - 10), p2 = X(b.FreqMHz + 10);
            using (var pb = new SolidBrush(Theme.Good)) g.FillRectangle(pb, p1, blk.Y, Math.Max(S(2), p2 - p1), blk.Height);
            using (var bp = new Pen(Theme.Border)) g.DrawRectangle(bp, strip.X, strip.Y, strip.Width, strip.Height);
            using (var mb = new SolidBrush(Theme.Muted))
            using (var tb = new SolidBrush(Theme.Text))
            {
                float lastX = -1000;
                foreach (int ch in ticks)
                {
                    int f = band == "2.4 GHz" && ch == 14 ? 2484 : baseF + 5 * ch;
                    float x = X(f);
                    string s = ch.ToString();
                    var sz = g.MeasureString(s, fSmall);
                    if (x - lastX < sz.Width + S(6)) continue;
                    g.DrawString(s, fSmall, mb, x - sz.Width / 2, strip.Bottom + S(2));
                    lastX = x;
                }
                string lbl = "ch " + b.Channel;
                var lsz = g.MeasureString(lbl, fBadge);
                float lx = Math.Max(strip.Left, Math.Min(strip.Right - lsz.Width, (p1 + p2) / 2 - lsz.Width / 2));
                using (var gb = new SolidBrush(Theme.Good)) g.DrawString(lbl, fBadge, gb, lx, strip.Y - lsz.Height - S(1));
                g.DrawString(b.Band + "  ·  " + b.WidthMHz + " MHz wide  ·  " + (center - b.WidthMHz / 2) + "-" + (center + b.WidthMHz / 2) + " MHz",
                    fName, tb, new RectangleF(r.X + S(14), r.Bottom - S(46), r.Width - S(20), S(16)), OneLine);
                bool dfs = band == "5 GHz" && b.Channel >= 52 && b.Channel <= 144;
                string misc = "Primary " + b.FreqMHz + " MHz  ·  " + (dfs ? "DFS radar channel" : "not a radar channel") + (b.Country.Length > 0 ? "  ·  country " + b.Country : "")
                              + (b.ChannelUtil >= 0 ? "  ·  load " + b.ChannelUtil + "%" : "");
                using (var cb = new SolidBrush(dfs ? Theme.Warn : Theme.Muted))
                    g.DrawString(misc, fSmall, cb, new RectangleF(r.X + S(14), r.Bottom - S(26), r.Width - S(20), S(16)), OneLine);
            }
        }

        // ---------------------------------------------------------------- feature checklist

        private void DrawFeatures(Graphics g, PhyVisual v)
        {
            Card(g, featRect, "Features at a glance", "Green = supported, amber = partly / needs attention, grey = not advertised. Hover a feature for what it does.", Theme.Good);
            using (var mb = new SolidBrush(Theme.Muted))
                foreach (var gr in groupRows)
                    g.DrawString(gr.Key, fBadge, mb, featRect.X + S(20), gr.Value + S(4));
            foreach (var kv in pills)
            {
                var f = kv.Key;
                var pr = kv.Value;
                Color c = f.State == FeatureState.Yes ? Theme.Good : f.State == FeatureState.Partial ? Theme.Warn : f.State == FeatureState.Warn ? Theme.Bad : Theme.Muted;
                bool lit = f.State != FeatureState.No;
                using (var path = Theme.RoundRect(pr, pr.Height / 2))
                {
                    using (var fb = new SolidBrush(lit ? Theme.Alpha(c, 34) : Theme.Surface)) g.FillPath(fb, path);
                    using (var p = new Pen(lit ? Theme.Alpha(c, 160) : Theme.Border)) g.DrawPath(p, path);
                }
                // state glyph
                float gx = pr.X + S(8), gy = pr.Y + pr.Height / 2;
                using (var p = new Pen(c, S(1.8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    if (f.State == FeatureState.Yes) g.DrawLines(p, new[] { new PointF(gx, gy), new PointF(gx + S(3.5f), gy + S(3.5f)), new PointF(gx + S(10), gy - S(4)) });
                    else if (f.State == FeatureState.No) g.DrawLine(p, gx + S(1), gy, gx + S(9), gy);
                    else
                    {
                        g.DrawLine(p, gx + S(5), gy - S(5), gx + S(5), gy + S(1));
                        using (var db = new SolidBrush(c)) g.FillEllipse(db, gx + S(4), gy + S(3), S(2.2f), S(2.2f));
                    }
                }
                using (var tb = new SolidBrush(lit ? Theme.Text : Theme.Muted))
                    g.DrawString(PillText(f), fPill, tb, new RectangleF(pr.X + S(24), pr.Y, pr.Width - S(26), pr.Height), new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap });
                if (!string.IsNullOrEmpty(f.Help))
                {
                    string state = f.State == FeatureState.Yes ? "Supported" : f.State == FeatureState.Partial ? "Partly supported" : f.State == FeatureState.Warn ? "Needs attention" : "Not advertised";
                    tips.Add(new Tip { Rect = pr, Title = f.Name + "  -  " + state, Text = f.Help });
                }
            }
        }

        // ---------------------------------------------------------------- detail sections

        private void DrawSection(Graphics g, Placed p)
        {
            var r = p.Rect;
            var sec = p.Sec;
            bool hov = new RectangleF(r.X, r.Y, r.Width, S(34)).Contains(new PointF(mouse.X, mouse.Y + scroll));
            using (var path = Theme.RoundRect(r, S(8)))
            {
                using (var bg = new SolidBrush(sec.Supported ? (hov && p.Collapsed ? Theme.Hover : Theme.Surface2) : Theme.Surface)) g.FillPath(bg, path);
                using (var pen = new Pen(Theme.Border)) { if (!sec.Supported) pen.DashStyle = DashStyle.Dash; g.DrawPath(pen, path); }
            }
            headers.Add(new KeyValuePair<RectangleF, string>(new RectangleF(r.X, r.Y, r.Width, S(34)), sec.Title));

            // chevron
            float cx = r.X + S(16), cy = r.Y + S(18);
            using (var cp = new Pen(hov ? Theme.Accent : Theme.Muted, S(1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (p.Collapsed) g.DrawLines(cp, new[] { new PointF(cx - S(2), cy - S(4)), new PointF(cx + S(2), cy), new PointF(cx - S(2), cy + S(4)) });
                else g.DrawLines(cp, new[] { new PointF(cx - S(4), cy - S(2)), new PointF(cx, cy + S(2)), new PointF(cx + S(4), cy - S(2)) });
            }
            using (var tb = new SolidBrush(sec.Supported ? Theme.Text : Theme.Muted))
            {
                g.DrawString(sec.Title, fTitle, tb, r.X + S(26), r.Y + S(9));
                float tw = g.MeasureString(sec.Title, fTitle).Width;
                DrawInfoIcon(g, r.X + S(26) + tw + S(3), r.Y + S(12), sec.Title, PhyHelp.Section(sec.Title));
            }
            string badge = sec.Badge;
            if (p.Collapsed && sec.Supported && badge.Length == 0) badge = sec.Rows.Count + " fields";
            if (badge.Length > 0)
            {
                var bc = ToneColor(sec.BadgeTone);
                var bsz = g.MeasureString(badge, fBadge);
                float bw = Math.Min(bsz.Width + S(14), r.Width * (p.Collapsed ? 0.6f : 0.45f));
                var br = new RectangleF(r.Right - bw - S(10), r.Y + S(9), bw, S(19));
                using (var bp = Theme.RoundRect(br, S(9.5f)))
                using (var bb = new SolidBrush(Theme.Alpha(bc, 40)))
                    g.FillPath(bb, bp);
                using (var tb = new SolidBrush(bc))
                    g.DrawString(badge, fBadge, tb, new RectangleF(br.X + S(7), br.Y + (br.Height - bsz.Height) / 2, br.Width - S(10), bsz.Height), OneLine);
            }
            if (p.Collapsed) return;
            using (var lp = new Pen(Theme.Border)) g.DrawLine(lp, r.X + S(10), r.Y + S(35), r.Right - S(10), r.Y + S(35));

            bool raw = sec.Title.StartsWith("Raw");
            float subW = p.SubW > 0 ? p.SubW : r.Width;
            float valueW = subW - p.NameW - S(28);
            float y = r.Y + S(40);
            float colX = r.X, valueX = colX + S(14) + p.NameW;
            int band = 0;
            using (var nb = new SolidBrush(Theme.Muted))
            {
                for (int i = 0; i < sec.Rows.Count; i++)
                {
                    int bi = p.Breaks.IndexOf(i);
                    if (bi > 0)
                    {
                        // next row column
                        colX = r.X + bi * (subW + S(14));
                        valueX = colX + S(14) + p.NameW;
                        y = r.Y + S(40);
                        band = 0;
                        using (var dp = new Pen(Theme.Alpha(Theme.Border, 160)))
                            g.DrawLine(dp, colX - S(7), r.Y + S(42), colX - S(7), r.Bottom - S(10));
                    }
                    var row = sec.Rows[i];
                    float rh = p.RowHeights[i];
                    if (!OnScreen(new RectangleF(colX, y, subW, rh))) { y += rh; band++; continue; }
                    if (band++ % 2 == 1)
                        using (var zb = new SolidBrush(Theme.Alpha(Color.White, 6)))
                            g.FillRectangle(zb, colX + S(6), y - S(2), subW - S(12), rh);
                    float nameW = p.NameW - S(24);
                    g.DrawString(row.Name, fName, nb, new RectangleF(colX + S(12), y + S(1), nameW, rh), Wrap);
                    string help = raw ? null : PhyHelp.Row(row.Name);
                    if (help != null)
                    {
                        var ns = g.MeasureString(row.Name.TrimEnd(), fName, (int)nameW, Wrap);
                        float ix = ns.Height > fName.GetHeight(g) * 1.5f ? colX + S(12) + nameW + S(2) : colX + S(12) + ns.Width + S(4);
                        DrawInfoIcon(g, ix, y + S(2), row.Name.Trim(), help);
                    }
                    if (IsYesNo(row.Value))
                    {
                        bool yes = row.Value == "Yes";
                        Color c = yes ? Theme.Good : Theme.Muted;
                        var dr = new RectangleF(valueX, y + S(1), S(13), S(13));
                        using (var db = new SolidBrush(Theme.Alpha(c, yes ? 50 : 25))) g.FillEllipse(db, dr);
                        using (var pen = new Pen(c, S(1.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        {
                            if (yes) g.DrawLines(pen, new[] { new PointF(dr.X + S(3.2f), dr.Y + S(6.8f)), new PointF(dr.X + S(5.6f), dr.Y + S(9.2f)), new PointF(dr.X + S(9.8f), dr.Y + S(4)) });
                            else g.DrawLine(pen, dr.X + S(4), dr.Y + S(6.5f), dr.X + S(9), dr.Y + S(6.5f));
                        }
                        using (var vb = new SolidBrush(ToneColor(row.Tone)))
                            g.DrawString(row.Value, fValue, vb, new RectangleF(valueX + S(18), y, valueW - S(18), rh), Wrap);
                    }
                    else
                        using (var vb = new SolidBrush(ToneColor(row.Tone)))
                            g.DrawString(row.Value ?? "", raw ? fMono : fValue, vb, new RectangleF(valueX, y, valueW, rh), Wrap);
                    y += rh;
                }
            }
        }

        // ---------------------------------------------------------------- (i) icons and tooltip

        private void DrawInfoIcon(Graphics g, float x, float y, string title, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            float d = S(13);
            var rc = new RectangleF(x, y, d, d);
            bool hot = hoverTip != null && hoverTip.Text == text && hoverTip.Title == title;
            var c = hot ? Theme.Accent : Theme.Alpha(Theme.Muted, 170);
            using (var pen = new Pen(c, S(1.2f))) g.DrawEllipse(pen, rc);
            if (hot) using (var fb = new SolidBrush(Theme.Alpha(Theme.Accent, 45))) g.FillEllipse(fb, rc);
            using (var b = new SolidBrush(c))
            {
                float cx = x + d / 2;
                g.FillEllipse(b, cx - S(1.1f), y + S(2.6f), S(2.2f), S(2.2f));
                g.FillRectangle(b, cx - S(0.9f), y + S(5.6f), S(1.8f), S(4.8f));
            }
            tips.Add(new Tip { Rect = rc, Title = title, Text = text });
        }

        private void DrawTooltip(Graphics g)
        {
            if (hoverTip == null) return;
            var r = hoverTip.Rect; r.Y -= scroll;
            float maxW = Math.Min(S(340), Width - S(24));
            float tw = maxW - S(20);
            var th = g.MeasureString(hoverTip.Title, fBadge, (int)tw, Wrap);
            var tx = g.MeasureString(hoverTip.Text, fValue, (int)tw, Wrap);
            float w = Math.Max(th.Width, tx.Width) + S(22), h = th.Height + tx.Height + S(22);
            float x = Math.Max(S(4), Math.Min(r.X - S(10), Width - w - S(14)));
            float y = r.Bottom + S(6);
            if (y + h > Height - S(4)) y = Math.Max(S(4), r.Y - h - S(6));
            var box = new RectangleF(x, y, w, h);
            using (var path = Theme.RoundRect(box, S(7)))
            {
                var sh = box; sh.Offset(0, S(3));
                using (var sp = Theme.RoundRect(sh, S(7)))
                using (var sb = new SolidBrush(Color.FromArgb(110, 0, 0, 0))) g.FillPath(sb, sp);
                using (var bg = new SolidBrush(Theme.Bg)) g.FillPath(bg, path);
                using (var pen = new Pen(Theme.Alpha(Theme.Accent, 150))) g.DrawPath(pen, path);
            }
            using (var ab = new SolidBrush(Theme.Accent))
                g.DrawString(hoverTip.Title, fBadge, ab, new RectangleF(x + S(11), y + S(9), tw, th.Height + S(2)), Wrap);
            using (var tb = new SolidBrush(Theme.Text))
                g.DrawString(hoverTip.Text, fValue, tb, new RectangleF(x + S(11), y + S(13) + th.Height, tw, tx.Height + S(2)), Wrap);
        }
    }
}
