// Vitals - settings: where Libre Hardware Monitor is, refresh rate, history, units, updates, about.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Vitals
{
    sealed class SettingsView : Panel
    {
        readonly Hub hub;
        public event EventHandler Changed;          // something to save
        public event EventHandler DisplayChanged;   // units / history changed: redraw
        public event Action<UpdateInfo> UpdateFound;
        public event Action<LhmInstall, LhmRelease> LhmUpdateFound;   // a newer Libre Hardware Monitor is out
        public event EventHandler LhmUpdateClicked;
        public event EventHandler ShareChanged;     // sharing turned on or off, or a new port
        public event EventHandler LayoutReset;

        readonly Label lhmStatus, updStatus, shareStatus, lhmUpdStatus;
        readonly DarkButton lhmUpdate;
        readonly Field url, user, pass;
        int y;
        const int ColW = 720;

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);

        public SettingsView(Hub h)
        {
            hub = h;
            var cfg = hub.Cfg;
            AutoScroll = true;
            BackColor = Theme.Bg;
            DoubleBuffered = true;
            HandleCreated += delegate { try { SetWindowTheme(Handle, "DarkMode_Explorer", null); } catch { } };
            y = Theme.S(22);

            if (hub.IsRemote)
            {
                // ---- a window that watches another PC ----
                Section("Watching " + hub.Remote.Host);
                lhmStatus = Label("", false);
                lhmStatus.ForeColor = Theme.Text2;
                y += Theme.S(20);
                Steps(null,
                    "This window shows another PC. It was opened with --host " + hub.Remote.Host + ", so its address can only be changed in the shortcut that opened it.\n" +
                    "Vitals first asks that PC's Vitals (with Share this PC's data turned on there, port " + Server.DefaultPort + "). If that PC has no Vitals, it reads its Libre Hardware Monitor Remote Web Server (port 8085) instead; then the Processes page isn't available.\n" +
                    "This window's settings are kept in " + System.IO.Path.GetFileName(Config.FilePath) + ", apart from the main window's.");
            }
            else
            {
            // ---- Libre Hardware Monitor ----
            Section("Libre Hardware Monitor");
            var lhmOn = new Toggle { Checked = cfg.lhmEnabled };
            Row("Read Libre Hardware Monitor", "Temperatures, fans, power, voltages and clocks come from it. Without it, Vitals shows what Windows itself provides.", lhmOn);
            lhmOn.Changed += delegate { cfg.lhmEnabled = lhmOn.Checked; hub.PollNow(); Save(); };

            url = new Field("http://localhost:8085", false) { Width = Theme.S(320) };
            url.Text = cfg.lhmUrl;
            var test = new DarkButton("Test connection");
            Label("Address", true);
            Label("Libre Hardware Monitor's Remote Web Server. If nothing answers there, Vitals also tries 127.0.0.1 and this PC's own network addresses on the same port, so the default usually works.", false);
            Place(url, 0);
            Place(test, url.Width + Theme.S(10), true);
            lhmStatus = Label("", false);
            lhmStatus.ForeColor = Theme.Text2;
            y += Theme.S(26);

            user = new Field("User name", false) { Width = Theme.S(220) };
            pass = new Field("Password", true) { Width = Theme.S(220) };
            user.Text = cfg.lhmUser;
            pass.Text = Config.Unprotect(cfg.lhmPassword);
            Label("Sign-in", true);
            Label("Only needed if Authentication is ticked in Libre Hardware Monitor (Options › Remote Web Server › Authentication). Leave empty otherwise.", false);
            Place(user, 0);
            Place(pass, user.Width + Theme.S(10), true);
            y += Theme.S(8);

            EventHandler apply = delegate
            {
                cfg.lhmUrl = url.Text.Trim().Length == 0 ? "http://localhost:8085" : url.Text.Trim();
                cfg.lhmUser = user.Text.Trim();
                cfg.lhmPassword = Config.Protect(pass.Text);
                hub.ApplyLhmSettings();
                Save();
            };
            url.Box.Leave += apply; user.Box.Leave += apply; pass.Box.Leave += apply;
            test.Click += delegate { apply(null, EventArgs.Empty); lhmStatus.Text = "Checking…"; lhmStatus.ForeColor = Theme.Text2; };

            Steps("How to set up Libre Hardware Monitor (once)",
                "1.  Download Libre Hardware Monitor from its GitHub page (github.com/LibreHardwareMonitor/LibreHardwareMonitor › Releases), unzip it and start LibreHardwareMonitor.exe. Click Yes when Windows asks for administrator rights. If it asks to install PawnIO, click OK: it needs that driver for temperatures and fans.\n" +
                "2.  In Libre Hardware Monitor's menu bar, click Options › Remote Web Server › Run, so Run has a check mark.\n" +
                "3.  Options › Remote Web Server › Interface / Port shows where it listens. 8085 is the default port. If you use another port, type it above, such as http://localhost:9000. The interface can be any of this PC's addresses: Vitals finds it.\n" +
                "4.  If Windows Firewall asks about Libre Hardware Monitor, Vitals only needs it on this PC, so you can click Cancel.\n" +
                "5.  To have it always running: tick Options › Run On Windows Startup, Options › Start Minimized and Options › Minimize To Tray.");
            }

            // ---- display ----
            Section("Display");
            int[] intervals = { 500, 1000, 2000, 5000 };
            var refresh = new Segmented("0.5 s", "1 s", "2 s", "5 s");
            refresh.Selected = Math.Max(0, Array.IndexOf(intervals, cfg.intervalMs));
            if (Array.IndexOf(intervals, cfg.intervalMs) < 0) refresh.Selected = 1;
            Row("Refresh every", "How often Vitals reads the sensors. Slower uses even less of your PC.", refresh);
            refresh.Changed += delegate { cfg.intervalMs = intervals[refresh.Selected]; hub.Resize(); hub.PollNow(); Save(); Display(); };

            int[] hist = { 15, 60, 180 };
            var keep = new Segmented("15 min", "1 h", "3 h");
            keep.Selected = Math.Max(0, Array.IndexOf(hist, cfg.historyMinutes));
            if (Array.IndexOf(hist, cfg.historyMinutes) < 0) keep.Selected = 1;
            Row("Keep history", "How far back the charts can go. Kept in memory only, never written to disk.", keep);
            keep.Changed += delegate { cfg.historyMinutes = hist[keep.Selected]; hub.Resize(); Save(); Display(); };

            var temp = new Segmented("°C", "°F");
            temp.Selected = cfg.fahrenheit ? 1 : 0;
            Row("Temperature", null, temp);
            temp.Changed += delegate { cfg.fahrenheit = temp.Selected == 1; Units.Fahrenheit = cfg.fahrenheit; Save(); Display(); };

            var top = new Toggle { Checked = cfg.alwaysOnTop };
            Row("Always on top", "Keep the Vitals window above other windows.", top);
            top.Changed += delegate { cfg.alwaysOnTop = top.Checked; var f = FindForm(); if (f != null) f.TopMost = top.Checked; Save(); };

            // ---- dashboard ----
            Section("Dashboard");
            var fill = new Segmented("Filled", "Lines");
            fill.Selected = cfg.chartFill ? 0 : 1;
            Row("Charts", "Filled shades the area under each line; Lines draws the lines only.", fill);
            fill.Changed += delegate { cfg.chartFill = fill.Selected == 0; Save(); Display(); };
            Label("Tiles", true);
            Label("Drag a tile to move it: it lands where the outline shows, only the tiles in the way move down, gaps inside a row stay, emptied rows are removed, and Esc cancels. Right-click the dashboard › New group… to make a group: click its heading to close it, drag the heading to move it. Right-click a tile to make it small, wide, big or big wide (big wide shows all its details, so it doesn't open on hover), or to remove it. Right-click anywhere on the dashboard and choose Add tile for more, or pin any sensor from the Sensors page. Hover over a tile for a moment to see more.", false);
            var reset = new DarkButton("Reset dashboard layout");
            Place(reset, 0, true);
            y += Theme.S(14);
            reset.Click += delegate
            {
                if (MessageBox.Show(FindForm(), "Put every tile back to where it started? Pinned sensors are removed too.", "Vitals", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                cfg.tiles.Clear(); Save();
                if (LayoutReset != null) LayoutReset(this, EventArgs.Empty);
            };

            // ---- sharing (local windows only) ----
            if (!hub.IsRemote)
            {
                Section("Share this PC's data");
                var share = new Toggle { Checked = cfg.shareEnabled };
                Row("Share on the network", "Lets Vitals on other PCs show this PC (Vitals.exe --host " + Environment.MachineName + "), and gives a live page you can open in any browser on your network. Read-only: nobody can end processes or change anything from there. Off by default.", share);
                var port = new Field(Server.DefaultPort.ToString(), false) { Width = Theme.S(120) };
                port.Text = cfg.sharePort.ToString();
                Label("Port", true);
                Label("Vitals listens on this port. " + Server.DefaultPort + " is the default; change it only if another program uses it.", false);
                Place(port, 0, true);
                shareStatus = Label("", false);
                shareStatus.ForeColor = Theme.Text2;
                y += Theme.S(26);     // room for a second line of status
                share.Changed += delegate { cfg.shareEnabled = share.Checked; Save(); if (ShareChanged != null) ShareChanged(this, EventArgs.Empty); RefreshStatus(); };
                port.Box.Leave += delegate
                {
                    int p;
                    if (!int.TryParse(port.Text.Trim(), out p) || p < 1 || p > 65535) { port.Text = cfg.sharePort.ToString(); return; }
                    if (p == cfg.sharePort) return;
                    cfg.sharePort = p; Save();
                    if (ShareChanged != null) ShareChanged(this, EventArgs.Empty);
                    RefreshStatus();
                };
                Steps("Windows Firewall (once)",
                    "1.  When you turn sharing on, Windows Security may show \"Windows Defender Firewall has blocked some features of this app\" for Vitals.\n" +
                    "2.  Tick Private networks. Leave Public networks unticked, so Vitals is only reachable at home or at work, not on café or hotel Wi-Fi.\n" +
                    "3.  Click Allow access. Windows asks for administrator approval for this one click; Vitals itself keeps running without administrator rights.\n" +
                    "4.  If you clicked Cancel by mistake: Start › type Allow an app through Windows Firewall › open it › Change settings › find Vitals in the list › tick Private › OK.\n" +
                    "5.  If your network is set to Public, other devices can't reach Vitals: Settings › Network & internet › Wi-Fi or Ethernet › your network › Network profile type › Private network.");
                Label("Remote control", true);
                Label("Sharing is read-only on purpose. Ending processes or changing priority from another PC could come later, behind a password, if you want it.", false);
                y += Theme.S(8);
            }

            // ---- command line ----
            Section("Shortcuts for other PCs");
            Label("To watch another PC, make a shortcut to Vitals.exe and add its address after the path, in the shortcut's Target box. Each PC gets its own window and settings.", false);
            Steps("Command-line options",
                "--host ADDRESS  watches another PC: its name or IP, with a port if it isn't the default (pc, 192.168.1.20, pc:9000).\n" +
                "--user NAME  and  --password TEXT  sign in to that PC's Libre Hardware Monitor, if it asks for a password.\n" +
                "--name TEXT  puts your own name for that PC in the window title.\n" +
                "--help  shows this list.\n" +
                "Starting the same shortcut again brings its open window to the front instead of opening a second one.");
            Steps("Making the shortcut",
                "1.  Right-click Vitals.exe › Show more options › Create shortcut (or Send to › Desktop (create shortcut)).\n" +
                "2.  Right-click the new shortcut › Properties › Shortcut tab.\n" +
                "3.  In Target, after the closing quote, add a space and --host and the PC's name or IP, for example:  \"C:\\Tools\\Vitals\\Vitals.exe\" --host 192.168.1.20\n" +
                "4.  Click OK, then rename the shortcut, for example Vitals - Office PC.\n" +
                "5.  On that PC, either turn on Share on the network in its Vitals, or run its Libre Hardware Monitor with Options › Remote Web Server › Run.");

            // ---- updates ----
            Section("Updates");
            Label("Version", true);
            Label(Updater.CurrentText + (BuildInfo.Commit.Length >= 7 ? "  (" + BuildInfo.Commit.Substring(0, 7) + ")" : ""), false);
            var check = new DarkButton("Check for updates");
            var page = new DarkButton("Open releases page");
            Place(check, 0);
            Place(page, check.Width + Theme.S(10), true);
            updStatus = Label("", false);
            y += Theme.S(4);
            page.Click += delegate { Updater.OpenInBrowser(Updater.ReleasesUrl); };
            check.Click += delegate { CheckForUpdates(true); };

            if (!hub.IsRemote)
            {
                Label("Libre Hardware Monitor", true);
                lhmUpdStatus = Label("Vitals checks its version together with its own.", false);
                lhmUpdate = new DarkButton("Update Libre Hardware Monitor") { Enabled = false };
                var lhmPage = new DarkButton("Open its releases page");
                Place(lhmUpdate, 0);
                Place(lhmPage, lhmUpdate.Width + Theme.S(10), true);
                y += Theme.S(4);
                lhmUpdate.Click += delegate { if (lhmUpdate.Enabled && LhmUpdateClicked != null) LhmUpdateClicked(this, EventArgs.Empty); };
                lhmPage.Click += delegate { Updater.OpenInBrowser(LhmUpdate.ReleasesUrl); };
                Label("The update downloads the official release from " + LhmUpdate.ReleasesUrl.Replace("https://", "") + ", checks it, closes Libre Hardware Monitor, " +
                      "replaces its files in the same folder (its settings stay) and starts it again. It runs as administrator, so Windows asks for permission once.", false);
            }

            var auto = new Toggle { Checked = cfg.autoUpdateCheck };
            Row("Check automatically", "When Vitals starts and every 12 hours, for Vitals and for Libre Hardware Monitor. A button appears in the top bar when there's a new version; nothing installs without your click.", auto);
            auto.Changed += delegate { cfg.autoUpdateCheck = auto.Checked; Save(); };

            Label("Updates come from the public releases at " + Updater.ReleasesUrl.Replace("https://", "") + ". No GitHub account or token is needed, and only the version check goes to GitHub.", false);
            y += Theme.S(8);

            // ---- about ----
            Section("About");
            Steps(null,
                "Vitals was made by Claude (Anthropic's AI), directed by MikeLBN. It's provided as-is, without guarantees of any kind and without liability for any damage or loss. " +
                "It only reads sensors: it never changes fan speeds, clocks or any other hardware setting.\n" +
                "Data: Libre Hardware Monitor's Remote Web Server (data.json), Windows performance counters (PDH), Windows memory, drive, uptime and battery information. " +
                "Libre Hardware Monitor is a separate program by its own authors (MPL 2.0 license); Vitals doesn't include any of its code.\n" +
                "Settings file: " + Config.FilePath + (Config.Portable ? " (next to Vitals.exe, so the folder can be moved or copied to a USB drive)." : ". Vitals' own folder can't be written to (for example Program Files), so settings are kept in your user folder instead. Move Vitals.exe to a folder you can write to, and they'll be kept next to it."));
            y += Theme.S(30);
            var spacer = new Label { Location = new Point(0, y), Size = new Size(1, 1) };
            Controls.Add(spacer);

            hub.Updated += delegate { RefreshStatus(); };
            RefreshStatus();
        }

        void Save() { if (Changed != null) Changed(this, EventArgs.Empty); }
        void Display() { if (DisplayChanged != null) DisplayChanged(this, EventArgs.Empty); }

        void RefreshStatus()
        {
            if (!Visible) return;
            if (shareStatus != null)
            {
                string st; Color sc;
                var sv = hub.Share;
                if (!hub.Cfg.shareEnabled) { st = "Off."; sc = Theme.Text3; }
                else if (sv == null || !sv.Running) { st = sv != null && sv.Error != null ? sv.Error : "Starting…"; sc = Theme.Warn; }
                else
                {
                    var ips = LhmClient.OwnAddresses();
                    string first = ips.Count > 0 ? ips[0] : Environment.MachineName;
                    st = "On. Open http://" + first + ":" + sv.Port + " in a browser on another device, or use Vitals.exe --host " + first + (sv.Port == Server.DefaultPort ? "" : ":" + sv.Port) + " on another PC.";
                    if (ips.Count > 1) st += " Other addresses of this PC: " + string.Join(", ", ips.GetRange(1, Math.Min(3, ips.Count - 1)).ToArray()) + ".";
                    sc = Theme.Good;
                }
                if (shareStatus.Text != st) shareStatus.Text = st;
                shareStatus.ForeColor = sc;
            }
            if (lhmStatus == null) return;
            string t; Color c;
            if (hub.IsRemote)
            {
                if (hub.Remote.Connected) { t = "Connected to " + (hub.Remote.Kind ?? "") + " at " + (hub.Remote.Url ?? hub.Remote.Host) + " · " + hub.Remote.SensorCount + " readings"; c = Theme.Good; }
                else { t = hub.Remote.Error ?? "Not connected"; c = Theme.Warn; }
            }
            else if (!hub.Cfg.lhmEnabled) { t = "Off. Vitals is showing Windows data only."; c = Theme.Text3; }
            else if (hub.Lhm.Connected) { t = "Connected at " + (hub.Lhm.ActiveUrl ?? hub.Lhm.DataUrl).Replace("/data.json", "") + " · " + hub.Lhm.SensorCount + " sensors from Libre Hardware Monitor"; c = Theme.Good; }
            else { t = hub.Lhm.Error ?? "Not connected"; c = Theme.Warn; }
            if (lhmStatus.Text != t) lhmStatus.Text = t;
            lhmStatus.ForeColor = c;
        }

        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); RefreshStatus(); }

        public void CheckForUpdates(bool show)
        {
            string tok = Config.Unprotect(hub.Cfg.updateToken);    // only from older versions, used if the public check finds nothing
            bool lhm = !hub.IsRemote && hub.Cfg.lhmEnabled;          // windows that watch another PC skip Libre Hardware Monitor
            string remembered = hub.Cfg.lhmExe;
            if (show) { updStatus.Text = "Checking…"; updStatus.ForeColor = Theme.Text2; if (lhm) { lhmUpdStatus.Text = "Checking…"; lhmUpdStatus.ForeColor = Theme.Text2; } }
            var t = new Thread(() =>
            {
                UpdateInfo u = null; string err = null;
                try { u = Updater.Check(tok); } catch (Exception ex) { err = ex.Message; }
                LhmInstall li = null; LhmRelease lr = null; string lerr = null;
                if (lhm)
                {
                    try
                    {
                        li = LhmUpdate.Find(string.IsNullOrEmpty(remembered) ? null : remembered);
                        if (li != null) lr = LhmUpdate.Latest(li.DotNet);
                    }
                    catch (Exception ex) { lerr = ex.Message; }
                }
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (lhm) ShowLhm(li, lr, lerr, show);
                        if (err != null) { if (show) { updStatus.Text = err; updStatus.ForeColor = Theme.Warn; } return; }
                        if (u.IsNewer)
                        {
                            updStatus.Text = u.Tag + " is out (you have " + Updater.CurrentText + "). Use the Update button in the top bar.";
                            updStatus.ForeColor = Theme.Good;
                            if (UpdateFound != null) UpdateFound(u);
                        }
                        else if (show) { updStatus.Text = "You have the newest version (" + Updater.CurrentText + ")."; updStatus.ForeColor = Theme.Text2; }
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void ShowLhm(LhmInstall li, LhmRelease lr, string err, bool show)
        {
            if (li != null && li.Exe != hub.Cfg.lhmExe) { hub.Cfg.lhmExe = li.Exe; Save(); }
            lhmUpdate.Enabled = false;
            lhmUpdate.Invalidate();
            if (li == null)
            {
                if (show) { lhmUpdStatus.Text = "Libre Hardware Monitor isn't running, so Vitals can't tell which version you have. Start it, then check again."; lhmUpdStatus.ForeColor = Theme.Text2; }
                return;
            }
            string have = li.VersionText + " in " + li.Dir;
            if (err != null) { if (show) { lhmUpdStatus.Text = "You have " + have + ". " + err; lhmUpdStatus.ForeColor = Theme.Warn; } return; }
            if (LhmUpdate.IsNewer(lr, li))
            {
                lhmUpdStatus.Text = lr.Tag + " is out (you have " + have + ").";
                lhmUpdStatus.ForeColor = Theme.Good;
                lhmUpdate.Enabled = true;
                lhmUpdate.Invalidate();
                if (LhmUpdateFound != null) LhmUpdateFound(li, lr);
            }
            else { lhmUpdStatus.Text = "You have the newest version (" + have + ")."; lhmUpdStatus.ForeColor = Theme.Text2; }
        }

        /// <summary>After an update (or when it didn't work): what Settings says about Libre Hardware Monitor.</summary>
        public void LhmUpdateDone(string text, bool ok)
        {
            if (lhmUpdStatus == null) return;
            lhmUpdStatus.Text = text;
            lhmUpdStatus.ForeColor = ok ? Theme.Good : Theme.Warn;
            lhmUpdate.Enabled = !ok;
            lhmUpdate.Invalidate();
        }

        // ---- building the page ----

        int X { get { return Theme.S(32); } }
        int Col { get { return Theme.S(ColW); } }

        void Section(string title)
        {
            if (y > Theme.S(30)) y += Theme.S(18);
            var l = new Label { Text = title, Font = Theme.Bold(18), ForeColor = Theme.Text, AutoSize = true, Location = new Point(X, y), BackColor = Theme.Bg };
            Controls.Add(l);
            y += l.PreferredHeight + Theme.S(12);
        }

        Label Label(string text, bool bold)
        {
            var l = new Label
            {
                Text = text, Font = bold ? Theme.Bold(13.5f) : Theme.Font(12.5f), ForeColor = bold ? Theme.Text : Theme.Text2,
                AutoSize = true, MaximumSize = new Size(Col, 0), Location = new Point(X, y), BackColor = Theme.Bg, UseMnemonic = false
            };
            Controls.Add(l);
            y += Math.Max(l.PreferredHeight, Theme.S(18)) + (bold ? Theme.S(2) : Theme.S(8));
            return l;
        }

        void Row(string title, string desc, Control c)
        {
            Label(title, true);
            if (!string.IsNullOrEmpty(desc)) Label(desc, false);
            Place(c, 0);
            y += c.Height + Theme.S(16);
        }

        /// <summary>Puts a control on the current line; newLineAfter moves down by its height.</summary>
        void Place(Control c, int dx, bool newLineAfter = false)
        {
            c.Location = new Point(X + dx, y);
            Controls.Add(c);
            if (newLineAfter) y += c.Height + Theme.S(6);
        }

        void Steps(string title, string text)
        {
            var box = new Panel { BackColor = Theme.Panel, Location = new Point(X, y), Width = Col };
            int iy = Theme.S(14);
            if (title != null)
            {
                var t = new Label { Text = title, Font = Theme.Bold(13), ForeColor = Theme.Text, AutoSize = true, Location = new Point(Theme.S(16), iy), BackColor = Theme.Panel };
                box.Controls.Add(t);
                iy += t.PreferredHeight + Theme.S(8);
            }
            foreach (var para in text.Split('\n'))
            {
                var l = new Label
                {
                    Text = para, Font = Theme.Font(12.5f), ForeColor = Theme.Text2, AutoSize = true, MaximumSize = new Size(Col - Theme.S(32), 0),
                    Location = new Point(Theme.S(16), iy), BackColor = Theme.Panel, UseMnemonic = false
                };
                box.Controls.Add(l);
                iy += l.PreferredHeight + Theme.S(7);
            }
            box.Height = iy + Theme.S(8);
            Controls.Add(box);
            y += box.Height + Theme.S(16);
        }
    }
}
