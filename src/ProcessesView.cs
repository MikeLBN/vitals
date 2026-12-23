// Vitals - a small task manager: every process with CPU, memory and I/O; search, sort, end task, end process tree,
// priority, open file location. Reads only while the page is open.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Vitals
{
    sealed class ProcessesView : Canvas
    {
        readonly ProcSampler sampler = new ProcSampler();
        readonly Hub hub;
        /// <summary>This PC, or another PC whose Vitals shares its processes (then read-only).</summary>
        public bool Available { get { return !hub.IsRemote || hub.RemoteProcs != null; } }
        bool ReadOnly { get { return hub.IsRemote; } }
        List<Proc> Source { get { return hub.IsRemote ? (hub.RemoteProcs ?? new List<Proc>()) : sampler.List; } }
        readonly Field search;
        readonly DarkButton endBtn, treeBtn;
        readonly Timer timer = new Timer { Interval = 1500 };
        readonly List<Proc> rows = new List<Proc>();
        int sortCol = 2; bool sortDesc = true;
        Proc selected; int selectedPid = -1; long selectedCreate;
        int hoverRow = -1, hoverHead = -1;
        float scroll;
        string message; DateTime messageUntil;

        static readonly string[] Cols = { "Name", "PID", "CPU", "Memory", "I/O", "Threads" };

        float HeadH { get { return Theme.F(58); } }
        float RowH { get { return Theme.F(28); } }

        public ProcessesView(Hub h)
        {
            hub = h;
            search = new Field("Search processes", false);
            search.Box.TextChanged += delegate { scroll = 0; Rebuild(); Invalidate(); };
            endBtn = new DarkButton("End task");
            treeBtn = new DarkButton("End process tree");
            endBtn.Click += delegate { EndTask(selected); };
            treeBtn.Click += delegate { EndTree(selected); };
            Controls.Add(search); Controls.Add(endBtn); Controls.Add(treeBtn);
            timer.Tick += delegate { Refresh2(); };
            if (hub.IsRemote)
            {
                endBtn.Visible = treeBtn.Visible = false;
                hub.Updated += delegate { if (Visible) { Rebuild(); Invalidate(); } };
            }
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            search.SetBounds(Theme.S(18), Theme.S(12), Theme.S(300), Theme.S(34));
            treeBtn.Location = new Point(Width - Theme.S(18) - treeBtn.Width, Theme.S(13));
            endBtn.Location = new Point(treeBtn.Left - Theme.S(8) - endBtn.Width, Theme.S(13));
            base.OnLayout(e);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible && !hub.IsRemote)
            {
                sampler.Sample();                 // the first round only sets the starting point for CPU and I/O
                var once = new Timer { Interval = 400 };
                once.Tick += delegate { once.Stop(); once.Dispose(); Refresh2(); };
                once.Start();
                timer.Start();
            }
            else timer.Stop();
        }

        void Refresh2()
        {
            var f = FindForm();
            if (!Visible || (f != null && f.WindowState == FormWindowState.Minimized)) return;
            if (!hub.IsRemote) try { sampler.Sample(); } catch { }
            Rebuild();
            Invalidate();
        }

        void Rebuild()
        {
            string q = search.Text.Trim();
            rows.Clear();
            foreach (var p in Source)
                if (q.Length == 0 || p.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || p.Pid.ToString() == q) rows.Add(p);
            Comparison<Proc> cmp;
            switch (sortCol)
            {
                case 0: cmp = (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); break;
                case 1: cmp = (a, b) => a.Pid.CompareTo(b.Pid); break;
                case 3: cmp = (a, b) => a.PrivateWs.CompareTo(b.PrivateWs); break;
                case 4: cmp = (a, b) => a.Io.CompareTo(b.Io); break;
                case 5: cmp = (a, b) => a.Threads.CompareTo(b.Threads); break;
                default: cmp = (a, b) => a.Cpu != b.Cpu ? a.Cpu.CompareTo(b.Cpu) : a.PrivateWs.CompareTo(b.PrivateWs); break;
            }
            rows.Sort((a, b) => { int r = cmp(a, b); if (r == 0) r = a.Pid.CompareTo(b.Pid); return sortDesc ? -r : r; });
            selected = null;
            foreach (var p in rows) if (p.Pid == selectedPid && p.CreateTime == selectedCreate) { selected = p; break; }
            endBtn.Enabled = treeBtn.Enabled = selected != null && !ReadOnly;
            float max = Math.Max(0, rows.Count * RowH - (Height - HeadH - Theme.F(60)));
            if (scroll > max) scroll = max;
        }

        // ---- geometry ----

        float[] ColRights()
        {
            float r = Width - Theme.F(28);
            // right edges of Threads, I/O, Memory, CPU, PID
            var e = new float[6];
            e[5] = r; e[4] = r - Theme.F(84); e[3] = e[4] - Theme.F(104); e[2] = e[3] - Theme.F(110); e[1] = e[2] - Theme.F(84); e[0] = e[1] - Theme.F(84);
            return e;
        }

        int RowAt(Point p)
        {
            float top = HeadH + Theme.F(30);
            if (p.Y < top || p.Y > Height - Theme.F(30)) return -1;
            int i = (int)((p.Y - top + scroll) / RowH);
            return i >= 0 && i < rows.Count ? i : -1;
        }

        int HeadAt(Point p)
        {
            if (p.Y < HeadH || p.Y > HeadH + Theme.F(28)) return -1;
            var e = ColRights();
            if (p.X < e[0] - Theme.F(70)) return 0;
            for (int c = 1; c < 6; c++) if (p.X <= e[c] + Theme.F(4)) return c;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int r = RowAt(e.Location), h = HeadAt(e.Location);
            if (r != hoverRow || h != hoverHead) { hoverRow = r; hoverHead = h; Invalidate(); }
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hoverRow = hoverHead = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            int h = HeadAt(e.Location);
            if (h >= 0 && e.Button == MouseButtons.Left)
            {
                if (sortCol == h) sortDesc = !sortDesc; else { sortCol = h; sortDesc = h >= 2; }
                Rebuild(); Invalidate();
                return;
            }
            int r = RowAt(e.Location);
            if (r >= 0)
            {
                Select(rows[r]);
                if (e.Button == MouseButtons.Right && !ReadOnly) ShowMenu(rows[r], e.Location);
            }
            base.OnMouseDown(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete && selected != null && !ReadOnly) { EndTask(selected); e.Handled = true; }
            if ((e.KeyCode == Keys.Down || e.KeyCode == Keys.Up) && rows.Count > 0)
            {
                int i = selected != null ? rows.IndexOf(selected) : -1;
                i = Math.Max(0, Math.Min(rows.Count - 1, i + (e.KeyCode == Keys.Down ? 1 : -1)));
                Select(rows[i]);
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }

        void Select(Proc p)
        {
            selected = p; selectedPid = p.Pid; selectedCreate = p.CreateTime;
            endBtn.Enabled = treeBtn.Enabled = !ReadOnly;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            float max = Math.Max(0, rows.Count * RowH - (Height - HeadH - Theme.F(60)));
            scroll = Math.Max(0, Math.Min(max, scroll - e.Delta * Theme.F(0.6f)));
            Invalidate();
            base.OnMouseWheel(e);
        }

        protected override void OnMouseEnter(EventArgs e) { if (!search.Box.Focused) Focus(); base.OnMouseEnter(e); }

        // ---- actions ----

        void Say(string text) { message = text; messageUntil = DateTime.Now.AddSeconds(8); Invalidate(); }

        void EndTask(Proc p)
        {
            if (p == null) return;
            string err = ProcSampler.Kill(p);
            Say(err == null ? "Ended " + p.Name + " (" + p.Pid + ")." : "Couldn't end " + p.Name + ": " + err);
            Refresh2();
        }

        void EndTree(Proc p)
        {
            if (p == null) return;
            var tree = sampler.Tree(p);
            string q = tree.Count > 1 ? "End " + p.Name + " and the " + (tree.Count - 1) + " processes it started?" : "End " + p.Name + "?";
            if (MessageBox.Show(FindForm(), q + "\r\n\r\nUnsaved work in them will be lost.", "End process tree", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            int failed = 0; string why = null;
            for (int i = tree.Count - 1; i >= 0; i--)
            {
                string err = ProcSampler.Kill(tree[i]);
                if (err != null) { failed++; why = err; }
            }
            Say(failed == 0 ? "Ended " + tree.Count + (tree.Count == 1 ? " process." : " processes.") : "Ended " + (tree.Count - failed) + " of " + tree.Count + " processes. " + why);
            Refresh2();
        }

        void ShowMenu(Proc p, Point at)
        {
            var m = Menus.New();
            Menus.Item(m, "End task", () => EndTask(p));
            Menus.Item(m, "End process tree", () => EndTree(p));
            m.Items.Add(new ToolStripSeparator());
            var pri = Menus.Item(m, "Set priority", null);
            int cur = ProcSampler.GetPriority(p);
            for (int i = ProcSampler.PriorityNames.Length - 1; i >= 0; i--)
            {
                int idx = i;
                var it = Menus.Item(pri, ProcSampler.PriorityNames[i], () =>
                {
                    string err = ProcSampler.SetPriority(p, idx);
                    Say(err == null ? p.Name + " now runs at " + ProcSampler.PriorityNames[idx].ToLowerInvariant() + " priority." : "Couldn't change the priority of " + p.Name + ": " + err);
                });
                it.Checked = i == cur;
            }
            pri.Enabled = cur >= 0;
            Menus.Item(m, "Open file location", () => { string err = ProcSampler.OpenLocation(p); if (err != null) Say(err); });
            Menus.Item(m, "Copy name", () => { try { Clipboard.SetText(p.Name); } catch { } });
            m.Show(this, at);
        }

        // ---- painting ----

        protected override void Render(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            Draw.Setup(g);
            float left = Theme.F(18);
            var ed = ColRights();
            float hy = HeadH;
            var hf = Theme.Font(12); var hb = Theme.Bold(12);
            for (int c = 0; c < 6; c++)
            {
                string t = Cols[c] + (c == sortCol ? (sortDesc ? "  ▾" : "  ▴") : "");
                var f = c == sortCol ? hb : hf;
                Color col = c == sortCol || c == hoverHead ? Theme.Text : Theme.Text3;
                if (c == 0) Draw.Text(g, t, f, col, left + Theme.F(12), hy + Theme.F(6), 0);
                else Draw.Text(g, t, f, col, ed[c], hy + Theme.F(6), 2);
            }
            float top = HeadH + Theme.F(30);
            float bottom = Height - Theme.F(30);
            var st = g.Save();
            g.SetClip(new RectangleF(0, top, Width, bottom - top));
            var nf = Theme.Font(13); var vf = Theme.Font(12.5f);
            int first = Math.Max(0, (int)(scroll / RowH));
            for (int i = first; i < rows.Count; i++)
            {
                float y = top + i * RowH - scroll;
                if (y > bottom) break;
                var p = rows[i];
                var rr = new RectangleF(left, y, Width - left - Theme.F(18), RowH);
                if (p == selected) Draw.FillRound(g, rr, Theme.F(6), Theme.A(Theme.Accent, 46));
                else if (i == hoverRow) Draw.FillRound(g, rr, Theme.F(6), Theme.Panel);
                float ty = y + (RowH - Theme.F(17)) / 2;
                Draw.TextFit(g, p.Name, nf, Theme.Text, left + Theme.F(12), ty, ed[0] - Theme.F(80) - left, 0);
                Draw.Text(g, p.Pid.ToString(Units.US), vf, Theme.Text3, ed[1], ty, 2);
                // CPU with a faint bar behind it
                float cf = Math.Min(1, p.Cpu / 100f);
                if (p.Cpu >= 0.1f)
                    Draw.FillRound(g, new RectangleF(ed[2] - Theme.F(70), y + Theme.F(4), Theme.F(74) * Math.Max(0.06f, cf), RowH - Theme.F(8)), Theme.F(4), Theme.A(Theme.Load(cf), 70));
                Draw.Text(g, p.Cpu < 0.05f ? "0%" : p.Cpu.ToString(p.Cpu < 10 ? "0.0" : "0", Units.US) + "%", vf, p.Cpu >= 0.1f ? Theme.Text : Theme.Text3, ed[2], ty, 2);
                Draw.Text(g, Units.Format(SensorType.Bytes, p.PrivateWs), vf, Theme.Text, ed[3], ty, 2);
                Draw.Text(g, p.Io < 1024 ? "0 KB/s" : Units.Format(SensorType.Throughput, p.Io), vf, p.Io >= 1024 ? Theme.Text : Theme.Text3, ed[4], ty, 2);
                Draw.Text(g, p.Threads.ToString(Units.US), vf, Theme.Text3, ed[5], ty, 2);
            }
            g.Restore(st);
            float view = bottom - top, total = rows.Count * RowH;
            if (total > view)
            {
                float th = Math.Max(Theme.F(30), view * view / total);
                float sy = top + (view - th) * Math.Min(1, scroll / Math.Max(1, total - view));
                Draw.FillRound(g, new RectangleF(Width - Theme.F(12), sy, Theme.F(4), th), Theme.F(2), Theme.A(Theme.Text3, 120));
            }
            float cpuSum = 0; foreach (var p in Source) cpuSum += p.Cpu;
            string foot = ReadOnly
                ? Source.Count + " processes on " + hub.MachineName + " · CPU " + cpuSum.ToString("0", Units.US) + "% · read-only: processes on another PC can't be ended from here"
                : Source.Count + " processes · CPU " + cpuSum.ToString("0", Units.US) + "% · right-click a process for more · Delete ends the selected one · memory is private working set, like Task Manager";
            if (message != null && DateTime.Now < messageUntil) Draw.TextFit(g, message, Theme.Bold(12.5f), Theme.Warn, left + Theme.F(4), Height - Theme.F(24), Width - Theme.F(40), 0);
            else Draw.TextFit(g, foot, Theme.Font(12), Theme.Text3, left + Theme.F(4), Height - Theme.F(24), Width - Theme.F(40), 0);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); sampler.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
