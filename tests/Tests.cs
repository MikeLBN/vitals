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
    static partial class TestMain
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
            if (args.Length > 0 && args[0] == "--lhm-update") return LhmUpdateLive(args);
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
            Section("Libre Hardware Monitor updates"); LhmUpdateTests();
            Section("Windows counters on this machine"); WindowsTests();
            Section("Processes"); ProcessTests();
            Section("Command line"); CommandLineTests();
            Section("Sharing: vitals.json"); VitalsJsonTests();
            Section("Sharing: the built-in server and a window that watches it"); ServerTests();
            Section("Watching a PC that only runs Libre Hardware Monitor"); RemoteLhmTests();
            Section("Dashboard tiles"); TileTests();
            Section("Moving and resizing tiles keeps the others in place"); DragTests();
            Section("Dragging a tile: others slide along, like the Windows 8 Start screen"); FlowTests();
            Section("Dashboard groups"); GroupTests();
            Section("Empty rows and moving groups"); RowTests();
            Section("Layout export, import and reset"); LayoutFileTests();
            Section("Sensors page: what the dashboard shows"); ShownTests();
            Section("Each reading shown once"); OnceTests();
            Section("Groups side by side, scaling to the window"); ScaleTests();
            Section("Groups in columns, like the Windows 8 Start screen"); ColumnTests();
            Section("Widening a group by dragging past its edge"); WidenTests();
            Section("Groups only as wide as their tiles"); FitTests();
            Section("Scale to window: no gap after moving a group"); ScaleGapTests();
            Section("Minimize to tray, Dash mode"); TrayTests();
            Section("Processes: apps, background and groups"); ProcessGroupTests();
            Section("Processes: rows that don't jump around"); SteadyTests();
            Section("Actions from other devices, sound, power plans, FPS"); ActionTests();
            Section("Fluent UI System Icons"); IconTests();
            Section("Users signed in"); UserTests(); UserTileTests();
            Section("Card settings and copies"); CardTests();
            Section("Opening Libre Hardware Monitor"); LhmOfferTests();
            Section("Live tiles"); LiveTileTests();
            Section("Settings saved and loaded"); ConfigRoundTripTests();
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
            Check(Units.Duration(90061) == "1 d 1 h", "uptime: " + Units.Duration(90061));
            Check(Units.Duration(3720) == "1 h 2 min" && Units.Duration(125) == "2 min" && Units.Duration(9) == "9 s", "shorter times: " + Units.Duration(3720) + ", " + Units.Duration(125));
            Check(!Units.Charted(SensorType.TimeSpan, "Uptime", "win:sys/uptime") && !Units.Charted(SensorType.Data, "Data Written", "x") &&
                  !Units.Charted(SensorType.Factor, "Power On Hours", "x") && !Units.Charted(SensorType.Level, "Available Spare", "x") &&
                  !Units.Charted(SensorType.Level, "Life", "x") && !Units.Charted(SensorType.Bytes, "Installed", "win:mem/total") &&
                  !Units.Charted(SensorType.Count, "Handles", "win:sys/handles") && !Units.Charted(SensorType.Other, "Power plan", "win:sys/powerplan"),
                  "no chart for uptime, totals, hours on, life left, installed memory, counts, power plan");
            Check(Units.Charted(SensorType.Load, "CPU Total", "x") && Units.Charted(SensorType.Temperature, "CPU Package", "x") && Units.Charted(SensorType.Clock, "Core #1", "x") &&
                  Units.Charted(SensorType.Power, "CPU Package", "x") && Units.Charted(SensorType.Throughput, "Download Speed", "x") && Units.Charted(SensorType.Bytes, "In use", "win:mem/used") &&
                  Units.Charted(SensorType.SmallData, "GPU Memory Used", "x") && Units.Charted(SensorType.Level, "Charge Level", "x"),
                  "charts for load, temperature, clocks, power, speeds, memory in use, battery charge");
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
            // the real check, without a token: works once the repository is public; until then it says so plainly
            try
            {
                var live = Updater.Check(null);
                Check(live.Tag != null && live.Tag.StartsWith("v") && live.AssetUrl != null, "public check without a token: newest is " + live.Tag);
            }
            catch (Exception ex)
            {
                Check(ex.Message.Contains("public releases") || ex.Message.Contains("wait") || ex.Message.Contains("reach"), "public check without a token: " + ex.Message);
            }
        }

        static byte[] MakeZip(params string[] nameThenText)
        {
            using (var ms = new MemoryStream())
            {
                using (var za = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
                    for (int i = 0; i + 1 < nameThenText.Length; i += 2)
                        using (var w = new StreamWriter(za.CreateEntry(nameThenText[i]).Open())) w.Write(nameThenText[i + 1]);
                return ms.ToArray();
            }
        }

        static string FakeLhm(string marker)
        {
            string d = Path.Combine(Path.GetTempPath(), "vitals-lhm-test-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "LibreHardwareMonitor.exe"), "old exe");
            File.WriteAllText(Path.Combine(d, "LibreHardwareMonitorLib.dll"), "old lib");
            File.WriteAllText(Path.Combine(d, "LibreHardwareMonitor.config"), marker);
            File.WriteAllText(Path.Combine(d, "mine.txt"), "not in the zip");
            return d;
        }

        static void LhmUpdateTests()
        {
            string rel = "{\"tag_name\":\"v0.9.9\",\"html_url\":\"https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/tag/v0.9.9\",\"assets\":[" +
                "{\"name\":\"LibreHardwareMonitor.NET.10.zip\",\"size\":20,\"browser_download_url\":\"https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/download/v0.9.9/LibreHardwareMonitor.NET.10.zip\"}," +
                "{\"name\":\"LibreHardwareMonitor.zip\",\"size\":10,\"digest\":\"sha256:ABCDEF\",\"browser_download_url\":\"https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/download/v0.9.9/LibreHardwareMonitor.zip\"}," +
                "{\"name\":\"source.tar.gz\",\"size\":5}]}";
            var fw = LhmUpdate.FromJson(rel, false);
            Check(fw.Latest == new Version(0, 9, 9) && fw.AssetName == "LibreHardwareMonitor.zip" && fw.Sha256 == "abcdef" && fw.Size == 10, "picks the .NET Framework zip and GitHub's SHA-256 for it");
            var net = LhmUpdate.FromJson(rel, true);
            Check(net.AssetName == "LibreHardwareMonitor.NET.10.zip" && net.Sha256 == null, "picks the .NET zip for a .NET copy");
            var inst = new LhmInstall { Version = new Version(0, 9, 4, 0) };
            Check(LhmUpdate.IsNewer(fw, inst), "0.9.9 is newer than 0.9.4.0");
            inst.Version = new Version(0, 9, 9, 0);
            Check(!LhmUpdate.IsNewer(fw, inst), "0.9.9.0 counts as the same as v0.9.9");
            inst.Version = new Version(0, 9, 10);
            Check(!LhmUpdate.IsNewer(fw, inst), "a newer test build isn't offered an older release");

            bool threw = false;
            try { LhmUpdate.Download(new LhmRelease { Tag = "v1", AssetName = "x.zip", AssetUrl = "https://example.com/LibreHardwareMonitor.zip" }, null); }
            catch (Exception ex) { threw = ex.Message.Contains("own GitHub page"); }
            Check(threw, "won't download from anywhere but Libre Hardware Monitor's own releases");

            // the zip's folder inside, and names that point outside it
            using (var za = new System.IO.Compression.ZipArchive(new MemoryStream(MakeZip("LHM/LibreHardwareMonitor.exe", "x", "LHM/sub/a.txt", "a", "readme.txt", "r"))))
            {
                var e = LhmUpdate.Entries(za);
                Check(e.Count == 2 && e[0].Key == "LibreHardwareMonitor.exe" && e[1].Key == Path.Combine("sub", "a.txt"), "uses the files next to the exe inside the zip");
            }
            threw = false;
            try { using (var za = new System.IO.Compression.ZipArchive(new MemoryStream(MakeZip("LibreHardwareMonitor.exe", "x", "../evil.dll", "e")))) LhmUpdate.Entries(za); }
            catch (Exception ex) { threw = ex.Message.Contains("outside"); }
            Check(threw, "refuses a zip with a name that points outside the folder");

            // replacing the files: new files in, its settings kept, its other files left alone
            string d = FakeLhm("my settings");
            var zip = MakeZip("LibreHardwareMonitor.exe", "new exe", "LibreHardwareMonitorLib.dll", "new lib", "LibreHardwareMonitor.config", "their settings", "x64/new.dll", "n");
            LhmUpdate.Swap(zip, d, 0, false, null);
            Check(File.ReadAllText(Path.Combine(d, "LibreHardwareMonitor.exe")) == "new exe" && File.ReadAllText(Path.Combine(d, "LibreHardwareMonitorLib.dll")) == "new lib", "writes the new files");
            Check(File.ReadAllText(Path.Combine(d, "LibreHardwareMonitor.config")) == "my settings", "keeps Libre Hardware Monitor's settings file");
            Check(File.Exists(Path.Combine(d, "x64", "new.dll")) && File.Exists(Path.Combine(d, "mine.txt")), "adds new folders and leaves other files alone");
            Check(Directory.GetDirectories(d, ".vitals-backup-*").Length == 0, "leaves no backup folder behind");
            try { Directory.Delete(d, true); } catch { }

            // a file that can't be replaced: everything goes back as it was
            d = FakeLhm("my settings");
            using (var hold = new FileStream(Path.Combine(d, "LibreHardwareMonitorLib.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                bool locked = Type.GetType("Mono.Runtime") == null;    // Windows locks the file; Mono on Linux doesn't
                threw = false; string msg = "";
                try { LhmUpdate.Swap(zip, d, 0, false, null); } catch (Exception ex) { threw = true; msg = ex.Message; }
                if (locked)
                {
                    Check(threw && msg.Contains("put back"), "a file in use stops the update: " + msg);
                    Check(File.ReadAllText(Path.Combine(d, "LibreHardwareMonitor.exe")) == "old exe" && !File.Exists(Path.Combine(d, "x64", "new.dll")), "and the old files are put back");
                }
            }
            try { Directory.Delete(d, true); } catch { }

            // the elevated part refuses a zip that changed after it was checked
            d = FakeLhm("s");
            string zp = Path.Combine(d, "update.zip"), res = Path.Combine(d, "result.txt");
            File.WriteAllBytes(zp, zip);
            int code = LhmUpdate.SwapMain(new[] { "--lhm-swap", zp, new string('0', 64), d, "0", "0", res });
            Check(code == 1 && File.ReadAllText(res).Contains("changed after it was checked") && File.ReadAllText(Path.Combine(d, "LibreHardwareMonitor.exe")) == "old exe", "the elevated part checks the zip again");
            code = LhmUpdate.SwapMain(new[] { "--lhm-swap", zp, LhmUpdate.Sha256Hex(zip), d, "0", "0", res });
            Check(code == 0 && File.ReadAllText(res) == "ok" && File.ReadAllText(Path.Combine(d, "LibreHardwareMonitor.exe")) == "new exe", "and does the update when it matches");
            try { Directory.Delete(d, true); } catch { }

            // the real newest release
            try
            {
                var live = LhmUpdate.Latest(false);
                Check(live.Tag != null && live.AssetUrl != null && live.AssetUrl.StartsWith("https://github.com/LibreHardwareMonitor/"), "newest Libre Hardware Monitor: " + live.Tag + ", " + live.AssetName + (live.Sha256 != null ? " with GitHub's SHA-256" : ", " + live.Size + " bytes (no SHA-256 listed)"));
            }
            catch (Exception ex) { Check(ex.Message.Contains("wait") || ex.Message.Contains("reach"), "newest Libre Hardware Monitor: " + ex.Message); }
        }

        /// <summary>Tests.exe --lhm-update &lt;LibreHardwareMonitor.exe&gt; &lt;Vitals.exe&gt;: updates a real, running older
        /// Libre Hardware Monitor the way the Update button does (through Vitals.exe --lhm-swap), then checks it.</summary>
        static int LhmUpdateLive(string[] args)
        {
            string exe = Path.GetFullPath(args[1]);
            LhmUpdate.HelperExe = Path.GetFullPath(args[2]);
            LhmUpdate.ApiToken = Environment.GetEnvironmentVariable("GH_TOKEN");
            var inst = LhmUpdate.Find(exe);
            Check(inst != null && inst.Pid != 0 && string.Equals(inst.Exe, exe, StringComparison.OrdinalIgnoreCase), "finds the running Libre Hardware Monitor: " + (inst == null ? "none" : inst.Exe + " " + inst.VersionText + " (process " + inst.Pid + (inst.Elevated ? ", administrator" : "") + ")"));
            if (inst == null) return 1;
            var rel = LhmUpdate.Latest(inst.DotNet);
            Check(LhmUpdate.IsNewer(rel, inst), "an update is offered: " + rel.Tag + " (" + rel.AssetName + ")");
            string err = null;
            try { LhmUpdate.Install(inst, rel, t => Console.WriteLine("         " + t), true); } catch (Exception ex) { err = ex.Message; }
            Check(err == null, "the update ran" + (err == null ? "" : ": " + err));
            Check(LhmUpdate.Short(LhmUpdate.FileVersion(exe)) == LhmUpdate.Short(rel.Latest), "the exe is now " + LhmUpdate.Short(LhmUpdate.FileVersion(exe)));
            string cfgAfter = File.ReadAllText(Path.Combine(inst.Dir, "LibreHardwareMonitor.config"));
            Check(cfgAfter.Contains("8099"), "its settings are kept (port 8099 still set)");
            Check(Directory.GetDirectories(inst.Dir, ".vitals-backup-*").Length == 0, "no backup folder left");
            bool closed = true;
            try { using (var old = Process.GetProcessById(inst.Pid)) closed = old.HasExited; } catch (ArgumentException) { }
            Check(closed, "the old process was closed");
            LhmInstall again = null;
            for (int i = 0; i < 40 && (again == null || again.Pid == 0 || again.Pid == inst.Pid); i++) { Thread.Sleep(500); again = LhmUpdate.Find(exe); }
            Check(again != null && again.Pid != 0 && again.Pid != inst.Pid, "and it was started again" + (again != null && again.Pid != 0 ? " (process " + again.Pid + ")" : ""));
            if (again != null && again.Pid != 0) { try { using (var p = Process.GetProcessById(again.Pid)) p.Kill(); } catch { } }
            Console.WriteLine();
            Console.WriteLine(passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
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

        static void ProcessTests()
        {
            using (var ps = new ProcSampler())
            {
                ps.Sample();
                // use some CPU so this process shows up with a load
                var sw = Stopwatch.StartNew(); double x = 0; while (sw.ElapsedMilliseconds < 300) x += Math.Sqrt(sw.ElapsedTicks);
                ps.Sample();
                int me = Process.GetCurrentProcess().Id;
                var p = ps.List.Find(q => q.Pid == me);
                Check(ps.List.Count > 20, "processes listed: " + ps.List.Count);
                Check(p != null && p.Name.StartsWith("Tests", StringComparison.OrdinalIgnoreCase), "finds itself: " + (p == null ? "-" : p.Name));
                Check(p != null && p.Cpu > 1 && p.Cpu <= 100, "its CPU: " + (p == null ? 0 : p.Cpu) + " % (x=" + (x > 0) + ")");
                Check(p != null && p.PrivateWs > 1000000 && p.Threads > 0, "its memory and threads");
                Check(p != null && p.ParentPid > 0, "its parent");
                Check(p != null && ProcSampler.PathOf(p) != null && ProcSampler.PathOf(p).EndsWith(".exe", StringComparison.OrdinalIgnoreCase), "its file: " + (p == null ? "-" : ProcSampler.PathOf(p)));
                var sw2 = Stopwatch.StartNew(); ps.Sample(); long ms = sw2.ElapsedMilliseconds;
                Check(ms < 100, "one refresh takes " + ms + " ms");
            }
        }

        static void CommandLineTests()
        {
            var c = CommandLine.Parse(new[] { "--host", "192.168.1.20:8086", "--name", "Office PC" });
            Check(c.Error == null && c.Host == "192.168.1.20:8086" && c.Name == "Office PC", "--host and --name");
            c = CommandLine.Parse(new[] { "--host=pc", "--user=a", "--password=b c" });
            Check(c.Host == "pc" && c.User == "a" && c.Password == "b c", "--option=value");
            c = CommandLine.Parse(new[] { "/host", "pc" });
            Check(c.Host == "pc", "/host works too");
            Check(CommandLine.Parse(new[] { "--host" }).Error != null, "--host without an address is an error");
            Check(CommandLine.Parse(new[] { "--bogus" }).Error != null, "unknown option is an error");
            Check(CommandLine.Parse(new[] { "--help" }).Help, "--help");
            Check(CommandLine.Parse(new[] { "--after-update" }).Error == null && CommandLine.Parse(new string[0]).Host == null, "no options = this PC");
            string h; int port;
            RemoteClient.SplitHost("192.168.1.20:9000", out h, out port); Check(h == "192.168.1.20" && port == 9000, "host:port");
            RemoteClient.SplitHost("http://office:8085/", out h, out port); Check(h == "office" && port == 8085, "URL");
            RemoteClient.SplitHost("office", out h, out port); Check(h == "office" && port == 0, "name only");
            Check(RemoteClient.ProfileName("Office-PC:9000") == "office-pc_9000", "settings file name: " + RemoteClient.ProfileName("Office-PC:9000"));
            Check(RemoteClient.ProfileName("http://a/b?c") == "a", "settings file name from a URL: " + RemoteClient.ProfileName("http://a/b?c"));
        }

        static List<Reading> Sample()
        {
            var list = Fixture("lhm-laptop.json");
            list.Add(W("cpu/load", "CPU Total", "win/cpu", "Windows · CPU", HardwareKind.Cpu, SensorType.Load, 23.5));
            list.Add(new Reading { Id = "win:sys/powerplan", Name = "Power plan", HardwareId = "win/system", HardwareName = "Windows · System", Group = "Windows", Kind = HardwareKind.Windows, Type = SensorType.Other, Value = float.NaN, Text = "Balanced \"quoted\" ü", Source = "win" });
            return list;
        }

        static void VitalsJsonTests()
        {
            var list = Sample();
            var procs = new List<Proc> { new Proc { Pid = 42, Name = "game.exe", Cpu = 12.5f, PrivateWs = 123456789, Io = 1000, Threads = 30 } };
            var hub = new Hub(new Config()); hub.Apply(list, 0);
            string json = RemoteClient.WriteVitals("LAPTOP-TEST", true, list, procs, hub.PicksJson());
            var back = new List<Reading>(); string machine; List<Proc> pb;
            RemoteClient.ParseVitals(json, back, out machine, out pb);
            Check(machine == "LAPTOP-TEST", "machine name");
            Check(back.Count == list.Count, "every reading: " + back.Count + " of " + list.Count);
            bool same = true;
            for (int i = 0; i < Math.Min(back.Count, list.Count); i++)
            {
                var a = list[i]; var b = back[i];
                if (a.Id != b.Id || a.Name != b.Name || a.Type != b.Type || a.Kind != b.Kind || a.HardwareId != b.HardwareId || a.Text != b.Text ||
                    !(float.IsNaN(a.Value) ? float.IsNaN(b.Value) : a.Value == b.Value)) { same = false; Console.WriteLine("         differs: " + a.Id); break; }
            }
            Check(same, "ids, names, types, values and text come back the same");
            Check(pb != null && pb.Count == 1 && pb[0].Name == "game.exe" && pb[0].PrivateWs == 123456789 && Math.Abs(pb[0].Cpu - 12.5f) < 0.01, "processes");
            var o = Json.Parse(json) as Dictionary<string, object>;
            var picks = o != null && o.ContainsKey("picks") ? o["picks"] as Dictionary<string, object> : null;
            Check(picks != null && (string)picks["CpuLoad"] == "win:cpu/load" && picks.ContainsKey("CpuTemp"), "dashboard picks for the web page");
            var hub2 = new Hub(new Config()); hub2.Apply(back, 0);
            Check(hub2.Pick(Role.CpuTemp) != null && hub2.Pick(Role.CpuTemp).Id == hub.Pick(Role.CpuTemp).Id, "the other window picks the same CPU temperature");
        }

        static string Fetch(string url, string method)
        {
            var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
            req.Method = method; req.Timeout = 4000; req.Proxy = null;
            if (method == "POST") { req.ContentLength = 0; }
            try { using (var r = (System.Net.HttpWebResponse)req.GetResponse()) using (var rd = new StreamReader(r.GetResponseStream())) return (int)r.StatusCode + " " + r.ContentType + "\n" + rd.ReadToEnd(); }
            catch (System.Net.WebException ex) { var r = ex.Response as System.Net.HttpWebResponse; return r != null ? (int)r.StatusCode + " " + r.ContentType + "\n" : "error " + ex.Status; }
        }

        static void ServerTests()
        {
            using (var sv = new Server())
            {
                sv.Start(18087);
                Check(sv.Running, "listens on port 18087 without administrator rights" + (sv.Error != null ? ": " + sv.Error : ""));
                if (!sv.Running) return;
                var list = Sample();
                var hub = new Hub(new Config()); hub.Apply(list, 0);
                sv.Json = RemoteClient.WriteVitals("LAPTOP-TEST", true, list, new List<Proc> { new Proc { Pid = 7, Name = "a.exe" } }, hub.PicksJson());
                string page = Fetch("http://127.0.0.1:18087/", "GET");
                Check(page.StartsWith("200 text/html") && page.Contains("<title>Vitals</title>") && page.Contains("/vitals.json"), "web page (" + page.Length + " characters)");
                string data = Fetch("http://127.0.0.1:18087/vitals.json", "GET");
                Check(data.StartsWith("200 application/json") && data.Contains("\"LAPTOP-TEST\""), "vitals.json");
                Check(sv.Wanted, "knows someone is reading");
                Check(Fetch("http://127.0.0.1:18087/vitals.json", "POST").StartsWith("405"), "read-only: POST is refused");
                Check(Fetch("http://127.0.0.1:18087/kill?pid=7", "GET").StartsWith("404"), "nothing else is served");
                int asked = 0; string args = null;
                sv.Picture = (w, h, dpr) => { asked++; args = w + "x" + h + "@" + dpr; return new byte[] { 0x89, 0x50, 0x4E, 0x47 }; };
                string png = Fetch("http://127.0.0.1:18087/dashboard.png?w=1234&h=700&dpr100=200", "GET");
                Fetch("http://127.0.0.1:18087/dashboard.png?w=1234&h=700&dpr100=200", "GET");
                Check(png.StartsWith("200 image/png") && args == "1234x700@2", "the dashboard picture at the page's size (" + args + ")");
                Check(asked == 1, "drawn once for two requests within a second");
                var own = LhmClient.OwnAddresses();
                if (own.Count > 0) Check(Fetch("http://" + own[0] + ":18087/vitals.json", "GET").StartsWith("200"), "reachable on this PC's network address " + own[0]);

                // a window that watches it
                var rc = new RemoteClient { Host = "127.0.0.1:18087" };
                var got = new List<Reading>();
                rc.Collect(got);
                Check(rc.Connected && rc.Kind == "Vitals" && got.Count == list.Count, "another Vitals reads it: " + (rc.Error ?? got.Count + " readings"));
                Check(rc.MachineName == "LAPTOP-TEST" && rc.Processes != null && rc.Processes.Count == 1, "with the machine name and processes");
                var rhub = new Hub(new Config(), "127.0.0.1:18087", null, null);
                Check(rhub.IsRemote && rhub.Share == null, "a remote window shares nothing itself");

                using (var sv2 = new Server())
                {
                    sv2.Start(18087);
                    Check(!sv2.Running && sv2.Error != null && sv2.Error.Contains("18087"), "a port that's taken says so: " + sv2.Error);
                }
            }
            Check(Fetch("http://127.0.0.1:18087/vitals.json", "GET").StartsWith("error"), "stops listening when turned off");
            var none = new RemoteClient { Host = "127.0.0.1:18089" };
            none.Collect(new List<Reading>());
            Check(!none.Connected && none.Error != null && none.Error.Contains("127.0.0.1"), "nothing there: says so: " + none.Error);
        }

        static void RemoteLhmTests()
        {
            var listener = new System.Net.HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:18088/");
            try { listener.Start(); }
            catch (Exception ex) { Check(false, "couldn't start a test server: " + ex.Message); return; }
            string json = File.ReadAllText(Path.Combine(Dir, "data", "lhm-laptop.json"), Encoding.UTF8);
            var t = new Thread(() =>
            {
                try
                {
                    while (listener.IsListening)
                    {
                        var ctx = listener.GetContext();
                        bool data = ctx.Request.Url.AbsolutePath == "/data.json";
                        ctx.Response.StatusCode = data ? 200 : 404;
                        byte[] b = Encoding.UTF8.GetBytes(data ? json : "not found");
                        ctx.Response.ContentType = data ? "application/json" : "text/plain";
                        ctx.Response.OutputStream.Write(b, 0, b.Length);
                        ctx.Response.Close();
                    }
                }
                catch { }
            }) { IsBackground = true };
            t.Start();
            try
            {
                var rc = new RemoteClient { Host = "127.0.0.1:18088" };
                var got = new List<Reading>();
                rc.Collect(got);
                Check(rc.Connected && rc.Kind == "Libre Hardware Monitor", "falls back to Libre Hardware Monitor: " + (rc.Error ?? rc.Kind));
                Check(rc.MachineName == "LAPTOP-TEST", "machine name from data.json: " + rc.MachineName);
                Check(rc.Processes == null, "no processes from Libre Hardware Monitor");
                Check(!got.Exists(r => r.Source == "win"), "no Windows counters of this PC mixed in");
                var hub = new Hub(new Config(), "127.0.0.1:18088", null, null);
                hub.Apply(got, 0);
                Check(hub.Pick(Role.NetDown) != null && hub.Pick(Role.NetDown).Id.StartsWith("all:"), "network total added from the adapters");
                Check(hub.Pick(Role.CpuTemp) != null && hub.Pick(Role.CpuLoad) != null, "CPU load and temperature");
                var pv = new ProcessesView(hub);
                Check(!pv.Available, "no Processes page for it");
            }
            finally { listener.Stop(); }
        }

        static void TileTests()
        {
            var cfg = new Config();
            var d = new Dashboard(new Hub(cfg));
            bool all = true;
            foreach (var tile in Config.DefaultTiles) if (!d.Knows(Config.KeyOf(tile))) { all = false; Console.WriteLine("         unknown: " + tile); }
            Check(all, "every default tile is known (" + Config.DefaultTiles.Length + ")");
            Check(!d.Knows("gauge:Nonsense") && !d.Knows("card:nonsense"), "unknown tiles are skipped");

            // the laptop: integrated graphics, a battery, no fans
            var hub = new Hub(cfg);
            hub.Apply(Sample(), 0);
            var dash = new Dashboard(hub);
            var placed = dash.Placed(1400);
            Console.WriteLine("         " + string.Join("  ", placed.ToArray()));
            Func<string, bool> has = k => placed.Exists(p => p.StartsWith(k + "@"));
            Check(has("gauge:CpuTemp") && has("gauge:GpuLoad") && has("gauge:Battery"), "CPU temperature, GPU load and battery tiles");
            Check(!has("gauge:GpuTemp"), "no GPU temperature tile: the laptop's graphics don't report one");
            Check(has("chart:gpu") && has("card:battery") && has("card:coreclocks"), "graphics chart, battery and core clock cards");
            // nothing overlaps
            var cells = new HashSet<string>(); bool overlap = false;
            foreach (var p in placed)
            {
                var n = p.Substring(p.IndexOf('@') + 1).Split(',');
                int x = int.Parse(n[0]), y = int.Parse(n[1]), w = int.Parse(n[2]), h = int.Parse(n[3]);
                for (int i = x; i < x + w; i++) for (int j = y; j < y + h; j++) if (!cells.Add(i + "," + j)) overlap = true;
            }
            Check(!overlap, "no two tiles overlap");
            Check(placed.Exists(p => p.StartsWith("chart:cpu@") && p.EndsWith(",2,2")), "the big CPU chart is 2 by 2");
            // pins and sizes
            cfg.Pin("win:cpu/load");
            Check(cfg.IsPinned("win:cpu/load") && dash.Placed(1400).Exists(p => p.StartsWith("sensor:win:cpu/load@")), "a pinned sensor becomes a tile");
            cfg.Unpin("win:cpu/load");
            Check(!cfg.IsPinned("win:cpu/load"), "and goes away when unpinned");
            int i0 = cfg.IndexOf("gauge:CpuLoad");
            cfg.Layout[i0] = "gauge:CpuLoad|b";
            Check(dash.Placed(1400).Exists(p => p.StartsWith("gauge:CpuLoad@") && p.EndsWith(",2,2")), "a gauge can be made big");
            cfg.Layout[cfg.IndexOf("gauge:CpuTemp")] = "gauge:CpuTemp|x";
            cfg.Layout[cfg.IndexOf("gauge:GpuLoad")] = "gauge:GpuLoad|e";
            var sized = dash.Placed(1400);
            Console.WriteLine("         " + string.Join("  ", sized.ToArray()));
            Check(sized.Exists(p => p.StartsWith("gauge:CpuTemp@") && p.EndsWith(",4,2")), "big wide is 4 by 2");
            Check(sized.Exists(p => p.StartsWith("gauge:GpuLoad@") && p.EndsWith(",4,2")), "a tile saved as Expanded (1.0.7 to 1.0.10) shows as big wide");
            var cells2 = new HashSet<string>(); bool overlap2 = false;
            foreach (var p in sized)
            {
                var n = p.Substring(p.IndexOf('@') + 1).Split(',');
                int x = int.Parse(n[0]), y = int.Parse(n[1]), w = int.Parse(n[2]), h = int.Parse(n[3]);
                for (int i = x; i < x + w; i++) for (int j = y; j < y + h; j++) if (!cells2.Add(i + "," + j)) overlap2 = true;
            }
            Check(!overlap2, "still no two tiles overlap");
            var conv = Config.FromJson("{\"tiles\":[\"gauge:CpuLoad|x\",\"chart:net|e\",\"chart:cpu|e|1,2|g1\"]}").Layout;
            Check(conv[0] == "gauge:CpuLoad|x" && conv[1] == "chart:net|x" && conv[2] == "chart:cpu|x|1,2|g1", "big wide is kept; Expanded in saved settings becomes big wide: " + conv[1] + ", " + conv[2]);
            Check(dash.Placed(500).TrueForAll(p => int.Parse(p.Substring(p.IndexOf('@') + 1).Split(',')[0]) + int.Parse(p.Split(',')[2]) <= 3), "a narrow window still fits every tile");
            // old settings with a pinned list
            var old = Config.FromJson("{\"pinned\":[\"win:cpu/load\",\"lhm:/amdcpu/0/temperature/2\"]}");
            Check(old.IsPinned("win:cpu/load") && old.IsPinned("lhm:/amdcpu/0/temperature/2") && old.IndexOf("gauge:CpuLoad") >= 0, "sensors pinned in 1.0.4 stay pinned");
        }

        static Dictionary<string, string> Cells(List<string> placed)
        {
            var d = new Dictionary<string, string>();
            foreach (var p in placed) d[p.Substring(0, p.IndexOf('@'))] = p.Substring(p.IndexOf('@') + 1);
            return d;
        }

        static bool NoOverlap(List<string> placed)
        {
            var cells = new HashSet<string>();
            foreach (var p in placed)
            {
                var n = p.Substring(p.IndexOf('@') + 1).Split(',');
                int x = int.Parse(n[0]), y = int.Parse(n[1]), w = int.Parse(n[2]), h = int.Parse(n[3]);
                for (int i = x; i < x + w; i++) for (int j = y; j < y + h; j++) if (!cells.Add(i + "," + j)) return false;
            }
            return true;
        }

        static void DragTests()
        {
            var cfg = new Config();
            var hub = new Hub(cfg);
            hub.Apply(Sample(), 0);
            var dash = new Dashboard(hub);
            var before = Cells(dash.Placed(1400));       // 8 columns
            var order = new List<string>(); foreach (var e in cfg.Layout) order.Add(Config.KeyOf(e));

            // a small tile dropped on an empty cell far below: nothing else moves, and it lands right under the others
            // (rows with nothing in them don't stay)
            int lowest = 0;
            foreach (var kv in before) { var a = kv.Value.Split(','); lowest = Math.Max(lowest, int.Parse(a[1]) + int.Parse(a[3])); }
            dash.DropForTest("gauge:CpuLoad", 7, 8);
            var after = Cells(dash.Placed(1400));
            Check(after["gauge:CpuLoad"] == "7," + lowest + ",1,1", "the dropped tile lands in its column, under the others, no empty rows between: " + after["gauge:CpuLoad"]);
            bool same = true;
            foreach (var kv in before) if (kv.Key != "gauge:CpuLoad" && after[kv.Value == null ? kv.Key : kv.Key] != kv.Value) { same = false; Console.WriteLine("         moved: " + kv.Key + " " + kv.Value + " -> " + after[kv.Key]); }
            Check(same, "every other tile stays where it was (no tile jumps into the hole it left)");
            var order2 = new List<string>(); foreach (var e in cfg.Layout) order2.Add(Config.KeyOf(e));
            Check(string.Join(",", order.ToArray()) == string.Join(",", order2.ToArray()), "the saved order of tiles doesn't change");

            // dropped onto other tiles: only the ones in the way move, straight down; tiles above stay
            before = after;
            var target = before["card:system"].Split(',');     // a wide tile on row 2
            int tc = int.Parse(target[0]), tr = int.Parse(target[1]);
            dash.DropForTest("gauge:Battery", tc, tr);
            after = Cells(dash.Placed(1400));
            Check(after["gauge:Battery"] == tc + "," + tr + ",1,1", "lands on an occupied cell: " + after["gauge:Battery"]);
            bool aboveSame = true, onlyDown = true;
            foreach (var kv in before)
            {
                if (kv.Key == "gauge:Battery") continue;
                var a = kv.Value.Split(','); var b = after[kv.Key].Split(',');
                if (int.Parse(a[1]) + int.Parse(a[3]) <= tr && kv.Value != after[kv.Key]) aboveSame = false;
                if (int.Parse(b[1]) * 100 + int.Parse(b[0]) < int.Parse(a[1]) * 100 + int.Parse(a[0])) onlyDown = false;
            }
            Check(aboveSame, "tiles above the drop point don't move");
            Check(onlyDown, "tiles in the way only slide along in reading order");
            Check(after["card:system"] != before["card:system"], "the tile that was there made room: " + after["card:system"]);
            Check(NoOverlap(dash.Placed(1400)), "no two tiles overlap");

            // new readings and redraws don't move anything
            before = after;
            var more = Sample(); more.Add(W("sys/handles", "Handles", "win/system", "Windows · System", HardwareKind.Windows, SensorType.Count, 1000));
            hub.Apply(more, 1);
            after = Cells(dash.Placed(1400));
            bool stable = true; foreach (var kv in before) if (after[kv.Key] != kv.Value) stable = false;
            Check(stable, "new readings don't move any tile");

            // the places are kept in the settings
            var json = cfg.Layout.ToArray();
            var dash2 = new Dashboard(hub);
            var again = Cells(dash2.Placed(1400));
            stable = true; foreach (var kv in after) if (again[kv.Key] != kv.Value) stable = false;
            Check(stable, "another window (or the next start) shows the same places: " + json[0]);

            // a narrower window puts what doesn't fit at the first free spot; widening it again brings the places back
            var narrow = dash.Placed(700);
            Check(NoOverlap(narrow), "narrow window: no overlap");
            after = Cells(dash.Placed(1400));
            stable = true; foreach (var kv in again) if (after[kv.Key] != kv.Value) stable = false;
            Check(stable, "wide again: every tile back in its place");

            // resizing to big wide pushes only what's in the way
            before = after;
            dash.ResizeForTest("gauge:CpuTemp", 'x');
            after = Cells(dash.Placed(1400));
            var ct = after["gauge:CpuTemp"].Split(',');
            Check(ct[2] == "4" && ct[3] == "2", "big wide: " + after["gauge:CpuTemp"]);
            int ctRow = int.Parse(ct[1]);
            aboveSame = true;
            foreach (var kv in before) { var a = kv.Value.Split(','); if (int.Parse(a[1]) + int.Parse(a[3]) <= ctRow && kv.Key != "gauge:CpuTemp" && after[kv.Key] != kv.Value) aboveSame = false; }
            Check(aboveSame && NoOverlap(dash.Placed(1400)), "tiles above stay, nothing overlaps");

            // old layouts without places still pack the same way as before
            var cfg3 = new Config(); var h3 = new Hub(cfg3); h3.Apply(Sample(), 0);
            Check(Cells(new Dashboard(h3).Placed(1400))["chart:cpu"] == "0,1,2,2", "a layout without places is packed as before");
            Check(Config.KeyOf("sensor:lhm:/cpu/0/load/1|s|3,4") == "sensor:lhm:/cpu/0/load/1" && Config.SizeOf("gauge:CpuLoad|x|3,4") == 'x', "reads key, size and place");
            int c0, r0; Check(Config.PlaceOf("gauge:CpuLoad|x|3,4", out c0, out r0) && c0 == 3 && r0 == 4 && !Config.PlaceOf("gauge:CpuLoad|s", out c0, out r0), "place is optional");
        }

        static void RowTests()
        {
            var cfg = new Config();
            cfg.tiles = new List<string> { "gauge:CpuLoad|s|0,0", "gauge:CpuTemp|s|2,0", "gauge:GpuLoad|s|0,1", "gauge:MemLoad|s|0,2", "chart:cpu|w|0,3" };
            var hub = new Hub(cfg); hub.Apply(Sample(), 0);
            var dash = new Dashboard(hub);
            dash.Placed(1400);
            // move the only tile of row 1 up into row 0: row 1 goes, the rows under it move up
            dash.DropForTest("gauge:GpuLoad", 3, 0);
            var c = Cells(dash.Placed(1400));
            Check(c["gauge:GpuLoad"] == "3,0,1,1" && c["gauge:MemLoad"] == "0,1,1,1" && c["chart:cpu"] == "0,2,2,1", "an emptied row is removed, the rows under it move up: " + c["gauge:MemLoad"] + " " + c["chart:cpu"]);
            Check(c["gauge:CpuLoad"] == "0,0,1,1" && c["gauge:CpuTemp"] == "2,0,1,1", "the gap inside a row that still has tiles stays (column 1 of row 0)");
            // removing the only tile of a row removes the row too
            dash.RemoveTileForTest("gauge:MemLoad");
            c = Cells(dash.Placed(1400));
            Check(!c.ContainsKey("gauge:MemLoad") && c["chart:cpu"] == "0,1,2,1", "removing a row's last tile removes the row: " + c["chart:cpu"]);
            // groups move by dragging their heading
            string a = cfg.NewGroup("A"), b = cfg.NewGroup("B"), d = cfg.NewGroup("C");
            dash.Placed(1400);
            dash.MoveGroupForTest(d, 0);
            Check(Config.GroupId(cfg.groups[0]) == d && Config.GroupId(cfg.groups[1]) == a && Config.GroupId(cfg.groups[2]) == b, "a group dragged to the top goes first");
            dash.MoveGroupForTest(d, 2);
            Check(Config.GroupId(cfg.groups[2]) == d, "and to the bottom");
        }

        static void GroupTests()
        {
            var cfg = new Config();
            var hub = new Hub(cfg);
            hub.Apply(Sample(), 0);
            var dash = new Dashboard(hub);
            var before = Cells(dash.Placed(1400));
            string id = cfg.NewGroup("Temperatures");
            Check(id == "g1" && Config.GroupName(cfg.groups[0]) == "Temperatures" && !Config.GroupCollapsed(cfg.groups[0]), "a new group");
            dash.Placed(1400);
            dash.DropForTest("gauge:CpuTemp", id, 0, 0);
            var after = Cells(dash.Placed(1400));
            Check(dash.GroupOfForTest("gauge:CpuTemp") == id && after["gauge:CpuTemp"] == "0,0,1,1", "a tile dragged into the group: " + after["gauge:CpuTemp"]);
            bool same = true;
            foreach (var kv in before) if (kv.Key != "gauge:CpuTemp" && after[kv.Key] != kv.Value) same = false;
            Check(same, "the tiles outside it stay where they were, with an empty slot where it was");
            dash.DropForTest("gauge:CpuPower", id, 1, 0);
            Check(dash.GroupOfForTest("gauge:CpuPower") == id && Cells(dash.Placed(1400))["gauge:CpuPower"] == "1,0,1,1", "a second tile next to it");
            // close it: saved, and a tile dropped on a closed group goes under its others
            dash.SetCollapsedForTest(id, true);
            Check(Config.GroupCollapsed(cfg.groups[0]), "closing is saved");
            dash.DropForTest("gauge:GpuPower", id, 5, 0);
            Check(dash.GroupOfForTest("gauge:GpuPower") == id && Cells(dash.Placed(1400))["gauge:GpuPower"] == "0,1,1,1", "dropped on a closed group: under its other tiles: " + Cells(dash.Placed(1400))["gauge:GpuPower"]);
            dash.SetCollapsedForTest(id, false);
            Check(!Config.GroupCollapsed(cfg.groups[0]), "opening is saved");
            // saved and read back
            string file = Path.Combine(Path.GetTempPath(), "vitals-test-" + Guid.NewGuid().ToString("N") + ".json");
            cfg.Save(file);
            var back = Config.Load(file);
            File.Delete(file);
            Check(back.groups.Count == 1 && Config.GroupName(back.groups[0]) == "Temperatures" && Config.GroupOf(back.Layout[back.IndexOf("gauge:CpuTemp")]) == id, "groups and their tiles are kept in the settings file");
            // removing the group keeps its tiles, under the others
            var outside = Cells(dash.Placed(1400));
            dash.RemoveGroupForTest(id);
            var gone = Cells(dash.Placed(1400));
            Check(cfg.groups.Count == 0 && dash.GroupOfForTest("gauge:CpuTemp") == "" && gone.ContainsKey("gauge:CpuPower"), "removing a group keeps its tiles");
            int maxRow = 0;
            foreach (var kv in outside) if (dash.GroupOfForTest(kv.Key) == "" && kv.Key != "gauge:CpuTemp" && kv.Key != "gauge:CpuPower" && kv.Key != "gauge:GpuPower")
                { var a = kv.Value.Split(','); maxRow = Math.Max(maxRow, int.Parse(a[1]) + int.Parse(a[3])); }
            Check(int.Parse(gone["gauge:CpuTemp"].Split(',')[1]) >= maxRow && NoOverlap(dash.Placed(1400)), "they go under the other tiles, nothing overlaps");
            Check(Config.Entry("gauge:CpuLoad", 's', -1, -1, "g2") == "gauge:CpuLoad|s||g2" && Config.GroupOf("gauge:CpuLoad|s||g2") == "g2" && Config.SizeOf("gauge:CpuLoad|s||g2") == 's', "a group without a place reads back");
        }

        static Proc P(string name, int pid, float cpu) { return new Proc { Name = name, Pid = pid, Cpu = cpu, CreateTime = pid * 10, PrivateWs = 1000 * pid, Threads = 1 }; }

        static string Order(ProcessesView v)
        {
            var l = new List<string>();
            foreach (var r in v.RowsForTest()) if (!r.StartsWith("Section:")) l.Add(r.Substring(r.IndexOf(':') + 1));
            return string.Join(",", l.ToArray());
        }

        static void SteadyTests()
        {
            var cfg = new Config();
            var view = new ProcessesView(new Hub(cfg));
            var a = P("a.exe", 1, 50); var b = P("b.exe", 2, 10); var c = P("c.exe", 3, 5);
            view.TestSource = new List<Proc> { a, b, c };
            view.BuildForTest();
            Check(Order(view) == "a.exe,b.exe,c.exe", "live order follows CPU: " + Order(view));
            c.Cpu = 90; b.Cpu = 1;
            view.BuildForTest();
            Check(Order(view) == "c.exe,a.exe,b.exe", "and moves when CPU changes: " + Order(view));

            view.PointerForTest(true);
            a.Cpu = 99;
            view.BuildForTest();
            Check(Order(view) == "c.exe,a.exe,b.exe", "rows hold still while the pointer is on the list: " + Order(view));
            view.PointerForTest(false);
            view.BuildForTest();
            Check(Order(view) == "a.exe,c.exe,b.exe", "and sort again once it leaves: " + Order(view));

            cfg.procSteady = true;
            b.Cpu = 100; c.Cpu = 0;
            view.BuildForTest();
            Check(Order(view) == "a.exe,c.exe,b.exe", "Steady order keeps the places while CPU changes: " + Order(view));
            var d = P("d.exe", 4, 99);
            view.TestSource.Add(d);
            view.BuildForTest();
            Check(Order(view) == "a.exe,c.exe,b.exe,d.exe", "a new process goes to the end: " + Order(view));
            view.TestSource.Remove(c);
            view.BuildForTest();
            Check(Order(view) == "a.exe,b.exe,d.exe", "an ended one just leaves its place: " + Order(view));
            view.SortForTest(2); view.SortForTest(2);     // CPU heading clicked (twice: back to highest first)
            Check(Order(view) == "b.exe,d.exe,a.exe", "clicking a heading sorts again: " + Order(view));
            a.Cpu = 100;
            view.BuildForTest();
            Check(Order(view) == "b.exe,d.exe,a.exe", "and then holds that order: " + Order(view));
            var a2 = P("a.exe", 5, 80);
            view.TestSource.Add(a2);
            view.OpenGroupForTest("a.exe");
            Check(Order(view) == "b.exe,d.exe,a.exe×2,a.exe,a.exe", "a program that gets a second instance becomes a group in the same place: " + Order(view));
            var back = Config.FromJson(Json.Write(Json.Parse(cfgJson(cfg))));
            Check(back.procSteady, "Steady order is saved");
        }

        static string cfgJson(Config c)
        {
            string f = Path.Combine(Path.GetTempPath(), "vitals-steady-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
            c.Save(f);
            string t = File.ReadAllText(f);
            try { File.Delete(f); } catch { }
            return t;
        }

        static void LayoutFileTests()
        {
            var a = new Config();
            a.tiles.AddRange(new[] { "gauge:CpuLoad|b|0,0", "chart:net|w|2,0|g1", "sensor:lhm:/cpu/0/temperature/0|s|0,0|g1" });
            a.groups.Add(Config.Group("g1", "Temps", true));
            string json = a.LayoutJson();
            var b = new Config();
            string err = b.ApplyLayoutJson(json);
            Check(err == null && string.Join(";", b.tiles.ToArray()) == string.Join(";", a.tiles.ToArray()), "an exported layout imports with every tile and its place");
            Check(b.groups.Count == 1 && Config.GroupName(b.groups[0]) == "Temps" && Config.GroupCollapsed(b.groups[0]), "and its groups, closed ones closed");
            var c = new Config();
            Check(c.ApplyLayoutJson("{\"tiles\":[\"gauge:CpuLoad|e\"]}") == null && c.tiles[0] == "gauge:CpuLoad|x", "an old Expanded tile comes in as big wide");
            Check(c.ApplyLayoutJson("not json") != null && c.ApplyLayoutJson("{\"intervalMs\":1000}") != null && c.tiles[0] == "gauge:CpuLoad|x", "a file that isn't a layout is refused and changes nothing");
            b.ResetLayout();
            Check(b.groups.Count == 0 && b.Layout.Count == Config.DefaultTiles.Length && !b.Layout.Exists(t => t.StartsWith("sensor:")), "Reset puts the default tiles back and removes groups and pinned sensors");
        }

        static void ShownTests()
        {
            var cfg = new Config();
            var hub = new Hub(cfg);
            hub.Apply(Sample(), 0);
            var dash = new Dashboard(hub);
            dash.Placed(1400);
            var ids = dash.ShownIds();
            var cpu = hub.Pick(Role.CpuLoad);
            Check(ids.Count > 5 && cpu != null && ids.Contains(cpu.Id), "the CPU load gauge's sensor counts as shown (" + ids.Count + " sensors on the dashboard)");
            Sensor other = null;
            foreach (var x in hub.Sensors) if (!ids.Contains(x.Id) && x.Source == "lhm") { other = x; break; }
            Check(other != null, "some sensors aren't on the dashboard" + (other != null ? ": " + other.Name : ""));
            if (other == null) return;
            cfg.Pin(other.Id);
            dash.Placed(1400);
            Check(dash.ShownIds().Contains(other.Id), "a pinned sensor counts as shown");
            Check(hub.Track == null, "lookups aren't noted outside that check");
        }

        static void OnceTests()
        {
            var cfg = new Config();
            cfg.tiles.AddRange(new[] { "gauge:CpuLoad|s", "gauge:CpuClock|s", "gauge:MemLoad|s", "chart:cpu|w", "chart:clocks|w", "chart:power|w", "card:memory|w", "card:system|w" });
            var hub = new Hub(cfg);
            hub.Apply(Sample(), 0);
            var dash = new Dashboard(hub);
            dash.Placed(1400);
            var cpu = dash.LegendValuesForTest("chart:cpu");
            Check(!cpu.Contains("Load") && cpu.Contains("Temperature"), "the Processor chart leaves out the load the CPU gauge shows, keeps the temperature: " + string.Join(", ", cpu.ToArray()));
            var clocks = dash.LegendValuesForTest("chart:clocks");
            Check(!clocks.Contains("CPU") && clocks.Contains("GPU"), "the clock chart leaves out the CPU clock that has a gauge: " + string.Join(", ", clocks.ToArray()));
            var power = dash.LegendValuesForTest("chart:power");
            Check(power.Contains("CPU"), "with no power gauge, the power chart keeps its values: " + string.Join(", ", power.ToArray()));
            string sub = dash.GaugeSubForTest("gauge:CpuLoad", false);
            Check(sub.StartsWith("max"), "the CPU gauge doesn't repeat the clock the clock gauge shows: " + sub);
            Check(dash.GaugeSubForTest("gauge:MemLoad", false) == "", "the memory gauge doesn't repeat what Memory details lists");
            Check(dash.GaugeSubForTest("gauge:CpuClock", true) == "", "a gauge with room for lowest / average / highest drops its max line");
            Check(dash.GaugeSubForTest("gauge:CpuClock", false).StartsWith("max"), "a small gauge keeps it");

            // without the other tiles, everything is shown where it is
            var cfg2 = new Config();
            cfg2.tiles.AddRange(new[] { "gauge:CpuLoad|s", "chart:cpu|w" });
            var hub2 = new Hub(cfg2); hub2.Apply(Sample(), 0);
            var dash2 = new Dashboard(hub2); dash2.Placed(1400);
            Check(dash2.GaugeSubForTest("gauge:CpuLoad", false).Contains("GHz"), "on its own, the CPU gauge still shows the clock");
            Check(dash2.GaugeSubForTest("gauge:MemLoad", false) == null, "(no memory gauge on that dashboard)");
        }

        static void ColumnTests()
        {
            var cfg = new Config();
            cfg.groups.Add(Config.Group("g1", "Temps", false));
            cfg.groups.Add(Config.Group("g2", "Power", false));
            cfg.groups.Add(Config.Group("g3", "Disks", false));
            cfg.tiles.AddRange(new[] { "gauge:CpuTemp|s|0,0|g1", "gauge:GpuLoad|s|1,0|g1", "chart:cpu|b|0,1|g1", "gauge:CpuPower|s|0,0|g2", "gauge:MemLoad|s|0,0|g3" });
            var hub = new Hub(cfg); hub.Apply(Sample(), 0);
            var dash = new Dashboard(hub); dash.Placed(1400);
            Func<string, int[]> H = id => Array.ConvertAll(dash.HeaderForTest(id).Split(','), int.Parse);
            var a = H("g1"); var b = H("g2"); var c = H("g3");
            Check(a[1] == b[1] && b[1] == c[1] && a[0] < b[0] && b[0] < c[0], "an old layout stays as it was: three groups in a row");
            dash.PlaceGroupForTest("g3", "g2", 'b');
            b = H("g2"); c = H("g3");
            Check(c[0] == b[0] && c[1] > b[1], "dropped below a group, it goes under it in the same column: " + string.Join(",", Array.ConvertAll(b, x => x.ToString())) + " and " + string.Join(",", Array.ConvertAll(c, x => x.ToString())));
            Check(c[1] < H("g1")[1] + dash.GroupBottomForTest("g1") - H("g1")[1], "filling the room beside the tall group");
            Check(Config.GroupBelow(cfg.groups[2]) && !Config.GroupBelow(cfg.groups[1]), "and the settings say so: " + string.Join(" ; ", cfg.groups.ToArray()));
            dash.PlaceGroupForTest("g1", "g3", 'r');
            a = H("g1"); b = H("g2");
            Check(a[0] > b[0] && a[1] == b[1], "dropped beside a group, it gets a column of its own there");
            var copy = new Config(); copy.ApplyLayoutJson(cfg.LayoutJson());
            Check(string.Join(";", copy.groups.ToArray()) == string.Join(";", cfg.groups.ToArray()), "the columns go with an exported layout");
            var r = dash.GroupHeaderForTest("g2");
            Check(dash.GroupDropForTest("g1", new PointF(r.Left + 4, r.Y + 30)) == "g2:l" && dash.GroupDropForTest("g1", new PointF(r.X + r.Width / 2, dash.GroupBottomForTest("g2") - 4)) == "g2:b",
                "the mouse picks the side: near the left edge a column before it, low in the middle below it");
            dash.Placed(600);
            a = H("g1"); b = H("g2");
            Check(a[1] != b[1] || a[0] != b[0], "a narrow window wraps columns it can't fit");
        }

        static void FlowTests()
        {
            // a mixed group: small, wide, big, with an empty cell left on purpose at (3,0)
            var cfg = new Config();
            cfg.groups.Add(Config.Group("g1", "Mixed", false));
            cfg.tiles.AddRange(new[] { "gauge:CpuLoad|s|0,0|g1", "gauge:CpuTemp|s|1,0|g1", "gauge:MemLoad|s|2,0|g1", "chart:cpu|w|0,1|g1", "chart:mem|b|2,1|g1",
                "gauge:GpuLoad|s|0,2|g1", "gauge:CpuPower|s|1,2|g1", "chart:net|w|0,3|g1", "gauge:CpuClock|s|4,0|g1" });
            var hub = new Hub(cfg); hub.Apply(Sample(), 0);
            var dash = new Dashboard(hub); dash.Placed(1400);
            var start = dash.CellsForTest();
            Func<Dictionary<string, Point>, string> overlap = pl =>
            {
                var seen = new Dictionary<Point, string>();
                foreach (var kv in pl)
                {
                    var sz = dash.SizeForTest(kv.Key);
                    for (int x = 0; x < sz.X; x++) for (int y = 0; y < sz.Y; y++)
                    {
                        var q = new Point(kv.Value.X + x, kv.Value.Y + y);
                        if (seen.ContainsKey(q)) return kv.Key + " on " + seen[q];
                        seen[q] = kv.Key;
                    }
                }
                return null;
            };
            Func<Point, int> order = q => q.Y * 100 + q.X;
            bool noOverlap = true, onlyAfter = true, forward = true, again = true; string why = "";
            var path = new[] { new Point(0, 0), new Point(1, 0), new Point(2, 0), new Point(3, 0), new Point(0, 1), new Point(1, 2), new Point(2, 2), new Point(0, 3), new Point(3, 1) };
            foreach (var key in new[] { "gauge:CpuClock", "chart:cpu", "chart:mem" })
                foreach (var at in path)
                {
                    var pl = dash.RoomForTest(key, at.X, at.Y);
                    string o = overlap(pl); if (o != null) { noOverlap = false; why = key + " at " + at + ": " + o; }
                    foreach (var kv in pl)
                    {
                        if (kv.Key == key) continue;
                        var was = start[kv.Key];
                        if (kv.Value != was)
                        {
                            // it moved: something must have been put where it was (the dragged tile or a tile that slid there)
                            bool pushed = overlap(new Dictionary<string, Point> { { key, at }, { kv.Key, was } }) != null;
                            foreach (var other in pl) if (!pushed && other.Key != kv.Key && other.Key != key && other.Value != start[other.Key] && overlap(new Dictionary<string, Point> { { other.Key, other.Value }, { kv.Key, was } }) != null) pushed = true;
                            if (!pushed) { onlyAfter = false; why = kv.Key + " moved though nothing was put where it was (" + key + " at " + at + ")"; }
                        }
                        if (order(kv.Value) < order(was)) { forward = false; why = kv.Key + " moved back"; }
                    }
                    var pl2 = dash.RoomForTest(key, at.X, at.Y);
                    foreach (var kv in pl) if (pl2[kv.Key] != kv.Value) again = false;
                }
            Check(noOverlap, "along a drag path over mixed sizes, tiles never overlap " + why);
            Check(onlyAfter, "a tile moves only when something is put where it was " + (onlyAfter ? "" : why));
            Check(forward, "tiles only slide along in reading order, never back " + (forward ? "" : why));
            Check(again, "the same spot gives the same preview, worked out from where the drag began");
            var back = dash.RoomForTest("gauge:CpuClock", 4, 0);
            bool home = true; foreach (var kv in back) if (kv.Value != start[kv.Key]) home = false;
            Check(home, "moving back to where it started puts everything back");
            var small = dash.RoomForTest("gauge:CpuClock", 0, 0);
            Check(small["gauge:CpuLoad"] == new Point(1, 0) && small["gauge:MemLoad"] == new Point(3, 0) && small["chart:cpu"] == start["chart:cpu"],
                "a small tile put first: the row slides right into the empty cell, the rows below stay");
            var preview = dash.RoomForTest("chart:mem", 0, 0);
            dash.DropForTest("chart:mem", "g1", 0, 0);
            var after = dash.CellsForTest(); bool same = true; string diff = "";
            foreach (var kv in preview) if (after[kv.Key] != kv.Value) { same = false; diff += kv.Key + " " + kv.Value + "→" + after[kv.Key] + " "; }
            Check(same, "letting go puts every tile where the preview showed it " + diff);
        }

        static void WidenTests()
        {
            var cfg = new Config();
            cfg.groups.Add(Config.Group("g1", "CPU", false));
            cfg.groups.Add(Config.Group("g2", "Other", false));
            cfg.tiles.AddRange(new[] { "gauge:CpuLoad|s|0,0|g1", "gauge:CpuTemp|s|1,0|g1", "gauge:CpuClock|s|2,0|g1", "gauge:CpuPower|s|3,0|g1",
                "gauge:MemLoad|s|0,0|g2", "gauge:GpuLoad|s|1,0|g2", "gauge:GpuPower|s|0,1|g2" });
            var hub = new Hub(cfg); hub.Apply(Sample(), 0);
            var dash = new Dashboard(hub); dash.Width = 1600; dash.Height = 900; dash.CreateControl(); dash.Placed(1600);
            Func<string, int[]> H = id => Array.ConvertAll(dash.HeaderForTest(id).Split(','), int.Parse);
            int[] g1 = H("g1"), g2 = H("g2");
            Check(g1[1] == g2[1] && g2[0] > g1[0], "two groups side by side, the first 4 tiles wide");
            // a tile from the group beside it, put just past the first group's right edge
            string at = dash.DragForTest("gauge:GpuLoad", 3.75f, "g1", 0);
            Check(at == "g1:4,0", "a tile just past a group's right edge goes into that group, as a fifth column: " + at);
            int[] g2mid = H("g2");
            Check(g2mid[0] > g2[0], "while it's held there, the group beside it moves over: " + g2[0] + " → " + g2mid[0]);
            dash.EndDragForTest(true);
            var cells = dash.CellsForTest();
            Check(cells["gauge:GpuLoad"] == new Point(4, 0) && dash.GroupOfForTest("gauge:GpuLoad") == "g1", "let go, it stays there: 5 tiles in a row");
            Check(H("g1")[2] > g1[2] && H("g2")[0] == g2mid[0], "the group is wider, and the one beside it is where the preview showed it");
            // a tile from inside the group, into the empty space far right of both groups
            at = dash.DragForTest("gauge:CpuLoad", 5.4f, "g1", 0);
            Check(at.StartsWith("g2:"), "a tile whose left edge is on the next group goes into that group: " + at);
            dash.EndDragForTest(false);
            Check(dash.CellsForTest()["gauge:CpuLoad"] == new Point(0, 0), "Esc puts it back");
            dash.Placed(700);
            Check(H("g2")[1] > H("g1")[1], "a window too narrow for both moves the second group to the next row");
        }

        static void FitTests()
        {
            var cfg = new Config();
            cfg.groups.Add(Config.Group("g1", "A rather long name for one tile", false));
            cfg.groups.Add(Config.Group("g2", "Four", false));
            cfg.groups.Add(Config.Group("g3", "One under", false, true));
            cfg.groups.Add(Config.Group("g4", "Right", false));
            cfg.tiles.AddRange(new[] { "gauge:CpuLoad|s|0,0|g1", "gauge:CpuTemp|s|0,0|g2", "gauge:CpuClock|s|1,0|g2", "gauge:CpuPower|s|2,0|g2", "gauge:MemLoad|s|3,0|g2",
                "gauge:GpuLoad|s|2,0|g3", "gauge:GpuPower|s|0,0|g4" });
            var hub = new Hub(cfg); hub.Apply(Sample(), 0);
            var dash = new Dashboard(hub); dash.Width = 1600; dash.Height = 900; dash.CreateControl(); dash.Placed(1600);
            Func<string, int[]> H = id => Array.ConvertAll(dash.HeaderForTest(id).Split(','), int.Parse);
            int[] g1 = H("g1"), g2 = H("g2"), g3 = H("g3"), g4 = H("g4");
            Check(Math.Abs(g1[2] - g2[2] / 4) < 20, "a one-tile group with a long name is one tile wide: " + g1[2] + " of " + g2[2]);
            Check(g3[0] == g2[0] && g3[2] < g2[2] / 2, "a group stacked under a wider one keeps its own width: " + g3[2] + " under " + g2[2]);
            Check(g4[0] > g2[0] + g2[2], "the next column starts after the widest group in the column");
            Check(Math.Abs(dash.TileRectForTest("gauge:GpuLoad").X - g3[0]) < 2, "empty columns at a group's left edge don't count: its tile starts at the group's edge");
            string at = dash.DragForTest("gauge:GpuPower", (g3[0] + g3[2] - 24) / (float)(g2[2] / 4.0) + 0.2f, "g3", 0);
            Check(at.StartsWith("g3:"), "a tile just past a narrow stacked group's edge widens that group: " + at);
            dash.EndDragForTest(true);
            var cells = dash.CellsForTest();
            Check(cells["gauge:GpuLoad"] == new Point(0, 0) && cells["gauge:GpuPower"] == new Point(1, 0), "and the saved columns start at 0: " + cells["gauge:GpuLoad"] + " " + cells["gauge:GpuPower"]);
        }

        static void ScaleGapTests()
        {
            // Mike's case: two groups side by side, Scale to window on Width, the second moved beneath the first, then a resize
            var cfg = new Config { scaleMode = 1, scaleCols = 8 };
            cfg.groups.Add(Config.Group("g1", "CPU", false));
            cfg.groups.Add(Config.Group("g2", "Other", false));
            cfg.tiles.AddRange(new[] { "gauge:CpuLoad|s|0,0|g1", "gauge:CpuTemp|s|1,0|g1", "gauge:CpuClock|s|2,0|g1", "gauge:CpuPower|s|3,0|g1",
                "gauge:MemLoad|s|0,0|g2", "gauge:GpuLoad|s|1,0|g2", "gauge:GpuPower|s|2,0|g2", "gauge:Battery|s|3,0|g2" });
            var hub = new Hub(cfg); hub.Apply(Sample(), 0);
            var dash = new Dashboard(hub); dash.Width = 1600; dash.Height = 900; dash.CreateControl(); dash.Placed(1600);
            Func<float> gapRight = () => 1600 - dash.TilesRightForTest;
            Check(gapRight() < 60, "side by side, the two groups fill the width: " + (int)gapRight() + " px left on the right");
            dash.PlaceGroupForTest("g2", "g1", 'b');
            dash.Placed(1600);
            Check(gapRight() < 60, "moved beneath, the tiles still fill the width (no gap where the group was): " + (int)gapRight() + " px");
            dash.Placed(1100);
            Check(1100 - dash.TilesRightForTest < 60 && Config.GroupBelow(cfg.groups[1]), "after a resize too, and the group stays beneath: " + (int)(1100 - dash.TilesRightForTest) + " px");
            dash.PlaceGroupForTest("g2", "g1", 'r');
            dash.Placed(1100);
            int[] a1 = Array.ConvertAll(dash.HeaderForTest("g1").Split(','), int.Parse), a2 = Array.ConvertAll(dash.HeaderForTest("g2").Split(','), int.Parse);
            Check(a1[1] == a2[1] && 1100 - dash.TilesRightForTest < 60, "moved back beside it, both fit side by side again, smaller");
            string at = dash.DragForTest("gauge:Battery", (a2[0] + a2[2] - 18) / (float)(a1[2] / 4.0) - 0.4f, "g2", 0);
            dash.EndDragForTest(true);
            Check(dash.CellsForTest()["gauge:Battery"].X >= 3 && at.StartsWith("g2:"), "a tile dragged past the right edge still adds a column: " + at);
        }

        static void ScaleTests()
        {
            var cfg = new Config();
            cfg.groups.Add(Config.Group("g1", "Temps", false));
            cfg.groups.Add(Config.Group("g2", "Power", false));
            cfg.tiles.AddRange(new[] { "gauge:CpuLoad|s|0,0", "gauge:CpuTemp|s|0,0|g1", "gauge:GpuLoad|s|1,0|g1", "gauge:CpuPower|s|0,0|g2", "gauge:MemLoad|s|0,0" });
            var hub = new Hub(cfg);
            hub.Apply(Sample(), 0);
            var dash = new Dashboard(hub);
            dash.Placed(1400);
            string a = dash.HeaderForTest("g1"), b = dash.HeaderForTest("g2");
            Check(a.Split(',')[1] == b.Split(',')[1] && int.Parse(b.Split(',')[0]) > int.Parse(a.Split(',')[0]), "two small groups sit side by side: " + a + " and " + b);
            Check(int.Parse(a.Split(',')[2]) < 1400 / 2, "each only as wide as its tiles and its name");
            // a group as wide as the window goes on a line of its own
            cfg.tiles.Add("gauge:GpuPower|s|7,0|g1");
            dash.Placed(1400);
            a = dash.HeaderForTest("g1"); b = dash.HeaderForTest("g2");
            Check(int.Parse(b.Split(',')[1]) > int.Parse(a.Split(',')[1]), "a group that doesn't fit beside another goes under it: " + a + " and " + b);

            // scaling: the same columns at any width, drawn bigger or smaller
            dash.Placed(1400);
            int colsOff = dash.ColumnsForTest;
            dash.Placed(700);
            Check(dash.ColumnsForTest < colsOff && Math.Abs(dash.ScaleForTest - 1) < 1e-6, "off: a narrower window gets fewer columns (" + colsOff + " → " + dash.ColumnsForTest + ")");
            cfg.scaleMode = 1; cfg.scaleCols = 0;
            dash.Placed(1400);
            int fixedCols = cfg.scaleCols;
            Check(fixedCols == colsOff, "turning it on keeps the columns the window has (" + fixedCols + ")");
            var at1400 = dash.Placed(1400); int cols1400 = dash.ColumnsForTest;
            var at700 = dash.Placed(700);
            Check(string.Join(" ", at1400.ToArray()) == string.Join(" ", at700.ToArray()) && dash.ColumnsForTest == cols1400, "Width: every tile keeps its place at half the width");
            Check(dash.ScaleForTest < 0.6f && dash.ScaleForTest > 0.4f, "and is drawn about half the size (" + dash.ScaleForTest.ToString("0.00") + ")");
            cfg.scaleMode = 2;
            dash.Height = 300;
            dash.Placed(1400);
            Check(dash.ScaleForTest * dash.ContentHeightForTest <= 301, "Window: the whole dashboard fits the window's height (" + dash.ScaleForTest.ToString("0.00") + ")");

            // the web page's picture: the same dashboard as a window of the browser's size
            cfg.scaleMode = 0;
            using (var pic = dash.Snapshot(1200, 700, 1f))
                Check(pic.Width == 1200 && pic.Height > 300, "the web page's picture is the browser's width and the dashboard's height (" + pic.Width + "×" + pic.Height + ")");
            using (var pic2 = dash.Snapshot(600, 700, 2f))
                Check(pic2.Width == 1200, "drawn at the screen's pixel density (600 wide at 2×: " + pic2.Width + ")");
            Check(cfg.scaleCols == fixedCols, "a picture doesn't change the settings");

            // a phone: the PC's scale setting would shrink everything, so the page gets its own columns
            cfg.scaleMode = 1;
            using (var pic = dash.Snapshot(1400, 800, 1f))
                Check(dash.ColumnsForTest == fixedCols, "a wide browser keeps the PC's Width setting (" + dash.ColumnsForTest + " columns)");
            using (var pic = dash.Snapshot(390, 844, 3f))
            {
                Check(dash.ColumnsForTest == 2 && dash.ScaleForTest >= 0.85f, "a phone upright gets 2 full-size columns (" + dash.ColumnsForTest + ", " + dash.ScaleForTest.ToString("0.00") + "×)");
                Check((long)pic.Width * pic.Height <= 8100000 && pic.Width >= 390 * 2, "a long phone picture stays near 8 million pixels (" + pic.Width + "×" + pic.Height + ")");
            }
            Theme.K = 1.5f;     // a PC at 150 % display scaling: the phone's picture is the same
            using (var pic = dash.Snapshot(390, 844, 3f))
                Check(dash.ColumnsForTest == 2 && Math.Abs(dash.CellWidthForTest - 171) < 2 && Theme.K == 1.5f, "the PC's display scaling doesn't enlarge it (cells " + dash.CellWidthForTest.ToString("0") + " px)");
            Theme.K = 1f;
            using (var pic = dash.Snapshot(844, 390, 3f))
                Check(dash.ColumnsForTest == 4 && dash.ScaleForTest >= 0.99f, "sideways it gets 4 full-width columns (" + dash.ColumnsForTest + ")");
            foreach (var wh in new[] { new[] { 360, 692 }, new[] { 430, 880 }, new[] { 740, 316 }, new[] { 932, 386 } })
                using (var pic = dash.Snapshot(wh[0], wh[1], 1f))
                    Check(dash.ColumnsForTest % 2 == 0 && Math.Abs(dash.ScaleForTest - 1) < 0.01f && pic.Width == wh[0], wh[0] + "×" + wh[1] + ": " + dash.ColumnsForTest + " columns across the whole width");
            cfg.scaleMode = 2;
            using (var pic = dash.Snapshot(390, 844, 2f))
                Check(dash.ColumnsForTest == 2 && pic.Height > 844 * 2, "Window on a phone scrolls instead of shrinking to fit");
            Check(cfg.scaleCols == fixedCols && cfg.scaleMode == 2, "and the settings stay as they were");
            cfg.scaleMode = 0;
        }

        static void TrayTests()
        {
            if (Type.GetType("Mono.Runtime") != null) { Console.WriteLine("         (Windows only)"); return; }
            var cfg = new Config { minimizeToTray = true, autoUpdateCheck = false };
            using (var hub = new Hub(cfg))
            using (var f = new MainForm(hub, null))
            {
                f.Show();
                for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
                f.WindowState = FormWindowState.Minimized;
                for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
                Check(f.InTray && !f.Visible, "minimizing hides the window and shows the tray icon");
                f.FromTray();
                for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
                Check(!f.InTray && f.Visible && f.WindowState != FormWindowState.Minimized, "the tray icon brings it back");
                cfg.minimizeToTray = false;
                f.WindowState = FormWindowState.Minimized;
                for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
                Check(!f.InTray && f.Visible, "with the setting off, it minimizes to the taskbar as usual");
                f.WindowState = FormWindowState.Normal;
                for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
                var before = f.Bounds;
                f.SetDash(true);
                for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
                Check(f.DashMode && f.FormBorderStyle == FormBorderStyle.None && f.Bounds == Screen.FromControl(f).Bounds, "Dash mode covers the whole screen");
                f.SetDash(false);
                for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
                Check(!f.DashMode && f.FormBorderStyle == FormBorderStyle.Sizable && f.Bounds == before, "and gives the window back as it was");
                f.Close();
            }
        }

        static void ProcessGroupTests()
        {
            var started = new List<Process>();
            using (var form = new Form { Text = "Vitals test window", ShowInTaskbar = true, Width = 300, Height = 200 })
            {
                try
                {
                    for (int i = 0; i < 3; i++)
                        started.Add(Process.Start(new ProcessStartInfo("ping.exe", "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true }));
                    form.Show();
                    for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
                    var view = new ProcessesView(new Hub(new Config()));
                    view.RefreshForTest();
                    var rows = view.RowsForTest();
                    int apps = rows.IndexOf("Section:Apps"), bg = rows.IndexOf("Section:Background processes");
                    Check(apps == 0 && bg > apps, "Apps first, then Background processes (" + apps + ", " + bg + ")");
                    int me = rows.FindIndex(r => r.StartsWith("Proc:Tests") || r.StartsWith("Group:Tests"));
                    Check(me > apps && me < bg, "this test, which has a window, is under Apps");
                    int ping = rows.FindIndex(r => r.StartsWith("Group:PING.EXE×", StringComparison.OrdinalIgnoreCase));
                    Check(ping > bg, "three ping.exe are one group under Background processes: " + (ping >= 0 ? rows[ping] : "-"));
                    Check(ping >= 0 && int.Parse(rows[ping].Substring(rows[ping].IndexOf('×') + 1)) >= 3, "with all three in it");
                    Check(!rows.Exists(r => r.StartsWith("Proc:PING.EXE", StringComparison.OrdinalIgnoreCase)), "the instances are hidden until the group is opened");
                    view.OpenGroupForTest("ping.exe");
                    rows = view.RowsForTest();
                    Check(rows.FindAll(r => r.StartsWith("Proc:PING.EXE", StringComparison.OrdinalIgnoreCase)).Count >= 3, "opening the group shows each one");
                }
                finally
                {
                    foreach (var p in started) try { if (!p.HasExited) p.Kill(); } catch { }
                }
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
            cfg.Pin("lhm:/lpc/nct6798d/0/voltage/1");
            cfg.Pin("lhm:/gpu-nvidia/0/temperature/2");
            cfg.Pin("lhm:/amdcpu/0/power/0");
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
                    list.Add(W("sys/handles", "Handles", "win/system", "Windows · System", HardwareKind.Windows, SensorType.Count, 98412));
                    list.Add(new Reading { Id = "win:sys/powerplan", Name = "Power plan", HardwareId = "win/system", HardwareName = "Windows · System", Group = "Windows", Kind = HardwareKind.Windows, Type = SensorType.Other, Value = float.NaN, Text = "Balanced", Source = "win" });
                    list.Add(W("mem/commit", "Committed", "win/memory", "Windows · Memory", HardwareKind.Memory, SensorType.Bytes, 21.4e9));
                    list.Add(W("mem/commitlimit", "Commit limit", "win/memory", "Windows · Memory", HardwareKind.Memory, SensorType.Bytes, 39.1e9));
                    list.Add(W("mem/cached", "Cached", "win/memory", "Windows · Memory", HardwareKind.Memory, SensorType.Bytes, 9.8e9));
                    list.Add(W("mem/kernel", "Kernel", "win/memory", "Windows · Memory", HardwareKind.Memory, SensorType.Bytes, 1.1e9));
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
            Shoot(hub, outDir, "dashboard-hover-chart", new Size(1440, 940), 0, null, f => f.OpenTileForPreview("chart:net"));
            Shoot(hub, outDir, "dashboard-hover-gauge", new Size(1440, 940), 0, null, f => f.OpenTileForPreview("gauge:CpuTemp"));
            // the bigger sizes: big and big wide
            var keep = new List<string>(cfg.Layout);
            cfg.Layout[cfg.IndexOf("chart:net")] = "chart:net|x";
            cfg.Layout[cfg.IndexOf("gauge:CpuTemp")] = "gauge:CpuTemp|b";
            cfg.Layout[cfg.IndexOf("chart:gpu")] = "chart:gpu|x";
            Shoot(hub, outDir, "dashboard-sizes", new Size(1440, 1480), 0, null);
            cfg.tiles = new List<string>();
            foreach (var k in new[] { "card:threads", "card:coreclocks", "card:fans", "card:drives", "card:health", "card:nics", "card:memory", "card:system",
                                      "chart:cpu", "chart:net", "chart:disk", "chart:power", "gauge:CpuLoad", "gauge:GpuTemp", "sensor:lhm:/gpu-nvidia/0/temperature/2" })
                cfg.tiles.Add(k + "|s");
            Shoot(hub, outDir, "dashboard-small-tiles", new Size(1440, 700), 0, null);
            cfg.tiles = keep;
            // groups: two named groups, one closed
            string gTemps = cfg.NewGroup("Temperatures"), gNet = cfg.NewGroup("Network and disks");
            var grouped = new List<string>(keep);
            for (int i = 0; i < grouped.Count; i++)
            {
                string k = Config.KeyOf(grouped[i]);
                if (k == "gauge:CpuTemp") grouped[i] = Config.Entry(k, 's', 0, 0, gTemps);
                else if (k == "gauge:GpuTemp") grouped[i] = Config.Entry(k, 's', 1, 0, gTemps);
                else if (k == "card:fans") grouped[i] = Config.Entry(k, 'w', 2, 0, gTemps);
                else if (k == "chart:net") grouped[i] = Config.Entry(k, 'w', 0, 0, gNet);
                else if (k == "chart:disk") grouped[i] = Config.Entry(k, 'w', 2, 0, gNet);
            }
            cfg.tiles = grouped;
            cfg.groups[1] = Config.Group(gNet, "Network and disks", false);
            Shoot(hub, outDir, "dashboard-groups", new Size(1440, 1480), 0, null);
            cfg.tiles = keep; cfg.groups.Clear();
            // scaled to a smaller window: the 8 columns of a wide window, drawn smaller
            cfg.scaleMode = 1; cfg.scaleCols = 8;
            Shoot(hub, outDir, "dashboard-scaled", new Size(900, 700), 0, null);
            cfg.scaleMode = 0; cfg.scaleCols = 0;
            // who is signed in to the build machine, read for real
            List<UserSession> who;
            using (var ps = new ProcSampler()) { ps.Sample(); System.Threading.Thread.Sleep(500); ps.Sample(); who = Sessions.Read(ps.List); }
            Console.WriteLine("Signed-in sessions on this machine: " + who.Count);
            foreach (var u in who) Console.WriteLine("  session " + u.Id + ": " + (u.Remote ? "remote" : "at the PC") + ", " + u.State + ", CPU " + u.Cpu.ToString("0.0") + " %, memory " + (u.Mem / 1048576).ToString("0") + " MB");
            var ctl = Controls.Parse("{\"actions\":false,\"sessions\":" + Sessions.Json(who) + "}");
            typeof(Hub).GetProperty("Controls").SetValue(hub, ctl, null);
            var keepT = cfg.tiles;
            cfg.tiles = new List<string> { "card:users|w|0,0", "card:users|s|4,0", "gauge:CpuLoad|s|6,0", "gauge:CpuTemp|s|0,1", "chart:cpu|w|2,1" };
            Shoot(hub, outDir, "dashboard-users", new Size(1440, 520), 0, null);
            cfg.tiles = keepT;
            // the other color levels
            Theme.Apply(0); Shoot(hub, outDir, "dashboard-near-black", new Size(1440, 940), 0, null);
            Theme.Apply(3); Shoot(hub, outDir, "dashboard-light", new Size(1440, 940), 0, null);
            Theme.Apply(1);
            Shoot(hub, outDir, "processes", new Size(1440, 940), 2, null);
            Shoot(hub, outDir, "settings", new Size(1100, 940), 3, null);
            Shoot(hub, outDir, "settings-full", new Size(1100, 3600), 3, null);

            // the laptop from a real laptop's data.json (integrated graphics, battery): no tile for what it doesn't report
            var hubL = new Hub(new Config { intervalMs = 1000, historyMinutes = 15, chartSeconds = 300, autoUpdateCheck = false });
            var lap = Sample();
            for (int t = 0; t < 300; t++)
            {
                var l = new List<Reading>();
                foreach (var b in lap) { var r = Clone(b); if (r.Type == SensorType.Load && !float.IsNaN(r.Value)) r.Value = (float)Math.Max(0, Math.Min(100, r.Value + 10 * Math.Sin(t / 7.0) + rnd.NextDouble() * 6)); l.Add(r); }
                hubL.Apply(l, t);
            }
            typeof(LhmClient).GetProperty("Connected").SetValue(hubL.Lhm, true, null);
            Shoot(hubL, outDir, "laptop-dashboard", new Size(1440, 1100), 0, null);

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
            if (File.Exists(App.ErrorLog)) { Console.WriteLine("Drawing errors (error.log):"); Console.WriteLine(File.ReadAllText(App.ErrorLog)); return 1; }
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
        static void Shoot(Hub hub, string dir, string name, Size size, int page, Sensor select, Action<MainForm> before = null)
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
                if (before != null) { before(f); for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(15); } }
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
