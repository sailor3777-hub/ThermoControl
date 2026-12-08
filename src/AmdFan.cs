using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ThermoControl
{
    /// <summary>
    /// Fan of a current AMD graphics card, driven through AMD ADLX (amdadlx64.dll, part of the driver).
    /// LibreHardwareMonitor only uses the old Overdrive5 call, which cards like the RX 6000 series reject.
    /// ADLX has no "set speed" call: a fixed speed is a fan curve with the same value in every point.
    /// The last point stays at 100 % so that a hot card still gets full cooling.
    /// The curve stays in the driver, so the original one is saved to a file until it is written back.
    /// </summary>
    public sealed class AmdFan : IDisposable
    {
        // vtable slots, in the order of the C declarations of the ADLX SDK
        const int Release = 1, QueryInterface = 2;
        const int SystemGetGpus = 1, SystemGetTuningServices = 8;
        const int ListSize = 3, ListAt = 11;
        const int GpuName = 7;
        const int TuningIsSupportedFan = 10, TuningGetFan = 16;
        const int FanGetRanges = 3, FanGetStates = 4, FanIsValidStates = 6, FanSetStates = 7,
                  FanIsSupportedZeroRpm = 8, FanGetZeroRpm = 9, FanSetZeroRpm = 10;
        const int StateGetSpeed = 3, StateSetSpeed = 4, StateGetTemp = 5;
        const ulong SdkVersion = (2UL << 48) | 125UL;

        [StructLayout(LayoutKind.Sequential)]
        public struct Range { public int Min, Max, Step; }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryEx(string name, IntPtr file, uint flags);
        [DllImport("kernel32", CharSet = CharSet.Ansi)]
        static extern IntPtr GetProcAddress(IntPtr module, string name);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int InitFn(ulong version, out IntPtr system);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int TerminateFn();
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ReleaseFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)] delegate int QueryFn(IntPtr self, string id, out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OutPtrFn(IntPtr self, out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint SizeFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int AtFn(IntPtr self, uint index, out IntPtr item);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GpuBoolFn(IntPtr self, IntPtr gpu, out byte result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GpuPtrFn(IntPtr self, IntPtr gpu, out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int RangesFn(IntPtr self, out Range speed, out Range temp);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ValidFn(IntPtr self, IntPtr list, out int errorIndex);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int InPtrFn(IntPtr self, IntPtr arg);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OutBoolFn(IntPtr self, out byte result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int InBoolFn(IntPtr self, byte value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OutIntFn(IntPtr self, out int result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int InIntFn(IntPtr self, int value);

        TerminateFn terminate;
        IntPtr fan;
        Range speedRange, tempRange;
        bool zeroRpmSupported;
        int[] originalSpeeds;       // null while the driver's own curve is in place
        bool originalZeroRpm;
        readonly string backup;

        public Range SpeedRange { get { return speedRange; } }

        /// <summary>True while a curve written by ThermoControl may be in the driver.</summary>
        public bool Taken { get { return originalSpeeds != null; } }

        AmdFan()
        {
            backup = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                  @"ThermoControl\gpu-fan-backup.txt");
        }

        static T Method<T>(IntPtr obj, int slot) where T : class
        {
            IntPtr table = Marshal.ReadIntPtr(obj);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, slot * IntPtr.Size), typeof(T));
        }

        static void Free(IntPtr obj)
        {
            if (obj != IntPtr.Zero) Method<ReleaseFn>(obj, Release)(obj);
        }

        static void Check(int result, string call)
        {
            if (result != 0) throw new InvalidOperationException("ADLX " + call + " failed with code " + result);
        }

        /// <summary>Returns null if the driver offers no manual fan tuning for this card.</summary>
        public static AmdFan Open(string gpuName)
        {
            IntPtr dll = LoadLibraryEx("amdadlx64.dll", IntPtr.Zero, 0x800 /* System32 only */);
            if (dll == IntPtr.Zero) return null;
            IntPtr init = GetProcAddress(dll, "ADLXInitialize"), term = GetProcAddress(dll, "ADLXTerminate");
            if (init == IntPtr.Zero || term == IntPtr.Zero) return null;

            AmdFan a = new AmdFan();
            IntPtr system;
            Check(((InitFn)Marshal.GetDelegateForFunctionPointer(init, typeof(InitFn)))(SdkVersion, out system), "Initialize");
            a.terminate = (TerminateFn)Marshal.GetDelegateForFunctionPointer(term, typeof(TerminateFn));

            IntPtr gpus = IntPtr.Zero, tuning = IntPtr.Zero;
            try
            {
                Check(Method<OutPtrFn>(system, SystemGetGpus)(system, out gpus), "GetGPUs");
                Check(Method<OutPtrFn>(system, SystemGetTuningServices)(system, out tuning), "GetGPUTuningServices");
                uint count = Method<SizeFn>(gpus, ListSize)(gpus);
                for (uint i = 0; i < count && a.fan == IntPtr.Zero; i++)
                {
                    IntPtr gpu;
                    Check(Method<AtFn>(gpus, ListAt)(gpus, i, out gpu), "At");
                    try
                    {
                        IntPtr name;
                        Check(Method<OutPtrFn>(gpu, GpuName)(gpu, out name), "Name");
                        if (!string.Equals(Marshal.PtrToStringAnsi(name), gpuName, StringComparison.OrdinalIgnoreCase)) continue;
                        byte supported;
                        Check(Method<GpuBoolFn>(tuning, TuningIsSupportedFan)(tuning, gpu, out supported), "IsSupportedManualFanTuning");
                        if (supported == 0) continue;
                        IntPtr generic;
                        Check(Method<GpuPtrFn>(tuning, TuningGetFan)(tuning, gpu, out generic), "GetManualFanTuning");
                        try { Check(Method<QueryFn>(generic, QueryInterface)(generic, "IADLXManualFanTuning", out a.fan), "QueryInterface"); }
                        finally { Free(generic); }
                    }
                    finally { Free(gpu); }
                }
            }
            finally
            {
                Free(tuning);
                Free(gpus);
            }

            if (a.fan == IntPtr.Zero) { a.Dispose(); return null; }
            Check(Method<RangesFn>(a.fan, FanGetRanges)(a.fan, out a.speedRange, out a.tempRange), "GetFanTuningRanges");
            byte zero;
            Check(Method<OutBoolFn>(a.fan, FanIsSupportedZeroRpm)(a.fan, out zero), "IsSupportedZeroRPM");
            a.zeroRpmSupported = zero != 0;
            a.LoadBackup();
            return a;
        }

        /// <summary>0 = let the card stop the fan while it is cool (Zero RPM), if it can.</summary>
        public void Set(float percent)
        {
            if (originalSpeeds == null) SaveBackup();
            int v = Math.Max(speedRange.Min, Math.Min(speedRange.Max, (int)Math.Round(percent)));
            int[] speeds = new int[originalSpeeds.Length];
            for (int i = 0; i < speeds.Length; i++) speeds[i] = i == speeds.Length - 1 ? speedRange.Max : v;
            WriteZeroRpm(percent < 0.5f);
            WriteSpeeds(speeds);
        }

        /// <summary>Writes back the curve that was there before the first Set.</summary>
        public void Restore()
        {
            if (originalSpeeds == null) return;
            WriteSpeeds(originalSpeeds);
            WriteZeroRpm(originalZeroRpm);
            originalSpeeds = null;
            File.Delete(backup);
        }

        public bool ZeroRpm
        {
            get
            {
                if (!zeroRpmSupported) return false;
                byte on;
                Check(Method<OutBoolFn>(fan, FanGetZeroRpm)(fan, out on), "GetZeroRPMState");
                return on != 0;
            }
        }

        void WriteZeroRpm(bool on)
        {
            if (zeroRpmSupported && ZeroRpm != on)
                Check(Method<InBoolFn>(fan, FanSetZeroRpm)(fan, (byte)(on ? 1 : 0)), "SetZeroRPMState");
        }

        /// <summary>The curve in the driver as "temperature:percent;...".</summary>
        public string DescribeCurve()
        {
            StringBuilder sb = new StringBuilder();
            ForEachState(delegate(int i, IntPtr state)
            {
                int speed, temp;
                Check(Method<OutIntFn>(state, StateGetTemp)(state, out temp), "GetTemperature");
                Check(Method<OutIntFn>(state, StateGetSpeed)(state, out speed), "GetFanSpeed");
                if (i > 0) sb.Append(';');
                sb.Append(temp).Append(':').Append(speed);
            });
            return sb.ToString();
        }

        int[] ReadSpeeds()
        {
            System.Collections.Generic.List<int> speeds = new System.Collections.Generic.List<int>();
            ForEachState(delegate(int i, IntPtr state)
            {
                int speed;
                Check(Method<OutIntFn>(state, StateGetSpeed)(state, out speed), "GetFanSpeed");
                speeds.Add(speed);
            });
            return speeds.ToArray();
        }

        void ForEachState(Action<int, IntPtr> action)
        {
            IntPtr list;
            Check(Method<OutPtrFn>(fan, FanGetStates)(fan, out list), "GetFanTuningStates");
            try { Walk(list, action); }
            finally { Free(list); }
        }

        static void Walk(IntPtr list, Action<int, IntPtr> action)
        {
            uint count = Method<SizeFn>(list, ListSize)(list);
            for (uint i = 0; i < count; i++)
            {
                IntPtr state;
                Check(Method<AtFn>(list, ListAt)(list, i, out state), "At");
                try { action((int)i, state); }
                finally { Free(state); }
            }
        }

        void WriteSpeeds(int[] speeds)
        {
            IntPtr list;
            Check(Method<OutPtrFn>(fan, FanGetStates)(fan, out list), "GetFanTuningStates");
            try
            {
                Walk(list, delegate(int i, IntPtr state)
                {
                    if (i < speeds.Length) Check(Method<InIntFn>(state, StateSetSpeed)(state, speeds[i]), "SetFanSpeed");
                });
                int bad;
                Check(Method<ValidFn>(fan, FanIsValidStates)(fan, list, out bad), "IsValidFanTuningStates");
                Check(Method<InPtrFn>(fan, FanSetStates)(fan, list), "SetFanTuningStates");
            }
            finally { Free(list); }
        }

        void SaveBackup()
        {
            int[] speeds = ReadSpeeds();
            bool zero = ZeroRpm;
            string[] text = Array.ConvertAll(speeds, delegate(int s) { return s.ToString(CultureInfo.InvariantCulture); });
            Directory.CreateDirectory(Path.GetDirectoryName(backup));
            File.WriteAllText(backup, (zero ? "1" : "0") + "|" + string.Join(";", text));
            originalZeroRpm = zero;
            originalSpeeds = speeds;
        }

        /// <summary>A file left behind means the last run was killed before it could restore.</summary>
        void LoadBackup()
        {
            try
            {
                if (!File.Exists(backup)) return;
                string[] p = File.ReadAllText(backup).Split('|');
                originalSpeeds = Array.ConvertAll(p[1].Split(';'), delegate(string s) { return int.Parse(s, CultureInfo.InvariantCulture); });
                originalZeroRpm = p[0] == "1";
            }
            catch { originalSpeeds = null; }
        }

        public void Dispose()
        {
            Free(fan);
            fan = IntPtr.Zero;
            if (terminate != null) terminate();
            terminate = null;
        }
    }
}
