// Dark, visual main window: adapter cards -> SSID grid -> channel map + BSSID grid -> pinned connect -> live dashboard.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using WinTimer = System.Windows.Forms.Timer;

namespace WifiBssidConnector
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main()
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => MessageBox.Show(e.Exception.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);

            WlanClient client;
            try { client = new WlanClient(); }
            catch (Exception ex)
            {
                MessageBox.Show("Could not open the Windows Wi-Fi service. This PC may have no Wi-Fi adapter, or the " +
                                "'WLAN AutoConfig' service is stopped.\n\n" + ex.Message,
                    "Wi-Fi BSSID Connector", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            using (client) Application.Run(new MainForm(client));
        }
    }

    internal class ScanResult
    {
        public bool ScanCompleted;
        public List<BssInfo> Bss;
        public Dictionary<string, AvailableNetwork> Networks;
        public ConnectionInfo Connection;
    }

    public class MainForm : Form
    {
        private static readonly string[] StepNames = { "Profile", "Disconnect", "Associate", "Authenticate", "Connected", "IP address", "Verify BSSID" };

        private readonly WlanClient client;
        private readonly float scale;

        // UI
        private FlowLayoutPanel adapterStrip;
        private readonly List<AdapterCard> cards = new List<AdapterCard>();
        private DataGridView gridSsid, gridBss;
        private TextBox search, report;
        private SpectrumChart spectrum;
        private WaterfallView waterfall;
        private Button tabSpec, tabWater;
        private LiveChart live;
        private PhyView phyView;
        private Button tabConn, tabPhy, tabThr;
        private ThroughputView throughput, liveThroughput;
        private TableLayoutPanel connLayout;
        private bool phyTab, thrTab;
        private Stepper stepper;
        private KpiTile tSignal, tChannel, tRate, tStd, tSec, tIp;
        private Button btnRefresh, btnScan, btnConnect, btnDisconnect, btnCopy;
        private CheckBox chkAuto, chkNewPassword;
        private Label statusLabel;
        private BusyBar busyBar;
        private Card cardSsid, cardBss, cardSpectrum, cardConn;
        private SplitContainer mainSplit, topSplit, rightSplit, connSplit;
        private Font boldFont;

        // timers
        private readonly WinTimer liveTimer = new WinTimer();
        private readonly WinTimer autoScanTimer = new WinTimer();
        private readonly WinTimer connectPoll = new WinTimer();

        // state
        private List<WlanInterfaceInfo> adapters = new List<WlanInterfaceInfo>();
        private List<BssInfo> bssList = new List<BssInfo>();
        private Dictionary<string, AvailableNetwork> networks = new Dictionary<string, AvailableNetwork>();
        private WlanInterfaceInfo currentAdapter;
        private Guid? selectedLan;          // a LAN card is selected: only its throughput is shown
        private string connectedBssid = "";
        private string lastLiveBssid;
        private BssInfo target;
        private string resultHeader = "";
        private bool busy, connecting, populating;
        private DateTime lastReport = DateTime.MinValue;

        public MainForm(WlanClient client)
        {
            this.client = client;
            Text = "Wi-Fi BSSID Connector";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Font(9.5f);
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            ClientSize = new Size(S(1480), S(960));
            MinimumSize = new Size(S(1100), S(720));
            StartPosition = FormStartPosition.CenterScreen;
            boldFont = Theme.SemiBold(9.5f);
            Theme.DoubleBuffer(this);

            BuildUi();

            liveTimer.Interval = 1000;
            liveTimer.Tick += delegate { UpdateLive(false); };
            autoScanTimer.Interval = 15000;
            autoScanTimer.Tick += delegate { if (!busy && !connecting) ScanAsync(true); };
            connectPoll.Interval = 150;
            connectPoll.Tick += delegate { PollConnectState(); };

            HandleCreated += delegate { Theme.DarkTitleBar(this); };
            Load += delegate
            {
                Theme.DarkTitleBar(this);
                mainSplit.SplitterDistance = (int)(mainSplit.Height * 0.57);
                topSplit.SplitterDistance = S(560);
                rightSplit.SplitterDistance = (int)(rightSplit.Height * 0.55);
                connSplit.SplitterDistance = (int)(connSplit.Width * 0.55);
                RefreshAdapters();
                liveTimer.Start();
            };
            FormClosed += delegate { liveTimer.Stop(); autoScanTimer.Stop(); connectPoll.Stop(); };
        }

        private int S(float v) { return (int)Math.Round(v * scale); }

        // ================================================================== layout

        private void BuildUi()
        {
            // ---- header
            var header = new Panel { Dock = DockStyle.Top, Height = S(64), BackColor = Theme.Bg, Padding = new Padding(S(16), S(10), S(16), S(6)) };
            var titleBox = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            var title = new Label { Text = "Wi-Fi BSSID Connector", Font = Theme.SemiBold(15f), ForeColor = Theme.Text, AutoSize = true, Location = new Point(S(40), S(0)) };
            var subtitle = new Label
            {
                Text = "See every access point around you and lock the connection to the exact one you choose",
                Font = Theme.Font(9f), ForeColor = Theme.Muted, AutoSize = true, Location = new Point(S(42), S(28))
            };
            var logo = new LogoGlyph(scale) { Location = new Point(0, S(4)), Size = new Size(S(34), S(34)) };
            titleBox.Controls.Add(title);
            titleBox.Controls.Add(subtitle);
            titleBox.Controls.Add(logo);

            var headerActions = new FlowLayoutPanel
            {
                Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
                BackColor = Theme.Bg, Padding = new Padding(0, S(8), 0, 0)
            };
            chkAuto = Theme.Check("Auto-scan every 15 s", scale);
            chkAuto.CheckedChanged += delegate { autoScanTimer.Enabled = chkAuto.Checked; };
            btnRefresh = Theme.Button("Refresh adapters", false, scale);
            btnRefresh.Click += delegate { RefreshAdapters(); };
            btnScan = Theme.Button("Rescan", true, scale);
            btnScan.Enabled = false;
            btnScan.Click += delegate { ScanAsync(false); };
            headerActions.Controls.AddRange(new Control[] { chkAuto, btnRefresh, btnScan });
            header.Controls.Add(titleBox);
            header.Controls.Add(headerActions);

            // ---- adapter strip
            adapterStrip = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, Height = S(80), BackColor = Theme.Bg, WrapContents = true, AutoScroll = false,
                Padding = new Padding(S(16), S(4), S(16), S(0))
            };
            adapterStrip.Resize += delegate { LayoutAdapterStrip(); };

            // ---- SSID card
            cardSsid = new Card("Networks", scale);
            search = Theme.TextBox(scale);
            search.Width = S(170);
            search.Margin = new Padding(0, S(3), 0, 0);
            search.HandleCreated += delegate { Theme.Placeholder(search, "Filter SSID..."); };
            search.TextChanged += delegate { PopulateSsids(SelectedSsidKey(), null); };
            cardSsid.Actions.Controls.Add(search);
            gridSsid = Theme.Grid(scale);
            AddCol(gridSsid, "ssid", "SSID", 150, typeof(string));
            AddCol(gridSsid, "aps", "APs", 45, typeof(int));
            AddCol(gridSsid, "best", "Best signal", 115, typeof(int));
            AddCol(gridSsid, "bands", "Bands", 85, typeof(string));
            AddCol(gridSsid, "sec", "Security", 125, typeof(string));
            AddCol(gridSsid, "saved", "Saved", 52, typeof(string));
            // fit all SSID columns into the panel (no horizontal scrolling)
            gridSsid.Columns["ssid"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            gridSsid.Columns["ssid"].MinimumWidth = S(110);
            gridSsid.SelectionChanged += delegate { if (!populating) OnSsidSelected(); };
            gridSsid.CellPainting += GridCellPainting;
            HookHover(gridSsid, null);
            cardSsid.Body.Controls.Add(new DarkGridHost(gridSsid, scale));

            // ---- spectrum card
            cardSpectrum = new Card("Channel map", scale);
            spectrum = new SpectrumChart(scale) { Dock = DockStyle.Fill };
            spectrum.BssClicked += SelectFromSpectrum;
            cardSpectrum.Body.Controls.Add(spectrum);
            waterfall = new WaterfallView(scale) { Dock = DockStyle.Fill, Visible = false };
            waterfall.BandChanged += b => spectrum.Band = b;
            cardSpectrum.Body.Controls.Add(waterfall);
            tabSpec = Theme.Button("Channel map", false, scale);
            tabWater = Theme.Button("Spectrum analyser", false, scale);
            tabSpec.Click += delegate { ShowSpectrumTab(false); };
            tabWater.Click += delegate { ShowSpectrumTab(true); };
            cardSpectrum.Actions.Controls.AddRange(new Control[] { tabSpec, tabWater });

            // ---- BSS card
            cardBss = new Card("Access points", scale);
            btnConnect = Theme.Button("Connect to this BSSID", true, scale);
            btnConnect.Enabled = false;
            btnConnect.Click += delegate { ConnectAsync(); };
            btnDisconnect = Theme.Button("Disconnect", false, scale);
            btnDisconnect.Enabled = false;
            btnDisconnect.Click += delegate { DisconnectAdapter(); };
            chkNewPassword = Theme.Check("Ask for password", scale);
            chkNewPassword.Margin = new Padding(S(10), S(6), S(4), 0);
            cardBss.Actions.Controls.AddRange(new Control[] { chkNewPassword, btnDisconnect, btnConnect });
            gridBss = Theme.Grid(scale);
            AddCol(gridBss, "bssid", "BSSID", 150, typeof(string));
            AddCol(gridBss, "band", "Band", 70, typeof(string));
            AddCol(gridBss, "ch", "Ch", 48, typeof(int));
            AddCol(gridBss, "width", "Width", 72, typeof(int));
            AddCol(gridBss, "signal", "Signal", 130, typeof(int));
            AddCol(gridBss, "std", "Standard", 105, typeof(string));
            AddCol(gridBss, "streams", "Streams", 66, typeof(int));
            AddCol(gridBss, "sec", "Security", 150, typeof(string));
            AddCol(gridBss, "cipher", "Cipher", 75, typeof(string));
            AddCol(gridBss, "pmf", "PMF", 72, typeof(string));
            AddCol(gridBss, "clients", "Clients", 62, typeof(int));
            AddCol(gridBss, "load", "Ch. load", 110, typeof(int));
            AddCol(gridBss, "roam", "11k/v/r", 66, typeof(string));
            AddCol(gridBss, "mlo", "MLO", 50, typeof(string));
            AddCol(gridBss, "freq", "Freq", 60, typeof(int));
            AddCol(gridBss, "country", "Country", 62, typeof(string));
            AddCol(gridBss, "uptime", "AP uptime", 85, typeof(long));
            AddCol(gridBss, "chip", "Chipset", 90, typeof(string));
            gridBss.SelectionChanged += delegate { if (!populating) OnBssSelected(); };
            gridBss.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) ConnectAsync(); };
            gridBss.CellPainting += GridCellPainting;
            gridBss.CellFormatting += BssCellFormatting;
            gridBss.CellMouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Right && e.RowIndex >= 0)
                    gridBss.CurrentCell = gridBss.Rows[e.RowIndex].Cells[0];
            };
            gridBss.ContextMenuStrip = BuildBssMenu();
            HookHover(gridBss, b => spectrum.ExternalHover = b);
            cardBss.Body.Controls.Add(new DarkGridHost(gridBss, scale));

            // ---- connection card
            cardConn = new Card("Connection", scale);
            btnCopy = Theme.Button("Copy report", false, scale);
            btnCopy.Click += delegate
            {
                if (phyTab && phyView.Report != null) { Clipboard.SetText(phyView.Report.ToText()); SetStatus("PHY details copied to the clipboard."); }
                else if (!phyTab && report.TextLength > 0) { Clipboard.SetText(report.Text); SetStatus("Report copied to the clipboard."); }
            };
            tabConn = Theme.Button("Connection", false, scale);
            tabPhy = Theme.Button("PHY details", false, scale);
            tabThr = Theme.Button("Throughput", false, scale);
            tabConn.Click += delegate { ShowTab(0); };
            tabPhy.Click += delegate { ShowTab(1); };
            tabThr.Click += delegate { ShowTab(2); };
            var sep = new Panel { Width = S(18), Height = S(10), BackColor = Theme.Surface };
            cardConn.Actions.Controls.AddRange(new Control[] { tabConn, tabPhy, tabThr, sep, btnCopy });
            phyView = new PhyView(scale) { Dock = DockStyle.Fill, Visible = false };
            throughput = new ThroughputView(scale) { Dock = DockStyle.Fill, Visible = false };
            throughput.EnableRequested += (name, id, wifi) => EnableAdapter(name, id, null, wifi);
            throughput.SelectionChanged += delegate { if (thrTab) cardConn.Subtitle = ThrSubtitle(); };

            stepper = new Stepper(StepNames, scale) { Dock = DockStyle.Fill, Margin = new Padding(0) };
            var tiles = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1, BackColor = Theme.Surface, Margin = new Padding(0) };
            for (int i = 0; i < 6; i++) tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 6));
            tSignal = new KpiTile("Signal", scale) { Dock = DockStyle.Fill };
            tChannel = new KpiTile("Channel", scale) { Dock = DockStyle.Fill };
            tRate = new KpiTile("Link rate (Rx / Tx)", scale) { Dock = DockStyle.Fill };
            tStd = new KpiTile("Wi-Fi standard", scale) { Dock = DockStyle.Fill };
            tSec = new KpiTile("Security", scale) { Dock = DockStyle.Fill };
            tIp = new KpiTile("IP address", scale) { Dock = DockStyle.Fill };
            tiles.Controls.AddRange(new Control[] { tSignal, tChannel, tRate, tStd, tSec, tIp });

            live = new LiveChart(scale) { Dock = DockStyle.Fill };
            report = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill,
                BackColor = Theme.Surface2, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9.5f)
            };
            report.HandleCreated += delegate { Theme.DarkScrollbars(report); };
            var reportHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface2, Padding = new Padding(S(10), S(8), S(4), S(4)) };
            reportHost.Controls.Add(report);
            connSplit = DarkSplit(Orientation.Vertical);
            connSplit.Panel1.Controls.Add(live);
            // live throughput of the selected adapter beside the signal chart (the text report is still built for "Copy report")
            liveThroughput = new ThroughputView(scale) { Dock = DockStyle.Fill, Compact = true };
            connSplit.Panel2.Controls.Add(liveThroughput);
            connSplit.Panel1.BackColor = Theme.Surface;
            connSplit.Panel2.BackColor = Theme.Surface;
            connSplit.BackColor = Theme.Surface;

            connLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Theme.Surface };
            connLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(50)));
            connLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(88)));
            connLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            connLayout.Controls.Add(stepper, 0, 0);
            connLayout.Controls.Add(tiles, 0, 1);
            connLayout.Controls.Add(connSplit, 0, 2);
            cardConn.Body.Controls.Add(connLayout);
            cardConn.Body.Controls.Add(phyView);
            cardConn.Body.Controls.Add(throughput);
            ShowTab(0);
            ShowSpectrumTab(false);

            // ---- splits
            rightSplit = DarkSplit(Orientation.Horizontal);
            rightSplit.Panel1.Controls.Add(cardSpectrum);
            rightSplit.Panel2.Controls.Add(cardBss);
            topSplit = DarkSplit(Orientation.Vertical);
            topSplit.Panel1.Controls.Add(cardSsid);
            topSplit.Panel2.Controls.Add(rightSplit);
            mainSplit = DarkSplit(Orientation.Horizontal);
            mainSplit.Panel1.Controls.Add(topSplit);
            mainSplit.Panel2.Controls.Add(cardConn);
            var content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(S(16), 0, S(16), S(10)) };
            content.Controls.Add(mainSplit);

            // ---- status bar
            var status = new Panel { Dock = DockStyle.Bottom, Height = S(30), BackColor = Theme.Surface };
            statusLabel = new Label
            {
                Dock = DockStyle.Fill, ForeColor = Theme.Muted, Font = Theme.Font(9f), TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(S(16), 0, 0, 0), Text = "Ready"
            };
            var hint = new Label
            {
                Dock = DockStyle.Right, AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Font(8.5f), TextAlign = ContentAlignment.MiddleRight,
                Padding = new Padding(0, S(7), S(16), 0), Text = "Tip: click a curve on the channel map, double-click a row to connect, right-click for more"
            };
            busyBar = new BusyBar(scale);
            status.Controls.Add(statusLabel);
            status.Controls.Add(hint);
            status.Controls.Add(busyBar);

            Controls.Add(content);
            Controls.Add(adapterStrip);
            Controls.Add(header);
            Controls.Add(status);
        }

        private SplitContainer DarkSplit(Orientation o)
        {
            var s = new SplitContainer { Dock = DockStyle.Fill, Orientation = o, BackColor = Theme.Bg, SplitterWidth = S(10) };
            s.Panel1.BackColor = Theme.Bg;
            s.Panel2.BackColor = Theme.Bg;
            s.TabStop = false;
            return s;
        }

        private void AddCol(DataGridView g, string name, string header, int width, Type type)
        {
            var c = new DataGridViewTextBoxColumn { Name = name, HeaderText = header, Width = S(width), ValueType = type, SortMode = DataGridViewColumnSortMode.Automatic };
            g.Columns.Add(c);
        }

        private void HookHover(DataGridView g, Action<BssInfo> onHover)
        {
            int hoverRow = -1;
            g.CellMouseEnter += (s, e) =>
            {
                if (e.RowIndex == hoverRow) return;
                if (hoverRow >= 0 && hoverRow < g.Rows.Count) g.Rows[hoverRow].DefaultCellStyle.BackColor = Color.Empty;
                hoverRow = e.RowIndex;
                if (hoverRow >= 0)
                {
                    g.Rows[hoverRow].DefaultCellStyle.BackColor = Theme.Hover;
                    if (onHover != null) onHover(g.Rows[hoverRow].Tag as BssInfo);
                }
            };
            g.MouseLeave += delegate
            {
                if (hoverRow >= 0 && hoverRow < g.Rows.Count) g.Rows[hoverRow].DefaultCellStyle.BackColor = Color.Empty;
                hoverRow = -1;
                if (onHover != null) onHover(null);
            };
            g.RowsRemoved += delegate { hoverRow = -1; };
        }

        private ContextMenuStrip BuildBssMenu()
        {
            var m = Theme.Menu();
            m.Items.Add("Connect to this BSSID", null, delegate { ConnectAsync(); });
            m.Items.Add("Copy BSSID", null, delegate { var b = SelectedBss(); if (b != null) Clipboard.SetText(b.Bssid); });
            m.Items.Add("Copy access point details", null, delegate { var b = SelectedBss(); if (b != null) Clipboard.SetText(DescribeBss(b)); });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Show on channel map", null, delegate { var b = SelectedBss(); if (b != null) spectrum.Selected = b; });
            foreach (ToolStripItem i in m.Items) i.ForeColor = Theme.Text;
            return m;
        }

        // ================================================================== grid painting

        private void GridCellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            var grid = (DataGridView)sender;
            string col = grid.Columns[e.ColumnIndex].Name;
            if (col != "ssid" && col != "best" && col != "signal" && col != "load" && col != "bssid") return;

            e.PaintBackground(e.CellBounds, true);
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var r = e.CellBounds;
            var row = grid.Rows[e.RowIndex];
            bool sel = row.Selected;

            if (col == "ssid" || col == "bssid")
            {
                string key = col == "ssid" ? row.Tag as string : null;
                var bss = row.Tag as BssInfo;
                bool isConnected = col == "ssid" ? (key != null && bssList.Any(b => b.SsidKey == key && b.Bssid == connectedBssid))
                                                 : (bss != null && bss.Bssid == connectedBssid);
                Color dot = col == "ssid" ? Theme.SsidColor(key) : (isConnected ? Theme.Good : Theme.Alpha(Theme.SsidColor(bss != null ? bss.SsidKey : ""), 160));
                float d = S(9);
                using (var b = new SolidBrush(dot)) g.FillEllipse(b, r.X + S(8), r.Y + (r.Height - d) / 2, d, d);
                string text = Convert.ToString(e.FormattedValue);
                var font = isConnected ? boldFont : grid.DefaultCellStyle.Font;
                var tr = new Rectangle(r.X + S(24), r.Y, r.Width - S(26), r.Height);
                TextRenderer.DrawText(g, text, font, tr, sel ? Color.White : Theme.Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (isConnected)
                {
                    var sz = TextRenderer.MeasureText(text, font);
                    var pr = new Rectangle(tr.X + sz.Width + S(4), r.Y + (r.Height - S(16)) / 2, S(66), S(16));
                    if (pr.Right < r.Right - S(2))
                    {
                        using (var path = Theme.RoundRect(pr, S(8)))
                        using (var pb = new SolidBrush(Theme.Alpha(Theme.Good, 45)))
                            g.FillPath(pb, path);
                        TextRenderer.DrawText(g, "connected", Theme.Font(7.5f), pr, Theme.Good,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    }
                }
            }
            else if (e.Value is int)
            {
                int v = (int)e.Value;
                bool isLoad = col == "load";
                if (isLoad && v < 0)
                {
                    TextRenderer.DrawText(g, "–", grid.DefaultCellStyle.Font, new Rectangle(r.X + S(8), r.Y, r.Width, r.Height), Theme.Muted, TextFormatFlags.VerticalCenter);
                    e.Handled = true;
                    return;
                }
                float frac = isLoad ? v / 100f : Theme.SignalFraction(v);
                Color c = isLoad ? (v < 50 ? Theme.Good : v < 80 ? Theme.Warn : Theme.Bad) : Theme.SignalColor(v);
                if (!isLoad)
                {
                    // 4 signal bars
                    int bars = v >= -55 ? 4 : v >= -65 ? 3 : v >= -72 ? 2 : 1;
                    float bx = r.X + S(8), bw = S(4), gap = S(2), maxH = S(14), baseY = r.Y + (r.Height + maxH) / 2;
                    for (int i = 0; i < 4; i++)
                    {
                        float h = maxH * (i + 1) / 4f;
                        using (var b = new SolidBrush(i < bars ? c : Theme.Border))
                            g.FillRectangle(b, bx + i * (bw + gap), baseY - h, bw, h);
                    }
                    TextRenderer.DrawText(g, v + " dBm", grid.DefaultCellStyle.Font, new Rectangle(r.X + S(34), r.Y, r.Width - S(34), r.Height),
                        sel ? Color.White : c, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
                }
                else
                {
                    var track = new RectangleF(r.X + S(8), r.Y + (r.Height - S(6)) / 2f, S(44), S(6));
                    using (var path = Theme.RoundRect(track, S(3)))
                    using (var tb = new SolidBrush(Theme.Border))
                        g.FillPath(tb, path);
                    if (frac > 0)
                        using (var path = Theme.RoundRect(new RectangleF(track.X, track.Y, Math.Max(S(6), track.Width * frac), track.Height), S(3)))
                        using (var fb = new SolidBrush(c))
                            g.FillPath(fb, path);
                    TextRenderer.DrawText(g, v + " %", grid.DefaultCellStyle.Font, new Rectangle(r.X + S(58), r.Y, r.Width - S(58), r.Height),
                        sel ? Color.White : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
                }
            }
            e.Handled = true;
        }

        private void BssCellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Value == null) return;
            string col = gridBss.Columns[e.ColumnIndex].Name;
            if (col == "streams") { int v = (int)e.Value; e.Value = v > 0 ? v + "x" + v : "–"; e.FormattingApplied = true; }
            else if (col == "clients") { int v = (int)e.Value; e.Value = v >= 0 ? v.ToString() : "–"; e.FormattingApplied = true; }
            else if (col == "width") { e.Value = e.Value + " MHz"; e.FormattingApplied = true; }
            else if (col == "uptime") { e.Value = FormatUptime((long)e.Value); e.FormattingApplied = true; }
            else if (col == "pmf")
            {
                string v = (string)e.Value;
                e.CellStyle.ForeColor = v == "Required" ? Theme.Good : v == "Capable" ? Theme.Text : Theme.Muted;
            }
            else if (col == "sec")
            {
                string v = (string)e.Value;
                e.CellStyle.ForeColor = v.Contains("WPA3") ? Theme.Good : (v == "Open" || v == "WEP" || v.StartsWith("WPA/") || v == "WPA-Personal") ? Theme.Bad : Theme.Text;
            }
            else if (col == "std")
            {
                string v = (string)e.Value;
                e.CellStyle.ForeColor = v.StartsWith("Wi-Fi 7") ? Theme.Purple : v.StartsWith("Wi-Fi 6") ? Theme.Accent : Theme.Text;
            }
        }

        private static string FormatUptime(long seconds)
        {
            if (seconds <= 0) return "–";
            var t = TimeSpan.FromSeconds(seconds);
            if (t.TotalDays >= 1) return string.Format("{0}d {1:00}h", (int)t.TotalDays, t.Hours);
            return string.Format("{0}h {1:00}m", (int)t.TotalHours, t.Minutes);
        }

        // ================================================================== helpers

        private void SetStatus(string text)
        {
            statusLabel.Text = text;
        }

        private void SetBusy(bool on, string message)
        {
            busy = on;
            busyBar.Running = on;
            if (message != null) SetStatus(message);
            foreach (var c in cards) c.Enabled = !on;
            btnRefresh.Enabled = !on;
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            btnScan.Enabled = !busy && currentAdapter != null;
            btnConnect.Enabled = !busy && currentAdapter != null && SelectedBss() != null;
            btnDisconnect.Enabled = !busy && currentAdapter != null && !string.IsNullOrEmpty(connectedBssid);
        }

        private string SelectedSsidKey()
        {
            return gridSsid.SelectedRows.Count > 0 ? gridSsid.SelectedRows[0].Tag as string : null;
        }

        private BssInfo SelectedBss()
        {
            return gridBss.SelectedRows.Count > 0 ? gridBss.SelectedRows[0].Tag as BssInfo : null;
        }

        private static string DescribeBss(BssInfo b)
        {
            return string.Format("SSID: {0}\r\nBSSID: {1}\r\nBand: {2}, channel {3} ({4} MHz, {5} MHz wide)\r\nSignal: {6} dBm ({7}%)\r\n" +
                                 "Standard: {8}, {9} streams{10}\r\nSecurity: {11} {12}, PMF {13}\r\nClients: {14}, channel load: {15}\r\n" +
                                 "802.11k/v/r: {16}\r\nCountry: {17}\r\nChipset hint: {18}",
                b.Ssid, b.Bssid, b.Band, b.Channel, b.FreqMHz, b.WidthMHz, b.Rssi, b.LinkQuality, b.Standard, b.Streams,
                b.Mlo ? ", MLO" : "", b.Security, b.Cipher, b.Pmf, b.Stations >= 0 ? b.Stations.ToString() : "n/a",
                b.ChannelUtil >= 0 ? b.ChannelUtil + "%" : "n/a", b.Amendments, b.Country, b.Chipset);
        }

        // ================================================================== step 1: adapters

        private void RefreshAdapters()
        {
            try { adapters = client.GetInterfaces(); }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Adapters", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            adapterStrip.SuspendLayout();
            foreach (var c in cards) c.Dispose();
            cards.Clear();
            adapterStrip.Controls.Clear();
            foreach (var a in adapters)
            {
                var card = new AdapterCard(a, scale);
                UpdateCard(card);
                var ad = a;
                card.Click += delegate { SelectAdapter(ad); };
                var thisCard = card;
                card.ToggleRequested += delegate { DisableAdapter(ad, thisCard); };
                var menu = Theme.Menu();
                menu.Items.Add("Disable this adapter...", null, delegate { DisableAdapter(ad, thisCard); });
                card.ContextMenuStrip = menu;
                cards.Add(card);
                adapterStrip.Controls.Add(card);
            }
            // Wi-Fi adapters that are turned off in Windows (the WLAN API doesn't list them)
            var netList = NetAdapters.List();
            var disabled = netList.Where(n => n.Wifi && n.Disabled && !n.Virtual && adapters.All(a => a.Id != n.Id)).ToList();
            foreach (var n in disabled)
            {
                var info = new WlanInterfaceInfo { Id = n.Id, Name = n.Name, Description = n.Description, Mac = n.Mac };
                var card = new AdapterCard(info, scale) { Disabled = true };
                var nn = n;
                card.Click += delegate { EnableAdapter(nn.Name, nn.Id, card, true); };
                card.ToggleRequested += delegate { EnableAdapter(nn.Name, nn.Id, card, true); };
                cards.Add(card);
                adapterStrip.Controls.Add(card);
            }
            // LAN and other non-Wi-Fi adapters from Network Connections: throughput only
            var lans = netList.Where(n => !n.Wifi).OrderBy(n => n.Disabled)
                              .ThenBy(n => n.Description.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) >= 0)
                              .ThenBy(n => n.Virtual).ThenBy(n => n.Name).ToList();
            foreach (var n in lans)
            {
                var info = new WlanInterfaceInfo { Id = n.Id, Name = n.Name, Description = n.Description, Mac = n.Mac };
                var card = new AdapterCard(info, scale) { IsLan = true, Disabled = n.Disabled };
                var nn = n;
                var thisCard = card;
                if (n.Disabled)
                {
                    card.Click += delegate { EnableAdapter(nn.Name, nn.Id, thisCard, false); };
                    card.ToggleRequested += delegate { EnableAdapter(nn.Name, nn.Id, thisCard, false); };
                }
                else
                {
                    UpdateCard(card);
                    card.Click += delegate { SelectLan(info); };
                    card.ToggleRequested += delegate { DisableAdapter(info, thisCard); };
                }
                cards.Add(card);
                adapterStrip.Controls.Add(card);
            }
            if (selectedLan.HasValue && !lans.Any(n => n.Id == selectedLan.Value && !n.Disabled)) selectedLan = null;
            adapterStrip.ResumeLayout();
            LayoutAdapterStrip();
            MarkSelectedCard();

            if (adapters.Count == 0)
            {
                SetStatus(disabled.Count > 0 ? "Your Wi-Fi adapter is turned off. Click the switch on its card to turn it on."
                                             : "No Wi-Fi adapters found. Check that Wi-Fi is turned on and the adapter is enabled.");
                return;
            }
            SetStatus(adapters.Count + " Wi-Fi adapter(s) found" + (disabled.Count > 0 ? ", " + disabled.Count + " turned off" : "") + ". Click one to scan.");
            var keep = currentAdapter != null ? adapters.FirstOrDefault(a => a.Id == currentAdapter.Id) : null;
            if (keep != null)
            {
                currentAdapter = keep;
                MarkSelectedCard();
                if (!selectedLan.HasValue) { throughput.SetAdapter(keep.Id); liveThroughput.SetAdapter(keep.Id); }
            }
            else if (adapters.Count == 1) SelectAdapter(adapters[0]);
        }

        // Adapter cards: 4 per row (fewer if the window is narrow), extra cards wrap onto more rows.
        private bool layingOutStrip;

        private void LayoutAdapterStrip()
        {
            if (layingOutStrip || adapterStrip == null) return;
            layingOutStrip = true;
            try
            {
                int gap = S(10);
                int avail = adapterStrip.ClientSize.Width - adapterStrip.Padding.Horizontal;
                if (avail < S(200)) return;
                int cols = Math.Max(1, Math.Min(4, (avail + gap) / (S(300) + gap)));
                int w = (avail - gap * (cols - 1)) / cols;
                int h = S(66);
                adapterStrip.SuspendLayout();
                for (int i = 0; i < cards.Count; i++)
                {
                    var c = cards[i];
                    bool lastInRow = (i % cols) == cols - 1;
                    c.Margin = new Padding(0, 0, lastInRow ? 0 : gap, gap);
                    c.Size = new Size(w, h);
                }
                adapterStrip.ResumeLayout();
                int rows = Math.Max(1, (cards.Count + cols - 1) / cols);
                int want = adapterStrip.Padding.Vertical + rows * (h + gap);
                if (adapterStrip.Height != want) adapterStrip.Height = want;
            }
            finally { layingOutStrip = false; }
        }

        // ---------------------------------------------------------------- turning adapters on / off

        private async void EnableAdapter(string name, Guid id, AdapterCard card, bool isWifi)
        {
            if (card != null && card.Working) return;
            if (card != null) { card.Working = true; card.Invalidate(); }
            throughput.Enabling = true; throughput.Invalidate();
            SetStatus("Enabling " + name + "... approve the Windows prompt if it appears.");
            string err = await NetAdapters.SetEnabledAsync(name, true);
            if (err != null)
            {
                if (card != null && !card.IsDisposed) { card.Working = false; card.Invalidate(); }
                throughput.Enabling = false; throughput.Invalidate();
                SetStatus(err);
                return;
            }
            // wait for the adapter to come up (Wi-Fi ones re-appear in the WLAN API after a few seconds)
            SetStatus(name + " enabled, waiting for it to start...");
            if (!isWifi) await Task.Delay(2000);
            for (int i = 0; i < 20 && isWifi; i++)
            {
                await Task.Delay(1000);
                List<WlanInterfaceInfo> now;
                try { now = client.GetInterfaces(); } catch { continue; }
                if (now.Any(a => a.Id == id)) break;
            }
            throughput.Enabling = false;
            RefreshAdapters();
            var a2 = adapters.FirstOrDefault(a => a.Id == id);
            if (a2 != null && !busy) SelectAdapter(a2);
            SetStatus(name + " is on.");
        }

        private async void DisableAdapter(WlanInterfaceInfo a, AdapterCard card)
        {
            if (card != null && card.Working) return;
            bool conn = cards.Any(c => c.Adapter.Id == a.Id && c.ConnectedSsid.Length > 0);
            if (MessageBox.Show(this, "Turn off " + a.Name + " (" + a.Description + ")?" + (conn ? "\n\nIt is connected now and will disconnect." : "") +
                                "\n\nYou can turn it back on from its card here.", "Disable adapter",
                                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            SetStatus("Disabling " + a.Name + "... approve the Windows prompt if it appears.");
            if (card != null) { card.Working = true; card.Invalidate(); }
            string err = await NetAdapters.SetEnabledAsync(a.Name, false);
            if (err != null)
            {
                if (card != null && !card.IsDisposed) { card.Working = false; card.Invalidate(); }
                SetStatus(err);
                return;
            }
            await Task.Delay(1500);
            if (currentAdapter != null && currentAdapter.Id == a.Id)
            {
                currentAdapter = null;
                gridSsid.Rows.Clear();
                gridBss.Rows.Clear();
                spectrum.SetData(null);
                waterfall.Clear();
            }
            RefreshAdapters();
            SetStatus(a.Name + " is off. Click Enable on its card to turn it back on.");
        }

        private void UpdateCard(AdapterCard card)
        {
            if (card.Disabled) return;
            if (card.IsLan) { UpdateLanCard(card); return; }
            var conn = client.QueryConnection(card.Adapter.Id);
            card.StateText = Native.StateName(conn != null ? conn.State : client.GetInterfaceState(card.Adapter.Id));
            card.ConnectedSsid = conn != null ? conn.Ssid : "";
            card.ConnectedBssid = conn != null ? conn.Bssid : "";
            card.Invalidate();
        }

        /// <summary>A LAN card was clicked: show its live throughput (the Wi-Fi panels keep the last Wi-Fi adapter).</summary>
        private void SelectLan(WlanInterfaceInfo a)
        {
            selectedLan = a.Id;
            MarkSelectedCard();
            throughput.SetAdapter(a.Id);
            liveThroughput.SetAdapter(a.Id);
            ShowTab(2);
            SetStatus(a.Name + " selected: showing its live throughput. Click a Wi-Fi card to get the Wi-Fi details back.");
        }

        // While a LAN card is selected, the Wi-Fi panels (networks, channel map, access points, connection,
        // PHY) are hidden and the throughput view fills the window. Selecting a Wi-Fi card brings them back.
        private bool lanMode;

        private void ApplyLanMode()
        {
            bool lan = selectedLan.HasValue;
            if (lan == lanMode) return;
            lanMode = lan;
            mainSplit.Panel1Collapsed = lan;
            tabConn.Visible = !lan;
            tabPhy.Visible = !lan;
            btnScan.Visible = !lan;
            chkAuto.Visible = !lan;
            ShowTab(lan ? 2 : 0);
        }

        private void MarkSelectedCard()
        {
            ApplyLanMode();
            foreach (var c in cards)
                c.Selected = selectedLan.HasValue ? c.IsLan && c.Adapter.Id == selectedLan.Value
                                                  : !c.IsLan && currentAdapter != null && c.Adapter.Id == currentAdapter.Id;
        }

        private void SelectAdapter(WlanInterfaceInfo a)
        {
            if (selectedLan.HasValue && currentAdapter != null && currentAdapter.Id == a.Id)
            {
                // back from a LAN card to the same Wi-Fi adapter: just bring the Wi-Fi panels back
                selectedLan = null;
                MarkSelectedCard();
                throughput.SetAdapter(a.Id);
                liveThroughput.SetAdapter(a.Id);
                return;
            }
            if (busy) return;
            bool changed = currentAdapter == null || currentAdapter.Id != a.Id;
            selectedLan = null;
            currentAdapter = a;
            MarkSelectedCard();
            throughput.SetAdapter(a.Id);
            liveThroughput.SetAdapter(a.Id);
            if (thrTab) ShowTab(2);
            if (changed)
            {
                target = null;
                resultHeader = "";
                lastLiveBssid = null;
                stepper.Reset();
                gridSsid.Rows.Clear();
                gridBss.Rows.Clear();
                spectrum.SetData(null);
                waterfall.Clear();
            }
            ScanAsync(false);
        }

        // ================================================================== step 2: scan + SSIDs

        private async void ScanAsync(bool quiet)
        {
            if (currentAdapter == null || busy) return;
            var g = currentAdapter.Id;
            string keepSsid = SelectedSsidKey();
            var keepBss = SelectedBss();
            SetBusy(true, quiet ? null : "Scanning on " + currentAdapter.Name + " ...");
            if (!quiet) cardSsid.Subtitle = "scanning...";
            try
            {
                ScanResult r = await Task.Run(() =>
                {
                    var res = new ScanResult();
                    res.ScanCompleted = client.Scan(g, 10000);
                    res.Bss = client.GetBssList(g);
                    res.Networks = client.GetAvailableNetworks(g);
                    res.Connection = client.QueryConnection(g);
                    return res;
                });
                bssList = r.Bss;
                networks = r.Networks;
                connectedBssid = r.Connection != null ? r.Connection.Bssid : "";
                spectrum.ConnectedBssid = connectedBssid;
                spectrum.SetData(bssList);
                waterfall.ConnectedBssid = connectedBssid;
                waterfall.AddScan(bssList);
                if (waterfall.Visible) cardSpectrum.Subtitle = waterfall.Count + " scan(s), live every 6 s";
                PopulateSsids(keepSsid, keepBss != null ? keepBss.Bssid : null);
                int nets = bssList.Select(b => b.SsidKey).Distinct().Count();
                SetStatus(string.Format("{0} access point(s) in {1} network(s) - last scan {2:HH:mm:ss}{3}", bssList.Count, nets, DateTime.Now,
                    r.ScanCompleted ? "" : " (scan didn't finish in time - showing cached results)"));
            }
            catch (WlanException ex)
            {
                if (ex.ErrorCode == Native.ERROR_ACCESS_DENIED) ShowLocationHelp();
                else if (!quiet) MessageBox.Show(this, ex.Message, "Scan", MessageBoxButtons.OK, MessageBoxIcon.Error);
                SetStatus("Scan failed: " + ex.Message);
            }
            catch (Exception ex)
            {
                if (!quiet) MessageBox.Show(this, ex.Message, "Scan", MessageBoxButtons.OK, MessageBoxIcon.Error);
                SetStatus("Scan failed: " + ex.Message);
            }
            finally
            {
                SetBusy(false, null);
                foreach (var c in cards) UpdateCard(c);
            }
        }

        private void ShowLocationHelp()
        {
            autoScanTimer.Stop();
            chkAuto.Checked = false;
            var r = MessageBox.Show(this,
                "Windows blocked access to the Wi-Fi scan results.\n\n" +
                "On Windows 11 (24H2 and later) apps need Location access to see nearby Wi-Fi networks:\n" +
                "Settings > Privacy & security > Location > turn on 'Location services' and 'Let desktop apps access your location'.\n\n" +
                "Open the Location settings now?",
                "Location access needed", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r == DialogResult.Yes)
            {
                try { Process.Start("ms-settings:privacy-location"); } catch { }
            }
        }

        private void PopulateSsids(string keepKey, string keepBssid)
        {
            populating = true;
            try
            {
                string filter = search.Text.Trim();
                int firstShown = gridSsid.FirstDisplayedScrollingRowIndex;
                gridSsid.Rows.Clear();
                foreach (var grp in bssList.GroupBy(b => b.SsidKey))
                {
                    var first = grp.OrderByDescending(b => b.Rssi).First();
                    string name = first.Ssid.Length > 0 ? first.Ssid : "<hidden network>";
                    if (filter.Length > 0 && name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    AvailableNetwork net;
                    networks.TryGetValue(grp.Key, out net);
                    var bands = grp.Select(b => b.Band).Distinct().OrderBy(x => x).ToArray();
                    var sec = grp.Select(b => b.Security).Distinct().ToArray();
                    int idx = gridSsid.Rows.Add(name, grp.Count(), first.Rssi, string.Join(", ", bands), string.Join(", ", sec),
                        net != null && !string.IsNullOrEmpty(net.ProfileName) ? "✓" : "");
                    var row = gridSsid.Rows[idx];
                    row.Tag = grp.Key;
                    row.Cells["saved"].Style.ForeColor = Theme.Good;
                    row.Cells["sec"].ToolTipText = string.Join("\n", sec);
                }
                gridSsid.Sort(gridSsid.Columns["best"], ListSortDirection.Descending);
                gridSsid.ClearSelection();
                gridSsid.CurrentCell = null;
                cardSsid.Subtitle = gridSsid.Rows.Count + " found";
                foreach (DataGridViewRow row in gridSsid.Rows)
                {
                    if ((string)row.Tag != keepKey) continue;
                    row.Selected = true;
                    gridSsid.CurrentCell = row.Cells[0];
                    break;
                }
                // keep the list where the user left it (adding rows can leave it scrolled to the end)
                if (gridSsid.Rows.Count > 0)
                {
                    int want = gridSsid.CurrentCell != null ? gridSsid.CurrentCell.RowIndex : Math.Max(0, firstShown);
                    if (gridSsid.CurrentCell == null || want < gridSsid.FirstDisplayedScrollingRowIndex || want >= gridSsid.FirstDisplayedScrollingRowIndex + gridSsid.DisplayedRowCount(false))
                        gridSsid.FirstDisplayedScrollingRowIndex = Math.Min(want, gridSsid.Rows.Count - 1);
                }
            }
            finally { populating = false; }

            if (SelectedSsidKey() != null) PopulateBss(SelectedSsidKey(), keepBssid);
            else
            {
                gridBss.Rows.Clear();
                spectrum.FocusSsid = null;
                cardBss.Subtitle = "select a network";
                UpdateButtons();
            }
        }

        // ================================================================== step 3: BSSIDs

        private void OnSsidSelected()
        {
            var key = SelectedSsidKey();
            if (key == null) return;
            PopulateBss(key, null);
            var best = bssList.Where(b => b.SsidKey == key).OrderByDescending(b => b.Rssi).FirstOrDefault();
            if (best != null) spectrum.Band = best.Band;
        }

        private void PopulateBss(string ssidKey, string keepBssid)
        {
            populating = true;
            try
            {
                gridBss.Rows.Clear();
                var list = bssList.Where(x => x.SsidKey == ssidKey).ToList();
                foreach (var b in list)
                {
                    int idx = gridBss.Rows.Add(b.Bssid, b.Band, b.Channel, b.WidthMHz, b.Rssi, b.Standard, b.Streams, b.Security,
                        b.Cipher.Length > 0 ? b.Cipher : "–", b.Pmf, b.Stations, b.ChannelUtil, b.Amendments, b.Mlo ? "Yes" : "–",
                        b.FreqMHz, b.Country.Length > 0 ? b.Country : "–", (long)(b.TsfUs / 1000000UL), b.Chipset.Length > 0 ? b.Chipset : "–");
                    var row = gridBss.Rows[idx];
                    row.Tag = b;
                    row.Cells["bssid"].ToolTipText = DescribeBss(b);
                }
                gridBss.Sort(gridBss.Columns["signal"], ListSortDirection.Descending);
                gridBss.ClearSelection();
                gridBss.CurrentCell = null;
                foreach (DataGridViewRow row in gridBss.Rows)
                {
                    if (keepBssid == null || ((BssInfo)row.Tag).Bssid != keepBssid) continue;
                    row.Selected = true;
                    gridBss.CurrentCell = row.Cells[0];
                    break;
                }
                var name = list.Count > 0 && list[0].Ssid.Length > 0 ? list[0].Ssid : "<hidden>";
                cardBss.Subtitle = string.Format("{0}  ·  {1} access point(s)", name, list.Count);
                spectrum.FocusSsid = ssidKey;
                spectrum.Selected = SelectedBss();
            }
            finally { populating = false; }
            UpdateButtons();
        }

        private ConnectionInfo LiveFor(BssInfo b)
        {
            if (b == null || currentAdapter == null) return null;
            var c = client.QueryConnection(currentAdapter.Id);
            return c != null && c.State == 1 && string.Equals(c.Bssid, b.Bssid, StringComparison.OrdinalIgnoreCase) ? c : null;
        }

        private void ShowSpectrumTab(bool water)
        {
            if (water) waterfall.Band = spectrum.Band; else spectrum.Band = waterfall.Band;
            // the analyser gets the whole right-hand column; the access point list comes back with the channel map
            if (rightSplit != null) rightSplit.Panel2Collapsed = water;
            spectrum.Visible = !water;
            waterfall.Visible = water;
            foreach (var t in new[] { tabSpec, tabWater })
            {
                bool on = (t == tabWater) == water;
                t.BackColor = on ? Theme.Selection : Theme.Surface2;
                t.ForeColor = on ? Theme.Accent : Theme.Text;
                t.FlatAppearance.BorderColor = on ? Theme.Accent : Theme.Border;
            }
            cardSpectrum.Title = water ? "Spectrum analyser" : "Channel map";
            cardSpectrum.Subtitle = water ? waterfall.Count + " scan(s), live every 6 s" : "";
            // faster scans while the analyser is open so the waterfall moves
            autoScanTimer.Interval = water ? 6000 : 15000;
            if (water && !chkAuto.Checked) chkAuto.Checked = true;
        }

        private void ShowTab(bool phy) { ShowTab(phy ? 1 : 0); }

        private void ShowTab(int tab)
        {
            bool phy = tab == 1;
            phyTab = phy;
            thrTab = tab == 2;
            connLayout.Visible = tab == 0;
            phyView.Visible = phy;
            throughput.Visible = thrTab;
            btnCopy.Visible = !thrTab;
            var tabs = new[] { tabConn, tabPhy, tabThr };
            for (int i = 0; i < tabs.Length; i++)
            {
                var t = tabs[i];
                bool on = i == tab;
                t.BackColor = on ? Theme.Selection : Theme.Surface2;
                t.ForeColor = on ? Theme.Accent : Theme.Text;
                t.FlatAppearance.BorderColor = on ? Theme.Accent : Theme.Border;
            }
            cardConn.Title = phy ? "PHY details" : thrTab ? "Throughput" : "Connection";
            btnCopy.Text = phy ? "Copy PHY details" : "Copy report";
            if (phy) cardConn.Subtitle = PhySubtitle();
            else if (thrTab) cardConn.Subtitle = ThrSubtitle();
            else UpdateLive(true);
        }

        private string ThrSubtitle()
        {
            return "live traffic on " + (throughput.SelectedName.Length > 0 ? throughput.SelectedName : "the selected adapter") + ", updated every second";
        }

        private string PhySubtitle()
        {
            var r = phyView.Report;
            if (r == null) return "select an access point";
            return (r.Bss.Ssid.Length > 0 ? r.Bss.Ssid : "<hidden>") + "  ·  " + r.Bss.Bssid + "  ·  " + r.Bss.Band + " ch " + r.Bss.Channel;
        }

        private void OnBssSelected()
        {
            var b = SelectedBss();
            if (b != null)
            {
                bool same = phyView.Report != null && phyView.Report.Bss.Bssid == b.Bssid;
                phyView.SetReport(PhyDecoder.Decode(b, LiveFor(b)), same);
                if (!connecting && !thrTab) ShowTab(true);
                cardConn.Subtitle = phyTab ? PhySubtitle() : cardConn.Subtitle;
            }
            spectrum.Selected = b;
            UpdateButtons();
            if (b != null) SetStatus(string.Format("Selected {0} ({1}, ch {2}, {3} dBm). Press Connect or double-click to connect to it.", b.Bssid, b.Band, b.Channel, b.Rssi));
        }

        private void SelectFromSpectrum(BssInfo b)
        {
            if (busy) return;
            bool found = gridSsid.Rows.Cast<DataGridViewRow>().Any(r => (string)r.Tag == b.SsidKey);
            if (!found && search.Text.Length > 0) search.Text = "";   // repopulates without the filter
            foreach (DataGridViewRow row in gridSsid.Rows)
            {
                if ((string)row.Tag != b.SsidKey) continue;
                populating = true;
                gridSsid.ClearSelection();
                row.Selected = true;
                gridSsid.CurrentCell = row.Cells[0];
                populating = false;
                break;
            }
            PopulateBss(b.SsidKey, b.Bssid);
            spectrum.Selected = b;
            foreach (DataGridViewRow row in gridBss.Rows)
                if (((BssInfo)row.Tag).Bssid == b.Bssid) gridBss.FirstDisplayedScrollingRowIndex = Math.Max(0, row.Index);
            OnBssSelected();
        }

        // ================================================================== step 4: connect

        private int connectStepFloor;

        private void PollConnectState()
        {
            if (currentAdapter == null) return;
            int s = client.GetInterfaceState(currentAdapter.Id);
            int step = -1;
            if (s == 5 || s == 6) step = 2;       // associating / discovering
            else if (s == 7) step = 3;            // authenticating
            if (step > connectStepFloor) { connectStepFloor = step; stepper.Activate(step); }
        }

        private async void ConnectAsync()
        {
            var b = SelectedBss();
            if (b == null || currentAdapter == null || busy) return;
            if (b.SsidBytes.Length == 0)
            {
                MessageBox.Show(this, "This access point hides its SSID, so it can't be joined from this list.", "Hidden network",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var g = currentAdapter.Id;
            var adapter = currentAdapter;
            target = b;
            ShowTab(false);
            stepper.Reset();
            stepper.Activate(0);

            // Step 0: profile
            AvailableNetwork net;
            networks.TryGetValue(b.SsidKey, out net);
            string profile = net != null ? net.ProfileName : null;
            bool createdProfile = false;
            if (string.IsNullOrEmpty(profile) || chkNewPassword.Checked)
            {
                string err;
                profile = CreateProfile(b, out err);
                if (profile == null)
                {
                    stepper.FailCurrent();
                    if (err != null) MessageBox.Show(this, err, "Profile", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                createdProfile = true;
            }

            SetBusy(true, string.Format("Connecting {0} to {1} ({2}, ch {3}) ...", adapter.Name, b.Bssid, b.Band, b.Channel));
            connecting = true;
            live.AddMarker("Connect → " + b.Bssid.Substring(9), Theme.Accent);
            resultHeader = "Connecting to " + b.Ssid + " / " + b.Bssid + " ...\r\n\r\n";
            RenderReport(true);
            var sw = Stopwatch.StartNew();
            try
            {
                // Step 1: disconnect
                stepper.Activate(1);
                await Task.Run(() => client.DisconnectAndWait(g, 5000));

                // Steps 2-4: associate, authenticate, connected (state is polled for the stepper)
                connectStepFloor = 1;
                stepper.Activate(2);
                connectPoll.Start();
                string prof = profile;
                ConnectOutcome o = await Task.Run(() => client.ConnectToBssid(g, prof, b.SsidBytes, b.BssidBytes, 30000));
                connectPoll.Stop();
                long connectMs = sw.ElapsedMilliseconds;
                var conn = client.QueryConnection(g);
                bool connected = conn != null && conn.State == 1;
                bool pass = connected && string.Equals(conn.Bssid, b.Bssid, StringComparison.OrdinalIgnoreCase);

                if (connected)
                {
                    stepper.Activate(5);
                    SetStatus("Connected - waiting for an IP address ...");
                    bool gotIp = await Task.Run(() => WaitForIpv4(g, 15000));
                    stepper.Set(5, gotIp ? Stepper.StepState.Done : Stepper.StepState.Failed);
                    stepper.Set(6, pass ? Stepper.StepState.Done : Stepper.StepState.Failed);
                }
                else stepper.FailCurrent();

                resultHeader = BuildResultHeader(adapter, b, prof, createdProfile, o, conn, pass, connectMs, sw.ElapsedMilliseconds);
                connectedBssid = connected ? conn.Bssid : "";
                lastLiveBssid = connectedBssid;
                live.AddMarker(pass ? "Connected" : connected ? "Wrong BSSID" : "Failed", pass ? Theme.Good : connected ? Theme.Warn : Theme.Bad);
                stepper.Caption = pass ? "Connected to the selected access point" : connected ? "Connected, but to another access point" : "Connection failed";
                SetStatus(pass ? "PASS - connected to " + b.Bssid + " in " + (connectMs / 1000.0).ToString("0.0") + " s"
                          : connected ? "WARNING - connected, but to " + conn.Bssid
                          : "FAILED - " + (o.Reason != 0 ? o.ReasonText : "Windows did not connect"));
            }
            catch (Exception ex)
            {
                connectPoll.Stop();
                stepper.FailCurrent();
                resultHeader = "CONNECT FAILED\r\n" + ex.Message + "\r\n\r\n";
                SetStatus("Connect failed: " + ex.Message);
                live.AddMarker("Failed", Theme.Bad);
            }
            finally
            {
                connecting = false;
                SetBusy(false, null);
                spectrum.ConnectedBssid = connectedBssid;
                foreach (var c in cards) UpdateCard(c);
                var key = SelectedSsidKey();
                if (key != null) PopulateSsids(key, b.Bssid);
                UpdateLive(true);
            }
        }

        private string CreateProfile(BssInfo b, out string error)
        {
            var options = ProfileBuilder.AuthOptions(b, out error);
            if (options == null) return null;
            string key = null;
            if (options[0][0] != "open")
            {
                key = PasswordDialog.Ask(this, b.Ssid, b.Security, scale);
                if (key == null) { error = null; return null; }
            }
            Exception last = null;
            foreach (var o in options)
            {
                try
                {
                    client.SetProfile(currentAdapter.Id, ProfileBuilder.Build(b.Ssid, b.SsidBytes, o[0], o[1], key));
                    return b.Ssid;
                }
                catch (Exception ex) { last = ex; }
            }
            error = last != null ? last.Message : "Could not create the Wi-Fi profile.";
            return null;
        }

        private void DisconnectAdapter()
        {
            if (currentAdapter == null) return;
            try
            {
                client.Disconnect(currentAdapter.Id);
                connectedBssid = "";
                spectrum.ConnectedBssid = "";
                SetStatus("Disconnected " + currentAdapter.Name + ".");
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Disconnect", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            Thread.Sleep(400);
            foreach (var c in cards) UpdateCard(c);
            var key = SelectedSsidKey();
            if (key != null) PopulateBss(key, SelectedBss() != null ? SelectedBss().Bssid : null);
            UpdateLive(true);
        }

        // ================================================================== live dashboard

        private static void UpdateLanCard(AdapterCard card)
        {
            var nic = FindNic(card.Adapter.Id);
            bool up = nic != null && nic.OperationalStatus == OperationalStatus.Up;
            card.LanUp = up;
            card.StateText = nic == null ? "Unknown" : up ? "Connected" : nic.OperationalStatus == OperationalStatus.Down ? "No link" : nic.OperationalStatus.ToString();
            if (up)
            {
                long sp = 0;
                try { sp = nic.Speed; } catch { }
                string ip = null;
                try { ip = Ipv4Of(nic); } catch { }
                string spS = sp >= 1000000000 ? (sp / 1e9).ToString("0.#") + " Gbps" : sp > 0 ? (sp / 1e6).ToString("0") + " Mbps" : "";
                card.LanLine = spS + (ip != null ? (spS.Length > 0 ? "  ·  " : "") + ip : "");
            }
            else
            {
                bool bt = card.Adapter.Description.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) >= 0;
                card.LanLine = !bt && nic != null && nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? "Cable unplugged" : "Not connected";
            }
            card.Invalidate();
        }

        private static NetworkInterface FindNic(Guid g)
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .FirstOrDefault(n => string.Equals(n.Id, g.ToString("B"), StringComparison.OrdinalIgnoreCase));
            }
            catch { return null; }
        }

        private static string Ipv4Of(NetworkInterface nic)
        {
            if (nic == null) return null;
            var u = nic.GetIPProperties().UnicastAddresses.FirstOrDefault(x => x.Address.AddressFamily == AddressFamily.InterNetwork);
            return u != null ? u.Address.ToString() : null;
        }

        private static bool WaitForIpv4(Guid g, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                var nic = FindNic(g);
                string ip = Ipv4Of(nic);
                if (ip != null && !ip.StartsWith("169.254.") && nic.GetIPProperties().GatewayAddresses.Count > 0) return true;
                Thread.Sleep(400);
            }
            return false;
        }

        private void UpdateLive(bool forceReport)
        {
            if (currentAdapter == null) return;
            var g = currentAdapter.Id;
            var conn = client.QueryConnection(g);
            bool connected = conn != null && conn.State == 1;
            int? rssi = connected ? client.GetRssi(g) : null;
            int? ch = connected ? client.GetChannel(g) : null;

            live.AddSample(rssi, connected ? conn.RxKbps / 1000.0 : 0, connected ? conn.TxKbps / 1000.0 : 0);

            string nowBssid = connected ? conn.Bssid : "";
            if (!connecting && lastLiveBssid != null && nowBssid != lastLiveBssid)
            {
                if (nowBssid.Length == 0) live.AddMarker("Disconnected", Theme.Bad);
                else if (lastLiveBssid.Length == 0) live.AddMarker("Connected", Theme.Good);
                else live.AddMarker("Roamed → " + nowBssid.Substring(9), Theme.Warn);
                connectedBssid = nowBssid;
                spectrum.ConnectedBssid = nowBssid;
                foreach (var c in cards) UpdateCard(c);
                UpdateButtons();
            }
            if (!connecting) lastLiveBssid = nowBssid;

            if (!connected)
            {
                string st = Native.StateName(conn != null ? conn.State : client.GetInterfaceState(g));
                tSignal.Set("—", st, Theme.Muted, 0f);
                tChannel.Set("—", "Not connected", Theme.Muted, null);
                tRate.Set("—", "", Theme.Muted, null);
                tStd.Set("—", "", Theme.Muted, null);
                tSec.Set("—", "", Theme.Muted, null);
                tIp.Set("—", "", Theme.Muted, null);
                cardConn.Subtitle = currentAdapter.Name + "  ·  " + st;
            }
            else
            {
                var scanned = bssList.FirstOrDefault(x => string.Equals(x.Bssid, conn.Bssid, StringComparison.OrdinalIgnoreCase));
                int r = rssi ?? -100;
                tSignal.Set(rssi.HasValue ? r + " dBm" : conn.SignalQuality + " %", Theme.SignalWord(r) + "  ·  quality " + conn.SignalQuality + "%",
                    Theme.SignalColor(r), Theme.SignalFraction(r));
                tChannel.Set("ch " + (ch.HasValue ? ch.Value.ToString() : "?"),
                    scanned != null ? scanned.Band + "  ·  " + scanned.WidthMHz + " MHz wide" : "", Theme.Accent, null);
                tRate.Set((conn.RxKbps / 1000) + " / " + (conn.TxKbps / 1000), "Mbps", Theme.Purple, null);
                string phy = Native.PhyName(conn.PhyType);
                tStd.Set(phy.Contains("(") ? phy.Substring(phy.IndexOf('(') + 1).TrimEnd(')') : phy,
                    phy.Split(' ')[0] + (scanned != null && scanned.Streams > 0 ? "  ·  AP " + scanned.Streams + "x" + scanned.Streams : ""), Theme.Accent, null);
                tSec.Set(Native.AuthName(conn.Auth), Native.CipherName(conn.Cipher) + (scanned != null ? "  ·  PMF " + scanned.Pmf : ""),
                    conn.Auth == 1 ? Theme.Bad : conn.Auth >= 8 ? Theme.Good : Theme.Accent, null);
                var nic = FindNic(g);
                string ip = Ipv4Of(nic);
                string gw = nic != null ? string.Join(", ", nic.GetIPProperties().GatewayAddresses.Select(x => x.Address.ToString()).Where(x => !x.Contains(":")).ToArray()) : "";
                tIp.Set(ip ?? "waiting...", gw.Length > 0 ? "gateway " + gw : "", ip != null && !ip.StartsWith("169.254.") ? Theme.Good : Theme.Warn, null);
                bool match = target == null || string.Equals(conn.Bssid, target.Bssid, StringComparison.OrdinalIgnoreCase);
                cardConn.Subtitle = conn.Ssid + "  ·  " + conn.Bssid + (match ? "" : "  ·  ⚠ not the requested " + target.Bssid);
            }

            if (phyTab)
            {
                var pr = phyView.Report;
                if (pr != null && connected && string.Equals(pr.Bss.Bssid, nowBssid, StringComparison.OrdinalIgnoreCase))
                    phyView.SetReport(PhyDecoder.Decode(pr.Bss, conn), true);
                cardConn.Subtitle = PhySubtitle();
            }
            if (thrTab) cardConn.Subtitle = ThrSubtitle();
            if (forceReport || (DateTime.Now - lastReport).TotalSeconds >= 2) RenderReport(forceReport);
        }

        private string BuildResultHeader(WlanInterfaceInfo a, BssInfo b, string profile, bool createdProfile, ConnectOutcome o,
                                         ConnectionInfo conn, bool pass, long connectMs, long totalMs)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=============== CONNECTION RESULT ===============");
            if (pass) sb.AppendLine("Result          : PASS - connected to the selected BSSID");
            else if (conn != null && conn.State == 1) sb.AppendLine("Result          : WARNING - connected, but to a different BSSID");
            else sb.AppendLine("Result          : FAILED - not connected");
            if (!pass && o.Reason != 0) sb.AppendLine("Windows reason  : " + o.ReasonText);
            if (!o.NotificationReceived) sb.AppendLine("Note            : Windows did not report a result within 30 s");
            if (!pass && conn == null && !createdProfile)
                sb.AppendLine("Hint            : password changed? Tick 'Ask for password' and connect again");
            sb.AppendLine("Time            : " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("Association     : " + (connectMs / 1000.0).ToString("0.0") + " s  (incl. IP: " + (totalMs / 1000.0).ToString("0.0") + " s)");
            sb.AppendLine("Adapter         : " + a.Name + " (" + a.Description + ")");
            sb.AppendLine("Profile         : " + profile + (createdProfile ? "  (new, manual mode)" : "  (saved)"));
            sb.AppendLine();
            sb.AppendLine("------------- REQUESTED ACCESS POINT -------------");
            sb.AppendLine("SSID            : " + b.Ssid);
            sb.AppendLine("BSSID           : " + b.Bssid);
            sb.AppendLine("Band / channel  : " + b.Band + " / ch " + b.Channel + " (" + b.FreqMHz + " MHz, " + b.WidthMHz + " MHz wide)");
            sb.AppendLine("Standard        : " + b.Standard + (b.Streams > 0 ? ", " + b.Streams + " streams" : "") + (b.Mlo ? ", MLO" : ""));
            sb.AppendLine("Security        : " + b.Security + (b.Cipher.Length > 0 ? " / " + b.Cipher : "") + ", PMF " + b.Pmf);
            sb.AppendLine("Signal at scan  : " + b.Rssi + " dBm (" + b.LinkQuality + " %)");
            if (b.Stations >= 0) sb.AppendLine("AP load         : " + b.Stations + " client(s), channel " + b.ChannelUtil + " % busy");
            sb.AppendLine("802.11k/v/r     : " + b.Amendments);
            sb.AppendLine();
            return sb.ToString();
        }

        private void RenderReport(bool force)
        {
            if (currentAdapter == null) return;
            if (!force && report.Focused) return;   // don't fight the user while they select text
            lastReport = DateTime.Now;
            var g = currentAdapter.Id;
            var sb = new StringBuilder();
            sb.Append(resultHeader);
            sb.AppendLine("-------------- LIVE STATUS (" + DateTime.Now.ToString("HH:mm:ss") + ") --------------");
            var conn = client.QueryConnection(g);
            if (conn == null)
            {
                sb.AppendLine("State           : " + Native.StateName(client.GetInterfaceState(g)));
            }
            else
            {
                int? ch = client.GetChannel(g);
                int? rssi = client.GetRssi(g);
                var scanned = bssList.FirstOrDefault(x => string.Equals(x.Bssid, conn.Bssid, StringComparison.OrdinalIgnoreCase));
                sb.AppendLine("State           : " + Native.StateName(conn.State));
                sb.AppendLine("SSID            : " + conn.Ssid);
                sb.AppendLine("BSSID           : " + conn.Bssid +
                              (target != null && !string.Equals(conn.Bssid, target.Bssid, StringComparison.OrdinalIgnoreCase) ? "  <-- NOT the requested " + target.Bssid : ""));
                sb.AppendLine("Channel         : " + (ch.HasValue ? ch.Value.ToString() : "?") +
                              (scanned != null ? " (" + scanned.Band + ", " + scanned.FreqMHz + " MHz, " + scanned.WidthMHz + " MHz wide)" : ""));
                sb.AppendLine("Signal          : " + (rssi.HasValue ? rssi.Value + " dBm, " : "") + conn.SignalQuality + " % quality");
                sb.AppendLine("PHY             : " + Native.PhyName(conn.PhyType));
                sb.AppendLine("Link rate       : Rx " + (conn.RxKbps / 1000) + " / Tx " + (conn.TxKbps / 1000) + " Mbps");
                sb.AppendLine("Authentication  : " + Native.AuthName(conn.Auth) + (conn.OneX ? " (802.1X)" : ""));
                sb.AppendLine("Encryption      : " + Native.CipherName(conn.Cipher));
                sb.AppendLine("Profile         : " + conn.Profile);
            }
            sb.AppendLine();
            sb.AppendLine("------------------- IP DETAILS -------------------");
            var nic = FindNic(g);
            if (nic == null) sb.AppendLine("(interface not found)");
            else
            {
                var p = nic.GetIPProperties();
                sb.AppendLine("Interface       : " + nic.Name + " (" + nic.OperationalStatus + ")");
                sb.AppendLine("MAC address     : " + WlanClient.FormatMac(nic.GetPhysicalAddress().GetAddressBytes()));
                foreach (var u in p.UnicastAddresses.Where(x => x.Address.AddressFamily == AddressFamily.InterNetwork))
                    sb.AppendLine("IPv4            : " + u.Address + " / " + u.IPv4Mask + (u.Address.ToString().StartsWith("169.254.") ? "  (APIPA - no DHCP)" : ""));
                foreach (var u in p.UnicastAddresses.Where(x => x.Address.AddressFamily == AddressFamily.InterNetworkV6))
                    sb.AppendLine("IPv6            : " + u.Address);
                foreach (var gw in p.GatewayAddresses) sb.AppendLine("Gateway         : " + gw.Address);
                foreach (var d in p.DhcpServerAddresses) sb.AppendLine("DHCP server     : " + d);
                foreach (var d in p.DnsAddresses) sb.AppendLine("DNS server      : " + d);
                if (!string.IsNullOrEmpty(p.DnsSuffix)) sb.AppendLine("DNS suffix      : " + p.DnsSuffix);
            }
            string text = sb.ToString();
            if (text != report.Text) report.Text = text;
        }
    }

    /// <summary>Small Wi-Fi logo for the header.</summary>
    internal class LogoGlyph : Control
    {
        private readonly float scale;

        public LogoGlyph(float scale)
        {
            this.scale = scale;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Theme.Bg;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);
            using (var path = Theme.RoundRect(new RectangleF(0, 0, Width - 1, Height - 1), 8 * scale))
            using (var b = new System.Drawing.Drawing2D.LinearGradientBrush(ClientRectangle, Theme.Accent, Theme.Purple, 45f))
                g.FillPath(b, path);
            float cx = Width / 2f, cy = Height * 0.72f;
            using (var pen = new Pen(Theme.Bg, 2.4f * scale))
            {
                pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                for (int i = 1; i <= 3; i++)
                {
                    float r = Width * 0.17f * i;
                    g.DrawArc(pen, cx - r, cy - r, 2 * r, 2 * r, 225, 90);
                }
            }
            using (var b = new SolidBrush(Theme.Bg)) g.FillEllipse(b, cx - 2.5f * scale, cy - 2.5f * scale, 5 * scale, 5 * scale);
        }
    }

    internal static class PasswordDialog
    {
        public static string Ask(IWin32Window owner, string ssid, string security, float scale)
        {
            using (var f = new Form())
            {
                f.Text = "Wi-Fi password";
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MinimizeBox = false;
                f.MaximizeBox = false;
                f.ShowInTaskbar = false;
                f.AutoSize = true;
                f.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                f.BackColor = Theme.Surface;
                f.ForeColor = Theme.Text;
                f.Font = Theme.Font(9.5f);
                f.HandleCreated += delegate { Theme.DarkTitleBar(f); };

                var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding((int)(16 * scale)) };
                var head = new Label { AutoSize = true, Text = ssid, Font = Theme.SemiBold(12f), ForeColor = Theme.Text };
                var lbl = new Label { AutoSize = true, Text = security + "  ·  Windows has no saved password for this network", ForeColor = Theme.Muted, Margin = new Padding(3, 0, 3, (int)(10 * scale)) };
                var txt = Theme.TextBox(scale);
                txt.Width = (int)(360 * scale);
                txt.UseSystemPasswordChar = true;
                var show = Theme.Check("Show password", scale);
                show.Margin = new Padding(3, (int)(8 * scale), 3, (int)(8 * scale));
                show.CheckedChanged += delegate { txt.UseSystemPasswordChar = !show.Checked; };
                var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
                var ok = Theme.Button("Connect", true, scale);
                ok.DialogResult = DialogResult.OK;
                var cancel = Theme.Button("Cancel", false, scale);
                cancel.DialogResult = DialogResult.Cancel;
                buttons.Controls.Add(ok);
                buttons.Controls.Add(cancel);
                layout.Controls.Add(head);
                layout.Controls.Add(lbl);
                layout.Controls.Add(txt);
                layout.Controls.Add(show);
                layout.Controls.Add(buttons);
                f.Controls.Add(layout);
                f.AcceptButton = ok;
                f.CancelButton = cancel;

                while (true)
                {
                    if (f.ShowDialog(owner) != DialogResult.OK) return null;
                    string k = txt.Text;
                    bool hex64 = k.Length == 64 && k.All(Uri.IsHexDigit);
                    if ((k.Length >= 8 && k.Length <= 63) || hex64) return k;
                    MessageBox.Show(f, "A WPA/WPA2/WPA3 password must be 8 to 63 characters.", "Wi-Fi password",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }
    }
}
