// Custom-drawn visual controls: adapter cards, connection stepper, KPI tiles, channel map and live chart.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace WifiBssidConnector
{
    internal abstract class DarkControl : Control
    {
        protected readonly float UiScale;

        protected DarkControl(float scale)
        {
            UiScale = scale;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Theme.Surface;
            ForeColor = Theme.Text;
        }

        protected float S(float v) { return v * UiScale; }

        protected static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        }

        protected static void DrawWifiGlyph(Graphics g, float cx, float cy, float size, Color c, int bars)
        {
            using (var pen = new Pen(c, Math.Max(1.5f, size / 9)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                for (int i = 1; i <= 3; i++)
                {
                    float r = size * i / 3f;
                    pen.Color = i <= bars ? c : Theme.Alpha(c, 60);
                    g.DrawArc(pen, cx - r, cy - r, 2 * r, 2 * r, 225, 90);
                }
            }
            using (var b = new SolidBrush(c)) g.FillEllipse(b, cx - size / 9, cy - size / 9, size / 4.5f, size / 4.5f);
        }
    }

    // ====================================================================== adapter card

    internal class AdapterCard : DarkControl
    {
        public readonly WlanInterfaceInfo Adapter;
        private bool selected, hover;
        public string StateText = "";
        public string ConnectedSsid = "";
        public string ConnectedBssid = "";
        public bool Disabled;           // adapter is turned off in Windows; clicking the card enables it
        public bool Working;            // enable/disable in progress
        public bool IsLan;              // wired / other non-Wi-Fi adapter: shows link state, speed and IP instead of SSID
        public bool LanUp;
        public string LanLine = "";
        public event Action ToggleRequested;   // the on/off switch was clicked
        private RectangleF toggleRect;
        private bool hoverToggle;
        private Point downAt;

        public AdapterCard(WlanInterfaceInfo adapter, float scale) : base(scale)
        {
            Adapter = adapter;
            Size = new Size((int)S(370), (int)S(66));
            Margin = new Padding(0, 0, (int)S(10), 0);
            Cursor = Cursors.Hand;
            BackColor = Theme.Bg;
        }

        public bool Selected
        {
            get { return selected; }
            set { selected = value; Invalidate(); }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; hoverToggle = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool h = toggleRect.Contains(e.Location);
            if (h != hoverToggle) { hoverToggle = h; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseDown(MouseEventArgs e) { downAt = e.Location; base.OnMouseDown(e); }

        protected override void OnClick(EventArgs e)
        {
            // a click on the switch toggles the adapter instead of selecting the card
            if (toggleRect.Contains(downAt))
            {
                if (!Working && ToggleRequested != null) ToggleRequested();
                return;
            }
            base.OnClick(e);
        }

        /// <summary>On/off switch at the bottom right, with its label. Returns the left edge of the label.</summary>
        private float DrawSwitch(Graphics g, Font f, bool on)
        {
            toggleRect = new RectangleF(Width - S(54), S(40), S(40), S(20));
            var r = toggleRect;
            Color track = Working ? Theme.Surface2 : on ? (hoverToggle ? Theme.AccentHover : Theme.Accent) : (hoverToggle ? Theme.Hover : Theme.Surface2);
            using (var path = Theme.RoundRect(r, r.Height / 2))
            {
                using (var b = new SolidBrush(track)) g.FillPath(b, path);
                using (var p = new Pen(on && !Working ? track : hoverToggle ? Theme.Accent : Theme.Border)) g.DrawPath(p, path);
            }
            float d = r.Height - S(6);
            float kx = Working ? r.X + (r.Width - d) / 2 : on ? r.Right - d - S(3) : r.X + S(3);
            using (var kb = new SolidBrush(on && !Working ? Color.White : Theme.Muted)) g.FillEllipse(kb, kx, r.Y + S(3), d, d);
            string label = Working ? (on ? "Turning off..." : "Turning on...") : hoverToggle ? (on ? "Turn off" : "Turn on") : on ? "On" : "Off";
            var sz = g.MeasureString(label, f);
            float lx = r.X - sz.Width - S(4);
            using (var lb = new SolidBrush(hoverToggle || Working ? Theme.Text : on ? Theme.Accent : Theme.Muted))
                g.DrawString(label, f, lb, lx, r.Y + (r.Height - sz.Height) / 2);
            return lx;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Smooth(g);
            g.Clear(Theme.Bg);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.RoundRect(r, S(8)))
            {
                using (var b = new SolidBrush(selected ? Theme.Selection : hover ? Theme.Hover : Theme.Surface)) g.FillPath(b, path);
                using (var p = new Pen(selected ? Theme.Accent : Theme.Border, selected ? 1.5f : 1f)) g.DrawPath(p, path);
            }

            if (Disabled) { PaintDisabled(g); return; }

            bool connected = IsLan ? LanUp : ConnectedSsid.Length > 0;
            if (IsLan) DrawLanGlyph(g, S(28), S(36), S(22), connected ? Theme.Accent : Theme.Muted);
            else DrawWifiGlyph(g, S(28), S(42), S(18), connected ? Theme.Accent : Theme.Muted, connected ? 3 : 1);

            float x = S(54);
            using (var f1 = Theme.SemiBold(10f))
            using (var f2 = Theme.Font(8.5f))
            using (var tb = new SolidBrush(Theme.Text))
            using (var mb = new SolidBrush(Theme.Muted))
            {
                var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                // state pill
                Color sc = connected ? Theme.Good : Theme.Muted;
                var sz = g.MeasureString(StateText, f2);
                var pill = new RectangleF(Width - sz.Width - S(22), S(9), sz.Width + S(12), S(18));
                g.DrawString(Adapter.Name, f1, tb, new RectangleF(x, S(7), pill.X - x - S(6), S(20)), fmt);
                using (var pp = Theme.RoundRect(pill, S(9)))
                using (var pb = new SolidBrush(Theme.Alpha(sc, 40)))
                    g.FillPath(pb, pp);
                using (var sb = new SolidBrush(sc)) g.DrawString(StateText, f2, sb, pill.X + S(6), pill.Y + S(1));

                g.DrawString(Adapter.Description, f2, mb, new RectangleF(x, S(27), Width - x - S(10), S(17)), fmt);
                float lx = DrawSwitch(g, f2, true);
                string line3 = IsLan ? LanLine : connected ? ConnectedSsid + "  ·  " + ConnectedBssid : "MAC " + Adapter.Mac;
                using (var cb = new SolidBrush(connected ? Theme.Accent : Theme.Muted))
                    g.DrawString(line3, f2, cb, new RectangleF(x, S(44), lx - x - S(6), S(17)), fmt);
            }
        }

        /// <summary>An Ethernet (RJ45) socket centred on cx, cy.</summary>
        private void DrawLanGlyph(Graphics g, float cx, float cy, float size, Color c)
        {
            float w = size, h = size * 0.82f;
            float l = cx - w / 2, t = cy - h / 2;
            using (var p = new Pen(c, Math.Max(1.5f, size / 12)) { LineJoin = LineJoin.Round })
            {
                // socket outline with the latch notch at the bottom
                var pts = new[]
                {
                    new PointF(l, t), new PointF(l + w, t), new PointF(l + w, t + h * 0.72f),
                    new PointF(l + w * 0.70f, t + h * 0.72f), new PointF(l + w * 0.70f, t + h),
                    new PointF(l + w * 0.30f, t + h), new PointF(l + w * 0.30f, t + h * 0.72f),
                    new PointF(l, t + h * 0.72f), new PointF(l, t)
                };
                g.DrawLines(p, pts);
            }
            using (var b = new SolidBrush(c))
                for (int i = 0; i < 4; i++)
                    g.FillRectangle(b, l + w * (0.2f + i * 0.18f), t + h * 0.14f, Math.Max(1.5f, w * 0.07f), h * 0.3f);
        }

        private void PaintDisabled(Graphics g)
        {
            // dashed outline, crossed-out glyph, and the switch in the off position
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.RoundRect(r, S(8)))
            {
                using (var b = new SolidBrush(hover ? Theme.Hover : Theme.Bg)) g.FillPath(b, path);
                using (var p = new Pen(Theme.Border) { DashStyle = DashStyle.Dash }) g.DrawPath(p, path);
            }
            if (IsLan) DrawLanGlyph(g, S(28), S(36), S(22), Theme.Alpha(Theme.Muted, 150));
            else DrawWifiGlyph(g, S(28), S(42), S(18), Theme.Alpha(Theme.Muted, 150), 0);
            using (var xp = new Pen(Theme.Bad, S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(xp, S(15), S(22), S(41), S(46));

            float x = S(54);
            using (var f1 = Theme.SemiBold(10f))
            using (var f2 = Theme.Font(8.5f))
            using (var tb = new SolidBrush(Theme.Alpha(Theme.Text, 190)))
            using (var mb = new SolidBrush(Theme.Muted))
            {
                var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                string state = "Disabled";
                var sz = g.MeasureString(state, f2);
                var pill = new RectangleF(Width - sz.Width - S(22), S(9), sz.Width + S(12), S(18));
                using (var pp = Theme.RoundRect(pill, S(9)))
                using (var pb = new SolidBrush(Theme.Alpha(Theme.Warn, 40)))
                    g.FillPath(pb, pp);
                using (var sb = new SolidBrush(Theme.Warn)) g.DrawString(state, f2, sb, pill.X + S(6), pill.Y + S(1));
                g.DrawString(Adapter.Name, f1, tb, new RectangleF(x, S(7), pill.X - x - S(6), S(20)), fmt);
                g.DrawString(Adapter.Description, f2, mb, new RectangleF(x, S(27), Width - x - S(10), S(17)), fmt);

                float lx = DrawSwitch(g, f2, false);
                g.DrawString("Turned off in Windows", f2, mb, new RectangleF(x, S(44), lx - x - S(6), S(17)), fmt);
            }
        }
    }

    // ====================================================================== stepper

    internal class Stepper : DarkControl
    {
        public enum StepState { Pending, Active, Done, Failed }

        private readonly string[] steps;
        private readonly StepState[] states;
        private readonly Timer anim = new Timer();
        private float phase;
        public string Caption = "Pick an access point and press Connect";

        public Stepper(string[] steps, float scale) : base(scale)
        {
            this.steps = steps;
            states = new StepState[steps.Length];
            anim.Interval = 40;
            anim.Tick += delegate { phase += 0.08f; Invalidate(); };
        }

        public void Reset()
        {
            for (int i = 0; i < states.Length; i++) states[i] = StepState.Pending;
            Update2();
        }

        /// <summary>Marks a step active and all earlier pending/active steps done.</summary>
        public void Activate(int index)
        {
            for (int i = 0; i < index; i++) if (states[i] != StepState.Failed) states[i] = StepState.Done;
            states[index] = StepState.Active;
            Update2();
        }

        public void Set(int index, StepState s)
        {
            states[index] = s;
            Update2();
        }

        /// <summary>Fails whichever step is active (or the first pending one).</summary>
        public void FailCurrent()
        {
            int i = Array.IndexOf(states, StepState.Active);
            if (i < 0) i = Array.IndexOf(states, StepState.Pending);
            if (i >= 0) states[i] = StepState.Failed;
            Update2();
        }

        private void Update2()
        {
            anim.Enabled = states.Contains(StepState.Active);
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) anim.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Smooth(g);
            g.Clear(BackColor);
            int n = steps.Length;
            float left = S(18), right = Width - S(18);
            float cy = S(16), rad = S(9);
            float stepW = n > 1 ? (right - left) / (n - 1) : 0;

            using (var f = Theme.Font(8.5f))
            using (var fb = Theme.SemiBold(8.5f))
            {
                for (int i = 0; i < n - 1; i++)
                {
                    float x1 = left + i * stepW + rad + S(4), x2 = left + (i + 1) * stepW - rad - S(4);
                    Color lc = states[i] == StepState.Done ? Theme.Good : Theme.Border;
                    using (var p = new Pen(lc, S(2))) g.DrawLine(p, x1, cy, x2, cy);
                }
                for (int i = 0; i < n; i++)
                {
                    float cx = left + i * stepW;
                    var st = states[i];
                    Color c = st == StepState.Done ? Theme.Good : st == StepState.Failed ? Theme.Bad : st == StepState.Active ? Theme.Accent : Theme.Border;
                    if (st == StepState.Active)
                    {
                        float pulse = (float)(0.5 + 0.5 * Math.Sin(phase * 2));
                        float pr = rad + S(3) + pulse * S(5);
                        using (var pb = new SolidBrush(Theme.Alpha(Theme.Accent, (int)(90 * (1 - pulse)))))
                            g.FillEllipse(pb, cx - pr, cy - pr, 2 * pr, 2 * pr);
                    }
                    using (var b = new SolidBrush(st == StepState.Pending ? Theme.Surface2 : c))
                        g.FillEllipse(b, cx - rad, cy - rad, 2 * rad, 2 * rad);
                    using (var p = new Pen(c, S(1.5f))) g.DrawEllipse(p, cx - rad, cy - rad, 2 * rad, 2 * rad);
                    using (var p = new Pen(Theme.Bg, S(2)))
                    {
                        p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                        if (st == StepState.Done)
                            g.DrawLines(p, new[] { new PointF(cx - S(4), cy), new PointF(cx - S(1), cy + S(3)), new PointF(cx + S(4.5f), cy - S(3.5f)) });
                        else if (st == StepState.Failed)
                        {
                            g.DrawLine(p, cx - S(3.5f), cy - S(3.5f), cx + S(3.5f), cy + S(3.5f));
                            g.DrawLine(p, cx + S(3.5f), cy - S(3.5f), cx - S(3.5f), cy + S(3.5f));
                        }
                    }
                    var font = st == StepState.Active ? fb : f;
                    var tc = st == StepState.Pending ? Theme.Muted : st == StepState.Failed ? Theme.Bad : Theme.Text;
                    var sz = g.MeasureString(steps[i], font);
                    float tx = Math.Max(0, Math.Min(Width - sz.Width, cx - sz.Width / 2));
                    using (var tb = new SolidBrush(tc)) g.DrawString(steps[i], font, tb, tx, cy + rad + S(5));
                }
            }
        }
    }

    // ====================================================================== KPI tile

    internal class KpiTile : DarkControl
    {
        public string Title;
        public string Value = "—";
        public string Sub = "";
        public Color Accent = Theme.Accent;
        public float? Gauge;

        public KpiTile(string title, float scale) : base(scale)
        {
            Title = title;
            Margin = new Padding((int)S(4));
            BackColor = Theme.Surface;
        }

        public void Set(string value, string sub, Color accent, float? gauge)
        {
            if (value == Value && sub == Sub && accent == Accent && gauge == Gauge) return;
            Value = value; Sub = sub; Accent = accent; Gauge = gauge;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Smooth(g);
            g.Clear(BackColor);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.RoundRect(r, S(8)))
            {
                using (var b = new SolidBrush(Theme.Surface2)) g.FillPath(b, path);
                using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
            }
            using (var ab = new SolidBrush(Accent)) g.FillRectangle(ab, S(1), S(12), S(3), Height - S(24));

            float gaugeW = Gauge.HasValue ? Math.Min(Height - S(20), S(58)) : 0;
            float textW = Width - S(16) - gaugeW - S(8);
            var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            using (var ft = Theme.SemiBold(8f))
            using (var fv = Theme.SemiBold(15f))
            using (var fs = Theme.Font(8.5f))
            using (var mb = new SolidBrush(Theme.Muted))
            using (var tb = new SolidBrush(Theme.Text))
            {
                g.DrawString(Title.ToUpperInvariant(), ft, mb, new RectangleF(S(14), S(9), textW, S(16)), fmt);
                g.DrawString(Value, fv, tb, new RectangleF(S(12), S(25), textW, S(32)), fmt);
                g.DrawString(Sub, fs, mb, new RectangleF(S(14), Height - S(26), textW, S(18)), fmt);
            }

            if (Gauge.HasValue)
            {
                float d = gaugeW - S(6);
                var gr = new RectangleF(Width - gaugeW - S(8) + S(3), (Height - d) / 2, d, d);
                using (var p = new Pen(Theme.Border, S(6)))
                    g.DrawArc(p, gr, 135, 270);
                using (var p = new Pen(Accent, S(6)))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    float sweep = 270 * Math.Max(0.01f, Gauge.Value);
                    g.DrawArc(p, gr, 135, sweep);
                }
                using (var f = Theme.SemiBold(9f))
                using (var b = new SolidBrush(Theme.Text))
                {
                    string pct = (int)Math.Round(Gauge.Value * 100) + "%";
                    var sz = g.MeasureString(pct, f);
                    g.DrawString(pct, f, b, gr.X + (gr.Width - sz.Width) / 2, gr.Y + (gr.Height - sz.Height) / 2);
                }
            }
        }
    }

    // ====================================================================== channel map

    /// <summary>Spectrum-style view: every AP is a curve spanning its channel width, its height = signal strength.</summary>
    internal class SpectrumChart : DarkControl
    {
        private static readonly string[] Bands = { "2.4 GHz", "5 GHz", "6 GHz" };

        private List<BssInfo> items = new List<BssInfo>();
        private readonly List<KeyValuePair<BssInfo, GraphicsPath>> shapes = new List<KeyValuePair<BssInfo, GraphicsPath>>();
        private readonly RectangleF[] tabRects = new RectangleF[3];
        private string band = "2.4 GHz";
        private string focusSsid;
        private BssInfo selected, hover, externalHover;
        private Point mouse = new Point(-1, -1);
        public string ConnectedBssid = "";
        public event Action<BssInfo> BssClicked;

        public SpectrumChart(float scale) : base(scale)
        {
            Cursor = Cursors.Default;
        }

        public string Band
        {
            get { return band; }
            set { band = value; Invalidate(); }
        }

        public void SetData(List<BssInfo> list)
        {
            items = list ?? new List<BssInfo>();
            if (!items.Any(b => b.Band == band))
            {
                var best = items.GroupBy(b => b.Band).Where(x => Bands.Contains(x.Key)).OrderByDescending(x => x.Count()).FirstOrDefault();
                if (best != null) band = best.Key;
            }
            Invalidate();
        }

        public string FocusSsid
        {
            get { return focusSsid; }
            set { focusSsid = value; Invalidate(); }
        }

        public BssInfo Selected
        {
            get { return selected; }
            set
            {
                selected = value;
                if (value != null && Bands.Contains(value.Band)) band = value.Band;
                Invalidate();
            }
        }

        public BssInfo ExternalHover
        {
            set { externalHover = value; Invalidate(); }
        }

        internal static void Domain(string band, out int fmin, out int fmax, out int[] ticks, out int baseF)
        {
            if (band == "5 GHz")
            {
                fmin = 5165; fmax = 5900; baseF = 5000;
                ticks = new[] { 36, 44, 52, 60, 100, 108, 116, 124, 132, 140, 149, 157, 165, 173 };
            }
            else if (band == "6 GHz")
            {
                fmin = 5935; fmax = 7125; baseF = 5950;
                var t = new List<int>();
                for (int c = 1; c <= 233; c += 16) t.Add(c);
                ticks = t.ToArray();
            }
            else
            {
                fmin = 2397; fmax = 2497; baseF = 2407;
                ticks = Enumerable.Range(1, 14).ToArray();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.Location;
            var h = HitTest(e.Location);
            bool overTab = tabRects.Any(t => t.Contains(e.Location));
            Cursor = (h != null || overTab) ? Cursors.Hand : Cursors.Default;
            if (h != hover) hover = h;
            Invalidate();
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            mouse = new Point(-1, -1);
            hover = null;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            for (int i = 0; i < 3; i++)
                if (tabRects[i].Contains(e.Location)) { band = Bands[i]; hover = null; Invalidate(); return; }
            var h = HitTest(e.Location);
            if (h != null && BssClicked != null) BssClicked(h);
            base.OnMouseClick(e);
        }

        private BssInfo HitTest(Point p)
        {
            // Prefer the weakest shape that contains the point: inner (weaker) curves stay clickable.
            BssInfo best = null;
            foreach (var kv in shapes)
                if (kv.Value.IsVisible(p) && (best == null || kv.Key.Rssi < best.Rssi)) best = kv.Key;
            return best;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Smooth(g);
            g.Clear(BackColor);
            foreach (var kv in shapes) kv.Value.Dispose();
            shapes.Clear();

            int fmin, fmax, baseF;
            int[] ticks;
            Domain(band, out fmin, out fmax, out ticks, out baseF);
            var plot = new RectangleF(S(46), S(40), Width - S(46) - S(14), Height - S(40) - S(36));
            if (plot.Width < 50 || plot.Height < 40) return;
            Func<double, float> X = f => plot.Left + (float)((f - fmin) / (double)(fmax - fmin)) * plot.Width;
            Func<double, float> Y = dbm => plot.Top + (float)((-20 - Math.Max(-100, Math.Min(-20, dbm))) / 80.0) * plot.Height;

            using (var small = Theme.Font(8f))
            using (var mutedB = new SolidBrush(Theme.Muted))
            using (var gridP = new Pen(Theme.GridLine))
            {
                // band tabs
                using (var tf = Theme.SemiBold(9f))
                {
                    float tx = Width - S(14);
                    for (int i = 2; i >= 0; i--)
                    {
                        int count = items.Count(b => b.Band == Bands[i]);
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
                g.DrawString("Signal (dBm) by channel  -  hover for details, click to select", small, mutedB, S(4), S(10));

                // DFS shading on 5 GHz
                if (band == "5 GHz")
                {
                    float d1 = X(5250), d2 = X(5730);
                    using (var b = new SolidBrush(Theme.Alpha(Theme.Warn, 10))) g.FillRectangle(b, d1, plot.Top, d2 - d1, plot.Height);
                    using (var b = new SolidBrush(Theme.Alpha(Theme.Warn, 120))) g.DrawString("DFS (radar) channels", small, b, d1 + S(4), plot.Top + S(2));
                }

                // horizontal grid
                int dbStep = plot.Height / 8 < S(16) ? 20 : 10;
                for (int dbm = -20; dbm >= -100; dbm -= dbStep)
                {
                    float y = Y(dbm);
                    g.DrawLine(gridP, plot.Left, y, plot.Right, y);
                    string s = dbm.ToString();
                    var sz = g.MeasureString(s, small);
                    g.DrawString(s, small, mutedB, plot.Left - sz.Width - S(4), y - sz.Height / 2);
                }
                // channel ticks
                foreach (int ch in ticks)
                {
                    int f = (band == "2.4 GHz" && ch == 14) ? 2484 : baseF + 5 * ch;
                    float x = X(f);
                    g.DrawLine(gridP, x, plot.Top, x, plot.Bottom);
                    string s = ch.ToString();
                    var sz = g.MeasureString(s, small);
                    g.DrawString(s, small, mutedB, x - sz.Width / 2, plot.Bottom + S(4));
                }
                var cap = "Channel";
                var csz = g.MeasureString(cap, small);
                g.DrawString(cap, small, mutedB, plot.Left + (plot.Width - csz.Width) / 2, plot.Bottom + S(18));
            }

            // AP curves: weakest first so strong ones end up on top
            var list = items.Where(b => b.Band == band).OrderBy(b => b.Rssi).ToList();
            if (list.Count == 0)
            {
                using (var f = Theme.Font(10f))
                using (var b = new SolidBrush(Theme.Muted))
                {
                    string s = items.Count == 0 ? "Select an adapter to scan" : "No access points on " + band;
                    var sz = g.MeasureString(s, f);
                    g.DrawString(s, f, b, plot.Left + (plot.Width - sz.Width) / 2, plot.Top + (plot.Height - sz.Height) / 2);
                }
                return;
            }

            var hl = hover ?? externalHover;
            var labelRects = new List<RectangleF>();
            var labelQueue = new List<KeyValuePair<BssInfo, PointF>>();
            g.SetClip(new RectangleF(plot.Left, plot.Top - S(2), plot.Width, plot.Height + S(2)));
            foreach (var b in list)
            {
                int center = b.CenterFreqMHz > 0 ? b.CenterFreqMHz : b.FreqMHz;
                float x1 = X(center - b.WidthMHz / 2.0), x2 = X(center + b.WidthMHz / 2.0);
                float yTop = Y(b.Rssi), yBot = plot.Bottom;
                var path = new GraphicsPath();
                var pts = new List<PointF>();
                const int N = 48;
                for (int i = 0; i <= N; i++)
                {
                    float t = i / (float)N;
                    float shape = 1f - (float)Math.Pow(2 * t - 1, 8);
                    pts.Add(new PointF(x1 + (x2 - x1) * t, yBot - (yBot - yTop) * shape));
                }
                path.AddLines(pts.ToArray());
                path.CloseFigure();
                shapes.Add(new KeyValuePair<BssInfo, GraphicsPath>(b, path));

                bool focus = focusSsid == null || b.SsidKey == focusSsid;
                bool isSel = selected != null && selected.Bssid == b.Bssid;
                bool isHov = hl != null && hl.Bssid == b.Bssid;
                Color c = Theme.SsidColor(b.SsidKey);
                int fillA = isSel || isHov ? 120 : focus ? (focusSsid == null ? 55 : 85) : 14;
                int lineA = isSel || isHov ? 255 : focus ? 220 : 55;
                using (var brush = new LinearGradientBrush(new RectangleF(x1, yTop - 1, Math.Max(1, x2 - x1), yBot - yTop + 2),
                           Theme.Alpha(c, fillA), Theme.Alpha(c, fillA / 6), LinearGradientMode.Vertical))
                    g.FillPath(brush, path);
                using (var pen = new Pen(isSel ? Color.White : Theme.Alpha(c, lineA), isSel ? S(2.5f) : isHov ? S(2.2f) : focus ? S(1.5f) : S(1)))
                    g.DrawLines(pen, pts.ToArray());

                if (b.Bssid == ConnectedBssid)
                {
                    float cx = (x1 + x2) / 2;
                    using (var cb = new SolidBrush(Theme.Good)) g.FillEllipse(cb, cx - S(4), yTop - S(4), S(8), S(8));
                    using (var cp = new Pen(Theme.Bg, S(1.5f))) g.DrawEllipse(cp, cx - S(4), yTop - S(4), S(8), S(8));
                }
                if (focus || isSel || isHov) labelQueue.Add(new KeyValuePair<BssInfo, PointF>(b, new PointF((x1 + x2) / 2, yTop)));
            }
            g.ResetClip();

            // labels: strongest first, skip overlaps
            using (var lf = Theme.SemiBold(8.5f))
            {
                foreach (var kv in labelQueue.OrderByDescending(k => (selected != null && k.Key.Bssid == selected.Bssid) ? 1000 : k.Key.Rssi))
                {
                    var b = kv.Key;
                    string s = (b.Ssid.Length > 0 ? b.Ssid : "<hidden>") + "  " + b.Channel;
                    var sz = g.MeasureString(s, lf);
                    var r = new RectangleF(kv.Value.X - sz.Width / 2, kv.Value.Y - sz.Height - S(4), sz.Width, sz.Height);
                    if (r.Top < plot.Top) r.Y = plot.Top + S(2);
                    if (labelRects.Any(x => x.IntersectsWith(r))) continue;
                    labelRects.Add(r);
                    using (var tb = new SolidBrush(Theme.Alpha(Theme.SsidColor(b.SsidKey), 255))) g.DrawString(s, lf, tb, r.X, r.Y);
                }
            }

            // tooltip
            if (hover != null && mouse.X >= 0) DrawTooltip(g, hover);
        }

        private void DrawTooltip(Graphics g, BssInfo b)
        {
            var lines = new[]
            {
                (b.Ssid.Length > 0 ? b.Ssid : "<hidden network>"),
                b.Bssid + (b.Bssid == ConnectedBssid ? "   (connected)" : ""),
                string.Format("{0}  ·  ch {1}  ·  {2} MHz wide", b.Band, b.Channel, b.WidthMHz),
                string.Format("{0} dBm ({1})  ·  {2}", b.Rssi, Theme.SignalWord(b.Rssi), b.Standard),
                b.Security + (b.Stations >= 0 ? string.Format("  ·  {0} clients, {1}% busy", b.Stations, b.ChannelUtil) : "")
            };
            using (var f = Theme.Font(8.5f))
            using (var fb = Theme.SemiBold(9.5f))
            {
                float w = 0, h = S(10);
                for (int i = 0; i < lines.Length; i++)
                {
                    var sz = g.MeasureString(lines[i], i == 0 ? fb : f);
                    w = Math.Max(w, sz.Width);
                    h += sz.Height + S(1);
                }
                w += S(20);
                float x = mouse.X + S(16), y = mouse.Y + S(12);
                if (x + w > Width - S(4)) x = mouse.X - w - S(10);
                if (y + h > Height - S(4)) y = Height - h - S(4);
                var r = new RectangleF(x, y, w, h);
                using (var path = Theme.RoundRect(r, S(6)))
                {
                    using (var bb = new SolidBrush(Color.FromArgb(240, 12, 14, 19))) g.FillPath(bb, path);
                    using (var p = new Pen(Theme.SsidColor(b.SsidKey))) g.DrawPath(p, path);
                }
                float ty = y + S(5);
                for (int i = 0; i < lines.Length; i++)
                {
                    var font = i == 0 ? fb : f;
                    Color c = i == 0 ? Theme.SsidColor(b.SsidKey) : i == 3 ? Theme.SignalColor(b.Rssi) : Theme.Text;
                    using (var tb = new SolidBrush(c)) g.DrawString(lines[i], font, tb, x + S(10), ty);
                    ty += g.MeasureString(lines[i], font).Height + S(1);
                }
            }
        }
    }

    // ====================================================================== live chart

    /// <summary>Rolling chart of the live link: signal (dBm) and Rx/Tx rate (Mbps), with event markers.</summary>
    internal class LiveChart : DarkControl
    {
        private class Sample { public DateTime T; public double? Rssi; public double Rx, Tx; }
        private class Marker { public DateTime T; public string Text; public Color C; }

        private readonly List<Sample> samples = new List<Sample>();
        private readonly List<Marker> markers = new List<Marker>();
        private const double WindowSec = 180;
        private Point mouse = new Point(-1, -1);

        public LiveChart(float scale) : base(scale) { }

        public void AddSample(int? rssi, double rxMbps, double txMbps)
        {
            samples.Add(new Sample { T = DateTime.Now, Rssi = rssi, Rx = rxMbps, Tx = txMbps });
            var cut = DateTime.Now.AddSeconds(-WindowSec - 5);
            samples.RemoveAll(s => s.T < cut);
            markers.RemoveAll(m => m.T < cut);
            Invalidate();
        }

        public void AddMarker(string text, Color c)
        {
            markers.Add(new Marker { T = DateTime.Now, Text = text, C = c });
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e) { mouse = e.Location; Invalidate(); base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { mouse = new Point(-1, -1); Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Smooth(g);
            g.Clear(BackColor);
            var plot = new RectangleF(S(40), S(30), Width - S(40) - S(52), Height - S(30) - S(24));
            if (plot.Width < 50 || plot.Height < 30) return;

            var now = DateTime.Now;
            double maxRate = Math.Max(100, samples.Count > 0 ? samples.Max(s => Math.Max(s.Rx, s.Tx)) * 1.15 : 100);
            double step = maxRate > 2000 ? 1000 : maxRate > 800 ? 500 : maxRate > 300 ? 200 : 100;
            maxRate = Math.Ceiling(maxRate / step) * step;

            Func<DateTime, float> X = t => plot.Right - (float)((now - t).TotalSeconds / WindowSec) * plot.Width;
            Func<double, float> Yd = d => plot.Top + (float)((-20 - Math.Max(-100, Math.Min(-20, d))) / 80.0) * plot.Height;
            Func<double, float> Yr = r => plot.Bottom - (float)(Math.Min(r, maxRate) / maxRate) * plot.Height;

            using (var small = Theme.Font(8f))
            using (var muted = new SolidBrush(Theme.Muted))
            using (var gridP = new Pen(Theme.GridLine))
            {
                int dStep = plot.Height / 4 < S(15) ? 40 : 20;
                for (int d = -20; d >= -100; d -= dStep)
                {
                    float y = Yd(d);
                    g.DrawLine(gridP, plot.Left, y, plot.Right, y);
                    var s = d.ToString();
                    var sz = g.MeasureString(s, small);
                    using (var ab = new SolidBrush(Theme.Alpha(Theme.Accent, 200))) g.DrawString(s, small, ab, plot.Left - sz.Width - S(3), y - sz.Height / 2);
                    string rs = ((int)(maxRate * (d + 100) / 80.0)).ToString();
                    using (var pb = new SolidBrush(Theme.Alpha(Theme.Purple, 200))) g.DrawString(rs, small, pb, plot.Right + S(4), y - sz.Height / 2);
                }
                for (int sec = 0; sec <= WindowSec; sec += 30)
                {
                    float x = plot.Right - (float)(sec / WindowSec) * plot.Width;
                    g.DrawLine(gridP, x, plot.Top, x, plot.Bottom);
                    string s = sec == 0 ? "now" : "-" + sec + "s";
                    var sz = g.MeasureString(s, small);
                    g.DrawString(s, small, muted, x - sz.Width / 2, plot.Bottom + S(4));
                }
            }

            var last = samples.LastOrDefault();
            DrawLegend(g, last);

            if (samples.Count(s => s.Rssi.HasValue) == 0)
            {
                using (var f = Theme.Font(10f))
                using (var b = new SolidBrush(Theme.Muted))
                {
                    string s = "Not connected - live signal and speed appear here";
                    var sz = g.MeasureString(s, f);
                    g.DrawString(s, f, b, plot.Left + (plot.Width - sz.Width) / 2, plot.Top + (plot.Height - sz.Height) / 2);
                }
            }

            g.SetClip(plot);
            // markers
            using (var f = Theme.Font(8f))
            {
                foreach (var m in markers)
                {
                    float x = X(m.T);
                    using (var p = new Pen(Theme.Alpha(m.C, 180), S(1)) { DashStyle = DashStyle.Dash }) g.DrawLine(p, x, plot.Top, x, plot.Bottom);
                    using (var b = new SolidBrush(m.C)) g.DrawString(m.Text, f, b, x + S(3), plot.Top + S(2));
                }
            }
            // series, split into runs where we have data
            foreach (var run in Runs())
            {
                if (run.Count < 2) continue;
                var pr = run.Select(s => new PointF(X(s.T), Yd(s.Rssi.Value))).ToArray();
                var area = new List<PointF>(pr);
                area.Add(new PointF(pr[pr.Length - 1].X, plot.Bottom));
                area.Add(new PointF(pr[0].X, plot.Bottom));
                using (var br = new LinearGradientBrush(plot, Theme.Alpha(Theme.Accent, 70), Theme.Alpha(Theme.Accent, 0), LinearGradientMode.Vertical))
                    g.FillPolygon(br, area.ToArray());
                using (var p = new Pen(Theme.Accent, S(2))) g.DrawLines(p, pr);
                using (var p = new Pen(Theme.Purple, S(1.6f)))
                    g.DrawLines(p, run.Select(s => new PointF(X(s.T), Yr(s.Rx))).ToArray());
                using (var p = new Pen(Theme.Good, S(1.6f)) { DashStyle = DashStyle.Dash })
                    g.DrawLines(p, run.Select(s => new PointF(X(s.T), Yr(s.Tx))).ToArray());
            }
            g.ResetClip();

            // crosshair
            if (plot.Contains(mouse) && samples.Count > 0)
            {
                var near = samples.OrderBy(q => Math.Abs(X(q.T) - mouse.X)).First();
                float x = X(near.T);
                using (var p = new Pen(Theme.Alpha(Theme.Text, 90))) g.DrawLine(p, x, plot.Top, x, plot.Bottom);
                string s = near.Rssi.HasValue
                    ? string.Format("{0:HH:mm:ss}   {1} dBm   Rx {2:0} / Tx {3:0} Mbps", near.T, near.Rssi, near.Rx, near.Tx)
                    : string.Format("{0:HH:mm:ss}   not connected", near.T);
                using (var f = Theme.Font(8.5f))
                {
                    var sz = g.MeasureString(s, f);
                    float tx = Math.Min(Math.Max(plot.Left, x - sz.Width / 2), plot.Right - sz.Width - S(10));
                    var r = new RectangleF(tx, plot.Bottom - sz.Height - S(12), sz.Width + S(10), sz.Height + S(6));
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

        private IEnumerable<List<Sample>> Runs()
        {
            var cur = new List<Sample>();
            foreach (var s in samples)
            {
                if (s.Rssi.HasValue) cur.Add(s);
                else if (cur.Count > 0) { yield return cur; cur = new List<Sample>(); }
            }
            if (cur.Count > 0) yield return cur;
        }

        private void DrawLegend(Graphics g, Sample last)
        {
            var parts = new List<KeyValuePair<string, Color>>
            {
                new KeyValuePair<string, Color>("Signal " + (last != null && last.Rssi.HasValue ? last.Rssi + " dBm" : "-"), Theme.Accent),
                new KeyValuePair<string, Color>("Rx " + (last != null && last.Rssi.HasValue ? last.Rx.ToString("0") + " Mbps" : "-"), Theme.Purple),
                new KeyValuePair<string, Color>("Tx " + (last != null && last.Rssi.HasValue ? last.Tx.ToString("0") + " Mbps" : "-"), Theme.Good)
            };
            float x = S(40);
            using (var f = Theme.SemiBold(9f))
            {
                foreach (var p in parts)
                {
                    using (var b = new SolidBrush(p.Value)) g.FillEllipse(b, x, S(9), S(8), S(8));
                    using (var tb = new SolidBrush(Theme.Text)) g.DrawString(p.Key, f, tb, x + S(12), S(4));
                    x += g.MeasureString(p.Key, f).Width + S(30);
                }
            }
        }
    }

    // ====================================================================== busy bar

    internal class BusyBar : DarkControl
    {
        private readonly Timer anim = new Timer();
        private float pos;

        public BusyBar(float scale) : base(scale)
        {
            Height = Math.Max(2, (int)S(3));
            Dock = DockStyle.Top;
            BackColor = Theme.Bg;
            anim.Interval = 16;
            anim.Tick += delegate { pos += 0.012f; if (pos > 1.3f) pos = -0.3f; Invalidate(); };
        }

        public bool Running
        {
            get { return anim.Enabled; }
            set { anim.Enabled = value; Invalidate(); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) anim.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            if (!anim.Enabled) return;
            float w = Width * 0.3f, x = pos * Width;
            var r = new RectangleF(x - w / 2, 0, w, Height);
            using (var b = new LinearGradientBrush(new RectangleF(r.X - 1, 0, r.Width + 2, Height), Theme.Alpha(Theme.Accent, 0), Theme.Accent, LinearGradientMode.Horizontal))
            {
                var blend = new ColorBlend
                {
                    Positions = new[] { 0f, 0.5f, 1f },
                    Colors = new[] { Theme.Alpha(Theme.Accent, 0), Theme.Accent, Theme.Alpha(Theme.Accent, 0) }
                };
                b.InterpolationColors = blend;
                e.Graphics.FillRectangle(b, r);
            }
        }
    }
}

namespace WifiBssidConnector
{
    // ====================================================================== dark scrollbars for grids

    /// <summary>Thin custom-drawn scrollbar (the native one ignores the dark theme inside DataGridView).</summary>
    internal class DarkScrollBar : DarkControl
    {
        private readonly bool horizontal;
        private int max = 1, large = 1, val;
        private bool hover, dragging;
        private int dragStartMouse, dragStartVal;
        public event Action<int> ValueChanged;

        public DarkScrollBar(bool horizontal, float scale) : base(scale)
        {
            this.horizontal = horizontal;
            BackColor = Theme.Surface;
        }

        public int Value { get { return val; } }

        public void SetRange(int maximum, int largeChange, int value)
        {
            max = Math.Max(1, maximum);
            large = Math.Max(1, Math.Min(largeChange, max));
            val = Math.Max(0, Math.Min(value, max - large));
            Invalidate();
        }

        private float TrackLength { get { return horizontal ? Width : Height; } }

        private RectangleF Thumb()
        {
            float track = TrackLength;
            float len = Math.Max(S(30), track * large / (float)max);
            len = Math.Min(len, track);
            float range = max - large;
            float pos = range > 0 ? (track - len) * val / range : 0;
            return horizontal ? new RectangleF(pos, S(2), len, Height - S(4)) : new RectangleF(S(2), pos, Width - S(4), len);
        }

        private void SetValue(int v)
        {
            v = Math.Max(0, Math.Min(v, max - large));
            if (v == val) return;
            val = v;
            Invalidate();
            if (ValueChanged != null) ValueChanged(val);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            var t = Thumb();
            int m = horizontal ? e.X : e.Y;
            if (t.Contains(e.Location))
            {
                dragging = true;
                dragStartMouse = m;
                dragStartVal = val;
                Capture = true;
            }
            else
            {
                float thumbStart = horizontal ? t.X : t.Y;
                SetValue(val + (m < thumbStart ? -large : large));
            }
            Invalidate();
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging)
            {
                var t = Thumb();
                float len = horizontal ? t.Width : t.Height;
                float free = TrackLength - len;
                if (free > 0)
                {
                    int m = horizontal ? e.X : e.Y;
                    SetValue(dragStartVal + (int)Math.Round((m - dragStartMouse) * (max - large) / free));
                }
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            dragging = false;
            Capture = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Smooth(g);
            g.Clear(BackColor);
            var t = Thumb();
            using (var path = Theme.RoundRect(t, Math.Min(t.Width, t.Height) / 2))
            using (var b = new SolidBrush(dragging ? Theme.Accent : hover ? Theme.Muted : Theme.Border))
                g.FillPath(b, path);
        }
    }

    /// <summary>
    /// Hosts a DataGridView, clips away its native (light) scrollbars and shows dark ones that stay in sync.
    /// </summary>
    internal class DarkGridHost : Panel
    {
        private readonly DataGridView grid;
        private readonly Panel clip;
        private readonly DarkScrollBar h, v;
        private bool syncing;

        public DarkGridHost(DataGridView grid, float scale)
        {
            this.grid = grid;
            Dock = DockStyle.Fill;
            BackColor = Theme.Surface;

            clip = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface };
            h = new DarkScrollBar(true, scale) { Dock = DockStyle.Bottom, Height = (int)(10 * scale), Visible = false };
            v = new DarkScrollBar(false, scale) { Dock = DockStyle.Right, Width = (int)(10 * scale), Visible = false };

            grid.Dock = DockStyle.None;
            grid.ScrollBars = ScrollBars.Both;
            clip.Controls.Add(grid);
            Controls.Add(clip);
            Controls.Add(h);
            Controls.Add(v);

            clip.Resize += delegate { relayouts = 0; LayoutGrid(); };
            foreach (Control c in grid.Controls)
                if (c is ScrollBar) c.VisibleChanged += delegate { BeginInvokeLayout(); };
            h.ValueChanged += x => { try { grid.HorizontalScrollingOffset = x; } catch { } };
            v.ValueChanged += x =>
            {
                try
                {
                    int visibleRows = grid.Rows.GetRowCount(DataGridViewElementStates.Visible);
                    if (visibleRows > 0) grid.FirstDisplayedScrollingRowIndex = Math.Max(0, Math.Min(x, visibleRows - 1));
                }
                catch { }
            };
            grid.Scroll += delegate { Sync(); };
            grid.RowsAdded += delegate { Sync(); };
            grid.RowsRemoved += delegate { Sync(); };
            grid.ColumnWidthChanged += delegate { Sync(); };
            grid.Sorted += delegate { Sync(); };
            grid.MouseWheel += (s, e) =>
            {
                if ((ModifierKeys & Keys.Shift) == 0) return;
                try { grid.HorizontalScrollingOffset = Math.Max(0, grid.HorizontalScrollingOffset - e.Delta); } catch { }
                Sync();
            };
        }

        private void LayoutGrid()
        {
            // Make the grid exactly as much bigger than the clip area as its native scrollbars are, so they
            // fall outside the visible region and the data area matches the clip area.
            int vw = 0, hh = 0;
            foreach (Control c in grid.Controls)
            {
                if (c is VScrollBar && c.Visible) vw = c.Width;
                if (c is HScrollBar && c.Visible) hh = c.Height;
            }
            var want = new Rectangle(0, 0, clip.Width + vw, clip.Height + hh);
            if (grid.Bounds != want) grid.Bounds = want;
            Sync();
        }

        private bool layoutQueued;
        private int relayouts;   // layouts triggered by the grid's own scrollbars since the last real resize

        private void BeginInvokeLayout()
        {
            if (layoutQueued || !IsHandleCreated) { if (!IsHandleCreated) LayoutGrid(); return; }
            // Resizing the grid can make its native scrollbar appear/disappear, which triggers another resize.
            // At some sizes that flips forever, so stop after a few rounds until the host is actually resized.
            if (++relayouts > 4) return;
            layoutQueued = true;
            BeginInvoke((MethodInvoker)delegate { layoutQueued = false; LayoutGrid(); });
        }

        public void Sync()
        {
            if (syncing) return;
            syncing = true;
            try
            {
                int totalW = grid.Columns.GetColumnsWidth(DataGridViewElementStates.Visible);
                bool needH = totalW > clip.Width + 1;
                int rows = grid.Rows.GetRowCount(DataGridViewElementStates.Visible);
                int shown = Math.Max(1, (clip.Height - grid.ColumnHeadersHeight) / Math.Max(1, grid.RowTemplate.Height));
                bool needV = rows > shown;
                if (h.Visible != needH) h.Visible = needH;
                if (v.Visible != needV) v.Visible = needV;
                h.SetRange(totalW, clip.Width, grid.HorizontalScrollingOffset);
                v.SetRange(rows, shown, Math.Max(0, grid.FirstDisplayedScrollingRowIndex));
            }
            finally { syncing = false; }
        }
    }
}
