using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;

namespace ThermoControl
{
    /// <summary>One sensor value at one moment.</summary>
    public sealed class Reading
    {
        public string Id;
        public string Prefix;       // CPU, GPU, MB, HD0 ...
        public string Hardware;     // full hardware name
        public string Group;        // "MB - Nuvoton NCT6687D"
        public string HwType;       // HardwareType as text
        public string Name;
        public SensorType Type;
        public int Index;
        public float? Value;
        public float? Min;
        public float? Max;
        public bool Controllable;   // a fan control that software can set

        public string TypeName { get { return Type.ToString(); } }
    }

    /// <summary>Fixed-size history of a sensor.</summary>
    public sealed class Ring
    {
        public const int Capacity = 900;
        readonly float[] buf = new float[Capacity];
        int start, count;

        public int Count { get { return count; } }

        public void Add(float v)
        {
            if (count < Capacity) { buf[(start + count) % Capacity] = v; count++; }
            else { buf[start] = v; start = (start + 1) % Capacity; }
        }

        public float this[int i] { get { return buf[(start + i) % Capacity]; } }
    }

    /// <summary>Polls LibreHardwareMonitor on a background thread.</summary>
    public sealed class HardwareMonitor : IDisposable
    {
        Computer computer;
        Thread thread;
        volatile bool stop;
        readonly AutoResetEvent wake = new AutoResetEvent(false);

        public volatile int IntervalMs = 1000;
        public bool IncludeNetwork;

        public event Action<string> Log;
        public event Action<List<Reading>> Updated;

        // fan control: the UI sets wanted values, the monitor thread writes them to the hardware
        readonly Dictionary<string, ISensor> controls = new Dictionary<string, ISensor>();
        readonly Dictionary<string, float?> targets = new Dictionary<string, float?>();
        readonly Dictionary<string, float> applied = new Dictionary<string, float>();
        int loops;
        // AMD cards whose fan the library cannot set; keyed by the library's control id
        readonly Dictionary<string, AmdFan> amdFans = new Dictionary<string, AmdFan>();

        /// <summary>percent = wanted fan duty, or null to hand the fan back to BIOS/driver control.</summary>
        public void SetTarget(string id, float? percent)
        {
            lock (targets) targets[id] = percent;
        }

        void ApplyTargets()
        {
            Dictionary<string, float?> copy;
            lock (targets) copy = new Dictionary<string, float?>(targets);
            bool reassert = (++loops % 30) == 0;
            foreach (KeyValuePair<string, float?> kv in copy)
            {
                ISensor s;
                if (!controls.TryGetValue(kv.Key, out s) || s.Control == null) continue;
                try
                {
                    AmdFan amd;
                    amdFans.TryGetValue(kv.Key, out amd);
                    if (!kv.Value.HasValue)
                    {
                        // amd.Taken without an entry in applied: left over from a run that was killed
                        if (applied.ContainsKey(kv.Key) || (amd != null && amd.Taken))
                        {
                            if (amd != null) amd.Restore(); else s.Control.SetDefault();
                            applied.Remove(kv.Key);
                        }
                        continue;
                    }
                    float v = Math.Max(s.Control.MinSoftwareValue, Math.Min(s.Control.MaxSoftwareValue, kv.Value.Value));
                    float a;
                    if (reassert || !applied.TryGetValue(kv.Key, out a) || Math.Abs(a - v) >= 0.5f)
                    {
                        if (amd != null) amd.Set(v); else s.Control.SetSoftware(v);
                        applied[kv.Key] = v;
                    }
                }
                catch (Exception ex)
                {
                    Say("Fan control error (" + s.Name + "): " + ex.Message);
                }
            }
        }

        void RestoreDefaults()
        {
            foreach (AmdFan amd in amdFans.Values)
            {
                try { amd.Restore(); } catch { }
                amd.Dispose();
            }
            foreach (string id in new List<string>(applied.Keys))
            {
                ISensor s;
                if (amdFans.ContainsKey(id)) continue;
                if (!controls.TryGetValue(id, out s) || s.Control == null) continue;
                try { s.Control.SetDefault(); } catch { }
            }
            applied.Clear();
        }

