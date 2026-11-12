using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ThermoControl
{
    /// <summary>key=value settings in %AppData%\ThermoControl\settings.ini</summary>
    public sealed class Settings
    {
        readonly Dictionary<string, string> map = new Dictionary<string, string>();

        static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "ThermoControl", "settings.ini");
            }
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (File.Exists(FilePath))
                    foreach (string line in File.ReadAllLines(FilePath))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) s.map[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                List<string> lines = new List<string>();
                foreach (KeyValuePair<string, string> kv in map) lines.Add(kv.Key + "=" + kv.Value);
                File.WriteAllLines(FilePath, lines.ToArray());
            }
            catch { }
        }

        public string Get(string key, string def)
        {
            string v;
            return map.TryGetValue(key, out v) ? v : def;
        }

        public int GetInt(string key, int def)
        {
            int v;
            return int.TryParse(Get(key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        public bool GetBool(string key, bool def) { return Get(key, def ? "1" : "0") == "1"; }

        public void Set(string key, string value) { map[key] = value; }
        public void Set(string key, int value) { map[key] = value.ToString(CultureInfo.InvariantCulture); }
        public void Set(string key, bool value) { map[key] = value ? "1" : "0"; }
    }

    static class Program
    {
        public const string Version = "1.1";
        public const string ShowEventName = "ThermoControl.Show";
        public const string QuitEventName = "ThermoControl.Quit";

        static void Signal(string name)
        {
            try
            {
                using (EventWaitHandle e = EventWaitHandle.OpenExisting(name)) e.Set();
            }
            catch { }
        }

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--dump")
            {
                Dump(args[1]);
                return;
            }

            bool created;
            using (Mutex m = new Mutex(true, "ThermoControl.SingleInstance", out created))
            {
                if (!created)
                {
                    // already running: "--restart" replaces that copy, otherwise just bring its window up
                    if (Array.IndexOf(args, "--restart") < 0) { Signal(ShowEventName); return; }
                    Signal(QuitEventName);
                    try { if (!m.WaitOne(15000)) return; }
                    catch (AbandonedMutexException) { }
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }

        /// <summary>Writes every sensor to a text file and exits (for diagnostics).</summary>
        static void Dump(string path)
        {
            StringBuilder sb = new StringBuilder();
            ManualResetEvent done = new ManualResetEvent(false);
            int n = 0;
            HardwareMonitor mon = new HardwareMonitor();
            mon.IncludeNetwork = true;
            mon.Log += delegate(string s) { lock (sb) sb.AppendLine("# " + s); };
            mon.Updated += delegate(List<Reading> list)
            {
                if (++n != 3) return;
                lock (sb)
                {
                    string group = null;
                    foreach (Reading r in list)
                    {
                        if (r.Group != group) { group = r.Group; sb.AppendLine("[" + group + "]"); }
                        sb.AppendLine(string.Format("  {0,-12} {1,-34} {2}{3}", r.TypeName, r.Name,
                            Fmt.Value(r.Type, r.Value, false), r.Controllable ? "   [controllable]" : ""));
                    }
                }
                done.Set();
            };
            mon.Start();
            done.WaitOne(90000);
            mon.Dispose();
            lock (sb) File.WriteAllText(path, sb.ToString());
        }
    }
}
