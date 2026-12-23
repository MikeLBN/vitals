// Vitals - every sensor from Libre Hardware Monitor and Windows, grouped by hardware, with a sparkline each;
// click one for its history chart and a histogram of its values; pin it to the dashboard.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Vitals
{
    sealed class SensorsView : Canvas
    {
        readonly Hub hub;
        public int RangeSeconds = 300;
        public event EventHandler PinsChanged;
        readonly Field search;
        readonly DarkButton reset, noDataBtn;
        public Func<HashSet<string>> Shown;     // sensors the dashboard shows (marked in the list)
        bool onlyNoData;
        int noDataCount = -1;

        static bool NoData(Sensor s) { return float.IsNaN(s.Value) && s.Text == null; }

        enum RowKind { Hardware, Type, Item }
        sealed class Row { public RowKind Kind; public string Text; public HardwareKind HwKind; public Sensor S; public int Count; public float Y, H; }

        readonly List<Row> rows = new List<Row>();
        readonly HashSet<string> collapsed = new HashSet<string>();
        int builtVersion = -1; string builtFilter = null; int builtPins = -1;
        float listHeight, scroll;
        Row hoverRow; bool hoverPin;
        public Sensor Selected;
        readonly Draw.ChartState chartState = new Draw.ChartState();
        RectangleF chartRect, closeRect, pinRect, detailRect;
        bool hoverClose, hoverPinBtn;

        float HeadH { get { return Theme.F(58); } }

        public SensorsView(Hub h)
        {
            hub = h;
            search = new Field("Search sensors", false);
            search.Box.TextChanged += delegate { scroll = 0; Invalidate(); };
            reset = new DarkButton("Reset min / max");
            reset.Click += delegate { hub.ResetMinMax(); Invalidate(); };
            noDataBtn = new DarkButton("No data");
            noDataBtn.Click += delegate
            {
                onlyNoData = !onlyNoData;
                noDataBtn.Primary = onlyNoData;
                scroll = 0; builtVersion = -1; Invalidate();
            };
            Controls.Add(search);
            Controls.Add(noDataBtn);
            Controls.Add(reset);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            search.SetBounds(Theme.S(18), Theme.S(12), Theme.S(300), Theme.S(34));
            noDataBtn.Location = new Point(search.Right + Theme.S(10), Theme.S(13));
            reset.Location = new Point((int)ListRight - reset.Width - Theme.S(4), Theme.S(13));
            base.OnLayout(e);
        }

        float DetailWidth { get { return Selected == null ? 0 : Math.Min(Theme.F(460), Width * 0.48f); } }
        float ListRight { get { return Width - Theme.F(18) - (Selected == null ? 0 : DetailWidth + Theme.F(12)); } }

        public void Select(Sensor s)
        {
            Selected = s;
            if (s != null && collapsed.Remove(s.HardwareName)) builtVersion = -1;
            PerformLayout();
            Build();
            if (s != null)
                foreach (var r in rows)
                    if (r.S == s)
                    {
                        float view = Height - HeadH - Theme.F(30);
                        if (r.Y < scroll || r.Y + r.H > scroll + view) scroll = Math.Max(0, r.Y - view / 3);
                        break;
                    }
            Invalidate();
        }

        static string TypeTitle(SensorType t)
        {
            switch (t)
            {
                case SensorType.Temperature: return "Temperatures";
                case SensorType.Clock: return "Clocks";
                case SensorType.Voltage: return "Voltages";
                case SensorType.Current: return "Currents";
                case SensorType.Fan: return "Fans";
                case SensorType.Flow: return "Flows";
                case SensorType.Control: return "Controls";
                case SensorType.Level: return "Levels";
                case SensorType.Factor: return "Factors";
                case SensorType.Data: case SensorType.SmallData: case SensorType.Bytes: return "Data";
                case SensorType.TimeSpan: return "Times";
                case SensorType.Frequency: return "Frequencies";
                case SensorType.Count: return "Counts";
                case SensorType.Timing: return "Timings";
                default: return t.ToString();
            }
        }

        void Build()
        {
            string filter = search.Text.Trim();
            int nd = 0; foreach (var x in hub.Sensors) if (NoData(x)) nd++;
            if (nd != noDataCount)
            {
                noDataCount = nd;
                noDataBtn.Text = "No data (" + nd + ")";
                if (nd == 0 && onlyNoData) { onlyNoData = false; noDataBtn.Primary = false; }
                PerformLayout();
                builtVersion = -1;
            }
            if (builtVersion == hub.Version && builtFilter == filter && builtPins == hub.Cfg.Layout.Count && !onlyNoData) return;
            builtVersion = hub.Version; builtFilter = filter; builtPins = hub.Cfg.Layout.Count;
            rows.Clear();
            string lastHw = null; Row head = null; SensorType lastType = SensorType.Other; bool typeSet = false;
            foreach (var s in hub.Sensors)
            {
                if (onlyNoData && !NoData(s)) continue;
                if (filter.Length > 0 && s.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 && (s.HardwareName ?? "").IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 && TypeTitle(s.Type).IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                if (s.HardwareName != lastHw)
                {
                    lastHw = s.HardwareName;
                    head = new Row { Kind = RowKind.Hardware, Text = s.HardwareName, HwKind = s.Kind };
                    rows.Add(head);
                    typeSet = false;
                }
                head.Count++;
                if (collapsed.Contains(s.HardwareName) && filter.Length == 0 && !onlyNoData) continue;
                if (!typeSet || s.Type != lastType)
                {
                    rows.Add(new Row { Kind = RowKind.Type, Text = TypeTitle(s.Type) });
                    lastType = s.Type; typeSet = true;
                }
                rows.Add(new Row { Kind = RowKind.Item, S = s, Text = s.Name });
            }
            float y = 0;
            foreach (var r in rows)
            {
                r.H = r.Kind == RowKind.Hardware ? Theme.F(40) : r.Kind == RowKind.Type ? Theme.F(26) : Theme.F(30);
                if (r.Kind == RowKind.Hardware && y > 0) y += Theme.F(8);
                r.Y = y;
                y += r.H;
            }
            listHeight = y;
        }

        // ---- input ----

        Row RowAt(Point p, out bool onPin)
        {
            onPin = false;
            if (p.X > ListRight || p.Y < HeadH + Theme.F(28)) return null;
            float y = p.Y - HeadH - Theme.F(28) + scroll;
            foreach (var r in rows)
                if (y >= r.Y && y < r.Y + r.H)
                {
                    onPin = r.Kind == RowKind.Item && p.X < Theme.F(18) + Theme.F(34);
                    return r;
                }
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool pin;
            var r = RowAt(e.Location, out pin);
            bool hc = closeRect.Contains(e.Location), hp = pinRect.Contains(e.Location);
            if (r != hoverRow || pin != hoverPin || hc != hoverClose || hp != hoverPinBtn) { hoverRow = r; hoverPin = pin; hoverClose = hc; hoverPinBtn = hp; Invalidate(); }
            float hx = chartRect.Contains(e.Location) ? e.X : -1;
            if (hx != chartState.HoverX) { chartState.HoverX = hx; Invalidate(Rectangle.Round(detailRect)); }
            Cursor = r != null || hc || hp ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hoverRow = null; hoverClose = hoverPinBtn = false; chartState.HoverX = -1; Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (closeRect.Contains(e.Location)) { Select(null); return; }
            if (pinRect.Contains(e.Location) && Selected != null) { TogglePin(Selected); return; }
            bool pin;
            var r = RowAt(e.Location, out pin);
            if (r == null) return;
            if (r.Kind == RowKind.Hardware)
            {
                if (!collapsed.Remove(r.Text)) collapsed.Add(r.Text);
                builtVersion = -1;
                Invalidate();
            }
            else if (r.Kind == RowKind.Item)
            {
                if (pin) TogglePin(r.S);
                else Select(r.S == Selected ? null : r.S);
            }
            base.OnMouseClick(e);
        }

        void TogglePin(Sensor s)
        {
            if (hub.Cfg.IsPinned(s.Id)) hub.Cfg.Unpin(s.Id); else hub.Cfg.Pin(s.Id);
            Invalidate();
            if (PinsChanged != null) PinsChanged(this, EventArgs.Empty);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            float view = Height - HeadH - Theme.F(28);
            float ns = Math.Max(0, Math.Min(Math.Max(0, listHeight - view + Theme.F(12)), scroll - e.Delta * Theme.F(0.6f)));
            if (ns != scroll) { scroll = ns; Invalidate(); }
            base.OnMouseWheel(e);
        }

        protected override void OnMouseEnter(EventArgs e) { if (!search.Box.Focused) Focus(); base.OnMouseEnter(e); }

        // ---- painting ----

        protected override void Render(PaintEventArgs e)
        {
            Build();
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            Draw.Setup(g);
            float left = Theme.F(18), right = ListRight;
            // right edges of the value columns, and where the sparkline sits
            float maxR = right - Theme.F(10), minR = maxR - Theme.F(92), valR = minR - Theme.F(96);
            float sparkR = valR - Theme.F(108), sparkL = sparkR - Theme.F(150);
            bool narrow = sparkL < left + Theme.F(230);
            float nameR = narrow ? valR - Theme.F(110) : sparkL - Theme.F(10);

            // column titles
            float hy = HeadH + Theme.F(6);
            var hf = Theme.Font(11.5f);
            Draw.Text(g, hub.Sensors.Count + " sensors", hf, Theme.Text3, left + Theme.F(34), hy, 0);
            if (!narrow) Draw.Text(g, "Last " + Draw.Ago(RangeSeconds), hf, Theme.Text3, sparkL, hy, 0);
            Draw.Text(g, "Value", hf, Theme.Text3, valR, hy, 2);
            Draw.Text(g, "Min", hf, Theme.Text3, minR, hy, 2);
            Draw.Text(g, "Max", hf, Theme.Text3, maxR, hy, 2);

            float listTop = HeadH + Theme.F(28);
            var clip = new RectangleF(0, listTop, right + Theme.F(4), Height - listTop);
            var st = g.Save();
            g.SetClip(clip);
            var nf = Theme.Font(13); var vf = Theme.Bold(13); var mf = Theme.Font(12.5f);
            HashSet<string> shown = null;
            try { if (Shown != null) shown = Shown(); } catch { }
            if (rows.Count == 0)
                Draw.Text(g, hub.Sensors.Count == 0 ? "Reading sensors…" : "No sensor matches “" + search.Text.Trim() + "”.", nf, Theme.Text3, left + Theme.F(34), listTop + Theme.F(10), 0);
            foreach (var r in rows)
            {
                float y = listTop + r.Y - scroll;
                if (y + r.H < listTop || y > Height) continue;
                var rr = new RectangleF(left, y, right - left, r.H);
                if (r.Kind == RowKind.Hardware)
                {
                    var box = new RectangleF(left, y + Theme.F(4), right - left, r.H - Theme.F(6));
                    Draw.FillRound(g, box, Theme.F(9), r == hoverRow ? Theme.Hover : Theme.Panel);
                    bool col = collapsed.Contains(r.Text) && search.Text.Trim().Length == 0;
                    var ic = new RectangleF(left + Theme.F(8), box.Y + (box.Height - Theme.F(18)) / 2, Theme.F(18), Theme.F(18));
                    var stt = g.Save();
                    if (col) Draw.Icon(g, "chevronright", ic, Theme.Text2); else Draw.Icon(g, "chevron", ic, Theme.Text2);
                    g.Restore(stt);
                    Draw.Dot(g, left + Theme.F(38), box.Y + box.Height / 2, Theme.F(4.5f), Draw.KindColor(r.HwKind));
                    float tw = Draw.Text(g, r.Text, Theme.Bold(13.5f), Theme.Text, left + Theme.F(50), box.Y + (box.Height - Theme.F(18)) / 2, 0);
                    Draw.Text(g, r.Count.ToString(Units.US), Theme.Font(12), Theme.Text3, left + Theme.F(60) + tw, box.Y + (box.Height - Theme.F(16)) / 2, 0);
                }
                else if (r.Kind == RowKind.Type)
                {
                    Draw.Text(g, r.Text.ToUpperInvariant(), Theme.Bold(10.5f), Theme.Text3, left + Theme.F(34), y + Theme.F(8), 0);
                }
                else
                {
                    var s = r.S;
                    bool sel = s == Selected, empty = NoData(s);
                    if (sel) Draw.FillRound(g, rr, Theme.F(7), Theme.A(Theme.Accent, 46));
                    else if (r == hoverRow) Draw.FillRound(g, rr, Theme.F(7), Theme.Panel);
                    else if (empty) Draw.FillRound(g, rr, Theme.F(7), Theme.A(Theme.Bad, 26));
                    bool pinned = hub.Cfg.IsPinned(s.Id);
                    bool onDash = !pinned && shown != null && shown.Contains(s.Id);
                    var icr = new RectangleF(left + Theme.F(9), y + Theme.F(6), Theme.F(18), Theme.F(18));
                    if (r == hoverRow && !pinned) Draw.Icon(g, "pin", icr, hoverPin ? Theme.Text : Theme.Text3);
                    else if (pinned) Draw.Icon(g, "pinned", icr, Theme.Accent);
                    else if (onDash) Draw.Icon(g, "tiles", icr, Theme.Accent);
                    float ty = y + (r.H - Theme.F(18)) / 2;
                    Draw.TextFit(g, s.Name, nf, empty ? Theme.Text2 : Theme.Text, left + Theme.F(34), ty, nameR - left - Theme.F(34), 0);
                    if (!narrow && s.Charted)
                    {
                        Color c = s.Type == SensorType.Temperature ? Theme.Heat(float.IsNaN(s.Value) ? 40 : s.Value) : Draw.KindColor(s.Kind);
                        Draw.Spark(g, new RectangleF(sparkL, y + Theme.F(5), sparkR - sparkL, r.H - Theme.F(10)), hub, s, RangeSeconds, c);
                    }
                    if (empty) Draw.Text(g, "no data", mf, Theme.Bad, valR, ty + Theme.F(0.5f), 2);
                    else Draw.Text(g, Units.Format(s), vf, Theme.Text, valR, ty, 2);
                    if (s.Charted)
                    {
                        Draw.Text(g, Units.Format(s.Type, s.Min), mf, Theme.Text2, minR, ty + Theme.F(0.5f), 2);
                        Draw.Text(g, Units.Format(s.Type, s.Max), mf, Theme.Text2, maxR, ty + Theme.F(0.5f), 2);
                    }
                }
            }
            g.Restore(st);

            // scroll bar
            float view = Height - listTop;
            if (listHeight > view)
            {
                float th = Math.Max(Theme.F(30), view * view / listHeight);
                float ty = listTop + (view - th) * Math.Min(1, scroll / Math.Max(1, listHeight - view + Theme.F(12)));
                Draw.FillRound(g, new RectangleF(right + Theme.F(4), ty, Theme.F(4), th), Theme.F(2), Theme.A(Theme.Text3, 120));
            }

            PaintDetail(g);
        }

        void PaintDetail(Graphics g)
        {
            closeRect = pinRect = chartRect = detailRect = RectangleF.Empty;
            var s = Selected;
            if (s == null) return;
            float x = Width - Theme.F(18) - DetailWidth;
            var r = new RectangleF(x, Theme.F(12), DetailWidth, Height - Theme.F(24));
            detailRect = r;
            Draw.Card(g, r, Theme.Panel);
            float px = r.X + Theme.F(20), pw = r.Width - Theme.F(40);
            float y = r.Y + Theme.F(18);

            closeRect = new RectangleF(r.Right - Theme.F(40), r.Y + Theme.F(12), Theme.F(28), Theme.F(28));
            if (hoverClose) Draw.FillRound(g, closeRect, Theme.F(6), Theme.Hover);
            Draw.Icon(g, "close", new RectangleF(closeRect.X + Theme.F(6), closeRect.Y + Theme.F(6), Theme.F(16), Theme.F(16)), Theme.Text2);

            Draw.TextFit(g, s.HardwareName, Theme.Font(12), Theme.Text3, px, y, pw - Theme.F(30), 0);
            y += Theme.F(18);
            Draw.TextFit(g, s.Name, Theme.Bold(17), Theme.Text, px, y, pw - Theme.F(30), 0);
            y += Theme.F(34);

            string num, unit;
            Units.Split(s.Type, s.Value, out num, out unit);
            if (s.Text != null) { num = s.Text; unit = ""; }
            var big = Theme.Bold(s.Text != null || s.Type == SensorType.TimeSpan ? 28 : 38);
            float w = Draw.Text(g, num, big, float.IsNaN(s.Value) ? Theme.Text3 : Theme.Text, px - Theme.F(2), y, 0);
            Draw.Text(g, unit, Theme.Font(16), Theme.Text2, px + w + Theme.F(4), y + Theme.F(24), 0);

            // pin button
            bool pinned = hub.Cfg.IsPinned(s.Id);
            string pt = pinned ? "Pinned to dashboard" : "Pin to dashboard";
            var pf = Theme.Bold(12.5f);
            float pbw = Draw.Measure(g, pt, pf).Width + Theme.F(42);
            pinRect = new RectangleF(r.Right - Theme.F(20) - pbw, y + Theme.F(12), pbw, Theme.F(32));
            Draw.FillRound(g, pinRect, Theme.F(8), pinned ? Theme.A(Theme.Accent, hoverPinBtn ? 90 : 60) : (hoverPinBtn ? Theme.Hover : Theme.Panel2));
            Draw.Icon(g, pinned ? "pinned" : "pin", new RectangleF(pinRect.X + Theme.F(10), pinRect.Y + Theme.F(7), Theme.F(18), Theme.F(18)), pinned ? Theme.Accent : Theme.Text2);
            Draw.Text(g, pt, pf, Theme.Text, pinRect.X + Theme.F(32), pinRect.Y + Theme.F(8), 0);
            y += Theme.F(64);

            if (!s.Charted)
            {
                // a counter, total, capacity or time span: the value says it all
                Draw.TextFit(g, "This reading only counts up or stays the same, so Vitals shows its value without a chart.", Theme.Font(12), Theme.Text3, px, y, pw, 0);
                return;
            }

            // lowest / average / highest since start (or the last reset)
            float cw = pw / 3;
            string[] names = { "Lowest", "Average", "Highest" };
            float[] vals = { s.Min, s.Avg, s.Max };
            for (int i = 0; i < 3; i++)
            {
                var box = new RectangleF(px + i * cw + (i > 0 ? Theme.F(4) : 0), y, cw - Theme.F(4), Theme.F(54));
                Draw.FillRound(g, box, Theme.F(8), Theme.Panel2);
                Draw.Text(g, names[i], Theme.Font(11.5f), Theme.Text3, box.X + Theme.F(12), box.Y + Theme.F(8), 0);
                Draw.TextFit(g, Units.Format(s.Type, vals[i]), Theme.Bold(15), Theme.Text, box.X + Theme.F(12), box.Y + Theme.F(25), box.Width - Theme.F(20), 0);
            }
            y += Theme.F(62);
            Draw.Text(g, "Since Vitals started or since Reset min / max.", Theme.Font(11), Theme.Text3, px, y, 0);
            y += Theme.F(30);

            Color c = s.Type == SensorType.Temperature ? Theme.CpuTemp : Draw.KindColor(s.Kind);
            float remaining = r.Bottom - Theme.F(16) - y;
            float chH = Math.Max(Theme.F(120), remaining * 0.56f);
            Draw.Text(g, "History, last " + Draw.Ago(RangeSeconds), Theme.Bold(13), Theme.Text, px, y, 0);
            y += Theme.F(22);
            chartRect = new RectangleF(px, y, pw, chH - Theme.F(22));
            var list = new List<Series> { new Series(s, c, 0, s.Name) };
            Draw.Chart(g, chartRect, hub, list, RangeSeconds, chartState, false);
            y += chH - Theme.F(10);

            float hh = r.Bottom - Theme.F(18) - y - Theme.F(24);
            if (hh > Theme.F(60))
            {
                Draw.Text(g, "Time at each value, last " + Draw.Ago(RangeSeconds), Theme.Bold(13), Theme.Text, px, y, 0);
                y += Theme.F(26);
                Draw.Histogram(g, new RectangleF(px, y, pw, hh), hub, s, RangeSeconds, c);
            }
        }
    }
}
