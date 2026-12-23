// Vitals - the process list: one NtQuerySystemInformation call per refresh gives every process's CPU time, memory and
// I/O counters without opening any process. Actions (end task, end tree, priority, open location) open one process on demand.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Vitals
{
    sealed class Proc
    {
        public int Pid, ParentPid, Threads, Handles, BasePriority, Session;
        public string Name;
        public long CreateTime, CpuTime, ReadBytes, WriteBytes;
        public long PrivateWs, WorkingSet;
        public float Cpu;          // % of the whole machine
        public float Io;           // bytes per second, read + write
        public bool Seen;
        public bool HasWindow;     // owns a visible window on the taskbar: an app, as Task Manager calls it
        public string WindowTitle;
    }

    sealed class ProcSampler : IDisposable
    {
        [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
        const int SystemProcessInformation = 5;
        const int STATUS_INFO_LENGTH_MISMATCH = unchecked((int)0xC0000004);

        IntPtr buf = IntPtr.Zero;
        int bufLen;
        readonly Dictionary<int, Proc> procs = new Dictionary<int, Proc>();
        long lastTicks;
        public readonly List<Proc> List = new List<Proc>();
        public float TotalCpu;

        /// <summary>Reads all processes; CPU and I/O rates are since the previous call.</summary>
        public void Sample()
        {
            if (buf == IntPtr.Zero) { bufLen = 1 << 19; buf = Marshal.AllocHGlobal(bufLen); }
            int ret, st;
            for (int i = 0; ; i++)
            {
                st = NtQuerySystemInformation(SystemProcessInformation, buf, bufLen, out ret);
                if (st != STATUS_INFO_LENGTH_MISMATCH || i > 5) break;
                Marshal.FreeHGlobal(buf);
                bufLen = Math.Max(bufLen * 2, ret + 65536);
                buf = Marshal.AllocHGlobal(bufLen);
            }
            if (st != 0) return;
            long now = Stopwatch.GetTimestamp();
            double elapsed100ns = lastTicks == 0 ? 0 : (now - lastTicks) * 1e7 / Stopwatch.Frequency;
            double seconds = elapsed100ns / 1e7;
            lastTicks = now;
            int cpus = Environment.ProcessorCount;
            bool x64 = IntPtr.Size == 8;
            foreach (var p in procs.Values) p.Seen = false;
            int off = 0;
            TotalCpu = 0;
            while (true)
            {
                IntPtr e = new IntPtr(buf.ToInt64() + off);
                int next = Marshal.ReadInt32(e, 0);
                int pid = (int)Marshal.ReadIntPtr(e, x64 ? 80 : 68).ToInt64();
                long create = Marshal.ReadInt64(e, 32);
                Proc p;
                if (!procs.TryGetValue(pid, out p) || p.CreateTime != create)
                {
                    p = new Proc { Pid = pid, CreateTime = create };
                    int nameLen = Marshal.ReadInt16(e, 56) & 0xFFFF;
                    IntPtr namePtr = Marshal.ReadIntPtr(e, x64 ? 64 : 60);
                    p.Name = pid == 0 ? "System Idle Process" : namePtr == IntPtr.Zero ? "System" : Marshal.PtrToStringUni(namePtr, nameLen / 2);
                    procs[pid] = p;
                    p.CpuTime = -1;
                }
                p.Seen = true;
                p.Threads = Marshal.ReadInt32(e, 4);
                p.PrivateWs = Marshal.ReadInt64(e, 8);
                long cpu = Marshal.ReadInt64(e, 40) + Marshal.ReadInt64(e, 48);
                p.BasePriority = Marshal.ReadInt32(e, x64 ? 72 : 64);
                p.ParentPid = (int)Marshal.ReadIntPtr(e, x64 ? 88 : 72).ToInt64();
                p.Handles = Marshal.ReadInt32(e, x64 ? 96 : 76);
                p.Session = Marshal.ReadInt32(e, x64 ? 100 : 80);
                p.WorkingSet = Marshal.ReadIntPtr(e, x64 ? 144 : 104).ToInt64();
                long rd = Marshal.ReadInt64(e, x64 ? 232 : 160), wr = Marshal.ReadInt64(e, x64 ? 240 : 168);
                if (p.CpuTime >= 0 && elapsed100ns > 0)
                {
                    p.Cpu = (float)Math.Max(0, Math.Min(100, (cpu - p.CpuTime) / (elapsed100ns * cpus) * 100));
                    p.Io = (float)Math.Max(0, ((rd - p.ReadBytes) + (wr - p.WriteBytes)) / seconds);
                }
                p.CpuTime = cpu; p.ReadBytes = rd; p.WriteBytes = wr;
                if (pid != 0) TotalCpu += p.Cpu;
                if (next == 0) break;
                off += next;
                if (off >= bufLen) break;
            }
            var gone = new List<int>();
            foreach (var kv in procs) if (!kv.Value.Seen) gone.Add(kv.Key);
            foreach (var k in gone) procs.Remove(k);
            List.Clear();
            foreach (var p in procs.Values) if (p.Pid != 0) List.Add(p);
        }

        public Proc Get(int pid) { Proc p; return procs.TryGetValue(pid, out p) ? p : null; }

        /// <summary>The process and everything it started (children started after their parent, so a reused id doesn't count).</summary>
        public List<Proc> Tree(Proc root)
        {
            var l = new List<Proc> { root };
            for (int i = 0; i < l.Count; i++)
                foreach (var p in procs.Values)
                    if (p.ParentPid == l[i].Pid && p.CreateTime >= l[i].CreateTime && !l.Contains(p) && p.Pid != 0) l.Add(p);
            return l;
        }

        public void Dispose() { if (buf != IntPtr.Zero) { Marshal.FreeHGlobal(buf); buf = IntPtr.Zero; } }

        // ---- apps: processes with a visible window, like Task Manager's Apps ----

        delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int max);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);

        /// <summary>Marks the processes that own a visible, titled top-level window (not tool windows or hidden
        /// "cloaked" ones) and keeps the first window's title.</summary>
        public void MarkApps()
        {
            var titles = new Dictionary<int, string>();
            var sb = new StringBuilder(256);
            EnumWindows((h, l) =>
            {
                if (!IsWindowVisible(h) || GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
                int ex = GetWindowLong(h, -20 /* GWL_EXSTYLE */);
                if ((ex & 0x80 /* WS_EX_TOOLWINDOW */) != 0 && (ex & 0x40000 /* WS_EX_APPWINDOW */) == 0) return true;
                int cloaked;
                try { if (DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out cloaked, 4) == 0 && cloaked != 0) return true; } catch { }
                sb.Length = 0;
                if (GetWindowText(h, sb, sb.Capacity) <= 0) return true;
                string title = sb.ToString();
                sb.Length = 0; GetClassName(h, sb, sb.Capacity);
                string cls = sb.ToString();
                if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return true;
                int pid; GetWindowThreadProcessId(h, out pid);
                if (pid > 0 && !titles.ContainsKey(pid)) titles[pid] = title;
                return true;
            }, IntPtr.Zero);
            foreach (var p in List)
            {
                string t;
                p.HasWindow = titles.TryGetValue(p.Pid, out t);
                p.WindowTitle = t;
            }
        }

        // ---- actions ----

        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool TerminateProcess(IntPtr h, uint code);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetPriorityClass(IntPtr h, int cls);
        [DllImport("kernel32.dll", SetLastError = true)] static extern int GetPriorityClass(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        const int PROCESS_TERMINATE = 0x0001, PROCESS_SET_INFORMATION = 0x0200, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        static string Why(int err)
        {
            if (err == 5) return "Windows refused (access denied). It may run as administrator or be protected by Windows.";
            if (err == 87) return "It has already ended.";
            return new System.ComponentModel.Win32Exception(err).Message;
        }

        /// <summary>Ends a process right away, like Task Manager's End task. Returns null or why it failed.</summary>
        public static string Kill(Proc p)
        {
            IntPtr h = OpenProcess(PROCESS_TERMINATE | PROCESS_QUERY_LIMITED_INFORMATION, false, p.Pid);
            if (h == IntPtr.Zero) return Why(Marshal.GetLastWin32Error());
            try { return TerminateProcess(h, 1) ? null : Why(Marshal.GetLastWin32Error()); }
            finally { CloseHandle(h); }
        }

        public static readonly string[] PriorityNames = { "Low", "Below normal", "Normal", "Above normal", "High" };
        static readonly int[] PriorityClasses = { 0x40, 0x4000, 0x20, 0x8000, 0x80 };

        public static string SetPriority(Proc p, int index)
        {
            IntPtr h = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, p.Pid);
            if (h == IntPtr.Zero) return Why(Marshal.GetLastWin32Error());
            try { return SetPriorityClass(h, PriorityClasses[index]) ? null : Why(Marshal.GetLastWin32Error()); }
            finally { CloseHandle(h); }
        }

        /// <summary>Index in PriorityNames, or -1 (realtime, or the process can't be opened).</summary>
        public static int GetPriority(Proc p)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, p.Pid);
            if (h == IntPtr.Zero) return -1;
            try { return Array.IndexOf(PriorityClasses, GetPriorityClass(h)); }
            finally { CloseHandle(h); }
        }

        public static string PathOf(Proc p)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, p.Pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
            }
            finally { CloseHandle(h); }
        }

        public static string OpenLocation(Proc p)
        {
            string path = PathOf(p);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "Windows doesn't say where this program's file is (it may be a system process).";
            try { Process.Start("explorer.exe", "/select,\"" + path + "\""); return null; }
            catch (Exception ex) { return ex.Message; }
        }
    }
}
