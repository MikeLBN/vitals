// Vitals - a light dashboard for Libre Hardware Monitor and Windows' own performance data.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace Vitals
{
    static class App
    {
        [STAThread]
        static int Main(string[] args)
        {
            // the elevated part of a Libre Hardware Monitor update (no window, no settings)
            if (args.Length > 0 && args[0] == "--lhm-swap") return LhmUpdate.SwapMain(args);
            bool afterUpdate = Array.IndexOf(args, "--after-update") >= 0;
            var cl = CommandLine.Parse(args);
            if (cl.Help || cl.Error != null)
            {
                Application.EnableVisualStyles();
                MessageBox.Show((cl.Error != null ? cl.Error + "\r\n\r\n" : "") + CommandLine.HelpText, "Vitals command-line options", MessageBoxButtons.OK, cl.Error != null ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                return cl.Error != null ? 1 : 0;
            }
            if (cl.Host != null) Config.Profile = RemoteClient.ProfileName(cl.Host);
            bool created;
            // one window per watched PC: a second shortcut for the same PC brings the open window forward
            var mutex = new Mutex(true, @"Local\Vitals.Instance" + (Config.Profile == null ? "" : "." + Config.Profile), out created);
            if (!created)
            {
                // the old version is closing after an update: wait for it; otherwise bring the open window forward
                bool got = false;
                if (afterUpdate) { try { got = mutex.WaitOne(15000); } catch (AbandonedMutexException) { got = true; } }
                if (!got)
                {
                    BringOtherToFront(cl.Host);
                    return 0;
                }
            }
            try
            {
                Updater.CleanUp();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (s, e) => Report(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Report(e.ExceptionObject as Exception);
                using (var g = Graphics.FromHwnd(IntPtr.Zero)) Theme.K = Math.Max(1f, g.DpiX / 96f);

                var cfg = Config.Load(Config.FilePath);
                Units.Fahrenheit = cfg.fahrenheit;
                Theme.Apply(cfg.themeLevel);
                using (var hub = new Hub(cfg, cl.Host, cl.User, cl.Password))
                {
                    var form = new MainForm(hub, cl.Name);
                    form.HandleCreated += delegate { hub.Start(form); };
                    Application.Run(form);
                }
            }
            finally
            {
                try { mutex.ReleaseMutex(); } catch { }
            }
            return 0;
        }

        static void BringOtherToFront(string host)
        {
            // a window in the tray has no visible window to find: ask it to show itself
            int msg = Native.RegisterWindowMessage("Vitals.Show." + (Config.Profile ?? "main"));
            if (msg != 0) Native.PostMessage((IntPtr)0xFFFF, msg, IntPtr.Zero, IntPtr.Zero);
            var me = Process.GetCurrentProcess();
            foreach (var p in Process.GetProcessesByName(me.ProcessName))
            {
                if (p.Id == me.Id || p.MainWindowHandle == IntPtr.Zero) continue;
                // the window for the same PC: remote windows have "(address)" at the end of the title
                string t = p.MainWindowTitle ?? "";
                bool remote = t.EndsWith(")");
                if (host == null ? remote : !t.EndsWith("(" + host + ")", StringComparison.OrdinalIgnoreCase)) continue;
                if (Native.IsIconic(p.MainWindowHandle)) Native.ShowWindow(p.MainWindowHandle, 9);
                Native.SetForegroundWindow(p.MainWindowHandle);
                break;
            }
        }

        public static string ErrorLog { get { return System.IO.Path.Combine(Config.Dir, "error.log"); } }
        static DateTime lastQuiet = DateTime.MinValue;

        /// <summary>Writes an error to error.log without a message box (at most once a minute).</summary>
        public static void LogQuiet(Exception ex)
        {
            if (ex == null || DateTime.UtcNow < lastQuiet.AddMinutes(1)) return;
            lastQuiet = DateTime.UtcNow;
            try
            {
                System.IO.Directory.CreateDirectory(Config.Dir);
                System.IO.File.AppendAllText(ErrorLog, DateTime.Now.ToString("u") + "  " + BuildInfo.Version + "  (drawing)\r\n" + ex + "\r\n\r\n");
            }
            catch { }
        }

        static bool reporting;
        static void Report(Exception ex)
        {
            if (ex == null || reporting) return;
            reporting = true;
            try
            {
                string log = System.IO.Path.Combine(Config.Dir, "error.log");
                System.IO.Directory.CreateDirectory(Config.Dir);
                System.IO.File.AppendAllText(log, DateTime.Now.ToString("u") + "  " + BuildInfo.Version + "\r\n" + ex + "\r\n\r\n");
                MessageBox.Show("Vitals ran into a problem and wrote the details to:\r\n" + log + "\r\n\r\n" + ex.Message, "Vitals", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch { }
            reporting = false;
        }
    }
}
