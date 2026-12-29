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
        CpuCoresAvgClock, BusClock, GpuMemClock, Handles, PowerPlan, BatteryTime, PowerState, Commit, CommitLimit, Cached, Kernel,
        BatteryWear, BatteryRate, BatteryVoltage, BatteryDesigned, BatteryFull, PingRouter, PingInternet
    }

    sealed class Hub : IDisposable
    {
        public readonly Config Cfg;
        public readonly LhmClient Lhm = new LhmClient();
        WinCollector win;
        public readonly RemoteClient Remote;           // set when this window watches another PC
        public bool IsRemote { get { return Remote != null; } }
        public List<Proc> RemoteProcs { get; private set; }
        public Server Share;                           // optional sharing of this PC's data (local windows only)
        ProcSampler shareProcs;
        Extras extras;                                 // sound, power plans, latency, FPS (local windows)
        /// <summary>What the dashboard's controls choose from: this PC's, or what the other PC shares.</summary>
        public Controls Controls { get; private set; }
        public volatile bool WantPing, WantFps, WantUsers, WantProcs;        // a tile shows them (set by the dashboard)

        /// <summary>Whether the main data source answers: Libre Hardware Monitor here, or the other PC.</summary>
        public bool SourceConnected { get { return IsRemote ? Remote.Connected : Cfg.lhmEnabled && Lhm.Connected; } }
        public string SourceError { get { return IsRemote ? Remote.Error : Lhm.Error; } }
        public string MachineName { get { return IsRemote ? (Remote.MachineName ?? Remote.Host) : Environment.MachineName; } }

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
        public readonly List<string> StorageHw = new List<string>(), NicHw = new List<string>();
        public readonly List<Sensor> DiskEach = new List<Sensor>(), NetEach = new List<Sensor>();   // each disk's read, each adapter's download
        public List<Proc> Procs { get; private set; }      // this PC's processes (or the other PC's), while the Top processes card is on   // LHM drive and network adapter ids
        public int Version { get; private set; }    // goes up when sensors are added
        public long Rounds { get; private set; }

        public event EventHandler Updated;

        Thread worker;
        volatile bool stopping;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        Control ui;

        public Hub(Config cfg) : this(cfg, null, null, null) { }

        /// <summary>remoteHost set: watch that PC (its Vitals or its Libre Hardware Monitor) instead of this one.</summary>
        public Hub(Config cfg, string remoteHost, string user, string password)
        {
            Cfg = cfg;
            if (!string.IsNullOrEmpty(remoteHost)) Remote = new RemoteClient { Host = remoteHost, User = user ?? "", Password = password ?? "" };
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

        public Sensor Get(string id) { Sensor s; return Use(id != null && byId.TryGetValue(id, out s) ? s : null); }

        /// <summary>While set, every sensor the dashboard looks up is noted here (to mark them on the Sensors page).</summary>
        public HashSet<string> Track { get { return track; } set { track = value; trackThread = System.Threading.Thread.CurrentThread.ManagedThreadId; } }
        HashSet<string> track; int trackThread;
        public Sensor Use(Sensor s)
        {
            var t = track;
            if (t != null && s != null && System.Threading.Thread.CurrentThread.ManagedThreadId == trackThread) t.Add(s.Id);
            return s;
        }

        /// <summary>An LHM sensor of one piece of hardware by type and name (first match), or null.</summary>
        public Sensor Find(string hardwareId, SensorType type, params string[] names)
        {
            foreach (var n in names)
                foreach (var s in Sensors)
                    if (s.HardwareId == hardwareId && s.Type == type && string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase)) return Use(s);
            return null;
        }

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

        /// <summary>Other devices may use the controls ("Allow actions"; the password, if one is set, is checked by the server).</summary>
        public bool ActionsAllowed { get { return Cfg.shareActions; } }

        /// <summary>Runs a control (volume, output, media, plan, power, end): here, or on the other PC with its password.
        /// done gets null or why it failed, on the UI thread.</summary>
        public void Act(string act, string arg, Action<string> done)
        {
            var c = ui;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err;
                try { err = IsRemote ? Remote.Act(act, arg, Config.Unprotect(Cfg.remoteKey)) : RunHere(act, arg); }
                catch (Exception ex) { err = ex.Message; }
                wake.Set();
                if (done != null && c != null && c.IsHandleCreated) try { c.BeginInvoke(new Action(() => done(err))); } catch { }
            });
        }

        /// <summary>Runs a control on this PC (for the sharing): null, or why it failed.</summary>
        public string RunHere(string act, string arg)
        {
            string err = Actions.Run(act, arg);
            if (extras != null) extras.Soon();
            wake.Set();
            return err;
        }

        public void PollNow() { Lhm.RetryNow(); if (Remote != null) Remote.RetryNow(); wake.Set(); }

        void Loop()
        {
            if (!IsRemote) { try { win = new WinCollector(); } catch { } extras = new Extras(); }
            while (!stopping)
            {
                var sw = Stopwatch.StartNew();
                var list = new List<Reading>(256);
                List<Proc> procs = null;
                Controls ctl = null;
                if (IsRemote)
                {
                    try { Remote.Collect(list); } catch { }
                    procs = Remote.Processes;
                    ctl = Remote.Controls;
                }
                else
                {
                    if (Cfg.lhmEnabled) { try { Lhm.Collect(list); } catch { } }
                    if (win != null) { try { win.Collect(list); } catch { } }
                    var share = Share;
                    bool shared = share != null && share.Wanted;
                    extras.WantUsers = WantUsers || shared;
                    extras.WantProcs = WantProcs;
                    try { extras.Collect(list, WantPing || shared, WantFps || shared); } catch (Exception ex) { App.LogQuiet(ex); }
                    string cj = extras.ControlsJson(ActionsAllowed);
                    ctl = Controls.Parse(cj);
                    if (shared)     // someone is reading: build what they get (only then)
                    {
                        try
                        {
                            if (shareProcs == null) { shareProcs = new ProcSampler(); shareProcs.Sample(); }
                            shareProcs.Sample();
                            shareProcs.MarkApps();
                            share.Json = RemoteClient.WriteVitals(Environment.MachineName, Lhm.Connected, list, new List<Proc>(shareProcs.List), sharePicks, cj);
                        }
                        catch { }
                    }
                    else if (shareProcs != null) { shareProcs.Dispose(); shareProcs = null; }
                }
                double t = Now;
                var c = ui;
                if (c != null && c.IsHandleCreated && !stopping)
                {
                    var top = IsRemote ? procs : extras != null ? extras.ProcsSnapshot() : null;
                    try { c.BeginInvoke(new Action(() => { RemoteProcs = procs; Procs = top; if (ctl != null) Controls = ctl; Apply(list, t); })); } catch { }
                }
                int wait = Math.Max(50, Cfg.intervalMs - (int)sw.ElapsedMilliseconds);
                wake.WaitOne(wait);
            }
            if (win != null) win.Dispose();
            if (extras != null) extras.Dispose();
            if (shareProcs != null) shareProcs.Dispose();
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
                s.Name = r.Name; s.HardwareId = r.HardwareId; s.HardwareName = r.HardwareName; s.Group = r.Group; s.Text = r.Text;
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
            if (Share != null && Share.Wanted) sharePicks = PicksJson();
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
            Cand(Role.CpuClock, W("cpu/clock"), L(HardwareKind.Cpu, SensorType.Clock, "Cores (Average Effective)", "Cores (Average)", "CPU Core #1", "Core #1", "P-Core #1"));
            Cand(Role.GpuLoad, Gpu(SensorType.Load, "GPU Core", "D3D 3D", "GPU", "*"), W("gpu/load"));
            Cand(Role.GpuTemp, Gpu(SensorType.Temperature, "GPU Core", "GPU Hot Spot", "*"));
            Cand(Role.GpuPower, Gpu(SensorType.Power, "GPU Package", "GPU Power", "GPU Core", "*"));
            Cand(Role.GpuMemLoad, Gpu(SensorType.Load, "GPU Memory"));
            Cand(Role.GpuClock, Gpu(SensorType.Clock, "GPU Core", "GPU Shader", "*"));
            Cand(Role.GpuMemClock, Gpu(SensorType.Clock, "GPU Memory"));
            Cand(Role.CpuCoresAvgClock, L(HardwareKind.Cpu, SensorType.Clock, "Cores (Average Effective)", "Cores (Average)", "CPU Cores"));
            Cand(Role.BusClock, L(HardwareKind.Cpu, SensorType.Clock, "Bus Speed"));
            Cand(Role.MemLoad, W("mem/load"), L(HardwareKind.Memory, SensorType.Load, "Memory").FindAll(x => !x.HardwareId.StartsWith("/vram")));
            Cand(Role.MemUsed, W("mem/used"), L(HardwareKind.Memory, SensorType.Data, "Memory Used").FindAll(x => !x.HardwareId.StartsWith("/vram")));
            Cand(Role.MemTotal, W("mem/total"));
            Cand(Role.NetDown, W("net/down"), A("net/down"));
            Cand(Role.NetUp, W("net/up"), A("net/up"));
            Cand(Role.DiskRead, W("disk/read"), A("disk/read"));
            Cand(Role.DiskWrite, W("disk/write"), A("disk/write"));
            Cand(Role.Handles, W("sys/handles"));
            Cand(Role.PowerPlan, W("sys/powerplan"));
            Cand(Role.BatteryTime, W("sys/batterytime"));
            Cand(Role.PowerState, W("sys/power"));
            Cand(Role.Commit, W("mem/commit"));
            Cand(Role.CommitLimit, W("mem/commitlimit"));
            Cand(Role.Cached, W("mem/cached"));
            Cand(Role.Kernel, W("mem/kernel"));
            Cand(Role.BatteryWear, L(HardwareKind.Battery, SensorType.Level, "Degradation Level"));
            Cand(Role.BatteryRate, L(HardwareKind.Battery, SensorType.Power, "Charge/Discharge Rate", "Charge Rate", "Discharge Rate"));
            Cand(Role.BatteryVoltage, L(HardwareKind.Battery, SensorType.Voltage, "Voltage"));
            Cand(Role.BatteryDesigned, L(HardwareKind.Battery, SensorType.Energy, "Designed Capacity"));
            Cand(Role.BatteryFull, L(HardwareKind.Battery, SensorType.Energy, "Fully-Charged Capacity", "Full Charged Capacity"));
            Cand(Role.DiskActive, W("disk/active"));
            Cand(Role.PingRouter, W("net/ping/router"));
            Cand(Role.PingInternet, W("net/ping/internet"));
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
            DiskEach.Clear(); NetEach.Clear();
            foreach (var s in Sensors)
            {
                if (s.Id.StartsWith("win:disk/") && s.Id.EndsWith("/read") && s.Id.Split('/').Length == 3) DiskEach.Add(s);
                if (s.Id.StartsWith("win:net/if/") && s.Id.EndsWith("/down")) NetEach.Add(s);
            }
            StorageHw.Clear(); NicHw.Clear();
            foreach (var s in Sensors)
            {
                if (s.Source != "lhm" || s.Id.StartsWith("all:")) continue;
                if (s.Kind == HardwareKind.Storage && !StorageHw.Contains(s.HardwareId)) StorageHw.Add(s.HardwareId);
                if (s.Kind == HardwareKind.Network && s.Type == SensorType.Throughput && !NicHw.Contains(s.HardwareId)) NicHw.Add(s.HardwareId);
            }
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

        List<Sensor> A(string id) { var l = new List<Sensor>(); var s = Get("all:" + id); if (s != null) l.Add(s); return l; }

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

        volatile string sharePicks;

        /// <summary>{"CpuLoad":"win:cpu/total",…}: what the web page shows in its gauges.</summary>
        public string PicksJson()
        {
            var sb = new System.Text.StringBuilder("{");
            foreach (Role r in Enum.GetValues(typeof(Role)))
            {
                var s = Pick(r);
                if (s == null) continue;
                if (sb.Length > 1) sb.Append(',');
                sb.Append(Json.Write(r.ToString())).Append(':').Append(Json.Write(s.Id));
            }
            return sb.Append('}').ToString();
        }

        /// <summary>The sensor that fills a dashboard spot: the first candidate with a value now (or the first one at all).</summary>
        public Sensor Pick(Role r)
        {
            List<Sensor> l;
            if (!candidates.TryGetValue(r, out l) || l.Count == 0) return null;
            foreach (var s in l) if (!float.IsNaN(s.Value)) return Use(s);
            return Use(l[0]);
        }

        public void Dispose()
        {
            if (Share != null) Share.Dispose();
            stopping = true;
            ui = null;
            wake.Set();
            if (worker != null) worker.Join(2000);
        }
    }
}
