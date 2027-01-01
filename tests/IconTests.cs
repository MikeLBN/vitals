// Vitals tests: the Fluent UI System Icons parse and fill their 20 by 20 box.
using System;
using System.Drawing;

namespace Vitals
{
    static partial class TestMain
    {
        /// <summary>Every setting survives saving and loading (v1.0.34 forgot the color level).</summary>
        static void ConfigRoundTripTests()
        {
            var a = new Config();
            var odd = new System.Collections.Generic.Dictionary<string, int> { { "intervalMs", 2000 }, { "historyMinutes", 15 }, { "chartSeconds", 600 }, { "sharePort", 9090 },
                { "scaleMode", 2 }, { "scaleCols", 6 }, { "themeLevel", 3 }, { "winX", 120 }, { "winY", 80 }, { "winW", 1300 }, { "winH", 900 } };
            var fields = typeof(Config).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            foreach (var f in fields)
            {
                if (f.FieldType == typeof(bool)) f.SetValue(a, !(bool)f.GetValue(a));
                else if (f.FieldType == typeof(int)) f.SetValue(a, odd.ContainsKey(f.Name) ? odd[f.Name] : 7);
                else if (f.FieldType == typeof(string)) f.SetValue(a, f.Name == "lhmUrl" ? "http://10.0.0.5:8085" : "x-" + f.Name);
                else if (f.FieldType == typeof(System.Collections.Generic.List<string>)) f.SetValue(a, new System.Collections.Generic.List<string> { f.Name == "groups" ? "g1|Group|0" : "chart:cpu|w" });
            }
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vitals-roundtrip.json");
            a.Save(path);
            var b = Config.FromJson(System.IO.File.ReadAllText(path));
            System.IO.File.Delete(path);
            var lost = new System.Collections.Generic.List<string>();
            foreach (var f in fields)
            {
                object x = f.GetValue(a), y = f.GetValue(b);
                bool same = x is System.Collections.Generic.List<string> ? string.Join(";", ((System.Collections.Generic.List<string>)x).ToArray()) == string.Join(";", ((System.Collections.Generic.List<string>)y).ToArray()) : Equals(x, y);
                if (!same) lost.Add(f.Name);
            }
            Check(lost.Count == 0, "every setting is saved and loaded" + (lost.Count > 0 ? "; lost: " + string.Join(", ", lost.ToArray()) : " (" + fields.Length + " of them, color level included)"));
        }

        /// <summary>Two drives as readings: C: on disk 0 and D: on disk 1, with each disk's speed.</summary>
        static System.Collections.Generic.List<Reading> TwoDrives(double t)
        {
            var l = new System.Collections.Generic.List<Reading>();
            l.Add(W("drive/C/used", "Used space", "win/drive/C", "Windows · Drive C: (Windows)", HardwareKind.Storage, SensorType.Load, 71.2));
            l.Add(W("drive/C/free", "Free", "win/drive/C", "Windows · Drive C: (Windows)", HardwareKind.Storage, SensorType.Bytes, 286e9));
            l.Add(W("drive/C/total", "Size", "win/drive/C", "Windows · Drive C: (Windows)", HardwareKind.Storage, SensorType.Bytes, 1000e9));
            l.Add(W("drive/D/used", "Used space", "win/drive/D", "Windows · Drive D: (Games)", HardwareKind.Storage, SensorType.Load, 93.4));
            l.Add(W("drive/D/free", "Free", "win/drive/D", "Windows · Drive D: (Games)", HardwareKind.Storage, SensorType.Bytes, 132e9));
            l.Add(W("drive/D/total", "Size", "win/drive/D", "Windows · Drive D: (Games)", HardwareKind.Storage, SensorType.Bytes, 2000e9));
            double a = Math.Abs(Math.Sin(t / 9)), b = Math.Abs(Math.Cos(t / 13));
            l.Add(W("disk/0/read", "Read speed", "win/disk/0", "Windows · Disk 0 (C:)", HardwareKind.Storage, SensorType.Throughput, 80e6 * a * a));
            l.Add(W("disk/0/write", "Write speed", "win/disk/0", "Windows · Disk 0 (C:)", HardwareKind.Storage, SensorType.Throughput, 30e6 * b));
            l.Add(W("disk/1/read", "Read speed", "win/disk/1", "Windows · Disk 1 (D:)", HardwareKind.Storage, SensorType.Throughput, 200e6 * b * b));
            l.Add(W("disk/1/write", "Write speed", "win/disk/1", "Windows · Disk 1 (D:)", HardwareKind.Storage, SensorType.Throughput, 5e6 * a));
            l.Add(W("disk/read", "Read speed", "win/disk", "Windows · Disks", HardwareKind.Storage, SensorType.Throughput, 80e6 * a * a + 200e6 * b * b));
            l.Add(W("disk/write", "Write speed", "win/disk", "Windows · Disks", HardwareKind.Storage, SensorType.Throughput, 30e6 * b + 5e6 * a));
            return l;
        }

