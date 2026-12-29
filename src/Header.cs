// Vitals - the bar at the top: app name, pages, time range and where the data comes from.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Vitals
{
    sealed class Header : Canvas
    {
        public const int DashboardPage = 0, SensorsPage = 1, ProcessesPage = 2, SettingsPage = 3;
        static readonly string[] PageNames = { "Dashboard", "Sensors", "Processes", "Settings" };
        public bool ShowProcesses = true;    // off in windows that watch another PC through Libre Hardware Monitor only
        public static readonly int[] Ranges = { 60, 300, 900, 3600 };
        static readonly string[] RangeNames = { "1 min", "5 min", "15 min", "1 h" };

        public int Page;
        public int RangeSeconds = 300;
        public string UpdateText;           // "Update to v1.0.5" when a newer release is out (or the install's progress)
        public string LhmUpdateText;        // "Update LHM to v0.9.6" when a newer Libre Hardware Monitor is out (or its progress)
        public Func<int> MaxRange;          // the longest range the kept history covers
        readonly Hub hub;

        public event EventHandler PageChanged, RangeChanged, StatusClicked, UpdateClicked, LhmUpdateClicked, LogoClicked;
        public bool Dash;                   // dash mode: fullscreen, screen kept on (the logo turns it on and off)

        readonly List<KeyValuePair<RectangleF, Action>> hits = new List<KeyValuePair<RectangleF, Action>>();
        int hover = -1;

        public Header(Hub h)
        {
            hub = h;
            Height = Theme.S(56);
            Dock = DockStyle.Top;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = -1;
            for (int i = 0; i < hits.Count; i++) if (hits[i].Key.Contains(e.Location)) { h = i; break; }
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            if (h != hover) { hover = h; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
                for (int i = 0; i < hits.Count; i++) if (hits[i].Key.Contains(e.Location)) { hits[i].Value(); break; }
            base.OnMouseDown(e);
        }

        public void SetPage(int p) { if (p != Page) { Page = p; Invalidate(); if (PageChanged != null) PageChanged(this, EventArgs.Empty); } }

        protected override void Render(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            Draw.Setup(g);
            hits.Clear();
            float cy = Height / 2f;
            float x = Theme.F(18);

            // name
            var ir = new RectangleF(x, cy - Theme.F(11), Theme.F(22), Theme.F(22));
            var nf = Theme.Bold(16);
            var logo = new RectangleF(ir.X - Theme.F(6), cy - Theme.F(16), Theme.F(36) + Draw.Measure(g, "Vitals", nf).Width, Theme.F(32));
            bool lh = hover == hits.Count;
            if (lh) Draw.FillRound(g, logo, Theme.F(8), Theme.Panel);
            Draw.FillRound(g, ir, Theme.F(6), Dash ? Theme.Accent : Theme.A(Theme.Accent, 40));
            Draw.Icon(g, "pulse", new RectangleF(ir.X + Theme.F(3), ir.Y + Theme.F(3), ir.Width - Theme.F(6), ir.Height - Theme.F(6)), Dash ? Theme.OnAccent : Theme.Accent);
            hits.Add(new KeyValuePair<RectangleF, Action>(logo, () => { if (LogoClicked != null) LogoClicked(this, EventArgs.Empty); }));
            x += Theme.F(30);
            x += Draw.Text(g, "Vitals", nf, Theme.Text, x, cy - Draw.Measure(g, "Vitals", nf).Height / 2, 0) + Theme.F(26);

            // pages
            var tf = Theme.Font(13.5f);
            var tb = Theme.Bold(13.5f);
            for (int i = 0; i < PageNames.Length; i++)
            {
                if (i == ProcessesPage && !ShowProcesses) continue;
                if (i == SettingsPage) continue;       // the cog at the right
                int idx = i;
                var f = i == Page ? tb : tf;
                var sz = Draw.Measure(g, PageNames[i], f);
                var r = new RectangleF(x, cy - Theme.F(15), sz.Width + Theme.F(24), Theme.F(30));
                bool hv = hover == hits.Count;
                if (i == Page) Draw.FillRound(g, r, Theme.F(4), Theme.Panel2);
                else if (hv) Draw.FillRound(g, r, Theme.F(4), Theme.Panel);
                Draw.Text(g, PageNames[i], f, i == Page ? Theme.Text : (hv ? Theme.Text : Theme.Text2), r.X + r.Width / 2, cy - sz.Height / 2, 1);
                hits.Add(new KeyValuePair<RectangleF, Action>(r, () => SetPage(idx)));
                x = r.Right + Theme.F(4);
            }
            float leftEnd = x + Theme.F(16);

            // right side, from the right edge
            float rx = Width - Theme.F(14);
            var sf = Theme.Font(12.5f);

            // settings: a cog at the right edge, after the source status
            {
                var cr = new RectangleF(rx - Theme.F(32), cy - Theme.F(16), Theme.F(32), Theme.F(32));
                bool sel = Page == SettingsPage, hv = hover == hits.Count;
                if (sel) Draw.FillRound(g, cr, Theme.F(4), Theme.Panel2);
                else if (hv) Draw.FillRound(g, cr, Theme.F(4), Theme.Panel);
                Draw.Icon(g, "cog", new RectangleF(cr.X + Theme.F(7), cr.Y + Theme.F(7), cr.Width - Theme.F(14), cr.Height - Theme.F(14)), sel || hv ? Theme.Text : Theme.Text2);
                hits.Add(new KeyValuePair<RectangleF, Action>(cr, () => SetPage(SettingsPage)));
                rx = cr.X - Theme.F(8);
            }

            // source status
            bool on = hub.SourceConnected;
            bool off = !hub.IsRemote && !hub.Cfg.lhmEnabled;
            string st;
            if (hub.IsRemote) st = on ? hub.MachineName + (hub.Remote.Kind == "Vitals" ? " · Vitals" : " · Libre Hardware Monitor") : "Can't reach " + hub.Remote.Host;
            else st = off ? "Libre Hardware Monitor off" : on ? "Libre Hardware Monitor" : "Libre Hardware Monitor not found";
            if (!hub.IsRemote && hub.Share != null && hub.Share.Running) st += " · sharing";
            var ssz = Draw.Measure(g, st, sf);
            var sr = new RectangleF(rx - ssz.Width - Theme.F(34), cy - Theme.F(14), ssz.Width + Theme.F(34), Theme.F(28));
            if (sr.X > leftEnd)
            {
                bool hv = hover == hits.Count;
                Draw.FillRound(g, sr, sr.Height / 2, hv ? Theme.Hover : Theme.Panel);
                Draw.Dot(g, sr.X + Theme.F(15), cy, Theme.F(4), off ? Theme.Text3 : on ? Theme.Good : Theme.Bad);
                Draw.Text(g, st, sf, on ? Theme.Text2 : Theme.Text, sr.X + Theme.F(26), cy - ssz.Height / 2, 0);
                hits.Add(new KeyValuePair<RectangleF, Action>(sr, () => { if (StatusClicked != null) StatusClicked(this, EventArgs.Empty); }));
                rx = sr.X - Theme.F(10);
            }

            // updates available: Vitals, then Libre Hardware Monitor
            Pill(g, UpdateText, UpdateClicked, cy, leftEnd, ref rx);
            Pill(g, LhmUpdateText, LhmUpdateClicked, cy, leftEnd, ref rx);

            // time range (dashboard and sensors)
            if (Page == DashboardPage || Page == SensorsPage)
            {
                float w = 0;
                var ws = new float[Ranges.Length];
                for (int i = 0; i < Ranges.Length; i++) { ws[i] = Draw.Measure(g, RangeNames[i], sf).Width + Theme.F(18); w += ws[i]; }
                var box = new RectangleF(rx - w - Theme.F(6), cy - Theme.F(14), w + Theme.F(6), Theme.F(28));
                if (box.X > leftEnd)
                {
                    Draw.FillRound(g, box, Theme.F(4), Theme.Panel);
                    float bx = box.X + Theme.F(3);
                    int max = MaxRange != null ? MaxRange() : int.MaxValue;
                    for (int i = 0; i < Ranges.Length; i++)
                    {
                        int sec = Ranges[i];
                        var cr = new RectangleF(bx, box.Y + Theme.F(3), ws[i], box.Height - Theme.F(6));
                        bool sel = sec == RangeSeconds, hv = hover == hits.Count, allowed = sec <= max;
                        if (sel) Draw.FillRound(g, cr, Theme.F(3), Theme.Hover);
                        else if (hv && allowed) Draw.FillRound(g, cr, Theme.F(3), Theme.A(Theme.Hover, 120));
                        var f = sel ? Theme.Bold(12.5f) : sf;
                        Draw.Text(g, RangeNames[i], f, sel ? Theme.Text : allowed ? Theme.Text2 : Theme.Text3, cr.X + cr.Width / 2, cy - Draw.Measure(g, RangeNames[i], f).Height / 2, 1);
                        if (allowed) hits.Add(new KeyValuePair<RectangleF, Action>(cr, () => { RangeSeconds = sec; Invalidate(); if (RangeChanged != null) RangeChanged(this, EventArgs.Empty); }));
                        else hits.Add(new KeyValuePair<RectangleF, Action>(RectangleF.Empty, () => { }));
                        bx += ws[i];
                    }
                }
            }

            using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        }

        void Pill(Graphics g, string u, EventHandler clicked, float cy, float leftEnd, ref float rx)
        {
            if (string.IsNullOrEmpty(u)) return;
            var usz = Draw.Measure(g, u, Theme.Bold(12.5f));
            var ur = new RectangleF(rx - usz.Width - Theme.F(24), cy - Theme.F(14), usz.Width + Theme.F(24), Theme.F(28));
            if (ur.X <= leftEnd) return;
            bool hv = hover == hits.Count;
            Draw.FillRound(g, ur, ur.Height / 2, hv ? Theme.Mix(Theme.Accent, Color.White, 0.12f) : Theme.Accent);
            Draw.Text(g, u, Theme.Bold(12.5f), Theme.OnAccent, ur.X + ur.Width / 2, cy - usz.Height / 2, 1);
            hits.Add(new KeyValuePair<RectangleF, Action>(ur, () => { if (clicked != null) clicked(this, EventArgs.Empty); }));
            rx = ur.X - Theme.F(10);
        }
    }
}
