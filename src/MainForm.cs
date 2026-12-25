// Vitals - the main window.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Vitals
{
    sealed class MainForm : Form
    {
        readonly Hub hub;
        readonly Header header;
        readonly Dashboard dash;
        readonly SensorsView sensors;
        readonly SettingsView settings;
        readonly ProcessesView procs;
        readonly Timer saveTimer = new Timer { Interval = 800 };
        readonly Timer updateTimer = new Timer { Interval = 12 * 3600 * 1000 };
        UpdateInfo update;
        LhmInstall lhmInst;
        LhmRelease lhmRel;
        bool lhmBusy;
        bool lastConnected, lastProcs;
        readonly string nameGiven;

        public MainForm(Hub h) : this(h, null) { }

        /// <param name="name">--name: the window title for a watched PC (otherwise its own name)</param>
        public MainForm(Hub h, string name)
        {
            hub = h;
            nameGiven = name;
            var cfg = hub.Cfg;
            Text = TitleText();
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Font(13);
            AutoScaleMode = AutoScaleMode.None;
            MinimumSize = new Size(Theme.S(560), Theme.S(420));
            StartPosition = FormStartPosition.Manual;
            TopMost = cfg.alwaysOnTop;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var work = Screen.PrimaryScreen.WorkingArea;
            var size = new Size(Math.Min(work.Width - 40, Theme.S(1360)), Math.Min(work.Height - 40, Theme.S(900)));
            var b = new Rectangle(work.X + (work.Width - size.Width) / 2, work.Y + (work.Height - size.Height) / 2, size.Width, size.Height);
            if (cfg.winW > 200 && cfg.winH > 200 && cfg.winX != int.MinValue)
            {
                var saved = new Rectangle(cfg.winX, cfg.winY, cfg.winW, cfg.winH);
                foreach (var s in Screen.AllScreens)
                    if (s.WorkingArea.IntersectsWith(new Rectangle(saved.X + 40, saved.Y, Math.Max(1, saved.Width - 80), 40))) { b = saved; break; }
            }
            Bounds = b;
            if (cfg.winMax) WindowState = FormWindowState.Maximized;

            header = new Header(hub);
            header.RangeSeconds = cfg.chartSeconds;
            header.MaxRange = () => Math.Max(60, cfg.historyMinutes * 60);
            dash = new Dashboard(hub) { Dock = DockStyle.Fill, RangeSeconds = cfg.chartSeconds };
            sensors = new SensorsView(hub) { Dock = DockStyle.Fill, RangeSeconds = cfg.chartSeconds, Visible = false };
            settings = new SettingsView(hub) { Dock = DockStyle.Fill, Visible = false };
            procs = new ProcessesView(hub) { Dock = DockStyle.Fill, Visible = false };
            header.ShowProcesses = lastProcs = procs.Available;
            Controls.Add(procs);
            Controls.Add(dash);
            Controls.Add(sensors);
            Controls.Add(settings);
            Controls.Add(header);

            header.PageChanged += delegate { ShowPage(header.Page); };
            header.RangeChanged += delegate
            {
                cfg.chartSeconds = header.RangeSeconds;
                dash.RangeSeconds = sensors.RangeSeconds = header.RangeSeconds;
                dash.Invalidate(); sensors.Invalidate();
                SaveSoon();
            };
            header.StatusClicked += delegate { header.SetPage(Header.SettingsPage); };
            header.UpdateClicked += delegate { InstallUpdate(); };
            header.LhmUpdateClicked += delegate { InstallLhmUpdate(); };
            header.LogoClicked += delegate { SetDash(!dashMode); };
            settings.LhmUpdateClicked += delegate { InstallLhmUpdate(); };
            dash.SensorClicked += s => { header.SetPage(Header.SensorsPage); sensors.Select(s); };
            dash.SetupClicked += delegate { header.SetPage(Header.SettingsPage); };
            sensors.PinsChanged += delegate { dash.Relayout(); SaveSoon(); };
            settings.Changed += delegate { SaveSoon(); };
            settings.ShareChanged += delegate { ApplySharing(); header.Invalidate(); };
            settings.LayoutReset += delegate { dash.Relayout(); };
            dash.LayoutChanged += delegate { SaveSoon(); };
            procs.Changed += delegate { SaveSoon(); };
            sensors.Shown = () => dash.ShownIds();
            settings.DisplayChanged += delegate
            {
                if (header.RangeSeconds > cfg.historyMinutes * 60) { header.RangeSeconds = cfg.historyMinutes * 60; cfg.chartSeconds = header.RangeSeconds; dash.RangeSeconds = sensors.RangeSeconds = header.RangeSeconds; }
                header.Invalidate(); dash.Relayout(); sensors.Invalidate();
            };
            settings.UpdateFound += u => { update = u; header.UpdateText = "Update to " + u.Tag; header.Invalidate(); };
            settings.LhmUpdateFound += (i, r) => { if (lhmBusy) return; lhmInst = i; lhmRel = r; header.LhmUpdateText = "Update LHM to " + r.Tag; header.Invalidate(); };
            saveTimer.Tick += delegate { saveTimer.Stop(); SaveNow(); };
            updateTimer.Tick += delegate { if (cfg.autoUpdateCheck) settings.CheckForUpdates(false); };

            hub.Updated += OnUpdated;
            ApplySharing();
        }

        string TitleText()
        {
            if (!hub.IsRemote) return "Vitals";
            string machine = nameGiven ?? hub.Remote.MachineName ?? hub.Remote.Host;
            return "Vitals · " + machine + " (" + hub.Remote.Host + ")";
        }

        /// <summary>Starts or stops sharing this PC's data, as the settings say (never in a window that watches another PC).</summary>
        void ApplySharing()
        {
            if (hub.IsRemote) return;
            var cfg = hub.Cfg;
            if (!cfg.shareEnabled) { if (hub.Share != null) hub.Share.Stop(); return; }
            if (hub.Share == null) hub.Share = new Server { Picture = WebPicture, Act = hub.RunHere };
            hub.Share.KeyHash = cfg.shareKey ?? "";
            hub.Share.ActionsOn = hub.ActionsAllowed;
            if (!hub.Share.Running || hub.Share.Port != cfg.sharePort) hub.Share.Start(cfg.sharePort);
            settings.Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.DarkTitleBar(Handle, 0x14100E);   // BGR of Theme.Bg
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (hub.Cfg.autoUpdateCheck)
            {
                var once = new Timer { Interval = 8000 };
                once.Tick += delegate { once.Stop(); once.Dispose(); settings.CheckForUpdates(false); };
                once.Start();
                updateTimer.Start();
            }
        }

        void ShowPage(int p)
        {
            dash.Visible = p == Header.DashboardPage;
            sensors.Visible = p == Header.SensorsPage;
            procs.Visible = p == Header.ProcessesPage;
            settings.Visible = p == Header.SettingsPage;
            Control c = p == Header.DashboardPage ? (Control)dash : p == Header.SensorsPage ? (Control)sensors : p == Header.ProcessesPage ? (Control)procs : settings;
            c.Focus();
        }

        void OnUpdated(object sender, EventArgs e)
        {
            if (hub.SourceConnected != lastConnected) { lastConnected = hub.SourceConnected; header.Invalidate(); dash.Relayout(); }
            if (hub.IsRemote)
            {
                string t = TitleText();
                if (t != Text) Text = t;
                if (procs.Available != lastProcs)
                {
                    lastProcs = header.ShowProcesses = procs.Available;
                    if (!lastProcs && header.Page == Header.ProcessesPage) header.SetPage(Header.DashboardPage);
                    header.Invalidate();
                }
            }
            if (WindowState == FormWindowState.Minimized) return;     // nothing to draw: keep collecting history only
            if (dash.Visible) dash.Invalidate();
            else if (sensors.Visible) sensors.Invalidate();
        }

        void InstallUpdate()
        {
            if (update == null) return;
            if (MessageBox.Show(this, update.Tag + " is available (you have " + Updater.CurrentText + ").\r\n\r\nDownload it and restart Vitals now?", "Vitals update",
                                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string tok = Config.Unprotect(hub.Cfg.updateToken);
            Cursor = Cursors.WaitCursor;
            try
            {
                Updater.Install(update, tok, t => { header.UpdateText = t; header.Refresh(); });
                SaveNow();
                Close();
            }
            catch (Exception ex)
            {
                Cursor = Cursors.Default;
                header.UpdateText = "Update to " + update.Tag; header.Invalidate();
                MessageBox.Show(this, "The update didn't work:\r\n\r\n" + ex.Message + "\r\n\r\nYou can also download it from " + Updater.ReleasesUrl, "Vitals update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void InstallLhmUpdate()
        {
            if (lhmInst == null || lhmRel == null || lhmBusy || hub.IsRemote) return;
            var inst = lhmInst; var rel = lhmRel;
            string q = "Libre Hardware Monitor " + rel.Tag + " is available (you have " + inst.VersionText + " in " + inst.Dir + ").\r\n\r\n" +
                       "Vitals downloads the official release from GitHub, checks it, " + (inst.Pid != 0 ? "closes Libre Hardware Monitor, " : "") +
                       "replaces its files in that folder (its settings stay)" + (inst.Pid != 0 ? " and starts it again" : "") + ". " +
                       (inst.Pid != 0 && inst.Elevated && !LhmUpdate.SelfElevated ? "It runs as administrator, so Windows asks for permission.\r\n\r\n" : "\r\n\r\n") +
                       "Update Libre Hardware Monitor now?";
            if (MessageBox.Show(this, q, "Libre Hardware Monitor update", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            lhmBusy = true;
            Action<string> status = t => { try { BeginInvoke(new Action(() => { header.LhmUpdateText = t; header.Invalidate(); })); } catch { } };
            var th = new System.Threading.Thread(() =>
            {
                string err = null;
                try { LhmUpdate.Install(inst, rel, status, false); } catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        lhmBusy = false;
                        if (err == null)
                        {
                            header.LhmUpdateText = null; lhmInst = null; lhmRel = null;
                            settings.LhmUpdateDone("Libre Hardware Monitor is now " + rel.Tag + " (in " + inst.Dir + ").", true);
                        }
                        else
                        {
                            header.LhmUpdateText = "Update LHM to " + rel.Tag;
                            settings.LhmUpdateDone("The update didn't work: " + err, false);
                            MessageBox.Show(this, "The Libre Hardware Monitor update didn't work:\r\n\r\n" + err + "\r\n\r\nVitals opens its release page now, so you can download it there.",
                                            "Libre Hardware Monitor update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            LhmUpdate.OpenReleasePage(rel);
                        }
                        header.Invalidate();
                    }));
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        // ---- dash mode: fullscreen with the screen kept on; the logo or Esc ends it ----
        bool dashMode;
        FormWindowState dashPrevState;
        Rectangle dashPrevBounds;
        public bool DashMode { get { return dashMode; } }

        public void SetDash(bool on)
        {
            if (on == dashMode) return;
            dashMode = on;
            header.Dash = on;
            if (on)
            {
                dashPrevState = WindowState;
                dashPrevBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;     // so the borderless window covers the taskbar
                FormBorderStyle = FormBorderStyle.None;
                Bounds = Screen.FromControl(this).Bounds;
                TopMost = true;
                Native.KeepAwake(true);
            }
            else
            {
                Native.KeepAwake(false);
                TopMost = hub.Cfg.alwaysOnTop;
                FormBorderStyle = FormBorderStyle.Sizable;
                Bounds = dashPrevBounds;
                WindowState = dashPrevState == FormWindowState.Minimized ? FormWindowState.Normal : dashPrevState;
                Native.DarkTitleBar(Handle, 0x14100E);
            }
            header.Invalidate();
            dash.Relayout();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape && dashMode) { SetDash(false); return true; }
            if (keyData == Keys.F11) { SetDash(!dashMode); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // the shared web page shows this dashboard: a hidden copy draws it at the browser's size
        Dashboard webDash;

        byte[] WebPicture(int w, int h, float dpr)
        {
            Bitmap bmp = null;
            try
            {
                Invoke(new Action(() =>
                {
                    if (webDash == null) webDash = new Dashboard(hub);
                    webDash.RangeSeconds = dash.RangeSeconds;
                    bmp = webDash.Snapshot(w, h, dpr);
                }));
            }
            catch { return null; }
            if (bmp == null) return null;
            using (bmp)
            using (var ms = new System.IO.MemoryStream())
            {
                bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                return ms.ToArray();
            }
        }

        void SaveSoon() { saveTimer.Stop(); saveTimer.Start(); }

        void SaveNow()
        {
            var cfg = hub.Cfg;
            var r = dashMode ? dashPrevBounds : WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            if (r.Width > 200 && r.Height > 200) { cfg.winX = r.X; cfg.winY = r.Y; cfg.winW = r.Width; cfg.winH = r.Height; }
            cfg.winMax = dashMode ? dashPrevState == FormWindowState.Maximized : WindowState == FormWindowState.Maximized;
            cfg.Save(Config.FilePath);
        }

        protected override void OnResizeEnd(EventArgs e) { base.OnResizeEnd(e); SaveSoon(); }

        // ---- minimize to tray: the window hides and an icon waits in the notification area; collecting and sharing go on ----
        NotifyIcon tray;
        FormWindowState shownState = FormWindowState.Normal;
        public static readonly int ShowMessage = Native.RegisterWindowMessage("Vitals.Show." + (Config.Profile ?? "main"));
        public bool InTray { get { return tray != null && tray.Visible; } }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized) { if (hub.Cfg.minimizeToTray && Visible) ToTray(); }
            else shownState = WindowState;
        }

        public void ToTray()
        {
            if (tray == null)
            {
                tray = new NotifyIcon { Icon = Icon };
                tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) FromTray(); };
                var m = Menus.New();
                Menus.Item(m, "Open", FromTray);
                Menus.Item(m, "Exit", () => { FromTray(); Close(); });
                tray.ContextMenuStrip = m;
            }
            string t = Text + (hub.Share != null && hub.Share.Running ? " · sharing" : "");
            tray.Text = t.Length > 63 ? t.Substring(0, 63) : t;
            tray.Visible = true;
            Hide();
        }

        public void FromTray()
        {
            if (tray != null) tray.Visible = false;
            Show();
            WindowState = shownState;
            Activate();
        }

        protected override void WndProc(ref Message m)
        {
            // a second start of the same shortcut while this window is in the tray
            if (m.Msg == ShowMessage && ShowMessage != 0) { if (!Visible || WindowState == FormWindowState.Minimized) FromTray(); else Activate(); return; }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (dashMode) SetDash(false);
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            SaveNow();
            hub.Updated -= OnUpdated;
            base.OnFormClosing(e);
        }

        // for the tests' pictures
        public void OpenTileForPreview(string key) { dash.PreviewOpen(key); }
        public void ShowPageForPreview(int p, Sensor select) { header.SetPage(p); ShowPage(p); if (select != null) sensors.Select(select); }

        /// <summary>The window's inside drawn at any size (a window can't be bigger than the screen; its parts can).</summary>
        public Bitmap RenderPreview(Size size)
        {
            Control page = dash.Visible ? (Control)dash : sensors.Visible ? (Control)sensors : procs.Visible ? (Control)procs : settings;
            header.Dock = DockStyle.None; page.Dock = DockStyle.None;
            header.Bounds = new Rectangle(0, 0, size.Width, header.Height);
            page.Bounds = new Rectangle(0, header.Height, size.Width, size.Height - header.Height);
            page.PerformLayout();
            Application.DoEvents();
            var bmp = new Bitmap(size.Width, size.Height);
            header.DrawToBitmap(bmp, header.Bounds);
            page.DrawToBitmap(bmp, page.Bounds);
            return bmp;
        }
    }
}
