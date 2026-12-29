// Vitals tests: actions from other devices, the controls' data, sound, power plans and FPS.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Vitals
{
    static partial class TestMain
    {
        /// <summary>A raw POST /action with exactly these headers: "status error" (error empty when ok).</summary>
        static string RawAction(int port, string host, string body, params string[] headers)
        {
            try
            {
                using (var c = new TcpClient("127.0.0.1", port))
                {
                    var s = c.GetStream();
                    byte[] b = Encoding.UTF8.GetBytes(body);
                    var sb = new StringBuilder("POST /action HTTP/1.1\r\nHost: " + host + "\r\nContent-Type: application/x-www-form-urlencoded\r\nContent-Length: " + b.Length + "\r\n");
                    foreach (var h in headers) sb.Append(h).Append("\r\n");
                    sb.Append("\r\n");
                    byte[] hb = Encoding.ASCII.GetBytes(sb.ToString());
                    s.Write(hb, 0, hb.Length); s.Write(b, 0, b.Length);
                    var rd = new System.IO.StreamReader(s, Encoding.UTF8);
                    string all = rd.ReadToEnd();
                    string code = all.Split(' ')[1];
                    var o = Json.Parse(all.Substring(all.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)) as Dictionary<string, object>;
                    return code + " " + (o != null && !Json.Bool(o, "ok", false) ? Json.Str(o, "error") : "");
                }
            }
            catch (Exception ex) { return "error " + ex.Message; }
        }

        static void ActionTests()
        {
            using (var sv = new Server())
            {
                sv.Start(18088);
                if (!sv.Running) { Check(false, "server on 18088: " + sv.Error); return; }
                var done = new List<string>();
                sv.Act = (a, arg) => { lock (done) done.Add(a + "=" + arg); return a == "fail" ? "It broke." : null; };
                const string V = "X-Vitals: 1";
                Check(RawAction(18088, "127.0.0.1:18088", "act=volume&arg=40", V).StartsWith("403 Actions are off"), "actions are off until Allow actions is on");
                sv.ActionsOn = true;
                Check(RawAction(18088, "127.0.0.1:18088", "act=volume&arg=40", V) == "200 " && done.Contains("volume=40"), "on, no password: the web page sets the volume");
                Check(RawAction(18088, "192.168.1.20:18088", "act=media&arg=play", V, "Origin: http://192.168.1.20:18088") == "200 ", "from its own page by the PC's address");
                Check(RawAction(18088, "office-pc:18088", "act=media&arg=next", V, "Origin: http://office-pc:18088", "Sec-Fetch-Site: same-origin") == "200 ", "and by the PC's name");
                Check(RawAction(18088, "127.0.0.1:18088", "act=power&arg=shutdown").StartsWith("403"), "refused without the header a page of another website can't send");
                Check(RawAction(18088, "127.0.0.1:18088", "act=power&arg=shutdown", V, "Origin: https://some-site.example").StartsWith("403"), "refused from another website's page (Origin)");
                Check(RawAction(18088, "127.0.0.1:18088", "act=power&arg=shutdown", V, "Sec-Fetch-Site: cross-site").StartsWith("403"), "refused when the browser says cross-site");
                Check(RawAction(18088, "evil.example.com:18088", "act=power&arg=shutdown", V, "Origin: http://evil.example.com:18088").StartsWith("403"), "refused for a website's name pointed at this PC");
                Check(!done.Contains("power=shutdown"), "none of those ran");
                Check(RawAction(18088, "127.0.0.1:18088", "act=fail", V) == "200 It broke.", "a failure comes back with its reason");

                sv.KeyHash = Config.HashKey("fish hub");
                Check(Config.CheckKey(sv.KeyHash, "fish hub") && !Config.CheckKey(sv.KeyHash, "fish") && !sv.KeyHash.Contains("fish"), "the optional password is kept only as a salted hash");
                Check(RawAction(18088, "127.0.0.1:18088", "act=volume&arg=5", V).StartsWith("403 Password needed"), "with a password set, none is refused");
                Check(RawAction(18088, "127.0.0.1:18088", "act=volume&arg=5", V, "X-Vitals-Password: nope").StartsWith("403 Wrong password"), "a wrong one is refused");
                Check(RawAction(18088, "127.0.0.1:18088", "act=volume&arg=6", V, "X-Vitals-Password: fish%20hub") == "200 " && done.Contains("volume=6"), "the right one works");
                for (int i = 0; i < 5; i++) RawAction(18088, "127.0.0.1:18088", "act=volume&arg=7", V, "X-Vitals-Password: x" + i);
                Check(RawAction(18088, "127.0.0.1:18088", "act=volume&arg=8", V, "X-Vitals-Password: fish%20hub").StartsWith("429"), "five wrong ones make that address wait");
                sv.KeyHash = "";

                // a Vitals window that watches it acts through it
                sv.Json = RemoteClient.WriteVitals("LAPTOP-TEST", false, new List<Reading>(), null, null, "{\"actions\":true,\"output\":\"b\",\"outputs\":[{\"id\":\"a\",\"name\":\"Speakers\"},{\"id\":\"b\",\"name\":\"Headphones\"}],\"plan\":\"p1\",\"plans\":[{\"id\":\"p1\",\"name\":\"Balanced\"}],\"fps\":\"admin\"}");
                var rc = new RemoteClient { Host = "127.0.0.1:18088" };
                rc.Collect(new List<Reading>());
                Check(rc.Controls != null && rc.Controls.Actions && rc.Controls.Outputs.Count == 2 && rc.Controls.NameOf(rc.Controls.Outputs, rc.Controls.Output) == "Headphones" && rc.Controls.FpsNote == "admin",
                      "a remote window gets the outputs, power plans and FPS note");
                Check(rc.Act("output", "a", null) == null && done.Contains("output=a"), "and switches the other PC's output");
                sv.ActionsOn = false;
                Check(rc.Act("output", "b", null) == "Actions are off on this PC.", "it says so when that PC has actions off");
            }

            var c = Controls.Parse("{\"actions\":false,\"output\":\"\",\"outputs\":[],\"plan\":\"\",\"plans\":[],\"fps\":\"\"}");
            Check(c != null && !c.Actions && c.FpsNote == null && c.Outputs.Count == 0, "controls with nothing in them");
            Check(Units.Format(SensorType.Latency, 12.4f) == "12 ms" && Units.Format(SensorType.Latency, 3.26f) == "3.3 ms" && Units.Format(SensorType.Fps, 143.6f) == "144 FPS", "latency and FPS units");
            Check(!Units.Charted(SensorType.Level, "Volume", "win:audio/volume"), "volume isn't charted");

            // readings that come and go within one pixel column of a chart (FPS when nothing draws, a ping that times out)
            {
                var hub = new Hub(new Config());
                for (int i = 0; i < 400; i++)
                    hub.Apply(new List<Reading> { new Reading { Id = "win:fps", Name = "FPS", HardwareId = "win/fps", HardwareName = "FPS", Type = SensorType.Fps, Kind = HardwareKind.Windows, Source = "win", Value = i % 3 == 1 ? float.NaN : 60 + i % 7 } }, i * 0.05);
                bool ok = true;
                try { using (var b = new System.Drawing.Bitmap(120, 60)) using (var g = System.Drawing.Graphics.FromImage(b)) Draw.Spark(g, new System.Drawing.RectangleF(0, 0, 30, 60), hub, hub.Get("win:fps"), 300, System.Drawing.Color.White); }
                catch (Exception ex) { ok = false; Console.WriteLine("         " + ex.GetType().Name + " " + ex.Message); }
                Check(ok, "a chart of readings with gaps draws (crashed the window in the first build of this release)");
            }

            // a gauge's text stays inside its tile at any proportions (wide tiles on a phone held sideways cut it off)
            {
                int bad = 0; string first = null;
                using (var b = new System.Drawing.Bitmap(10, 10)) using (var g = System.Drawing.Graphics.FromImage(b))
                    for (int w = 110; w <= 460; w += 10)
                        for (int h = 110; h <= 240; h += 10)
                        {
                            var box = new System.Drawing.RectangleF(0, 0, w, h);
                            float size = Draw.GaugeSize(g, box, "CPU clock", "max 100 %");
                            if (Draw.GaugeBottom(g, box, size, "max 100 %") > h + 0.5f) { bad++; if (first == null) first = w + "×" + h; }
                        }
                Check(bad == 0, "a gauge's name and min / max line fit its tile at every size from 110×110 to 460×240" + (first != null ? " (not at " + first + ")" : ""));
            }

            if (Type.GetType("Mono.Runtime") != null) { Console.WriteLine("         (the rest needs Windows)"); return; }
            var plans = PowerCtl.Plans();
            string active = PowerCtl.ActivePlan();
            Check(plans.Count > 0 && plans.Exists(p => p.Id == active), "power plans: " + string.Join(", ", plans.ConvertAll(p => p.Name).ToArray()) + " (active one found)");
            Check(PowerCtl.SetPlan(active) == null, "setting the active plan again works");
            Check(PowerCtl.SetPlan("00000000-0000-0000-0000-000000000001") != null, "an unknown plan is refused");
            var outs = Audio.Devices();
            string id, name; float vol; bool muted;
            bool has = Audio.Read(out id, out name, out vol, out muted);
            Check(has == (outs.Count > 0), "sound: " + (outs.Count == 0 ? "no output on this machine, and nothing breaks" : outs.Count + " outputs, default " + name + " at " + Math.Round(vol * 100) + "%"));
            if (has)
            {
                Check(Audio.SetVolume(vol) == null && Audio.SetMute(muted) == null, "setting the volume and mute (to what they were)");
                Check(Audio.SetDefault(id) == null, "making the default output the default again");
            }
            Check(Audio.SetDefault("{not-a-device}") != null, "an unknown output is refused");

            // ending a process by its id, as the web page's End button does
            var child = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 60 127.0.0.1 >nul") { CreateNoWindow = true, UseShellExecute = false });
            Thread.Sleep(300);
            string err = Actions.Run("end", child.Id.ToString());
            Check(err == null && child.WaitForExit(5000), "End from another device ends the process" + (err != null ? ": " + err : ""));
            Check(Actions.Run("end", "4") != null && Actions.Run("bogus", "") == "Unknown action.", "it won't touch System, and unknown actions are refused");

            FpsTest();
        }

        // ---- FPS: present frames with Direct3D 11 (WARP, no graphics card needed) and count them ----

        [StructLayout(LayoutKind.Sequential)]
        struct SwapDesc
        {
            public uint Width, Height, RefreshNum, RefreshDen, Format, Scanline, Scaling;
            public uint SampleCount, SampleQuality, BufferUsage, BufferCount;
            public IntPtr Window;
            public int Windowed;
            public uint SwapEffect, Flags;
        }
        [DllImport("d3d11.dll")] static extern int D3D11CreateDeviceAndSwapChain(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels, uint numLevels, uint sdk, ref SwapDesc desc, out IntPtr swap, out IntPtr device, out int level, out IntPtr context);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PresentFn(IntPtr self, uint sync, uint flags);

        static void FpsTest()
        {
            using (var f = new Form { Text = "Vitals FPS test", Width = 320, Height = 240, ShowInTaskbar = false })
            using (var fps = new Fps())
            {
                f.Show(); Application.DoEvents();
                fps.Want();
                for (int i = 0; i < 50 && !fps.Running && fps.Note == null; i++) Thread.Sleep(100);
                Check(fps.Running, "the FPS counter starts (" + (fps.Note ?? "running") + (IsAdmin() ? ", as administrator" : ", not administrator") + ")");
                if (!fps.Running) return;
                var d = new SwapDesc { Width = 256, Height = 192, RefreshNum = 60, RefreshDen = 1, Format = 28, SampleCount = 1, BufferUsage = 0x20, BufferCount = 1, Window = f.Handle, Windowed = 1 };
                IntPtr swap, dev, ctx; int lvl;
                int hr = D3D11CreateDeviceAndSwapChain(IntPtr.Zero, 5, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, ref d, out swap, out dev, out lvl, out ctx);
                Check(hr == 0, "Direct3D 11 (WARP) for the test: 0x" + hr.ToString("X8"));
                if (hr != 0) return;
                var present = (PresentFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(swap), 8 * IntPtr.Size), typeof(PresentFn));
                var sw = Stopwatch.StartNew(); int frames = 0;
                var got = new List<Reading>();
                while (sw.ElapsedMilliseconds < 4000)
                {
                    present(swap, 0, 0); frames++;
                    Application.DoEvents();
                    Thread.Sleep(14);       // about 60 frames a second
                }
                for (int i = 0; i < 20; i++)
                {
                    got.Clear(); fps.Want(); fps.Collect(got);
                    var r0 = got.Find(r => r.Id == "win:fps");
                    if (r0 != null && !float.IsNaN(r0.Value)) break;
                    present(swap, 0, 0); Thread.Sleep(100);
                }
                var v = got.Find(r => r.Id == "win:fps"); var app = got.Find(r => r.Id == "win:fps/app");
                string me = Process.GetCurrentProcess().ProcessName;
                Check(v != null && v.Value > 20 && v.Value < 120 && app != null && app.Text == me,
                      "counts this test's frames: " + (v != null ? v.Value.ToString("0") : "–") + " FPS in " + (app != null ? app.Text : "–") + " (" + (frames * 1000 / 4000) + " presented a second)");
                Marshal.Release(ctx); Marshal.Release(swap); Marshal.Release(dev);
            }
        }

        static bool IsAdmin()
        {
            try { return new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }
    }
}