        static System.Collections.Generic.List<Proc> SomeProcs()
        {
            return new System.Collections.Generic.List<Proc> {
                new Proc { Pid = 10, Name = "browser", Cpu = 6.5f, PrivateWs = 420L << 20 }, new Proc { Pid = 11, Name = "browser", Cpu = 3f, PrivateWs = 380L << 20 },
                new Proc { Pid = 12, Name = "browser", Cpu = 1.2f, PrivateWs = 210L << 20 }, new Proc { Pid = 20, Name = "game", Cpu = 21.4f, PrivateWs = 3100L << 20 },
                new Proc { Pid = 30, Name = "music", Cpu = 0.8f, PrivateWs = 160L << 20 }, new Proc { Pid = 40, Name = "editor", Cpu = 2.1f, PrivateWs = 640L << 20 },
                new Proc { Pid = 50, Name = "backup", Cpu = 4.4f, PrivateWs = 90L << 20 }, new Proc { Pid = 60, Name = "explorer", Cpu = 0.4f, PrivateWs = 120L << 20 },
                new Proc { Pid = 70, Name = "chat", Cpu = 0.9f, PrivateWs = 330L << 20 }, new Proc { Pid = 80, Name = "antivirus", Cpu = 1.6f, PrivateWs = 280L << 20 } };
        }

        /// <summary>Each tile's own settings, the same card several times, and Top processes.</summary>
        static void CardTests()
        {
            var cfg = new Config { autoUpdateCheck = false };
            var hub = new Hub(cfg);
            for (int i = 0; i < 5; i++) hub.Apply(TwoDrives(i), i);
            var d = new Dashboard(hub); d.Width = 1440; d.Height = 900; d.CreateControl();
            Check(hub.DiskEach.Count == 2, "each disk's own read speed is a reading: " + hub.DiskEach.Count);
            d.AddForTest("card:drives"); d.AddForTest("card:drives");
            Check(cfg.IndexOf("card:drives") >= 0 && cfg.IndexOf("card:drives#2") >= 0, "Add tile offers a placed card again, as a second copy");
            Check(d.ShowsForTest("card:drives") && d.ShowsForTest("card:drives#2"), "both copies show");
            var inst = d.InstancesOf("card:drives", "card:drives");
            Check(inst.Count == 2 && inst[0].Value.StartsWith("C:"), "its settings list the drives: " + string.Join(", ", inst.ConvertAll(x => x.Value).ToArray()));
            cfg.SetHidden("card:drives", "win:drive/D/used", true);
            cfg.SetHidden("card:drives#2", "win:drive/C/used", true);
            cfg.SetOpt("card:drives#2", "name", "Games");
            Check(cfg.IsHidden("card:drives", "win:drive/D/used") && !cfg.IsHidden("card:drives#2", "win:drive/D/used"), "each copy leaves out its own drive");
            using (var b = new Bitmap(1440, 900)) d.DrawToBitmap(b, new Rectangle(0, 0, 1440, 900));
            Check(d.ShowsForTest("card:drives") && d.ShowsForTest("card:drives#2"), "and still shows (each reading once doesn't blank a copy)");
            var c2 = new Config(); c2.ApplyLayoutJson(cfg.LayoutJson());
            Check(c2.IsHidden("card:drives#2", "win:drive/C/used") && c2.Opt("card:drives#2", "name") == "Games" && c2.IndexOf("card:drives#2") >= 0, "copies and their settings go with an exported layout");
            Check(d.InstancesOf("chart:disk", "chart:disk").Exists(x => x.Key == "inst:win/disk/1"), "the Disks chart can show some disks only");
            Check(d.AddableForTest("card:top"), "Add tile > Cards offers Top processes before anything was read");
            typeof(Hub).GetProperty("Procs").SetValue(hub, SomeProcs(), null);
            var top = Dashboard.TopForTest(hub, false);
            Check(top[0].Key == "game" && top[1].Key == "browser" && top[1].Value[2] == 3, "Top processes groups same names, busiest first");
            Check(Dashboard.TopForTest(hub, true)[0].Key == "game" && Math.Abs(top[1].Value[0] - 10.7) < 0.01, "and orders by memory when set");
            cfg.ResetLayout();
            Check(cfg.cardOpts.Count == 0 && cfg.IndexOf("card:drives#2") < 0, "Reset layout clears the copies and their settings");
        }

