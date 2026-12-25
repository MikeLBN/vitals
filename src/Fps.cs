// Vitals - frames per second of the game or app in front, from the frames it hands to Windows (Event Tracing for
// Windows: the DXGI and Direct3D 9 present events, as PresentMon reads them). Counts DirectX 9 to 12 games and apps;
// OpenGL and most Vulkan games don't show. Windows lets only administrators (and the Performance Log Users group)
// read these events, so without that it says so and stays off.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Vitals
{
    sealed class Fps : IDisposable
    {
        const string SessionName = "Vitals FPS";
        const uint DXGI = 0xCA11C036, D3D9 = 0x783ACA0A;       // first part of each provider's id
        static readonly Guid DxgiId = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
        static readonly Guid D3d9Id = new Guid("783ACA0A-790E-4D7F-8451-AA850511C6B9");

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint StartTraceW(out ulong handle, string name, IntPtr props);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint ControlTraceW(ulong handle, string name, IntPtr props, uint code);
        [DllImport("advapi32.dll")] static extern uint EnableTraceEx2(ulong handle, ref Guid provider, uint code, byte level, ulong any, ulong all, uint timeout, IntPtr parameters);
        [DllImport("advapi32.dll")] static extern ulong OpenTraceW(IntPtr logfile);
        [DllImport("advapi32.dll")] static extern uint ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
        [DllImport("advapi32.dll")] static extern uint CloseTrace(ulong handle);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void RecordCallback(IntPtr record);

        const uint ERROR_ACCESS_DENIED = 5, ERROR_ALREADY_EXISTS = 183, STOP = 1;
        const int PropsSize = 120 + 2 * 64;

        /// <summary>Why there's no FPS: "admin" (Windows needs administrator rights for it), "error", or null.</summary>
        public volatile string Note;
        public bool Running { get; private set; }

        Thread thread;
        volatile bool stopping;
        DateTime wantedUntil;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly object lk = new object();
        readonly Dictionary<int, Queue<long>> frames = new Dictionary<int, Queue<long>>();
        readonly Dictionary<int, string> names = new Dictionary<int, string>();
        RecordCallback callback;            // kept alive while Windows calls it

        public void Want()
        {
            wantedUntil = DateTime.UtcNow.AddSeconds(15);
            if (thread == null) { thread = new Thread(Loop) { IsBackground = true, Name = "Vitals FPS" }; thread.Start(); }
            else wake.Set();
        }

        bool Active { get { return !stopping && DateTime.UtcNow < wantedUntil; } }

        void Loop()
        {
            // one Vitals at a time owns the trace session (a remote window or a second copy would stop the first's)
            Mutex mx = null; bool owned = false;
            try
            {
                mx = new Mutex(false, @"Local\Vitals.FPS");
                while (!stopping)
                {
                    if (!Active) { wake.WaitOne(5000); continue; }
                    if (!owned)
                    {
                        try { owned = mx.WaitOne(0); } catch (AbandonedMutexException) { owned = true; }
                        if (!owned) { Note = "other"; wake.WaitOne(10000); continue; }
                    }
                    Run();
                    if (!stopping && Active) wake.WaitOne(Note == "admin" ? 60000 : 10000);   // failed: try again later
                }
            }
            catch (Exception ex) { App.LogQuiet(ex); }
            finally { if (owned) try { mx.ReleaseMutex(); } catch { } if (mx != null) mx.Dispose(); }
        }

        static IntPtr Props()
        {
            IntPtr p = Marshal.AllocHGlobal(PropsSize);
            for (int i = 0; i < PropsSize; i++) Marshal.WriteByte(p, i, 0);
            Marshal.WriteInt32(p, 0, PropsSize);              // Wnode.BufferSize
            Marshal.WriteInt32(p, 40, 1);                     // Wnode.ClientContext: QueryPerformanceCounter time stamps
            Marshal.WriteInt32(p, 44, 0x00020000);            // Wnode.Flags: WNODE_FLAG_TRACED_GUID
            Marshal.WriteInt32(p, 48, 64);                    // BufferSize (KB)
            Marshal.WriteInt32(p, 64, 0x00000100);            // LogFileMode: EVENT_TRACE_REAL_TIME_MODE
            Marshal.WriteInt32(p, 68, 1);                     // FlushTimer: every second
            int nameOffsetAt = IntPtr.Size == 8 ? 116 : 112;   // LoggerNameOffset, after LoggerThreadId (a pointer)
            Marshal.WriteInt32(p, nameOffsetAt, 120);
            return p;
        }

        static void StopSession()
        {
            IntPtr p = Props();
            try { ControlTraceW(0, SessionName, p, STOP); } finally { Marshal.FreeHGlobal(p); }
        }

        /// <summary>Runs one trace session until nothing wants FPS any more.</summary>
        void Run()
        {
            ulong session; uint r;
            IntPtr props = Props();
            try
            {
                r = StartTraceW(out session, SessionName, props);
                if (r == ERROR_ALREADY_EXISTS) { StopSession(); r = StartTraceW(out session, SessionName, props); }   // left over from a Vitals that didn't close
            }
            finally { Marshal.FreeHGlobal(props); }
            if (r != 0) { Note = r == ERROR_ACCESS_DENIED ? "admin" : "error"; return; }

            ulong trace = ulong.MaxValue;
            IntPtr logfile = IntPtr.Zero, name = IntPtr.Zero;
            Thread consumer = null;
            try
            {
                var g1 = DxgiId; var g2 = D3d9Id;
                r = EnableTraceEx2(session, ref g1, 1, 4, ulong.MaxValue, 0, 0, IntPtr.Zero);
                EnableTraceEx2(session, ref g2, 1, 4, ulong.MaxValue, 0, 0, IntPtr.Zero);
                if (r == ERROR_ACCESS_DENIED) { Note = "admin"; return; }

                // EVENT_TRACE_LOGFILEW: only the logger name, the mode and the callback are set
                int size = IntPtr.Size == 8 ? 448 : 416, modeAt = IntPtr.Size == 8 ? 28 : 20, callbackAt = IntPtr.Size == 8 ? 424 : 400;
                logfile = Marshal.AllocHGlobal(size);
                for (int i = 0; i < size; i++) Marshal.WriteByte(logfile, i, 0);
                name = Marshal.StringToHGlobalUni(SessionName);
                Marshal.WriteIntPtr(logfile, IntPtr.Size, name);
                Marshal.WriteInt32(logfile, modeAt, 0x00000100 | 0x10000000);    // PROCESS_TRACE_MODE_REAL_TIME | EVENT_RECORD
                callback = OnRecord;
                Marshal.WriteIntPtr(logfile, callbackAt, Marshal.GetFunctionPointerForDelegate(callback));
                trace = OpenTraceW(logfile);
                if (trace == ulong.MaxValue || trace == 0xFFFFFFFFUL) { Note = "error"; return; }

                Note = null; Running = true;
                ulong t = trace;
                consumer = new Thread(() => { try { ProcessTrace(new[] { t }, 1, IntPtr.Zero, IntPtr.Zero); } catch { } }) { IsBackground = true, Name = "Vitals FPS events" };
                consumer.Start();
                while (Active && consumer.IsAlive) wake.WaitOne(1000);
            }
            finally
            {
                Running = false;
                StopSession();
                if (consumer != null) consumer.Join(3000);
                if (trace != ulong.MaxValue && trace != 0xFFFFFFFFUL) CloseTrace(trace);
                if (logfile != IntPtr.Zero) Marshal.FreeHGlobal(logfile);
                if (name != IntPtr.Zero) Marshal.FreeHGlobal(name);
                lock (lk) frames.Clear();
            }
        }

        // EVENT_RECORD starts with EVENT_HEADER: ProcessId at 12, TimeStamp at 16, ProviderId at 24, event Id at 40
        void OnRecord(IntPtr rec)
        {
            try
            {
                uint provider = (uint)Marshal.ReadInt32(rec, 24);
                int id = Marshal.ReadInt16(rec, 40);
                bool present = provider == DXGI ? (id == 42 || id == 55) : provider == D3D9 && id == 1;   // Present_Start
                if (!present) return;
                int pid = Marshal.ReadInt32(rec, 12);
                long ts = Marshal.ReadInt64(rec, 16);
                lock (lk)
                {
                    Queue<long> q;
                    if (!frames.TryGetValue(pid, out q)) frames[pid] = q = new Queue<long>();
                    q.Enqueue(ts);
                    long old = ts - Stopwatch.Frequency * 3;
                    while (q.Count > 0 && q.Peek() < old) q.Dequeue();
                }
            }
            catch { }
        }

        /// <summary>FPS over the latest second of frames of one process, or NaN when it hasn't drawn lately.</summary>
        float RateOf(Queue<long> q, long now)
        {
            if (q.Count < 2) return float.NaN;
            var a = q.ToArray();
            long last = a[a.Length - 1];
            if (now - last > Stopwatch.Frequency * 2) return float.NaN;     // stopped drawing (events arrive up to a second late)
            long from = last - Stopwatch.Frequency;
            int first = Array.FindIndex(a, x => x >= from);
            int n = a.Length - first;
            double span = (double)(last - a[first]) / Stopwatch.Frequency;
            if (n < 2 || span < 0.15) return float.NaN;
            return (float)((n - 1) / span);
        }

        string NameOf(int pid)
        {
            string n;
            if (names.TryGetValue(pid, out n)) return n;
            try { using (var p = Process.GetProcessById(pid)) n = p.ProcessName; } catch { n = "Process " + pid; }
            if (names.Count > 200) names.Clear();
            names[pid] = n;
            return n;
        }

        /// <summary>FPS, frame time and the app: the one in front when it draws, else the busiest one drawing.</summary>
        public void Collect(List<Reading> into)
        {
            if (!Running) return;
            long now = Stopwatch.GetTimestamp();
            int fg = 0;
            try { GetWindowThreadProcessId(GetForegroundWindow(), out fg); } catch { }
            int best = 0; float bestFps = float.NaN, fgFps = float.NaN;
            lock (lk)
            {
                var gone = new List<int>();
                foreach (var kv in frames)
                {
                    float f = RateOf(kv.Value, now);
                    if (float.IsNaN(f)) { if (kv.Value.Count == 0 || now - kv.Value.Peek() > Stopwatch.Frequency * 5) gone.Add(kv.Key); continue; }
                    if (kv.Key == fg) fgFps = f;
                    if (float.IsNaN(bestFps) || f > bestFps) { bestFps = f; best = kv.Key; }
                }
                foreach (var p in gone) frames.Remove(p);
            }
            int pid = !float.IsNaN(fgFps) ? fg : best;
            float fps = !float.IsNaN(fgFps) ? fgFps : bestFps;
            string app = pid != 0 && !float.IsNaN(fps) ? NameOf(pid) : null;
            into.Add(new Reading { Source = "win", Id = "win:fps", Name = "FPS", HardwareId = "win/fps", HardwareName = "Windows · FPS", Group = "Windows", Kind = HardwareKind.Windows, Type = SensorType.Fps, Value = fps });
            into.Add(new Reading { Source = "win", Id = "win:fps/frametime", Name = "Frame time", HardwareId = "win/fps", HardwareName = "Windows · FPS", Group = "Windows", Kind = HardwareKind.Windows, Type = SensorType.Latency, Value = float.IsNaN(fps) || fps <= 0 ? float.NaN : 1000f / fps });
            into.Add(new Reading { Source = "win", Id = "win:fps/app", Name = "App", HardwareId = "win/fps", HardwareName = "Windows · FPS", Group = "Windows", Kind = HardwareKind.Windows, Type = SensorType.Other, Value = float.NaN, Text = app ?? "" });
        }

        public void Dispose() { stopping = true; wake.Set(); if (Running) try { StopSession(); } catch { } }
    }
}
