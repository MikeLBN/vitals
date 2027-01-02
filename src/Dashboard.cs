// Vitals - the dashboard: live tiles in three sizes (small 1x1, wide 2x1, big 2x2) that can be dragged to a new place,
// resized, removed and added (right-click). Hovering a tile for a moment opens it up with more detail, animated.
// The timer for that animation runs only while something moves.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Vitals
{
    sealed partial class Dashboard : Canvas
    {
        readonly Hub hub;
        public Hub Hub { get { return hub; } }
        public int RangeSeconds = 300;
        public event Action<Sensor> SensorClicked;
        public event EventHandler SetupClicked, LayoutChanged;

        // ---- tiles ----

        abstract class Tile
        {
            public string Key, Title, Base;     // Base: the kind without a copy's "#2"
            public char Size = 's';
            public RectangleF R;           // where the layout puts it
            public RectangleF D;           // where it's drawn now: slides toward R
            public int Col, Row, W = 1, H = 1;   // its cells
            public int Index;              // place in the saved layout
            public Section S;              // the group (or the part outside groups) it's in
            public abstract bool Available(Hub h);
            public abstract void Paint(Graphics g, Dashboard d, RectangleF r, bool open);
            public virtual Sensor Target(Hub h) { return null; }
            /// <summary>The reading this tile shows as its big number (gauges, pinned sensors).</summary>
            public virtual Sensor Main(Hub h) { return null; }
            /// <summary>The readings this tile draws as chart lines with their values.</summary>
            public virtual List<Series> Lines(Hub h) { return null; }
            /// <summary>Whether hovering opens it bigger (not for tiles with controls).</summary>
            public virtual bool Opens { get { return true; } }
            /// <summary>Live tile: the sensor its other side shows (its history), or null when it has nothing more to show.</summary>
            public virtual Sensor Back(Hub h) { return null; }
            public float Flip;               // 0 front, 1 the other side; slides up between them
        }

        // ---- what the dashboard already shows, so a reading appears once ----
        readonly Dictionary<string, Tile> mainOf = new Dictionary<string, Tile>();
        readonly HashSet<string> lineIds = new HashSet<string>();
        readonly HashSet<string> keys = new HashSet<string>();

        void Census()
        {
            mainOf.Clear(); lineIds.Clear(); keys.Clear();
            hub.WantUsers = hub.Cfg.HasBase("card:users");
            hub.WantProcs = hub.Cfg.HasBase("card:top");
            hub.WantPing = hub.Cfg.HasBase("chart:ping");      // latency and FPS are measured only while a tile shows them
            hub.WantFps = hub.Cfg.HasBase("ctl:fps");
            foreach (var t in tiles)
            {
                if (!t.Available(hub)) continue;
                keys.Add(t.Base);
                var m = t.Main(hub);
                if (m != null && !mainOf.ContainsKey(m.Id)) mainOf[m.Id] = t;
                var l = t.Lines(hub);
                if (l != null) foreach (var se in l) lineIds.Add(se.S.Id);
            }
        }

        /// <summary>Another tile shows this reading as its big number.</summary>
        bool MainElsewhere(Sensor s, Tile self) { Tile t; return s != null && mainOf.TryGetValue(s.Id, out t) && t != self && (self == null || t.Base != self.Base); }

        // ---- the tile being painted, for its own settings: hidden instances and its name ----
        [ThreadStatic] static Tile cur;
        [ThreadStatic] static Config curCfg;
        static bool Off(string id) { return cur != null && curCfg != null && curCfg.IsHidden(cur.Key, id); }
        static List<Sensor> Vis(List<Sensor> l) { return l.FindAll(x => !Off(x.Id)); }
        static List<string> VisIds(List<string> l) { return l.FindAll(x => !Off(x)); }
        /// <summary>A chart tile draws this reading with its value (and no tile shows it as its big number).</summary>
        bool OnChart(Sensor s) { return s != null && lineIds.Contains(s.Id) && !mainOf.ContainsKey(s.Id); }
        bool Has(string key) { return keys.Contains(key); }
        /// <summary>A card on the dashboard already lists this reading.</summary>
        bool InCard(Role r)
        {
            switch (r)
            {
                case Role.MemUsed: case Role.MemTotal: case Role.Commit: case Role.CommitLimit: case Role.Cached: case Role.Kernel: return Has("card:memory");
                case Role.BatteryTime: case Role.BatteryRate: case Role.BatteryWear: case Role.BatteryVoltage: case Role.PowerState: return Has("card:battery");
                case Role.Processes: case Role.Uptime: case Role.Threads: case Role.Handles: case Role.PowerPlan: return Has("card:system");
                case Role.BusClock: return Has("card:coreclocks");
                default: return false;
            }
        }
        /// <summary>Shown elsewhere on the dashboard: as a big number, a chart value or a card line.</summary>
        bool Shown(Sensor s, Tile self, Role r) { return MainElsewhere(s, self) || OnChart(s) || InCard(r); }

        readonly List<Tile> tiles = new List<Tile>();
        RectangleF banner = RectangleF.Empty;
        float contentHeight, scroll, cellW, cellH, gap, pad;
        // Scale to window: the layout keeps its columns at a set width (VW) and is drawn K times bigger or smaller.
        // Everything inside works in those layout units; the mouse is divided by K on the way in.
        float K = 1, VW, VH;
        int ScaleMode { get { return snapshot && fitPage ? 0 : hub.Cfg.scaleMode; } }
        bool Scaling { get { return ScaleMode != 0 && !(snapshot && phonePage); } }
        bool snapshot;          // drawing a picture for the shared web page
        bool fitPage;           // that picture is for a page too small for the PC's scale setting (a phone): reflow instead
        bool phonePage;         // a phone, upright or sideways: its own even number of columns, filled in reading order
        float extra = 1;        // device pixels per window pixel in that picture

        /// <summary>The dashboard as a Vitals window of this size would show it (the PC's own tiles, groups, pins and
        /// scale setting), drawn at dpr device pixels per pixel, for the shared web page. The full height, unless the
        /// scale setting fits the whole window.</summary>
        public Bitmap Snapshot(int width, int height, float dpr)
        {
            snapshot = true;
            float dpi = Theme.K;
            Theme.K = 1;        // the page's own pixels: the browser's pixel density (dpr) makes it sharp, not this PC's display scaling
            try
            {
                hover = null; open = null; openT = 0; dragging = false; drag = null; dragGroup = null; mouse = new Point(-1, -1); chartState.HoverX = -1; scroll = 0;
                Width = width; Height = height; extra = 1;
                phonePage = Math.Min(width, height) <= 500;
                fitPage = phonePage;
                for (int pass = 0; pass < 2; pass++)
                {
                    layoutVersion = -1;
                    DoLayout();
                    foreach (var sc in sections) sc.T = sc.Collapsed ? 0 : 1;
                    Position(true);
                    UpdateK();
                    // a phone (or any page where the PC's scale setting would shrink the tiles) gets its own columns
                    if (pass == 0 && !fitPage && hub.Cfg.scaleMode != 0 && K < 0.85f) fitPage = true; else break;
                }
                int h = ScaleMode == 2 ? height : Math.Max(height / 3, (int)Math.Ceiling(contentHeight * K) + 1);
                Height = h;
                Position(true);
                UpdateK();
                // keep the picture to about 8 million pixels: a long dashboard on a phone is drawn a little less sharp
                dpr = Math.Max(1f, Math.Min(dpr, (float)Math.Sqrt(8e6 / ((double)width * h))));
                extra = dpr;
                var bmp = new Bitmap(Math.Max(1, (int)(width * dpr)), Math.Max(1, (int)(h * dpr)));
                using (var g = Graphics.FromImage(bmp))
                    Render(new PaintEventArgs(g, new Rectangle(0, 0, bmp.Width, bmp.Height)));
                return bmp;
            }
            finally { Theme.K = dpi; extra = 1; snapshot = false; fitPage = false; phonePage = false; layoutVersion = -1; }
        }

        void UpdateK()
        {
            if (ScaleMode == 0 || VW <= 0) { K = 1; VW = Width; VH = Height; return; }
            float k = Width / VW;
            if (ScaleMode == 2 && contentHeight > 0) k = Math.Min(k, Height / contentHeight);
            K = Math.Max(0.3f, Math.Min(4f, k));
            VH = Height / K;
        }

        MouseEventArgs V(MouseEventArgs e) { return K == 1 ? e : new MouseEventArgs(e.Button, e.Clicks, (int)(e.X / K), (int)(e.Y / K), e.Delta); }
        void InvalidateV(RectangleF r) { Invalidate(Rectangle.Round(new RectangleF(r.X * K, r.Y * K, r.Width * K, r.Height * K))); }
        int cols;
        int layoutVersion = -1, layoutWidth = -1, layoutCount = -1; bool layoutConnected; string layoutSig;

        // hover + animation
        Tile hover, open; float openT; int openDir;     // openDir: +1 opening, -1 closing
        readonly Timer animTimer = new Timer { Interval = 15 };
        readonly Timer hoverTimer = new Timer { Interval = 320 };
        DateTime animLast;
        Point mouse = new Point(-1, -1);
        readonly Draw.ChartState chartState = new Draw.ChartState();

        // dragging: the tile follows the mouse, a ghost shows the cell it lands on; the others make room only after the
        // mouse rests on one spot for a moment, and only the ones in the way move (down)
        Tile drag; Point downAt; bool dragging; PointF dragOffset; Tile downTile;
        int dropCol, dropRow;
        float gridTop;
        readonly Timer dwellTimer = new Timer { Interval = 90 };
        readonly Timer liveTimer = new Timer { Interval = 3500 };
        Tile live; float liveTarget; int liveNext;     // the one tile turned (or turning) now; tiles take turns
        readonly Timer lhmTimer = new Timer { Interval = 5000 };
        volatile string lhmOffer;           // Libre Hardware Monitor isn't running, but its file is known: the banner offers to open it
        volatile bool lhmLooking, lhmSeen;
        RectangleF lhmButton = RectangleF.Empty;

        public Dashboard(Hub h)
        {
            hub = h;
            animTimer.Tick += delegate { Animate(); };
            dwellTimer.Tick += delegate { dwellTimer.Stop(); if (dragging) Preview(); };
            lhmTimer.Tick += delegate { LookForLhm(); };
            liveTimer.Tick += delegate { LiveStep(); };
            liveTimer.Start();
            if (!hub.IsRemote) { lhmTimer.Start(); LookForLhm(); }
            hoverTimer.Tick += delegate
            {
                hoverTimer.Stop();
                if (hover != null && !dragging) { open = hover; openDir = 1; StartAnim(); }
            };
        }

        public void Relayout() { layoutVersion = -1; Invalidate(); }

        Tile Make(string entry)
        {
            string full = Config.KeyOf(entry), key = Config.BaseOf(full);
            Tile t = null;
            if (key.StartsWith("gauge:"))
            {
                Role r;
                if (Enum.TryParse(key.Substring(6), out r)) t = new GaugeTile(r);
            }
            else if (key.StartsWith("chart:")) t = ChartTile.Make(key.Substring(6));
            else if (key.StartsWith("card:")) t = CardTile.Make(key.Substring(5));
            else if (key.StartsWith("sensor:")) t = new SensorTile(key.Substring(7));
            else if (key.StartsWith("ctl:")) t = ControlTile.Make(key.Substring(4));
            if (t == null) return null;
            t.Key = full; t.Base = key;
            char sz = Config.SizeOf(entry);
            t.Size = sz == 'e' ? 'x' : "swbx".IndexOf(sz) >= 0 ? sz : 's';
            return t;
        }

        /// <summary>Everything that can be put on the dashboard, for the Add tile menu.</summary>
        static readonly string[][] Catalog =
        {
            new[] { "Gauges", "gauge:CpuLoad", "gauge:CpuTemp", "gauge:CpuClock", "gauge:CpuPower", "gauge:GpuLoad", "gauge:GpuTemp", "gauge:GpuPower", "gauge:GpuMemLoad", "gauge:MemLoad", "gauge:DiskActive", "gauge:Battery" },
            new[] { "Charts", "chart:cpu", "chart:gpu", "chart:net", "chart:disk", "chart:mem", "chart:power", "chart:clocks", "chart:ping" },
            new[] { "Cards", "card:threads", "card:coreclocks", "card:fans", "card:drives", "card:health", "card:nics", "card:memory", "card:battery", "card:system", "card:users", "card:top" },
            new[] { "Controls", "ctl:sound", "ctl:pc", "ctl:fps" }
        };

        // ---- layout ----

        /// <summary>A part of the dashboard: the tiles outside any group (no heading) or one named group that can be closed.</summary>
        sealed class Section
        {
            public string Id = "", Name;     // "" = not in a group
            public bool Collapsed, Below;    // Below: under the group before it, in its column
            public float T = 1;              // 1 open, 0 closed; animates between
            public RectangleF Header;
            public float HY = float.NaN;     // where the heading is drawn now: slides toward Header.Y
            public float GridTop, Bottom;
            public int Rows;
            public int X0, Span;             // its first column and how many columns it's wide (as wide as its tiles)
            public int PreviewSpan;          // while a tile is dragged into it: how wide it would be
            public int Shift, PreviewShift = -1;   // empty columns at its left edge, which don't count (its tiles are drawn that much to the left)
            public readonly List<Tile> Tiles = new List<Tile>();
        }

        readonly List<Section> sections = new List<Section>();
        Section dropSection;                // while dragging: where the tile lands
        bool dropAppend;                    // dropping on a closed group: put it after its last row
        Section hoverHeader;
        // dragging a group by its heading
        Section downHeader, dragGroup;
        int groupDropIndex;                 // where it lands among the groups (0 = first group)
        float groupGrabY, groupGrabX;       // mouse (content) minus the heading's corner at the start
        Section groupTarget; char groupMode;   // dropped next to this group: 'l' / 'r' a column before / after its column, 'a' / 'b' above / below it

        void DoLayout()
        {
            var cfgTiles = hub.Cfg.Layout;
            string sig = string.Join(",", cfgTiles.ToArray()) + "#" + string.Join(",", hub.Cfg.groups.ToArray());
            bool conn = hub.SourceConnected || (!hub.IsRemote && !hub.Cfg.lhmEnabled);
            sig += "#" + ScaleMode + "," + hub.Cfg.scaleCols;
            if (layoutVersion == hub.Version && layoutWidth == Width && layoutConnected == conn && layoutSig == sig && layoutCount == hub.Sensors.Count) return;
            layoutVersion = hub.Version; layoutWidth = Width; layoutConnected = conn; layoutSig = sig; layoutCount = hub.Sensors.Count;

            // sections: tiles outside groups first, then each group in order (keeping each one's animation)
            var oldSections = new Dictionary<string, Section>();
            foreach (var sc in sections) oldSections[sc.Id] = sc;
            sections.Clear();
            var none = Keep(oldSections, "");
            none.Name = null; none.Collapsed = false; none.T = 1;
            sections.Add(none);
            foreach (var gdef in hub.Cfg.groups)
            {
                var sc = Keep(oldSections, Config.GroupId(gdef));
                sc.Name = Config.GroupName(gdef);
                bool was = sc.Collapsed;
                sc.Collapsed = Config.GroupCollapsed(gdef);
                sc.Below = Config.GroupBelow(gdef);
                if (!oldSections.ContainsKey(sc.Id)) sc.T = sc.Collapsed ? 0 : 1;
                else if (was != sc.Collapsed) StartAnim();
                sections.Add(sc);
            }
            var byId = new Dictionary<string, Section>();
            foreach (var sc in sections) byId[sc.Id] = sc;

            var old = new Dictionary<string, Tile>();
            foreach (var t in tiles) old[t.Key] = t;
            tiles.Clear();
            for (int i = 0; i < cfgTiles.Count; i++)
            {
                var t = Make(cfgTiles[i]);
                if (t == null) continue;
                Tile prev;
                if (old.TryGetValue(t.Key, out prev)) { prev.Size = t.Size; t = prev; }
                t.Index = i;
                Section sc;
                if (!byId.TryGetValue(Config.GroupOf(cfgTiles[i]), out sc)) sc = none;
                t.S = sc;
                if (t.Available(hub)) { tiles.Add(t); sc.Tiles.Add(t); }
            }
            if (open != null && !tiles.Contains(open)) { open = null; openT = 0; }
            if (hover != null && !tiles.Contains(hover)) hover = null;

            pad = Theme.F(18); gap = Theme.F(12);
            int fixedCols = 0;
            if (ScaleMode != 0)
            {
                if (hub.Cfg.scaleCols < 2 && snapshot)
                    fixedCols = Math.Max(2, (int)((Width - pad * 2 + gap) / (Theme.F(150) + gap)));    // a picture never changes the settings
                else if (hub.Cfg.scaleCols < 2)
                {
                    // the columns the window has now become the layout's columns
                    hub.Cfg.scaleCols = Math.Max(2, (int)((Width - pad * 2 + gap) / (Theme.F(150) + gap)));
                    if (LayoutChanged != null) LayoutChanged(this, EventArgs.Empty);      // saved with the settings
                }
                if (hub.Cfg.scaleCols >= 2) fixedCols = hub.Cfg.scaleCols;
                VW = pad * 2 + fixedCols * Theme.F(172) + (fixedCols - 1) * gap;
            }
            else VW = Width;
            float W = VW - pad * 2;
            float y = pad;
            banner = RectangleF.Empty;
            if (!conn && !snapshot)
            {
                banner = new RectangleF(pad, y, W, Theme.F(66));
                y += banner.Height + gap;
            }
            gridTop = y;
            cols = fixedCols > 0 ? fixedCols : Math.Max(2, (int)((W + gap) / (Theme.F(150) + gap)));
            if (snapshot && phonePage && cols > 2 && cols % 2 == 1) cols--;     // wide and big tiles pair up, so no column is left over
            cellW = (W - gap * (cols - 1)) / cols;
            if (Scaling)
            {
                // scaled: rows as long as the tiles make them, plus one free column to drag a tile into (the window never rearranges anything)
                int need = 0;
                foreach (var e in cfgTiles) { int c, r; if (Config.PlaceOf(e, out c, out r)) need = Math.Max(need, c + Cols(Config.SizeOf(e))); }
                cols = Math.Min(60, Math.Max(cols, need) + 1);
            }
            cellH = Math.Max(Theme.F(164), Math.Min(Theme.F(196), cellW * 1.0f));
            foreach (var sc in sections)
            {
                var stored = new Dictionary<Tile, Point>();
                foreach (var t in sc.Tiles)
                {
                    int c, r;
                    if (t.Index < cfgTiles.Count && Config.PlaceOf(cfgTiles[t.Index], out c, out r)) stored[t] = new Point(c, r);
                }
                sc.Rows = Arrange(sc, stored);
            }
            Position(false);
        }

        static Section Keep(Dictionary<string, Section> old, string id)
        {
            Section sc;
            if (!old.TryGetValue(id, out sc)) sc = new Section { Id = id };
            sc.Tiles.Clear();
            return sc;
        }

        int lastArrangeWidth = -1;
        float HeaderH { get { return Theme.F(38); } }

        /// <summary>Puts the sections one under the other (closing ones shrink) and works out each tile's rectangle.</summary>
        void Position(bool snap)
        {
            // the part outside groups is full width; each group is as wide as its tiles, and groups sit side by side
            // while they fit. While a tile or a group is being dragged, every group is full width, one under the other.
            bool stacked = snapshot && phonePage;     // a phone: groups one under the other, full width
            float y = gridTop, shelfY = gridTop, shelfBottom = gridTop, colY = gridTop;
            int shelfX = 0, colSpan = 0;
            for (int si = 0; si < sections.Count; si++)
            {
                var sc = sections[si];
                int rows = sc.Rows;     // nothing moves when a drag starts; a drop below the last row still adds one
                float h = rows > 0 ? rows * (cellH + gap) : 0;
                if (sc.Id.Length == 0)
                {
                    sc.X0 = 0; sc.Span = cols; sc.Shift = 0;
                    sc.Header = RectangleF.Empty;
                    sc.GridTop = y;
                    y += h * Ease(sc.T);
                    sc.Bottom = y;
                    shelfY = shelfBottom = colY = y; shelfX = 0; colSpan = 0;
                    continue;
                }
                // columns, left to right: a group starts one, the groups marked Below stack under it
                bool newCol = !sc.Below || colSpan == 0 || stacked;
                if (newCol)
                {
                    shelfX += colSpan;
                    int span = cols;
                    if (!stacked)
                    {
                        span = SpanOf(sc);
                        for (int j = si + 1; j < sections.Count && sections[j].Below; j++) span = Math.Max(span, SpanOf(sections[j]));
                    }
                    if (!Scaling && shelfX > 0 && shelfX + span > cols) { shelfX = 0; shelfY = shelfBottom; }     // no room: the next row of columns (scaled, they all fit)
                    colSpan = span; colY = shelfY;
                }
                int own = stacked ? cols : Math.Min(colSpan, SpanOf(sc));      // stacked groups keep their own width; the column is the widest
                sc.X0 = shelfX; sc.Span = own;
                sc.Shift = stacked ? 0 : sc.PreviewShift >= 0 ? sc.PreviewShift : FirstCol(sc);
                sc.Header = new RectangleF(pad + shelfX * (cellW + gap), colY, own * cellW + (own - 1) * gap, HeaderH);
                sc.GridTop = colY + HeaderH + Theme.F(8);
                sc.Bottom = sc.GridTop + h * Ease(sc.T);
                colY = sc.Bottom + Theme.F(10);
                shelfBottom = Math.Max(shelfBottom, colY);
                y = shelfBottom;
            }
            contentHeight = Math.Max(y, shelfBottom) + pad;
            if (Scaling && !dragging && dragGroup == null)
            {
                // scaled to the columns the tiles really use (at least 4, so a lone tile doesn't grow huge); held still while dragging
                int used = 0;
                foreach (var sc in sections)
                {
                    if (sc.Id.Length > 0) { if (!sc.Header.IsEmpty) used = Math.Max(used, sc.X0 + sc.Span); }
                    else foreach (var t in sc.Tiles) used = Math.Max(used, t.Col + t.W);
                }
                used = Math.Max(4, used);
                VW = pad * 2 + used * cellW + (used - 1) * gap;
                if (!banner.IsEmpty) banner.Width = VW - pad * 2;
            }
            if (tiles.Count == 0 && sections.Count == 1) contentHeight = gridTop + Theme.F(80);
            UpdateK();
            foreach (var t in tiles) t.R = CellRect(t.S, t.Col, t.Row, t.W, t.H);
            bool resized = Width != lastArrangeWidth;
            lastArrangeWidth = Width;
            foreach (var t in tiles)
            {
                if (t.D.IsEmpty || resized || snap || (dragging && t == drag)) t.D = t.R;
                else if (t.D != t.R) StartAnim();
            }
            foreach (var sc in sections)
            {
                if (sc.Header.IsEmpty) continue;
                if (float.IsNaN(sc.HY) || resized || snap) sc.HY = sc.Header.Y;
                else if (sc.HY != sc.Header.Y) StartAnim();
            }
            scroll = Math.Max(0, Math.Min(scroll, contentHeight - VH));
        }

        /// <summary>How many columns a group needs: its tiles, and room for its heading.</summary>
        int SpanOf(Section sc) { return sc.PreviewSpan > 0 ? Math.Min(cols, sc.PreviewSpan) : OwnSpan(sc); }

        /// <summary>The first column a group's tiles use (empty columns left of it don't count).</summary>
        int FirstCol(Section sc)
        {
            int first = int.MaxValue;
            foreach (var t in sc.Tiles) { if (dragging && t == drag && dropSection != null && dropSection != sc) continue; first = Math.Min(first, t.Col); }
            return first == int.MaxValue ? 0 : first;
        }

        /// <summary>A group is exactly as wide as its tiles (a tile being dragged into another group no longer counts);
        /// an empty group is two cells wide, room for its heading.</summary>
        int OwnSpan(Section sc)
        {
            int used = -1, first = FirstCol(sc);
            foreach (var t in sc.Tiles) { if (dragging && t == drag && dropSection != null && dropSection != sc) continue; used = Math.Max(used, t.Col + t.W); }
            if (used < 0) return Math.Min(2, cols);
            return Math.Max(1, Math.Min(cols, used - first));
        }

        RectangleF CellRect(Section sc, int col, int row, int w, int h)
        {
            return new RectangleF(pad + (sc.X0 + col - sc.Shift) * (cellW + gap), sc.GridTop + row * (cellH + gap), w * cellW + (w - 1) * gap, h * cellH + (h - 1) * gap);
        }

        /// <summary>Puts each tile of a section at its wanted cell when that fits and is free, the rest at the first free spot.
        /// Sets Col/Row/W/H; returns the number of rows used. Empty cells between tiles stay empty.</summary>
        int Arrange(Section sc, Dictionary<Tile, Point> want)
        {
            var used = new List<bool[]>();
            var later = new List<Tile>();
            if (snapshot)
            {
                // a page narrower than the layout: every tile in reading order, so nothing jumps ahead of its row
                bool fits = !phonePage;      // a phone: always in reading order, so the PC's gaps don't leave holes
                foreach (var t in sc.Tiles) { Point q; if (want.TryGetValue(t, out q) && q.X + Math.Min(Cols(t.Size), cols) > cols) fits = false; }
                if (!fits)
                {
                    var order = new List<Tile>(sc.Tiles);
                    order.Sort((a, b) =>
                    {
                        Point pa, pb; bool ha = want.TryGetValue(a, out pa), hb = want.TryGetValue(b, out pb);
                        if (ha != hb) return ha ? -1 : 1;
                        if (ha && pa.Y != pb.Y) return pa.Y.CompareTo(pb.Y);
                        if (ha && pa.X != pb.X) return pa.X.CompareTo(pb.X);
                        return a.Index.CompareTo(b.Index);
                    });
                    foreach (var t in order) { t.W = Math.Min(Cols(t.Size), cols); t.H = Rows(t.Size); }
                    if (phonePage)
                    {
                        // an odd run of small tiles before a wider one would leave a single empty cell beside it:
                        // the last small tile of the run takes that cell too
                        int run = 0;
                        for (int i = 0; i <= order.Count; i++)
                        {
                            bool small = i < order.Count && order[i].W == 1 && order[i].H == 1;
                            if (small) { run++; continue; }
                            if (run % 2 == 1 && i < order.Count) order[i - 1].W = Math.Min(2, cols);
                            run = 0;
                        }
                    }
                    later = order;
                    want = new Dictionary<Tile, Point>();
                }
            }
            foreach (var t in sc.Tiles)
            {
                if (later.Contains(t)) continue;
                t.W = Math.Min(Cols(t.Size), cols); t.H = Rows(t.Size);
                Point p;
                if (want.TryGetValue(t, out p) && p.X + t.W <= cols && Free(used, p.Y, p.X, t.W, t.H)) { Mark(used, p.X, p.Y, t.W, t.H); t.Col = p.X; t.Row = p.Y; }
                else later.Add(t);
            }
            foreach (var t in later)
            {
                int row, col = 0;
                for (row = 0; ; row++)
                {
                    bool placed = false;
                    for (col = 0; col + t.W <= cols; col++)
                        if (Free(used, row, col, t.W, t.H)) { placed = true; break; }
                    if (placed) break;
                }
                Mark(used, col, row, t.W, t.H); t.Col = col; t.Row = row;
            }
            return used.Count;
        }

        void Mark(List<bool[]> used, int col, int row, int w, int h)
        {
            for (int r = row; r < row + h; r++) { while (used.Count <= r) used.Add(new bool[cols]); for (int c = col; c < col + w; c++) used[r][c] = true; }
        }

        /// <summary>Where the tiles of <paramref name="sc"/> go when <paramref name="moving"/> is put at col,row with the given
        /// size, like the Windows 8 Start screen: tiles that aren't in the way stay; a tile in the way slides along in reading
        /// order (to the right, then to the next row) to the first place that's free, which may be an empty space left there,
        /// and pushes the ones after it the same way. Always worked out from where the tiles were when the drag began, so the
        /// preview and the drop are the same, and moving back puts everything back.</summary>
        Dictionary<Tile, Point> MakeRoom(Section sc, Tile moving, int col, int row, int w, int h)
        {
            var used = new List<bool[]>();
            var place = new Dictionary<Tile, Point>();
            Mark(used, col, row, w, h);
            place[moving] = new Point(col, row);
            var others = new List<Tile>(sc.Tiles);
            others.Remove(moving);
            others.Sort((a, b) => a.Row != b.Row ? a.Row.CompareTo(b.Row) : a.Col.CompareTo(b.Col));
            // a group keeps its width: tiles wrap inside it (the part outside groups uses the whole width)
            int width = sc.Id.Length == 0 ? cols : Math.Min(cols, Math.Max(Math.Max(FirstCol(sc) + OwnSpan(sc), col + w), 1));
            foreach (var o in others)
            {
                int c = Math.Min(o.Col, Math.Max(0, width - o.W)), r = o.Row;
                while (!Free(used, r, c, o.W, o.H))
                {
                    c++;
                    if (c + o.W > Math.Max(width, o.W)) { c = 0; r++; }
                }
                Mark(used, c, r, o.W, o.H);
                place[o] = new Point(c, r);
            }
            return place;
        }

        /// <summary>The first row under everything in a section (where an added or moved-in tile goes).</summary>
        static int EndRow(Section sc) { int r = 0; foreach (var t in sc.Tiles) r = Math.Max(r, t.Row + t.H); return r; }

        /// <summary>Saves every shown tile's place and group (so nothing moves by itself later), with one tile moved
        /// (perhaps into another group) and/or resized.</summary>
        void Commit(Tile moving, Section target, int col, int row, char size)
        {
            var l = hub.Cfg.Layout;
            int w = Math.Min(Cols(size), cols), h = Rows(size);
            if (moving != null && target != moving.S && target.Collapsed) { col = 0; row = EndRow(target); }
            col = Math.Max(0, Math.Min(col, cols - w)); row = Math.Max(0, row);
            Dictionary<Tile, Point> place = moving != null ? MakeRoom(target, moving, col, row, w, h) : new Dictionary<Tile, Point>();
            Save(place, moving, target, size, null);
        }

        /// <summary>Writes every shown tile's place, group and size; rows that end up with no tile at all are removed
        /// (the rows under them move up). Gaps inside a row that still has tiles stay.</summary>
        void Save(Dictionary<Tile, Point> place, Tile moving, Section target, char size, Tile removed)
        {
            var l = hub.Cfg.Layout;
            var final = new Dictionary<Tile, Point>();
            var sectionOf = new Dictionary<Tile, Section>();
            var heights = new Dictionary<Tile, int>();
            foreach (var t in tiles)
            {
                if (t == removed) continue;
                Point p;
                if (!place.TryGetValue(t, out p)) p = new Point(t.Col, t.Row);
                final[t] = p;
                sectionOf[t] = t == moving ? target : t.S;
                heights[t] = t == moving ? Rows(size) : t.H;
            }
            // which rows of each part have any tile in them
            var usedRows = new Dictionary<Section, HashSet<int>>();
            foreach (var kv in final)
            {
                HashSet<int> u;
                if (!usedRows.TryGetValue(sectionOf[kv.Key], out u)) usedRows[sectionOf[kv.Key]] = u = new HashSet<int>();
                for (int r = kv.Value.Y; r < kv.Value.Y + heights[kv.Key]; r++) u.Add(r);
            }
            foreach (var t in new List<Tile>(final.Keys))
            {
                var u = usedRows[sectionOf[t]];
                int empty = 0;
                for (int r = 0; r < final[t].Y; r++) if (!u.Contains(r)) empty++;
                final[t] = new Point(final[t].X, final[t].Y - empty);
            }
            // a group starts at its first tile: empty columns at its left edge go
            var firstCol = new Dictionary<Section, int>();
            foreach (var kv in final)
            {
                var sc = sectionOf[kv.Key]; if (sc.Id.Length == 0) continue;
                int f; firstCol[sc] = firstCol.TryGetValue(sc, out f) ? Math.Min(f, kv.Value.X) : kv.Value.X;
            }
            foreach (var t in new List<Tile>(final.Keys)) { int f; if (firstCol.TryGetValue(sectionOf[t], out f) && f > 0) final[t] = new Point(final[t].X - f, final[t].Y); }
            foreach (var t in tiles)
            {
                if (t == removed || t.Index >= l.Count) continue;
                l[t.Index] = Config.Entry(t.Key, t == moving ? size : t.Size, final[t].X, final[t].Y, sectionOf[t].Id);
            }
            if (removed != null && removed.Index < l.Count) l.RemoveAt(removed.Index);
            Changed();
        }

        /// <summary>While dragging: the others slide to where they'd go (or back, when the spot changes).</summary>
        void Preview()
        {
            Dictionary<Tile, Point> place = drag != null && dropSection != null && !dropAppend
                ? MakeRoom(dropSection, drag, dropCol, dropRow, drag.W, drag.H) : null;
            // a group the tile widens shows its new width at once, and the groups beside it move over
            foreach (var sc in sections) { sc.PreviewSpan = 0; sc.PreviewShift = -1; }
            if (place != null && dropSection.Id.Length > 0)
            {
                int lo = int.MaxValue, hi = 0;
                foreach (var kv in place) { lo = Math.Min(lo, kv.Value.X); hi = Math.Max(hi, kv.Value.X + (kv.Key == drag ? drag.W : kv.Key.W)); }
                dropSection.PreviewSpan = hi - lo; dropSection.PreviewShift = lo;
            }
            Position(false);
            foreach (var t in tiles)
            {
                if (t == drag) continue;
                Point p;
                t.R = place != null && t.S == dropSection && place.TryGetValue(t, out p) ? CellRect(t.S, p.X, p.Y, t.W, t.H) : CellRect(t.S, t.Col, t.Row, t.W, t.H);
            }
            StartAnim();
        }

        // sizes: s small 1x1, w wide 2x1, b big 2x2, x big wide 4x2 (shows everything, so it doesn't open on hover)
        static int Cols(char size) { return size == 's' ? 1 : size == 'x' ? 4 : 2; }
        static int Rows(char size) { return size == 'b' || size == 'x' ? 2 : 1; }

        static bool Free(List<bool[]> used, int row, int col, int w, int h)
        {
            for (int r = row; r < row + h; r++)
            {
                if (r >= used.Count) continue;
                for (int c = col; c < col + w; c++) if (used[r][c]) return false;
            }
            return true;
        }

        // ---- groups ----

        void SetCollapsed(Section sc, bool collapsed)
        {
            var g = hub.Cfg.groups;
            int i = g.FindIndex(x => Config.GroupId(x) == sc.Id);
            if (i < 0) return;
            g[i] = Config.Group(sc.Id, sc.Name, collapsed, Config.GroupBelow(g[i]));
            if (collapsed && open != null && open.S == sc) { open = null; openT = 0; }
            Changed();
            StartAnim();
        }

        void RenameGroup(Section sc)
        {
            string name = Menus.Ask(FindForm(), "Rename group", "Name", sc.Name);
            if (name == null) return;
            var g = hub.Cfg.groups;
            int i = g.FindIndex(x => Config.GroupId(x) == sc.Id);
            if (i >= 0) { g[i] = Config.Group(sc.Id, name.Length == 0 ? sc.Name : name, sc.Collapsed, Config.GroupBelow(g[i])); Changed(); }
        }

        void MoveGroup(Section sc, int by)
        {
            var g = hub.Cfg.groups;
            int i = g.FindIndex(x => Config.GroupId(x) == sc.Id), j = i + by;
            if (i < 0 || j < 0 || j >= g.Count) return;
            var item = g[i]; g.RemoveAt(i); g.Insert(j, item);
            Changed();
        }

        /// <summary>Removes a group; its tiles go under the tiles outside groups, keeping their arrangement.</summary>
        void RemoveGroup(Section sc)
        {
            var l = hub.Cfg.Layout;
            var none = sections[0];
            int shift = EndRow(none);
            foreach (var t in tiles)
            {
                if (t.Index >= l.Count) continue;
                if (t.S == sc) l[t.Index] = Config.Entry(t.Key, t.Size, t.Col, t.Row + shift, "");
                else l[t.Index] = Config.Entry(t.Key, t.Size, t.Col, t.Row, t.S.Id);
            }
            // tiles of this group that aren't shown now (no reading) leave the group too
            for (int i = 0; i < l.Count; i++) if (Config.GroupOf(l[i]) == sc.Id) l[i] = Config.Entry(Config.KeyOf(l[i]), Config.SizeOf(l[i]), -1, -1, "");
            hub.Cfg.groups.RemoveAll(x => Config.GroupId(x) == sc.Id);
            Changed();
            DoLayout();
            Save(new Dictionary<Tile, Point>(), null, null, 's', null);    // no empty rows left behind
        }

        Section NewGroupFor(Tile t)
        {
            string name = Menus.Ask(FindForm(), "New group", "Name of the group", "Group " + (hub.Cfg.groups.Count + 1));
            if (name == null) return null;
            string id = hub.Cfg.NewGroup(name.Length == 0 ? "Group" : name);
            layoutVersion = -1; DoLayout();
            var sc = sections.Find(x => x.Id == id);
            if (t != null && sc != null) Commit(t, sc, 0, 0, t.Size);
            else Changed();
            return sc;
        }

        // ---- the opened (hovered) tile ----

        RectangleF OpenRect(Tile t)
        {
            int w = t.Size == 'b' || t.Size == 'x' ? 4 : 3, h = t.Size == 'x' ? 3 : 2;
            w = Math.Min(w, Math.Max(2, cols));
            if (w == 2 && (t.Size == 'b' || t.Size == 'x')) h = 3;
            float W = w * cellW + (w - 1) * gap, H = h * cellH + (h - 1) * gap;
            if (W < t.R.Width) W = t.R.Width;
            if (H < t.R.Height) H = t.R.Height;
            float x = t.R.X, y = t.R.Y;
            float right = VW - pad;
            if (x + W > right) x = Math.Max(pad, t.R.Right - W);
            float viewBottom = scroll + VH - pad;
            if (y + H > viewBottom) y = Math.Max(scroll + pad, t.R.Bottom - H);
            return new RectangleF(x, y, W, H);
        }

        static float Ease(float t) { t = Math.Max(0, Math.Min(1, t)); return 1 - (1 - t) * (1 - t) * (1 - t); }

        RectangleF CurrentOpenRect()
        {
            var a = open.R; var b = OpenRect(open);
            float e = Ease(openT);
            return new RectangleF(a.X + (b.X - a.X) * e, a.Y + (b.Y - a.Y) * e, a.Width + (b.Width - a.Width) * e, a.Height + (b.Height - a.Height) * e);
        }

        void StartAnim() { if (snapshot) return; animLast = DateTime.UtcNow; if (!animTimer.Enabled) animTimer.Start(); }

        void Animate()
        {
            var now = DateTime.UtcNow;
            float dt = (float)(now - animLast).TotalMilliseconds; animLast = now;
            bool sliding = false;
            // groups opening or closing
            bool folding = false;
            foreach (var sc in sections)
            {
                float target = sc.Collapsed ? 0 : 1;
                if (sc.T == target) continue;
                sc.T = target > sc.T ? Math.Min(1, sc.T + dt / 200f) : Math.Max(0, sc.T - dt / 170f);
                folding = true;
            }
            if (folding) { Position(true); Invalidate(); sliding = true; }
            float k = 1f - (float)Math.Exp(-dt / 55.0);
            foreach (var sc in sections)
            {
                if (sc.Header.IsEmpty || float.IsNaN(sc.HY) || sc.HY == sc.Header.Y) continue;
                float d = sc.Header.Y - sc.HY;
                if (Math.Abs(d) < 0.6f) sc.HY = sc.Header.Y; else { sc.HY += d * k; sliding = true; }
            }
            if (live != null && live.Flip != liveTarget)
            {
                float step = dt / 420f;
                live.Flip = liveTarget > live.Flip ? Math.Min(liveTarget, live.Flip + step) : Math.Max(liveTarget, live.Flip - step);
                InvalidateV(new RectangleF(live.D.X - 2, live.D.Y - scroll - 2, live.D.Width + 4, live.D.Height + 4));
                sliding = true;
                if (live.Flip == 0 && liveTarget == 0) live = null;
            }
            foreach (var t in tiles)
            {
                if (t.D == t.R || (dragging && t == drag)) continue;
                float dx = t.R.X - t.D.X, dy = t.R.Y - t.D.Y, dw = t.R.Width - t.D.Width, dh = t.R.Height - t.D.Height;
                if (Math.Abs(dx) < 0.6f && Math.Abs(dy) < 0.6f && Math.Abs(dw) < 0.6f && Math.Abs(dh) < 0.6f) t.D = t.R;
                else { t.D = new RectangleF(t.D.X + dx * k, t.D.Y + dy * k, t.D.Width + dw * k, t.D.Height + dh * k); sliding = true; }
            }
            if (sliding || (dragging && !sliding)) Invalidate();
            if (open == null) { if (!sliding) animTimer.Stop(); return; }
            var before = CurrentOpenRect();
            openT += openDir > 0 ? dt / 160f : -dt / 110f;
            if (openT >= 1) { openT = 1; if (!sliding) animTimer.Stop(); }
            if (openT <= 0) { openT = 0; if (!sliding) animTimer.Stop(); open = null; }
            var after = open != null ? CurrentOpenRect() : before;
            var u = RectangleF.Union(before, after);
            u.Inflate(Theme.F(26), Theme.F(26));
            InvalidateV(new RectangleF(u.X, u.Y - scroll, u.Width, u.Height));
        }

        void Close()
        {
            hoverTimer.Stop();
            if (open != null && openDir > 0) { openDir = -1; StartAnim(); }
        }

        // ---- input ----

        Tile TileAt(PointF p)
        {
            var q = new PointF(p.X, p.Y + scroll);
            if (open != null && CurrentOpenRect().Contains(q)) return open;
            foreach (var t in tiles) if (t.S.T >= 0.999f && t.D.Contains(q)) return t;
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            e = V(e);
            mouse = e.Location;
            if (e.Button == MouseButtons.Left && ControlMove(e.Location)) { base.OnMouseMove(e); return; }
            {
                var ct = TileAt(e.Location) as ControlTile;
                var want = ct != null && HitAt(ct, e.Location) != null ? Cursors.Hand : Cursors.Default;
                if (Cursor != want) Cursor = want;
                if (ct != null) Invalidate(Rectangle.Round(new RectangleF(ct.D.X * K, (ct.D.Y - scroll) * K, ct.D.Width * K + 2, ct.D.Height * K + 2)));
            }
            if (downHeader != null && e.Button == MouseButtons.Left)
            {
                if (dragGroup == null && (Math.Abs(e.X - downAt.X) > Theme.F(6) || Math.Abs(e.Y - downAt.Y) > Theme.F(6)))
                {
                    dragGroup = downHeader; Close(); open = null; openT = 0; hover = null;
                    groupGrabX = downAt.X - dragGroup.Header.X; groupGrabY = downAt.Y + scroll - dragGroup.Header.Y;
                    groupDropIndex = -1; groupTarget = null;
                }
                if (dragGroup != null) { MoveGroupDrag(e.Location); Invalidate(); return; }
            }
            if (downTile != null && e.Button == MouseButtons.Left)
            {
                if (!dragging && (Math.Abs(e.X - downAt.X) > Theme.F(6) || Math.Abs(e.Y - downAt.Y) > Theme.F(6)))
                {
                    dragging = true; drag = downTile; Close(); open = null; openT = 0; hover = null; LiveReset();
                    dragOffset = new PointF(downAt.X - drag.R.X, downAt.Y + scroll - drag.R.Y);
                    dropCol = drag.Col; dropRow = drag.Row; dropSection = drag.S; dropAppend = false;
                    Position(false);
                }
                if (dragging) { MoveDragged(e.Location); Invalidate(); return; }
            }
            var hh = HeaderAt(e.Location);
            if (hh != hoverHeader) { hoverHeader = hh; Invalidate(); }
            var t = TileAt(e.Location);
            if (t != hover)
            {
                hover = t;
                if (t != null && t == live) LiveReset();     // under the mouse: its front, and it holds still
                hoverTimer.Stop();
                if (open != null && t != open) Close();
                if (t != null && t != open && t.Size != 'x' && t.Opens) hoverTimer.Start();     // a big wide tile already shows it all
                Invalidate();
            }
            Cursor = t != null || hh != null ? Cursors.Hand : Cursors.Default;
            if (t != null && (t is ChartTile || t is GaugeTile || t is SensorTile))
            {
                chartState.HoverX = e.X;
                var r = t == open ? CurrentOpenRect() : t.R;
                InvalidateV(new RectangleF(r.X - 2, r.Y - scroll - 2, r.Width + 4, r.Height + 4));
            }
            base.OnMouseMove(e);
        }

        void MoveGroupDrag(Point p)
        {
            // the group under the mouse, and which side of it: beside it (a column before or after) or above / below it
            float x = p.X, y = p.Y + scroll;
            Section best = null; float bestD = float.MaxValue;
            foreach (var sc in sections)
            {
                if (sc.Id.Length == 0 || sc == dragGroup) continue;
                var r = new RectangleF(sc.Header.X, sc.Header.Y, sc.Header.Width, Math.Max(sc.Bottom, sc.Header.Bottom) - sc.Header.Y);
                float dx = x < r.Left ? r.Left - x : x > r.Right ? x - r.Right : 0, dy = y < r.Top ? r.Top - y : y > r.Bottom ? y - r.Bottom : 0;
                float d = dx * dx + dy * dy;
                if (d < bestD) { bestD = d; best = sc; }
            }
            groupTarget = best;
            if (best != null)
            {
                var r = best.Header; float bottom = Math.Max(best.Bottom, r.Bottom), edge = Math.Min(Theme.F(60), r.Width / 4);
                if (x < r.Left + edge) groupMode = 'l';
                else if (x > r.Right - edge) groupMode = 'r';
                else groupMode = y < (r.Top + bottom) / 2 ? 'a' : 'b';
            }
            if (p.Y > VH - Theme.F(40) && scroll < contentHeight - VH) scroll = Math.Min(contentHeight - VH, scroll + Theme.F(24));
            else if (p.Y < Theme.F(40) && scroll > 0) scroll = Math.Max(0, scroll - Theme.F(24));
        }

        /// <summary>The groups as columns, left to right, each a list of group ids from top to bottom.</summary>
        List<List<string>> GroupColumns()
        {
            var cols2 = new List<List<string>>();
            foreach (var g in hub.Cfg.groups)
            {
                if (cols2.Count == 0 || !Config.GroupBelow(g)) cols2.Add(new List<string>());
                cols2[cols2.Count - 1].Add(Config.GroupId(g));
            }
            return cols2;
        }

        /// <summary>Puts a group beside ('l' / 'r') or above / below ('a' / 'b') another one, and writes the new order and columns.</summary>
        bool PlaceGroup(string id, string target, char mode)
        {
            if (id == target) return false;
            var g = hub.Cfg.groups;
            var byId = new Dictionary<string, string>();
            foreach (var x in g) byId[Config.GroupId(x)] = x;
            if (!byId.ContainsKey(id) || !byId.ContainsKey(target)) return false;
            string before = string.Join(";", g.ToArray());
            var colsList = GroupColumns();
            foreach (var c in colsList) c.Remove(id);
            colsList.RemoveAll(c => c.Count == 0);
            int ci = colsList.FindIndex(c => c.Contains(target));
            if (mode == 'l') colsList.Insert(ci, new List<string> { id });
            else if (mode == 'r') colsList.Insert(ci + 1, new List<string> { id });
            else { int ri = colsList[ci].IndexOf(target); colsList[ci].Insert(mode == 'a' ? ri : ri + 1, id); }
            g.Clear();
            foreach (var c in colsList)
                for (int i = 0; i < c.Count; i++)
                {
                    var d = byId[c[i]];
                    g.Add(Config.Group(c[i], Config.GroupName(d), Config.GroupCollapsed(d), i > 0));
                }
            return string.Join(";", g.ToArray()) != before;
        }

        void EndGroupDrag(bool drop)
        {
            var sc = dragGroup;
            dragGroup = null; downHeader = null;
            if (sc == null) return;
            var g = hub.Cfg.groups;
            int from = g.FindIndex(x => Config.GroupId(x) == sc.Id);
            if (drop && groupTarget != null) { if (PlaceGroup(sc.Id, groupTarget.Id, groupMode)) Changed(); }
            else if (drop && from >= 0 && groupDropIndex >= 0 && groupDropIndex != from)
            {
                // by position in the order only (a column of its own)
                var item = g[from]; g.RemoveAt(from);
                g.Insert(Math.Max(0, Math.Min(groupDropIndex, g.Count)), Config.Group(Config.GroupId(item), Config.GroupName(item), Config.GroupCollapsed(item)));
                Changed();
            }
            groupTarget = null;
            Position(false);
            Invalidate();
        }

        Section HeaderAt(PointF p)
        {
            var q = new PointF(p.X, p.Y + scroll);
            foreach (var sc in sections) if (!sc.Header.IsEmpty && sc.Header.Contains(q)) return sc;
            return null;
        }

        /// <summary>The part of the dashboard at a height (content coordinates).</summary>
        /// <summary>The part a dragged tile goes into, from where its left edge is (content x) and the mouse's height.
        /// A tile whose left edge sits on a group, or just past its right edge (less than a third of a cell into the next
        /// group, or in the empty space right of it), goes into that group, which then grows wider.</summary>
        Section SectionAt(float xLeft, float y)
        {
            float fc = (xLeft - pad) / (cellW + gap);
            Section pick = null, widen = null;
            foreach (var sc in sections)
            {
                if (sc.Id.Length == 0) continue;
                float top = sc.Header.Y - Theme.F(6), bottom = Math.Max(sc.Bottom, sc.GridTop + cellH) + Theme.F(10);
                if (y < top || y >= bottom || fc < sc.X0 - 0.5f) continue;                  // not in its band, or left of it
                if (fc < sc.X0 + sc.Span - 0.15f) { if (pick == null || sc.X0 < pick.X0) pick = sc; }   // on it (the left one wins at a border)
                else if (widen == null || sc.X0 > widen.X0) widen = sc;                     // right of it: the nearest one to the left
            }
            if (pick != null) return pick;
            if (widen != null) return widen;
            // not beside any group: the part whose top is the last one above the mouse, in that column
            Section best = sections[0]; float bestTop = float.MinValue;
            int c = (int)Math.Floor(fc + 0.5f);
            foreach (var sc in sections)
            {
                if (sc.Id.Length > 0 && (c < sc.X0 || c >= sc.X0 + sc.Span)) continue;
                float top = sc.Header.IsEmpty ? sc.GridTop : sc.Header.Y;
                if (y >= top - Theme.F(6) && top >= bestTop) { best = sc; bestTop = top; }
            }
            return best;
        }

        void MoveDragged(Point p)
        {
            var sc = SectionAt(p.X - dragOffset.X, p.Y + scroll);
            bool append = sc.Collapsed || sc.T < 0.5f;
            int c = 0, r = 0;
            if (!append)
            {
                // the cell under the dragged tile's top-left corner, snapped to the grid
                float x = p.X - dragOffset.X - pad - sc.X0 * (cellW + gap), y = p.Y + scroll - dragOffset.Y - sc.GridTop;
                float fc = x / (cellW + gap) + sc.Shift, fr = y / (cellH + gap);
                c = (int)Math.Round(fc); r = (int)Math.Round(fr);
                // a little stickiness at cell borders, so the spot doesn't flicker between two cells
                if (sc == dropSection && !dropAppend && Math.Abs(fc - dropCol) < 0.65f && Math.Abs(fr - dropRow) < 0.65f) { c = dropCol; r = dropRow; }
                c = Math.Max(0, Math.Min(c, (Scaling ? cols : cols - sc.X0 + sc.Shift) - drag.W)); r = Math.Max(0, Math.Min(r, sc.Rows));
            }
            // scroll when dragging near the top or bottom edge
            if (p.Y > VH - Theme.F(40) && scroll < contentHeight - VH) { scroll = Math.Min(contentHeight - VH, scroll + Theme.F(24)); Invalidate(); }
            else if (p.Y < Theme.F(40) && scroll > 0) { scroll = Math.Max(0, scroll - Theme.F(24)); Invalidate(); }
            if (sc == dropSection && append == dropAppend && c == dropCol && r == dropRow) return;
            dropSection = sc; dropAppend = append; dropCol = c; dropRow = r;
            // a new spot: the others slide straight from where they are now to where they'd go (no trip home in between)
            dwellTimer.Stop(); dwellTimer.Start();
        }

        void EndDrag(bool drop)
        {
            dwellTimer.Stop();
            var t = drag;
            dragging = false; drag = null;
            foreach (var sc in sections) { sc.PreviewSpan = 0; sc.PreviewShift = -1; }
            if (t == null) return;
            t.D = new RectangleF(mouse.X - dragOffset.X, mouse.Y + scroll - dragOffset.Y, t.R.Width, t.R.Height);   // slides from the mouse into place
            if (drop && dropSection != null && (dropSection != t.S || dropAppend || dropCol != t.Col || dropRow != t.Row))
                Commit(t, dropSection, dropCol, dropRow, t.Size);
            else { Position(false); Preview(); }
            dropSection = null;
            StartAnim();
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            e = V(e);
            if (e.Button == MouseButtons.Left)
            {
                downTile = TileAt(e.Location); downAt = e.Location; dragging = false;
                if (downTile != null && ControlDown(downTile, e.Location)) { downTile = null; downHeader = null; base.OnMouseDown(e); return; }
                var hs = HeaderAt(e.Location);
                downHeader = downTile == null ? hs : null;     // a click opens or closes it; a drag moves the group
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            var real = e.Location;
            e = V(e);
            if (e.Button == MouseButtons.Left && ControlUp(e.Location)) { downTile = null; base.OnMouseUp(e); return; }
            if (e.Button == MouseButtons.Left && (dragGroup != null || downHeader != null))
            {
                if (dragGroup != null) EndGroupDrag(true);
                else { var hs = downHeader; downHeader = null; if (hs == HeaderAt(e.Location)) SetCollapsed(hs, !hs.Collapsed); }
                downTile = null;
            }
            else if (e.Button == MouseButtons.Left)
            {
                if (dragging) EndDrag(true);
                else if (downTile != null && downTile == TileAt(e.Location))
                {
                    var s = downTile.Target(hub);
                    if (s != null && SensorClicked != null) SensorClicked(s);
                }
                else if (!lhmButton.IsEmpty && lhmOffer != null && lhmButton.Contains(new PointF(e.X, e.Y + scroll)))
                {
                    string exe = lhmOffer;
                    System.Threading.ThreadPool.QueueUserWorkItem(_ => LhmUpdate.Open(exe));    // Windows may ask for permission; a cancel stays quiet
                }
                else if (banner.Contains(new PointF(e.X, e.Y + scroll)) && SetupClicked != null) SetupClicked(this, EventArgs.Empty);
                downTile = null;
            }
            else if (e.Button == MouseButtons.Right)
            {
                var hs = HeaderAt(e.Location);
                if (hs != null) GroupMenu(hs, real); else Menu(TileAt(e.Location), real);
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hoverHeader = null;
            hover = null; hoverTimer.Stop(); chartState.HoverX = -1; mouse = new Point(-1, -1);
            if (!dragging) Close();
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape && dragging) EndDrag(false);     // Esc puts it back
            if (e.KeyCode == Keys.Escape && dragGroup != null) EndGroupDrag(false);
            base.OnKeyDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var wt = TileAt(V(e).Location);
            if (wt != null && ControlWheel(wt, e.Delta)) { base.OnMouseWheel(e); return; }
            float max = Math.Max(0, contentHeight - VH);
            float ns = Math.Max(0, Math.Min(max, scroll - e.Delta * Theme.F(0.6f) / K));
            if (ns != scroll) { scroll = ns; Close(); open = null; openT = 0; Invalidate(); }
            base.OnMouseWheel(e);
        }

        protected override void OnMouseEnter(EventArgs e) { Focus(); base.OnMouseEnter(e); }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) { hoverTimer.Stop(); animTimer.Stop(); dwellTimer.Stop(); open = null; openT = 0; dragging = false; drag = null; foreach (var t in tiles) t.D = t.R; }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (dragging && !Capture) EndDrag(false);
            if (dragGroup != null && !Capture) EndGroupDrag(false);
        }

        void Menu(Tile t, Point at)
        {
            Close(); open = null; openT = 0;
            var m = Menus.New();
            var l = hub.Cfg.Layout;
            if (t != null)
            {
                var title = Menus.Item(m, t.Title, null); title.Enabled = false;
                m.Items.Add(new ToolStripSeparator());
                ControlMenu(t, m);
                string[] names = { "Small", "Wide", "Big", "Big wide (shows everything)" }; char[] codes = { 's', 'w', 'b', 'x' };
                for (int i = 0; i < codes.Length; i++)
                {
                    char c = codes[i];
                    var it = Menus.Item(m, names[i], () => { if (t.Index < l.Count && t.Size != c) Commit(t, t.S, t.Col, t.Row, c); });
                    it.Checked = t.Size == c;
                }
                m.Items.Add(new ToolStripSeparator());
                var mv = Menus.Item(m, "Move to group", null);
                foreach (var sc0 in sections)
                {
                    var sc = sc0;
                    var it = Menus.Item(mv, sc.Id.Length == 0 ? "No group" : sc.Name, () => { if (sc != t.S) Commit(t, sc, 0, EndRow(sc), t.Size); });
                    it.Checked = sc == t.S;
                }
                Menus.Item(mv, "New group…", () => NewGroupFor(t));
                Menus.Item(m, "Settings…", () => { CardSettings.Show(FindForm(), this, t.Key, t.Base, t.Title); });
                Menus.Item(m, "Remove tile", () => { if (t.Index < l.Count) { hub.Cfg.DropOpts(t.Key); Save(new Dictionary<Tile, Point>(), null, null, 's', t); } });
                var s = t.Target(hub);
                if (s != null) Menus.Item(m, "Open in Sensors", () => { if (SensorClicked != null) SensorClicked(s); });
                m.Items.Add(new ToolStripSeparator());
            }
            var add = Menus.Item(m, "Add tile", null);
            foreach (var group in Catalog)
            {
                var gi = Menus.Item(add, group[0], null);
                int n = 0;
                for (int i = 1; i < group.Length; i++)
                {
                    string key = group[i];
                    var tile = Make(key + "|s");
                    if (tile == null) continue;
                    bool has = tile.Available(hub);
                    var it = Menus.Item(gi, tile.Title + (has ? "" : " (this PC doesn't report it)"), () => AddTile(key));
                    it.Enabled = has;
                    n++;
                }
                if (n == 0) { var none = Menus.Item(gi, "All of them are on the dashboard", null); none.Enabled = false; }
            }
            var pin = Menus.Item(add, "Any sensor…", () => { if (SensorClicked != null) SensorClicked(null); });
            pin.ToolTipText = "Opens Sensors: pick a sensor and click Pin to dashboard.";
            Menus.Item(m, "New group…", () => NewGroupFor(null));
            m.Show(this, at);
        }

        void GroupMenu(Section sc, Point at)
        {
            Close(); open = null; openT = 0;
            var m = Menus.New();
            Menus.Item(m, sc.Collapsed ? "Open group" : "Close group", () => SetCollapsed(sc, !sc.Collapsed));
            Menus.Item(m, "Rename…", () => RenameGroup(sc));
            m.Items.Add(new ToolStripSeparator());
            int i = sections.IndexOf(sc);
            Menus.Item(m, "Move group up", () => MoveGroup(sc, -1)).Enabled = i > 1;
            Menus.Item(m, "Move group down", () => MoveGroup(sc, 1)).Enabled = i < sections.Count - 1;
            m.Items.Add(new ToolStripSeparator());
            Menus.Item(m, "Remove group (keeps its tiles)", () => RemoveGroup(sc));
            Menus.Item(m, "New group…", () => NewGroupFor(null));
            m.Show(this, at);
        }

        /// <summary>What a tile's settings can leave out: (id, label, ticked). Empty when it shows one reading.</summary>
        public List<KeyValuePair<string, string>> InstancesOf(string key, string baseKey)
        {
            var l = new List<KeyValuePair<string, string>>();
            Action<List<Sensor>, Func<Sensor, string>> sens = (list, name) => { foreach (var x in list) l.Add(new KeyValuePair<string, string>(x.Id, name(x))); };
            Func<string, string> hwName = id => { foreach (var x in hub.Sensors) if (x.HardwareId == id) return x.HardwareName; return id; };
            switch (baseKey)
            {
                case "card:drives": sens(hub.Drives, x => x.HardwareName.Replace("Windows · Drive ", "")); break;
                case "card:fans": sens(hub.Fans, x => x.Name); break;
                case "card:threads": sens(hub.Cores, x => x.Name); break;
                case "card:coreclocks": sens(hub.CoreClocks, x => x.Name); break;
                case "card:health": foreach (var h in hub.StorageHw) l.Add(new KeyValuePair<string, string>(h, hwName(h))); break;
                case "card:nics": foreach (var h in hub.NicHw) l.Add(new KeyValuePair<string, string>(h, hwName(h))); break;
                case "card:users":
                    if (hub.Controls != null) foreach (var u in hub.Controls.Sessions)
                        { string id = "user:" + u.User; if (!l.Exists(x => x.Key == id)) l.Add(new KeyValuePair<string, string>(id, u.User)); }
                    break;
                case "card:top":
                    var top = CardTile.TopGroups(hub, key, false);
                    for (int i = 0; i < top.Count && i < 40; i++) l.Add(new KeyValuePair<string, string>("proc:" + top[i].Key, top[i].Key));
                    foreach (var o in hub.Cfg.HiddenOf(key)) if (o.StartsWith("proc:") && !l.Exists(x => x.Key == o)) l.Add(new KeyValuePair<string, string>(o, o.Substring(5)));
                    break;
                default:
                    if (baseKey.StartsWith("chart:"))
                    {
                        var each = ChartTile.Each(hub, baseKey);
                        if (each != null && each.Count > 1) foreach (var x in each) l.Add(new KeyValuePair<string, string>("inst:" + x.HardwareId, ChartTile.Short(x)));
                        var t = Make(baseKey + "|s") as ChartTile;
                        if (t != null) { var names = t.LineNames(hub); if (names.Count > 1) foreach (var n in names) l.Add(new KeyValuePair<string, string>("line:" + n, n + " line")); }
                    }
                    break;
            }
            return l;
        }

        /// <summary>A tile's own settings changed: draw it again and save.</summary>
        public void OptsChanged() { Invalidate(); if (LayoutChanged != null) LayoutChanged(this, EventArgs.Empty); }

        void Changed()
        {
            layoutVersion = -1;
            Invalidate();
            if (LayoutChanged != null) LayoutChanged(this, EventArgs.Empty);
        }

        // ---- painting ----

        protected override void Render(PaintEventArgs e)
        {
            DoLayout();
            UpdateK();
            Census();
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            Draw.Setup(g);
            float KD = K * extra;
            if (KD != 1) g.ScaleTransform(KD, KD);
            g.TranslateTransform(0, -scroll);
            var clip = new RectangleF(e.ClipRectangle.X / KD, e.ClipRectangle.Y / KD + scroll, e.ClipRectangle.Width / KD + 2, e.ClipRectangle.Height / KD + 2);

            if (!banner.IsEmpty && banner.IntersectsWith(clip)) PaintBanner(g);
            if (tiles.Count == 0 && hub.Sensors.Count > 0)
                Draw.Text(g, "No tiles. Right-click here and choose Add tile.", Theme.Font(13), Theme.Text3, pad, (banner.IsEmpty ? pad : banner.Bottom + gap) + Theme.F(10), 0);

            foreach (var sc in sections) if (!sc.Header.IsEmpty && sc != dragGroup) PaintHeader(g, sc, sc.HY - sc.Header.Y);
            if (dragging && drag != null)
            {
                // every free slot, faintly, so gaps can be planned
                foreach (var sc in sections)
                {
                    if (sc.T < 0.999f) continue;
                    var used = new List<bool[]>();
                    foreach (var t in sc.Tiles) if (t != drag) Mark(used, t.Col, t.Row, t.W, t.H);
                    for (int r = 0; r < sc.Rows + 1; r++)
                        for (int c = 0; c < cols; c++)
                            if (Free(used, r, c, 1, 1))
                            {
                                var cr = CellRect(sc, c, r, 1, 1);
                                if (cr.IntersectsWith(clip)) Draw.FillRound(g, cr, Theme.F(8), Theme.A(Theme.Panel, 120));
                            }
                }
                // the ghost: the cells it lands on, or the heading of a closed group
                var gr = dropSection == null ? RectangleF.Empty : dropAppend ? dropSection.Header : CellRect(dropSection, dropCol, dropRow, drag.W, drag.H);
                if (!gr.IsEmpty)
                {
                    Draw.FillRound(g, gr, Theme.F(8), Theme.A(Theme.Accent, 26));
                    using (var p = Theme.Round(gr, Theme.F(8))) using (var pen = new Pen(Theme.A(Theme.Accent, 150), Theme.F(1.5f)) { DashStyle = DashStyle.Dash }) g.DrawPath(pen, p);
                }
            }
            foreach (var t in tiles)
            {
                if (t == open || t == drag || t.S == dragGroup || t.S.T <= 0.001f || !t.D.IntersectsWith(clip)) continue;
                if (t.S.T < 0.999f)
                {
                    // a group opening or closing: its tiles show only inside its shrinking area
                    var st2 = g.Save();
                    float cx0 = t.S.Header.IsEmpty ? 0 : t.S.Header.X - Theme.F(4), cw = t.S.Header.IsEmpty ? VW : t.S.Header.Width + Theme.F(8);
                    g.SetClip(new RectangleF(cx0, t.S.GridTop, cw, Math.Max(0, t.S.Bottom - t.S.GridTop)), CombineMode.Intersect);
                    PaintTile(g, t, t.D, t.Size == 'x');
                    g.Restore(st2);
                }
                else PaintTile(g, t, t.D, t.Size == 'x');
            }
            if (dragging && drag != null)
            {
                // the tile itself follows the mouse
                var r = new RectangleF(mouse.X - dragOffset.X, mouse.Y + scroll - dragOffset.Y, drag.R.Width, drag.R.Height);
                Shadow(g, r);
                PaintTile(g, drag, r, drag.Size == 'x');
            }
            if (dragGroup != null)
            {
                // where the group lands: a line beside, above or below the group it goes next to
                if (groupTarget != null)
                {
                    var tr = groupTarget.Header; float tb = Math.Max(groupTarget.Bottom, tr.Bottom), w4 = Theme.F(4);
                    RectangleF line = groupMode == 'l' ? new RectangleF(tr.Left - gap / 2 - w4 / 2, tr.Top, w4, tb - tr.Top)
                        : groupMode == 'r' ? new RectangleF(tr.Right + gap / 2 - w4 / 2, tr.Top, w4, tb - tr.Top)
                        : groupMode == 'a' ? new RectangleF(tr.Left, tr.Top - Theme.F(7), tr.Width, w4)
                        : new RectangleF(tr.Left, tb + Theme.F(2), tr.Width, w4);
                    Draw.FillRound(g, line, Theme.F(2), Theme.Accent);
                }
                // the group itself follows the mouse, heading and tiles
                float dy = mouse.Y + scroll - groupGrabY - dragGroup.Header.Y, dx = mouse.X - groupGrabX - dragGroup.Header.X;
                var st3 = g.Save();
                g.TranslateTransform(dx, dy);
                var body = new RectangleF(dragGroup.Header.X - Theme.F(6), dragGroup.Header.Y - Theme.F(4), dragGroup.Header.Width + Theme.F(12), Math.Max(dragGroup.Header.Height, dragGroup.Bottom - dragGroup.Header.Y) + Theme.F(8));
                Shadow(g, body);
                Draw.FillRound(g, body, Theme.F(8), Theme.Bg);
                PaintHeader(g, dragGroup, 0);
                foreach (var t in dragGroup.Tiles) if (dragGroup.T > 0.001f) PaintTile(g, t, t.R, t.Size == 'x');
                g.Restore(st3);
            }
            if (open != null)
            {
                var r = CurrentOpenRect();
                Shadow(g, r);
                PaintTile(g, open, r, openT > 0.55f || open.Size == 'x');
            }
            g.ResetTransform();
            if (contentHeight > VH + 1)
            {
                // in window pixels: the content is K times its layout size
                float total = contentHeight * K, at = scroll * K;
                float th = Math.Max(Theme.F(30), Height * Height / total);
                float ty = (Height - th) * at / (total - Height);
                Draw.FillRound(g, new RectangleF(Width - Theme.F(7), ty + Theme.F(2), Theme.F(4), th - Theme.F(4)), Theme.F(2), Theme.A(Theme.Text3, 120));
            }
        }

        void PaintTile(Graphics g, Tile t, RectangleF r, bool opened)
        {
            var st = g.Save();
            bool hv = t == hover || t == open;
            Draw.Card(g, r, hv ? Theme.Mix(Theme.Panel, Theme.Hover, 0.3f) : Theme.Panel);
            using (var p = Theme.Round(r, Theme.F(8))) g.SetClip(p, CombineMode.Intersect);
            var keepCur = cur; var keepCfg = curCfg; string keepTitle = t.Title;
            cur = t; curCfg = hub.Cfg;
            string nm = hub.Cfg.Opt(t.Key, "name");
            if (nm != null) t.Title = nm;
            try
            {
                if (t.Flip <= 0 || snapshot) t.Paint(g, this, r, opened);
                else
                {
                    // the front slides up and out, the other side slides in under it (eased), like a Windows 8 live tile
                    float e = t.Flip * t.Flip * (3 - 2 * t.Flip), h = r.Height;
                    var s2 = g.Save(); g.TranslateTransform(0, -e * h);
                    if (e < 1) t.Paint(g, this, r, opened);
                    g.Restore(s2); s2 = g.Save(); g.TranslateTransform(0, (1 - e) * h);
                    PaintBack(g, t, r);
                    g.Restore(s2);
                }
            }
            finally { g.Restore(st); cur = keepCur; curCfg = keepCfg; t.Title = keepTitle; }
            if (hv)
                using (var p = Theme.Round(r, Theme.F(8))) using (var pen = new Pen(t == open ? Theme.A(Theme.Accent, (int)(60 + 80 * openT)) : Theme.A(Theme.Text, 30), Theme.F(1))) g.DrawPath(pen, p);
        }

        void PaintHeader(Graphics g, Section sc, float dy)
        {
            var r = sc.Header;
            r.Offset(0, dy);
            bool hv = sc == hoverHeader || (dragging && dropSection == sc);
            if (hv) Draw.FillRound(g, r, Theme.F(6), Theme.Panel);
            // the arrow turns as the group opens and closes
            float cx = r.X + Theme.F(18), cy = r.Y + r.Height / 2, a = Theme.F(5);
            float t = Ease(sc.T);
            var st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(-90 + 90 * t);
            Icons.Draw(g, "chevron", new RectangleF(-a * 1.6f, -a * 1.6f, a * 3.2f, a * 3.2f), Theme.Text2);
            g.Restore(st);
            float x = r.X + Theme.F(34), room = r.Right - Theme.F(8) - x;
            // the name first (cut with "…" when the group is narrow); the tile count and the line only where there's room
            float w = Math.Min(Draw.Measure(g, sc.Name ?? "", Theme.Bold(15)).Width, room);
            Draw.TextFit(g, sc.Name ?? "", Theme.Bold(15), Theme.Text, x, r.Y + Theme.F(8), room, 0);
            int n = 0; foreach (var tt in sc.Tiles) if (tt != drag) n++;
            string count = n == 1 ? "1 tile" : n + " tiles";
            if (x + w + Theme.F(10) + Draw.Measure(g, count, Theme.Font(12)).Width < r.Right - Theme.F(8))
                Draw.Text(g, count, Theme.Font(12), Theme.Text3, x + w + Theme.F(10), r.Y + Theme.F(11), 0);
            if (r.Right - Theme.F(12) > x + w + Theme.F(80))
                using (var pen = new Pen(Theme.A(Theme.Text3, 60), 1))
                    g.DrawLine(pen, x + w + Theme.F(80), cy, r.Right - Theme.F(12), cy);
        }

        static void Shadow(Graphics g, RectangleF r)
        {
            for (int i = 4; i >= 1; i--)
            {
                var s = RectangleF.Inflate(r, Theme.F(i * 3), Theme.F(i * 3));
                s.Offset(0, Theme.F(i * 2));
                Draw.FillRound(g, s, Theme.F(12 + i * 3), Color.FromArgb(18, 0, 0, 0));
            }
        }

        /// <summary>Whether Libre Hardware Monitor runs on this PC; remembers where it lives, and offers to open it when it doesn't run.</summary>
        void LookForLhm()
        {
            if (snapshot || hub.IsRemote || !hub.Cfg.lhmEnabled || lhmLooking) return;
            bool missing = !hub.SourceConnected;
            if (!missing && lhmSeen) { if (lhmOffer != null) { lhmOffer = null; Invalidate(); } return; }
            lhmLooking = true;
            string remembered = hub.Cfg.lhmExe;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                LhmInstall li = null;
                try { li = LhmUpdate.Find(string.IsNullOrEmpty(remembered) ? null : remembered); } catch { }
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        lhmLooking = false;
                        if (hub.SourceConnected) lhmSeen = true;     // data comes: look again only once it stops
                        string offer = null;
                        if (li != null && li.Pid != 0)
                        {
                            lhmSeen = true;
                            if (!string.Equals(li.Exe, hub.Cfg.lhmExe, StringComparison.OrdinalIgnoreCase)) { hub.Cfg.lhmExe = li.Exe; if (LayoutChanged != null) LayoutChanged(this, EventArgs.Empty); }
                        }
                        else if (li != null && !hub.SourceConnected) offer = li.Exe;
                        if (offer != lhmOffer) { lhmOffer = offer; Invalidate(); }
                    }));
                }
                catch { lhmLooking = false; }
            });
        }

        // ---- live tiles ----

        /// <summary>Whether tiles may turn now: switched on, Windows animates, the window shows, nobody drags or hovers.</summary>
        bool LiveAllowed()
        {
            if (snapshot || !hub.Cfg.liveTiles || dragging || dragGroup != null || open != null || !Visible) return false;
            try { if (!SystemInformation.UIEffectsEnabled) return false; } catch { }
            var f = FindForm();
            return f == null || (f.Visible && f.WindowState != FormWindowState.Minimized);
        }

        /// <summary>A tile whose other side can show now: small, something more to show, not running hot, not under the mouse.</summary>
        bool CanTurn(Tile t)
        {
            if (t == hover || t.S.Collapsed || t.S.T < 1) return false;
            var s = t.Back(hub);
            if (s == null || float.IsNaN(s.Value)) return false;
            if (s.Type == SensorType.Temperature && s.Value >= 85) return false;      // a hot reading stays in view
            if (s.Type == SensorType.Load && (t.Key == "gauge:CpuLoad" || t.Key == "gauge:GpuLoad") && s.Value >= 95) return false;
            var vis = new RectangleF(0, scroll, VW, VH);
            return t.R.IntersectsWith(vis);
        }

        /// <summary>Every few seconds: the turned tile turns back, or the next one in line turns to its other side.</summary>
        void LiveStep()
        {
            if (live != null)
            {
                if (liveTarget == 1) { liveTarget = 0; StartAnim(); }     // back to its front, then the next one's turn
                return;
            }
            if (!LiveAllowed() || tiles.Count == 0) return;
            for (int i = 0; i < tiles.Count; i++)
            {
                var t = tiles[(liveNext + i) % tiles.Count];
                if (!CanTurn(t)) continue;
                liveNext = (tiles.IndexOf(t) + 1) % tiles.Count;
                live = t; liveTarget = 1; StartAnim();
                return;
            }
        }

        /// <summary>Stops a turn at once (hover, drag, a setting): the tile shows its front again.</summary>
        void LiveReset() { if (live != null) { live.Flip = 0; live = null; liveTarget = 0; Invalidate(); } }

        /// <summary>A live tile's other side: its name and reading on top, the last minutes as a line below, with the lowest and average.</summary>
        void PaintBack(Graphics g, Tile t, RectangleF r)
        {
            var s = t.Back(hub);
            if (s == null) return;
            Color c = t is GaugeTile ? RoleColorOf(t, s) : Theme.Accent;
            TileTitle(g, r, t.Title, null);
            float x = r.X + Theme.F(14), w = r.Width - Theme.F(28);
            string num, unit; Units.Split(s.Type, s.Value, out num, out unit);
            float nw = Draw.Text(g, num, Theme.Bold(22), Theme.Text, x, r.Y + Theme.F(34), 0);
            Draw.Text(g, unit, Theme.Font(12), Theme.Text2, x + nw + Theme.F(3), r.Y + Theme.F(45), 0);
            float lo, avg, hi; Stats(hub, s, RangeSeconds, out lo, out avg, out hi);
            float sy = r.Y + Theme.F(70), sb = r.Bottom - Theme.F(24);
            if (sb - sy > Theme.F(14)) Draw.Spark(g, new RectangleF(x, sy, w, sb - sy), hub, s, RangeSeconds, c);
            if (!float.IsNaN(avg))
                Draw.TextFit(g, "low " + Units.Format(s.Type, lo) + "  ·  avg " + Units.Format(s.Type, avg), Theme.Font(11), Theme.Text3, x, r.Bottom - Theme.F(20), w, 0);     // the front already shows the top
        }

        static Color RoleColorOf(Tile t, Sensor s)
        {
            Func<float, Color> col; float f = GaugeTile.FracOf(t, s, out col);
            return col(Math.Max(0, Math.Min(1, float.IsNaN(f) ? 0 : f)));
        }

        /// <summary>For the pictures: turn a tile part way (0 front, 1 the other side).</summary>
        public void FlipForTest(string key, float flip) { foreach (var t in tiles) t.Flip = t.Key == key ? flip : 0; live = null; Invalidate(); }
        public bool CanTurnForTest(string key) { var t = tiles.Find(x => x.Key == key); return t != null && CanTurn(t); }

        /// <summary>For the tests and pictures: the banner as when Libre Hardware Monitor isn't running.</summary>
        public void OfferLhmForTest(string exe) { lhmOffer = exe; Invalidate(); }
        public bool OffersLhmForTest { get { return lhmOffer != null && !lhmButton.IsEmpty; } }

        void PaintBanner(Graphics g)
        {
            var R = banner;
            Draw.Card(g, R, Theme.Panel);
            Draw.Dot(g, R.X + Theme.F(22), R.Y + R.Height / 2, Theme.F(5), Theme.Warn);
            string head, sub;
            if (hub.IsRemote)
            {
                head = "Can't read " + hub.Remote.Host + " right now.";
                sub = hub.SourceError ?? "Trying again every few seconds.";
            }
            else if (lhmOffer != null)
            {
                head = "Libre Hardware Monitor isn't running.";
                sub = "Temperatures, fans and power are missing.";
            }
            else
            {
                head = "Libre Hardware Monitor isn't sending data, so temperatures, fans and power are missing.";
                sub = "Start it and turn on Options › Remote Web Server › Run.";
            }
            float textW = R.Width - Theme.F(60);
            lhmButton = RectangleF.Empty;
            if (lhmOffer != null && !hub.IsRemote)
            {
                var bf = Theme.Bold(12.5f); string bt = "Open";
                float bw = Draw.Measure(g, bt, bf).Width + Theme.F(36), bh = Theme.F(32);
                lhmButton = new RectangleF(R.Right - Theme.F(16) - bw, R.Y + (R.Height - bh) / 2, bw, bh);
                Draw.FillRound(g, lhmButton, Theme.F(5), Theme.Accent);
                Draw.Text(g, bt, bf, Theme.OnAccent, lhmButton.X + bw / 2, lhmButton.Y + (bh - Draw.Measure(g, bt, bf).Height) / 2, 1);
                textW = lhmButton.X - R.X - Theme.F(50);
            }
            Draw.TextFit(g, head, Theme.Bold(13.5f), Theme.Text, R.X + Theme.F(38), R.Y + Theme.F(13), textW, 0);
            Draw.TextFit(g, sub, Theme.Font(12.5f), Theme.Text2, R.X + Theme.F(38), R.Y + Theme.F(36), textW, 0);
        }

        // ---- shared helpers ----

        /// <summary>The usual title of a tile kind, for its icon when a copy shows another name.</summary>
        static string BaseTitle(string baseKey)
        {
            switch (baseKey)
            {
                case "chart:disk": case "card:drives": return "Disks";
                case "card:health": return "Drive health";
                case "chart:net": case "card:nics": return "Network";
                case "card:top": return "Top processes";
                case "card:users": return "Users";
                default: return null;
            }
        }

        /// <summary>A tile's Fluent icon and its category color, by its title.</summary>
        static bool TitleIcon(string title, out string icon, out Color c)
        {
            icon = null; c = Theme.Sys;
            switch (title)
            {
                case "Processor": case "Processor threads": case "Core clocks": icon = "cpu"; c = Theme.Cpu; break;
                case "Clock speeds": icon = "speed"; c = Theme.Cpu; break;
                case "Graphics": case "FPS": icon = "gpu"; c = Theme.Gpu; break;
                case "Memory": case "Memory details": icon = "memory"; c = Theme.Mem; break;
                case "Disks": case "Drives": icon = "disk"; c = Theme.DiskRead; break;
                case "Top processes": icon = "tiles"; c = Theme.Cpu; break;
                case "Drive health": icon = "health"; c = Theme.DiskRead; break;
                case "Network": case "Network adapters": icon = "network"; c = Theme.NetDown; break;
                case "Latency": icon = "globe"; c = Theme.NetDown; break;
                case "Power": icon = "flash"; c = Theme.Power; break;
                case "Battery": icon = "battery"; c = Theme.Power; break;
                case "Sound": icon = "speaker"; c = Theme.Sound; break;
                case "Users": icon = "people"; c = Theme.Users; break;
                case "System": icon = "desktop"; c = Theme.Sys; break;
            }
            return icon != null;
        }

        /// <summary>The tile's title, after its icon where there's room; gives where the title ends.</summary>
        static float TileTitle(Graphics g, RectangleF r, string title, string right, string iconKey = null)
        {
            string icon; Color ic;
            float x = r.X + Theme.F(14);
            if (iconKey == null && cur != null && !TitleIcon(title, out icon, out ic)) iconKey = BaseTitle(cur.Base);
            if (TitleIcon(iconKey ?? title, out icon, out ic) && r.Width >= Theme.F(150))
            {
                Icons.Draw(g, icon, new RectangleF(x, r.Y + Theme.F(12), Theme.F(16), Theme.F(16)), ic);
                x += Theme.F(23);
            }
            var f = Theme.Bold(13.5f);
            string own = cur != null && curCfg != null ? curCfg.Opt(cur.Key, "name") : null;
            if (own != null) title = own;
            float max = r.Right - Theme.F(14) - x - (right == null ? 0 : Draw.Measure(g, right, Theme.Font(12)).Width + Theme.F(8));
            Draw.TextFit(g, title, f, Theme.Text, x, r.Y + Theme.F(11), max, 0);
            if (!string.IsNullOrEmpty(right)) Draw.Text(g, right, Theme.Font(12), Theme.Text3, r.Right - Theme.F(14), r.Y + Theme.F(13), 2);
            return x + Math.Min(max, Draw.Measure(g, title, f).Width);
        }

        /// <summary>Lowest, average and highest over the chosen time range.</summary>
        static void Stats(Hub hub, Sensor s, double seconds, out float lo, out float avg, out float hi)
        {
            lo = hi = avg = float.NaN;
            if (s == null || hub.Count == 0) return;
            double now = hub.Times[hub.Head], sum = 0; int n = 0;
            for (int k = 0; k < hub.Count; k++)
            {
                int i = hub.Slot(k);
                if (now - hub.Times[i] > seconds) break;
                float v = s.Hist[i];
                if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                if (float.IsNaN(lo) || v < lo) lo = v;
                if (float.IsNaN(hi) || v > hi) hi = v;
                sum += v; n++;
            }
            if (n > 0) avg = (float)(sum / n);
        }

        /// <summary>A row of "label value" pairs; returns the height used.</summary>
        static float Pairs(Graphics g, float x, float y, float w, List<KeyValuePair<string, string>> items, int perRow)
        {
            if (items.Count == 0) return 0;
            float cw = w / perRow, rh = Theme.F(38);
            for (int i = 0; i < items.Count; i++)
            {
                float cx = x + (i % perRow) * cw, cy = y + (i / perRow) * rh;
                Draw.TextFit(g, items[i].Key, Theme.Font(11), Theme.Text3, cx, cy, cw - Theme.F(8), 0);
                Draw.TextFit(g, items[i].Value, Theme.Bold(13), Theme.Text, cx, cy + Theme.F(15), cw - Theme.F(8), 0);
            }
            return ((items.Count + perRow - 1) / perRow) * rh;
        }

        static void AddPick(List<KeyValuePair<string, string>> l, Hub hub, Role r, string label)
        {
            var s = hub.Pick(r);
            if (s != null && (s.Text != null || !float.IsNaN(s.Value))) l.Add(new KeyValuePair<string, string>(label, Units.Format(s)));
        }

        static double BytesOf(Sensor s)
        {
            if (s == null || float.IsNaN(s.Value)) return double.NaN;
            if (s.Type == SensorType.Data) return s.Value * 1073741824.0;
            if (s.Type == SensorType.SmallData) return s.Value * 1048576.0;
            return s.Value;
        }

        /// <summary>The category color of a reading the dashboard picked for a role: CPU white, GPU lime, memory lavender and so on.</summary>
        static Color RoleColor(Role role, Sensor s)
        {
            string n = role.ToString();
            if (n.StartsWith("Cpu") || n == "Threads" || n == "Processes" || n == "Handles" || n == "BusClock") return Theme.Cpu;
            if (n.StartsWith("Gpu")) return Theme.Gpu;
            if (n.StartsWith("Mem") || n.StartsWith("Commit") || n == "Cached" || n == "Kernel") return Theme.Mem;
            if (n.StartsWith("Disk")) return Theme.DiskRead;
            if (n.StartsWith("Net") || n.StartsWith("Ping")) return Theme.NetDown;
            if (n.StartsWith("Battery") || n.StartsWith("Power")) return Theme.Power;
            return s != null ? Draw.KindColor(s.Kind) : Theme.Sys;
        }

        static Color ColorFor(Sensor s)
        {
            if (s == null) return Theme.Accent;
            if (s.Type == SensorType.Temperature) return Theme.Heat(float.IsNaN(s.Value) ? 45 : s.Value);
            return Draw.KindColor(s.Kind);
        }

        // ---- gauge tiles ----

        sealed class GaugeTile : Tile
        {
            readonly Role role;
            public GaugeTile(Role r)
            {
                role = r;
                switch (r)
                {
                    case Role.CpuLoad: Title = "CPU"; break;
                    case Role.CpuTemp: Title = "CPU temperature"; break;
                    case Role.CpuClock: Title = "CPU clock"; break;
                    case Role.CpuPower: Title = "CPU power"; break;
                    case Role.GpuLoad: Title = "GPU"; break;
                    case Role.GpuTemp: Title = "GPU temperature"; break;
                    case Role.GpuPower: Title = "GPU power"; break;
                    case Role.GpuMemLoad: Title = "GPU memory"; break;
                    case Role.MemLoad: Title = "Memory"; break;
                    case Role.DiskActive: Title = "Disk activity"; break;
                    case Role.Battery: Title = "Battery"; break;
                    default: Title = r.ToString(); break;
                }
            }

            public override bool Available(Hub h)
            {
                var s = h.Pick(role);
                return s != null && (!float.IsNaN(s.Value) || !float.IsNaN(s.Max));
            }

            public override Sensor Target(Hub h) { return h.Pick(role); }
            public override Sensor Main(Hub h) { return h.Pick(role); }
            public override Sensor Back(Hub h) { return Size == 's' ? h.Pick(role) : null; }     // bigger ones already show their history

            public static float FracOf(Tile t, Sensor s, out Func<float, Color> col) { var gt = t as GaugeTile; return Frac(s, gt != null ? gt.role : Role.CpuLoad, out col); }

            public static float Frac(Sensor s, Role role, out Func<float, Color> col)
            {
                float v = s != null ? s.Value : float.NaN;
                switch (s != null ? s.Type : SensorType.Load)
                {
                    case SensorType.Temperature:
                        col = f => Theme.Heat(20f + f * 80f);
                        return (v - 20f) / 80f;
                    case SensorType.Power:
                        {
                            float scale = Math.Max(role == Role.GpuPower ? 150 : 45, s != null && !float.IsNaN(s.Max) ? s.Max * 1.15f : 0);
                            scale = (float)(Math.Ceiling(scale / 25) * 25);
                            Color pc = RoleColor(role, s); col = f => pc;
                            return v / scale;
                        }
                    case SensorType.Clock:
                        {
                            float scale = (float)(Math.Ceiling(Math.Max(1000, (s != null && !float.IsNaN(s.Max) ? s.Max : 0) * 1.05f) / 500) * 500);
                            Color cc = RoleColor(role, s); col = f => cc;
                            return v / scale;
                        }
                    default:
                        if (role == Role.Battery) { col = f => f < 0.2f ? Theme.TempHot : Theme.Power; return v / 100f; }
                        Color lc = RoleColor(role, s); col = f => lc;
                        return v / 100f;
                }
            }

            /// <summary>The line under the gauge: context that no other tile shows. Tiles with room show lowest / average /
            /// highest, so they leave out "max".</summary>
            public string SubText(Dashboard d, bool detailed) { var s = d.hub.Pick(role); return s == null ? "" : Sub(d, d.hub, s, detailed); }

            string Sub(Dashboard d, Hub hub, Sensor s, bool detailed)
            {
                string max = detailed || float.IsNaN(s.Max) ? "" : "max " + Units.Format(s.Type, s.Max);
                switch (role)
                {
                    case Role.CpuLoad: { var c = hub.Pick(Role.CpuClock); return c != null && !float.IsNaN(c.Value) && !d.Shown(c, this, Role.CpuClock) ? Units.Format(c) : max; }
                    case Role.GpuLoad: { var c = hub.Pick(Role.GpuClock); return c != null && !float.IsNaN(c.Value) && !d.Shown(c, this, Role.GpuClock) ? Units.Format(c) : max; }
                    case Role.MemLoad:
                        {
                            if (d.Has("card:memory")) return "";
                            double u = BytesOf(hub.Pick(Role.MemUsed)), t = BytesOf(hub.Pick(Role.MemTotal));
                            if (!double.IsNaN(u) && !double.IsNaN(t)) return (u / 1073741824).ToString("0.0", Units.US) + " of " + (t / 1073741824).ToString("0", Units.US) + " GB";
                            return "";
                        }
                    case Role.Battery: { var p = hub.Pick(Role.PowerState); return p != null && p.Text != null && !d.Has("card:battery") ? p.Text : ""; }
                    default: return max;
                }
            }

            Role[] Related()
            {
                switch (role)
                {
                    case Role.CpuLoad: return new[] { Role.CpuClock, Role.CpuTemp, Role.CpuPower, Role.Processes };
                    case Role.CpuTemp: return new[] { Role.CpuLoad, Role.CpuPower, Role.CpuClock };
                    case Role.CpuClock: return new[] { Role.CpuCoresAvgClock, Role.BusClock, Role.CpuLoad };
                    case Role.CpuPower: return new[] { Role.CpuLoad, Role.CpuTemp, Role.CpuClock };
                    case Role.GpuLoad: return new[] { Role.GpuClock, Role.GpuTemp, Role.GpuPower, Role.GpuMemLoad };
                    case Role.GpuTemp: return new[] { Role.GpuLoad, Role.GpuPower, Role.GpuClock };
                    case Role.GpuPower: return new[] { Role.GpuLoad, Role.GpuTemp, Role.GpuClock };
                    case Role.GpuMemLoad: return new[] { Role.GpuMemClock, Role.GpuLoad };
                    case Role.MemLoad: return new[] { Role.MemUsed, Role.Commit, Role.Cached, Role.Kernel };
                    case Role.DiskActive: return new[] { Role.DiskRead, Role.DiskWrite };
                    case Role.Battery: return new[] { Role.BatteryTime, Role.BatteryRate, Role.BatteryWear, Role.BatteryVoltage };
                    default: return new Role[0];
                }
            }

            /// <summary>Readings of the same hardware worth seeing on a big tile (hot spot, core max …), when it has them.</summary>
            void Extra(Dashboard d, Hub hub, Sensor s, List<KeyValuePair<string, string>> into)
            {
                string[] names;
                switch (role)
                {
                    case Role.CpuTemp: case Role.CpuLoad: case Role.CpuPower:
                        names = new[] { "Core Max", "Core Average", "CPU Package", "Core (Tctl/Tdie)", "CPU Cores", "CPU Total", "CPU Core Max" }; break;
                    case Role.GpuTemp: case Role.GpuLoad: case Role.GpuPower: case Role.GpuMemLoad:
                        names = new[] { "GPU Hot Spot", "GPU Memory Junction", "GPU Core", "GPU Memory Controller", "GPU Video Engine", "D3D Video Decode", "GPU Package" }; break;
                    case Role.MemLoad:
                        names = new[] { "Virtual Memory", "Memory Available", "Virtual Memory Used" }; break;
                    default: return;
                }
                var seen = new HashSet<string>();
                foreach (var kv in into) seen.Add(kv.Value + kv.Key);
                foreach (var n in names)
                    foreach (var o in hub.Sensors)
                    {
                        if (o == s || o.Source != "lhm" || float.IsNaN(o.Value) || !string.Equals(o.Name, n, StringComparison.OrdinalIgnoreCase)) continue;
                        if (d.MainElsewhere(o, this) || d.OnChart(o)) break;
                        // the same measurement under another name: total processor or graphics load
                        if (o.Type == SensorType.Load && o.Name == "CPU Total" && (role == Role.CpuLoad || d.Has("gauge:CpuLoad"))) break;
                        if (o.Type == SensorType.Load && o.Name == "GPU Core" && (role == Role.GpuLoad || d.Has("gauge:GpuLoad"))) break;
                        if (s.Source == "lhm" && o.HardwareId != s.HardwareId) continue;
                        if (s.Source != "lhm" && o.Kind != s.Kind) continue;
                        string label = o.Name + (o.Type == SensorType.Temperature && o.Name.IndexOf("Temp", StringComparison.OrdinalIgnoreCase) < 0 && o.Name.IndexOf("Hot", StringComparison.OrdinalIgnoreCase) < 0 && o.Name.IndexOf("Junction", StringComparison.OrdinalIgnoreCase) < 0 ? " temp" : o.Type == SensorType.Load ? " load" : o.Type == SensorType.Power ? " power" : "");
                        string value = Units.Format(o);
                        if (seen.Add(value + label)) { into.Add(new KeyValuePair<string, string>(label, value)); hub.Use(o); }
                        break;
                    }
            }

            /// <summary>Load per thread, clock per core or temperature per core, for the processor's gauges.</summary>
            bool PerCore(Hub hub, out List<Sensor> list, out string label, out SensorType type)
            {
                list = null; label = null; type = SensorType.Load;
                switch (role)
                {
                    case Role.CpuLoad: list = hub.Cores; label = "Per thread"; type = SensorType.Load; break;
                    case Role.CpuClock: list = hub.CoreClocks; label = "Per core"; type = SensorType.Clock; break;
                    case Role.CpuTemp:
                        list = new List<Sensor>();
                        foreach (var o in hub.Sensors)
                            if (o.Kind == HardwareKind.Cpu && o.Type == SensorType.Temperature && o.Source == "lhm" &&
                                (o.Name.StartsWith("Core #") || o.Name.StartsWith("CPU Core #") || o.Name.StartsWith("P-Core #") || o.Name.StartsWith("E-Core #") || o.Name.StartsWith("CCD")) &&
                                o.Name.IndexOf("Distance", StringComparison.OrdinalIgnoreCase) < 0) list.Add(o);
                        label = "Per core"; type = SensorType.Temperature; break;
                    default: return false;
                }
                if (list != null && list.Count > 1) { foreach (var o in list) hub.Use(o); return true; }
                return false;
            }

            public static void Strip(Graphics g, RectangleF r, List<Sensor> list, SensorType type)
            {
                float top = 100;
                if (type == SensorType.Clock) { top = 1000; foreach (var c in list) if (!float.IsNaN(c.Max)) top = Math.Max(top, c.Max * 1.1f); }
                float bw = r.Width / list.Count, inner = Math.Max(Theme.F(2), bw * 0.72f);
                for (int i = 0; i < list.Count; i++)
                {
                    float v = list[i].Value;
                    float f = float.IsNaN(v) ? 0 : type == SensorType.Temperature ? (v - 20) / 80 : v / top;
                    f = Math.Max(0, Math.Min(1, f));
                    var slot = new RectangleF(r.X + i * bw + (bw - inner) / 2, r.Y, inner, r.Height);
                    Draw.FillRound(g, slot, Math.Min(inner / 2, Theme.F(2)), Theme.Panel2);
                    float h = Math.Max(f > 0 ? Theme.F(2) : 0, slot.Height * f);
                    Color c = type == SensorType.Temperature ? Theme.Heat(float.IsNaN(v) ? 40 : v) : Draw.KindColor(list[i].Kind);
                    if (h > 0) Draw.FillRound(g, new RectangleF(slot.X, slot.Bottom - h, slot.Width, h), Math.Min(inner / 2, Theme.F(2)), c);
                }
            }

            static string Label(Role r)
            {
                switch (r)
                {
                    case Role.CpuClock: return "Clock"; case Role.CpuTemp: case Role.GpuTemp: return "Temperature";
                    case Role.CpuPower: case Role.GpuPower: return "Power"; case Role.Processes: return "Processes";
                    case Role.CpuLoad: case Role.GpuLoad: return "Load"; case Role.CpuCoresAvgClock: return "Cores average";
                    case Role.BusClock: return "Bus"; case Role.GpuClock: return "Core clock"; case Role.GpuMemLoad: return "Memory";
                    case Role.GpuMemClock: return "Memory clock"; case Role.MemUsed: return "In use"; case Role.Commit: return "Committed";
                    case Role.Cached: return "Cached"; case Role.Kernel: return "Kernel"; case Role.DiskRead: return "Read"; case Role.DiskWrite: return "Write";
                    case Role.BatteryTime: return "Time left"; case Role.BatteryRate: return "Charge rate"; case Role.BatteryWear: return "Wear";
                    case Role.BatteryVoltage: return "Voltage";
                    default: return r.ToString();
                }
            }

            public override void Paint(Graphics g, Dashboard d, RectangleF r, bool opened)
            {
                var hub = d.hub;
                var s = hub.Pick(role);
                Func<float, Color> col;
                float frac = Frac(s, role, out col);
                float v = s != null ? s.Value : float.NaN;
                string num, unit;
                Units.Split(s != null ? s.Type : SensorType.Load, v, out num, out unit);
                bool wide = r.Width > r.Height * 1.35f;
                // a big square tile has room for more: gauge on top, details under it
                bool tall = r.Height > r.Width * 1.35f || (!wide && r.Width >= Theme.F(280) && r.Height >= Theme.F(280));
                if (!wide && !tall && !opened)
                {
                    Draw.Gauge(g, new RectangleF(r.X + Theme.F(8), r.Y + Theme.F(10), r.Width - Theme.F(16), r.Height - Theme.F(14)), float.IsNaN(v) ? float.NaN : frac, col, num, unit, Title, s != null ? Sub(d, hub, s, false) : "");
                    return;
                }
                // gauge on the left (or top), details beside it
                RectangleF gr, rest;
                if (tall) { float gh = Math.Min(r.Width * 0.8f, r.Height * 0.38f); gr = new RectangleF(r.X, r.Y + Theme.F(6), r.Width, gh); rest = new RectangleF(r.X, gr.Bottom, r.Width, r.Bottom - gr.Bottom); }
                else { float gw = Math.Min(r.Height * 0.78f, r.Width * 0.4f); gr = new RectangleF(r.X + Theme.F(4), r.Y + Theme.F(8), gw, r.Height - Theme.F(12)); rest = new RectangleF(gr.Right, r.Y, r.Right - gr.Right, r.Height); }
                Draw.Gauge(g, new RectangleF(gr.X + Theme.F(6), gr.Y + Theme.F(4), gr.Width - Theme.F(12), gr.Height - Theme.F(8)), float.IsNaN(v) ? float.NaN : frac, col, num, unit, Title, s != null ? Sub(d, hub, s, true) : "");
                float x = rest.X + Theme.F(12), w = rest.Width - Theme.F(26), y = rest.Y + Theme.F(14);
                float lo, avg, hi;
                Stats(hub, s, d.RangeSeconds, out lo, out avg, out hi);
                var items = new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>("Lowest", Units.Format(s.Type, lo)),
                    new KeyValuePair<string, string>("Average", Units.Format(s.Type, avg)),
                    new KeyValuePair<string, string>("Highest", Units.Format(s.Type, hi))
                };
                y += Pairs(g, x, y, w, items, 3) + Theme.F(2);
                var rel = new List<KeyValuePair<string, string>>();
                foreach (var rr in Related()) { var p = hub.Pick(rr); if (p != null && p != s && !d.Shown(p, this, rr)) AddPick(rel, hub, rr, Label(rr)); }
                bool roomy = r.Height >= Theme.F(280);
                if (roomy) Extra(d, hub, s, rel);
                List<Sensor> cores = null; string coresLabel = null; SensorType coresType = SensorType.Load;
                bool strip = roomy && !(role == Role.CpuLoad && d.Has("card:threads")) && !(role == Role.CpuClock && d.Has("card:coreclocks")) &&
                             PerCore(hub, out cores, out coresLabel, out coresType);
                float stripH = strip ? Theme.F(54) : 0;
                int perRow = w > Theme.F(300) ? 3 : 2;
                float relH = Math.Min(rest.Bottom - y - Theme.F(roomy ? 40 : 60) - stripH, Theme.F(38) * ((rel.Count + perRow - 1) / perRow));
                if (relH >= Theme.F(38))
                {
                    int fit = (int)(relH / Theme.F(38)) * perRow;
                    if (rel.Count > fit) rel.RemoveRange(fit, rel.Count - fit);
                    y += Pairs(g, x, y, w, rel, perRow) + Theme.F(2);
                }
                // per core / per thread, for the processor's gauges when there's room
                if (strip && rest.Bottom - y >= stripH)
                {
                    Draw.Text(g, coresLabel, Theme.Font(11), Theme.Text3, x, y, 0);
                    Strip(g, new RectangleF(x, y + Theme.F(16), w, Theme.F(30)), cores, coresType);
                    y += Theme.F(54);
                }
                float ch = rest.Bottom - y - Theme.F(10);
                if (ch > Theme.F(40))
                {
                    if ((opened || roomy) && ch > Theme.F(90))
                        Draw.Chart(g, new RectangleF(x - Theme.F(4), y, w + Theme.F(8), ch), hub, new List<Series> { new Series(s, col(Math.Max(0, Math.Min(1, frac))), 0, Title) { Fill = hub.Cfg.chartFill } }, d.RangeSeconds, d.chartState, false);
                    else
                        Draw.Spark(g, new RectangleF(x, y + Theme.F(4), w, ch - Theme.F(4)), hub, s, d.RangeSeconds, col(Math.Max(0, Math.Min(1, frac))));
                }
            }
        }

        // ---- chart tiles ----

        sealed class ChartTile : Tile
        {
            readonly Func<Hub, List<Series>> series;
            ChartTile(string title, Func<Hub, List<Series>> f) { Title = title; series = f; }
            Func<Hub, bool> always;     // shown before its readings come (latency starts only when its tile is on)

            static void Add(List<Series> l, Sensor s, Color c, int axis, string label) { if (s != null) l.Add(new Series(s, c, axis, label)); }

            public static ChartTile Make(string id)
            {
                switch (id)
                {
                    case "cpu": return new ChartTile("Processor", h => { var l = new List<Series>(); Add(l, h.Pick(Role.CpuLoad), Theme.Cpu, 0, "Load"); Add(l, h.Pick(Role.CpuTemp), Theme.CpuTemp, 1, "Temperature"); return l; });
                    case "gpu": return new ChartTile("Graphics", h =>
                    {
                        var l = new List<Series>(); Add(l, h.Pick(Role.GpuLoad), Theme.Gpu, 0, "Load");
                        if (h.Pick(Role.GpuTemp) != null) Add(l, h.Pick(Role.GpuTemp), Theme.GpuTemp, 1, "Temperature");
                        else Add(l, h.Pick(Role.GpuPower), Theme.GpuSecond, 1, "Power");      // integrated graphics have no temperature
                        return l;
                    });
                    case "net": return new ChartTile("Network", h => { var l = new List<Series>(); Add(l, h.Pick(Role.NetDown), Theme.NetDown, 0, "Download"); Add(l, h.Pick(Role.NetUp), Theme.NetUp, 0, "Upload"); return l; });
                    case "disk": return new ChartTile("Disks", h => { var l = new List<Series>(); Add(l, h.Pick(Role.DiskRead), Theme.DiskRead, 0, "Read"); Add(l, h.Pick(Role.DiskWrite), Theme.DiskWrite, 0, "Write"); return l; });
                    case "mem": return new ChartTile("Memory", h => { var l = new List<Series>(); Add(l, h.Pick(Role.MemLoad), Theme.Mem, 0, "Memory"); Add(l, h.Pick(Role.GpuMemLoad), Theme.Gpu, 0, "GPU memory"); return l; });
                    case "power": return new ChartTile("Power", h => { var l = new List<Series>(); Add(l, h.Pick(Role.CpuPower), Theme.Cpu, 0, "CPU"); Add(l, h.Pick(Role.GpuPower), Theme.Gpu, 0, "GPU"); Add(l, h.Pick(Role.BatteryRate), Theme.Power, 0, "Battery"); return l; });
                    case "ping": return new ChartTile("Latency", h => { var l = new List<Series>(); Add(l, h.Pick(Role.PingRouter), Theme.NetDown, 0, "Router"); Add(l, h.Pick(Role.PingInternet), Theme.NetUp, 0, "Internet"); return l; }) { always = h => !h.IsRemote };
                    case "clocks": return new ChartTile("Clock speeds", h =>
                    {
                        var l = new List<Series>(); Add(l, h.Pick(Role.CpuClock) ?? h.Pick(Role.CpuCoresAvgClock), Theme.Cpu, 0, "CPU");
                        Add(l, h.Pick(Role.GpuClock), Theme.Gpu, 0, "GPU"); return l;
                    });
                }
                return null;
            }

            public override bool Available(Hub h) { var l = series(h); return l.Count > 0 || (always != null && always(h)); }
            public override Sensor Target(Hub h) { var l = series(h); return l.Count > 0 ? l[0].S : null; }
            public override List<Series> Lines(Hub h) { return series(h); }

            /// <summary>The disks or adapters a Disks or Network chart can show one by one, as (id, name).</summary>
            public static List<Sensor> Each(Hub hub, string baseKey) { return baseKey == "chart:disk" ? hub.DiskEach : baseKey == "chart:net" ? hub.NetEach : null; }
            public static string Short(Sensor s) { return s.HardwareName.Replace("Windows · ", ""); }

            /// <summary>The lines this copy shows, after its own settings: some disks or adapters only, some lines left out.</summary>
            public List<Series> Shown(Hub hub, out string only)
            {
                only = null;
                var list = series(hub);
                var c = curCfg; string key = cur != null ? cur.Key : Key;
                if (c == null) return list;
                var each = Each(hub, Base);
                if (each != null && each.Exists(x => c.IsHidden(key, "inst:" + x.HardwareId)))
                {
                    bool disk = Base == "chart:disk";
                    var vis = each.FindAll(x => !c.IsHidden(key, "inst:" + x.HardwareId));
                    if (vis.Count == 1)
                    {
                        only = Short(vis[0]);
                        int o = only.IndexOf('('), e = only.LastIndexOf(')');
                        if (disk && o > 0 && e > o) only = "Disk " + only.Substring(o + 1, e - o - 1);    // "Disk C:", room for the legend
                    }
                    list = new List<Series>();
                    foreach (var x in vis)
                    {
                        string nm = vis.Count == 1 ? "" : Short(x) + " ";
                        var other = hub.Get(x.Id.Substring(0, x.Id.LastIndexOf('/')) + (disk ? "/write" : "/up"));
                        Add(list, x, disk ? Theme.DiskRead : Theme.NetDown, 0, nm + (disk ? "Read" : "Download"));
                        Add(list, other, disk ? Theme.DiskWrite : Theme.NetUp, 0, nm + (disk ? "Write" : "Upload"));
                    }
                }
                return list.FindAll(se => !c.IsHidden(key, "line:" + Plain(se.Label)));
            }
            static string Plain(string label) { int i = label.LastIndexOf(' '); return i > 0 && (label.EndsWith(" Read") || label.EndsWith(" Write") || label.EndsWith(" Download") || label.EndsWith(" Upload")) ? label.Substring(i + 1) : label; }
            /// <summary>The line names its settings can leave out.</summary>
            public List<string> LineNames(Hub hub) { var l = new List<string>(); foreach (var se in series(hub)) l.Add(se.Label); return l; }

            public override void Paint(Graphics g, Dashboard d, RectangleF r, bool opened)
            {
                var hub = d.hub;
                string only;
                var list = Shown(hub, out only);
                string keepTitle = Title;
                if (only != null && hub.Cfg.Opt(Key, "name") == null) Title = only;     // one drive or adapter: its name
                try { PaintLines(g, d, r, opened, list); } finally { Title = keepTitle; }
            }

            void PaintLines(Graphics g, Dashboard d, RectangleF r, bool opened, List<Series> list)
            {
                var hub = d.hub;
                if (list.Count == 0) { TileTitle(g, r, Title, null); return; }
                foreach (var se in list) se.Fill = hub.Cfg.chartFill;
                bool small = r.Width < Theme.F(230);
                if (small)
                {
                    // title, the main value, a sparkline
                    TileTitle(g, r, Title, null);
                    var s = list[0].S;
                    string num, unit; Units.Split(s.Type, s.Value, out num, out unit);
                    float w = Draw.Text(g, num, Theme.Bold(24), Theme.Text, r.X + Theme.F(14), r.Y + Theme.F(34), 0);
                    Draw.Text(g, unit, Theme.Font(12), Theme.Text2, r.X + Theme.F(17) + w, r.Y + Theme.F(47), 0);
                    if (list.Count > 1 && !d.MainElsewhere(list[1].S, this)) Draw.TextFit(g, list[1].Label + " " + Units.Format(list[1].S), Theme.Font(11.5f), Theme.Text3, r.X + Theme.F(14), r.Y + Theme.F(70), r.Width - Theme.F(28), 0);
                    Draw.Spark(g, new RectangleF(r.X + Theme.F(10), r.Y + Theme.F(92), r.Width - Theme.F(20), r.Bottom - r.Y - Theme.F(102)), hub, s, d.RangeSeconds, list[0].Color);
                    return;
                }
                // legend after the title
                float lx = TileTitle(g, r, Title, null) + Theme.F(16);
                var lf = Theme.Font(12); var vf = Theme.Bold(12);
                foreach (var se in list)
                {
                    bool value = !d.MainElsewhere(se.S, this);      // a gauge already shows it: the line's name is enough
                    float need = Draw.Measure(g, se.Label + (value ? "  " + Units.Format(se.S) : ""), vf).Width + Theme.F(30);
                    if (lx + need > r.Right - Theme.F(10)) break;
                    Draw.Dot(g, lx + Theme.F(4), r.Y + Theme.F(20), Theme.F(3.5f), se.Color);
                    lx += Theme.F(12);
                    lx += Draw.Text(g, se.Label, lf, Theme.Text2, lx, r.Y + Theme.F(12), 0) + Theme.F(value ? 5 : 16);
                    if (value) lx += Draw.Text(g, Units.Format(se.S), vf, Theme.Text, lx, r.Y + Theme.F(12), 0) + Theme.F(16);
                }
                float bottom = r.Bottom - Theme.F(8);
                if (opened || r.Height >= Theme.F(280))
                {
                    // lowest / average / highest of each line
                    var items = new List<KeyValuePair<string, string>>();
                    foreach (var se in list)
                    {
                        float lo, avg, hi; Stats(hub, se.S, d.RangeSeconds, out lo, out avg, out hi);
                        string sl = se.Label == "Temperature" ? "Temp" : se.Label;
                        items.Add(new KeyValuePair<string, string>(sl + " avg", Units.Format(se.S.Type, avg)));
                        items.Add(new KeyValuePair<string, string>(sl + " max", Units.Format(se.S.Type, hi)));
                    }
                    int per = Math.Min(4, items.Count);
                    float h = Theme.F(38) * ((items.Count + per - 1) / per);
                    Pairs(g, r.X + Theme.F(16), r.Bottom - h - Theme.F(8), r.Width - Theme.F(32), items, per);
                    bottom = r.Bottom - h - Theme.F(14);
                }
                var cr = new RectangleF(r.X + Theme.F(10), r.Y + Theme.F(38), r.Width - Theme.F(20), bottom - r.Y - Theme.F(38));
                Draw.Chart(g, cr, hub, list, d.RangeSeconds, d.hover == this || d.open == this ? d.chartState : null, false);
            }
        }

        // ---- sensor tiles (pinned from Sensors) ----

        sealed class SensorTile : Tile
        {
            readonly string id;
            public SensorTile(string sensorId) { id = sensorId; Title = "Sensor"; }
            public override bool Available(Hub h) { var s = h.Get(id); if (s != null) Title = s.Name; return s != null; }
            public override Sensor Target(Hub h) { return h.Get(id); }
            public override Sensor Main(Hub h) { return h.Get(id); }

            public override void Paint(Graphics g, Dashboard d, RectangleF r, bool opened)
            {
                var hub = d.hub;
                var s = hub.Get(id);
                if (s == null) return;
                Color c = ColorFor(s);
                Draw.TextFit(g, s.Name, Theme.Bold(13), Theme.Text, r.X + Theme.F(14), r.Y + Theme.F(11), r.Width - Theme.F(28), 0);
                Draw.TextFit(g, s.HardwareName, Theme.Font(11), Theme.Text3, r.X + Theme.F(14), r.Y + Theme.F(29), r.Width - Theme.F(28), 0);
                string num, unit;
                if (s.Text != null) { num = s.Text; unit = ""; } else Units.Split(s.Type, s.Value, out num, out unit);
                var nf = Theme.Bold(r.Width < Theme.F(230) ? 24 : 28);
                float w = Draw.Text(g, num, nf, float.IsNaN(s.Value) && s.Text == null ? Theme.Text3 : Theme.Text, r.X + Theme.F(14), r.Y + Theme.F(50), 0);
                Draw.Text(g, unit, Theme.Font(12.5f), Theme.Text2, r.X + Theme.F(17) + w, r.Y + Theme.F(50) + Draw.Measure(g, num, nf).Height - Theme.F(20), 0);
                float y = r.Y + Theme.F(94);
                if (!s.Charted) return;      // a counter, total or time span: the value is all there is
                bool roomy = r.Width >= Theme.F(300) || opened;
                if (roomy && r.Height > Theme.F(170))
                {
                    float lo, avg, hi; Stats(hub, s, d.RangeSeconds, out lo, out avg, out hi);
                    var items = new List<KeyValuePair<string, string>>
                    {
                        new KeyValuePair<string, string>("Lowest", Units.Format(s.Type, lo)),
                        new KeyValuePair<string, string>("Average", Units.Format(s.Type, avg)),
                        new KeyValuePair<string, string>("Highest", Units.Format(s.Type, hi))
                    };
                    y += Pairs(g, r.X + Theme.F(14), y, r.Width - Theme.F(28), items, 3);
                }
                float ch = r.Bottom - y - Theme.F(10);
                if (ch < Theme.F(24))
                {
                    // small and short: the sparkline goes beside the number
                    Draw.Spark(g, new RectangleF(r.X + r.Width * 0.55f, r.Y + Theme.F(52), r.Width * 0.45f - Theme.F(14), r.Height - Theme.F(62)), hub, s, d.RangeSeconds, c);
                    return;
                }
                if (roomy && ch > Theme.F(90))
                    Draw.Chart(g, new RectangleF(r.X + Theme.F(8), y, r.Width - Theme.F(16), ch), hub, new List<Series> { new Series(s, c, 0, s.Name) { Fill = hub.Cfg.chartFill } }, d.RangeSeconds, d.chartState, false);
                else
                    Draw.Spark(g, new RectangleF(r.X + Theme.F(12), y, r.Width - Theme.F(24), ch), hub, s, d.RangeSeconds, c);
            }
        }

        // ---- cards ----

        sealed class CardTile : Tile
        {
            readonly string kind;
            CardTile(string k, string title) { kind = k; Title = title; }

            public static CardTile Make(string k)
            {
                switch (k)
                {
                    case "threads": return new CardTile(k, "Processor threads");
                    case "coreclocks": return new CardTile(k, "Core clocks");
                    case "fans": return new CardTile(k, "Fans");
                    case "drives": return new CardTile(k, "Drives");
                    case "health": return new CardTile(k, "Drive health");
                    case "nics": return new CardTile(k, "Network adapters");
                    case "memory": return new CardTile(k, "Memory details");
                    case "battery": return new CardTile(k, "Battery");
                    case "system": return new CardTile(k, "System");
                    case "users": return new CardTile(k, "Users");
                    case "top": return new CardTile(k, "Top processes");
                }
                return null;
            }

            public override bool Available(Hub h)
            {
                switch (kind)
                {
                    case "threads": return h.Cores.Count > 0;
                    case "coreclocks": return h.CoreClocks.Count > 0;
                    case "fans": return h.Fans.Count > 0;
                    case "drives": return h.Drives.Count > 0;
                    case "health": return h.StorageHw.Count > 0;
                    case "nics": return h.NicHw.Count > 0;
                    case "memory": return h.Pick(Role.MemUsed) != null || h.Pick(Role.MemLoad) != null;
                    case "battery": return h.Pick(Role.Battery) != null;
                    case "users": return !h.IsRemote || (h.Controls != null && h.Controls.HasSessions);    // read once the tile is there
                    case "top": return !h.IsRemote || h.RemoteProcs != null;
                    default: return true;
                }
            }

            public override Sensor Target(Hub h)
            {
                switch (kind)
                {
                    case "threads": return h.Pick(Role.CpuLoad);
                    case "coreclocks": return h.Pick(Role.CpuClock) ?? (h.CoreClocks.Count > 0 ? h.CoreClocks[0] : null);
                    case "fans": return h.Fans.Count > 0 ? h.Fans[0] : null;
                    case "battery": return h.Pick(Role.Battery);
                    case "memory": return h.Pick(Role.MemLoad);
                    default: return null;
                }
            }

            public override void Paint(Graphics g, Dashboard d, RectangleF r, bool opened)
            {
                if (r.Width < Theme.F(230)) { Small(g, d, r); return; }
                switch (kind)
                {
                    case "threads": Bars(g, d, r, "Processor threads", Vis(d.hub.Cores), SensorType.Load); break;
                    case "coreclocks": Bars(g, d, r, "Core clocks", Vis(d.hub.CoreClocks), SensorType.Clock); break;
                    case "fans": Fans(g, d, r); break;
                    case "drives": Drives(g, d, r); break;
                    case "health": Health(g, d, r); break;
                    case "nics": Nics(g, d, r); break;
                    case "memory": Memory(g, d, r); break;
                    case "battery": Battery(g, d, r); break;
                    case "users": Users(g, d, r); break;
                    case "top": Top(g, d, r); break;
                    default: SystemCard(g, d, r); break;
                }
            }

            /// <summary>The busiest processes, same names together, by CPU or memory (the card's own setting).</summary>
            public static List<KeyValuePair<string, double[]>> TopGroups(Hub hub, string key, bool byMem)
            {
                var g = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
                var procs = hub.Procs;
                if (procs != null)
                    foreach (var p in procs)
                    {
                        if (string.IsNullOrEmpty(p.Name) || p.Pid == 0 || p.Name == "Idle" || p.Name == "System Idle Process") continue;
                        double[] v; if (!g.TryGetValue(p.Name, out v)) g[p.Name] = v = new double[3];
                        if (!float.IsNaN(p.Cpu)) v[0] += p.Cpu; v[1] += p.PrivateWs; v[2]++;
                    }
                var l = new List<KeyValuePair<string, double[]>>(g);
                l.Sort((a, b) => b.Value[byMem ? 1 : 0].CompareTo(a.Value[byMem ? 1 : 0]));
                return l;
            }

            static void Top(Graphics g, Dashboard d, RectangleF R)
            {
                bool byMem = curCfg != null && cur != null && curCfg.Opt(cur.Key, "sort") == "mem";
                var list = TopGroups(d.hub, cur != null ? cur.Key : "", byMem).FindAll(kv => !Off("proc:" + kv.Key));
                TileTitle(g, R, "Top processes", byMem ? "by memory" : "by CPU");
                float y = R.Y + Theme.F(42), rowH = Theme.F(24), right = R.Right - Theme.F(14), numW = Theme.F(64);
                var nf = Theme.Font(12.5f); var vf = Theme.Font(12.5f);
                if (list.Count == 0) { Draw.Text(g, "–", nf, Theme.Text3, R.X + Theme.F(14), y, 0); return; }
                foreach (var kv in list)
                {
                    if (y + rowH > R.Bottom - Theme.F(4)) break;
                    string name = kv.Key + (kv.Value[2] > 1 ? "  ×" + kv.Value[2] : "");
                    Draw.TextFit(g, name, nf, Theme.Text, R.X + Theme.F(14), y, right - numW * 2 - R.X - Theme.F(18), 0);
                    Draw.Text(g, Units.Format(SensorType.Load, (float)kv.Value[0]), vf, byMem ? Theme.Text2 : Theme.Text, right - numW, y, 2);
                    Draw.Text(g, Units.Format(SensorType.Bytes, (float)kv.Value[1]), vf, byMem ? Theme.Text : Theme.Text2, right, y, 2);
                    y += rowH;
                }
            }

            /// <summary>Who is signed in: one row each, at the PC or remote, active, idle or disconnected, and what their processes use.</summary>
            static void Users(Graphics g, Dashboard d, RectangleF R)
            {
                var list = d.hub.Controls != null ? d.hub.Controls.Sessions.FindAll(u => !Off("user:" + u.User)) : new List<UserSession>();
                int remote = 0; foreach (var u in list) if (u.Remote) remote++;
                TileTitle(g, R, "Users", list.Count == 0 ? null : list.Count + " signed in" + (remote > 0 ? " · " + remote + " remote" : ""));
                float y = R.Y + Theme.F(42), rowH = Theme.F(36);
                var nf = Theme.Bold(12.5f); var sf = Theme.Font(11.5f); var vf = Theme.Font(12.5f);
                float numW = Theme.F(64), right = R.Right - Theme.F(14);
                foreach (var u in list)
                {
                    if (y + rowH > R.Bottom - Theme.F(6)) break;
                    Color dot = u.State == "disconnected" ? Theme.Text3 : u.State == "idle" ? Theme.Mix(Theme.Users, Theme.Panel, 0.5f) : Theme.Users;
                    Draw.Dot(g, R.X + Theme.F(18), y + Theme.F(9), Theme.F(3.5f), dot);
                    float x = R.X + Theme.F(28), textW = right - numW * 2 - x;
                    string where = u.Remote ? "Remote" + (u.Client != null ? " from " + u.Client : "") : "At the PC";
                    string state = u.State == "disconnected" ? "Disconnected" : u.Idle >= 60 ? "Idle " + Draw.Ago(u.Idle) : "Active";
                    float sw = Draw.Measure(g, state, sf).Width;
                    float nw = Math.Min(Draw.Measure(g, u.User, nf).Width, Math.Max(Theme.F(40), textW - sw - Theme.F(8)));
                    Draw.TextFit(g, u.User, nf, Theme.Text, x, y, nw + Theme.F(1), 0);
                    Draw.TextFit(g, state, sf, Theme.Text3, x + nw + Theme.F(8), y + Theme.F(1), textW - nw - Theme.F(8), 0);
                    Draw.TextFit(g, where, sf, Theme.Text3, x, y + Theme.F(16), textW, 0);
                    Draw.Text(g, float.IsNaN(u.Cpu) ? "–" : Units.Format(SensorType.Load, u.Cpu), vf, Theme.Text, right - numW, y + Theme.F(6), 2);
                    Draw.Text(g, double.IsNaN(u.Mem) ? "–" : Units.Format(SensorType.SmallData, (float)(u.Mem / 1048576.0)), vf, Theme.Text, right, y + Theme.F(6), 2);
                    y += rowH;
                }
            }

            /// <summary>One bar per core: load (0–100 %) or clock (up to the fastest seen).</summary>
            static void Bars(Graphics g, Dashboard d, RectangleF R, string title, List<Sensor> items, SensorType type)
            {
                var hub = d.hub;
                int count = items.Count;
                float sum = 0, top = 0; int n = 0;
                foreach (var c in items) { if (!float.IsNaN(c.Value)) { sum += c.Value; n++; } if (!float.IsNaN(c.Max)) top = Math.Max(top, c.Max); }
                string right = type == SensorType.Load ? count + " threads" : (n > 0 ? "average " + Units.Format(SensorType.Clock, sum / n) : "");
                TileTitle(g, R, title, right);
                if (type == SensorType.Clock)
                {
                    var bus = hub.Pick(Role.BusClock);
                    if (bus != null && !float.IsNaN(bus.Value) && R.Height > Theme.F(150)) right = null;
                }
                top = type == SensorType.Clock ? Math.Max(1000, top * 1.1f) : 100;    // clocks: room above the fastest seen
                var area = new RectangleF(R.X + Theme.F(14), R.Y + Theme.F(42), R.Width - Theme.F(28), R.Height - Theme.F(70));
                int rows = count > 48 && area.Height > Theme.F(90) ? 2 : 1;
                int perRow = (count + rows - 1) / rows;
                float rh = (area.Height - Theme.F(8) * (rows - 1)) / rows;
                float bw = area.Width / Math.Max(1, perRow);
                float inner = Math.Max(Theme.F(2), bw * (bw > Theme.F(10) ? 0.72f : 0.8f));
                for (int i = 0; i < count; i++)
                {
                    int row = i / perRow, col = i % perRow;
                    float v = items[i].Value;
                    float frac = float.IsNaN(v) ? 0 : Math.Max(0, Math.Min(1, v / top));
                    var slot = new RectangleF(area.X + col * bw + (bw - inner) / 2, area.Y + row * (rh + Theme.F(8)), inner, rh);
                    Draw.FillRound(g, slot, Math.Min(inner / 2, Theme.F(3)), Theme.Panel2);
                    float h = Math.Max(frac > 0 ? Theme.F(2) : 0, slot.Height * frac);
                    Color c = Theme.Cpu;
                    if (h > 0) Draw.FillRound(g, new RectangleF(slot.X, slot.Bottom - h, slot.Width, h), Math.Min(inner / 2, Theme.F(3)), c);
                }
                // the average of all threads is the processor's load: left out when a gauge shows that
                string foot = type == SensorType.Load && !d.MainElsewhere(hub.Pick(Role.CpuLoad), null) ? (n > 0 ? "average " + (sum / n).ToString("0", Units.US) + "%" : "") : "";
                if (type == SensorType.Clock) { var bus = hub.Pick(Role.BusClock); if (bus != null && !float.IsNaN(bus.Value)) foot = "bus " + Units.Format(bus); }
                Draw.Text(g, foot, Theme.Font(12), Theme.Text3, R.X + Theme.F(14), R.Bottom - Theme.F(22), 0);
                Point m = d.mouse;
                float my = m.Y + d.scroll;
                if ((d.hover == null || d.hover.R.Contains(new PointF(m.X, my)) || d.open != null) && m.X >= area.X && m.X < area.Right && my >= area.Y && my <= area.Bottom)
                {
                    int col = (int)((m.X - area.X) / bw);
                    int row = rows == 2 && my > area.Y + rh + Theme.F(4) ? 1 : 0;
                    int i = row * perRow + col;
                    if (i >= 0 && i < count)
                        Draw.Text(g, items[i].Name + ": " + Units.Format(items[i]), Theme.Bold(12), Theme.Text, R.Right - Theme.F(14), R.Bottom - Theme.F(22), 2);
                }
            }

            static float Line(Graphics g, RectangleF R, float y, string name, string value, Color vc)
            {
                float vw = Draw.Measure(g, value, Theme.Bold(12.5f)).Width;
                Draw.TextFit(g, name, Theme.Font(12.5f), Theme.Text2, R.X + Theme.F(14), y, R.Width - Theme.F(40) - vw, 0);
                Draw.Text(g, value, Theme.Bold(12.5f), vc, R.Right - Theme.F(14), y, 2);
                return y + Theme.F(22);
            }

            static void Fans(Graphics g, Dashboard d, RectangleF R)
            {
                var fans = Vis(d.hub.Fans);
                TileTitle(g, R, "Fans", fans.Count + (fans.Count == 1 ? " fan" : " fans"));
                fans.Sort((a, b) => (float.IsNaN(b.Value) ? -1 : b.Value).CompareTo(float.IsNaN(a.Value) ? -1 : a.Value));
                float y = R.Y + Theme.F(42), rowH = Theme.F(32);
                int fit = Math.Max(1, (int)((R.Bottom - Theme.F(8) - y) / rowH));
                for (int i = 0; i < Math.Min(fit, fans.Count); i++)
                {
                    var f = fans[i];
                    if (i == fit - 1 && fans.Count > fit) { Draw.Text(g, "+ " + (fans.Count - fit + 1) + " more", Theme.Font(12), Theme.Text3, R.X + Theme.F(14), y + Theme.F(4), 0); break; }
                    Line(g, R, y, f.Name, Units.Format(f), float.IsNaN(f.Value) || f.Value <= 0 ? Theme.Text3 : Theme.Text);
                    float top = Math.Max(1500, float.IsNaN(f.Max) ? 0 : f.Max);
                    Draw.Bar(g, new RectangleF(R.X + Theme.F(14), y + Theme.F(20), R.Width - Theme.F(28), Theme.F(4)), f.Value / top, Theme.Sys);
                    y += rowH;
                }
            }

            static void Drives(Graphics g, Dashboard d, RectangleF R)
            {
                var hub = d.hub;
                var vis = Vis(hub.Drives);
                if (vis.Count == 1 && R.Height >= Theme.F(200)) { OneDrive(g, d, R, vis[0]); return; }
                TileTitle(g, R, "Drives", null);
                float y = R.Y + Theme.F(42);
                foreach (var used in Vis(hub.Drives))
                {
                    if (y + Theme.F(34) > R.Bottom - Theme.F(4)) break;
                    string root = used.Id.Substring(0, used.Id.Length - "/used".Length);
                    var free = hub.Get(root + "/free"); var size = hub.Get(root + "/total");
                    string name = used.HardwareName.Replace("Windows · Drive ", "");
                    string right = free != null && size != null ? Units.Format(SensorType.Bytes, free.Value) + " free of " + Units.Format(SensorType.Bytes, size.Value) : "";
                    float rw = Draw.Measure(g, right, Theme.Font(12)).Width;
                    Draw.TextFit(g, name, Theme.Font(12.5f), Theme.Text2, R.X + Theme.F(14), y, R.Width - Theme.F(40) - rw, 0);
                    Draw.Text(g, right, Theme.Font(12), Theme.Text3, R.Right - Theme.F(14), y + Theme.F(1), 2);
                    float frac = used.Value / 100f;
                    Draw.Bar(g, new RectangleF(R.X + Theme.F(14), y + Theme.F(20), R.Width - Theme.F(28), Theme.F(6)), frac, frac > 0.9f ? Theme.TempHot : Theme.DiskRead);
                    y += Theme.F(36);
                }
            }

            /// <summary>A big card set to one drive: its name, how full, free of size, and its disk's read and write history.</summary>
            static void OneDrive(Graphics g, Dashboard d, RectangleF R, Sensor used)
            {
                var hub = d.hub;
                string root = used.Id.Substring(0, used.Id.Length - "/used".Length);
                string letter = root.Substring(root.LastIndexOf('/') + 1);
                var free = hub.Get(root + "/free"); var size = hub.Get(root + "/total");
                TileTitle(g, R, used.HardwareName.Replace("Windows · Drive ", ""), null, "Drives");
                float x = R.X + Theme.F(14), w = R.Width - Theme.F(28), y = R.Y + Theme.F(42);
                string num, unit; Units.Split(used.Type, used.Value, out num, out unit);
                var big = Theme.Bold(30);
                float nw = Draw.Text(g, num, big, Theme.Text, x, y, 0);
                Draw.Text(g, unit + " used", Theme.Font(13), Theme.Text2, x + nw + Theme.F(4), y + Theme.F(18), 0);
                if (free != null && size != null)
                    Draw.Text(g, Units.Format(SensorType.Bytes, free.Value) + " free of " + Units.Format(SensorType.Bytes, size.Value), Theme.Font(12.5f), Theme.Text2, R.Right - Theme.F(14), y + Theme.F(18), 2);
                y += Theme.F(48);
                float frac = used.Value / 100f;
                Draw.Bar(g, new RectangleF(x, y, w, Theme.F(8)), frac, frac > 0.9f ? Theme.TempHot : Theme.DiskRead);
                y += Theme.F(22);
                // the physical disk that holds this letter: its read and write speed over time
                Sensor rd = null;
                foreach (var s in hub.DiskEach) if (s.HardwareName.IndexOf(letter + ":", StringComparison.OrdinalIgnoreCase) >= 0) { rd = s; break; }
                if (rd != null && R.Bottom - y > Theme.F(70))
                {
                    var wr = hub.Get(rd.Id.Substring(0, rd.Id.LastIndexOf('/')) + "/write");
                    var lines = new List<Series>();
                    lines.Add(new Series(rd, Theme.DiskRead, 0, "Read") { Fill = hub.Cfg.chartFill });
                    if (wr != null) lines.Add(new Series(wr, Theme.DiskWrite, 0, "Write") { Fill = hub.Cfg.chartFill });
                    Draw.Chart(g, new RectangleF(x - Theme.F(4), y, w + Theme.F(8), R.Bottom - y - Theme.F(8)), hub, lines, d.RangeSeconds, d.chartState, true);
                }
            }

            /// <summary>Per drive (from Libre Hardware Monitor): temperature, life left, data written, hours on.</summary>
            static void Health(Graphics g, Dashboard d, RectangleF R)
            {
                var hub = d.hub;
                TileTitle(g, R, "Drive health", null);
                float y = R.Y + Theme.F(42);
                foreach (var hw in VisIds(hub.StorageHw))
                {
                    if (y + Theme.F(40) > R.Bottom) break;
                    Sensor any = null;
                    foreach (var s in hub.Sensors) if (s.HardwareId == hw) { any = s; break; }
                    if (any == null) continue;
                    var temp = hub.Find(hw, SensorType.Temperature, "Composite Temperature", "Temperature", "Temperature #1");
                    var life = hub.Find(hw, SensorType.Level, "Life", "Remaining Life");
                    var written = hub.Find(hw, SensorType.Data, "Data Written", "Total Bytes Written");
                    var hours = hub.Find(hw, SensorType.Factor, "Power On Hours");
                    string tv = temp != null ? Units.Format(temp) : "";
                    Draw.TextFit(g, any.HardwareName, Theme.Bold(12.5f), Theme.Text, R.X + Theme.F(14), y, R.Width - Theme.F(80), 0);
                    if (temp != null) Draw.Text(g, tv, Theme.Bold(12.5f), float.IsNaN(temp.Value) ? Theme.Text3 : Theme.Heat(temp.Value), R.Right - Theme.F(14), y, 2);
                    var parts = new List<string>();
                    if (life != null && !float.IsNaN(life.Value)) parts.Add(life.Value.ToString("0", Units.US) + "% life left");
                    if (written != null && !float.IsNaN(written.Value)) parts.Add(Units.Format(written) + " written");
                    if (hours != null && !float.IsNaN(hours.Value)) parts.Add(hours.Value.ToString("#,0", Units.US) + " h on");
                    if (parts.Count > 0) Draw.TextFit(g, string.Join(" · ", parts.ToArray()), Theme.Font(12), Theme.Text3, R.X + Theme.F(14), y + Theme.F(19), R.Width - Theme.F(28), 0);
                    y += parts.Count > 0 ? Theme.F(44) : Theme.F(26);
                }
            }

            static void Nics(Graphics g, Dashboard d, RectangleF R)
            {
                var hub = d.hub;
                TileTitle(g, R, "Network adapters", null);
                float y = R.Y + Theme.F(42);
                var list = Adapters(hub);     // busiest first, idle virtual adapters left out
                foreach (var kv in list)
                {
                    if (y + Theme.F(20) > R.Bottom - Theme.F(4)) break;
                    var s = kv.Key ?? kv.Value;
                    string v = "↓ " + (kv.Key != null ? Units.Format(kv.Key) : "–") + "   ↑ " + (kv.Value != null ? Units.Format(kv.Value) : "–");
                    y = Line(g, R, y, s.HardwareName, v, Peak(kv) > 0 ? Theme.Text : Theme.Text3);
                }
            }

            /// <summary>Network adapters, busiest first; idle virtual ones (Local Area Connection* 11, Teredo …) left out.</summary>
            static List<KeyValuePair<Sensor, Sensor>> Adapters(Hub hub)
            {
                var list = new List<KeyValuePair<Sensor, Sensor>>();
                foreach (var hw in VisIds(hub.NicHw))
                {
                    var dn = hub.Find(hw, SensorType.Throughput, "Download Speed"); var up = hub.Find(hw, SensorType.Throughput, "Upload Speed");
                    if (dn == null && up == null) continue;
                    var kv = new KeyValuePair<Sensor, Sensor>(dn, up);
                    string n = (dn ?? up).HardwareName;
                    bool virt = n.IndexOf("Local Area Connection*", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Teredo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                n.IndexOf("isatap", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Loopback", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                n.IndexOf("vEthernet", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (virt && Peak(kv) <= 0) continue;
                    list.Add(kv);
                }
                list.Sort((a, b) => { int c = Now(b).CompareTo(Now(a)); return c != 0 ? c : Peak(b).CompareTo(Peak(a)); });
                return list;
            }

            static float Now(KeyValuePair<Sensor, Sensor> kv)
            {
                float a = kv.Key != null && !float.IsNaN(kv.Key.Value) ? kv.Key.Value : 0, b = kv.Value != null && !float.IsNaN(kv.Value.Value) ? kv.Value.Value : 0;
                return a + b;
            }

            /// <summary>Every card as a small tile: the two or three numbers that matter, big enough to read.</summary>
            void Small(Graphics g, Dashboard d, RectangleF R)
            {
                var hub = d.hub;
                string title = Title, sub = null;
                var lines = new List<KeyValuePair<string, string>>();
                List<Sensor> strip = null; SensorType stripType = SensorType.Load;
                switch (kind)
                {
                    case "threads":
                        {
                            title = "Threads";
                            float sum = 0, top = float.NaN; int n = 0;
                            foreach (var c in Vis(hub.Cores)) if (!float.IsNaN(c.Value)) { sum += c.Value; n++; if (float.IsNaN(top) || c.Value > top) top = c.Value; }
                            if (!d.MainElsewhere(hub.Pick(Role.CpuLoad), null)) lines.Add(new KeyValuePair<string, string>("Average", n > 0 ? Units.Format(SensorType.Load, sum / n) : "–"));
                            lines.Add(new KeyValuePair<string, string>("Busiest", Units.Format(SensorType.Load, top)));
                            strip = Vis(hub.Cores);
                            break;
                        }
                    case "top":
                        {
                            bool byMem = curCfg != null && cur != null && curCfg.Opt(cur.Key, "sort") == "mem";
                            foreach (var kv in TopGroups(hub, Key, byMem))
                            {
                                if (Off("proc:" + kv.Key)) continue;
                                if (lines.Count == 3) break;
                                lines.Add(new KeyValuePair<string, string>(kv.Key, byMem ? Units.Format(SensorType.Bytes, (float)kv.Value[1]) : Units.Format(SensorType.Load, (float)kv.Value[0])));
                            }
                            break;
                        }
                    case "users":
                        {
                            var ss = hub.Controls != null ? hub.Controls.Sessions.FindAll(u => !Off("user:" + u.User)) : new List<UserSession>();
                            int rem = 0; foreach (var u in ss) if (u.Remote) rem++;
                            if (ss.Count > 0)       // nothing until the first read
                            {
                                lines.Add(new KeyValuePair<string, string>("Signed in", ss.Count.ToString()));
                                lines.Add(new KeyValuePair<string, string>("Remote", rem.ToString()));
                            }
                            break;
                        }
                    case "coreclocks":
                        {
                            title = "Core clocks";
                            float sum = 0, top = float.NaN; int n = 0;
                            foreach (var c in Vis(hub.CoreClocks)) if (!float.IsNaN(c.Value)) { sum += c.Value; n++; if (float.IsNaN(top) || c.Value > top) top = c.Value; }
                            lines.Add(new KeyValuePair<string, string>("Average", n > 0 ? Units.Format(SensorType.Clock, sum / n) : "–"));
                            lines.Add(new KeyValuePair<string, string>("Fastest", Units.Format(SensorType.Clock, top)));
                            strip = Vis(hub.CoreClocks); stripType = SensorType.Clock;
                            break;
                        }
                    case "fans":
                        {
                            var fans = Vis(hub.Fans);
                            fans.Sort((a, b) => (float.IsNaN(b.Value) ? -1 : b.Value).CompareTo(float.IsNaN(a.Value) ? -1 : a.Value));
                            for (int i = 0; i < Math.Min(3, fans.Count); i++) lines.Add(new KeyValuePair<string, string>(fans[i].Name, Units.Format(fans[i])));
                            break;
                        }
                    case "drives":
                        foreach (var used in Vis(hub.Drives))
                        {
                            if (lines.Count == 3) break;
                            string name = used.HardwareName.Replace("Windows · Drive ", "");
                            int sp = name.IndexOf(' '); if (sp > 0) name = name.Substring(0, sp);
                            lines.Add(new KeyValuePair<string, string>(name + " used", Units.Format(used)));
                        }
                        if (Vis(hub.Drives).Count == 1)
                        {
                            var one = Vis(hub.Drives)[0];
                            string rt = one.Id; rt = rt.Substring(0, rt.Length - "/used".Length);
                            if (hub.Cfg.Opt(Key, "name") == null) title = one.HardwareName.Replace("Windows · Drive ", "");   // one drive: its name, its use
                            lines.Clear(); lines.Add(new KeyValuePair<string, string>("Used", Units.Format(one)));
                            var fr = hub.Get(rt + "/free"); if (fr != null) lines.Add(new KeyValuePair<string, string>("Free", Units.Format(SensorType.Bytes, fr.Value)));
                        }
                        break;
                    case "health":
                        foreach (var hw in VisIds(hub.StorageHw))
                        {
                            var temp = hub.Find(hw, SensorType.Temperature, "Composite Temperature", "Temperature", "Temperature #1");
                            var life = hub.Find(hw, SensorType.Level, "Life", "Remaining Life");
                            var any = temp ?? life;
                            if (any == null) continue;
                            sub = any.HardwareName;
                            if (life != null) lines.Add(new KeyValuePair<string, string>("Life left", Units.Format(life)));
                            if (temp != null) lines.Add(new KeyValuePair<string, string>("Temperature", Units.Format(temp)));
                            break;
                        }
                        break;
                    case "nics":
                        {
                            title = "Network";
                            var list = Adapters(hub);
                            if (list.Count > 0)
                            {
                                var kv = list[0];
                                sub = (kv.Key ?? kv.Value).HardwareName;
                                lines.Add(new KeyValuePair<string, string>("↓ Download", kv.Key != null ? Units.Format(kv.Key) : "–"));
                                lines.Add(new KeyValuePair<string, string>("↑ Upload", kv.Value != null ? Units.Format(kv.Value) : "–"));
                            }
                            break;
                        }
                    case "memory":
                        {
                            title = "Memory";
                            double used = BytesOf(hub.Pick(Role.MemUsed));
                            if (!double.IsNaN(used)) lines.Add(new KeyValuePair<string, string>("In use", Units.Format(SensorType.Bytes, (float)used)));
                            var avail = hub.Get("win:mem/available"); if (avail != null) lines.Add(new KeyValuePair<string, string>("Available", Units.Format(avail)));
                            var com = hub.Pick(Role.Commit); if (com != null) lines.Add(new KeyValuePair<string, string>("Committed", Units.Format(com)));
                            break;
                        }
                    case "battery":
                        {
                            var b = hub.Pick(Role.Battery); var st = hub.Pick(Role.PowerState); var tl = hub.Pick(Role.BatteryTime);
                            if (b != null) lines.Add(new KeyValuePair<string, string>("Charge", Units.Format(b)));
                            if (tl != null && !float.IsNaN(tl.Value)) lines.Add(new KeyValuePair<string, string>("Time left", Units.Format(tl)));
                            if (st != null && st.Text != null) sub = st.Text;
                            var wear = hub.Pick(Role.BatteryWear); if (wear != null && !float.IsNaN(wear.Value) && lines.Count < 3) lines.Add(new KeyValuePair<string, string>("Wear", wear.Value.ToString("0", Units.US) + "%"));
                            break;
                        }
                    default:
                        {
                            title = hub.IsRemote ? hub.MachineName : "System";
                            var up = hub.Pick(Role.Uptime); if (up != null) lines.Add(new KeyValuePair<string, string>("Uptime", Units.Format(up)));
                            var pr = hub.Pick(Role.Processes); if (pr != null) lines.Add(new KeyValuePair<string, string>("Processes", Units.Format(pr)));
                            var pp = hub.Pick(Role.PowerPlan); if (pp != null && pp.Text != null) lines.Add(new KeyValuePair<string, string>("Power plan", pp.Text));
                            break;
                        }
                }
                float x = R.X + Theme.F(14), w = R.Width - Theme.F(28), y = R.Y + Theme.F(11);
                Draw.TextFit(g, title, Theme.Bold(13.5f), Theme.Text, x, y, w, 0);
                y += Theme.F(19);
                if (sub != null) { Draw.TextFit(g, sub, Theme.Font(11), Theme.Text3, x, y, w, 0); y += Theme.F(16); }
                y += Theme.F(6);
                float bottom = R.Bottom - Theme.F(10) - (strip != null && strip.Count > 1 ? Theme.F(30) : 0);
                foreach (var kv in lines)
                {
                    if (y + Theme.F(36) > bottom) break;
                    Draw.TextFit(g, kv.Key, Theme.Font(11), Theme.Text3, x, y, w, 0);
                    Draw.TextFit(g, kv.Value, Theme.Bold(16), Theme.Text, x, y + Theme.F(14), w, 0);
                    y += Theme.F(40);
                }
                if (lines.Count == 0) Draw.TextFit(g, "Nothing to show yet", Theme.Font(12), Theme.Text3, x, y, w, 0);
                if (strip != null && strip.Count > 1)
                    GaugeTile.Strip(g, new RectangleF(x, R.Bottom - Theme.F(34), w, Theme.F(24)), strip, stripType);
            }

            static float Peak(KeyValuePair<Sensor, Sensor> kv)
            {
                float a = kv.Key != null && !float.IsNaN(kv.Key.Max) ? kv.Key.Max : 0, b = kv.Value != null && !float.IsNaN(kv.Value.Max) ? kv.Value.Max : 0;
                return a + b;
            }

            static void Memory(Graphics g, Dashboard d, RectangleF R)
            {
                var hub = d.hub;
                TileTitle(g, R, "Memory details", null);
                double used = BytesOf(hub.Pick(Role.MemUsed)), total = BytesOf(hub.Pick(Role.MemTotal));
                float y = R.Y + Theme.F(42);
                if (!double.IsNaN(used) && !double.IsNaN(total) && total > 0)
                {
                    Draw.Bar(g, new RectangleF(R.X + Theme.F(14), y + Theme.F(2), R.Width - Theme.F(28), Theme.F(8)), (float)(used / total), Theme.Mem);
                    y += Theme.F(18);
                }
                var items = new List<KeyValuePair<string, string>>();
                if (!double.IsNaN(used)) items.Add(new KeyValuePair<string, string>("In use", Units.Format(SensorType.Bytes, (float)used)));
                AddPick(items, hub, Role.MemTotal, "Installed");
                var avail = hub.Get("win:mem/available"); if (avail != null) items.Add(new KeyValuePair<string, string>("Available", Units.Format(avail)));
                AddPick(items, hub, Role.Commit, "Committed");
                AddPick(items, hub, Role.CommitLimit, "Commit limit");
                AddPick(items, hub, Role.Cached, "Cached");
                AddPick(items, hub, Role.Kernel, "Kernel");
                var gm = hub.Pick(Role.GpuMemLoad);
                if (!d.MainElsewhere(gm, null) && !d.OnChart(gm)) AddPick(items, hub, Role.GpuMemLoad, "GPU memory");
                int per = R.Width > Theme.F(300) ? 3 : 2;
                int fit = Math.Max(1, (int)((R.Bottom - y - Theme.F(4)) / Theme.F(38))) * per;
                if (items.Count > fit) items.RemoveRange(fit, items.Count - fit);
                Pairs(g, R.X + Theme.F(14), y, R.Width - Theme.F(28), items, per);
            }

            static void Battery(Graphics g, Dashboard d, RectangleF R)
            {
                var hub = d.hub;
                var b = hub.Pick(Role.Battery);
                var st = hub.Pick(Role.PowerState);
                TileTitle(g, R, "Battery", st != null ? st.Text : null);
                float y = R.Y + Theme.F(42);
                if (b != null)
                {
                    float frac = b.Value / 100f;
                    Draw.Bar(g, new RectangleF(R.X + Theme.F(14), y + Theme.F(2), R.Width - Theme.F(28), Theme.F(8)), frac, frac < 0.2f ? Theme.TempHot : Theme.Power);
                    y += Theme.F(18);
                }
                var items = new List<KeyValuePair<string, string>>();
                if (b != null) items.Add(new KeyValuePair<string, string>("Charge", Units.Format(b)));
                AddPick(items, hub, Role.BatteryTime, "Time left");
                AddPick(items, hub, Role.BatteryRate, "Charge rate");
                var wear = hub.Pick(Role.BatteryWear);
                if (wear != null && !float.IsNaN(wear.Value)) items.Add(new KeyValuePair<string, string>("Wear", wear.Value.ToString("0", Units.US) + "%"));
                var des = hub.Pick(Role.BatteryDesigned); var full = hub.Pick(Role.BatteryFull);
                if (des != null && full != null && !float.IsNaN(des.Value) && !float.IsNaN(full.Value))
                    items.Add(new KeyValuePair<string, string>("Capacity (Wh)", (full.Value / 1000f).ToString("0.0", Units.US) + " / " + (des.Value / 1000f).ToString("0.0", Units.US)));
                AddPick(items, hub, Role.BatteryVoltage, "Voltage");
                int per = R.Width > Theme.F(300) ? 3 : 2;
                int fit = Math.Max(1, (int)((R.Bottom - y - Theme.F(4)) / Theme.F(38))) * per;
                if (items.Count > fit) items.RemoveRange(fit, items.Count - fit);
                Pairs(g, R.X + Theme.F(14), y, R.Width - Theme.F(28), items, per);
            }

            static void SystemCard(Graphics g, Dashboard d, RectangleF R)
            {
                var hub = d.hub;
                TileTitle(g, R, hub.IsRemote ? hub.MachineName : "System", null, "System");
                var items = new List<KeyValuePair<string, string>>();
                AddPick(items, hub, Role.Uptime, "Uptime");
                AddPick(items, hub, Role.Processes, "Processes");
                AddPick(items, hub, Role.Threads, "Threads");
                AddPick(items, hub, Role.Handles, "Handles");
                AddPick(items, hub, Role.PowerPlan, "Power plan");
                if (!d.MainElsewhere(hub.Pick(Role.DiskActive), null)) AddPick(items, hub, Role.DiskActive, "Disk active");
                items.Add(new KeyValuePair<string, string>("Sensors", hub.Sensors.Count.ToString(Units.US)));
                int per = R.Width > Theme.F(300) ? 3 : 2;
                float y = R.Y + Theme.F(42);
                int fit = Math.Max(1, (int)((R.Bottom - y - Theme.F(4)) / Theme.F(38))) * per;
                if (items.Count > fit) items.RemoveRange(fit, items.Count - fit);
                Pairs(g, R.X + Theme.F(14), y, R.Width - Theme.F(28), items, per);
            }
        }

        // ---- for the tests ----

        /// <summary>Whether a tile key names a tile this version knows.</summary>
        public bool Knows(string key) { return Make(key + "|s") != null; }

        /// <summary>The tiles shown now, in order, with where each one sits ("key@x,y,w,h" in cells).</summary>
        HashSet<string> shown; DateTime shownAt; string shownSig;

        /// <summary>The ids of every sensor a dashboard tile shows (each tile drawn once off screen, closed, while the hub notes
        /// what it looks up). Kept for a few seconds.</summary>
        public HashSet<string> ShownIds()
        {
            string sig = string.Join(";", hub.Cfg.Layout.ToArray()) + "#" + hub.Version;
            if (shown != null && sig == shownSig && DateTime.UtcNow < shownAt.AddSeconds(3)) return shown;
            if (Width > 0) DoLayout();
            Census();
            var set = new HashSet<string>();
            hub.Track = set;
            try
            {
                using (var bmp = new Bitmap(1, 1))
                using (var g = Graphics.FromImage(bmp))
                {
                    Draw.Setup(g);
                    foreach (var t in tiles)
                    {
                        if (!t.Available(hub)) continue;
                        var r = t.R.Width > 1 && t.R.Height > 1 ? new RectangleF(0, 0, t.R.Width, t.R.Height)
                              : new RectangleF(0, 0, Theme.F(170) * t.W, Theme.F(150) * t.H);
                        try { t.Paint(g, this, r, false); } catch { }
                        var target = t.Target(hub);
                        if (target != null) set.Add(target.Id);
                    }
                }
            }
            finally { hub.Track = null; }
            shown = set; shownAt = DateTime.UtcNow; shownSig = sig;
            return set;
        }

        public List<string> Placed(int width)
        {
            Width = width;
            layoutVersion = -1;
            DoLayout();
            var l = new List<string>();
            foreach (var t in tiles) l.Add(t.Key + "@" + t.Col + "," + t.Row + "," + t.W + "," + t.H);
            return l;
        }

        /// <summary>For the tests: a group's heading as "x,y,width" in layout units (rounded).</summary>
        public string HeaderForTest(string groupId)
        {
            foreach (var sc in sections) if (sc.Id == groupId) return (int)sc.Header.X + "," + (int)sc.Header.Y + "," + (int)sc.Header.Width;
            return null;
        }
        public float ScaleForTest { get { return K; } }
        public float ContentHeightForTest { get { return contentHeight; } }
        public int ColumnsForTest { get { return cols; } }
        public float CellWidthForTest { get { return cellW; } }

        /// <summary>For the tests: the chart lines that show their value in a chart tile's header.</summary>
        public List<string> LegendValuesForTest(string key)
        {
            Census();
            var l = new List<string>();
            foreach (var t in tiles)
                if (t.Key == key && t.Lines(hub) != null)
                    foreach (var se in t.Lines(hub)) if (!MainElsewhere(se.S, t)) l.Add(se.Label);
            return l;
        }

        /// <summary>For the tests: the line under a gauge, small or with room for details.</summary>
        public string GaugeSubForTest(string key, bool detailed)
        {
            Census();
            foreach (var t in tiles)
            {
                var gt = t as GaugeTile;
                if (gt != null && t.Key == key) return gt.SubText(this, detailed);
            }
            return null;
        }

        /// <summary>What a drag and drop does, for the tests.</summary>
        /// <summary>Add tile: after the last row, so the gaps you left stay empty.</summary>
        void AddTile(string key)
        {
            hub.Cfg.Layout.Add(Config.Entry(hub.Cfg.NewCopyKey(key), key.StartsWith("gauge:") ? 's' : 'w', 0, EndRow(sections[0]), ""));
            Changed();
        }

        /// <summary>For the tests: whether Add tile offers the key (not grayed out), as the menu decides.</summary>
        /// <summary>Where each tile of the moving tile's group would go if it were dropped at col,row: "key" → cell.</summary>
        public Dictionary<string, Point> RoomForTest(string key, int col, int row)
        {
            var t = tiles.Find(x => x.Key == key);
            var place = MakeRoom(t.S, t, col, row, t.W, t.H);
            var d = new Dictionary<string, Point>();
            foreach (var kv in place) d[kv.Key.Key] = kv.Value;
            return d;
        }
        public Dictionary<string, Point> CellsForTest() { var d = new Dictionary<string, Point>(); foreach (var t in tiles) d[t.Key] = new Point(t.Col, t.Row); return d; }
        public Point SizeForTest(string key) { var t = tiles.Find(x => x.Key == key); return new Point(t.W, t.H); }
        public static List<KeyValuePair<string, double[]>> TopForTest(Hub h, bool byMem) { return CardTile.TopGroups(h, "", byMem); }
        public bool AddableForTest(string key) { var t = Make(key + "|s"); return t != null && t.Available(hub); }
        public void AddForTest(string key) { layoutVersion = -1; DoLayout(); AddTile(key); layoutVersion = -1; DoLayout(); }
        public bool ShowsForTest(string key) { foreach (var t in tiles) if (t.Key == key) return true; return false; }

        /// <summary>Drags a tile with the mouse so its left edge sits at a (fractional) column and its top on a row of a group,
        /// and leaves it held there; returns where it would land, "group:col,row".</summary>
        public string DragForTest(string key, float fcLeft, string group, int row)
        {
            Position(true);      // tiles where they are drawn (no animation runs in the tests)
            var t = tiles.Find(x => x.Key == key);
            var start = new Point((int)((t.R.X + 10) * K), (int)((t.R.Y - scroll + 10) * K));     // the mouse is in window pixels
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, start.X, start.Y, 0));
            var g = sections.Find(x => x.Id == group) ?? sections[0];
            float ex = (pad + fcLeft * (cellW + gap) + 10) * K, ey = (g.GridTop + row * (cellH + gap) - scroll + 10) * K;
            for (int k = 1; k <= 8; k++)
                OnMouseMove(new MouseEventArgs(MouseButtons.Left, 0, (int)(start.X + (ex - start.X) * k / 8), (int)(start.Y + (ey - start.Y) * k / 8), 0));
            if (dragging) Preview();
            return dropSection == null ? "" : dropSection.Id + ":" + dropCol + "," + dropRow;
        }
        /// <summary>Lets go of the tile DragForTest holds (or cancels with Esc when drop is false).</summary>
        /// <summary>How far right the tiles reach on screen, and the window's width.</summary>
        public float TilesRightForTest { get { float r = 0; foreach (var t in tiles) r = Math.Max(r, t.R.Right * K); return r; } }
        public RectangleF TileRectForTest(string key) { var t = tiles.Find(x => x.Key == key); return t == null ? RectangleF.Empty : t.R; }
        public void EndDragForTest(bool drop) { EndDrag(drop); layoutVersion = -1; DoLayout(); }

        public void DropForTest(string key, int col, int row) { DropForTest(key, "", col, row); }

        public void DropForTest(string key, string group, int col, int row)
        {
            var sc = sections.Find(x => x.Id == group) ?? sections[0];
            foreach (var t in tiles) if (t.Key == key) { Commit(t, sc, col, row, t.Size); break; }
            layoutVersion = -1; DoLayout();
        }

        public void SetCollapsedForTest(string group, bool collapsed) { var sc = sections.Find(x => x.Id == group); if (sc != null) SetCollapsed(sc, collapsed); layoutVersion = -1; DoLayout(); }
        public void RemoveGroupForTest(string group) { var sc = sections.Find(x => x.Id == group); if (sc != null) RemoveGroup(sc); layoutVersion = -1; DoLayout(); }
        /// <summary>What dragging a group's heading to a new place does, for the tests.</summary>
        public void MoveGroupForTest(string group, int index)
        {
            dragGroup = sections.Find(x => x.Id == group); groupDropIndex = index; groupTarget = null;
            EndGroupDrag(true);
            layoutVersion = -1; DoLayout();
        }
        /// <summary>Dragging a group's heading next to another group: 'l' / 'r' beside it, 'a' / 'b' above / below it.</summary>
        public void PlaceGroupForTest(string group, string target, char mode)
        {
            dragGroup = sections.Find(x => x.Id == group); groupTarget = sections.Find(x => x.Id == target); groupMode = mode;
            EndGroupDrag(true);
            layoutVersion = -1; DoLayout();
        }
        public float GroupBottomForTest(string group) { var sc = sections.Find(x => x.Id == group); return sc == null ? 0 : sc.Bottom; }
        public RectangleF GroupHeaderForTest(string group) { var sc = sections.Find(x => x.Id == group); return sc == null ? RectangleF.Empty : sc.Header; }
        /// <summary>Where the mouse would drop a dragged group, for the tests: "target:mode".</summary>
        public string GroupDropForTest(string group, PointF at)
        {
            dragGroup = sections.Find(x => x.Id == group); MoveGroupDrag(Point.Round(new PointF(at.X, at.Y - scroll)));
            string r = groupTarget == null ? "" : groupTarget.Id + ":" + groupMode; dragGroup = null; groupTarget = null; return r;
        }

        public void RemoveTileForTest(string key) { foreach (var t in tiles) if (t.Key == key) { Save(new Dictionary<Tile, Point>(), null, null, 's', t); break; } layoutVersion = -1; DoLayout(); }

        public string GroupOfForTest(string key) { foreach (var t in tiles) if (t.Key == key) return t.S.Id; return null; }

        /// <summary>What Size › … in the menu does, for the tests.</summary>
        public void ResizeForTest(string key, char size)
        {
            foreach (var t in tiles) if (t.Key == key) { Commit(t, t.S, t.Col, t.Row, size); break; }
            layoutVersion = -1; DoLayout();
        }

        public void PreviewOpen(string key)
        {
            DoLayout();
            foreach (var t in tiles) if (t.Key == key) { hover = open = t; openT = 1; openDir = 1; mouse = Point.Round(new PointF(t.R.X + t.R.Width * 0.7f, t.R.Y + t.R.Height * 0.5f - scroll)); break; }
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { animTimer.Dispose(); hoverTimer.Dispose(); dwellTimer.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