        public static bool PawnIoInstalled()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO"))
                    return k != null;
            }
            catch { return false; }
        }

        public void Start()
        {
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "HardwareMonitor";
            thread.Start();
        }

        void Say(string s)
        {
            Action<string> h = Log;
            if (h != null) h(s);
        }

        void Run()
        {
            try
            {
                if (!PawnIoInstalled())
                    Say("PawnIO driver not found: motherboard and CPU sensors will be missing");

                computer = new Computer();
                computer.IsCpuEnabled = true;
                computer.IsGpuEnabled = true;
                computer.IsMotherboardEnabled = true;
                computer.IsMemoryEnabled = true;
                computer.IsStorageEnabled = true;
                computer.IsControllerEnabled = true;
                computer.IsPsuEnabled = true;
                computer.IsBatteryEnabled = true;
                computer.IsNetworkEnabled = IncludeNetwork;
                computer.Open();

                foreach (IHardware h in computer.Hardware) Announce(h, false);
                Say("End of detection");
            }
            catch (Exception ex)
            {
                Say("Detection error: " + ex.Message);
            }

            while (!stop)
            {
                try
                {
                    ApplyTargets();
                    List<Reading> list = Collect();
                    Action<List<Reading>> h = Updated;
                    if (h != null) h(list);
                }
                catch (Exception ex)
                {
                    Say("Update error: " + ex.Message);
                }
                wake.WaitOne(IntervalMs);
            }

            RestoreDefaults();   // never leave fans stuck at a software value after exit
            try { if (computer != null) computer.Close(); } catch { }
        }

        void Announce(IHardware h, bool sub)
        {
            string type = h.HardwareType.ToString();
            if (type != "Network")
                Say("Found " + h.Name + (sub ? " on " + h.Parent.Name : " (" + type + ")"));
            foreach (IHardware s in h.SubHardware) Announce(s, true);
        }

        List<Reading> Collect()
        {
            List<Reading> list = new List<Reading>();
            if (computer == null) return list;

            int gpus = 0;
            foreach (IHardware h in computer.Hardware)
                if (h.HardwareType.ToString().StartsWith("Gpu")) gpus++;

            int hd = 0, gpu = 0, net = 0, other = 0;
            foreach (IHardware h in computer.Hardware)
            {
                string t = h.HardwareType.ToString();
                string prefix;
                if (t == "Cpu") prefix = "CPU";
                else if (t.StartsWith("Gpu")) { prefix = gpus > 1 ? "GPU" + gpu : "GPU"; gpu++; }
                else if (t == "Storage") { prefix = "HD" + hd; hd++; }
                else if (t == "Motherboard" || t == "SuperIO" || t == "EmbeddedController") prefix = "MB";
                else if (t == "Memory") prefix = "RAM";
                else if (t == "Network") { prefix = "NET" + net; net++; }
                else if (t == "Psu") prefix = "PSU";
                else if (t == "Battery") prefix = "BAT";
                else if (t == "Cooler") prefix = "AIO";
                else { prefix = "DEV" + other; other++; }
                Walk(h, prefix, list);
            }
            return list;
        }

        static int TypeOrder(SensorType t)
        {
            switch (t.ToString())
            {
                case "Temperature": return 0;
                case "Fan": return 1;
                case "Control": return 2;
                case "Voltage": return 3;
                case "Current": return 4;
                case "Power": return 5;
                case "Clock": return 6;
                case "Load": return 7;
                case "Level": return 8;
                case "Factor": return 9;
                case "Data": return 10;
                case "SmallData": return 11;
                case "Throughput": return 12;
                default: return 20;
            }
        }

        void Walk(IHardware h, string prefix, List<Reading> list)
        {
            try { h.Update(); } catch { }

            List<Reading> mine = new List<Reading>();
            string hwType = h.HardwareType.ToString();
            string group = prefix + " - " + h.Name;
            foreach (ISensor s in h.Sensors)
            {
                Reading r = new Reading();
                r.Id = s.Identifier.ToString();
                r.Prefix = prefix;
                r.Hardware = h.Name;
                r.Group = group;
                r.HwType = hwType;
                r.Name = s.Name;
                r.Type = s.SensorType;
                r.Index = s.Index;
                r.Value = s.Value;
                r.Min = s.Min;
                r.Max = s.Max;
                if (r.TypeName == "Control")
                {
                    try { r.Controllable = s.Control != null; } catch { }
                    if (r.Controllable)
                    {
                        if (hwType == "GpuAmd" && !controls.ContainsKey(r.Id)) OpenAmdFan(r.Id, h.Name);
                        controls[r.Id] = s;
                    }
                }
                mine.Add(r);
            }
            mine.Sort(delegate(Reading a, Reading b)
            {
                int c = TypeOrder(a.Type).CompareTo(TypeOrder(b.Type));
                if (c != 0) return c;
                c = a.Type.CompareTo(b.Type);
                if (c != 0) return c;
                c = a.Index.CompareTo(b.Index);
                if (c != 0) return c;
                return string.CompareOrdinal(a.Id, b.Id);
            });
            list.AddRange(mine);

            foreach (IHardware sub in h.SubHardware) Walk(sub, prefix, list);
        }

        void OpenAmdFan(string id, string gpuName)
        {
            try
            {
                AmdFan amd = AmdFan.Open(gpuName);
                if (amd == null) return;
                amdFans[id] = amd;
                Say("GPU fan via AMD ADLX (" + amd.SpeedRange.Min + "-" + amd.SpeedRange.Max + " %)");
            }
            catch (Exception ex)
            {
                Say("AMD ADLX not used: " + ex.Message);
            }
        }

        public void Dispose()
        {
            stop = true;
            wake.Set();
            if (thread != null) thread.Join(4000);
        }
    }

    /// <summary>Text formatting of sensor values.</summary>
    public static class Fmt
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static string F(string format, float v) { return string.Format(Inv, format, v); }

        /// <summary>compact = SpeedFan style ("41C", "1.34V"), otherwise with full units.</summary>
        public static string Value(SensorType type, float? value, bool compact)
        {
            if (!value.HasValue) return "-";
            float v = value.Value;
            switch (type.ToString())
            {
                case "Temperature": return compact ? F("{0:F0}C", v) : F("{0:F1} °C", v);
                case "Voltage": return compact ? F("{0:F2}V", v) : F("{0:F3} V", v);
                case "Fan": return F("{0:F0} RPM", v);
                case "Load":
                case "Control":
                case "Level":
                case "Humidity": return F("{0:F1} %", v);
                case "Clock": return F("{0:F0} MHz", v);
                case "Power": return F("{0:F1} W", v);
                case "Current": return F("{0:F2} A", v);
                case "Data": return F("{0:F1} GB", v);
                case "SmallData": return F("{0:F0} MB", v);
                case "Frequency": return F("{0:F0} Hz", v);
                case "Flow": return F("{0:F1} L/h", v);
                case "Energy": return F("{0:F0} mWh", v);
                case "Noise": return F("{0:F0} dBA", v);
                case "Conductivity": return F("{0:F1} µS/cm", v);
                case "TimeSpan": return TimeSpan.FromSeconds(v).ToString();
                case "Throughput":
                    if (v >= 1048576f) return F("{0:F1} MB/s", v / 1048576f);
                    return F("{0:F1} KB/s", v / 1024f);
                default: return F("{0:F2}", v);
            }
        }

        public static string Unit(string typeName)
        {
            switch (typeName)
            {
                case "Temperature": return "°C";
                case "Voltage": return "V";
                case "Fan": return "RPM";
                case "Load":
                case "Control": return "%";
                case "Clock": return "MHz";
                case "Power": return "W";
                default: return "";
            }
        }
    }
}
