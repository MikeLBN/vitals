// Vitals - the dashboard: gauges, history charts, processor threads, fans, storage, system and pinned sensors.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Vitals
{
    sealed class Dashboard : Canvas
    {
        readonly Hub hub;
        public int RangeSeconds = 300;
        public event Action<Sensor> SensorClicked;
        public event EventHandler SetupClicked;

        abstract class Tile
        {
            public RectangleF R;
            public Sensor Target;                 // opened in Sensors when clicked
            public Action Click;
            public abstract void Paint(Graphics g, Dashboard d);
        }

        readonly List<Tile> tiles = new List<Tile>();
        int layoutVersion = -1, layoutWidth = -1; bool layoutLhm; int layoutPins = -1;
        float contentHeight, scroll;
        Tile hoverTile;
        Point mouse = new Point(-1, -1);
        readonly Draw.ChartState chartState = new Draw.ChartState();

        public Dashboard(Hub h) { hub = h; }

        public void Relayout() { layoutVersion = -1; Invalidate(); }

        // ---- input ----

        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.Location;
            var t = TileAt(e.Location);
            Cursor = t != null && (t.Target != null || t.Click != null) ? Cursors.Hand : Cursors.Default;
            if (t != hoverTile)
            {
                if (hoverTile != null) InvalidateTile(hoverTile);
                hoverTile = t;
            }
            if (t is ChartTile) chartState.HoverX = e.X; else chartState.HoverX = -1;
            if (t != null) InvalidateTile(t);
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hoverTile != null) InvalidateTile(hoverTile);
            hoverTile = null; chartState.HoverX = -1; mouse = new Point(-1, -1);
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            var t = TileAt(e.Location);
            if (t != null && e.Button == MouseButtons.Left)
            {
                if (t.Click != null) t.Click();
                else if (t.Target != null && SensorClicked != null) SensorClicked(t.Target);
            }
            base.OnMouseClick(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            float max = Math.Max(0, contentHeight - Height);
            float ns = Math.Max(0, Math.Min(max, scroll - e.Delta * Theme.F(0.6f)));
            if (ns != scroll) { scroll = ns; Invalidate(); }
            base.OnMouseWheel(e);
        }

        protected override void OnMouseEnter(EventArgs e) { Focus(); base.OnMouseEnter(e); }

        Tile TileAt(Point p)
        {
            var q = new PointF(p.X, p.Y + scroll);
            foreach (var t in tiles) if (t.R.Contains(q)) return t;
            return null;
        }

        void InvalidateTile(Tile t)
        {
            Invalidate(Rectangle.Inflate(Rectangle.Round(new RectangleF(t.R.X, t.R.Y - scroll, t.R.Width, t.R.Height)), 2, 2));
        }

        // ---- layout ----

        void DoLayout()
        {
            bool lhm = hub.Lhm.Connected || !hub.Cfg.lhmEnabled;
            if (layoutVersion == hub.Version && layoutWidth == Width && layoutLhm == lhm && layoutPins == hub.Cfg.pinned.Count) return;
            layoutVersion = hub.Version; layoutWidth = Width; layoutLhm = lhm; layoutPins = hub.Cfg.pinned.Count;
            tiles.Clear();
            float pad = Theme.F(18), gap = Theme.F(12);
            float W = Width - pad * 2;
            float y = pad;

            if (!lhm)
            {
                var b = new BannerTile();
                b.R = new RectangleF(pad, y, W, Theme.F(66));
                b.Click = () => { if (SetupClicked != null) SetupClicked(this, EventArgs.Empty); };
                tiles.Add(b);
                y += b.R.Height + gap;
            }

            // gauges
            var gauges = new List<GaugeTile>();
            AddGauge(gauges, Role.CpuLoad, "CPU", true);
            AddGauge(gauges, Role.CpuTemp, "CPU temperature", true);
            AddGauge(gauges, Role.GpuLoad, "GPU", false);
            AddGauge(gauges, Role.GpuTemp, "GPU temperature", hub.Pick(Role.GpuLoad) != null && !hub.Lhm.Connected);
            AddGauge(gauges, Role.MemLoad, "Memory", true);
            AddGauge(gauges, Role.GpuMemLoad, "GPU memory", false);
            AddGauge(gauges, Role.CpuPower, "CPU power", false);
            AddGauge(gauges, Role.GpuPower, "GPU power", false);
            int fit = Math.Max(2, (int)((W + gap) / (Theme.F(158) + gap)));
            int n = Math.Min(gauges.Count, Math.Min(8, fit));
            if (n > 0)
            {
                float gw = (W - gap * (n - 1)) / n;
                float gh = Math.Min(Theme.F(232), Math.Max(Theme.F(150), gw * 0.98f));
                for (int i = 0; i < n; i++) { gauges[i].R = new RectangleF(pad + i * (gw + gap), y, gw, gh); tiles.Add(gauges[i]); }
                y += gh + gap;
            }

            // charts
            var charts = new List<ChartTile>();
            var cpuS = new List<Series>();
            Add(cpuS, hub.Pick(Role.CpuLoad), Theme.Cpu, 0, "Load");
            Add(cpuS, hub.Pick(Role.CpuTemp), Theme.CpuTemp, 1, "Temperature");
            if (cpuS.Count > 0) charts.Add(new ChartTile("Processor", cpuS, hub.Pick(Role.CpuLoad)));
            var gpuS = new List<Series>();
            Add(gpuS, hub.Pick(Role.GpuLoad), Theme.Gpu, 0, "Load");
            Add(gpuS, hub.Pick(Role.GpuTemp), Theme.GpuTemp, 1, "Temperature");
            if (gpuS.Count > 0) charts.Add(new ChartTile("Graphics", gpuS, hub.Pick(Role.GpuLoad) ?? hub.Pick(Role.GpuTemp)));
            var netS = new List<Series>();
            Add(netS, hub.Pick(Role.NetDown), Theme.NetDown, 0, "Download");
            Add(netS, hub.Pick(Role.NetUp), Theme.NetUp, 0, "Upload");
            if (netS.Count > 0) charts.Add(new ChartTile("Network", netS, hub.Pick(Role.NetDown)));
            var diskS = new List<Series>();
            Add(diskS, hub.Pick(Role.DiskRead), Theme.DiskRead, 0, "Read");
            Add(diskS, hub.Pick(Role.DiskWrite), Theme.DiskWrite, 0, "Write");
            if (diskS.Count > 0) charts.Add(new ChartTile("Disks", diskS, hub.Pick(Role.DiskRead)));
            var memS = new List<Series>();
            Add(memS, hub.Pick(Role.MemLoad), Theme.Mem, 0, "Memory");
            Add(memS, hub.Pick(Role.GpuMemLoad), Theme.Gpu, 0, "GPU memory");
            if (memS.Count > 0) charts.Add(new ChartTile("Memory", memS, hub.Pick(Role.MemLoad)));
            var powS = new List<Series>();
            Add(powS, hub.Pick(Role.CpuPower), Theme.Power, 0, "CPU");
            Add(powS, hub.Pick(Role.GpuPower), Theme.GpuTemp, 0, "GPU");
            if (powS.Count > 0) charts.Add(new ChartTile("Power", powS, hub.Pick(Role.CpuPower) ?? hub.Pick(Role.GpuPower)));

            int cols = W > Theme.F(940) ? 2 : 1;
            float ch = Theme.F(214);
            float cw = (W - gap * (cols - 1)) / cols;
            for (int i = 0; i < charts.Count; i++)
            {
                int col = i % cols;
                bool last = i == charts.Count - 1 && col == 0 && cols > 1;
                charts[i].R = new RectangleF(pad + col * (cw + gap), y, last ? W : cw, ch);
                tiles.Add(charts[i]);
                if (col == cols - 1 || last) y += ch + gap;
            }

            // information row
            var info = new List<Tile>();
            if (hub.Cores.Count > 0) info.Add(new CoresTile());
            info.Add(new FansTile());
            info.Add(new StorageTile());
            info.Add(new SystemTile());
            int icols = W > Theme.F(1180) ? 4 : W > Theme.F(620) ? 2 : 1;
            float iw = (W - gap * (icols - 1)) / icols, ih = Theme.F(236);
            for (int i = 0; i < info.Count; i++)
            {
                int col = i % icols;
                info[i].R = new RectangleF(pad + col * (iw + gap), y, iw, ih);
                tiles.Add(info[i]);
                if (col == icols - 1 || i == info.Count - 1) y += ih + gap;
            }

            // pinned sensors
            var pins = new List<Sensor>();
            foreach (var id in hub.Cfg.pinned) { var s = hub.Get(id); if (s != null) pins.Add(s); }
            if (pins.Count > 0)
            {
                var head = new TitleTile("Pinned");
                head.R = new RectangleF(pad, y, W, Theme.F(26));
                tiles.Add(head);
                y += head.R.Height + Theme.F(4);
                int pcols = Math.Max(1, (int)((W + gap) / (Theme.F(230) + gap)));
                float pw = (W - gap * (pcols - 1)) / pcols, ph = Theme.F(104);
                for (int i = 0; i < pins.Count; i++)
                {
                    int col = i % pcols;
                    var t = new PinTile(); t.Target = pins[i];
                    t.R = new RectangleF(pad + col * (pw + gap), y, pw, ph);
                    tiles.Add(t);
                    if (col == pcols - 1 || i == pins.Count - 1) y += ph + gap;
                }
            }
            contentHeight = y + pad - gap;
            scroll = Math.Max(0, Math.Min(scroll, contentHeight - Height));
        }

        void AddGauge(List<GaugeTile> list, Role r, string label, bool placeholder)
        {
            var s = hub.Pick(r);
            if (s == null && !placeholder) return;
            var t = new GaugeTile(); t.Role = r; t.Label = label; t.Target = s;
            list.Add(t);
        }

        static void Add(List<Series> l, Sensor s, Color c, int axis, string label) { if (s != null) l.Add(new Series(s, c, axis, label)); }

        // ---- painting ----

        protected override void OnPaint(PaintEventArgs e)
        {
            DoLayout();
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            Draw.Setup(g);
            g.TranslateTransform(0, -scroll);
            var clip = new RectangleF(e.ClipRectangle.X, e.ClipRectangle.Y + scroll, e.ClipRectangle.Width, e.ClipRectangle.Height);
            foreach (var t in tiles)
            {
                if (!t.R.IntersectsWith(clip)) continue;
                var state = g.Save();
                t.Paint(g, this);
                g.Restore(state);
            }
            g.ResetTransform();
            if (contentHeight > Height)
            {
                float th = Math.Max(Theme.F(30), Height * Height / contentHeight);
                float ty = (Height - th) * scroll / (contentHeight - Height);
                Draw.FillRound(g, new RectangleF(Width - Theme.F(7), ty + Theme.F(2), Theme.F(4), th - Theme.F(4)), Theme.F(2), Theme.A(Theme.Text3, 120));
            }
        }

        static void Title(Graphics g, RectangleF r, string title, string right)
        {
            Draw.Text(g, title, Theme.Bold(14), Theme.Text, r.X + Theme.F(16), r.Y + Theme.F(13), 0);
            if (!string.IsNullOrEmpty(right)) Draw.Text(g, right, Theme.Font(12), Theme.Text3, r.Right - Theme.F(16), r.Y + Theme.F(15), 2);
        }

        sealed class BannerTile : Tile
        {
            public override void Paint(Graphics g, Dashboard d)
            {
                Draw.Card(g, R, d.hoverTile == this ? Theme.Hover : Theme.Panel);
                Draw.Dot(g, R.X + Theme.F(22), R.Y + R.Height / 2, Theme.F(5), Theme.Warn);
                Draw.TextFit(g, "Libre Hardware Monitor isn't sending data, so temperatures, fans and power are missing.", Theme.Bold(13.5f), Theme.Text, R.X + Theme.F(38), R.Y + Theme.F(13), R.Width - Theme.F(60), 0);
                Draw.TextFit(g, "Start Libre Hardware Monitor, then in its menu click Options › Remote Web Server › Run. Click here for the setup steps.", Theme.Font(12.5f), Theme.Text2, R.X + Theme.F(38), R.Y + Theme.F(36), R.Width - Theme.F(60), 0);
            }
        }

        sealed class TitleTile : Tile
        {
            readonly string text;
            public TitleTile(string t) { text = t; }
            public override void Paint(Graphics g, Dashboard d) { Draw.Text(g, text, Theme.Bold(14), Theme.Text2, R.X + Theme.F(4), R.Y + Theme.F(4), 0); }
        }

        sealed class GaugeTile : Tile
        {
            public Role Role;
            public string Label;
            public override void Paint(Graphics g, Dashboard d)
            {
                var hub = d.hub;
                var s = hub.Pick(Role) ?? Target;
                Target = s;
                Draw.Card(g, R, d.hoverTile == this && s != null ? Theme.Hover : Theme.Panel);
                float v = s != null ? s.Value : float.NaN;
                SensorType t = s != null ? s.Type : (Role == Role.CpuTemp || Role == Role.GpuTemp ? SensorType.Temperature : SensorType.Load);
                float frac;
                Func<float, Color> col;
                switch (t)
                {
                    case SensorType.Temperature:
                        frac = (v - 20f) / 80f;
                        col = f => Theme.Heat(20f + f * 80f);
                        break;
                    case SensorType.Power:
                        {
                            float scale = Math.Max(Role == Role.GpuPower ? 150 : 65, s != null && !float.IsNaN(s.Max) ? s.Max * 1.15f : 0);
                            scale = (float)(Math.Ceiling(scale / 25) * 25);
                            frac = v / scale;
                            col = f => Theme.Mix(Theme.C(0xF5D90A), Theme.C(0xFF7A45), f);
                            break;
                        }
                    default:
                        frac = v / 100f;
                        col = f => Theme.Load(f);
                        break;
                }
                string num, unit;
                Units.Split(t, v, out num, out unit);
                string sub = Sub(hub, s);
                var box = new RectangleF(R.X + Theme.F(10), R.Y + Theme.F(12), R.Width - Theme.F(20), R.Height - Theme.F(18));
                Draw.Gauge(g, box, float.IsNaN(v) ? float.NaN : frac, col, num, unit, Label, sub);
            }

            string Sub(Hub hub, Sensor s)
            {
                if (s == null) return (Role == Role.CpuTemp || Role == Role.GpuTemp) && !hub.Lhm.Connected ? "needs Libre Hardware Monitor" : "";
                switch (Role)
                {
                    case Role.CpuLoad:
                        {
                            var c = hub.Pick(Role.CpuClock);
                            return c != null && !float.IsNaN(c.Value) ? Units.Format(SensorType.Clock, c.Value) : "max " + Units.Format(s.Type, s.Max);
                        }
                    case Role.GpuLoad:
                        {
                            var c = hub.Pick(Role.GpuClock);
                            return c != null && !float.IsNaN(c.Value) ? Units.Format(SensorType.Clock, c.Value) : "max " + Units.Format(s.Type, s.Max);
                        }
                    case Role.MemLoad:
                        {
                            var u = hub.Pick(Role.MemUsed); var tot = hub.Pick(Role.MemTotal);
                            if (u != null && tot != null && !float.IsNaN(u.Value) && !float.IsNaN(tot.Value))
                                return (u.Value / 1073741824f).ToString("0.0", Units.US) + " of " + (tot.Value / 1073741824f).ToString("0", Units.US) + " GB";
                            return "";
                        }
                    default:
                        return float.IsNaN(s.Max) ? "" : "max " + Units.Format(s.Type, s.Max);
                }
            }
        }

        sealed class ChartTile : Tile
        {
            readonly string title;
            readonly List<Series> series;
            public ChartTile(string t, List<Series> s, Sensor target) { title = t; series = s; Target = target; }
            public override void Paint(Graphics g, Dashboard d)
            {
                Draw.Card(g, R, Theme.Panel);
                Title(g, R, title, null);
                var cr = new RectangleF(R.X + Theme.F(12), R.Y + Theme.F(40), R.Width - Theme.F(24), R.Height - Theme.F(48));
                // legend on the title line, right of the title
                float lx = R.X + Theme.F(16) + Draw.Measure(g, title, Theme.Bold(14)).Width + Theme.F(18);
                var lf = Theme.Font(12); var vf = Theme.Bold(12);
                foreach (var se in series)
                {
                    float need = Draw.Measure(g, se.Label + "  " + Units.Format(se.S.Type, se.S.Value), vf).Width + Theme.F(30);
                    if (lx + need > R.Right - Theme.F(10)) break;
                    Draw.Dot(g, lx + Theme.F(4), R.Y + Theme.F(22), Theme.F(3.5f), se.Color);
                    lx += Theme.F(12);
                    lx += Draw.Text(g, se.Label, lf, Theme.Text2, lx, R.Y + Theme.F(14), 0) + Theme.F(5);
                    lx += Draw.Text(g, Units.Format(se.S.Type, se.S.Value), vf, Theme.Text, lx, R.Y + Theme.F(14), 0) + Theme.F(16);
                }
                var st = d.hoverTile == this ? d.chartState : null;
                Draw.Chart(g, cr, d.hub, series, d.RangeSeconds, st, false);
            }
        }

        sealed class CoresTile : Tile
        {
            public override void Paint(Graphics g, Dashboard d)
            {
                var cores = d.hub.Cores;
                Draw.Card(g, R, Theme.Panel);
                float sum = 0; int n = 0;
                foreach (var c in cores) if (!float.IsNaN(c.Value)) { sum += c.Value; n++; }
                Title(g, R, "Processor threads", cores.Count + " threads");
                var area = new RectangleF(R.X + Theme.F(16), R.Y + Theme.F(46), R.Width - Theme.F(32), R.Height - Theme.F(78));
                int count = cores.Count;
                int rows = count > 48 ? 2 : 1;
                int perRow = (count + rows - 1) / rows;
                float rh = (area.Height - Theme.F(8) * (rows - 1)) / rows;
                float bw = area.Width / Math.Max(1, perRow);
                float inner = Math.Max(Theme.F(2), bw * (bw > Theme.F(10) ? 0.72f : 0.8f));
                for (int i = 0; i < count; i++)
                {
                    int row = i / perRow, col = i % perRow;
                    float v = cores[i].Value;
                    float frac = float.IsNaN(v) ? 0 : Math.Max(0, Math.Min(1, v / 100f));
                    var slot = new RectangleF(area.X + col * bw + (bw - inner) / 2, area.Y + row * (rh + Theme.F(8)), inner, rh);
                    Draw.FillRound(g, slot, Math.Min(inner / 2, Theme.F(3)), Theme.Panel2);
                    float h = Math.Max(frac > 0 ? Theme.F(2) : 0, slot.Height * frac);
                    if (h > 0) Draw.FillRound(g, new RectangleF(slot.X, slot.Bottom - h, slot.Width, h), Math.Min(inner / 2, Theme.F(3)), Theme.Load(frac));
                }
                string avg = n > 0 ? "average " + (sum / n).ToString("0", Units.US) + "%" : "";
                Draw.Text(g, avg, Theme.Font(12), Theme.Text3, R.X + Theme.F(16), R.Bottom - Theme.F(20), 0);
                // tooltip for the bar under the mouse
                Point m = d.mouse;
                if (d.hoverTile == this && m.X >= area.X && m.X < area.Right)
                {
                    int col = (int)((m.X - area.X) / bw);
                    int row = rows == 2 && m.Y + d.scroll > area.Y + rh + Theme.F(4) ? 1 : 0;
                    int i = row * perRow + col;
                    if (i >= 0 && i < count)
                        Draw.Text(g, cores[i].Name + ": " + Units.Format(SensorType.Load, cores[i].Value), Theme.Bold(12), Theme.Text, R.Right - Theme.F(16), R.Bottom - Theme.F(20), 2);
                }
            }
        }

        sealed class FansTile : Tile
        {
            public override void Paint(Graphics g, Dashboard d)
            {
                Draw.Card(g, R, Theme.Panel);
                var fans = d.hub.Fans;
                Title(g, R, "Fans", fans.Count > 0 ? fans.Count + (fans.Count == 1 ? " fan" : " fans") : null);
                float y = R.Y + Theme.F(46);
                if (fans.Count == 0)
                {
                    string msg = d.hub.Lhm.Connected ? "Libre Hardware Monitor reports no fans." : "Fan speeds come from Libre Hardware Monitor.";
                    Draw.TextFit(g, msg, Theme.Font(12.5f), Theme.Text3, R.X + Theme.F(16), y, R.Width - Theme.F(32), 0);
                    return;
                }
                float rowH = Theme.F(34);
                int fit = (int)((R.Bottom - Theme.F(12) - y) / rowH);
                var shown = new List<Sensor>(fans);
                shown.Sort((a, b) => (float.IsNaN(b.Value) ? -1 : b.Value).CompareTo(float.IsNaN(a.Value) ? -1 : a.Value));
                for (int i = 0; i < Math.Min(fit, shown.Count); i++)
                {
                    var f = shown[i];
                    if (i == fit - 1 && shown.Count > fit)
                    {
                        Draw.Text(g, "+ " + (shown.Count - fit + 1) + " more in Sensors", Theme.Font(12), Theme.Text3, R.X + Theme.F(16), y + Theme.F(4), 0);
                        break;
                    }
                    string val = Units.Format(SensorType.Fan, f.Value);
                    float vw = Draw.Measure(g, val, Theme.Bold(12.5f)).Width;
                    Draw.TextFit(g, f.Name, Theme.Font(12.5f), Theme.Text2, R.X + Theme.F(16), y, R.Width - Theme.F(44) - vw, 0);
                    Draw.Text(g, val, Theme.Bold(12.5f), float.IsNaN(f.Value) || f.Value <= 0 ? Theme.Text3 : Theme.Text, R.Right - Theme.F(16), y, 2);
                    float top = Math.Max(1500, float.IsNaN(f.Max) ? 0 : f.Max);
                    Draw.Bar(g, new RectangleF(R.X + Theme.F(16), y + Theme.F(20), R.Width - Theme.F(32), Theme.F(4)), f.Value / top, Theme.C(0x5EEAD4));
                    y += rowH;
                }
            }
        }

        sealed class StorageTile : Tile
        {
            public override void Paint(Graphics g, Dashboard d)
            {
                Draw.Card(g, R, Theme.Panel);
                var hub = d.hub;
                Title(g, R, "Storage", null);
                float y = R.Y + Theme.F(46);
                float bottom = R.Bottom - Theme.F(12);
                foreach (var used in hub.Drives)
                {
                    if (y + Theme.F(38) > bottom) break;
                    string root = used.Id.Substring(0, used.Id.Length - "/used".Length);
                    var free = hub.Get(root + "/free"); var size = hub.Get(root + "/total");
                    string name = used.HardwareName.Replace("Windows · Drive ", "");
                    string right = free != null && size != null ? Units.Format(SensorType.Bytes, free.Value) + " free of " + Units.Format(SensorType.Bytes, size.Value) : "";
                    float rw = Draw.Measure(g, right, Theme.Font(12)).Width;
                    Draw.TextFit(g, name, Theme.Font(12.5f), Theme.Text2, R.X + Theme.F(16), y, R.Width - Theme.F(44) - rw, 0);
                    Draw.Text(g, right, Theme.Font(12), Theme.Text3, R.Right - Theme.F(16), y + Theme.F(1), 2);
                    float frac = used.Value / 100f;
                    Draw.Bar(g, new RectangleF(R.X + Theme.F(16), y + Theme.F(21), R.Width - Theme.F(32), Theme.F(6)), frac, frac > 0.9f ? Theme.Bad : frac > 0.75f ? Theme.Warn : Theme.DiskRead);
                    y += Theme.F(38);
                }
                if (hub.StorageTemps.Count > 0 && y + Theme.F(24) < bottom)
                {
                    y += Theme.F(2);
                    foreach (var t in hub.StorageTemps)
                    {
                        if (y + Theme.F(20) > bottom) break;
                        string val = Units.Format(t.Type, t.Value);
                        float vw = Draw.Measure(g, val, Theme.Bold(12.5f)).Width;
                        Draw.TextFit(g, t.HardwareName, Theme.Font(12.5f), Theme.Text2, R.X + Theme.F(16), y, R.Width - Theme.F(44) - vw, 0);
                        Draw.Text(g, val, Theme.Bold(12.5f), float.IsNaN(t.Value) ? Theme.Text3 : Theme.Heat(t.Value), R.Right - Theme.F(16), y, 2);
                        y += Theme.F(22);
                    }
                }
            }
        }

        sealed class SystemTile : Tile
        {
            public override void Paint(Graphics g, Dashboard d)
            {
                Draw.Card(g, R, Theme.Panel);
                var hub = d.hub;
                Title(g, R, "System", null);
                var rows = new List<KeyValuePair<string, string>>();
                var up = hub.Pick(Role.Uptime); if (up != null) rows.Add(new KeyValuePair<string, string>("Uptime", Units.Format(SensorType.TimeSpan, up.Value)));
                var pr = hub.Pick(Role.Processes); if (pr != null) rows.Add(new KeyValuePair<string, string>("Processes", Units.Format(SensorType.Count, pr.Value)));
                var th = hub.Pick(Role.Threads); if (th != null) rows.Add(new KeyValuePair<string, string>("Threads", Units.Format(SensorType.Count, th.Value)));
                var da = hub.Pick(Role.DiskActive); if (da != null) rows.Add(new KeyValuePair<string, string>("Disk active time", Units.Format(SensorType.Load, da.Value)));
                var bat = hub.Pick(Role.Battery); if (bat != null) rows.Add(new KeyValuePair<string, string>("Battery", Units.Format(SensorType.Level, bat.Value)));
                var cp = hub.Pick(Role.CpuPower); if (cp != null) rows.Add(new KeyValuePair<string, string>("CPU power", Units.Format(SensorType.Power, cp.Value)));
                var gp = hub.Pick(Role.GpuPower); if (gp != null) rows.Add(new KeyValuePair<string, string>("GPU power", Units.Format(SensorType.Power, gp.Value)));
                var gc = hub.Pick(Role.GpuClock); if (gc != null) rows.Add(new KeyValuePair<string, string>("GPU clock", Units.Format(SensorType.Clock, gc.Value)));
                rows.Add(new KeyValuePair<string, string>("Sensors", hub.Sensors.Count.ToString(Units.US)));
                float y = R.Y + Theme.F(46);
                foreach (var r in rows)
                {
                    if (y + Theme.F(20) > R.Bottom - Theme.F(10)) break;
                    Draw.Text(g, r.Key, Theme.Font(12.5f), Theme.Text2, R.X + Theme.F(16), y, 0);
                    Draw.Text(g, r.Value, Theme.Bold(12.5f), Theme.Text, R.Right - Theme.F(16), y, 2);
                    y += Theme.F(23);
                }
            }
        }

        sealed class PinTile : Tile
        {
            public override void Paint(Graphics g, Dashboard d)
            {
                var s = Target;
                Draw.Card(g, R, d.hoverTile == this ? Theme.Hover : Theme.Panel);
                Draw.TextFit(g, s.Name, Theme.Bold(12.5f), Theme.Text, R.X + Theme.F(14), R.Y + Theme.F(11), R.Width - Theme.F(28), 0);
                Draw.TextFit(g, s.HardwareName, Theme.Font(11), Theme.Text3, R.X + Theme.F(14), R.Y + Theme.F(29), R.Width - Theme.F(28), 0);
                string num, unit;
                Units.Split(s.Type, s.Value, out num, out unit);
                var nf = Theme.Bold(22);
                float w = Draw.Text(g, num, nf, float.IsNaN(s.Value) ? Theme.Text3 : Theme.Text, R.X + Theme.F(14), R.Y + Theme.F(50), 0);
                Draw.Text(g, unit, Theme.Font(12), Theme.Text2, R.X + Theme.F(17) + w, R.Y + Theme.F(61), 0);
                float sx = R.X + R.Width * 0.48f;
                Color c = s.Type == SensorType.Temperature ? Theme.Heat(float.IsNaN(s.Value) ? 40 : s.Value) : Draw.KindColor(s.Kind);
                Draw.Spark(g, new RectangleF(sx, R.Y + Theme.F(48), R.Right - sx - Theme.F(14), R.Height - Theme.F(60)), d.hub, s, d.RangeSeconds, c);
            }
        }
    }
}
