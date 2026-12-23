// Vitals - collects readings on a background thread, keeps every sensor's history and picks the sensors
// the dashboard shows (CPU temperature, GPU load, …) from whatever Libre Hardware Monitor and Windows provide.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;

namespace Vitals
{
    public enum Role
    {
        CpuLoad, CpuTemp, CpuPower, CpuClock, GpuLoad, GpuTemp, GpuPower, GpuMemLoad, GpuClock,
        MemLoad, MemUsed, MemTotal, NetDown, NetUp, DiskRead, DiskWrite, DiskActive, Uptime, Processes, Threads, Battery,
        CpuCoresAvgClock, BusClock, GpuMemClock
    }

    sealed class Hub : IDisposable
    {
        public readonly Config Cfg;
        public readonly LhmClient Lhm = new LhmClient();
        WinCollector win;

        // timeline: History slot i of every sensor belongs to Times[i]
        public int Capacity { get; private set; }
        public int Head { get; private set; }       // slot of the newest round
        public int Count { get; private set; }      // rounds kept
        public double[] Times;                      // seconds since start
        readonly Stopwatch clock = Stopwatch.StartNew();

        readonly Dictionary<string, Sensor> byId = new Dictionary<string, Sensor>();
        public readonly List<Sensor> Sensors = new List<Sensor>();
        readonly Dictionary<Role, List<Sensor>> candidates = new Dictionary<Role, List<Sensor>>();
        public readonly List<Sensor> Fans = new List<Sensor>(), Cores = new List<Sensor>(), StorageTemps = new List<Sensor>(), Drives = new List<Sensor>(), CoreClocks = new List<Sensor>();
        public int Version { get; private set; }    // goes up when sensors are added
        public long Rounds { get; private set; }

        public event EventHandler Updated;

        Thread worker;
        volatile bool stopping;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        Control ui;

        public Hub(Config cfg)
        {
            Cfg = cfg;
            ApplyLhmSettings();
            Resize();
        }

        public void ApplyLhmSettings()
        {
            Lhm.BaseUrl = Cfg.lhmUrl;
            Lhm.User = Cfg.lhmUser;
            Lhm.Password = Config.Unprotect(Cfg.lhmPassword);
            Lhm.RetryNow();
            wake.Set();
        }

        /// <summary>History length = the "Keep history" setting at the current refresh rate (at most 4 h of slots).</summary>
        public void Resize()
        {
            int cap = (int)Math.Min(14400, Math.Max(120, Cfg.historyMinutes * 60.0 * 1000.0 / Math.Max(250, Cfg.intervalMs)));
            if (cap == Capacity) return;
            var oldTimes = Times;
            int oldCap = Capacity, oldHead = Head, keep = Math.Min(Count, cap);
            Times = new double[cap];
            for (int k = 0; k < keep; k++) Times[keep - 1 - k] = oldTimes[((oldHead - k) % oldCap + oldCap) % oldCap];
            foreach (var s in Sensors)
            {
                var h = new float[cap];
                for (int i = 0; i < cap; i++) h[i] = float.NaN;
                for (int k = 0; k < keep; k++) h[keep - 1 - k] = s.Hist[((oldHead - k) % oldCap + oldCap) % oldCap];
                s.Hist = h;
            }
            Capacity = cap;
            Count = keep;
            Head = keep == 0 ? cap - 1 : keep - 1;
        }

        public double Now { get { return clock.Elapsed.TotalSeconds; } }

        /// <summary>Slot index k rounds back from the newest (0 = newest).</summary>
        public int Slot(int back) { return ((Head - back) % Capacity + Capacity) % Capacity; }

        public Sensor Get(string id) { Sensor s; return id != null && byId.TryGetValue(id, out s) ? s : null; }

        // ---- polling ----

        public void Start(Control uiControl)
        {
            ui = uiControl;
            worker = new Thread(Loop);
            worker.IsBackground = true;
            worker.Name = "Vitals sensors";
            worker.Priority = ThreadPriority.BelowNormal;
            worker.Start();
        }

        public void PollNow() { Lhm.RetryNow(); wake.Set(); }

        void Loop()
        {
            try { win = new WinCollector(); } catch { }
            while (!stopping)
            {
                var sw = Stopwatch.StartNew();
                var list = new List<Reading>(256);
                if (Cfg.lhmEnabled) { try { Lhm.Collect(list); } catch { } }
                if (win != null) { try { win.Collect(list); } catch { } }
                double t = Now;
                var c = ui;
                if (c != null && c.IsHandleCreated && !stopping)
                {
                    try { c.BeginInvoke(new Action(() => Apply(list, t))); } catch { }
                }
                int wait = Math.Max(50, Cfg.intervalMs - (int)sw.ElapsedMilliseconds);
                wake.WaitOne(wait);
            }
            if (win != null) win.Dispose();
        }