        /// <summary>The banner offers to open Libre Hardware Monitor when it isn't running and its file is known.</summary>
        static void LhmOfferTests()
        {
            Check(!LhmUpdate.Open(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "no-such-folder", "LibreHardwareMonitor.exe")), "a file that isn't there isn't started, and nothing is shown");
            var cfg = new Config { autoUpdateCheck = false };
            var d = new Dashboard(new Hub(cfg)); d.Width = 1200; d.Height = 600; d.CreateControl();
            using (var b = new Bitmap(1200, 600)) d.DrawToBitmap(b, new Rectangle(0, 0, 1200, 600));
            Check(!d.OffersLhmForTest, "no Open button while it isn't known where it lives");
            d.OfferLhmForTest(@"C:\Tools\LHM\LibreHardwareMonitor.exe");
            using (var b = new Bitmap(1200, 600)) d.DrawToBitmap(b, new Rectangle(0, 0, 1200, 600));
            Check(d.OffersLhmForTest, "an Open button once it is");
        }

        /// <summary>Live tiles: small gauges turn to their history; tiles with nothing more to show don't.</summary>
        static void LiveTileTests()
        {
            var cfg = new Config();
            Check(cfg.liveTiles, "live tiles are on by default");
            cfg.tiles.Clear(); cfg.tiles.AddRange(new[] { "gauge:CpuLoad|s|0,0", "gauge:MemLoad|b|1,0", "chart:cpu|w|0,2" });
            var hub = new Hub(cfg); for (int i = 0; i < 5; i++) hub.Apply(Sample(), i);
            var d = new Dashboard(hub); d.Width = 1200; d.Height = 700; d.CreateControl();
            using (var b = new Bitmap(1200, 700)) d.DrawToBitmap(b, new Rectangle(0, 0, 1200, 700));
            Check(d.CanTurnForTest("gauge:CpuLoad"), "a small gauge turns to its history");
            Check(!d.CanTurnForTest("gauge:MemLoad") && !d.CanTurnForTest("chart:cpu"), "a big gauge and a chart already show theirs, so they don't");
            d.FlipForTest("gauge:CpuLoad", 0.5f);
            using (var b = new Bitmap(1200, 700)) d.DrawToBitmap(b, new Rectangle(0, 0, 1200, 700));
            Check(true, "a tile half turned draws without error");
        }

