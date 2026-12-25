// Vitals - drawing: gauges, history charts, sparklines, bars and histograms (GDI+, anti-aliased).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace Vitals
{
    sealed class Series
    {
        public Sensor S;
        public Color Color;
        public int Axis;        // 0 = left scale, 1 = right scale
        public bool Fill = true;
        public string Label;
        public Series(Sensor s, Color c, int axis, string label) { S = s; Color = c; Axis = axis; Label = label; }
    }

    static class Draw
    {
        public static void Setup(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        }

        static readonly StringFormat Typo = MakeTypo();
        static StringFormat MakeTypo()
        {
            var f = (StringFormat)StringFormat.GenericTypographic.Clone();
            f.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
            f.Trimming = StringTrimming.None;
            return f;
        }

        public static SizeF Measure(Graphics g, string s, Font f) { return string.IsNullOrEmpty(s) ? SizeF.Empty : g.MeasureString(s, f, PointF.Empty, Typo); }

        /// <summary>Text at x,y; align 0 = left, 1 = center, 2 = right of x. y is the top of the line.</summary>
        public static float Text(Graphics g, string s, Font f, Color c, float x, float y, int align)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            var sz = Measure(g, s, f);
            if (align == 1) x -= sz.Width / 2; else if (align == 2) x -= sz.Width;
            using (var b = new SolidBrush(c)) g.DrawString(s, f, b, x, y, Typo);
            return sz.Width;
        }

        /// <summary>Text cut with "…" to fit maxWidth.</summary>
        public static void TextFit(Graphics g, string s, Font f, Color c, float x, float y, float maxWidth, int align)
        {
            if (string.IsNullOrEmpty(s) || maxWidth <= 4) return;
            if (Measure(g, s, f).Width > maxWidth)
            {
                int lo = 0, hi = s.Length;
                while (lo < hi) { int mid = (lo + hi + 1) / 2; if (Measure(g, s.Substring(0, mid) + "…", f).Width <= maxWidth) lo = mid; else hi = mid - 1; }
                s = s.Substring(0, lo).TrimEnd() + "…";
            }
            Text(g, s, f, c, x, y, align);
        }

        public static void Card(Graphics g, RectangleF r, Color fill)
        {
            using (var p = Theme.Round(r, Theme.F(12)))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                using (var pen = new Pen(Theme.Border, 1)) g.DrawPath(pen, p);
            }
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Color c)
        {
            using (var p = Theme.Round(r, radius)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        public static void Dot(Graphics g, float cx, float cy, float rad, Color c)
        {
            using (var b = new SolidBrush(c)) g.FillEllipse(b, cx - rad, cy - rad, rad * 2, rad * 2);
        }

        // ---- radial gauge ----

        /// <summary>270° gauge. frac 0..1 (NaN = no value). colorAt gives the arc's color along its length.</summary>
        public static void Gauge(Graphics g, RectangleF box, float frac, Func<float, Color> colorAt, string number, string unit, string label, string sub)
        {
            float size = GaugeSize(g, box, label, sub);
            float thick = Math.Max(Theme.F(6), size * 0.075f);
            var arc = new RectangleF(box.X + (box.Width - size) / 2 + thick / 2 + Theme.F(4), box.Y + thick / 2 + Theme.F(4), size - thick - Theme.F(8), size - thick - Theme.F(8));
            float cx = arc.X + arc.Width / 2, cy = arc.Y + arc.Height / 2;

            using (var pen = new Pen(Theme.Panel2, thick) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(pen, arc, 135, 270);

            // ticks at every 10 %
            float rOut = arc.Width / 2 - thick / 2 - Theme.F(5), rIn = rOut - Theme.F(4);
            using (var tp = new Pen(Theme.A(Theme.Text3, 140), Math.Max(1f, Theme.F(1.2f))))
                for (int i = 0; i <= 10; i++)
                {
                    double a = (135 + 27 * i) * Math.PI / 180;
                    float ri = i % 5 == 0 ? rIn - Theme.F(3) : rIn;
                    g.DrawLine(tp, cx + (float)Math.Cos(a) * ri, cy + (float)Math.Sin(a) * ri, cx + (float)Math.Cos(a) * rOut, cy + (float)Math.Sin(a) * rOut);
                }

            if (!float.IsNaN(frac))
            {
                float f = Math.Max(0, Math.Min(1, frac));
                float sweep = 270 * f;
                if (sweep > 0.3f)
                {
                    // soft glow under the arc, then the arc in short pieces so its color can change along the way
                    Color end = colorAt(f);
                    using (var glow = new Pen(Theme.A(end, 38), thick * 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawArc(glow, arc, 135, sweep);
                    int pieces = Math.Max(1, (int)(sweep / 4));
                    float step = sweep / pieces;
                    for (int i = 0; i < pieces; i++)
                    {
                        float t = (i + 0.5f) / pieces * f;
                        using (var pen = new Pen(colorAt(t), thick))
                        {
                            pen.StartCap = i == 0 ? LineCap.Round : LineCap.Flat;
                            pen.EndCap = i == pieces - 1 ? LineCap.Round : LineCap.Flat;
                            g.DrawArc(pen, arc, 135 + i * step, step + (i == pieces - 1 ? 0 : 0.6f));
                        }
                    }
                    // end marker
                    double ea = (135 + sweep) * Math.PI / 180;
                    float rr = arc.Width / 2;
                    Dot(g, cx + (float)Math.Cos(ea) * rr, cy + (float)Math.Sin(ea) * rr, thick * 0.28f, Color.FromArgb(235, 255, 255, 255));
                }
            }

            // number + unit in the middle
            var big = Theme.Bold(Math.Max(14, size / Theme.K * 0.2f));
            var small = Theme.Font(Math.Max(10, size / Theme.K * 0.085f));
            var nsz = Measure(g, number, big);
            var usz = Measure(g, unit, small);
            float total = nsz.Width + (unit.Length > 0 ? Theme.F(3) + usz.Width : 0);
            float tx = cx - total / 2, ty = cy - nsz.Height / 2 - Theme.F(2);
            Text(g, number, big, float.IsNaN(frac) ? Theme.Text3 : Theme.Text, tx, ty, 0);
            if (unit.Length > 0) Text(g, unit, small, Theme.Text2, tx + nsz.Width + Theme.F(3), ty + nsz.Height - usz.Height - nsz.Height * 0.12f, 0);

            // label in the gap at the bottom, the min / max line under it
            var lf = Theme.Bold(Math.Max(10.5f, Math.Min(14, size / Theme.K * 0.075f)));
            float ly = cy + arc.Height * 0.36f;
            TextFit(g, label, lf, Theme.Text, cx, ly, arc.Width * 0.8f, 1);
            if (!string.IsNullOrEmpty(sub))
                TextFit(g, sub, Theme.Font(Math.Max(9.5f, Math.Min(12, size / Theme.K * 0.06f))), Theme.Text3, cx, ly + Measure(g, "Ag", lf).Height + Theme.F(1), arc.Width, 1);
        }

        /// <summary>Where the gauge's last line of text ends for a dial of this size.</summary>
        public static float GaugeBottom(Graphics g, RectangleF box, float size, string sub)
        {
            float thick = Math.Max(Theme.F(6), size * 0.075f);
            float arcH = size - thick - Theme.F(8);
            float cy = box.Y + thick / 2 + Theme.F(4) + arcH / 2;
            var lf = Theme.Bold(Math.Max(10.5f, Math.Min(14, size / Theme.K * 0.075f)));
            float bottom = cy + arcH * 0.36f + Measure(g, "Ag", lf).Height;
            if (!string.IsNullOrEmpty(sub)) bottom += Theme.F(1) + Measure(g, "Ag", Theme.Font(Math.Max(9.5f, Math.Min(12, size / Theme.K * 0.06f)))).Height;
            return bottom;
        }

        /// <summary>The dial's size: as big as the box allows, then smaller until its name and min / max line fit above the
        /// box's bottom, whatever the box's proportions.</summary>
        public static float GaugeSize(Graphics g, RectangleF box, string label, string sub)
        {
            float size = Math.Min(box.Width, box.Height * 1.08f);
            for (int i = 0; i < 30 && size > Theme.F(40) && GaugeBottom(g, box, size, sub) > box.Bottom; i++) size *= 0.96f;
            return size;
        }

        // ---- history chart ----

        public sealed class ChartState { public float HoverX = -1; }

        sealed class Scale { public float Lo, Hi; public SensorType Type; public bool Used; }

        static float Nice(float v)
        {
            if (v <= 0 || float.IsNaN(v)) return 1;
            double e = Math.Pow(10, Math.Floor(Math.Log10(v)));
            double m = v / e;
            // tops whose quarters are round numbers (the chart draws four grid lines)
            double n = m <= 1 ? 1 : m <= 1.2 ? 1.2 : m <= 1.6 ? 1.6 : m <= 2 ? 2 : m <= 2.4 ? 2.4 : m <= 3.2 ? 3.2 : m <= 4 ? 4 : m <= 6 ? 6 : m <= 8 ? 8 : 10;
            return (float)(n * e);
        }

        static float NiceBytes(float v)
        {
            if (v <= 1024) return 1024;
            double p = 1;
            while (v / p >= 1024) p *= 1024;
            return (float)(Nice((float)(v / p)) * p);
        }

        static void ScaleFor(Scale s, Hub hub, List<Series> list, int axis, double seconds)
        {
            float lo = float.NaN, hi = float.NaN;
            foreach (var se in list)
            {
                if (se.Axis != axis || se.S == null) continue;
                if (!s.Used) { s.Type = se.S.Type; s.Used = true; }
                double now = hub.Times[hub.Head];
                for (int k = 0; k < hub.Count; k++)
                {
                    int i = hub.Slot(k);
                    if (now - hub.Times[i] > seconds) break;
                    float v = se.S.Hist[i];
                    if (float.IsNaN(v)) continue;
                    v = Units.Display(se.S.Type, v);
                    if (float.IsNaN(lo) || v < lo) lo = v;
                    if (float.IsNaN(hi) || v > hi) hi = v;
                }
            }
            if (!s.Used) return;
            switch (s.Type)
            {
                case SensorType.Load: case SensorType.Control: case SensorType.Level: case SensorType.Humidity:
                    s.Lo = 0; s.Hi = 100; break;
                case SensorType.Temperature:
                    if (float.IsNaN(lo)) { lo = 30; hi = 60; }
                    s.Lo = (float)Math.Floor((lo - 4) / 10) * 10;
                    s.Hi = (float)Math.Ceiling((hi + 4) / 10) * 10;
                    // a span that splits into four round steps (5, 10, 15 … degrees)
                    s.Hi = s.Lo + (float)Math.Max(20, Math.Ceiling((s.Hi - s.Lo) / 20) * 20);
                    break;
                case SensorType.Throughput: case SensorType.Bytes:
                    s.Lo = 0; s.Hi = NiceBytes(float.IsNaN(hi) ? 0 : hi * 1.08f); break;
                default:
                    {
                        // a floor keeps an idle chart readable (0.03 W steps would all show as 0.0)
                        float floor = s.Type == SensorType.Power ? 5 : s.Type == SensorType.Clock ? 1000 : s.Type == SensorType.Fan ? 1000 : 0;
                        s.Lo = 0; s.Hi = Nice(Math.Max(floor, float.IsNaN(hi) ? 1 : hi * 1.08f)); break;
                    }
            }
        }

        static string AxisLabel(SensorType t, float v)
        {
            switch (t)
            {
                case SensorType.Load: case SensorType.Control: case SensorType.Level: case SensorType.Humidity: return v.ToString("0", Units.US) + "%";
                case SensorType.Temperature: return v.ToString("0", Units.US) + "°";
                case SensorType.Throughput: { string n, u; Units.Bytes(v, out n, out u); return n + " " + u + "/s"; }
                case SensorType.Bytes: { string n, u; Units.Bytes(v, out n, out u); return n + " " + u; }
                default: { string n, u; Units.Split(t, t == SensorType.Temperature ? v : v, out n, out u); return n; }
            }
        }

        /// <summary>Line + area chart of the last <paramref name="seconds"/> of history, one or two value scales.</summary>
        public static void Chart(Graphics g, RectangleF r, Hub hub, List<Series> list, double seconds, ChartState st, bool legend)
        {
            if (hub.Count == 0 || list.Count == 0) return;
            var sL = new Scale(); var sR = new Scale();
            ScaleFor(sL, hub, list, 0, seconds);
            ScaleFor(sR, hub, list, 1, seconds);
            var axisFont = Theme.Font(10.5f);
            float labelW = Theme.F(4);
            if (sL.Used) labelW = Math.Max(Measure(g, AxisLabel(sL.Type, sL.Hi), axisFont).Width, Measure(g, AxisLabel(sL.Type, sL.Lo), axisFont).Width) + Theme.F(8);
            float labelWR = sR.Used ? Math.Max(Measure(g, AxisLabel(sR.Type, sR.Hi), axisFont).Width, Measure(g, AxisLabel(sR.Type, sR.Lo), axisFont).Width) + Theme.F(8) : Theme.F(4);
            float top = r.Y + (legend ? Theme.F(26) : Theme.F(6));
            var plot = new RectangleF(r.X + labelW, top, r.Width - labelW - labelWR, r.Bottom - top - Theme.F(18));
            if (plot.Width < 20 || plot.Height < 20) return;

            // grid + scale labels
            using (var gp = new Pen(Theme.Grid, 1) { DashStyle = DashStyle.Custom, DashPattern = new float[] { 2, 3 } })
                for (int i = 0; i <= 4; i++)
                {
                    float y = plot.Bottom - plot.Height * i / 4f;
                    g.DrawLine(gp, plot.X, y, plot.Right, y);
                    float th = Measure(g, "0", axisFont).Height;
                    if (sL.Used) Text(g, AxisLabel(sL.Type, sL.Lo + (sL.Hi - sL.Lo) * i / 4f), axisFont, Theme.Text3, plot.X - Theme.F(6), y - th / 2, 2);
                    if (sR.Used) Text(g, AxisLabel(sR.Type, sR.Lo + (sR.Hi - sR.Lo) * i / 4f), axisFont, Theme.Text3, plot.Right + Theme.F(6), y - th / 2, 0);
                }
            // time labels
            Text(g, "-" + Ago(seconds), axisFont, Theme.Text3, plot.X, plot.Bottom + Theme.F(3), 0);
            Text(g, "-" + Ago(seconds / 2), axisFont, Theme.Text3, plot.X + plot.Width / 2, plot.Bottom + Theme.F(3), 1);
            Text(g, "now", axisFont, Theme.Text3, plot.Right, plot.Bottom + Theme.F(3), 2);

            double now = hub.Times[hub.Head];
            var oldClip = g.Clip;
            g.SetClip(new RectangleF(plot.X - 1, plot.Y - Theme.F(3), plot.Width + 2, plot.Height + Theme.F(4)));
            foreach (var se in list)
            {
                if (se.S == null) continue;
                var sc = se.Axis == 0 ? sL : sR;
                var segs = Points(hub, se.S, plot, sc.Lo, sc.Hi, seconds, now);
                foreach (var pts in segs)
                {
                    if (pts.Count < 2) continue;
                    var arr = pts.ToArray();
                    if (se.Fill)
                    {
                        using (var path = new GraphicsPath())
                        {
                            path.AddLines(arr);
                            path.AddLine(arr[arr.Length - 1].X, plot.Bottom, arr[0].X, plot.Bottom);
                            path.CloseFigure();
                            using (var lb = new LinearGradientBrush(new PointF(0, plot.Y - 1), new PointF(0, plot.Bottom + 1), Theme.A(se.Color, 80), Theme.A(se.Color, 4)))
                                g.FillPath(lb, path);
                        }
                    }
                    using (var pen = new Pen(se.Color, Theme.F(1.7f)) { LineJoin = LineJoin.Round })
                        g.DrawLines(pen, arr);
                }
            }
            g.Clip = oldClip;

            // legend: dot, name, current value
            if (legend)
            {
                float lx = r.X + Theme.F(2);
                var lf = Theme.Font(12);
                var vf = Theme.Bold(12);
                foreach (var se in list)
                {
                    if (se.S == null) continue;
                    if (lx > r.Right - Theme.F(60)) break;
                    Dot(g, lx + Theme.F(4), r.Y + Theme.F(9), Theme.F(3.5f), se.Color);
                    lx += Theme.F(12);
                    lx += Text(g, se.Label, lf, Theme.Text2, lx, r.Y + Theme.F(1), 0) + Theme.F(5);
                    lx += Text(g, Units.Format(se.S.Type, se.S.Value), vf, Theme.Text, lx, r.Y + Theme.F(1), 0) + Theme.F(16);
                }
            }

            // hover read-out
            if (st != null && st.HoverX >= plot.X && st.HoverX <= plot.Right)
            {
                double tAt = now - (plot.Right - st.HoverX) / plot.Width * seconds;
                int best = -1; double bd = double.MaxValue;
                for (int k = 0; k < hub.Count; k++)
                {
                    int i = hub.Slot(k);
                    double d = Math.Abs(hub.Times[i] - tAt);
                    if (d < bd) { bd = d; best = i; }
                    if (now - hub.Times[i] > seconds) break;
                }
                if (best >= 0)
                {
                    float x = plot.Right - (float)((now - hub.Times[best]) / seconds * plot.Width);
                    using (var hp = new Pen(Theme.A(Theme.Text, 70), 1)) g.DrawLine(hp, x, plot.Y, x, plot.Bottom);
                    var lines = new List<KeyValuePair<Series, string>>();
                    foreach (var se in list)
                    {
                        if (se.S == null) continue;
                        var sc = se.Axis == 0 ? sL : sR;
                        float v = se.S.Hist[best];
                        if (!float.IsNaN(v))
                        {
                            float yv = Y(Units.Display(se.S.Type, v), plot, sc.Lo, sc.Hi);
                            Dot(g, x, yv, Theme.F(3.5f), se.Color);
                        }
                        lines.Add(new KeyValuePair<Series, string>(se, Units.Format(se.S.Type, v)));
                    }
                    var tf = Theme.Font(11.5f); var tb = Theme.Bold(11.5f);
                    string head = (now - hub.Times[best]) < 0.5 ? "now" : Ago(now - hub.Times[best]) + " ago";
                    float w = Measure(g, head, tf).Width, lh = Measure(g, "Ag", tf).Height + Theme.F(2);
                    foreach (var l in lines) w = Math.Max(w, Theme.F(14) + Measure(g, l.Key.Label + "  ", tf).Width + Measure(g, l.Value, tb).Width);
                    var box = new RectangleF(x + Theme.F(10), plot.Y + Theme.F(4), w + Theme.F(16), lh * (lines.Count + 1) + Theme.F(10));
                    if (box.Right > r.Right) box.X = x - Theme.F(10) - box.Width;
                    FillRound(g, box, Theme.F(7), Theme.A(Theme.Bg, 235));
                    using (var p = Theme.Round(box, Theme.F(7))) using (var bp = new Pen(Theme.Border)) g.DrawPath(bp, p);
                    float yy = box.Y + Theme.F(5);
                    Text(g, head, tf, Theme.Text3, box.X + Theme.F(8), yy, 0);
                    foreach (var l in lines)
                    {
                        yy += lh;
                        Dot(g, box.X + Theme.F(12), yy + lh / 2 - Theme.F(1), Theme.F(3.2f), l.Key.Color);
                        float tx = box.X + Theme.F(22);
                        tx += Text(g, l.Key.Label + "  ", tf, Theme.Text2, tx, yy, 0);
                        Text(g, l.Value, tb, Theme.Text, tx, yy, 0);
                    }
                }
            }
        }

        static float Y(float v, RectangleF plot, float lo, float hi)
        {
            float f = hi > lo ? (v - lo) / (hi - lo) : 0;
            return plot.Bottom - Math.Max(-0.02f, Math.Min(1.02f, f)) * plot.Height;
        }

        /// <summary>Screen points, newest at the right; one point per pixel column (averaged), gaps where there's no value.</summary>
        static List<List<PointF>> Points(Hub hub, Sensor s, RectangleF plot, float lo, float hi, double seconds, double now)
        {
            var segs = new List<List<PointF>>();
            List<PointF> cur = null;
            int col = int.MinValue; double acc = 0; int n = 0; float colX = 0;
            for (int k = 0; k < hub.Count; k++)
            {
                int i = hub.Slot(k);
                double age = now - hub.Times[i];
                if (age > seconds * 1.02) break;
                float x = plot.Right - (float)(age / seconds * plot.Width);
                float v = s.Hist[i];
                int c = (int)Math.Floor(x);
                if (c != col && n > 0)
                {
                    cur.Add(new PointF(colX, Y(Units.Display(s.Type, (float)(acc / n)), plot, lo, hi)));
                    acc = 0; n = 0;
                }
                col = c;
                if (float.IsNaN(v))
                {
                    // a gap: finish the column so far, then start a new line after it
                    if (n > 0 && cur != null) cur.Add(new PointF(colX, Y(Units.Display(s.Type, (float)(acc / n)), plot, lo, hi)));
                    acc = 0; n = 0; cur = null;
                    continue;
                }
                if (cur == null) { cur = new List<PointF>(); segs.Add(cur); }
                acc += v; n++; colX = x;
            }
            if (n > 0 && cur != null) cur.Add(new PointF(colX, Y(Units.Display(s.Type, (float)(acc / n)), plot, lo, hi)));
            foreach (var l in segs) l.Reverse();
            return segs;
        }

        public static string Ago(double seconds)
        {
            if (seconds >= 3600) return (seconds / 3600).ToString(seconds % 3600 < 1 ? "0" : "0.#", Units.US) + " h";
            if (seconds >= 60) return (seconds / 60).ToString(seconds % 60 < 1 ? "0" : "0.#", Units.US) + " min";
            return Math.Round(seconds).ToString(Units.US) + " s";
        }

        // ---- small pieces ----

        public static void Spark(Graphics g, RectangleF r, Hub hub, Sensor s, double seconds, Color c)
        {
            if (s == null || hub.Count < 2) return;
            float lo = float.NaN, hi = float.NaN;
            double now = hub.Times[hub.Head];
            for (int k = 0; k < hub.Count; k++)
            {
                int i = hub.Slot(k);
                if (now - hub.Times[i] > seconds) break;
                float v = s.Hist[i];
                if (float.IsNaN(v)) continue;
                if (float.IsNaN(lo) || v < lo) lo = v;
                if (float.IsNaN(hi) || v > hi) hi = v;
            }
            if (float.IsNaN(lo)) return;
            if (s.Type == SensorType.Load || s.Type == SensorType.Control || s.Type == SensorType.Level) { lo = 0; hi = Math.Max(hi, 100); }
            else if (hi - lo < 1e-3f) { lo -= 1; hi += 1; }
            else { float pad = (hi - lo) * 0.12f; lo -= pad; hi += pad; }
            if (s.Type == SensorType.Throughput || s.Type == SensorType.Fan || s.Type == SensorType.Power) lo = Math.Max(0, lo);
            var segs = Points(hub, s, r, Units.Display(s.Type, lo), Units.Display(s.Type, hi), seconds, now);
            foreach (var pts in segs)
            {
                if (pts.Count < 2) continue;
                var arr = pts.ToArray();
                using (var path = new GraphicsPath())
                {
                    path.AddLines(arr);
                    path.AddLine(arr[arr.Length - 1].X, r.Bottom, arr[0].X, r.Bottom);
                    path.CloseFigure();
                    using (var b = new SolidBrush(Theme.A(c, 34))) g.FillPath(b, path);
                }
                using (var pen = new Pen(c, Theme.F(1.3f)) { LineJoin = LineJoin.Round }) g.DrawLines(pen, arr);
            }
        }

        /// <summary>Horizontal bar 0..1.</summary>
        public static void Bar(Graphics g, RectangleF r, float frac, Color c)
        {
            FillRound(g, r, r.Height / 2, Theme.Panel2);
            if (float.IsNaN(frac) || frac <= 0) return;
            var f = new RectangleF(r.X, r.Y, Math.Max(r.Height, r.Width * Math.Min(1, frac)), r.Height);
            FillRound(g, f, r.Height / 2, c);
        }

        /// <summary>How long the sensor spent at each value over the last <paramref name="seconds"/>.</summary>
        public static void Histogram(Graphics g, RectangleF r, Hub hub, Sensor s, double seconds, Color c)
        {
            if (s == null || hub.Count == 0) return;
            var vals = new List<float>();
            double now = hub.Times[hub.Head];
            for (int k = 0; k < hub.Count; k++)
            {
                int i = hub.Slot(k);
                if (now - hub.Times[i] > seconds) break;
                if (!float.IsNaN(s.Hist[i])) vals.Add(Units.Display(s.Type, s.Hist[i]));
            }
            var lf = Theme.Font(10.5f);
            if (vals.Count == 0) { Text(g, "No values yet", lf, Theme.Text3, r.X + r.Width / 2, r.Y + r.Height / 2 - Theme.F(7), 1); return; }
            int bins = Math.Max(6, Math.Min(32, (int)(r.Width / Theme.F(14))));
            float lo, hi;
            var counts = Bins(vals, bins, out lo, out hi);
            if (counts == null) { Text(g, "No values yet", lf, Theme.Text3, r.X + r.Width / 2, r.Y + r.Height / 2 - Theme.F(7), 1); return; }
            int max = 1; foreach (var n in counts) max = Math.Max(max, n);
            var plot = new RectangleF(r.X, r.Y, r.Width, r.Height - Theme.F(18));
            float bw = plot.Width / bins;
            for (int b = 0; b < bins; b++)
            {
                float h = plot.Height * counts[b] / max;
                if (counts[b] == 0) continue;
                var br = new RectangleF(plot.X + b * bw + Theme.F(1), plot.Bottom - h, bw - Theme.F(2), h);
                float mid = lo + (hi - lo) * (b + 0.5f) / bins;
                Color bc = s.Type == SensorType.Temperature ? Theme.Heat(Units.Fahrenheit ? (mid - 32) * 5 / 9 : mid) : c;
                using (var lb = new LinearGradientBrush(new PointF(0, br.Y - 1), new PointF(0, br.Bottom + 1), bc, Theme.A(bc, 90)))
                using (var p = Theme.Round(br, Theme.F(3))) g.FillPath(lb, p);
            }
            using (var bp = new Pen(Theme.Grid)) g.DrawLine(bp, plot.X, plot.Bottom + 0.5f, plot.Right, plot.Bottom + 0.5f);
            Text(g, Units.Format(s.Type, Units.Fahrenheit && s.Type == SensorType.Temperature ? (lo - 32) * 5 / 9 : lo), lf, Theme.Text3, plot.X, plot.Bottom + Theme.F(3), 0);
            Text(g, Units.Format(s.Type, Units.Fahrenheit && s.Type == SensorType.Temperature ? (hi - 32) * 5 / 9 : hi), lf, Theme.Text3, plot.Right, plot.Bottom + Theme.F(3), 2);
        }

        /// <summary>Counts values into <paramref name="bins"/> equal ranges between the lowest and highest. Skips NaN and
        /// infinity; all-equal values land in the middle bin. Null when there's no usable value.</summary>
        public static int[] Bins(List<float> vals, int bins, out float lo, out float hi)
        {
            lo = float.NaN; hi = float.NaN;
            if (bins < 1) bins = 1;
            double l = double.MaxValue, h = double.MinValue; int n = 0;
            foreach (var v in vals)
            {
                if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                if (v < l) l = v;
                if (v > h) h = v;
                n++;
            }
            if (n == 0) return null;
            if (h - l < 1e-6 * Math.Max(1, Math.Abs(l))) { double pad = Math.Max(0.5, Math.Abs(l) * 0.01); l -= pad; h += pad; }
            var counts = new int[bins];
            double span = h - l;
            foreach (var v in vals)
            {
                if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                double f = (v - l) / span * bins;
                int i = double.IsNaN(f) ? 0 : (int)Math.Max(0, Math.Min(bins - 1, Math.Floor(f)));
                counts[i]++;
            }
            lo = (float)l; hi = (float)h;
            return counts;
        }

        // ---- icons (simple vector shapes) ----

        public static void Icon(Graphics g, string name, RectangleF r, Color c)
        {
            float w = Math.Max(1f, Theme.F(1.6f));
            using (var pen = new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var br = new SolidBrush(c))
            {
                float x = r.X, y = r.Y, s = Math.Min(r.Width, r.Height);
                switch (name)
                {
                    case "pin":
                        {
                            // map pin outline
                            using (var p = new GraphicsPath())
                            {
                                p.AddArc(x + s * 0.22f, y + s * 0.08f, s * 0.56f, s * 0.56f, 150, 240);
                                p.AddLine(x + s * 0.74f, y + s * 0.5f, x + s * 0.5f, y + s * 0.92f);
                                p.AddLine(x + s * 0.5f, y + s * 0.92f, x + s * 0.26f, y + s * 0.5f);
                                p.CloseFigure();
                                g.DrawPath(pen, p);
                            }
                            g.DrawEllipse(pen, x + s * 0.41f, y + s * 0.27f, s * 0.18f, s * 0.18f);
                            break;
                        }
                    case "pinned":
                        {
                            using (var p = new GraphicsPath())
                            {
                                p.AddArc(x + s * 0.22f, y + s * 0.08f, s * 0.56f, s * 0.56f, 150, 240);
                                p.AddLine(x + s * 0.74f, y + s * 0.5f, x + s * 0.5f, y + s * 0.92f);
                                p.AddLine(x + s * 0.5f, y + s * 0.92f, x + s * 0.26f, y + s * 0.5f);
                                p.CloseFigure();
                                g.FillPath(br, p);
                            }
                            using (var b2 = new SolidBrush(Theme.Panel)) g.FillEllipse(b2, x + s * 0.41f, y + s * 0.27f, s * 0.18f, s * 0.18f);
                            break;
                        }
                    case "close":
                        g.DrawLine(pen, x + s * 0.25f, y + s * 0.25f, x + s * 0.75f, y + s * 0.75f);
                        g.DrawLine(pen, x + s * 0.75f, y + s * 0.25f, x + s * 0.25f, y + s * 0.75f);
                        break;
                    case "chevron":
                        g.DrawLines(pen, new[] { new PointF(x + s * 0.3f, y + s * 0.38f), new PointF(x + s * 0.5f, y + s * 0.6f), new PointF(x + s * 0.7f, y + s * 0.38f) });
                        break;
                    case "chevronright":
                        g.DrawLines(pen, new[] { new PointF(x + s * 0.4f, y + s * 0.28f), new PointF(x + s * 0.62f, y + s * 0.5f), new PointF(x + s * 0.4f, y + s * 0.72f) });
                        break;
                    case "search":
                        g.DrawEllipse(pen, x + s * 0.18f, y + s * 0.18f, s * 0.48f, s * 0.48f);
                        g.DrawLine(pen, x + s * 0.58f, y + s * 0.58f, x + s * 0.82f, y + s * 0.82f);
                        break;
                    case "cog":
                        {
                            // a gear: 8 teeth around a ring, with a hole
                            float cx = x + s / 2, cyy = y + s / 2, ro = s * 0.46f, ri = s * 0.33f;
                            using (var p = new GraphicsPath())
                            {
                                var pts = new List<PointF>();
                                for (int i = 0; i < 8; i++)
                                {
                                    double a0 = (i * 45 - 11) * Math.PI / 180, a1 = (i * 45 + 11) * Math.PI / 180;
                                    double b0 = (i * 45 + 22.5 - 14) * Math.PI / 180, b1 = (i * 45 + 22.5 + 14) * Math.PI / 180;
                                    pts.Add(new PointF(cx + ro * (float)Math.Cos(a0), cyy + ro * (float)Math.Sin(a0)));
                                    pts.Add(new PointF(cx + ro * (float)Math.Cos(a1), cyy + ro * (float)Math.Sin(a1)));
                                    pts.Add(new PointF(cx + ri * (float)Math.Cos(b0), cyy + ri * (float)Math.Sin(b0)));
                                    pts.Add(new PointF(cx + ri * (float)Math.Cos(b1), cyy + ri * (float)Math.Sin(b1)));
                                }
                                p.AddPolygon(pts.ToArray());
                                g.DrawPath(pen, p);
                            }
                            g.DrawEllipse(pen, cx - s * 0.13f, cyy - s * 0.13f, s * 0.26f, s * 0.26f);
                            break;
                        }
                    case "tiles":
                        {
                            // four small tiles: shown on the dashboard
                            float q = s * 0.3f, o1 = s * 0.17f, o2 = s * 0.53f;
                            foreach (var px in new[] { o1, o2 }) foreach (var py in new[] { o1, o2 })
                                    FillRound(g, new RectangleF(x + px, y + py, q, q), s * 0.06f, c);
                            break;
                        }
                    case "pulse":
                        g.DrawLines(pen, new[] { new PointF(x + s * 0.05f, y + s * 0.55f), new PointF(x + s * 0.3f, y + s * 0.55f), new PointF(x + s * 0.42f, y + s * 0.2f),
                                                 new PointF(x + s * 0.58f, y + s * 0.88f), new PointF(x + s * 0.7f, y + s * 0.55f), new PointF(x + s * 0.95f, y + s * 0.55f) });
                        break;
                }
            }
        }

        public static Color KindColor(HardwareKind k)
        {
            switch (k)
            {
                case HardwareKind.Cpu: return Theme.Cpu;
                case HardwareKind.Gpu: return Theme.Gpu;
                case HardwareKind.Memory: return Theme.Mem;
                case HardwareKind.Storage: return Theme.DiskRead;
                case HardwareKind.Network: return Theme.NetDown;
                case HardwareKind.Motherboard: case HardwareKind.SuperIO: case HardwareKind.EmbeddedController: return Theme.CpuTemp;
                case HardwareKind.Battery: case HardwareKind.Psu: return Theme.Power;
                case HardwareKind.Cooler: return Theme.C(0x5EEAD4);
                default: return Theme.Text3;
            }
        }
    }
}