        /// <summary>Takes one round of readings into the model (UI thread). Public so tests can feed made-up data.</summary>
        public void Apply(List<Reading> list, double time)
        {
            Head = (Head + 1) % Capacity;
            Count = Math.Min(Count + 1, Capacity);
            Times[Head] = time;
            Rounds++;
            bool added = false;
            foreach (var s in Sensors) s.Live = false;
            foreach (var r in list)
            {
                Sensor s;
                if (!byId.TryGetValue(r.Id, out s))
                {
                    s = new Sensor();
                    s.Id = r.Id; s.Source = r.Source; s.Type = r.Type; s.Kind = r.Kind;
                    s.Hist = new float[Capacity];
                    for (int i = 0; i < Capacity; i++) s.Hist[i] = float.NaN;
                    byId[r.Id] = s;
                    Sensors.Add(s);
                    added = true;
                }
                s.Name = r.Name; s.HardwareId = r.HardwareId; s.HardwareName = r.HardwareName; s.Group = r.Group;
                if (s.Live) continue;    // same id twice in one round: keep the first
                s.Live = true;
                float v = r.Value;
                if (float.IsInfinity(v)) v = float.NaN;
                s.Value = v;
                s.Hist[Head] = v;
                if (!float.IsNaN(v))
                {
                    if (float.IsNaN(s.Min) || v < s.Min) s.Min = v;
                    if (float.IsNaN(s.Max) || v > s.Max) s.Max = v;
                    s.Sum += v; s.Samples++;
                }
            }
            foreach (var s in Sensors)
                if (!s.Live) { s.Value = float.NaN; s.Hist[Head] = float.NaN; }
            if (added) Rebuild();
            var h = Updated;
            if (h != null) h(this, EventArgs.Empty);
        }

        public void ResetMinMax() { foreach (var s in Sensors) s.ResetMinMax(); }

        // ---- choosing what the dashboard shows ----

        void Rebuild()
        {
            // Libre Hardware Monitor first (in its own order), then Windows
            for (int i = 0; i < Sensors.Count; i++) Sensors[i].Order = i;
            Sensors.Sort((a, b) =>
            {
                int sa = a.Source == "lhm" ? 0 : 1, sb = b.Source == "lhm" ? 0 : 1;
                return sa != sb ? sa.CompareTo(sb) : a.Order.CompareTo(b.Order);
            });
            for (int i = 0; i < Sensors.Count; i++) Sensors[i].Order = i;

            candidates.Clear();
            Cand(Role.CpuLoad, W("cpu/load"), L(HardwareKind.Cpu, SensorType.Load, "CPU Total"));
            Cand(Role.CpuTemp, L(HardwareKind.Cpu, SensorType.Temperature, "CPU Package", "Core (Tctl/Tdie)", "Core (Tdie)", "Core (Tctl)", "Package", "Core Max", "Core Average", "CPU Cores", "*"),
                 L(HardwareKind.SuperIO, SensorType.Temperature, "CPU", "CPU Core"), WAll("thermal/"));
            Cand(Role.CpuPower, L(HardwareKind.Cpu, SensorType.Power, "Package", "CPU Package", "CPU Cores", "*"));
            Cand(Role.CpuClock, W("cpu/clock"), L(HardwareKind.Cpu, SensorType.Clock, "Cores (Average Effective)", "Cores (Average)", "CPU Core #1", "Core #1"));
            Cand(Role.GpuLoad, Gpu(SensorType.Load, "GPU Core", "D3D 3D", "GPU", "*"), W("gpu/load"));
            Cand(Role.GpuTemp, Gpu(SensorType.Temperature, "GPU Core", "GPU Hot Spot", "*"));
            Cand(Role.GpuPower, Gpu(SensorType.Power, "GPU Package", "GPU Power", "GPU Core", "*"));
            Cand(Role.GpuMemLoad, Gpu(SensorType.Load, "GPU Memory"));
            Cand(Role.GpuClock, Gpu(SensorType.Clock, "GPU Core", "GPU Shader", "*"));
            Cand(Role.GpuMemClock, Gpu(SensorType.Clock, "GPU Memory"));
            Cand(Role.CpuCoresAvgClock, L(HardwareKind.Cpu, SensorType.Clock, "Cores (Average Effective)", "Cores (Average)", "CPU Cores"));
            Cand(Role.BusClock, L(HardwareKind.Cpu, SensorType.Clock, "Bus Speed"));
            Cand(Role.MemLoad, W("mem/load"), L(HardwareKind.Memory, SensorType.Load, "Memory").FindAll(x => !x.HardwareId.StartsWith("/vram")));
            Cand(Role.MemUsed, W("mem/used"));
            Cand(Role.MemTotal, W("mem/total"));
            Cand(Role.NetDown, W("net/down"));
            Cand(Role.NetUp, W("net/up"));
            Cand(Role.DiskRead, W("disk/read"));
            Cand(Role.DiskWrite, W("disk/write"));
            Cand(Role.DiskActive, W("disk/active"));
            Cand(Role.Uptime, W("sys/uptime"));
            Cand(Role.Processes, W("sys/processes"));
            Cand(Role.Threads, W("sys/threads"));
            Cand(Role.Battery, W("sys/battery"), L(HardwareKind.Battery, SensorType.Level, "Charge Level", "*"));

            Fans.Clear(); Cores.Clear(); StorageTemps.Clear(); Drives.Clear(); CoreClocks.Clear();
            foreach (var s in Sensors)
                if (s.Source == "lhm" && s.Kind == HardwareKind.Cpu && s.Type == SensorType.Clock && IsCoreClock(s.Name)) CoreClocks.Add(s);
            foreach (var s in Sensors) if (s.Source == "lhm" && s.Type == SensorType.Fan) Fans.Add(s);
            foreach (var s in Sensors) if (s.Id.StartsWith("win:cpu/thread/")) Cores.Add(s);
            if (Cores.Count == 0)
                foreach (var s in Sensors) if (s.Source == "lhm" && s.Kind == HardwareKind.Cpu && s.Type == SensorType.Load && s.Name.StartsWith("CPU Core #")) Cores.Add(s);
            var seenHw = new HashSet<string>();
            foreach (var s in Sensors)
                if (s.Source == "lhm" && s.Kind == HardwareKind.Storage && s.Type == SensorType.Temperature && seenHw.Add(s.HardwareId)) StorageTemps.Add(s);
            foreach (var s in Sensors) if (s.Id.StartsWith("win:drive/") && s.Id.EndsWith("/used")) Drives.Add(s);
            Version++;
        }

