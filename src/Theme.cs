// Dark theme colours, styled standard controls and small Win32 helpers.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WifiBssidConnector
{
    internal static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(13, 15, 20);
        public static readonly Color Surface = Color.FromArgb(22, 25, 32);
        public static readonly Color Surface2 = Color.FromArgb(30, 34, 43);
        public static readonly Color Hover = Color.FromArgb(37, 43, 55);
        public static readonly Color Border = Color.FromArgb(43, 49, 61);
        public static readonly Color GridLine = Color.FromArgb(34, 39, 49);
        public static readonly Color Text = Color.FromArgb(229, 233, 240);
        public static readonly Color Muted = Color.FromArgb(135, 145, 163);
        public static readonly Color Accent = Color.FromArgb(56, 189, 248);
        public static readonly Color AccentHover = Color.FromArgb(125, 211, 252);
        public static readonly Color Selection = Color.FromArgb(22, 58, 80);
        public static readonly Color Good = Color.FromArgb(52, 211, 153);
        public static readonly Color Warn = Color.FromArgb(251, 191, 36);
        public static readonly Color Bad = Color.FromArgb(248, 113, 113);
        public static readonly Color Purple = Color.FromArgb(167, 139, 250);

        private static readonly Color[] Palette =
        {
            Color.FromArgb(56, 189, 248), Color.FromArgb(167, 139, 250), Color.FromArgb(52, 211, 153),
            Color.FromArgb(251, 146, 60), Color.FromArgb(244, 114, 182), Color.FromArgb(250, 204, 21),
            Color.FromArgb(45, 212, 191), Color.FromArgb(129, 140, 248), Color.FromArgb(248, 113, 113),
            Color.FromArgb(163, 230, 53), Color.FromArgb(232, 121, 249), Color.FromArgb(96, 165, 250)
        };

        /// <summary>Stable colour per SSID so a network has the same colour in the list and on the channel map.</summary>
        public static Color SsidColor(string key)
        {
            uint h = 2166136261;
            foreach (char c in key ?? "") { h ^= c; h *= 16777619; }
            return Palette[h % (uint)Palette.Length];
        }

        public static Color SignalColor(int rssi)
        {
            if (rssi >= -60) return Good;
            if (rssi >= -70) return Warn;
            return Bad;
        }

        public static string SignalWord(int rssi)
        {
            if (rssi >= -55) return "Excellent";
            if (rssi >= -65) return "Good";
            if (rssi >= -72) return "Fair";
            return "Weak";
        }

        public static float SignalFraction(int rssi)
        {
            return Math.Max(0f, Math.Min(1f, (rssi + 95) / 65f));
        }

        public static Color Alpha(Color c, int a)
        {
            return Color.FromArgb(Math.Max(0, Math.Min(255, a)), c);
        }

        public static Font Font(float size, FontStyle style = FontStyle.Regular)
        {
            return new Font("Segoe UI", size, style);
        }

        public static Font SemiBold(float size)
        {
            try { return new Font("Segoe UI Semibold", size); }
            catch { return new Font("Segoe UI", size, FontStyle.Bold); }
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ------------------------------------------------------------------ Win32 helpers

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, string lParam);

        public static void DarkTitleBar(Form f)
        {
            try
            {
                int on = 1;
                if (DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref on, 4);
            }
            catch { }
        }

        /// <summary>Dark scrollbars for the control and its child scrollbars (Windows 10 1809+).</summary>
        public static void DarkScrollbars(Control c)
        {
            try
            {
                SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
                foreach (Control child in c.Controls)
                    if (child is ScrollBar) SetWindowTheme(child.Handle, "DarkMode_Explorer", null);
            }
            catch { }
        }

        public static void Placeholder(TextBox t, string text)
        {
            try { SendMessage(t.Handle, 0x1501, (IntPtr)1, text); } catch { }
        }

        public static void DoubleBuffer(Control c)
        {
            var p = typeof(Control).GetProperty("DoubleBuffered", BindingFlags.NonPublic | BindingFlags.Instance);
            if (p != null) p.SetValue(c, true, null);
        }

        // ------------------------------------------------------------------ styled controls

        public static Button Button(string text, bool primary, float scale)
        {
            var b = new Button();
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            b.BackColor = primary ? Accent : Surface2;
            b.ForeColor = primary ? Bg : Text;
            b.FlatAppearance.BorderColor = primary ? Accent : Border;
            b.FlatAppearance.MouseOverBackColor = primary ? AccentHover : Hover;
            b.FlatAppearance.MouseDownBackColor = primary ? Accent : Border;
            b.Font = primary ? SemiBold(9.5f) : Font(9.5f);
            b.AutoSize = true;
            b.Padding = new Padding((int)(10 * scale), (int)(3 * scale), (int)(10 * scale), (int)(3 * scale));
            b.Margin = new Padding((int)(6 * scale), 0, 0, 0);
            b.Cursor = Cursors.Hand;
            b.EnabledChanged += delegate
            {
                b.BackColor = b.Enabled ? (primary ? Accent : Surface2) : Surface;
                b.ForeColor = b.Enabled ? (primary ? Bg : Text) : Muted;
                b.FlatAppearance.BorderColor = b.Enabled ? (primary ? Accent : Border) : Border;
            };
            return b;
        }

        public static CheckBox Check(string text, float scale)
        {
            var c = new CheckBox();
            c.Text = text;
            c.AutoSize = true;
            c.FlatStyle = FlatStyle.Flat;
            c.ForeColor = Text;
            c.BackColor = Color.Transparent;
            c.FlatAppearance.BorderColor = Border;
            c.FlatAppearance.CheckedBackColor = Accent;
            c.Font = Font(9.5f);
            c.Margin = new Padding((int)(10 * scale), (int)(6 * scale), 0, 0);
            c.Cursor = Cursors.Hand;
            return c;
        }

        public static DataGridView Grid(float scale)
        {
            var g = new DataGridView();
            g.Dock = DockStyle.Fill;
            g.BackgroundColor = Surface;
            g.BorderStyle = BorderStyle.None;
            g.GridColor = GridLine;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            g.EnableHeadersVisualStyles = false;
            g.RowHeadersVisible = false;
            g.AllowUserToAddRows = false;
            g.AllowUserToDeleteRows = false;
            g.AllowUserToResizeRows = false;
            g.AllowUserToOrderColumns = true;
            g.ReadOnly = true;
            g.MultiSelect = false;
            g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.ColumnHeadersHeight = (int)(32 * scale);
            g.RowTemplate.Height = (int)(30 * scale);
            g.ShowCellToolTips = true;
            g.StandardTab = true;

            g.ColumnHeadersDefaultCellStyle.BackColor = Surface2;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Muted;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Surface2;
            g.ColumnHeadersDefaultCellStyle.SelectionForeColor = Muted;
            g.ColumnHeadersDefaultCellStyle.Font = SemiBold(9f);
            g.ColumnHeadersDefaultCellStyle.Padding = new Padding((int)(6 * scale), 0, 0, 0);

            g.DefaultCellStyle.BackColor = Surface;
            g.DefaultCellStyle.ForeColor = Text;
            g.DefaultCellStyle.SelectionBackColor = Selection;
            g.DefaultCellStyle.SelectionForeColor = Color.White;
            g.DefaultCellStyle.Font = Font(9.5f);
            g.DefaultCellStyle.Padding = new Padding((int)(6 * scale), 0, 0, 0);

            DoubleBuffer(g);
            g.HandleCreated += delegate { DarkScrollbars(g); };
            foreach (Control child in g.Controls)
            {
                var sb = child as ScrollBar;
                if (sb == null) continue;
                sb.HandleCreated += delegate { DarkScrollbars(sb); };
                sb.VisibleChanged += delegate { if (sb.IsHandleCreated) DarkScrollbars(sb); };
            }
            return g;
        }

        public static TextBox TextBox(float scale)
        {
            var t = new TextBox();
            t.BackColor = Surface2;
            t.ForeColor = Text;
            t.BorderStyle = BorderStyle.FixedSingle;
            t.Font = Font(9.5f);
            return t;
        }

        public static ContextMenuStrip Menu()
        {
            var m = new ContextMenuStrip();
            m.Renderer = new ToolStripProfessionalRenderer(new DarkColorTable());
            m.BackColor = Surface2;
            m.ForeColor = Text;
            m.ShowImageMargin = false;
            m.Font = Font(9.5f);
            return m;
        }
    }

    internal class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Surface2; } }
        public override Color MenuBorder { get { return Theme.Border; } }
        public override Color MenuItemBorder { get { return Theme.Hover; } }
        public override Color MenuItemSelected { get { return Theme.Hover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Theme.Hover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Theme.Hover; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Surface2; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Surface2; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Surface2; } }
        public override Color SeparatorDark { get { return Theme.Border; } }
        public override Color SeparatorLight { get { return Theme.Border; } }
    }

    /// <summary>A dark panel with a title row (title, subtitle, right-aligned actions) and a body.</summary>
    internal class Card : Panel
    {
        public readonly Panel Body;
        public readonly FlowLayoutPanel Actions;
        private readonly Label subtitle;
        private readonly Label titleLabel;

        public Card(string title, float scale)
        {
            BackColor = Theme.Surface;
            Dock = DockStyle.Fill;
            Padding = new Padding((int)(12 * scale), (int)(8 * scale), (int)(12 * scale), (int)(12 * scale));
            Theme.DoubleBuffer(this);

            Body = new Panel();
            Body.Dock = DockStyle.Fill;
            Body.BackColor = Theme.Surface;

            var header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = (int)(38 * scale);
            header.BackColor = Theme.Surface;

            Actions = new FlowLayoutPanel();
            Actions.Dock = DockStyle.Right;
            Actions.AutoSize = true;
            Actions.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Actions.WrapContents = false;
            Actions.BackColor = Theme.Surface;
            Actions.Padding = new Padding(0, (int)(2 * scale), 0, 0);

            titleLabel = new Label();
            titleLabel.Text = title;
            titleLabel.Dock = DockStyle.Left;
            titleLabel.AutoSize = true;
            titleLabel.ForeColor = Theme.Text;
            titleLabel.Font = Theme.SemiBold(11f);
            titleLabel.Padding = new Padding(0, (int)(6 * scale), 0, 0);

            subtitle = new Label();
            subtitle.Dock = DockStyle.Left;
            subtitle.AutoSize = true;
            subtitle.ForeColor = Theme.Muted;
            subtitle.Font = Theme.Font(9f);
            subtitle.Padding = new Padding((int)(8 * scale), (int)(9 * scale), 0, 0);

            header.Controls.Add(subtitle);
            header.Controls.Add(titleLabel);
            header.Controls.Add(Actions);

            Controls.Add(Body);
            Controls.Add(header);
        }

        public string Title
        {
            get { return titleLabel.Text; }
            set { titleLabel.Text = value; }
        }

        public string Subtitle
        {
            get { return subtitle.Text; }
            set { subtitle.Text = value; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(Theme.Border))
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }
}
