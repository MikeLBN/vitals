// Vitals - Windows API calls (memory, uptime, battery, performance counters through PDH, dark title bar).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Vitals
{
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

        public static bool Memory(out MEMORYSTATUSEX m)
        {
            m = new MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            try { return GlobalMemoryStatusEx(ref m); } catch { return false; }
        }

        [DllImport("kernel32.dll")]
        public static extern ulong GetTickCount64();

        [StructLayout(LayoutKind.Sequential)]
        public struct PERFORMANCE_INFORMATION
        {
            public uint cb;
            public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
            public uint HandleCount, ProcessCount, ThreadCount;
        }

        [DllImport("psapi.dll", SetLastError = true)]
        static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION pi, uint size);

        public static bool Performance(out PERFORMANCE_INFORMATION pi)
        {
            try { return GetPerformanceInfo(out pi, (uint)Marshal.SizeOf(typeof(PERFORMANCE_INFORMATION))); }
            catch { pi = new PERFORMANCE_INFORMATION(); return false; }
        }

        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr guid);
        [DllImport("powrprof.dll")] static extern uint PowerReadFriendlyName(IntPtr root, IntPtr scheme, IntPtr sub, IntPtr setting, IntPtr buffer, ref uint size);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

        /// <summary>The active power plan's name ("Balanced"), or null.</summary>
        public static string PowerPlan()
        {
            IntPtr g = IntPtr.Zero;
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out g) != 0) return null;
                uint size = 0;
                PowerReadFriendlyName(IntPtr.Zero, g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size);
                if (size == 0) return null;
                IntPtr b = Marshal.AllocHGlobal((int)size);
                try { return PowerReadFriendlyName(IntPtr.Zero, g, IntPtr.Zero, IntPtr.Zero, b, ref size) == 0 ? Marshal.PtrToStringUni(b) : null; }
                finally { Marshal.FreeHGlobal(b); }
            }
            catch { return null; }
            finally { if (g != IntPtr.Zero) LocalFree(g); }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
            public int BatteryLifeTime, BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll")]
        public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        /// <summary>Dark title bar (Windows 10 1809+ / 11), and on Windows 11 the title bar color.</summary>
        public static void DarkTitleBar(IntPtr hwnd, int captionColorBgr) { DarkTitleBar(hwnd, true, captionColorBgr); }

        public static void DarkTitleBar(IntPtr hwnd, bool dark, int captionColorBgr)
        {
            try
            {
                int on = dark ? 1 : 0;
                if (DwmSetWindowAttribute(hwnd, 20, ref on, 4) != 0) DwmSetWindowAttribute(hwnd, 19, ref on, 4);
                int c = captionColorBgr;
                DwmSetWindowAttribute(hwnd, 35, ref c, 4);   // DWMWA_CAPTION_COLOR (Windows 11 only, ignored elsewhere)
            }
            catch { }
        }

        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessageW(string name);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
        /// <summary>Keeps the display (and the PC) awake, or lets them sleep again.</summary>
        public static void KeepAwake(bool on)
        {
            const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x1, ES_DISPLAY_REQUIRED = 0x2;
            try { SetThreadExecutionState(on ? ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED : ES_CONTINUOUS); } catch { }
        }
        public static int RegisterWindowMessage(string name) { try { return RegisterWindowMessageW(name); } catch { return 0; } }
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);

        // ---- PDH (performance counters by their English names, so they work on any Windows language) ----

        [StructLayout(LayoutKind.Explicit)]
        struct PDH_FMT_COUNTERVALUE
        {
            [FieldOffset(0)] public uint CStatus;
            [FieldOffset(8)] public double doubleValue;
        }

        const uint PDH_FMT_DOUBLE = 0x00000200, PDH_FMT_NOCAP100 = 0x00008000;
        const uint PDH_MORE_DATA = 0x800007D2;

        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")]
        static extern uint PdhOpenQuery(string dataSource, IntPtr userData, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
        static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
        [DllImport("pdh.dll")]
        static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")]
        static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out PDH_FMT_COUNTERVALUE value);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW")]
        static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);
        [DllImport("pdh.dll")]
        static extern uint PdhCloseQuery(IntPtr query);

        /// <summary>One PDH query holding many counters, collected together.</summary>
        public sealed class PdhQuery : IDisposable
        {
            IntPtr q;
            IntPtr buf = IntPtr.Zero;
            uint bufSize;

            public PdhQuery()
            {
                if (PdhOpenQuery(null, IntPtr.Zero, out q) != 0) q = IntPtr.Zero;
            }

            public bool Ok { get { return q != IntPtr.Zero; } }

            /// <summary>Adds a counter such as \Processor Information(_Total)\% Processor Utility. Zero = not available.</summary>
            public IntPtr Add(string path)
            {
                if (q == IntPtr.Zero) return IntPtr.Zero;
                IntPtr c;
                return PdhAddEnglishCounter(q, path, IntPtr.Zero, out c) == 0 ? c : IntPtr.Zero;
            }

            public bool Collect() { return q != IntPtr.Zero && PdhCollectQueryData(q) == 0; }

            /// <summary>The counter's value, or NaN.</summary>
            public double Value(IntPtr counter)
            {
                if (counter == IntPtr.Zero) return double.NaN;
                PDH_FMT_COUNTERVALUE v;
                if (PdhGetFormattedCounterValue(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, IntPtr.Zero, out v) != 0) return double.NaN;
                return v.CStatus <= 1 ? v.doubleValue : double.NaN;
            }

            /// <summary>All instances of a wildcard counter (instance name, value).</summary>
            public void Values(IntPtr counter, List<KeyValuePair<string, double>> into)
            {
                into.Clear();
                if (counter == IntPtr.Zero) return;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    uint size = bufSize, count;
                    uint r = PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out count, buf);
                    if (r == PDH_MORE_DATA || (r == 0 && buf == IntPtr.Zero && size > 0))
                    {
                        if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                        bufSize = size + 4096;
                        buf = Marshal.AllocHGlobal((int)bufSize);
                        continue;
                    }
                    if (r != 0) return;
                    const int item = 24;     // LPWSTR name + 8-aligned PDH_FMT_COUNTERVALUE (both 32 and 64 bit)
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr p = new IntPtr(buf.ToInt64() + i * item);
                        IntPtr name = Marshal.ReadIntPtr(p);
                        uint status = (uint)Marshal.ReadInt32(p, 8);
                        double d = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p, 16));
                        if (status <= 1) into.Add(new KeyValuePair<string, double>(Marshal.PtrToStringUni(name), d));
                    }
                    return;
                }
            }

            public void Dispose()
            {
                if (q != IntPtr.Zero) { PdhCloseQuery(q); q = IntPtr.Zero; }
                if (buf != IntPtr.Zero) { Marshal.FreeHGlobal(buf); buf = IntPtr.Zero; }
            }
        }
    }
}
