// Vitals - a small task manager: Apps (programs with a window) above Background processes, like Task Manager;
// several instances of one program grouped into one row that opens up; CPU, memory and I/O; search, sort, end task,
// end process tree, priority, open file location (for one process or a whole group). Reads only while the page is open.
// Rows never move while the pointer is on the list or a menu is open; with Steady order on they keep their places
// until a column heading is clicked (new processes go to the end of their section).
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
        bool ReadOnly { get { return hub.IsRemote && !(hub.Controls != null && hub.Controls.Actions); } }     // another PC that allows actions: End task works
        List<Proc> Source { get { return TestSource ?? (hub.IsRemote ? (hub.RemoteProcs ?? new List<Proc>()) : sampler.List); } }
        public List<Proc> TestSource;   // the tests' made-up processes
        readonly Field search;
        readonly DarkButton endBtn, treeBtn, steadyBtn;
        public event EventHandler Changed;          // Steady order turned on or off: save

        // the order rows were last put in: "g:<name>" for programs, "p:<pid>:<start>" for processes in a group
        readonly Dictionary<string, int> rank = new Dictionary<string, int>();
        bool resort = true;          // sort again on the next build (heading clicked, search changed, Steady order switched)
        bool pointerOnList, menuOpen;
        bool Hold { get { return hub.Cfg.procSteady || pointerOnList || menuOpen; } }
        readonly Timer timer = new Timer { Interval = 1500 };

        enum Kind { Section, Group, Proc }

        /// <summary>One line of the list: a section heading, a group of instances of one program, or one process.</summary>
        sealed class Row
        {
            public Kind Kind;
            public string Key;           // section: "apps"/"bg"; group: program name in lower case
            public string Title, Sub;
            public List<Proc> Procs = new List<Proc>();
            public Proc P;               // for a process row
            public bool Child;           // an instance inside an open group
            public float Cpu, Io; public long Mem; public int Threads;
            public int Count;            // section: how many programs
        }

        readonly List<Row> rows = new List<Row>();
        readonly HashSet<string> open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);       // groups shown opened
        readonly HashSet<string> closedSections = new HashSet<string>();
        int sortCol = 2; bool sortDesc = true;
        Row selected; string selectedGroup; int selectedPid = -1; long selectedCreate;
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
            search.Box.TextChanged += delegate { scroll = 0; resort = true; Rebuild(); Invalidate(); };
            endBtn = new DarkButton("End task");
            treeBtn = new DarkButton("End process tree");
            endBtn.Click += delegate { EndTask(selected); };
            treeBtn.Click += delegate { EndTree(selected); };
            steadyBtn = new DarkButton("Steady order");
            ShowSteady();
            steadyBtn.Click += delegate
            {
                hub.Cfg.procSteady = !hub.Cfg.procSteady;
                ShowSteady();
                resort = true; Rebuild(); Invalidate();
                if (Changed != null) Changed(this, EventArgs.Empty);
            };
            Controls.Add(search); Controls.Add(steadyBtn); Controls.Add(endBtn); Controls.Add(treeBtn);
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
            steadyBtn.Location = new Point(search.Right + Theme.S(10), Theme.S(13));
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
            if (!hub.IsRemote) try { sampler.Sample(); sampler.MarkApps(); } catch { }
            Rebuild();
            Invalidate();
        }

        /// <summary>For the tests: sample once (with apps) and build the list.</summary>
        public void RefreshForTest() { sampler.Sample(); sampler.MarkApps(); Rebuild(); }
        /// <summary>For the tests: "Section:title", "Group:name×n", "Proc:name" lines as shown.</summary>
        public List<string> RowsForTest() { var l = new List<string>(); foreach (var r in rows) l.Add(r.Kind + ":" + r.Title + (r.Kind == Kind.Group ? "×" + r.Procs.Count : "")); return l; }
        public void OpenGroupForTest(string name) { open.Add(name.ToLowerInvariant()); Rebuild(); }
        public void BuildForTest() { Rebuild(); }
        public void SortForTest(int col) { ClickHeading(col); }
        public void PointerForTest(bool on) { pointerOnList = on; }

        void ShowSteady()
        {
            steadyBtn.Primary = hub.Cfg.procSteady;
            steadyBtn.Icon = hub.Cfg.procSteady ? "check" : null;
            steadyBtn.Invalidate();
            if (IsHandleCreated) PerformLayout();
        }

        void ClickHeading(int h)
        {
            if (sortCol == h) sortDesc = !sortDesc; else { sortCol = h; sortDesc = h >= 2; }
            resort = true;
            Rebuild(); Invalidate();
        }

        int Rank(string key) { int r; return rank.TryGetValue(key, out r) ? r : int.MaxValue; }
        static string KeyOf(Proc p) { return "p:" + p.Pid + ":" + p.CreateTime; }

        // ---- building the list ----

        int Compare(float cpuA, long memA, float ioA, int thA, string nameA, int pidA, float cpuB, long memB, float ioB, int thB, string nameB, int pidB)
        {
            int r;
            switch (sortCol)
            {
                case 0: r = string.Compare(nameA, nameB, StringComparison.OrdinalIgnoreCase); break;
                case 1: r = pidA.CompareTo(pidB); break;
                case 3: r = memA.CompareTo(memB); break;
                case 4: r = ioA.CompareTo(ioB); break;
                case 5: r = thA.CompareTo(thB); break;
                default: r = cpuA != cpuB ? cpuA.CompareTo(cpuB) : memA.CompareTo(memB); break;
            }
            if (r == 0) r = string.Compare(nameA, nameB, StringComparison.OrdinalIgnoreCase);
            if (r == 0) r = pidA.CompareTo(pidB);
            return sortDesc ? -r : r;
        }

        int Compare(Proc a, Proc b) { return Compare(a.Cpu, a.PrivateWs, a.Io, a.Threads, a.Name, a.Pid, b.Cpu, b.PrivateWs, b.Io, b.Threads, b.Name, b.Pid); }

        void Rebuild()
        {
            string q = search.Text.Trim();
            // one group per program name
            var groups = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Source)
            {
                if (q.Length > 0 && p.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && p.Pid.ToString() != q &&
                    (p.WindowTitle == null || p.WindowTitle.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                Row g;
                if (!groups.TryGetValue(p.Name, out g)) { g = new Row { Kind = Kind.Group, Key = p.Name.ToLowerInvariant(), Title = p.Name }; groups[p.Name] = g; }
                g.Procs.Add(p);
                g.Cpu += p.Cpu; g.Mem += p.PrivateWs; g.Io += p.Io; g.Threads += p.Threads;
                if (p.HasWindow && g.Sub == null) g.Sub = p.WindowTitle;
            }
            var apps = new List<Row>(); var bg = new List<Row>();
            bool keep = Hold && !resort && rank.Count > 0;
            Comparison<Proc> cp = Compare;
            if (keep) cp = (a, b) => { int ra = Rank(KeyOf(a)), rb = Rank(KeyOf(b)); return ra != rb ? ra.CompareTo(rb) : Compare(a, b); };
            foreach (var g in groups.Values)
            {
                g.Procs.Sort(cp);
                (g.Sub != null ? apps : bg).Add(g);
            }
            Comparison<Row> cg = (a, b) => Compare(a.Cpu, a.Mem, a.Io, a.Threads, a.Title, a.Procs[0].Pid, b.Cpu, b.Mem, b.Io, b.Threads, b.Title, b.Procs[0].Pid);
            if (keep) { var c0 = cg; cg = (a, b) => { int ra = Rank("g:" + a.Key), rb = Rank("g:" + b.Key); return ra != rb ? ra.CompareTo(rb) : c0(a, b); }; }
            apps.Sort(cg); bg.Sort(cg);
            // remember this order (newcomers keep the place they got)
            rank.Clear();
            int n = 0;
            foreach (var list in new[] { apps, bg })
                foreach (var g in list)
                {
                    rank["g:" + g.Key] = n++;
                    foreach (var p in g.Procs) rank[KeyOf(p)] = n++;
                }
            resort = false;

            rows.Clear();
            AddSection("apps", "Apps", apps, q.Length > 0);
            AddSection("bg", "Background processes", bg, q.Length > 0);

            // keep the selection
            selected = null;
            foreach (var r in rows)
            {
                if (selectedGroup != null && r.Kind == Kind.Group && r.Key == selectedGroup) { selected = r; break; }
                if (selectedGroup == null && r.Kind == Kind.Proc && r.P.Pid == selectedPid && r.P.CreateTime == selectedCreate) { selected = r; break; }
            }
            endBtn.Enabled = treeBtn.Enabled = selected != null && selected.Kind != Kind.Section && !ReadOnly;
            if (hub.IsRemote) treeBtn.Enabled = false;
            float max = Math.Max(0, rows.Count * RowH - (Height - HeadH - Theme.F(60)));
            if (scroll > max) scroll = max;
        }

        void AddSection(string key, string title, List<Row> groups, bool searching)
        {
            if (groups.Count == 0) return;
            int procs = 0; foreach (var g in groups) procs += g.Procs.Count;
            rows.Add(new Row { Kind = Kind.Section, Key = key, Title = title, Count = groups.Count, Threads = procs });
            if (closedSections.Contains(key) && !searching) return;
            foreach (var g in groups)
            {
                if (g.Procs.Count == 1)
                {
                    var p = g.Procs[0];
                    rows.Add(new Row { Kind = Kind.Proc, Title = p.Name, Sub = p.WindowTitle, P = p, Procs = g.Procs, Cpu = p.Cpu, Mem = p.PrivateWs, Io = p.Io, Threads = p.Threads });
                    continue;
                }
                rows.Add(g);
                if (!open.Contains(g.Key)) continue;
                foreach (var p in g.Procs)
                    rows.Add(new Row { Kind = Kind.Proc, Title = p.Name, Sub = p.WindowTitle, P = p, Procs = new List<Proc> { p }, Child = true, Cpu = p.Cpu, Mem = p.PrivateWs, Io = p.Io, Threads = p.Threads });
            }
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
            pointerOnList = e.Y >= HeadH + Theme.F(30) && e.Y <= Height - Theme.F(30);
            Cursor = h >= 0 || (r >= 0 && rows[r].Kind != Kind.Proc) ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hoverRow = hoverHead = -1; pointerOnList = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            int h = HeadAt(e.Location);
            if (h >= 0 && e.Button == MouseButtons.Left)
            {
                ClickHeading(h);
                return;
            }
            int i = RowAt(e.Location);
            if (i >= 0)
            {
                var r = rows[i];
                if (r.Kind == Kind.Section)
                {
                    if (e.Button == MouseButtons.Left) { if (!closedSections.Remove(r.Key)) closedSections.Add(r.Key); Rebuild(); Invalidate(); }
                    return;
                }
                // the arrow (or a double-click) opens and closes a group
                if (r.Kind == Kind.Group && e.Button == MouseButtons.Left && (e.X < Theme.F(48) || e.Clicks == 2))
                {
                    if (!open.Remove(r.Key)) open.Add(r.Key);
                    Select(r); Rebuild(); Invalidate();
                    return;
                }
                Select(r);
                if (e.Button == MouseButtons.Right && !ReadOnly) ShowMenu(r, e.Location);
            }
            base.OnMouseDown(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete && selected != null && !ReadOnly) { EndTask(selected); e.Handled = true; }
            if ((e.KeyCode == Keys.Right || e.KeyCode == Keys.Left) && selected != null && selected.Kind == Kind.Group)
            {
                if (e.KeyCode == Keys.Right) open.Add(selected.Key); else open.Remove(selected.Key);
                Rebuild(); Invalidate(); e.Handled = true;
            }
            if ((e.KeyCode == Keys.Down || e.KeyCode == Keys.Up) && rows.Count > 0)
            {
                int i = selected != null ? rows.IndexOf(selected) : -1;
                int step = e.KeyCode == Keys.Down ? 1 : -1;
                for (int j = i + step; j >= 0 && j < rows.Count; j += step)
                    if (rows[j].Kind != Kind.Section) { Select(rows[j]); break; }
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }

        void Select(Row r)
        {
            selected = r;
            if (r.Kind == Kind.Group) { selectedGroup = r.Key; selectedPid = -1; }
            else { selectedGroup = null; selectedPid = r.P.Pid; selectedCreate = r.P.CreateTime; }
            endBtn.Enabled = treeBtn.Enabled = !ReadOnly;
            if (hub.IsRemote) treeBtn.Enabled = false;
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

        static string What(Row r) { return r.Kind == Kind.Group ? "all " + r.Procs.Count + " " + r.Title + " processes" : r.Title + " (" + r.P.Pid + ")"; }

        void EndTask(Row r)
        {
            if (r == null || r.Kind == Kind.Section) return;
            if ((r.Kind == Kind.Group || hub.IsRemote) &&
                MessageBox.Show(FindForm(), "End " + What(r) + (hub.IsRemote ? " on " + hub.MachineName : "") + "?\r\n\r\nUnsaved work in " + (r.Kind == Kind.Group ? "them" : "it") + " will be lost.", "End task", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            if (hub.IsRemote)
            {
                var pids = new List<string>();
                foreach (var p in r.Procs) pids.Add(p.Pid.ToString(Units.US));
                hub.Act("end", string.Join(",", pids.ToArray()), err => Say(err == null ? "Ended " + What(r) + "." : "Couldn't end " + r.Title + ": " + err));
                return;
            }
            int failed = 0; string why = null;
            foreach (var p in r.Procs) { string err = ProcSampler.Kill(p); if (err != null) { failed++; why = err; } }
            if (r.Kind == Kind.Proc) Say(failed == 0 ? "Ended " + What(r) + "." : "Couldn't end " + r.Title + ": " + why);
            else Say(failed == 0 ? "Ended " + What(r) + "." : "Ended " + (r.Procs.Count - failed) + " of " + r.Procs.Count + " " + r.Title + " processes. " + why);
            Refresh2();
        }

        void EndTree(Row r)
        {
            if (r == null || r.Kind == Kind.Section) return;
            var tree = new List<Proc>();
            foreach (var p in r.Procs) foreach (var t in sampler.Tree(p)) if (!tree.Contains(t)) tree.Add(t);
            int extra = tree.Count - r.Procs.Count;
            string q = "End " + What(r) + (extra > 0 ? " and the " + extra + " processes they started?" : "?");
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

        void ShowMenu(Row r, Point at)
        {
            var m = Menus.New();
            if (hub.IsRemote)
            {
                Menus.Item(m, r.Kind == Kind.Group ? "End all " + r.Procs.Count : "End task", () => EndTask(r));
                Menus.Item(m, "Copy name", () => { try { Clipboard.SetText(r.Title); } catch { } });
                menuOpen = true;
                m.Closed += delegate { menuOpen = false; };
                m.Show(this, at);
                return;
            }
            bool group = r.Kind == Kind.Group;
            if (group)
            {
                Menus.Item(m, open.Contains(r.Key) ? "Close group" : "Show each process", () => { if (!open.Remove(r.Key)) open.Add(r.Key); Rebuild(); Invalidate(); });
                m.Items.Add(new ToolStripSeparator());
            }
            Menus.Item(m, group ? "End all " + r.Procs.Count : "End task", () => EndTask(r));
            Menus.Item(m, group ? "End all with what they started" : "End process tree", () => EndTree(r));
            m.Items.Add(new ToolStripSeparator());
            var pri = Menus.Item(m, group ? "Set priority of all" : "Set priority", null);
            int cur = ProcSampler.GetPriority(r.Procs[0]);
            for (int i = ProcSampler.PriorityNames.Length - 1; i >= 0; i--)
            {
                int idx = i;
                var it = Menus.Item(pri, ProcSampler.PriorityNames[i], () =>
                {
                    int failed = 0; string why = null;
                    foreach (var p in r.Procs) { string err = ProcSampler.SetPriority(p, idx); if (err != null) { failed++; why = err; } }
                    Say(failed == 0 ? (group ? What(r) : r.Title) + (group ? " now run at " : " now runs at ") + ProcSampler.PriorityNames[idx].ToLowerInvariant() + " priority."
                                    : "Couldn't change the priority of " + (group ? failed + " of them" : r.Title) + ": " + why);
                });
                it.Checked = i == cur;
            }
            pri.Enabled = cur >= 0;
            Menus.Item(m, "Open file location", () => { string err = ProcSampler.OpenLocation(r.Procs[0]); if (err != null) Say(err); });
            Menus.Item(m, "Copy name", () => { try { Clipboard.SetText(r.Title); } catch { } });
            menuOpen = true;
            m.Closed += delegate { menuOpen = false; };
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
                string t = Cols[c];
                var f = c == sortCol ? hb : hf;
                Color col = c == sortCol || c == hoverHead ? Theme.Text : Theme.Text3;
                float isz = Theme.F(12), iy = hy + Theme.F(6) + (Draw.Measure(g, t, f).Height - isz) / 2;
                if (c == 0)
                {
                    float w = Draw.Text(g, t, f, col, left + Theme.F(12), hy + Theme.F(6), 0);
                    if (c == sortCol) Icons.Draw(g, sortDesc ? "chevron" : "chevronup", new RectangleF(left + Theme.F(16) + w, iy, isz, isz), col);
                }
                else
                {
                    float rx = c == sortCol ? ed[c] - isz - Theme.F(4) : ed[c];
                    Draw.Text(g, t, f, col, rx, hy + Theme.F(6), 2);
                    if (c == sortCol) Icons.Draw(g, sortDesc ? "chevron" : "chevronup", new RectangleF(ed[c] - isz, iy, isz, isz), col);
                }
            }
            float top = HeadH + Theme.F(30);
            float bottom = Height - Theme.F(30);
            var st = g.Save();
            g.SetClip(new RectangleF(0, top, Width, bottom - top));
            var nf = Theme.Font(13); var vf = Theme.Font(12.5f); var gf = Theme.Bold(13);
            int first = Math.Max(0, (int)(scroll / RowH));
            for (int i = first; i < rows.Count; i++)
            {
                float y = top + i * RowH - scroll;
                if (y > bottom) break;
                var r = rows[i];
                var rr = new RectangleF(left, y, Width - left - Theme.F(18), RowH);
                float ty = y + (RowH - Theme.F(17)) / 2;
                if (r.Kind == Kind.Section)
                {
                    bool closed = closedSections.Contains(r.Key) && search.Text.Trim().Length == 0;
                    Draw.Icon(g, closed ? "chevronright" : "chevron", new RectangleF(left + Theme.F(8), y + Theme.F(8), Theme.F(13), Theme.F(13)), Theme.Text2);
                    Draw.Text(g, r.Title.ToUpperInvariant() + "  (" + r.Count + ")", Theme.Bold(11), i == hoverRow ? Theme.Text : Theme.Text2, left + Theme.F(28), y + Theme.F(9), 0);
                    continue;
                }
                if (r == selected) Draw.FillRound(g, rr, Theme.F(6), Theme.A(Theme.Accent, 46));
                else if (i == hoverRow) Draw.FillRound(g, rr, Theme.F(6), Theme.Panel);
                float nx = left + Theme.F(28) + (r.Child ? Theme.F(20) : 0);
                if (r.Kind == Kind.Group)
                    Draw.Icon(g, open.Contains(r.Key) ? "chevron" : "chevronright", new RectangleF(left + Theme.F(8), y + Theme.F(8), Theme.F(13), Theme.F(13)), Theme.Text2);
                float nameMax = ed[0] - Theme.F(80) - nx;
                string name = r.Kind == Kind.Group ? r.Title + "  ×" + r.Procs.Count : r.Title;
                var fnt = r.Kind == Kind.Group ? gf : nf;
                Draw.TextFit(g, name, fnt, Theme.Text, nx, ty, nameMax, 0);
                float nw = Math.Min(nameMax, Draw.Measure(g, name, fnt).Width);
                if (!string.IsNullOrEmpty(r.Sub) && !r.Child && nameMax - nw > Theme.F(60))
                    Draw.TextFit(g, r.Sub, Theme.Font(12), Theme.Text3, nx + nw + Theme.F(10), ty + Theme.F(1), nameMax - nw - Theme.F(10), 0);
                if (r.Kind == Kind.Proc) Draw.Text(g, r.P.Pid.ToString(Units.US), vf, Theme.Text3, ed[1], ty, 2);
                // CPU with a faint bar behind it
                float cf = Math.Min(1, r.Cpu / 100f);
                if (r.Cpu >= 0.1f)
                    Draw.FillRound(g, new RectangleF(ed[2] - Theme.F(70), y + Theme.F(4), Theme.F(74) * Math.Max(0.06f, cf), RowH - Theme.F(8)), Theme.F(4), Theme.A(Theme.Load(cf), 70));
                Draw.Text(g, r.Cpu < 0.05f ? "0%" : r.Cpu.ToString(r.Cpu < 10 ? "0.0" : "0", Units.US) + "%", vf, r.Cpu >= 0.1f ? Theme.Text : Theme.Text3, ed[2], ty, 2);
                Draw.Text(g, Units.Format(SensorType.Bytes, r.Mem), vf, Theme.Text, ed[3], ty, 2);
                Draw.Text(g, r.Io < 1024 ? "0 KB/s" : Units.Format(SensorType.Throughput, r.Io), vf, r.Io >= 1024 ? Theme.Text : Theme.Text3, ed[4], ty, 2);
                Draw.Text(g, r.Threads.ToString(Units.US), vf, Theme.Text3, ed[5], ty, 2);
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
            string foot = Source.Count + " processes" + (ReadOnly ? " on " + hub.MachineName : "") + " · CPU " + cpuSum.ToString("0", Units.US) + "%" + (ReadOnly ? " · read-only" : "");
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
