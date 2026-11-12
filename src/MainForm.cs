using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace ThermoControl
{
    public sealed class MainForm : Form
    {
        sealed class Row
        {
            public string Id, Label, Value, Min, Max, Tip, Group;
            public int Image = -1;
        }

        static readonly Regex PerCoreVid = new Regex(@"^Core #\d+ VID$", RegexOptions.Compiled);
        static readonly Regex NotLiveTemp = new Regex(@"Limit|Resolution|Warning Temperature|Critical Temperature", RegexOptions.Compiled);
        static readonly string[] ChartTypes = { "Temperature", "Fan", "Voltage", "Load", "Power", "Clock", "Control" };
        static readonly string[] ChartTypeNames = { "Temperatures", "Fan speeds", "Voltages", "Load", "Power", "Clocks", "Fan controls" };

        readonly Settings settings = Settings.Load();
        readonly HardwareMonitor monitor = new HardwareMonitor();
        readonly Dictionary<string, Ring> history = new Dictionary<string, Ring>();
        readonly HashSet<string> chartChecked = new HashSet<string>();
        readonly List<string> chartIds = new List<string>();
        List<Reading> last = new List<Reading>();
        Dictionary<string, Reading> lastById = new Dictionary<string, Reading>();
        readonly Dictionary<string, FanRule> rules = new Dictionary<string, FanRule>();
        readonly List<string> speedIds = new List<string>();
        readonly Dictionary<string, CheckBox> speedChecks = new Dictionary<string, CheckBox>();
        readonly Dictionary<string, NumericUpDown> speedSpins = new Dictionary<string, NumericUpDown>();
        Panel pnlSpeeds;
        bool syncingSpeeds, warnedFanControl;
        bool pending, infoBuilt, chartDefaultsDone, fillingChartList;
        float scale = 1f;
        string trayText = "";
        Color trayColor = Color.Empty;
        Icon trayIcon;

        TabControl tabs;
        TabPage pgReadings, pgAll, pgCharts, pgInfo;
        TextBox logBox, infoBox;
        Button btnMinimize, btnConfigure;
        CheckBox chkAuto;
        Label lblCpu, lblCpuPct, footer;
        CpuBars cpuBars;
        Panel pnlFans, pnlTemps;
        ListView lvFans, lvTemps, lvAll;
        ColumnsBox voltBox;
        ComboBox cbChartType;
        CheckedListBox clbChart;
        ChartPanel chart;
        NotifyIcon tray;
        ImageList icons;
        ToolTip tip;

        int S(int v) { return (int)Math.Round(v * scale); }

        public MainForm()
        {
            Text = "ThermoControl " + Program.Version;
            Font = new Font("Tahoma", 8.25f);
            AutoScaleMode = AutoScaleMode.None;
            using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            ClientSize = new Size(S(settings.GetInt("width", 440)), S(settings.GetInt("height", 680)));
            LoadRules();
            MinimumSize = new Size(S(380), S(420));
            RestorePosition();

            icons = Art.TrendIcons(S(16));
            tip = new ToolTip();

            BuildUi();
            BuildTray();

            string[] args = Environment.GetCommandLineArgs();
            int tabIndex;
            for (int i = 1; i + 1 < args.Length; i++)
                if (args[i] == "--tab" && int.TryParse(args[i + 1], out tabIndex) && tabIndex >= 0 && tabIndex < tabs.TabCount)
                    tabs.SelectedIndex = tabIndex;

            monitor.IntervalMs = Math.Max(1, settings.GetInt("interval", 1)) * 1000;
            monitor.IncludeNetwork = settings.GetBool("network", false);
            chart.IntervalMs = monitor.IntervalMs;
            monitor.Log += delegate(string s)
            {
                if (IsHandleCreated && !IsDisposed)
                    try { BeginInvoke(new Action<string>(AppendLog), s); } catch { }
            };
            monitor.Updated += delegate(List<Reading> list)
            {
                if (pending || !IsHandleCreated || IsDisposed) return;
                pending = true;
                try { BeginInvoke(new Action<List<Reading>>(OnReadings), list); } catch { pending = false; }
            };
        }

        // ---------------------------------------------------------------- UI construction

        void BuildUi()
        {
            SuspendLayout();

            tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;
            pgReadings = NewPage("Readings");
            pgAll = NewPage("All sensors");
            pgCharts = NewPage("Charts");
            pgInfo = NewPage("Info");
            tabs.TabPages.AddRange(new TabPage[] { pgReadings, pgAll, pgCharts, pgInfo });
            tabs.SelectedIndexChanged += delegate { RefreshSelectedTab(); };

            footer = new Label();
            footer.Dock = DockStyle.Bottom;
            footer.Height = S(18);
            footer.BorderStyle = BorderStyle.Fixed3D;
            footer.TextAlign = ContentAlignment.MiddleCenter;
            footer.Text = "ThermoControl " + Program.Version + " - sensors by LibreHardwareMonitor";

            Panel host = new Panel();
            host.Dock = DockStyle.Fill;
            host.Padding = new Padding(S(4), S(4), S(4), S(2));
            host.Controls.Add(tabs);

            Controls.Add(host);
            Controls.Add(footer);

            // ---- Readings
            logBox = new TextBox();
            logBox.Multiline = true;
            logBox.ReadOnly = true;
            logBox.ScrollBars = ScrollBars.Vertical;
            logBox.BackColor = SystemColors.Window;
            logBox.WordWrap = false;

            btnMinimize = new Button();
            btnMinimize.Text = "Minimize";
            btnMinimize.Click += delegate { WindowState = FormWindowState.Minimized; };

            btnConfigure = new Button();
            btnConfigure.Text = "Configure";
            btnConfigure.Click += delegate { ShowConfig(); };

            chkAuto = new CheckBox();
            chkAuto.Text = "Automatic fan speed";
            chkAuto.CheckAlign = ContentAlignment.TopLeft;
            chkAuto.TextAlign = ContentAlignment.TopLeft;
            chkAuto.Checked = settings.GetBool("auto", false);
            chkAuto.CheckedChanged += delegate
            {
                settings.Set("auto", chkAuto.Checked);
                settings.Save();
                foreach (FanRule r in rules.Values) r.ResetHysteresis();
                ApplyFanControl();
                SyncSpeeds();
            };
            tip.SetToolTip(chkAuto, "On: ticked fans follow their temperature curve (Configure).\nOff: ticked fans hold the percentage set below.");

            pnlSpeeds = new Panel();
            pnlSpeeds.BorderStyle = BorderStyle.Fixed3D;
            pnlSpeeds.AutoScroll = true;

            lblCpu = new Label();
            lblCpu.Text = "CPU Usage";
            lblCpu.TextAlign = ContentAlignment.MiddleLeft;
            lblCpuPct = new Label();
            lblCpuPct.TextAlign = ContentAlignment.MiddleRight;
            cpuBars = new CpuBars();

            lvFans = MakeList(false);
            lvTemps = MakeList(true);
            pnlFans = Sunken(lvFans);
            pnlTemps = Sunken(lvTemps);

            ContextMenuStrip tempMenu = new ContextMenuStrip();
            ToolStripMenuItem miTray = new ToolStripMenuItem("Show in tray icon");
            miTray.Click += delegate
            {
                if (lvTemps.SelectedItems.Count == 0) return;
                settings.Set("tray", lvTemps.SelectedItems[0].Name);
                settings.Save();
                UpdateTray();
            };
            tempMenu.Items.Add(miTray);
            lvTemps.ContextMenuStrip = tempMenu;

            voltBox = new ColumnsBox();

            pgReadings.Controls.AddRange(new Control[]
            {
                logBox, btnMinimize, btnConfigure, chkAuto, lblCpu, cpuBars, lblCpuPct, pnlFans, pnlSpeeds, pnlTemps, voltBox
            });
            pgReadings.Resize += delegate { LayoutReadings(); };

            // ---- All sensors
            lvAll = new ListView();
            lvAll.View = View.Details;
            lvAll.FullRowSelect = true;
            lvAll.Dock = DockStyle.Fill;
            lvAll.ShowGroups = true;
            lvAll.HideSelection = false;
            lvAll.Columns.Add("Sensor", S(190));
            lvAll.Columns.Add("Value", S(72));
            lvAll.Columns.Add("Min", S(64));
            lvAll.Columns.Add("Max", S(64));
            SetDoubleBuffered(lvAll);
            pgAll.Padding = new Padding(S(4));
            pgAll.Controls.Add(lvAll);

            // ---- Charts
            Panel left = new Panel();
            left.Dock = DockStyle.Left;
            left.Width = S(150);
            left.Padding = new Padding(0, 0, S(4), 0);
            cbChartType = new ComboBox();
            cbChartType.DropDownStyle = ComboBoxStyle.DropDownList;
            cbChartType.Dock = DockStyle.Top;
            cbChartType.Items.AddRange(ChartTypeNames);
            cbChartType.SelectedIndex = 0;
            cbChartType.SelectedIndexChanged += delegate { chartIds.Clear(); UpdateChart(); };
            clbChart = new CheckedListBox();
            clbChart.Dock = DockStyle.Fill;
            clbChart.CheckOnClick = true;
            clbChart.IntegralHeight = false;
            clbChart.ItemCheck += delegate(object s, ItemCheckEventArgs e)
            {
                if (fillingChartList) return;
                string id = chartIds[e.Index];
                if (e.NewValue == CheckState.Checked) chartChecked.Add(id); else chartChecked.Remove(id);
                BeginInvoke(new MethodInvoker(UpdateChart));
            };
            left.Controls.Add(clbChart);
            left.Controls.Add(cbChartType);
            chart = new ChartPanel();
            chart.Dock = DockStyle.Fill;
            chart.Font = Font;
            pgCharts.Padding = new Padding(S(4));
            pgCharts.Controls.Add(chart);
            pgCharts.Controls.Add(left);

            // ---- Info
            infoBox = new TextBox();
            infoBox.Multiline = true;
            infoBox.ReadOnly = true;
            infoBox.ScrollBars = ScrollBars.Vertical;
            infoBox.Dock = DockStyle.Fill;
            infoBox.BackColor = SystemColors.Window;
            pgInfo.Padding = new Padding(S(4));
            pgInfo.Controls.Add(infoBox);

            ResumeLayout(true);
            LayoutReadings();
        }

        TabPage NewPage(string title)
        {
            TabPage p = new TabPage(title);
            p.UseVisualStyleBackColor = false;
            p.BackColor = SystemColors.Control;
            return p;
        }

        ListView MakeList(bool withIcons)
        {
            ListView lv = new ListView();
            lv.View = View.Details;
            lv.HeaderStyle = ColumnHeaderStyle.None;
            lv.BorderStyle = BorderStyle.None;
            lv.BackColor = SystemColors.Control;
            lv.FullRowSelect = true;
            lv.MultiSelect = false;
            lv.ShowItemToolTips = true;
            lv.Dock = DockStyle.Fill;
            lv.Columns.Add("", S(110));
            lv.Columns.Add("", S(60));
            if (withIcons) lv.SmallImageList = icons;
            lv.Resize += delegate { FitColumns(lv); };
            SetDoubleBuffered(lv);
            return lv;
        }

        Panel Sunken(Control inner)
        {
            Panel p = new Panel();
            p.BorderStyle = BorderStyle.Fixed3D;
            p.Padding = new Padding(S(2));
            p.Controls.Add(inner);
            return p;
        }

        static void SetDoubleBuffered(Control c)
        {
            PropertyInfo pi = typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic);
            if (pi != null) pi.SetValue(c, true, null);
        }

        void LayoutReadings()
        {
            if (voltBox == null) return;
            Size cs = pgReadings.ClientSize;
            int m = S(6);
            int rightW = S(108);
            int leftW = cs.Width - rightW - 3 * m;
            if (leftW < 50) return;

            logBox.SetBounds(m, m, leftW, S(58));
            int y = m + S(58) + S(5);
            lblCpu.SetBounds(m, y, S(62), S(16));
            lblCpuPct.SetBounds(m + leftW - S(44), y, S(44), S(16));
            cpuBars.SetBounds(m + S(62), y, leftW - S(62) - S(46), S(16));

            int rx = m + leftW + m;
            btnMinimize.SetBounds(rx, m, rightW, S(24));
            btnConfigure.SetBounds(rx, m + S(28), rightW, S(24));
            chkAuto.SetBounds(rx + S(4), m + S(57), rightW - S(4), S(30));

            int top = y + S(16) + S(6);
            int vh = voltBox.PreferredHeightFor(voltBox.ItemCount);
            int maxVh = (cs.Height - top) / 2;
            if (vh > maxVh) vh = maxVh;
            int midH = cs.Height - top - vh - 2 * m;
            if (midH < S(40)) midH = S(40);
            int half = (cs.Width - 3 * m) / 2;
            if (speedIds.Count == 0)
            {
                pnlSpeeds.Visible = false;
                pnlFans.SetBounds(m, top, half, midH);
            }
            else
            {
                int fansH = Math.Max(S(40), lvFans.Items.Count * S(17) + S(10));
                int speedsH = speedIds.Count * S(22) + S(10);
                if (fansH + m + speedsH > midH)
                {
                    // not enough room: fans keep at most half, the speeds panel scrolls
                    fansH = Math.Min(fansH, Math.Max(S(40), midH - m - Math.Min(speedsH, midH / 2)));
                }
                else fansH = midH - m - speedsH;
                pnlFans.SetBounds(m, top, half, fansH);
                pnlSpeeds.SetBounds(m, top + fansH + m, half, midH - fansH - m);
                pnlSpeeds.Visible = true;
            }
            pnlTemps.SetBounds(2 * m + half, top, cs.Width - 3 * m - half, midH);
            voltBox.SetBounds(m, top + midH + m, cs.Width - 2 * m, vh);
        }

        void FitColumns(ListView lv)
        {
            if (lv.Columns.Count < 2) return;
            int w0 = S(30);
            foreach (ListViewItem it in lv.Items)
            {
                int w = TextRenderer.MeasureText(it.Text, lv.Font).Width;
                if (w > w0) w0 = w;
            }
            w0 += lv.SmallImageList != null ? S(24) : S(8);
            int client = lv.ClientSize.Width;
            int minValue = S(58);
            if (w0 > client - minValue) w0 = Math.Max(S(40), client - minValue);
            int w1 = Math.Max(S(30), client - w0 - 1);
            if (lv.Columns[0].Width != w0) lv.Columns[0].Width = w0;
            if (lv.Columns[1].Width != w1) lv.Columns[1].Width = w1;
        }

        // ---------------------------------------------------------------- tray

        void BuildTray()
        {
            tray = new NotifyIcon();
            tray.Icon = Icon;
            tray.Text = "ThermoControl";
            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem show = new ToolStripMenuItem("Show ThermoControl");
            show.Font = new Font(show.Font, FontStyle.Bold);
            show.Click += delegate { RestoreWindow(); };
            ToolStripMenuItem exit = new ToolStripMenuItem("Exit");
            exit.Click += delegate { Close(); };
            menu.Items.Add(show);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exit);
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                if (Visible && WindowState != FormWindowState.Minimized) WindowState = FormWindowState.Minimized;
                else RestoreWindow();
            };
            tray.Visible = true;
        }

        void RestoreWindow()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        Reading TrayReading()
        {
            string id = settings.Get("tray", "");
            Reading firstCpu = null, firstAny = null;
            foreach (Reading r in last)
            {
                if (r.TypeName != "Temperature" || !r.Value.HasValue) continue;
                if (r.Id == id) return r;
                if (firstAny == null) firstAny = r;
                if (firstCpu == null && r.HwType == "Cpu") firstCpu = r;
            }
            return firstCpu ?? firstAny;
        }

        void UpdateTray()
        {
            Reading r = TrayReading();
            if (r == null) return;
            float v = r.Value.Value;
            string text = Math.Round(v).ToString(CultureInfo.InvariantCulture);
            Color c = Art.TempColor(v);
            if (text != trayText || c != trayColor)
            {
                trayText = text;
                trayColor = c;
                Icon old = trayIcon;
                trayIcon = Art.NumberIcon(text, c);
                tray.Icon = trayIcon;
                if (old != null) old.Dispose();
            }
            string tipText = "ThermoControl - " + Label(r) + ": " + Fmt.Value(r.Type, r.Value, true);
            if (tipText.Length > 63) tipText = tipText.Substring(0, 63);
            if (tray.Text != tipText) tray.Text = tipText;
        }

        // ---------------------------------------------------------------- data

        void AppendLog(string line)
        {
            logBox.AppendText(line + "\r\n");
        }

        void OnReadings(List<Reading> list)
        {
            pending = false;
            if (IsDisposed) return;
            last = list;
            lastById = new Dictionary<string, Reading>();
            foreach (Reading r in list)
            {
                lastById[r.Id] = r;
                if (!r.Value.HasValue) continue;
                float v = r.Value.Value;
                if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                Ring ring;
                if (!history.TryGetValue(r.Id, out ring)) { ring = new Ring(); history[r.Id] = ring; }
                ring.Add(v);
            }
            ApplyFanControl();
            UpdateReadings();
            SyncSpeeds();
            RefreshSelectedTab();
            if (!infoBuilt && list.Count > 0) { BuildInfo(); infoBuilt = true; }
            UpdateTray();
        }

        void RefreshSelectedTab()
        {
            if (tabs.SelectedTab == pgAll) UpdateAll();
            else if (tabs.SelectedTab == pgCharts) UpdateChart();
            else if (tabs.SelectedTab == pgInfo) BuildInfo();
        }

        static string Label(Reading r)
        {
            if (r.HwType == "Storage" && r.TypeName == "Temperature")
            {
                string rest = r.Name.Replace("Temperature", "").Trim();
                return rest.Length == 0 ? r.Prefix : r.Prefix + " " + rest;
            }
            if (r.Prefix == "MB") return r.Name;
            if (r.Name.StartsWith(r.Prefix + " ", StringComparison.OrdinalIgnoreCase)) return r.Name;
            return r.Prefix + " " + r.Name;
        }

        int Trend(Reading r)
        {
            float v = r.Value.Value;
            float limit = r.HwType == "Storage" ? 60f : (r.HwType == "Cpu" || r.HwType.StartsWith("Gpu")) ? 85f : 80f;
            if (v >= limit) return Art.Flame;
            Ring h;
            if (history.TryGetValue(r.Id, out h) && h.Count >= 6)
            {
                float d = h[h.Count - 1] - h[h.Count - 6];
                if (d >= 1f) return Art.Up;
                if (d <= -1f) return Art.Down;
            }
            return Art.Ok;
        }

        void UpdateReadings()
        {
            List<Row> temps = new List<Row>(), fans = new List<Row>();
            List<string[]> volts = new List<string[]>();
            List<float> cores = new List<float>();
            float? total = null;

            foreach (Reading r in last)
            {
                if (!r.Value.HasValue) continue;
                string type = r.TypeName;
                if (type == "Temperature")
                {
                    // thresholds and unconnected probes are not live temperatures; they stay in "All sensors"
                    if (NotLiveTemp.IsMatch(r.Name) || r.Value.Value == 0f) continue;
                    Row row = new Row();
                    row.Id = r.Id;
                    row.Label = Label(r) + ":";
                    row.Value = Fmt.Value(r.Type, r.Value, true);
                    row.Image = Trend(r);
                    row.Tip = r.Hardware + " - " + r.Name;
                    temps.Add(row);
                }
                else if (type == "Fan")
                {
                    Row row = new Row();
                    row.Id = r.Id;
                    row.Label = Label(r) + ":";
                    row.Value = Fmt.Value(r.Type, r.Value, true);
                    row.Tip = r.Hardware + " - " + r.Name;
                    fans.Add(row);
                }
                else if (type == "Voltage")
                {
                    if (PerCoreVid.IsMatch(r.Name)) continue;
                    volts.Add(new string[] { Label(r) + ":", Fmt.Value(r.Type, r.Value, true) });
                }
                else if (type == "Load" && r.HwType == "Cpu")
                {
                    if (r.Name.StartsWith("CPU Core #")) cores.Add(r.Value.Value);
                    else if (r.Name == "CPU Total") total = r.Value;
                }
            }

            SyncList(lvTemps, temps);
            SyncList(lvFans, fans);
            bool relayout = volts.Count != voltBox.ItemCount;
            voltBox.SetItems(volts);
            if (relayout) LayoutReadings();
            cpuBars.SetValues(cores.ToArray());
            lblCpuPct.Text = total.HasValue ? total.Value.ToString("F1", CultureInfo.InvariantCulture) + "%" : "";
        }

        void SyncList(ListView lv, List<Row> rows)
        {
            bool same = lv.Items.Count == rows.Count;
            if (same)
                for (int i = 0; i < rows.Count; i++)
                    if (lv.Items[i].Name != rows[i].Id) { same = false; break; }

            if (!same)
            {
                lv.BeginUpdate();
                lv.Items.Clear();
                foreach (Row row in rows)
                {
                    ListViewItem it = new ListViewItem(row.Label, row.Image);
                    it.Name = row.Id;
                    it.SubItems.Add(row.Value);
                    it.ToolTipText = row.Tip;
                    lv.Items.Add(it);
                }
                FitColumns(lv);
                lv.EndUpdate();
                return;
            }

            for (int i = 0; i < rows.Count; i++)
            {
                ListViewItem it = lv.Items[i];
                Row row = rows[i];
                if (it.SubItems[1].Text != row.Value) it.SubItems[1].Text = row.Value;
                if (it.ImageIndex != row.Image) it.ImageIndex = row.Image;
            }
        }

        void UpdateAll()
        {
            bool same = lvAll.Items.Count == last.Count;
            if (same)
                for (int i = 0; i < last.Count; i++)
                    if (lvAll.Items[i].Name != last[i].Id) { same = false; break; }

            if (!same)
            {
                lvAll.BeginUpdate();
                lvAll.Items.Clear();
                lvAll.Groups.Clear();
                Dictionary<string, ListViewGroup> groups = new Dictionary<string, ListViewGroup>();
                foreach (Reading r in last)
                {
                    ListViewGroup g;
                    if (!groups.TryGetValue(r.Group, out g))
                    {
                        g = new ListViewGroup(r.Group);
                        groups[r.Group] = g;
                        lvAll.Groups.Add(g);
                    }
                    ListViewItem it = new ListViewItem(r.Name + "  [" + r.TypeName + "]");
                    it.Name = r.Id;
                    it.Group = g;
                    it.SubItems.Add(Fmt.Value(r.Type, r.Value, false));
                    it.SubItems.Add(Fmt.Value(r.Type, r.Min, false));
                    it.SubItems.Add(Fmt.Value(r.Type, r.Max, false));
                    lvAll.Items.Add(it);
                }
                lvAll.EndUpdate();
                return;
            }

            for (int i = 0; i < last.Count; i++)
            {
                Reading r = last[i];
                ListViewItem it = lvAll.Items[i];
                SetSub(it, 1, Fmt.Value(r.Type, r.Value, false));
                SetSub(it, 2, Fmt.Value(r.Type, r.Min, false));
                SetSub(it, 3, Fmt.Value(r.Type, r.Max, false));
            }
        }

        static void SetSub(ListViewItem it, int index, string text)
        {
            if (it.SubItems[index].Text != text) it.SubItems[index].Text = text;
        }

        void UpdateChart()
        {
            string type = ChartTypes[Math.Max(0, cbChartType.SelectedIndex)];
            List<Reading> of = new List<Reading>();
            foreach (Reading r in last)
                if (r.TypeName == type && r.Value.HasValue) of.Add(r);

            if (!chartDefaultsDone && type == "Temperature" && of.Count > 0)
            {
                chartDefaultsDone = true;
                Reading t = TrayReading();
                if (t != null) chartChecked.Add(t.Id);
                foreach (Reading r in of)
                    if (r.HwType.StartsWith("Gpu")) { chartChecked.Add(r.Id); break; }
            }

            bool same = chartIds.Count == of.Count;
            if (same)
                for (int i = 0; i < of.Count; i++)
                    if (chartIds[i] != of[i].Id) { same = false; break; }
            if (!same)
            {
                fillingChartList = true;
                clbChart.BeginUpdate();
                clbChart.Items.Clear();
                chartIds.Clear();
                foreach (Reading r in of)
                {
                    chartIds.Add(r.Id);
                    clbChart.Items.Add(Label(r), chartChecked.Contains(r.Id));
                }
                clbChart.EndUpdate();
                fillingChartList = false;
            }

            List<ChartSeries> series = new List<ChartSeries>();
            for (int i = 0; i < of.Count; i++)
            {
                Ring ring;
                if (!chartChecked.Contains(of[i].Id) || !history.TryGetValue(of[i].Id, out ring)) continue;
                ChartSeries s = new ChartSeries();
                s.Label = Label(of[i]) + "  " + Fmt.Value(of[i].Type, of[i].Value, true);
                s.Color = ChartPanel.Palette[series.Count % ChartPanel.Palette.Length];
                s.Data = ring;
                series.Add(s);
            }
            chart.SetSeries(series, Fmt.Unit(type));
        }

        void BuildInfo()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("ThermoControl " + Program.Version);
            sb.AppendLine("Sensor library: LibreHardwareMonitorLib " + typeof(Computer).Assembly.GetName().Version);
            bool admin = false;
            try { admin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { }
            sb.AppendLine("Running as administrator: " + (admin ? "yes" : "NO (most sensors need it)"));
            sb.AppendLine("PawnIO driver: " + (HardwareMonitor.PawnIoInstalled() ? "installed" : "NOT FOUND (motherboard and CPU sensors need it)"));
            sb.AppendLine("Update interval: " + (monitor.IntervalMs / 1000) + " s");
            sb.AppendLine("Sensors found: " + last.Count);
            int managedCount = 0, controllable = 0;
            foreach (Reading r in last)
            {
                if (!r.Controllable) continue;
                controllable++;
                FanRule rule;
                if (rules.TryGetValue(r.Id, out rule) && rule.Managed) managedCount++;
            }
            sb.AppendLine("Fans controlled by ThermoControl: " + managedCount + " of " + controllable + " controllable");
            sb.AppendLine();
            sb.AppendLine("Detected hardware:");
            List<string> order = new List<string>();
            Dictionary<string, int> counts = new Dictionary<string, int>();
            foreach (Reading r in last)
            {
                if (!counts.ContainsKey(r.Group)) { counts[r.Group] = 0; order.Add(r.Group); }
                counts[r.Group]++;
            }
            foreach (string g in order) sb.AppendLine("  " + g + "  (" + counts[g] + " sensors)");
            string text = sb.ToString();
            if (infoBox.Text != text) infoBox.Text = text;
        }

        // ---------------------------------------------------------------- fan control

        void LoadRules()
        {
            int n = settings.GetInt("fans", 0);
            for (int i = 0; i < n; i++)
            {
                FanRule r = FanRule.Parse(settings.Get("fan" + i, ""));
                if (r != null) rules[r.Id] = r;
            }
        }

        void SaveRules()
        {
            int i = 0;
            foreach (FanRule r in rules.Values) settings.Set("fan" + (i++), r.Serialize());
            settings.Set("fans", i);
            settings.Save();
        }

        FanRule GetRule(string id)
        {
            FanRule r;
            if (!rules.TryGetValue(id, out r))
            {
                r = new FanRule();
                r.Id = id;
                rules[id] = r;
            }
            return r;
        }

        bool UsesCurve(FanRule rule)
        {
            return chkAuto.Checked && rule.TempId.Length > 0;
        }

        /// <summary>Computes the wanted duty of every managed fan and hands it to the monitor thread.</summary>
        void ApplyFanControl()
        {
            foreach (Reading r in last)
            {
                if (!r.Controllable) continue;
                FanRule rule;
                if (!rules.TryGetValue(r.Id, out rule) || !rule.Managed)
                {
                    monitor.SetTarget(r.Id, null);
                    continue;
                }
                float target = rule.Manual;
                if (UsesCurve(rule))
                {
                    Reading t;
                    // a lost temperature sensor must never leave a fan slow
                    if (lastById.TryGetValue(rule.TempId, out t) && t.Value.HasValue) target = rule.Evaluate(t.Value.Value);
                    else target = 100f;
                }
                rule.Target = (float)Math.Round(Math.Max(0f, Math.Min(100f, target)));
                monitor.SetTarget(r.Id, rule.Target);
            }
        }

        bool ConfirmTakeControl()
        {
            if (warnedFanControl) return true;
            bool other = false;
            try { other = System.Diagnostics.Process.GetProcessesByName("FanControl").Length > 0; } catch { }
            if (other)
            {
                DialogResult dr = MessageBox.Show(this,
                    "FanControl is running. If it controls the same fan, the two programs will fight over it.\n\n" +
                    "Take control of this fan in ThermoControl anyway?",
                    "ThermoControl", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (dr != DialogResult.Yes) return false;
            }
            warnedFanControl = true;
            return true;
        }

        void RebuildSpeeds(List<Reading> ctl)
        {
            pnlSpeeds.SuspendLayout();
            while (pnlSpeeds.Controls.Count > 0) pnlSpeeds.Controls[0].Dispose();
            speedIds.Clear();
            speedChecks.Clear();
            speedSpins.Clear();
            int w = pnlSpeeds.ClientSize.Width - System.Windows.Forms.SystemInformation.VerticalScrollBarWidth;
            if (w < S(120)) w = S(120);
            int y = S(3);
            foreach (Reading r in ctl)
            {
                string id = r.Id;
                CheckBox cb = new CheckBox();
                cb.Text = Label(r);
                cb.AutoEllipsis = true;
                cb.SetBounds(S(4), y, w - S(62), S(20));
                cb.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
                tip.SetToolTip(cb, r.Hardware + " - " + r.Name + "\nTick to control this fan from ThermoControl.");
                NumericUpDown nud = new NumericUpDown();
                nud.Minimum = 0; nud.Maximum = 100;
                nud.SetBounds(w - S(54), y, S(50), S(20));
                nud.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                nud.TextAlign = HorizontalAlignment.Right;

                cb.CheckedChanged += delegate
                {
                    if (syncingSpeeds) return;
                    FanRule rule = GetRule(id);
                    if (cb.Checked)
                    {
                        if (!ConfirmTakeControl())
                        {
                            syncingSpeeds = true; cb.Checked = false; syncingSpeeds = false;
                            return;
                        }
                        Reading now;
                        if (!rule.Managed && lastById.TryGetValue(id, out now) && now.Value.HasValue)
                            rule.Manual = (float)Math.Round(now.Value.Value);   // start from the current speed, no jump
                        rule.Managed = true;
                        rule.ResetHysteresis();
                    }
                    else rule.Managed = false;
                    SaveRules();
                    ApplyFanControl();
                    SyncSpeeds();
                };
                nud.ValueChanged += delegate
                {
                    if (syncingSpeeds) return;
                    FanRule rule = GetRule(id);
                    if (!rule.Managed || UsesCurve(rule)) return;
                    rule.Manual = (float)nud.Value;
                    SaveRules();
                    ApplyFanControl();
                };

                speedIds.Add(id);
                speedChecks[id] = cb;
                speedSpins[id] = nud;
                pnlSpeeds.Controls.Add(cb);
                pnlSpeeds.Controls.Add(nud);
                y += S(22);
            }
            pnlSpeeds.ResumeLayout();
            LayoutReadings();
        }

        void SyncSpeeds()
        {
            List<Reading> ctl = new List<Reading>();
            foreach (Reading r in last) if (r.Controllable) ctl.Add(r);

            bool same = ctl.Count == speedIds.Count;
            if (same)
                for (int i = 0; i < ctl.Count; i++)
                    if (ctl[i].Id != speedIds[i]) { same = false; break; }
            if (!same) RebuildSpeeds(ctl);

            syncingSpeeds = true;
            foreach (Reading r in ctl)
            {
                CheckBox cb = speedChecks[r.Id];
                NumericUpDown nud = speedSpins[r.Id];
                FanRule rule;
                bool managed = rules.TryGetValue(r.Id, out rule) && rule.Managed;
                if (cb.Checked != managed) cb.Checked = managed;
                bool manual = managed && !UsesCurve(rule);
                if (nud.Enabled != manual) nud.Enabled = manual;
                decimal show;
                if (manual) show = (decimal)rule.Manual;
                else if (managed) show = (decimal)rule.Target;
                else show = r.Value.HasValue ? (decimal)Math.Round(Math.Max(0f, Math.Min(100f, r.Value.Value))) : 0;
                if (!(manual && nud.Focused) && nud.Value != show) nud.Value = show;
            }
            syncingSpeeds = false;
        }

        List<Reading> LiveTemps()
        {
            List<Reading> temps = new List<Reading>();
            foreach (Reading r in last)
                if (r.TypeName == "Temperature" && r.Value.HasValue && r.Value.Value != 0f && !NotLiveTemp.IsMatch(r.Name))
                    temps.Add(r);
            return temps;
        }

        // ---------------------------------------------------------------- configure dialog

        void ShowConfig()
        {
            using (Form f = new Form())
            {
                f.Text = "Configure";
                f.Font = Font;
                f.AutoScaleMode = AutoScaleMode.None;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = false;
                f.MinimizeBox = false;
                f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.CenterParent;
                f.ClientSize = new Size(S(480), S(404));

                Label l1 = new Label();
                l1.Text = "Update interval (seconds):";
                l1.SetBounds(S(12), S(15), S(170), S(16));
                NumericUpDown nud = new NumericUpDown();
                nud.Minimum = 1; nud.Maximum = 60;
                nud.Value = Math.Max(1, Math.Min(60, monitor.IntervalMs / 1000));
                nud.SetBounds(S(190), S(12), S(56), S(21));

                Label l2 = new Label();
                l2.Text = "Temperature in tray icon:";
                l2.SetBounds(S(12), S(45), S(170), S(16));
                ComboBox cb = new ComboBox();
                cb.DropDownStyle = ComboBoxStyle.DropDownList;
                cb.SetBounds(S(12), S(63), S(306), S(21));
                List<string> ids = new List<string>();
                Reading current = TrayReading();
                foreach (Reading r in last)
                {
                    if (r.TypeName != "Temperature" || !r.Value.HasValue) continue;
                    ids.Add(r.Id);
                    cb.Items.Add(Label(r) + "  (" + r.Hardware + ")");
                    if (current != null && r.Id == current.Id) cb.SelectedIndex = cb.Items.Count - 1;
                }

                CheckBox cStart = new CheckBox();
                cStart.Text = "Start minimized to tray";
                cStart.Checked = settings.GetBool("startmin", false);
                cStart.SetBounds(S(12), S(92), S(300), S(18));

                CheckBox cNet = new CheckBox();
                cNet.Text = "Monitor network adapters (applies after restart)";
                cNet.Checked = settings.GetBool("network", false);
                cNet.SetBounds(S(12), S(113), S(310), S(18));

                Button ok = new Button();
                ok.Text = "OK";
                ok.DialogResult = DialogResult.OK;
                ok.SetBounds(S(312), S(372), S(75), S(24));
                Button cancel = new Button();
                cancel.Text = "Cancel";
                cancel.DialogResult = DialogResult.Cancel;
                cancel.SetBounds(S(393), S(372), S(75), S(24));
                f.AcceptButton = ok;
                f.CancelButton = cancel;

                TabControl ct = new TabControl();
                ct.SetBounds(S(8), S(8), S(464), S(356));
                TabPage pFans = NewPage("Fan control");
                TabPage pOpts = NewPage("Options");
                ct.TabPages.Add(pFans);
                ct.TabPages.Add(pOpts);
                pOpts.Controls.AddRange(new Control[] { l1, nud, l2, cb, cStart, cNet });

                // ---- fan control page: curves are edited on copies and committed on OK
                List<Reading> ctl = new List<Reading>();
                foreach (Reading r in last) if (r.Controllable) ctl.Add(r);
                List<Reading> temps = LiveTemps();
                Dictionary<string, FanRule> edit = new Dictionary<string, FanRule>();
                foreach (Reading r in ctl) edit[r.Id] = GetRule(r.Id).Clone();

                ListBox lb = new ListBox();
                lb.IntegralHeight = false;
                lb.SetBounds(S(8), S(8), S(140), S(262));
                foreach (Reading r in ctl) lb.Items.Add(Label(r));

                Label lt = new Label();
                lt.Text = "Speed follows this temperature:";
                lt.SetBounds(S(156), S(8), S(292), S(16));
                ComboBox cbT = new ComboBox();
                cbT.DropDownStyle = ComboBoxStyle.DropDownList;
                cbT.SetBounds(S(156), S(26), S(292), S(21));
                cbT.Items.Add("(none - manual percentage only)");
                foreach (Reading r in temps) cbT.Items.Add(Label(r) + "  (" + r.Hardware + ")");

                CurveEditor ce = new CurveEditor();
                ce.Font = Font;
                ce.SetBounds(S(156), S(54), S(292), S(216));

                Label hint = new Label();
                hint.ForeColor = SystemColors.GrayText;
                hint.Text = "Drag a point to move it. Double-click adds a point, right-click removes one.\n" +
                            "A curve is used for fans ticked on the Readings tab while \"Automatic fan speed\" is on. " +
                            "Speed rises at once and falls after the temperature drops by 2°C.";
                hint.SetBounds(S(8), S(276), S(440), S(48));

                bool loading = false;
                lb.SelectedIndexChanged += delegate
                {
                    if (lb.SelectedIndex < 0) return;
                    FanRule er = edit[ctl[lb.SelectedIndex].Id];
                    loading = true;
                    int sel = 0;
                    for (int i = 0; i < temps.Count; i++) if (temps[i].Id == er.TempId) sel = i + 1;
                    cbT.SelectedIndex = sel;
                    loading = false;
                    ce.Points = er.Curve;
                    ce.Enabled = sel > 0;
                    ce.Marker = sel > 0 ? temps[sel - 1].Value : null;
                    ce.Invalidate();
                };
                cbT.SelectedIndexChanged += delegate
                {
                    if (loading || lb.SelectedIndex < 0) return;
                    FanRule er = edit[ctl[lb.SelectedIndex].Id];
                    er.TempId = cbT.SelectedIndex > 0 ? temps[cbT.SelectedIndex - 1].Id : "";
                    ce.Enabled = cbT.SelectedIndex > 0;
                    ce.Marker = cbT.SelectedIndex > 0 ? temps[cbT.SelectedIndex - 1].Value : null;
                    ce.Invalidate();
                };

                if (ctl.Count == 0)
                {
                    Label none = new Label();
                    none.Text = "No controllable fans were found.";
                    none.SetBounds(S(8), S(8), S(440), S(20));
                    pFans.Controls.Add(none);
                }
                else
                {
                    pFans.Controls.AddRange(new Control[] { lb, lt, cbT, ce, hint });
                    lb.SelectedIndex = 0;
                }

                f.Controls.AddRange(new Control[] { ct, ok, cancel });

                if (f.ShowDialog(this) != DialogResult.OK) return;

                foreach (KeyValuePair<string, FanRule> kv in edit)
                {
                    FanRule real = GetRule(kv.Key);
                    real.TempId = kv.Value.TempId;
                    real.Curve = kv.Value.Curve;
                    real.ResetHysteresis();
                }
                SaveRules();
                ApplyFanControl();
                SyncSpeeds();

                monitor.IntervalMs = (int)nud.Value * 1000;
                chart.IntervalMs = monitor.IntervalMs;
                settings.Set("interval", (int)nud.Value);
                if (cb.SelectedIndex >= 0) settings.Set("tray", ids[cb.SelectedIndex]);
                settings.Set("startmin", cStart.Checked);
                settings.Set("network", cNet.Checked);
                settings.Save();
                UpdateTray();
            }
        }

        // ---------------------------------------------------------------- window lifetime

        void RestorePosition()
        {
            int x = settings.GetInt("x", int.MinValue), y = settings.GetInt("y", int.MinValue);
            if (x == int.MinValue || y == int.MinValue) { StartPosition = FormStartPosition.CenterScreen; return; }
            Rectangle r = new Rectangle(x, y, Width, Height);
            foreach (Screen s in Screen.AllScreens)
                if (s.WorkingArea.IntersectsWith(r))
                {
                    StartPosition = FormStartPosition.Manual;
                    Location = new Point(x, y);
                    return;
                }
            StartPosition = FormStartPosition.CenterScreen;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            monitor.Start();

            // lets a second launch show this window, or replace this copy ("--restart")
            try
            {
                EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
                EventWaitHandle quit = new EventWaitHandle(false, EventResetMode.AutoReset, Program.QuitEventName);
                Thread t = new Thread(delegate()
                {
                    while (true)
                    {
                        int which = WaitHandle.WaitAny(new WaitHandle[] { show, quit });
                        if (IsDisposed || !IsHandleCreated) return;
                        try
                        {
                            if (which == 0) BeginInvoke(new MethodInvoker(RestoreWindow));
                            else { BeginInvoke(new MethodInvoker(Close)); return; }
                        }
                        catch { return; }
                    }
                });
                t.IsBackground = true;
                t.Start();
            }
            catch { }

            if (settings.GetBool("startmin", false))
                BeginInvoke(new MethodInvoker(delegate { WindowState = FormWindowState.Minimized; }));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized && tray != null) Hide();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (WindowState == FormWindowState.Normal && Visible)
            {
                settings.Set("x", Location.X);
                settings.Set("y", Location.Y);
                settings.Set("width", (int)Math.Round(ClientSize.Width / scale));
                settings.Set("height", (int)Math.Round(ClientSize.Height / scale));
            }
            settings.Save();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            tray.Visible = false;
            tray.Dispose();
            monitor.Dispose();
            if (trayIcon != null) trayIcon.Dispose();
            base.OnFormClosed(e);
        }
    }
}
