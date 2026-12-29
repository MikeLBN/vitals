// Vitals - colors, fonts and sizes: Windows 11's Fluent look in four levels of darkness (neutral surfaces, the system accent color).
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

        // Surfaces and text, set by Apply for the chosen level (0 near black, 1 dark gray, 2 medium gray, 3 light gray)
        public static Color Bg, Panel, Panel2, Hover, Border, Grid, Text, Text2, Text3, Accent, OnAccent,
            Good = C(0x6CCB5F), Warn = C(0xFCE100), Bad = C(0xFF99A4);

        // Category colors, from Fluent 2's shared colors: every reading takes its part's color
        public static Color Cpu, Gpu, GpuSecond, Mem, DiskRead, DiskWrite, NetDown, NetUp, Power, Sound, Sys, Users, TempCool, TempHot, CpuTemp, GpuTemp;

        public static int Level { get; private set; }
        public static bool IsLight { get { return Level == 3; } }
        public static readonly int[] LevelBg = { 0x141414, 0x202020, 0x3C3C3C, 0xE4E4E4 };
        static readonly int[] LevelPanel = { 0x1C1C1C, 0x2B2B2B, 0x4A4A4A, 0xF7F7F7 };

        static Theme() { Apply(1); }

        /// <summary>Sets every color for a level. The darker the level, the more text and colors are toned down.</summary>
        public static void Apply(int level)
        {
            Level = level = Math.Max(0, Math.Min(3, level));
            Bg = C(LevelBg[level]); Panel = C(LevelPanel[level]);
            switch (level)
            {
                case 0: Panel2 = C(0x262626); Hover = C(0x2E2E2E); Border = C(0x0A0A0A); Grid = C(0x2A2A2A); Text = C(0xD4D4D4); Text2 = C(0xA3A3A3); Text3 = C(0x737373); break;
                case 2: Panel2 = C(0x575757); Hover = C(0x606060); Border = C(0x343434); Grid = C(0x5C5C5C); Text = C(0xFFFFFF); Text2 = C(0xDEDEDE); Text3 = C(0xB0B0B0); break;
                case 3: Panel2 = C(0xEBEBEB); Hover = C(0xF0F0F0); Border = C(0xD2D2D2); Grid = C(0xDDDDDD); Text = C(0x1B1B1B); Text2 = C(0x5D5D5D); Text3 = C(0x7A7A7A); break;
                default: Panel2 = C(0x383838); Hover = C(0x404040); Border = C(0x1C1C1C); Grid = C(0x3A3A3A); Text = C(0xFFFFFF); Text2 = C(0xC5C5C5); Text3 = C(0x8F8F8F); break;
            }
            Accent = SystemAccent();
            OnAccent = Light(Accent) > 0.5 ? Color.Black : Color.White;
            Cpu = level == 3 ? C(0x3A3A3A) : Cat(0xF2F2F2, 0f);                         // white (dark gray on light gray)
            Gpu = Cat(0x73AA24, 0.25f); GpuSecond = Cat(0x73AA24, 0f);                // lime
            Mem = Cat(0x7160E8, 0.3f);                                                // lavender
            DiskRead = Cat(0x0078D4, 0.35f); DiskWrite = Cat(0x0078D4, 0.05f);        // blue
            NetDown = Cat(0x038387, 0.4f); NetUp = Cat(0x038387, 0.1f);               // teal
            Power = Cat(0xEAA300, 0.15f);                                             // marigold: battery and power supply
            Sound = Cat(0xCA5010, 0.25f);                                             // pumpkin
            Sys = Cat(0x859599, 0.2f);                                                // silver: Windows, board, fans
            Users = Cat(0xC239B3, 0.3f);                                              // berry: who is signed in
            TempCool = Cat(0x00CC6A, 0.2f); TempHot = Cat(0x77004D, 0.5f);            // seafoam to plum
            CpuTemp = TempCool; GpuTemp = TempCool;
            if (level == 3) { Good = C(0x0F7B0F); Warn = C(0x9D5D00); Bad = C(0xC42B1C); }
            else { Good = Mute(C(0x6CCB5F)); Warn = Mute(C(0xFCE100)); Bad = Mute(C(0xFF99A4)); }
        }

        /// <summary>A Fluent color for the level: lightened by t on the dark levels (toned down toward the surface on near
        /// black), and a darker shade on light gray.</summary>
        static Color Cat(int rgb, float t)
        {
            Color c = C(rgb);
            switch (Level)
            {
                case 0: return Mix(Mix(c, Color.White, t), Panel, 0.28f);
                case 2: return Mix(c, Color.White, Math.Min(1f, t + 0.12f));
                case 3: return t >= 0.15f ? Mix(c, Color.Black, 0.22f) : Mix(c, Color.White, 0.1f);
                default: return Mix(c, Color.White, t);
            }
        }

        static Color Mute(Color c) { return Level == 0 ? Mix(c, Panel, 0.28f) : c; }

        /// <summary>Windows' own accent color (Settings > Personalization > Colors), with enough contrast for the level.</summary>
        static Color SystemAccent()
        {
            Color a = C(0x0078D4);      // Windows 11's default accent
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM"))
                {
                    object v = k != null ? k.GetValue("AccentColor") : null;
                    if (v is int) { int abgr = (int)v; a = Color.FromArgb(255, abgr & 255, (abgr >> 8) & 255, (abgr >> 16) & 255); }
                }
            }
            catch { }
            if (Level == 3) { for (int i = 0; i < 12 && Light(a) > 0.45; i++) a = Mix(a, Color.Black, 0.12f); return a; }
            for (int i = 0; i < 12 && Light(a) < 0.55; i++) a = Mix(a, Color.White, 0.12f);
            return Mute(a);
        }

        /// <summary>Gives every open window's controls the new level's colors (they keep their colors from when they were made).</summary>
        public static void Switch(int level, IEnumerable<System.Windows.Forms.Control> roots)
        {
            var old = new[] { Bg, Panel, Panel2, Text, Text2, Text3 };
            Apply(level);
            var now = new[] { Bg, Panel, Panel2, Text, Text2, Text3 };
            foreach (var r in roots) Recolor(r, old, now);
        }

        static void Recolor(System.Windows.Forms.Control c, Color[] old, Color[] now)
        {
            for (int i = 0; i < old.Length; i++)
            {
                if (c.BackColor.ToArgb() == old[i].ToArgb()) c.BackColor = now[i];
                if (c.ForeColor.ToArgb() == old[i].ToArgb()) c.ForeColor = now[i];
            }
            foreach (System.Windows.Forms.Control k in c.Controls) Recolor(k, old, now);
            c.Invalidate();
        }

        /// <summary>The title bar for the level: dark, or light on light gray, in the window's own color.</summary>
        public static void TitleBar(IntPtr hwnd) { Native.DarkTitleBar(hwnd, !IsLight, (Bg.B << 16) | (Bg.G << 8) | Bg.R); }

        /// <summary>The web page's colors as JSON: the same level as this PC's window.</summary>
        public static string WebJson
        {
            get
            {
                return "{\"bg\":\"" + Hex(Bg) + "\",\"panel\":\"" + Hex(Panel) + "\",\"panel2\":\"" + Hex(Panel2) + "\",\"line\":\"" + Hex(Grid) +
                    "\",\"text\":\"" + Hex(Text) + "\",\"text2\":\"" + Hex(Text2) + "\",\"text3\":\"" + Hex(Text3) + "\",\"accent\":\"" + Hex(Accent) +
                    "\",\"onaccent\":\"" + Hex(OnAccent) + "\",\"light\":" + (IsLight ? "true" : "false") + "}";
            }
        }
        static string Hex(Color c) { return "#" + c.R.ToString("x2") + c.G.ToString("x2") + c.B.ToString("x2"); }

        static double Light(Color c) { return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255; }

        /// <summary>The accent as #rrggbb, for the web page.</summary>
        public static string AccentHex { get { return Hex(Accent); } }

        public static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
        public static Color A(Color c, int alpha) { return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c.R, c.G, c.B); }

        public static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        /// <summary>Temperature in °C to color: seafoam green up to 60 °C, turning plum by 90 °C.</summary>
        public static Color Heat(float celsius) { return Mix(TempCool, TempHot, (celsius - 60f) / 30f); }
        /// <summary>A 0..1 share (load) to color: always the accent; a busy part isn't a problem.</summary>
        public static Color Load(float frac) { return Accent; }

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