        static void UserTileTests()
        {
            // on this PC: Add tile offers Users before any session was read, and once added the tile shows and fills
            var cfg = new Config { autoUpdateCheck = false };
            var hub = new Hub(cfg);
            var d = new Dashboard(hub); d.Width = 1440; d.Height = 900; d.CreateControl();
            Check(cfg.IndexOf("card:users") < 0 && !d.ShowsForTest("card:users"), "the default layout has no Users tile");
            Check(d.AddableForTest("card:users"), "Add tile > Cards offers Users before anything was read");
            Check(d.AddableForTest("chart:ping") && d.AddableForTest("ctl:fps"), "and latency and FPS, read on demand too");
            d.AddForTest("card:users");
            Check(d.ShowsForTest("card:users"), "added, the Users tile shows at once");
            using (var b = new System.Drawing.Bitmap(1440, 900)) d.DrawToBitmap(b, new System.Drawing.Rectangle(0, 0, 1440, 900));   // empty: title only, no error
            Check(hub.WantUsers, "and sessions are read from then on");
            System.Collections.Generic.List<UserSession> who;
            using (var ps = new ProcSampler()) { ps.Sample(); System.Threading.Thread.Sleep(300); ps.Sample(); who = Sessions.Read(ps.List); }
            Check(who.Exists(u => u.User == Environment.UserName || u.User.EndsWith("\\" + Environment.UserName)), "the user name reads right: " + string.Join(", ", who.ConvertAll(u => u.User).ToArray()) + " (Windows says " + Environment.UserName + ")");
            typeof(Hub).GetProperty("Controls").SetValue(hub, Controls.Parse("{\"actions\":false,\"sessions\":" + Sessions.Json(who) + "}"), null);
            Check(d.ShowsForTest("card:users") && hub.Controls.Sessions.Count == who.Count, "it fills with the " + who.Count + " session(s) read here");
            // a remote window: only when the other PC's Vitals sends sessions
            var rh = new Hub(new Config(), "192.168.1.20", null, null);
            var rd = new Dashboard(rh);
            typeof(Hub).GetProperty("Controls").SetValue(rh, Controls.Parse("{\"actions\":false}"), null);
            Check(!rd.AddableForTest("card:users"), "a remote window whose PC runs an older Vitals doesn't offer Users");
            typeof(Hub).GetProperty("Controls").SetValue(rh, Controls.Parse("{\"actions\":false,\"sessions\":[]}"), null);
            Check(rd.AddableForTest("card:users"), "one whose PC sends sessions does");
        }

        static void UserTests()
        {
            var a = new System.Collections.Generic.List<UserSession> {
                new UserSession { Id = 1, User = "alex", State = "active", Idle = 3 },
                new UserSession { Id = 2, User = "OFFICE\\anna", Remote = true, Client = "LAPTOP-TEST", State = "idle", Idle = 720 } };
            var procs = new System.Collections.Generic.List<Proc> { new Proc { Session = 1, Cpu = 4.5f, PrivateWs = 100L << 20 }, new Proc { Session = 2, Cpu = 1.5f, PrivateWs = 50L << 20 }, new Proc { Session = 2, Cpu = 2f, PrivateWs = 10L << 20 } };
            Sessions.Totals(a, procs);
            Check(Math.Abs(a[1].Cpu - 3.5f) < 0.01f && a[1].Mem == 60 << 20, "each user's processes are added up: " + a[1].Cpu + " % " + a[1].Mem);
            var c = Controls.Parse("{\"actions\":false,\"sessions\":" + Sessions.Json(a) + "}");
            Check(c.Sessions.Count == 2 && c.Sessions[1].Remote && c.Sessions[1].Client == "LAPTOP-TEST" && c.Sessions[1].User == "OFFICE\\anna" && c.Sessions[1].State == "idle" && c.Sessions[1].Idle == 720,
                "sessions go through the shared data unchanged");
            Check(Math.Abs(c.Sessions[0].Cpu - 4.5f) < 0.01f && c.Sessions[0].Mem == 100 << 20, "with their CPU and memory");
        }

        static void IconTests()
        {
            string[] names = { "pin", "pinned", "close", "chevron", "chevronup", "chevronright", "search", "cog", "tiles", "speaker", "muted", "prev", "play", "pause", "playpause", "next", "lock", "sleep", "restart", "power", "check" };
            foreach (var n in names)
            {
                Check(Icons.Has(n), n + " is there");
                using (var b = new Bitmap(40, 40))
                using (var g = Graphics.FromImage(b))
                {
                    g.Clear(Color.Black);
                    Icons.Draw(g, n, new RectangleF(0, 0, 40, 40), Color.White);
                    int lit = 0, minX = 40, maxX = -1, minY = 40, maxY = -1;
                    for (int y = 0; y < 40; y++) for (int x = 0; x < 40; x++)
                            if (b.GetPixel(x, y).R > 128) { lit++; minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); }
                    Check(lit > 30 && maxX - minX >= 10 && maxY - minY >= 6, n + " draws a shape (" + lit + " pixels, " + (maxX - minX + 1) + "x" + (maxY - minY + 1) + ")");
                }
            }
        }
    }
}
