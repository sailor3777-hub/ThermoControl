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
    public sealed class MainForm : CarbonForm
    {
        static readonly Regex PerCoreVid = new Regex(@"^Core #\d+ VID$", RegexOptions.Compiled);
        static readonly Regex NotLiveTemp = new Regex(@"Limit|Resolution|Warning Temperature|Critical Temperature", RegexOptions.Compiled);
        static readonly string[] ChartTypes = { "Temperature", "Fan", "Voltage", "Load", "Power", "Clock", "Control" };
        static readonly string[] ChartTypeNames = { "Temperatures", "Fan speeds", "Voltages", "Load", "Power", "Clocks", "Fan controls" };

        readonly Settings settings = Settings.Load();
        readonly HardwareMonitor monitor = new HardwareMonitor();
        readonly Dictionary<string, Ring> history = new Dictionary<string, Ring>();
        readonly HashSet<string> chartChecked = new HashSet<string>();
        List<Reading> last = new List<Reading>();
        Dictionary<string, Reading> lastById = new Dictionary<string, Reading>();
        readonly Dictionary<string, FanRule> rules = new Dictionary<string, FanRule>();
        readonly Dictionary<string, SensorCurve> curves = new Dictionary<string, SensorCurve>();   // by temperature id
        readonly List<string> speedIds = new List<string>();
        readonly Dictionary<string, CheckBox> speedChecks = new Dictionary<string, CheckBox>();
        readonly Dictionary<string, LedSpin> speedSpins = new Dictionary<string, LedSpin>();
        Panel pnlSpeeds;
        bool syncingSpeeds, warnedFanControl;
        bool pending, infoBuilt, chartDefaultsDone;
        float scale = 1f;
        string trayText = "";
        Color trayColor = Color.Empty;
        Icon trayIcon;

        CarbonTabs tabs;
        CarbonPanel pgReadings, pgAll, pgCharts, pgInfo;
        TextBox logBox, infoBox;
        LedButton btnMinimize, btnConfigure;
        CheckBox chkAuto;
        Label lblCpu, lblCpuPct, footer;
        CpuBars cpuBars;
        ScreenFrame logFrame, speedsFrame;
        ScreenList lvFans, lvTemps, lvAll;
        ColumnsBox voltBox;
        LedCombo cbChartType;
        ScreenList clbChart;
        ChartPanel chart;
        NotifyIcon tray;
        ImageList icons;
        ToolTip tip;

        int S(int v) { return (int)Math.Round(v * scale); }

        public MainForm()
        {
            Text = "ThermoControl " + Program.Version;
            Font = new Font("Bahnschrift", 8.5f);
            AutoScaleMode = AutoScaleMode.None;
            using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            ClientSize = new Size(S(settings.GetInt("width", 480)), S(settings.GetInt("height", 720)));
            LoadRules();
            MinimumSize = new Size(S(420), S(500));
            RestorePosition();

            icons = Art.TrendIcons(S(16));
            tip = Theme.Tips();

            BuildUi();
            BuildTray();

            string[] args = Environment.GetCommandLineArgs();
            int tabIndex;
            for (int i = 1; i + 1 < args.Length; i++)
                if (args[i] == "--tab" && int.TryParse(args[i + 1], out tabIndex) && tabIndex >= 0 && tabIndex < tabs.Pages.Count)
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

            tabs = new CarbonTabs();
            tabs.Dock = DockStyle.Fill;
            pgReadings = tabs.AddPage("Readings");
            pgAll = tabs.AddPage("All sensors");
            pgCharts = tabs.AddPage("Charts");
            pgInfo = tabs.AddPage("Info");
            tabs.SelectedIndexChanged += delegate { RefreshSelectedTab(); };

            footer = new Label();
            footer.Dock = DockStyle.Bottom;
            footer.Height = S(20);
            footer.BackColor = Color.Transparent;
            footer.ForeColor = Theme.Engraving;
            footer.TextAlign = ContentAlignment.MiddleCenter;
            footer.Text = ("ThermoControl " + Program.Version + " - sensors by LibreHardwareMonitor").ToUpperInvariant();

            CarbonPanelHost host = new CarbonPanelHost();
            host.Dock = DockStyle.Fill;
            host.Padding = new Padding(S(6), S(6), S(6), 0);
            host.Controls.Add(tabs);

            Controls.Add(host);
            Controls.Add(footer);

            // ---- Readings
            logBox = new TextBox();
            logBox.Multiline = true;
            logBox.ReadOnly = true;
            logBox.ScrollBars = ScrollBars.Vertical;
            logBox.WordWrap = false;
            logBox.Font = Theme.Digits;
            logFrame = new ScreenFrame(logBox);

            btnMinimize = new LedButton();
            btnMinimize.Text = "Minimize";
            btnMinimize.Click += delegate { WindowState = FormWindowState.Minimized; };

            btnConfigure = new LedButton();
            btnConfigure.Text = "Configure";
            btnConfigure.Click += delegate { ShowConfig(); };

            chkAuto = new LedCheck();
            chkAuto.Text = "Automatic fan speed";
            chkAuto.Checked = settings.GetBool("auto", false);
            chkAuto.CheckedChanged += delegate
            {
                settings.Set("auto", chkAuto.Checked);
                settings.Save();
                foreach (SensorCurve c in curves.Values) c.ResetHysteresis();
                ApplyFanControl();
                SyncSpeeds();
            };
            tip.SetToolTip(chkAuto, "On: ticked fans follow the sensor curves they are assigned to (Configure).\nOff: ticked fans hold the percentage set below.");

            pnlSpeeds = new Panel();
            pnlSpeeds.AutoScroll = true;
            speedsFrame = new ScreenFrame(pnlSpeeds);

            lblCpu = new Label();
            lblCpu.Text = "CPU USAGE";
            lblCpu.TextAlign = ContentAlignment.MiddleLeft;
            lblCpu.BackColor = Color.Transparent;
            lblCpu.ForeColor = Theme.Engraving;
            lblCpuPct = new Label();
            lblCpuPct.TextAlign = ContentAlignment.MiddleRight;
            lblCpuPct.BackColor = Color.Transparent;
            lblCpuPct.Font = Theme.Digits;
            cpuBars = new CpuBars();

            lvFans = new ScreenList();
            lvTemps = new ScreenList();
            lvTemps.Images = icons;

            ContextMenuStrip tempMenu = Theme.Menu();
            ToolStripMenuItem miTray = new ToolStripMenuItem("Show in tray icon");
            miTray.Click += delegate
            {
                if (lvTemps.SelectedId == null) return;
                settings.Set("tray", lvTemps.SelectedId);
                settings.Save();
                UpdateTray();
            };
            tempMenu.Items.Add(miTray);
            lvTemps.ContextMenuStrip = tempMenu;

            voltBox = new ColumnsBox();

            pgReadings.Controls.AddRange(new Control[]
            {
                logFrame, btnMinimize, btnConfigure, chkAuto, lblCpu, cpuBars, lblCpuPct, lvFans, speedsFrame, lvTemps, voltBox
            });
            pgReadings.Resize += delegate { LayoutReadings(); };

            // ---- All sensors
            lvAll = new ScreenList();
            lvAll.Dock = DockStyle.Fill;
            lvAll.Titles = new string[] { "Sensor", "Value", "Min", "Max" };
            lvAll.ColumnWidths = new int[] { S(78), S(70), S(70) };
            pgAll.Padding = new Padding(S(10), S(20), S(10), S(20));
            pgAll.Controls.Add(lvAll);

            // ---- Charts
            CarbonPanelHost left = new CarbonPanelHost();
            left.Dock = DockStyle.Left;
            left.Width = S(156);
            left.Padding = new Padding(0, 0, S(6), 0);
            cbChartType = new LedCombo();
            cbChartType.Dock = DockStyle.Top;
            cbChartType.Height = S(24);
            cbChartType.Items.AddRange(ChartTypeNames);
            cbChartType.SelectedIndex = 0;
            cbChartType.SelectedIndexChanged += delegate { UpdateChart(); };
            clbChart = new ScreenList();
            clbChart.Dock = DockStyle.Fill;
            clbChart.Checkable = true;
            clbChart.CheckChanged += delegate(int i)
            {
                string id = clbChart.Rows[i].Id;
                if (clbChart.Rows[i].Checked) chartChecked.Add(id); else chartChecked.Remove(id);
                UpdateChart();
            };
            left.Controls.Add(clbChart);
            left.Controls.Add(cbChartType);
            chart = new ChartPanel();
            chart.Dock = DockStyle.Fill;
            chart.Font = Font;
            pgCharts.Padding = new Padding(S(10), S(20), S(10), S(20));
            pgCharts.Controls.Add(chart);
            pgCharts.Controls.Add(left);

            // ---- Info
            infoBox = new TextBox();
            infoBox.Multiline = true;
            infoBox.ReadOnly = true;
            infoBox.ScrollBars = ScrollBars.Vertical;
            ScreenFrame infoFrame = new ScreenFrame(infoBox);
            infoFrame.Dock = DockStyle.Fill;
            pgInfo.Padding = new Padding(S(10), S(20), S(10), S(20));
            pgInfo.Controls.Add(infoFrame);

            ResumeLayout(true);
            LayoutReadings();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            return tabs.CycleKey(keyData) || base.ProcessCmdKey(ref msg, keyData);
        }

        void LayoutReadings()
        {
            if (voltBox == null) return;
            Size cs = pgReadings.ClientSize;
            int mx = S(10), my = S(20), m = S(6);     // my keeps the content clear of the screws
            int rightW = S(116);
            int leftW = cs.Width - rightW - 2 * mx - m;
            if (leftW < 50) return;

            logFrame.SetBounds(mx, my, leftW, S(74));
            int y = my + S(74) + S(5);
            lblCpu.SetBounds(mx, y, S(66), S(18));
            lblCpuPct.SetBounds(mx + leftW - S(54), y, S(54), S(18));
            cpuBars.SetBounds(mx + S(66), y, leftW - S(66) - S(56), S(18));

            int rx = mx + leftW + m;
            btnMinimize.SetBounds(rx, my - S(4), rightW, S(32));
            btnConfigure.SetBounds(rx, my + S(30), rightW, S(32));
            chkAuto.SetBounds(rx + S(4), my + S(65), rightW - S(4), S(34));

            int top = y + S(18) + S(8);
            int vh = voltBox.PreferredHeightFor(voltBox.ItemCount);
            int maxVh = (cs.Height - top) / 2;
            if (vh > maxVh) vh = maxVh;
            int midH = cs.Height - top - vh - m - my;
            if (midH < S(40)) midH = S(40);
            int half = (cs.Width - 2 * mx - m) / 2;
            if (speedIds.Count == 0)
            {
                speedsFrame.Visible = false;
                lvFans.SetBounds(mx, top, half, midH);
            }
            else
            {
                int fansH = Math.Max(S(40), lvFans.Rows.Count * lvFans.RowHeight + S(8));
                int speedsH = speedIds.Count * S(22) + S(12);
                if (fansH + m + speedsH > midH)
                {
                    // not enough room: fans keep at most half, the speeds panel scrolls
                    fansH = Math.Min(fansH, Math.Max(S(40), midH - m - Math.Min(speedsH, midH / 2)));
                }
                else fansH = midH - m - speedsH;
                lvFans.SetBounds(mx, top, half, fansH);
                speedsFrame.SetBounds(mx, top + fansH + m, half, midH - fansH - m);
                speedsFrame.Visible = true;
            }
            lvTemps.SetBounds(mx + half + m, top, cs.Width - 2 * mx - m - half, midH);
            voltBox.SetBounds(mx, top + midH + m, cs.Width - 2 * mx, vh);
        }

        // ---------------------------------------------------------------- tray

        void BuildTray()
        {
            tray = new NotifyIcon();
            tray.Icon = Icon;
            tray.Text = "ThermoControl";
            ContextMenuStrip menu = Theme.Menu();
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
            if (tabs.SelectedPage == pgAll) UpdateAll();
            else if (tabs.SelectedPage == pgCharts) UpdateChart();
            else if (tabs.SelectedPage == pgInfo) BuildInfo();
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
            List<ScreenRow> temps = new List<ScreenRow>(), fans = new List<ScreenRow>();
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
                    ScreenRow row = new ScreenRow();
                    row.Id = r.Id;
                    row.Text = Label(r);
                    row.Values = new string[] { Fmt.Value(r.Type, r.Value, true) };
                    row.Image = Trend(r);
                    row.Tip = r.Hardware + " - " + r.Name;
                    temps.Add(row);
                }
                else if (type == "Fan")
                {
                    ScreenRow row = new ScreenRow();
                    row.Id = r.Id;
                    row.Text = Label(r);
                    row.Values = new string[] { Fmt.Value(r.Type, r.Value, true) };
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

            lvTemps.SetRows(temps);
            bool moreFans = fans.Count != lvFans.Rows.Count;
            lvFans.SetRows(fans);
            bool relayout = moreFans || volts.Count != voltBox.ItemCount;
            voltBox.SetItems(volts);
            if (relayout) LayoutReadings();
            cpuBars.SetValues(cores.ToArray());
            lblCpuPct.Text = total.HasValue ? total.Value.ToString("F1", CultureInfo.InvariantCulture) + "%" : "";
        }

        void UpdateAll()
        {
            List<ScreenRow> rows = new List<ScreenRow>();
            string group = null;
            foreach (Reading r in last)
            {
                if (r.Group != group)
                {
                    group = r.Group;
                    ScreenRow head = new ScreenRow();
                    head.Id = "group:" + group;
                    head.Text = group;
                    head.Header = true;
                    rows.Add(head);
                }
                ScreenRow row = new ScreenRow();
                row.Id = r.Id;
                row.Text = r.Name + "  [" + r.TypeName + "]";
                row.Tip = row.Text;
                row.Values = new string[] { Fmt.Value(r.Type, r.Value, false), Fmt.Value(r.Type, r.Min, false), Fmt.Value(r.Type, r.Max, false) };
                rows.Add(row);
            }
            lvAll.SetRows(rows);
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

            List<ScreenRow> names = new List<ScreenRow>();
            foreach (Reading r in of)
            {
                ScreenRow row = new ScreenRow();
                row.Id = r.Id;
                row.Text = Label(r);
                row.Tip = r.Hardware + " - " + r.Name;
                row.Checked = chartChecked.Contains(r.Id);
                names.Add(row);
            }
            clbChart.SetRows(names);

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
            int m = settings.GetInt("curves", -1);
            if (m < 0)
            {
                foreach (SensorCurve c in SensorCurve.FromOldRules(rules.Values)) curves[c.TempId] = c;
                return;
            }
            for (int i = 0; i < m; i++)
            {
                SensorCurve c = SensorCurve.Parse(settings.Get("curve" + i, ""));
                if (c != null) curves[c.TempId] = c;
            }
        }

        void SaveRules()
        {
            int i = 0;
            foreach (FanRule r in rules.Values) settings.Set("fan" + (i++), r.Serialize());
            settings.Set("fans", i);
            int j = 0;
            foreach (SensorCurve c in curves.Values) settings.Set("curve" + (j++), c.Serialize());
            settings.Set("curves", j);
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
            if (!chkAuto.Checked) return false;
            foreach (SensorCurve c in curves.Values) if (c.Fans.Contains(rule.Id)) return true;
            return false;
        }

        float? Temperature(string id)
        {
            Reading r;
            return lastById.TryGetValue(id, out r) ? r.Value : null;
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
                if (UsesCurve(rule)) target = SensorCurve.Demand(curves.Values, r.Id, Temperature) ?? target;
                rule.Target = (float)Math.Round(Math.Max(0f, Math.Min(100f, target)));
                monitor.SetTarget(r.Id, rule.Target);
            }
        }

        bool ConfirmTakeControl()
        {
            if (warnedFanControl) return true;
            bool other = false;
            try { other = System.Diagnostics.Process.GetProcessesByName("FanControl").Length > 0; } catch { }
            if (other && !CarbonForm.Confirm(this,
                    "FanControl is running. If it controls the same fan, the two programs will fight over it.\n\n" +
                    "Take control of this fan in ThermoControl anyway?", scale))
                return false;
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
            int w = speedsFrame.ClientSize.Width - 6 - System.Windows.Forms.SystemInformation.VerticalScrollBarWidth;
            if (w < S(120)) w = S(120);
            int y = S(3);
            foreach (Reading r in ctl)
            {
                string id = r.Id;
                LedCheck cb = new LedCheck();
                cb.Text = Label(r);
                cb.AutoEllipsis = true;
                cb.SetBounds(S(4), y, w - S(62), S(20));
                cb.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
                tip.SetToolTip(cb, r.Hardware + " - " + r.Name + "\nTick to control this fan from ThermoControl.");
                LedSpin nud = new LedSpin();
                nud.Minimum = 0; nud.Maximum = 100;
                nud.SetBounds(w - S(54), y, S(50), S(20));
                nud.Anchor = AnchorStyles.Top | AnchorStyles.Right;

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
                LedSpin nud = speedSpins[r.Id];
                FanRule rule;
                bool managed = rules.TryGetValue(r.Id, out rule) && rule.Managed;
                if (cb.Checked != managed) cb.Checked = managed;
                bool manual = managed && !UsesCurve(rule);
                if (nud.Enabled != manual) nud.Enabled = manual;
                decimal show;
                if (manual) show = (decimal)rule.Manual;
                else if (managed) show = (decimal)rule.Target;
                else show = r.Value.HasValue ? (decimal)Math.Round(Math.Max(0f, Math.Min(100f, r.Value.Value))) : 0;
                if (!(manual && nud.ContainsFocus) && nud.Value != show) nud.Value = show;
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
            using (CarbonForm f = new CarbonForm())
            {
                f.Text = "Configure";
                f.Font = Font;
                f.AutoScaleMode = AutoScaleMode.None;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = false;
                f.MinimizeBox = false;
                f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.CenterParent;
                f.ClientSize = new Size(S(776), S(502));

                Label l1 = new Label();
                l1.Text = "Update interval (seconds):";
                l1.SetBounds(S(12), S(15), S(170), S(16));
                LedSpin nud = new LedSpin();
                nud.Maximum = 60; nud.Minimum = 1;
                nud.Value = Math.Max(1, Math.Min(60, monitor.IntervalMs / 1000));
                nud.SetBounds(S(190), S(12), S(56), S(21));

                Label l2 = new Label();
                l2.Text = "Temperature in tray icon:";
                l2.SetBounds(S(12), S(45), S(170), S(16));
                LedCombo cb = new LedCombo();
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

                LedCheck cStart = new LedCheck();
                cStart.Text = "Start minimized to tray";
                cStart.Checked = settings.GetBool("startmin", false);
                cStart.SetBounds(S(12), S(92), S(300), S(18));

                LedCheck cNet = new LedCheck();
                cNet.Text = "Monitor network adapters (applies after restart)";
                cNet.Checked = settings.GetBool("network", false);
                cNet.SetBounds(S(12), S(113), S(310), S(18));

                LedButton ok = new LedButton();
                ok.Text = "OK";
                ok.DialogResult = DialogResult.OK;
                ok.SetBounds(S(560), S(458), S(100), S(36));
                LedButton cancel = new LedButton();
                cancel.Text = "Cancel";
                cancel.DialogResult = DialogResult.Cancel;
                cancel.SetBounds(S(668), S(458), S(100), S(36));
                f.AcceptButton = ok;
                f.CancelButton = cancel;

                CarbonTabs ct = new CarbonTabs();
                ct.SetBounds(S(8), S(8), S(760), S(446));
                CarbonPanel pFans = ct.AddPage("Fan control");
                CarbonPanel pOpts = ct.AddPage("Options");
                pOpts.Controls.AddRange(new Control[] { l1, nud, l2, cb, cStart, cNet });

                // ---- fan control page: sensor -> curve -> fans; edited on copies and committed on OK
                List<Reading> ctl = new List<Reading>();
                foreach (Reading r in last) if (r.Controllable) ctl.Add(r);
                List<Reading> temps = LiveTemps();

                List<string> sensorIds = new List<string>();
                List<string> sensorNames = new List<string>();
                List<float?> sensorTemps = new List<float?>();
                foreach (Reading r in temps)
                {
                    sensorIds.Add(r.Id);
                    sensorNames.Add(Label(r) + "  (" + r.Hardware + ")");
                    sensorTemps.Add(r.Value);
                }
                foreach (string id in curves.Keys)      // keep curves of sensors that are missing right now
                    if (!sensorIds.Contains(id))
                    {
                        sensorIds.Add(id);
                        sensorNames.Add("not available: " + id);
                        sensorTemps.Add(null);
                    }
                Dictionary<string, SensorCurve> edit = new Dictionary<string, SensorCurve>();
                foreach (string id in sensorIds)
                {
                    SensorCurve c;
                    if (curves.TryGetValue(id, out c)) c = c.Clone();
                    else { c = new SensorCurve(); c.TempId = id; }
                    edit[id] = c;
                }
                Func<int, string> sensorItem = delegate(int i)
                {
                    string name = i < temps.Count ? Label(temps[i]) : sensorNames[i];
                    return (edit[sensorIds[i]].Fans.Count > 0 ? "\u25CF " : "    ") + name;
                };

                Label ls = new Label();
                ls.Text = "Temperature sensor:";
                ls.SetBounds(S(8), S(8), S(210), S(16));
                ScreenList lb = new ScreenList();
                lb.SetBounds(S(8), S(26), S(210), S(270));
                Func<List<ScreenRow>> sensorRows = delegate
                {
                    List<ScreenRow> rows = new List<ScreenRow>();
                    for (int i = 0; i < sensorIds.Count; i++)
                    {
                        ScreenRow row = new ScreenRow();
                        row.Id = sensorIds[i];
                        row.Text = sensorItem(i);
                        row.Tip = sensorNames[i];
                        if (sensorTemps[i].HasValue) row.Values = new string[] { Fmt.Value(SensorType.Temperature, sensorTemps[i], true) };
                        rows.Add(row);
                    }
                    return rows;
                };
                lb.SetRows(sensorRows());

                Label lc = new Label();
                lc.AutoEllipsis = true;
                lc.SetBounds(S(226), S(8), S(340), S(16));
                CurveEditor ce = new CurveEditor();
                ce.Font = Font;
                ce.SetBounds(S(226), S(26), S(340), S(270));

                Label lfans = new Label();
                lfans.Text = "Fans using this curve:";
                lfans.SetBounds(S(574), S(8), S(154), S(16));
                ScreenList clb = new ScreenList();
                clb.Checkable = true;
                clb.SetBounds(S(574), S(26), S(154), S(270));
                Func<SensorCurve, List<ScreenRow>> fanRows = delegate(SensorCurve c)
                {
                    List<ScreenRow> rows = new List<ScreenRow>();
                    foreach (Reading r in ctl)
                    {
                        ScreenRow row = new ScreenRow();
                        row.Id = r.Id;
                        row.Text = Label(r);
                        row.Tip = r.Hardware + " - " + r.Name;
                        row.Checked = c != null && c.Fans.Contains(r.Id);
                        rows.Add(row);
                    }
                    return rows;
                };
                clb.SetRows(fanRows(null));

                Label also = new Label();
                also.AutoEllipsis = true;
                also.SetBounds(S(8), S(302), S(720), S(16));

                Label hint = new Label();
                hint.ForeColor = Theme.Engraving;
                hint.Text = "Drag a point to move it. Double-click adds a point, right-click removes one. \u25CF = sensor drives a fan.\n" +
                            "A fan can follow several sensors; the highest speed wins. Assigning a fan also takes control of it " +
                            "and turns on \"Automatic fan speed\". Speed falls after the temperature drops by 2\u00B0C.";
                hint.SetBounds(S(8), S(322), S(720), S(44));

                MethodInvoker showAlso = delegate
                {
                    string text = "";
                    int fi = clb.SelectedIndex, si = lb.SelectedIndex;
                    if (fi >= 0 && si >= 0)
                    {
                        List<string> others = new List<string>();
                        for (int i = 0; i < sensorIds.Count; i++)
                            if (i != si && edit[sensorIds[i]].Fans.Contains(ctl[fi].Id))
                                others.Add(i < temps.Count ? Label(temps[i]) : sensorNames[i]);
                        if (others.Count > 0) text = Label(ctl[fi]) + " also follows: " + string.Join(", ", others.ToArray());
                    }
                    also.Text = text;
                };
                lb.SelectedIndexChanged += delegate
                {
                    int i = lb.SelectedIndex;
                    if (i < 0) return;
                    SensorCurve c = edit[sensorIds[i]];
                    lc.Text = sensorNames[i];
                    ce.Points = c.Points;
                    ce.Marker = sensorTemps[i];
                    clb.SetRows(fanRows(c));
                    showAlso();
                };
                clb.SelectedIndexChanged += delegate { showAlso(); };
                clb.CheckChanged += delegate(int k)
                {
                    int i = lb.SelectedIndex;
                    if (i < 0) return;
                    SensorCurve c = edit[sensorIds[i]];
                    c.Fans.Remove(ctl[k].Id);
                    if (clb.Rows[k].Checked) c.Fans.Add(ctl[k].Id);
                    lb.SetRows(sensorRows());       // update the dot
                };

                if (ctl.Count == 0 || sensorIds.Count == 0)
                {
                    Label none = new Label();
                    none.Text = ctl.Count == 0 ? "No controllable fans were found." : "No temperature sensors were found.";
                    none.SetBounds(S(8), S(8), S(440), S(20));
                    pFans.Controls.Add(none);
                }
                else
                {
                    pFans.Controls.AddRange(new Control[] { ls, lb, lc, ce, lfans, clb, also, hint });
                    int start = 0;
                    for (int i = sensorIds.Count - 1; i >= 0; i--) if (edit[sensorIds[i]].Fans.Count > 0) start = i;
                    lb.SelectedIndex = start;
                }

                // labels sit on the carbon; shift the content clear of the screws
                foreach (CarbonPanel page in ct.Pages)
                    foreach (Control c in page.Controls)
                    {
                        c.Location = new Point(c.Left + S(6), c.Top + S(14));
                        if (c is Label) c.BackColor = Color.Transparent;
                    }
                f.Controls.AddRange(new Control[] { ct, ok, cancel });

                if (f.ShowDialog(this) != DialogResult.OK) return;

                nud.Commit();
                CommitCurves(edit, ctl);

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

        /// <summary>Takes over newly assigned fans and releases fans that no curve uses any more.</summary>
        void CommitCurves(Dictionary<string, SensorCurve> edit, List<Reading> ctl)
        {
            List<Reading> added = new List<Reading>(), removed = new List<Reading>();
            foreach (Reading r in ctl)
            {
                bool before = false, after = false, gained = false;
                foreach (SensorCurve c in curves.Values) before |= c.Fans.Contains(r.Id);
                foreach (SensorCurve c in edit.Values)
                {
                    if (!c.Fans.Contains(r.Id)) continue;
                    after = true;
                    SensorCurve old;
                    gained |= !curves.TryGetValue(c.TempId, out old) || !old.Fans.Contains(r.Id);
                }
                if (gained) added.Add(r);
                else if (before && !after) removed.Add(r);
            }

            curves.Clear();
            foreach (SensorCurve c in edit.Values) if (c.InUse) curves[c.TempId] = c;

            foreach (Reading r in removed) GetRule(r.Id).Managed = false;
            bool took = false;
            foreach (Reading r in added)
            {
                FanRule rule = GetRule(r.Id);
                if (!rule.Managed)
                {
                    if (!ConfirmTakeControl()) break;
                    Reading now;
                    if (lastById.TryGetValue(r.Id, out now) && now.Value.HasValue)
                        rule.Manual = (float)Math.Round(now.Value.Value);
                    rule.Managed = true;
                }
                took = true;
            }
            SaveRules();
            if (took) chkAuto.Checked = true;
            ApplyFanControl();
            SyncSpeeds();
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