        /// <summary>"Core #1", "P-Core #3", "E-Core #2", "CPU Core #4" (not averages, effective clocks or the bus).</summary>
        static bool IsCoreClock(string n)
        {
            if (n.IndexOf("Effective", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Average", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            int h = n.IndexOf('#');
            return h > 0 && n.Substring(0, h).TrimEnd().EndsWith("Core", StringComparison.OrdinalIgnoreCase);
        }

        void Cand(Role r, params List<Sensor>[] lists)
        {
            var all = new List<Sensor>();
            foreach (var l in lists) foreach (var s in l) if (!all.Contains(s)) all.Add(s);
            candidates[r] = all;
        }

        List<Sensor> W(string id) { var l = new List<Sensor>(); var s = Get("win:" + id); if (s != null) l.Add(s); return l; }

        List<Sensor> WAll(string prefix)
        {
            var l = new List<Sensor>();
            foreach (var s in Sensors) if (s.Id.StartsWith("win:" + prefix)) l.Add(s);
            return l;
        }

        /// <summary>LHM sensors of a hardware kind and type, by name in order of preference ("*" = any other).</summary>
        List<Sensor> L(HardwareKind kind, SensorType type, params string[] names)
        {
            var l = new List<Sensor>();
            foreach (var n in names)
                foreach (var s in Sensors)
                    if (s.Source == "lhm" && s.Kind == kind && s.Type == type && (n == "*" || string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase)) && !l.Contains(s))
                        l.Add(s);
            return l;
        }

        /// <summary>GPU sensors, a dedicated card (NVIDIA / AMD) before integrated graphics.</summary>
        List<Sensor> Gpu(SensorType type, params string[] names)
        {
            var l = new List<Sensor>();
            for (int pass = 0; pass < 2; pass++)
                foreach (var n in names)
                    foreach (var s in Sensors)
                    {
                        if (s.Source != "lhm" || s.Kind != HardwareKind.Gpu || s.Type != type) continue;
                        bool integrated = s.HardwareId.StartsWith("/gpu-intel", StringComparison.OrdinalIgnoreCase);
                        if ((pass == 0) == integrated) continue;
                        if ((n == "*" || string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase)) && !l.Contains(s)) l.Add(s);
                    }
            return l;
        }

        /// <summary>The sensor that fills a dashboard spot: the first candidate with a value now (or the first one at all).</summary>
        public Sensor Pick(Role r)
        {
            List<Sensor> l;
            if (!candidates.TryGetValue(r, out l) || l.Count == 0) return null;
            foreach (var s in l) if (!float.IsNaN(s.Value)) return s;
            return l[0];
        }

        public void Dispose()
        {
            stopping = true;
            ui = null;
            wake.Set();
            if (worker != null) worker.Join(2000);
        }
    }
}
