// Vitals - tests (run by GitHub Actions on Windows): parsing, formatting, history, sensor choice, the real Windows
// counters, a real Libre Hardware Monitor when the build machine runs one, and pictures of each page.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Vitals
{
    static class TestMain
    {
        static int failed, passed;
        static string Dir { get { return AppDomain.CurrentDomain.BaseDirectory; } }

        static void Check(bool ok, string what)
        {
            if (ok) passed++; else failed++;
            Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        static void Near(float a, float b, string what) { Check(Math.Abs(a - b) < 1e-3f * Math.Max(1, Math.Abs(b)), what + " (" + a + " vs " + b + ")"); }

        [STAThread]
        static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            if (args.Length > 0 && args[0] == "--preview") return Preview(args);
            if (args.Length > 0 && args[0] == "--live-lhm") return LiveLhm(args.Length > 1 ? args[1] : "http://localhost:8085");
            Section("JSON"); JsonTests();
            Section("Numbers written by Libre Hardware Monitor"); LooseTests();
            Section("Units"); UnitTests();
            Section("data.json, 0.9.6 style (text values, decimal comma)"); LhmTests("lhm-0.9.6.json");
            Section("data.json, newer style (number values)"); LhmTests("lhm-new.json");
            Section("data.json, 0.9.2-0.9.4 style (no hardware ids, text values only)"); LhmTests("lhm-0.9.4.json");
            Section("A real data.json from Libre Hardware Monitor 0.9.6 on the build machine"); RealTests();
            Section("A real laptop's data.json (current Libre Hardware Monitor, anonymized)"); LaptopTests();
            Section("Finding Libre Hardware Monitor on this PC's own address"); DiscoveryTests();
            Section("Histogram (values that crashed v1.0.1)"); HistogramTests();
            Section("History"); HistoryTests();
            Section("Updates"); UpdateTests();
            Section("Windows counters on this machine"); WindowsTests();
            Console.WriteLine();
            Console.WriteLine(passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }

        static void Section(string s) { Console.WriteLine(); Console.WriteLine("== " + s); }

        static void JsonTests()
        {
            var o = Json.Parse("{\"a\": [1, 2.5, -3e2, true, null, \"x\\\"y\\u00e9\"], \"b\": {}}") as Dictionary<string, object>;
            var a = o["a"] as List<object>;
            Check(a.Count == 6 && (double)a[0] == 1 && (double)a[1] == 2.5 && (double)a[2] == -300 && (bool)a[3] && a[4] == null && (string)a[5] == "x\"yé", "parses arrays, numbers, escapes");
            string w = Json.Write(o);
            var back = Json.Parse(w) as Dictionary<string, object>;
            Check(((List<object>)back["a"]).Count == 6, "writes and reads back");
            bool threw = false;
            try { Json.Parse("{\"a\": }"); } catch (FormatException) { threw = true; }
            Check(threw, "rejects broken JSON");
        }

        static void LooseTests()
        {
            Near(Units.ParseLoose("45.3 °C"), 45.3f, "45.3 °C");
            Near(Units.ParseLoose("45,3 °C"), 45.3f, "45,3 °C (Polish)");
            Near(Units.ParseLoose("1,312 V"), 1.312f, "1,312 V is a decimal comma");
            Near(Units.ParseLoose("1234,5 B/s"), 1234.5f, "1234,5 B/s");
            Near(Units.ParseLoose("1,234,567"), 1234567f, "several commas are thousands");
            Near(Units.ParseLoose("1.234,5"), 1234.5f, "German style");
            Near(Units.ParseLoose("-5,0 °C"), -5f, "negative");
            Near(Units.ParseLoose("1124 RPM"), 1124f, "RPM");
            Check(float.IsNaN(Units.ParseLoose(" °C")), "empty value is no value");
            Check(float.IsNaN(Units.ParseLoose("")), "empty text is no value");
        }

        static void UnitTests()
        {
            Units.Fahrenheit = false;
            Check(Units.Format(SensorType.Temperature, 45.25f) == "45 °C", "temperature: " + Units.Format(SensorType.Temperature, 45.25f));
            Units.Fahrenheit = true;
            Check(Units.Format(SensorType.Temperature, 100f) == "212 °F", "fahrenheit: " + Units.Format(SensorType.Temperature, 100f));
            Units.Fahrenheit = false;
            Check(Units.Format(SensorType.Throughput, 1536f) == "1.5 KB/s", "throughput: " + Units.Format(SensorType.Throughput, 1536f));
            Check(Units.Format(SensorType.Clock, 4200f) == "4.20 GHz", "clock: " + Units.Format(SensorType.Clock, 4200f));
            Check(Units.Format(SensorType.Clock, 800f) == "800 MHz", "low clock: " + Units.Format(SensorType.Clock, 800f));
            Check(Units.Format(SensorType.Data, 15.1f) == "15 GB", "data: " + Units.Format(SensorType.Data, 15.1f));
            Check(Units.Format(SensorType.SmallData, 512f) == "512 MB", "small data: " + Units.Format(SensorType.SmallData, 512f));
            Check(Units.Format(SensorType.Fan, 1234f) == "1,234 RPM", "fan: " + Units.Format(SensorType.Fan, 1234f));
            Check(Units.Format(SensorType.Load, 7.25f) == "7.3 %", "small load: " + Units.Format(SensorType.Load, 7.25f));
            Check(Units.Format(SensorType.Load, float.NaN) == "– %", "no value: " + Units.Format(SensorType.Load, float.NaN));
            Check(Units.Duration(90061) == "1d 1h 1m", "uptime: " + Units.Duration(90061));
        }

        static List<Reading> Fixture(string name)
        {
            var list = new List<Reading>();
            LhmClient.Parse(File.ReadAllText(Path.Combine(Dir, "data", name), Encoding.UTF8), list);
            return list;
        }

        static void LhmTests(string file)
        {
            var list = Fixture(file);
            Check(list.Count == 47, file + ": " + list.Count + " sensors");
            Reading tctl = list.Find(r => r.Name == "Core (Tctl/Tdie)");
            Check(tctl != null && tctl.Kind == HardwareKind.Cpu && tctl.Type == SensorType.Temperature, "CPU temperature found");
            Near(tctl.Value, 61.4f, "CPU temperature value");
            var v = list.Find(r => r.Name == "Vcore");
            Check(v != null && v.Kind == HardwareKind.SuperIO && v.HardwareName == "ASUS ROG STRIX B550-F GAMING › Nuvoton NCT6798D", "Super I/O chip under the motherboard: " + (v == null ? "-" : v.HardwareName));
            Near(v.Value, 1.304f, "voltage with three decimals");
            var rate = list.Find(r => r.Name == "Read Rate");
            Check(rate != null && rate.Type == SensorType.Throughput && Math.Abs(rate.Value - 1234.5f) < 60, "read rate in bytes per second: " + (rate == null ? "-" : rate.Value.ToString()));
            Check(list.TrueForAll(r => r.HardwareName != null && !r.HardwareName.StartsWith("/") && r.HardwareId.StartsWith("/")), "every sensor has its hardware's name and id");
            var nv = list.Find(r => r.HardwareId == "/nvme/0");
            Check(nv != null && nv.Kind == HardwareKind.Storage, "NVMe drive is storage");
            var cfg = new Config();
            var hub = new Hub(cfg);
            hub.Apply(list, 0);
            Check(hub.Pick(Role.CpuTemp) != null && hub.Pick(Role.CpuTemp).Name == "Core (Tctl/Tdie)", "dashboard CPU temperature = Core (Tctl/Tdie)");
            Check(hub.Pick(Role.GpuLoad) != null && hub.Pick(Role.GpuLoad).HardwareId == "/gpu-nvidia/0", "dashboard GPU = the NVIDIA card, not the integrated one");
            Check(hub.Pick(Role.GpuTemp) != null && hub.Pick(Role.GpuTemp).Name == "GPU Core", "GPU temperature = GPU Core");
            Check(hub.Pick(Role.CpuPower) != null && hub.Pick(Role.CpuPower).Name == "Package", "CPU power = Package");
            Check(hub.Pick(Role.GpuMemLoad) != null, "GPU memory load");
            Check(hub.Fans.Count == 4, "fans: " + hub.Fans.Count);
            Check(hub.StorageTemps.Count == 1, "storage temperatures: " + hub.StorageTemps.Count);
            Check(hub.Cores.Count == 8, "CPU cores from LHM when Windows gives none: " + hub.Cores.Count);
            Check(hub.Pick(Role.CpuLoad) != null && hub.Pick(Role.CpuLoad).Name == "CPU Total", "CPU load from LHM when Windows gives none");
        }

        static void RealTests()
        {
            var list = Fixture("lhm-0.9.6-ci.json");
            Check(list.Count >= 15, "sensors: " + list.Count);
            var total = list.Find(r => r.Name == "CPU Total");
            Check(total != null && total.Kind == HardwareKind.Cpu && !float.IsNaN(total.Value), "CPU Total with a value");
            Check(list.Exists(r => r.Kind == HardwareKind.Memory) && list.Exists(r => r.Kind == HardwareKind.Network), "memory and network hardware");
        }

        static void LaptopTests()
        {
            var list = Fixture("lhm-laptop.json");
            Check(list.Count == 183, "sensors: " + list.Count);
            Check(!list.Exists(r => r.Name != r.Name.Trim() || r.Name.Length == 0), "names without stray spaces");
            var hub = new Hub(new Config());
            hub.Apply(list, 0);
            var t = hub.Pick(Role.CpuTemp);
            Check(t != null && t.Name == "CPU Package" && Math.Abs(t.Value - 49) < 0.01, "CPU temperature = CPU Package 49 °C");
            var g = hub.Pick(Role.GpuLoad);
            Check(g != null && g.Name == "D3D 3D", "integrated GPU load = D3D 3D: " + (g == null ? "-" : g.Name));
            var p = hub.Pick(Role.CpuPower);
            Check(p != null && p.Name == "CPU Package", "CPU power = CPU Package");
            Check(hub.Pick(Role.Battery) != null, "battery");
            var dimm = list.Find(r => r.Name == "DIMM #2");
            Check(dimm != null && float.IsNaN(dimm.Value), "\" °C\" (no value) reads as no value");
        }

        static void DiscoveryTests()
        {
            var own = LhmClient.OwnAddresses();
            Console.WriteLine("         this PC's addresses: " + string.Join(", ", own.ToArray()));
            if (own.Count == 0) { Check(false, "no IPv4 address on this machine"); return; }
            // Libre Hardware Monitor with its Interface set to the PC's network address: localhost gets no answer
            string ip = own[0];
            var listener = new System.Net.HttpListener();
            listener.Prefixes.Add("http://" + ip + ":18085/");
            try { listener.Start(); }
            catch (Exception ex) { Check(false, "couldn't start a test server on " + ip + ": " + ex.Message); return; }
            string json = File.ReadAllText(Path.Combine(Dir, "data", "lhm-laptop.json"), Encoding.UTF8);
            var server = new Thread(() =>
            {
                try
                {
                    while (listener.IsListening)
                    {
                        var ctx = listener.GetContext();
                        byte[] b = Encoding.UTF8.GetBytes(ctx.Request.Url.AbsolutePath == "/data.json" ? json : "<html>LHM</html>");
                        ctx.Response.ContentType = ctx.Request.Url.AbsolutePath == "/data.json" ? "application/json" : "text/html";
                        ctx.Response.OutputStream.Write(b, 0, b.Length);
                        ctx.Response.Close();
                    }
                }
                catch { }
            });
            server.IsBackground = true;
            server.Start();
            try
            {
                var c = new LhmClient { BaseUrl = "http://localhost:18085" };
                Check(c.Candidates().Contains("http://127.0.0.1:18085/data.json") && c.Candidates().Contains("http://" + ip + ":18085/data.json"), "looks at 127.0.0.1 and " + ip);
                var list = new List<Reading>();
                var sw = Stopwatch.StartNew();
                c.Collect(list);
                Check(c.Connected && list.Count == 183, "found it at " + c.ActiveUrl + " in " + sw.ElapsedMilliseconds + " ms (" + (c.Error ?? "ok") + ")");
                list.Clear(); c.Collect(list);
                Check(c.Connected && list.Count == 183 && c.ActiveUrl == "http://" + ip + ":18085/data.json", "keeps using that address");
                var c2 = new LhmClient { BaseUrl = "http://localhost:18086" };
                c2.Collect(list = new List<Reading>());
                Check(!c2.Connected && c2.Error != null && c2.Error.Contains("127.0.0.1:18086"), "nothing there: says where it looked: " + c2.Error);
            }
            finally { listener.Stop(); }
        }

        static void HistogramTests()
        {
            float lo, hi;
            Check(Draw.Bins(new List<float>(), 10, out lo, out hi) == null, "no values");
            Check(Draw.Bins(new List<float> { float.NaN, float.NaN }, 10, out lo, out hi) == null, "only NaN");
            var c = Draw.Bins(new List<float> { 5 }, 10, out lo, out hi);
            Check(c != null && Sum(c) == 1, "one value");
            c = Draw.Bins(new List<float> { 42, 42, 42 }, 10, out lo, out hi);
            Check(c != null && Sum(c) == 3 && lo < 42 && hi > 42, "all equal");
            c = Draw.Bins(new List<float> { 1, float.PositiveInfinity, float.NegativeInfinity, 2, float.NaN }, 10, out lo, out hi);
            Check(c != null && Sum(c) == 2, "infinity and NaN skipped");
            c = Draw.Bins(new List<float> { -3.4e38f, 3.4e38f, 0 }, 10, out lo, out hi);
            Check(c != null && Sum(c) == 3, "huge range");
            c = Draw.Bins(new List<float> { 1e30f, 1e30f }, 10, out lo, out hi);
            Check(c != null && Sum(c) == 2, "huge equal values");
            c = Draw.Bins(new List<float> { 0, 1, 2 }, 0, out lo, out hi);
            Check(c != null && c.Length == 1 && Sum(c) == 3, "zero bins asked");
            // the drawing itself, on a bitmap, with each of those sensors
            var hub = new Hub(new Config());
            float[][] series = { new float[] { 7 }, new float[] { float.NaN }, new float[] { 1, float.PositiveInfinity }, new float[] { 3.4e38f, -3.4e38f }, new float[] { 0, 0, 0 } };
            for (int k = 0; k < series.Length; k++)
                foreach (var v in series[k]) hub.Apply(new List<Reading> { new Reading { Id = "h" + k, Name = "h", HardwareId = "x", HardwareName = "x", Type = SensorType.Power, Value = v, Source = "lhm" } }, hub.Rounds);
            bool ok = true;
            using (var bmp = new Bitmap(400, 200))
            using (var g = Graphics.FromImage(bmp))
                for (int k = 0; k < series.Length; k++)
                    try { Draw.Histogram(g, new RectangleF(0, 0, 400, 200), hub, hub.Get("h" + k), 3600, Color.White); Draw.Chart(g, new RectangleF(0, 0, 400, 200), hub, new List<Series> { new Series(hub.Get("h" + k), Color.White, 0, "h") }, 3600, null, true); }
                    catch (Exception ex) { ok = false; Console.WriteLine("         " + ex); }
            Check(ok, "histogram and chart draw every odd case");
        }

        static int Sum(int[] a) { int s = 0; foreach (var x in a) s += x; return s; }

        static void HistoryTests()
        {
            var cfg = new Config { intervalMs = 1000, historyMinutes = 15 };
            var hub = new Hub(cfg);
            Check(hub.Capacity == 900, "15 min at 1 s = 900 slots: " + hub.Capacity);
            for (int i = 0; i < 1000; i++)
            {
                var r = new Reading { Id = "t", Name = "t", HardwareId = "x", HardwareName = "x", Type = SensorType.Load, Value = i, Source = "win" };
                hub.Apply(new List<Reading> { r }, i);
            }
            var s = hub.Get("t");
            Check(hub.Count == 900, "keeps only the last 900");
            Near(s.Hist[hub.Slot(0)], 999, "newest value");
            Near(s.Hist[hub.Slot(899)], 100, "oldest value");
            Near(s.Min, 0, "min since start"); Near(s.Max, 999, "max");
            hub.Apply(new List<Reading>(), 1000);
            Check(float.IsNaN(s.Value) && float.IsNaN(s.Hist[hub.Slot(0)]), "a missing sensor gets no value, not the old one");
            cfg.historyMinutes = 60;
            hub.Resize();
            Check(hub.Capacity == 3600 && hub.Count == 900, "longer history keeps what's there");
            Near(s.Hist[hub.Slot(1)], 999, "same values after resizing");
            cfg.historyMinutes = 5; hub.Resize();
            Check(hub.Capacity == 300 && hub.Count == 300, "shorter history keeps the newest");
            Near(s.Hist[hub.Slot(1)], 999, "newest still there");
        }

        static void UpdateTests()
        {
            Check(Updater.ParseTag("v1.0.12") == new Version(1, 0, 12), "v1.0.12");
            Check(Updater.ParseTag("build-5") == new Version(0, 0, 0), "build-N is not a version");
            var u = Updater.FromJson("{\"tag_name\":\"v9.0.1\",\"html_url\":\"https://x\",\"assets\":[{\"name\":\"Vitals.zip\",\"url\":\"https://api.github.com/a/1\"}]}");
            Check(u.IsNewer && u.AssetUrl == "https://api.github.com/a/1", "reads the release and its zip");
        }

        static void WindowsTests()
        {
            using (var w = new WinCollector())
            {
                var list = new List<Reading>();
                w.Collect(list);
                Thread.Sleep(1100);
                list.Clear();
                var sw = Stopwatch.StartNew();
                w.Collect(list);
                long ms = sw.ElapsedMilliseconds;
                foreach (var r in list) Console.WriteLine("         " + r.HardwareName + " / " + r.Name + " = " + Units.Format(r.Type, r.Value));
                var load = list.Find(r => r.Id == "win:cpu/load");
                Check(load != null && load.Value >= 0 && load.Value <= 100, "CPU load from the counters");
                Check(list.FindAll(r => r.Id.StartsWith("win:cpu/thread/")).Count == Environment.ProcessorCount, "one load per logical processor (" + Environment.ProcessorCount + ")");
                var mem = list.Find(r => r.Id == "win:mem/total");
                Check(mem != null && mem.Value > 1e9, "installed memory");
                Check(list.Find(r => r.Id == "win:sys/uptime") != null, "uptime");
                Check(list.Find(r => r.Id == "win:disk/read") != null && list.Find(r => r.Id == "win:net/down") != null, "disk and network counters");
                Check(list.Find(r => r.Id.StartsWith("win:drive/")) != null, "drive space");
                Check(ms < 250, "one round takes " + ms + " ms");
            }
        }

        static int LiveLhm(string url)
        {
            var c = new LhmClient { BaseUrl = url };
            var list = new List<Reading>();
            c.Collect(list);
            Console.WriteLine("Libre Hardware Monitor at " + url + ": " + (c.Connected ? c.SensorCount + " sensors" : c.Error));
            foreach (var r in list) Console.WriteLine("  " + r.Kind + " | " + r.HardwareName + " | " + r.Type + " | " + r.Name + " = " + Units.Format(r.Type, r.Value));
            return c.Connected && list.Count > 0 ? 0 : 1;
        }

        // ---- pictures ----

        static int Preview(string[] args)
        {
            string outDir = args.Length > 1 ? args[1] : "previews";
            string live = args.Length > 2 ? args[2] : null;
            Directory.CreateDirectory(outDir);
            Application.EnableVisualStyles();
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Theme.K = 1f;
            var cfg = new Config { intervalMs = 1000, historyMinutes = 15, chartSeconds = 300, autoUpdateCheck = false };
            var hub = new Hub(cfg);
            var rnd = new Random(7);
            var baseList = Fixture("lhm-new.json");
            cfg.pinned.Add("lhm:/lpc/nct6798d/0/voltage/1");
            cfg.pinned.Add("lhm:/gpu-nvidia/0/temperature/2");
            cfg.pinned.Add("lhm:/amdcpu/0/power/0");
            using (var w = new WinCollector())
            {
                // made-up activity: a game starting at -3 min, a download at -2 min
                for (int t = 0; t < 600; t++)
                {
                    double ago = 600 - t;
                    double game = ago < 180 ? 1 : ago < 200 ? (200 - ago) / 20 : 0;
                    var list = new List<Reading>();
                    foreach (var b in baseList)
                    {
                        var r = Clone(b);
                        double noise = (rnd.NextDouble() - 0.5);
                        switch (r.Type)
                        {
                            case SensorType.Load: r.Value = (float)Math.Max(0, Math.Min(100, b.Value * (0.35 + 0.65 * game) + noise * 12 + 4 * Math.Sin(t / 9.0))); break;
                            case SensorType.Temperature: r.Value = (float)(b.Value * (0.72 + 0.28 * game) + noise * 1.5); break;
                            case SensorType.Power: r.Value = (float)(b.Value * (0.25 + 0.75 * game) + noise * 4); break;
                            case SensorType.Fan: r.Value = b.Value <= 0 ? 0 : (float)(b.Value * (0.7 + 0.3 * game) + noise * 20); break;
                            case SensorType.Clock: r.Value = (float)(b.Value * (0.8 + 0.2 * game) + noise * 30); break;
                        }
                        list.Add(r);
                    }
                    for (int i = 0; i < 16; i++)
                        list.Add(W("cpu/thread/" + i, "Logical processor " + (i + 1), "win/cpu", "Windows · AMD Ryzen 7 5800X 8-Core Processor", HardwareKind.Cpu, SensorType.Load,
                                   Math.Max(0, Math.Min(100, (12 + i * 3) * (0.3 + game) + rnd.NextDouble() * 15))));
                    list.Add(W("cpu/load", "CPU Total", "win/cpu", "Windows · AMD Ryzen 7 5800X 8-Core Processor", HardwareKind.Cpu, SensorType.Load, 18 + 40 * game + rnd.NextDouble() * 8));
                    list.Add(W("cpu/clock", "Effective clock", "win/cpu", "Windows · AMD Ryzen 7 5800X 8-Core Processor", HardwareKind.Cpu, SensorType.Clock, 3800 + 650 * game + rnd.NextDouble() * 60));
                    double dl = ago < 120 && ago > 40 ? 48e6 + rnd.NextDouble() * 9e6 : rnd.NextDouble() * 3e5;
                    list.Add(W("net/down", "Download", "win/network", "Windows · Network", HardwareKind.Network, SensorType.Throughput, dl));
                    list.Add(W("net/up", "Upload", "win/network", "Windows · Network", HardwareKind.Network, SensorType.Throughput, dl * 0.03 + rnd.NextDouble() * 9e4));
                    list.Add(W("disk/read", "Read speed", "win/disk", "Windows · Disks", HardwareKind.Storage, SensorType.Throughput, (ago < 200 && ago > 170 ? 900e6 : 2e6) * rnd.NextDouble()));
                    list.Add(W("disk/write", "Write speed", "win/disk", "Windows · Disks", HardwareKind.Storage, SensorType.Throughput, (ago < 120 && ago > 40 ? 50e6 : 1e6) * rnd.NextDouble()));
                    list.Add(W("disk/active", "Active time", "win/disk", "Windows · Disks", HardwareKind.Storage, SensorType.Load, rnd.NextDouble() * 20));
                    list.Add(W("mem/load", "Memory used", "win/memory", "Windows · Memory", HardwareKind.Memory, SensorType.Load, 44 + 12 * game + rnd.NextDouble()));
                    list.Add(W("mem/used", "In use", "win/memory", "Windows · Memory", HardwareKind.Memory, SensorType.Bytes, (44 + 12 * game) / 100 * 34359738368.0));
                    list.Add(W("mem/total", "Installed", "win/memory", "Windows · Memory", HardwareKind.Memory, SensorType.Bytes, 34359738368.0));
                    list.Add(W("sys/uptime", "Uptime", "win/system", "Windows · System", HardwareKind.Windows, SensorType.TimeSpan, 273600 + t));
                    list.Add(W("sys/processes", "Processes", "win/system", "Windows · System", HardwareKind.Windows, SensorType.Count, 214));
                    list.Add(W("sys/threads", "Threads", "win/system", "Windows · System", HardwareKind.Windows, SensorType.Count, 3120));
                    list.Add(W("drive/C/used", "Used space", "win/drive/C", "Windows · Drive C: (Windows)", HardwareKind.Storage, SensorType.Load, 71.2));
                    list.Add(W("drive/C/free", "Free", "win/drive/C", "Windows · Drive C: (Windows)", HardwareKind.Storage, SensorType.Bytes, 286e9));
                    list.Add(W("drive/C/total", "Size", "win/drive/C", "Windows · Drive C: (Windows)", HardwareKind.Storage, SensorType.Bytes, 1000e9));
                    list.Add(W("drive/D/used", "Used space", "win/drive/D", "Windows · Drive D: (Games)", HardwareKind.Storage, SensorType.Load, 93.4));
                    list.Add(W("drive/D/free", "Free", "win/drive/D", "Windows · Drive D: (Games)", HardwareKind.Storage, SensorType.Bytes, 132e9));
                    list.Add(W("drive/D/total", "Size", "win/drive/D", "Windows · Drive D: (Games)", HardwareKind.Storage, SensorType.Bytes, 2000e9));
                    hub.Apply(list, t);
                }
            }
            // pretend LHM is connected for the pictures
            typeof(LhmClient).GetProperty("Connected").SetValue(hub.Lhm, true, null);
            typeof(LhmClient).GetProperty("SensorCount").SetValue(hub.Lhm, baseList.Count, null);

            Shoot(hub, outDir, "dashboard", new Size(1440, 940), 0, null);
            Shoot(hub, outDir, "dashboard-narrow", new Size(900, 940), 0, null);
            Shoot(hub, outDir, "dashboard-full", new Size(1440, 1480), 0, null);
            Shoot(hub, outDir, "sensors", new Size(1440, 940), 1, hub.Get("lhm:/amdcpu/0/temperature/2"));
            Shoot(hub, outDir, "settings", new Size(1100, 940), 2, null);

            if (!string.IsNullOrEmpty(live))
            {
                var cfg2 = new Config { intervalMs = 1000, historyMinutes = 15, chartSeconds = 60, autoUpdateCheck = false, lhmUrl = live };
                var hub2 = new Hub(cfg2);
                var sw = Stopwatch.StartNew();
                using (var w = new WinCollector())
                    for (int i = 0; i < 40; i++)
                    {
                        var list = new List<Reading>();
                        hub2.Lhm.Collect(list);
                        w.Collect(list);
                        hub2.Apply(list, sw.Elapsed.TotalSeconds);
                        Thread.Sleep(500);
                    }
                Console.WriteLine("live: LHM " + (hub2.Lhm.Connected ? "connected, " + hub2.Lhm.SensorCount + " sensors" : "not connected: " + hub2.Lhm.Error) + ", " + hub2.Sensors.Count + " sensors in all");
                Shoot(hub2, outDir, "live-dashboard", new Size(1440, 940), 0, null);
                Shoot(hub2, outDir, "live-sensors", new Size(1440, 940), 1, hub2.Pick(Role.CpuLoad));
            }
            Console.WriteLine("Pictures in " + Path.GetFullPath(outDir));
            return 0;
        }

        static Reading Clone(Reading b)
        {
            return new Reading { Id = b.Id, Name = b.Name, HardwareId = b.HardwareId, HardwareName = b.HardwareName, Group = b.Group, Kind = b.Kind, Type = b.Type, Value = b.Value, Source = b.Source };
        }

        static Reading W(string id, string name, string hw, string hwName, HardwareKind k, SensorType t, double v)
        {
            return new Reading { Id = "win:" + id, Name = name, HardwareId = hw, HardwareName = hwName, Group = "Windows", Kind = k, Type = t, Value = (float)v, Source = "win" };
        }

        /// <summary>Draws the window's inside at any size (a window on the build machine can't be bigger than its small screen,
        /// so the page is drawn as a child of a small host window instead).</summary>
        static void Shoot(Hub hub, string dir, string name, Size size, int page, Sensor select)
        {
            using (var host = new Form())
            using (var f = new MainForm(hub))
            {
                host.ShowInTaskbar = false;
                host.StartPosition = FormStartPosition.Manual;
                host.Bounds = new Rectangle(0, 0, 300, 200);
                f.TopLevel = false;
                f.FormBorderStyle = FormBorderStyle.None;
                f.WindowState = FormWindowState.Normal;
                f.MinimumSize = Size.Empty;
                host.Controls.Add(f);
                f.Bounds = new Rectangle(0, 0, size.Width, size.Height);
                f.Show();
                host.Show();
                f.ShowPageForPreview(page, select);
                for (int i = 0; i < 15; i++) { Application.DoEvents(); Thread.Sleep(15); }
                using (var bmp = f.RenderPreview(size))
                {
                    bmp.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png);
                    Console.WriteLine("  picture: " + name + ".png (" + bmp.Width + "x" + bmp.Height + ")");
                }
                host.Hide();
            }
        }
    }
}
