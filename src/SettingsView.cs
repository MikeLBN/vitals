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

        readonly Label lhmStatus, updStatus, shareStatus, lhmUpdStatus, actStatus;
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
                Section("Watching " + hub.Remote.Host);
                Line("Connection", null, null);
                lhmStatus = new Label { Font = Theme.Font(13), ForeColor = Theme.Text2, AutoSize = true, Location = new Point(X + LabelW, y - Theme.S(42) + Theme.S(6)), BackColor = Theme.Bg, UseMnemonic = false };
                Controls.Add(lhmStatus);
                Line("Settings", null, null);
                var own = new Label { Text = System.IO.Path.GetFileName(Config.FilePath), Font = Theme.Font(13), ForeColor = Theme.Text2, AutoSize = true, Location = new Point(X + LabelW, y - Theme.S(42) + Theme.S(6)), BackColor = Theme.Bg, UseMnemonic = false };
                Controls.Add(own);
            }
            else
            {
                Section("Libre Hardware Monitor");
                var lhmOn = new Toggle { Checked = cfg.lhmEnabled };
                Line("Read sensors", lhmOn, "Temperatures, fans, power, voltages and clocks. Off: Windows data only.");
                lhmOn.Changed += delegate { cfg.lhmEnabled = lhmOn.Checked; hub.PollNow(); Save(); };

                url = new Field("http://localhost:8085", false) { Width = Theme.S(300) };
                url.Text = cfg.lhmUrl;
                var test = new DarkButton("Test");
                Line("Address", url, "Its Remote Web Server. Vitals also tries 127.0.0.1 and this PC's own addresses on the same port.");
                Beside(url, test);
                lhmStatus = Status(url);

                user = new Field("User name", false) { Width = Theme.S(180) };
                pass = new Field("Password", true) { Width = Theme.S(180) };
                user.Text = cfg.lhmUser;
                pass.Text = Config.Unprotect(cfg.lhmPassword);
                Line("Sign-in", user, "Only when Authentication is on in its Remote Web Server options.");
                Beside(user, pass);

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
            }

            // ---- display ----
            Section("Display");
            int[] intervals = { 500, 1000, 2000, 5000 };
            var refresh = new Segmented("0.5 s", "1 s", "2 s", "5 s");
            refresh.Selected = Math.Max(0, Array.IndexOf(intervals, cfg.intervalMs));
            if (Array.IndexOf(intervals, cfg.intervalMs) < 0) refresh.Selected = 1;
            Line("Refresh", refresh, null);
            refresh.Changed += delegate { cfg.intervalMs = intervals[refresh.Selected]; hub.Resize(); hub.PollNow(); Save(); Display(); };

            int[] hist = { 15, 60, 180 };
            var keep = new Segmented("15 min", "1 h", "3 h");
            keep.Selected = Math.Max(0, Array.IndexOf(hist, cfg.historyMinutes));
            if (Array.IndexOf(hist, cfg.historyMinutes) < 0) keep.Selected = 1;
            Line("History", keep, "Kept in memory only.");
            keep.Changed += delegate { cfg.historyMinutes = hist[keep.Selected]; hub.Resize(); Save(); Display(); };

            var temp = new Segmented("°C", "°F");
            temp.Selected = cfg.fahrenheit ? 1 : 0;
            Line("Temperature", temp, null);
            temp.Changed += delegate { cfg.fahrenheit = temp.Selected == 1; Units.Fahrenheit = cfg.fahrenheit; Save(); Display(); };

            var look = new Segmented("", "", "", "") { Swatches = Theme.LevelBg };
            look.Selected = Theme.Level;
            Line("Colors", look, null);
            look.Changed += delegate
            {
                cfg.themeLevel = look.Selected; Save();
                var roots = new System.Collections.Generic.List<Control>(); foreach (Form f in Application.OpenForms) roots.Add(f);
                Theme.Switch(cfg.themeLevel, roots);
                foreach (Form f in Application.OpenForms) try { Theme.TitleBar(f.Handle); } catch { }
                Display();
            };

            var fill = new Segmented("Filled", "Lines");
            fill.Selected = cfg.chartFill ? 0 : 1;
            Line("Charts", fill, null);
            fill.Changed += delegate { cfg.chartFill = fill.Selected == 0; Save(); Display(); };

            var liveT = new Toggle { Checked = cfg.liveTiles };
            Line("Live tiles", liveT, null);
            liveT.Changed += delegate { cfg.liveTiles = liveT.Checked; Save(); Display(); };

            var top = new Toggle { Checked = cfg.alwaysOnTop };
            Line("Always on top", top, null);
            top.Changed += delegate { cfg.alwaysOnTop = top.Checked; var f = FindForm(); if (f != null) f.TopMost = top.Checked; Save(); };

            var tray = new Toggle { Checked = cfg.minimizeToTray };
            Line("Minimize to tray", tray, "Sharing keeps running.");
            tray.Changed += delegate { cfg.minimizeToTray = tray.Checked; Save(); };

            var scale = new Segmented("Off", "Width", "Window");
            scale.Selected = cfg.scaleMode;
            Line("Scale to window", scale, "Tiles keep their columns and grow or shrink with the window: to its width, or to fit all of it.");
            scale.Changed += delegate { cfg.scaleMode = scale.Selected; cfg.scaleCols = 0; Save(); Display(); };

            var reset = new DarkButton("Reset");
            var export = new DarkButton("Export…");
            var import = new DarkButton("Import…");
            Line("Dashboard layout", reset, "Reset puts the default tiles back and removes pinned sensors and groups.");
            Beside(reset, export);
            Beside(export, import);
            reset.Click += delegate
            {
                if (MessageBox.Show(FindForm(), "Reset the dashboard layout? Pinned sensors and groups are removed too.", "Vitals", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                cfg.ResetLayout(); Save();
                if (LayoutReset != null) LayoutReset(this, EventArgs.Empty);
            };
            export.Click += delegate
            {
                using (var dlg = new SaveFileDialog { Filter = "Vitals layout (*.json)|*.json", FileName = "Vitals layout.json", InitialDirectory = Config.Dir, OverwritePrompt = true })
                {
                    if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
                    try { System.IO.File.WriteAllText(dlg.FileName, cfg.LayoutJson(), System.Text.Encoding.UTF8); }
                    catch (Exception ex) { MessageBox.Show(FindForm(), "Couldn't save the layout: " + ex.Message, "Vitals", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                }
            };
            import.Click += delegate
            {
                using (var dlg = new OpenFileDialog { Filter = "Vitals layout (*.json)|*.json|All files (*.*)|*.*", InitialDirectory = Config.Dir })
                {
                    if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
                    string err;
                    try { err = cfg.ApplyLayoutJson(System.IO.File.ReadAllText(dlg.FileName)); }
                    catch (Exception ex) { err = ex.Message; }
                    if (err != null) { MessageBox.Show(FindForm(), err, "Vitals", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                    Save();
                    if (LayoutReset != null) LayoutReset(this, EventArgs.Empty);
                }
            };

            // ---- sharing (local windows only) ----
            if (!hub.IsRemote)
            {
                Section("Sharing");
                var share = new Toggle { Checked = cfg.shareEnabled };
                Line("Share this PC", share, "For other Vitals windows (--host " + Environment.MachineName + ") and browsers on your network.");
                var port = new Field(Server.DefaultPort.ToString(), false) { Width = Theme.S(100) };
                port.Text = cfg.sharePort.ToString();
                Line("Port", port, null);
                shareStatus = Status(port);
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

                var acts = new Toggle { Checked = cfg.shareActions };
                Line("Allow actions", acts, "Volume, media, power and end task, from the web page and other Vitals windows.");
                var key = new Field("Optional", true) { Width = Theme.S(200) };
                Line("Password", key, null);
                var clear = new DarkButton("Clear");
                Beside(key, clear);
                clear.Click += delegate { cfg.shareKey = ""; key.Text = ""; Save(); if (ShareChanged != null) ShareChanged(this, EventArgs.Empty); RefreshStatus(); };
                actStatus = Status(key);
                acts.Changed += delegate { cfg.shareActions = acts.Checked; Save(); if (ShareChanged != null) ShareChanged(this, EventArgs.Empty); RefreshStatus(); };
                key.Box.Leave += delegate
                {
                    if (key.Text.Length == 0) return;
                    cfg.shareKey = Config.HashKey(key.Text); key.Text = "";
                    Save();
                    if (ShareChanged != null) ShareChanged(this, EventArgs.Empty);
                    RefreshStatus();
                };
            }
            else
            {
                Section("Actions");
                var key = new Field(cfg.remoteKey.Length > 0 ? "Saved" : "Password", true) { Width = Theme.S(200) };
                Line("Password of " + hub.MachineName, key, "Set where that PC shares (Allow actions).");
                key.Box.Leave += delegate { if (key.Text.Length == 0) return; cfg.remoteKey = Config.Protect(key.Text); key.Text = ""; Save(); };
            }

            // ---- updates ----
            Section("Updates");
            var check = new DarkButton("Check now");
            Line("Vitals " + Updater.CurrentText, check, BuildInfo.Commit.Length >= 7 ? "Build " + BuildInfo.Commit.Substring(0, 7) : null);
            var page = new DarkButton("Releases");
            Beside(check, page);
            updStatus = Status(check);
            page.Click += delegate { Updater.OpenInBrowser(Updater.ReleasesUrl); };
            check.Click += delegate { CheckForUpdates(true); };

            if (!hub.IsRemote)
            {
                lhmUpdate = new DarkButton("Update") { Enabled = false };
                Line("Libre Hardware Monitor", lhmUpdate, "Downloads the official release, checks it, and replaces its files in place (its settings stay). Windows asks for permission.");
                var lhmPage = new DarkButton("Releases");
                Beside(lhmUpdate, lhmPage);
                lhmUpdStatus = Status(lhmUpdate);
                lhmUpdate.Click += delegate { if (lhmUpdate.Enabled && LhmUpdateClicked != null) LhmUpdateClicked(this, EventArgs.Empty); };
                lhmPage.Click += delegate { Updater.OpenInBrowser(LhmUpdate.ReleasesUrl); };
            }

            var auto = new Toggle { Checked = cfg.autoUpdateCheck };
            Line("Check automatically", auto, "At start and every 12 hours. Nothing installs without your click.");
            auto.Changed += delegate { cfg.autoUpdateCheck = auto.Checked; Save(); };

            // ---- about ----
            Section("About");
            var help = new DarkButton("Website");
            Line("Help", help, null);
            help.Click += delegate { Updater.OpenInBrowser("https://mikelbn.github.io/vitals/"); };
            var folder = new DarkButton("Open folder");
            Line("Settings file", folder, Config.FilePath);
            folder.Click += delegate { try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + Config.FilePath + "\""); } catch { } };
            y += Theme.S(6);
            Small("Made by Claude, directed by MikeLBN. Provided as-is, without guarantees or liability. Reads sensors only; never changes hardware settings.");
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
                if (!hub.Cfg.shareEnabled) { st = "Off"; sc = Theme.Text3; }
                else if (sv == null || !sv.Running) { st = sv != null && sv.Error != null ? sv.Error : "Starting…"; sc = Theme.Warn; }
                else
                {
                    var ips = LhmClient.OwnAddresses();
                    string first = ips.Count > 0 ? ips[0] : Environment.MachineName;
                    st = "On · http://" + first + ":" + sv.Port;
                    if (ips.Count > 1) st += "  (also " + string.Join(", ", ips.GetRange(1, Math.Min(3, ips.Count - 1)).ToArray()) + ")";
                    sc = Theme.Good;
                }
                if (shareStatus.Text != st) shareStatus.Text = st;
                shareStatus.ForeColor = sc;
            }
            if (actStatus != null)
            {
                var cfg = hub.Cfg;
                string at = (cfg.shareActions ? "Actions on" : "Actions off") + (string.IsNullOrEmpty(cfg.shareKey) ? "" : " · password set");
                if (actStatus.Text != at) actStatus.Text = at;
                actStatus.ForeColor = cfg.shareActions ? Theme.Good : Theme.Text3;
            }
            if (lhmStatus == null) return;
            string t; Color c;
            if (hub.IsRemote)
            {
                if (hub.Remote.Connected) { t = "Connected · " + (hub.Remote.Kind ?? "") + " · " + hub.Remote.SensorCount + " readings"; c = Theme.Good; }
                else { t = hub.Remote.Error ?? "Not connected"; c = Theme.Warn; }
            }
            else if (!hub.Cfg.lhmEnabled) { t = "Off"; c = Theme.Text3; }
            else if (hub.Lhm.Connected) { t = "Connected · " + (hub.Lhm.ActiveUrl ?? hub.Lhm.DataUrl).Replace("/data.json", "") + " · " + hub.Lhm.SensorCount + " sensors"; c = Theme.Good; }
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
                            updStatus.Text = u.Tag + " is out · update from the top bar";
                            updStatus.ForeColor = Theme.Good;
                            if (UpdateFound != null) UpdateFound(u);
                        }
                        else if (show) { updStatus.Text = "Up to date"; updStatus.ForeColor = Theme.Text2; }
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
                if (show) { lhmUpdStatus.Text = "Not running, so its version is unknown"; lhmUpdStatus.ForeColor = Theme.Text2; }
                return;
            }
            string have = li.VersionText + " · " + li.Dir;
            if (err != null) { if (show) { lhmUpdStatus.Text = have + " · " + err; lhmUpdStatus.ForeColor = Theme.Warn; } return; }
            if (LhmUpdate.IsNewer(lr, li))
            {
                lhmUpdStatus.Text = have + " · " + lr.Tag + " is out";
                lhmUpdStatus.ForeColor = Theme.Good;
                lhmUpdate.Enabled = true;
                lhmUpdate.Invalidate();
                if (LhmUpdateFound != null) LhmUpdateFound(li, lr);
            }
            else { lhmUpdStatus.Text = have + " · up to date"; lhmUpdStatus.ForeColor = Theme.Text2; }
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
            if (y > Theme.S(30)) y += Theme.S(16);
            var l = new Label { Text = title, Font = Theme.Bold(15), ForeColor = Theme.Text, AutoSize = true, Location = new Point(X, y), BackColor = Theme.Bg };
            Controls.Add(l);
            y += l.PreferredHeight + Theme.S(12);
        }

        readonly ToolTip tips = new ToolTip { InitialDelay = 400, AutoPopDelay = 12000 };
        int LabelW { get { return Theme.S(220); } }

        /// <summary>One setting: its name on the left, the control on the right; tip shows on hovering the name.</summary>
        Control Line(string title, Control c, string tip)
        {
            int h = c != null ? c.Height : Theme.S(30);
            var l = new Label
            {
                Text = title, Font = Theme.Font(13), ForeColor = Theme.Text, AutoSize = true, Location = new Point(X, y),
                BackColor = Theme.Bg, UseMnemonic = false
            };
            Controls.Add(l);
            l.Top = y + Math.Max(0, (h - l.PreferredHeight) / 2);
            if (!string.IsNullOrEmpty(tip)) { tips.SetToolTip(l, tip); if (c != null) tips.SetToolTip(c, tip); }
            if (c != null) { c.Location = new Point(X + LabelW, y); Controls.Add(c); }
            y += h + Theme.S(12);
            return c ?? l;
        }

        /// <summary>A second control right of the first.</summary>
        void Beside(Control first, Control c)
        {
            c.Location = new Point(first.Right + Theme.S(8), first.Top + (first.Height - c.Height) / 2);
            Controls.Add(c);
        }

        /// <summary>A status line under a control (connection, updates, sharing).</summary>
        Label Status(Control under)
        {
            var l = new Label
            {
                Text = "", Font = Theme.Font(12), ForeColor = Theme.Text2, AutoSize = true, MaximumSize = new Size(Col - LabelW, 0),
                Location = new Point(X + LabelW, under.Bottom + Theme.S(4)), BackColor = Theme.Bg, UseMnemonic = false
            };
            Controls.Add(l);
            y = Math.Max(y, under.Bottom + Theme.S(4) + Theme.S(18) + Theme.S(12));
            return l;
        }

        void Small(string text)
        {
            var l = new Label
            {
                Text = text, Font = Theme.Font(12), ForeColor = Theme.Text3, AutoSize = true, MaximumSize = new Size(Col, 0),
                Location = new Point(X, y), BackColor = Theme.Bg, UseMnemonic = false
            };
            Controls.Add(l);
            y += l.PreferredHeight + Theme.S(8);
        }
    }
}
