// Vitals - colors, fonts and sizes (dark theme).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Vitals
{
    static class Theme
    {
        public static float K = 1f;     // DPI scale (1 = 96 dpi)
        public static int S(float px) { return (int)Math.Round(px * K); }
        public static float F(float px) { return px * K; }

        public static readonly Color Bg = C(0x0E1014), Panel = C(0x161920), Panel2 = C(0x1D2129), Hover = C(0x232833),
            Border = C(0x252A34), Grid = C(0x232733), Text = C(0xE9ECF2), Text2 = C(0x9BA3B1), Text3 = C(0x687183),
            Accent = C(0x4C8DFF), Good = C(0x34D399), Warn = C(0xF5B544), Bad = C(0xF45B69);

        // chart colors
        public static readonly Color Cpu = C(0x4C8DFF), CpuTemp = C(0xFF8A4C), Gpu = C(0x9B6BFF), GpuTemp = C(0xFF5C93),
            Mem = C(0x2EC4B6), NetDown = C(0x38BDF8), NetUp = C(0xF5B544), DiskRead = C(0x34D399), DiskWrite = C(0xF45B69), Power = C(0xF5D90A);

        public static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
        public static Color A(Color c, int alpha) { return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c.R, c.G, c.B); }

        public static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        static readonly Color[] heat = { C(0x34D399), C(0xA3D94B), C(0xF5B544), C(0xFF7A45), C(0xF45B69) };
        static readonly Color[] cool = { C(0x38BDF8), C(0x4C8DFF), C(0x7C6BFF), C(0xB45CFF), C(0xF45B93) };

        static Color Ramp(Color[] stops, float t)
        {
            t = Math.Max(0, Math.Min(1, t)) * (stops.Length - 1);
            int i = Math.Min(stops.Length - 2, (int)t);
            return Mix(stops[i], stops[i + 1], t - i);
        }

        /// <summary>Temperature in °C to color (green → amber → red between 40 and 95 °C).</summary>
        public static Color Heat(float celsius) { return Ramp(heat, (celsius - 40f) / 55f); }
        /// <summary>A 0..1 share (load) to color (blue → violet → pink).</summary>
        public static Color Load(float frac) { return Ramp(cool, frac); }

        public static Color ForValue(SensorType t, float v, float frac)
        {
            if (float.IsNaN(v)) return Text3;
            if (t == SensorType.Temperature) return Heat(v);
            return Load(frac);
        }

        // ---- fonts (pixel sizes, scaled) ----
        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        static string family, semibold;

        static void Families()
        {
            if (family != null) return;
            family = Has("Segoe UI") ? "Segoe UI" : FontFamily.GenericSansSerif.Name;
            semibold = Has("Segoe UI Semibold") ? "Segoe UI Semibold" : family;
        }

        static bool Has(string name)
        {
            try { using (var f = new FontFamily(name)) return true; } catch { return false; }
        }

        public static Font Font(float px) { return Get(px, false); }
        public static Font Bold(float px) { return Get(px, true); }

        static Font Get(float px, bool bold)
        {
            Families();
            string key = (px * K).ToString("0.0") + (bold ? "b" : "");
            Font f;
            if (!fonts.TryGetValue(key, out f))
            {
                try { f = new Font(bold ? semibold : family, px * K, bold && semibold == family ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
                catch { f = new Font(FontFamily.GenericSansSerif, px * K, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
                fonts[key] = f;
            }
            return f;
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
