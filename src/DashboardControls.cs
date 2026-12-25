// Vitals - dashboard tiles you can use: Sound (output, volume, mute, media keys), PC (power plan, lock, sleep,
// restart, shut down) and FPS. In a window that watches another PC they act on that PC, when it allows actions.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Vitals
{
    sealed partial class Dashboard
    {
        /// <summary>A spot on a tile that does something when clicked.</summary>
        sealed class Hit
        {
            public RectangleF R;
            public string Id;
            public Hit(RectangleF r, string id) { R = r; Id = id; }
        }

        sealed class ControlTile : Tile
        {
            readonly string kind;
            public readonly List<Hit> Hits = new List<Hit>();
            public float PendingVolume = float.NaN; public DateTime PendingUntil;
            public int PendingMute = -1;
            public string Msg; public DateTime MsgUntil;
            ControlTile(string k, string title) { kind = k; Title = title; }
            public string Kind { get { return kind; } }

            public static ControlTile Make(string k)
            {
                switch (k)
                {
                    case "sound": return new ControlTile(k, "Sound");
                    case "pc": return new ControlTile(k, "PC");
                    case "fps": return new ControlTile(k, "FPS");
                }
                return null;
            }

            public override bool Opens { get { return false; } }

            public override bool Available(Hub h)
            {
                switch (kind)
                {
                    case "sound": return h.Get("win:audio/volume") != null || h.Get("win:audio/device") != null;
                    case "pc": return h.Controls != null;
                    default: return !h.IsRemote || h.Get("win:fps") != null || (h.Controls != null && h.Controls.FpsNote != null);
                }
            }

            public override Sensor Main(Hub h) { return kind == "fps" ? h.Get("win:fps") : null; }
            public override Sensor Target(Hub h) { return kind == "fps" ? h.Get("win:fps") : null; }

            public void Say(string text) { Msg = text; MsgUntil = DateTime.UtcNow.AddSeconds(6); }

            public float Volume(Hub h)
            {
                if (!float.IsNaN(PendingVolume) && DateTime.UtcNow < PendingUntil) return PendingVolume;
                var s = h.Get("win:audio/volume");
                return s != null ? s.Value : float.NaN;
            }

            public bool Muted(Hub h)
            {
                if (PendingMute >= 0 && DateTime.UtcNow < PendingUntil) return PendingMute == 1;
                var s = h.Get("win:audio/mute");
                return s != null && s.Value >= 0.5f;
            }

            public override void Paint(Graphics g, Dashboard d, RectangleF r, bool opened)
            {
                Hits.Clear();
                switch (kind)
                {
                    case "sound": Sound(g, d, r); break;
                    case "pc": Pc(g, d, r); break;
                    default: FpsCard(g, d, r); break;
                }
                if (Msg != null && DateTime.UtcNow < MsgUntil)
                    Draw.TextFit(g, Msg, Theme.Font(11.5f), Theme.Warn, r.X + Theme.F(14), r.Bottom - Theme.F(22), r.Width - Theme.F(28), 0);
            }

            // ---- pieces ----

            static bool Hot(Dashboard d, RectangleF b)
            {
                Point m = d.mouse;
                if (m.X < 0 || d.snapshot) return false;
                return b.Contains(new PointF(m.X, m.Y + d.scroll));
            }

            /// <summary>A rounded button with a glyph and, when there's room, a label.</summary>
            void Button(Graphics g, Dashboard d, RectangleF b, string id, string glyph, string label, bool on, bool enabled)
            {
                bool hot = enabled && Hot(d, b);
                Draw.FillRound(g, b, Theme.F(8), on ? Theme.A(Theme.Accent, hot ? 90 : 60) : hot ? Theme.Border : Theme.Panel2);
                Color c = !enabled ? Theme.Text3 : on ? Color.White : Theme.Text;
                float gs = Math.Min(Theme.F(16), b.Height - Theme.F(10));
                bool withLabel = label != null && b.Width > gs + Draw.Measure(g, label, Theme.Font(12)).Width + Theme.F(26);
                float gx = withLabel ? b.X + Theme.F(10) : b.X + (b.Width - gs) / 2;
                Glyph(g, glyph, new RectangleF(gx, b.Y + (b.Height - gs) / 2, gs, gs), c);
                if (withLabel) Draw.TextFit(g, label, Theme.Font(12), c, gx + gs + Theme.F(7), b.Y + (b.Height - Draw.Measure(g, "Ag", Theme.Font(12)).Height) / 2, b.Right - gx - gs - Theme.F(12), 0);
                if (enabled) Hits.Add(new Hit(b, id));
            }

            /// <summary>A line that opens a list: the current choice and a chevron.</summary>
            void Picker(Graphics g, Dashboard d, RectangleF b, string id, string label, string value, bool enabled)
            {
                bool hot = enabled && Hot(d, b);
                if (hot) Draw.FillRound(g, b, Theme.F(7), Theme.Panel2);
                float x = b.X + Theme.F(6);
                if (label != null)
                {
                    Draw.Text(g, label, Theme.Font(12), Theme.Text3, x, b.Y + Theme.F(5), 0);
                    x += Draw.Measure(g, label, Theme.Font(12)).Width + Theme.F(8);
                }
                Draw.TextFit(g, value ?? "–", Theme.Font(12.5f), enabled ? Theme.Text : Theme.Text2, x, b.Y + Theme.F(4), b.Right - x - Theme.F(22), 0);
                if (enabled)
                {
                    Draw.Icon(g, "chevron", new RectangleF(b.Right - Theme.F(18), b.Y + (b.Height - Theme.F(12)) / 2, Theme.F(12), Theme.F(12)), Theme.Text3);
                    Hits.Add(new Hit(b, id));
                }
            }

            static bool CanAct(Hub h) { return !h.IsRemote || (h.Controls != null && h.Controls.Actions); }

            void Sound(Graphics g, Dashboard d, RectangleF r)
            {
                var hub = d.hub;
                bool act = CanAct(hub);
                var dev = hub.Get("win:audio/device");
                float vol = Volume(hub);
                bool muted = Muted(hub);
                string vtext = float.IsNaN(vol) ? "–" : Math.Round(vol).ToString(Units.US) + " %";
                if (r.Width < Theme.F(230))
                {
                    // small: the volume big, the output under it, click the speaker to mute
                    TileTitle(g, r, "Sound", null);
                    var big = Theme.Bold(30);
                    float cy = r.Y + r.Height * 0.47f;
                    Draw.Text(g, muted ? "Muted" : vtext, muted ? Theme.Bold(22) : big, muted ? Theme.Text2 : Theme.Text, r.X + r.Width / 2, cy - Draw.Measure(g, "0", big).Height / 2, 1);
                    Draw.Bar(g, new RectangleF(r.X + Theme.F(16), cy + Theme.F(24), r.Width - Theme.F(32), Theme.F(6)), muted || float.IsNaN(vol) ? 0 : vol / 100f, muted ? Theme.Text3 : Theme.Accent);
                    if (act) Hits.Add(new Hit(new RectangleF(r.X + Theme.F(16), cy + Theme.F(16), r.Width - Theme.F(32), Theme.F(22)), "vol"));
                    Picker(g, d, new RectangleF(r.X + Theme.F(8), r.Bottom - Theme.F(34), r.Width - Theme.F(16), Theme.F(26)), "output", null, dev != null ? dev.Text : null, act);
                    Button(g, d, new RectangleF(r.Right - Theme.F(44), r.Y + Theme.F(8), Theme.F(32), Theme.F(28)), "mute", muted ? "muted" : "speaker", null, muted, act);
                    return;
                }
                TileTitle(g, r, "Sound", null);
                float y = r.Y + Theme.F(38);
                Picker(g, d, new RectangleF(r.X + Theme.F(8), y, r.Width - Theme.F(16), Theme.F(26)), "output", "Output", dev != null ? dev.Text : null, act);
                y += Theme.F(36);
                Button(g, d, new RectangleF(r.X + Theme.F(12), y, Theme.F(34), Theme.F(30)), "mute", muted ? "muted" : "speaker", null, muted, act);
                float vx = r.X + Theme.F(56), vw = r.Width - Theme.F(56) - Theme.F(70);
                Draw.Bar(g, new RectangleF(vx, y + Theme.F(12), vw, Theme.F(7)), muted || float.IsNaN(vol) ? 0 : vol / 100f, muted ? Theme.Text3 : Theme.Accent);
                if (!float.IsNaN(vol) && !muted)
                {
                    float kx = vx + vw * Math.Max(0, Math.Min(1, vol / 100f));
                    using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, kx - Theme.F(6), y + Theme.F(9.5f), Theme.F(12), Theme.F(12));
                }
                if (act) Hits.Add(new Hit(new RectangleF(vx - Theme.F(6), y, vw + Theme.F(12), Theme.F(30)), "vol"));
                Draw.Text(g, muted ? "Muted" : vtext, Theme.Bold(15), muted ? Theme.Text2 : Theme.Text, r.Right - Theme.F(14), y + Theme.F(5), 2);
                y += Theme.F(42);
                if (r.Bottom - y >= Theme.F(36))
                {
                    float bw = Theme.F(46), bh = Theme.F(30), gap = Theme.F(8);
                    float x = r.X + (r.Width - (bw * 3 + gap * 2)) / 2;
                    Button(g, d, new RectangleF(x, y, bw, bh), "media:prev", "prev", null, false, act);
                    Button(g, d, new RectangleF(x + bw + gap, y, bw, bh), "media:play", "play", null, false, act);
                    Button(g, d, new RectangleF(x + (bw + gap) * 2, y, bw, bh), "media:next", "next", null, false, act);
                }
            }

            void Pc(Graphics g, Dashboard d, RectangleF r)
            {
                var hub = d.hub;
                var c = hub.Controls;
                bool act = CanAct(hub);
                TileTitle(g, r, hub.MachineName, null);
                float y = r.Y + Theme.F(38);
                string plan = c != null ? c.NameOf(c.Plans, c.Plan) : null;
                bool small = r.Width < Theme.F(230);
                Picker(g, d, new RectangleF(r.X + Theme.F(8), y, r.Width - Theme.F(16), Theme.F(26)), "plan", small ? null : "Power plan", plan, act && c != null && c.Plans.Count > 1);
                y += Theme.F(36);
                string[] ids = { "power:lock", "power:sleep", "power:restart", "power:shutdown" };
                string[] glyphs = { "lock", "sleep", "restart", "power" };
                string[] labels = { "Lock", "Sleep", "Restart", "Shut down" };
                float gap = Theme.F(8);
                int per = small ? 2 : r.Width > Theme.F(520) ? 4 : 2;
                float bw = (r.Width - Theme.F(24) - gap * (per - 1)) / per, bh = Theme.F(32);
                for (int i = 0; i < 4; i++)
                {
                    int row = i / per, col = i % per;
                    var b = new RectangleF(r.X + Theme.F(12) + col * (bw + gap), y + row * (bh + gap), bw, bh);
                    if (b.Bottom > r.Bottom - Theme.F(6)) break;
                    Button(g, d, b, ids[i], glyphs[i], labels[i], false, act);
                }
            }

            void FpsCard(Graphics g, Dashboard d, RectangleF r)
            {
                var hub = d.hub;
                var s = hub.Get("win:fps");
                var app = hub.Get("win:fps/app");
                var ft = hub.Get("win:fps/frametime");
                string note = hub.Controls != null ? hub.Controls.FpsNote : null;
                TileTitle(g, r, "FPS", app != null && !string.IsNullOrEmpty(app.Text) ? app.Text : null);
                if (s == null)
                {
                    string why = note == "admin" ? "Needs Vitals to run as administrator" : note == "other" ? "Another Vitals is counting" : note == "error" ? "Windows didn't allow it" : "Starting…";
                    Draw.TextFit(g, why, Theme.Font(12.5f), Theme.Text2, r.X + Theme.F(14), r.Y + Theme.F(44), r.Width - Theme.F(28), 2);
                    return;
                }
                string n, u;
                Units.Split(SensorType.Fps, s.Value, out n, out u);
                var big = Theme.Bold(r.Width < Theme.F(230) ? 34 : 38);
                float y = r.Y + Theme.F(40);
                var sz = Draw.Measure(g, n, big);
                Draw.Text(g, n, big, float.IsNaN(s.Value) ? Theme.Text3 : Theme.Text, r.X + Theme.F(14), y, 0);
                Draw.Text(g, "FPS", Theme.Font(13), Theme.Text2, r.X + Theme.F(18) + sz.Width, y + sz.Height - Theme.F(22), 0);
                if (ft != null) Draw.Text(g, Units.Format(SensorType.Latency, ft.Value), Theme.Font(12), Theme.Text3, r.X + Theme.F(14), y + sz.Height + Theme.F(2), 0);
                if (float.IsNaN(s.Value)) Draw.Text(g, "Nothing drawing", Theme.Font(12), Theme.Text3, r.X + Theme.F(14), y + sz.Height + Theme.F(2), 0);
                float sx = r.Width >= Theme.F(230) ? r.X + Theme.F(14) + Math.Max(sz.Width + Theme.F(60), r.Width * 0.38f) : r.X + Theme.F(14);
                var spark = r.Width >= Theme.F(230)
                    ? new RectangleF(sx, r.Y + Theme.F(44), r.Right - Theme.F(14) - sx, r.Height - Theme.F(60))
                    : new RectangleF(r.X + Theme.F(14), r.Bottom - Theme.F(40), r.Width - Theme.F(28), Theme.F(26));
                if (spark.Width > Theme.F(40) && spark.Height > Theme.F(14)) Draw.Spark(g, spark, hub, s, d.RangeSeconds, Theme.Gpu);
            }

            // ---- glyphs: simple vector shapes ----

            static void Glyph(Graphics g, string name, RectangleF r, Color c)
            {
                float w = Math.Max(1f, Theme.F(1.6f));
                using (var pen = new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                using (var br = new SolidBrush(c))
                {
                    float x = r.X, y = r.Y, s = r.Width;
                    switch (name)
                    {
                        case "speaker":
                        case "muted":
                            {
                                var p = new[] { new PointF(x + s * 0.08f, y + s * 0.36f), new PointF(x + s * 0.28f, y + s * 0.36f), new PointF(x + s * 0.52f, y + s * 0.14f), new PointF(x + s * 0.52f, y + s * 0.86f), new PointF(x + s * 0.28f, y + s * 0.64f), new PointF(x + s * 0.08f, y + s * 0.64f) };
                                g.FillPolygon(br, p);
                                if (name == "muted")
                                {
                                    g.DrawLine(pen, x + s * 0.66f, y + s * 0.36f, x + s * 0.92f, y + s * 0.64f);
                                    g.DrawLine(pen, x + s * 0.92f, y + s * 0.36f, x + s * 0.66f, y + s * 0.64f);
                                }
                                else
                                {
                                    g.DrawArc(pen, x + s * 0.42f, y + s * 0.3f, s * 0.3f, s * 0.4f, -50, 100);
                                    g.DrawArc(pen, x + s * 0.4f, y + s * 0.14f, s * 0.52f, s * 0.72f, -50, 100);
                                }
                                break;
                            }
                        case "play":
                            g.FillPolygon(br, new[] { new PointF(x + s * 0.12f, y + s * 0.14f), new PointF(x + s * 0.52f, y + s * 0.5f), new PointF(x + s * 0.12f, y + s * 0.86f) });
                            g.FillRectangle(br, x + s * 0.62f, y + s * 0.16f, s * 0.1f, s * 0.68f);
                            g.FillRectangle(br, x + s * 0.8f, y + s * 0.16f, s * 0.1f, s * 0.68f);
                            break;
                        case "next":
                            g.FillPolygon(br, new[] { new PointF(x + s * 0.14f, y + s * 0.16f), new PointF(x + s * 0.66f, y + s * 0.5f), new PointF(x + s * 0.14f, y + s * 0.84f) });
                            g.FillRectangle(br, x + s * 0.72f, y + s * 0.16f, s * 0.12f, s * 0.68f);
                            break;
                        case "prev":
                            g.FillPolygon(br, new[] { new PointF(x + s * 0.86f, y + s * 0.16f), new PointF(x + s * 0.34f, y + s * 0.5f), new PointF(x + s * 0.86f, y + s * 0.84f) });
                            g.FillRectangle(br, x + s * 0.16f, y + s * 0.16f, s * 0.12f, s * 0.68f);
                            break;
                        case "lock":
                            g.DrawArc(pen, x + s * 0.28f, y + s * 0.06f, s * 0.44f, s * 0.5f, 180, 180);
                            g.DrawLine(pen, x + s * 0.28f, y + s * 0.31f, x + s * 0.28f, y + s * 0.44f);
                            g.DrawLine(pen, x + s * 0.72f, y + s * 0.31f, x + s * 0.72f, y + s * 0.44f);
                            Draw.FillRound(g, new RectangleF(x + s * 0.14f, y + s * 0.44f, s * 0.72f, s * 0.5f), s * 0.1f, c);
                            break;
                        case "sleep":
                            using (var path = new GraphicsPath())
                            {
                                path.AddArc(x + s * 0.1f, y + s * 0.1f, s * 0.8f, s * 0.8f, 0, 360);
                                using (var cut = new GraphicsPath())
                                {
                                    cut.AddEllipse(x + s * 0.36f, y - s * 0.02f, s * 0.7f, s * 0.7f);
                                    using (var reg = new Region(path)) { reg.Exclude(cut); g.FillRegion(br, reg); }
                                }
                            }
                            break;
                        case "restart":
                            g.DrawArc(pen, x + s * 0.12f, y + s * 0.12f, s * 0.76f, s * 0.76f, -60, 300);
                            g.FillPolygon(br, new[] { new PointF(x + s * 0.62f, y + s * 0.02f), new PointF(x + s * 0.92f, y + s * 0.2f), new PointF(x + s * 0.62f, y + s * 0.38f) });
                            break;
                        case "power":
                            g.DrawArc(pen, x + s * 0.12f, y + s * 0.16f, s * 0.76f, s * 0.76f, -55, 290);
                            g.DrawLine(pen, x + s * 0.5f, y + s * 0.06f, x + s * 0.5f, y + s * 0.46f);
                            break;
                    }
                }
            }
        }

        // ---- using them ----

        ControlTile downCtl; Hit downHit;
        DateTime lastVolumeSend;

        Hit HitAt(ControlTile t, PointF p)
        {
            var q = new PointF(p.X, p.Y + scroll);
            for (int i = t.Hits.Count - 1; i >= 0; i--) if (t.Hits[i].R.Contains(q)) return t.Hits[i];
            return null;
        }

        /// <summary>Mouse down on a control: true when it took the click (the tile isn't dragged then).</summary>
        bool ControlDown(Tile t, PointF p)
        {
            var c = t as ControlTile;
            if (c == null) return false;
            var h = HitAt(c, p);
            if (h == null) return false;
            downCtl = c; downHit = h;
            if (h.Id == "vol") VolumeAt(c, h, p, true);
            return true;
        }

        bool ControlMove(PointF p)
        {
            if (downCtl == null) return false;
            if (downHit.Id == "vol") VolumeAt(downCtl, downHit, p, false);
            return true;
        }

        bool ControlUp(PointF p)
        {
            if (downCtl == null) return false;
            var c = downCtl; var h = downHit;
            downCtl = null; downHit = null;
            if (h.Id == "vol") { VolumeAt(c, h, p, true); return true; }
            if (HitAt(c, p) != h) return true;
            switch (h.Id)
            {
                case "mute": { bool m = !c.Muted(hub); c.PendingMute = m ? 1 : 0; c.PendingUntil = DateTime.UtcNow.AddSeconds(2.5); Do(c, "mute", m ? "1" : "0"); break; }
                case "output": ChoiceMenu(c, h, hub.Controls != null ? hub.Controls.Outputs : null, hub.Controls != null ? hub.Controls.Output : null, "output"); break;
                case "plan": ChoiceMenu(c, h, hub.Controls != null ? hub.Controls.Plans : null, hub.Controls != null ? hub.Controls.Plan : null, "plan"); break;
                default:
                    {
                        int k = h.Id.IndexOf(':');
                        if (k > 0) Power(c, h.Id.Substring(0, k), h.Id.Substring(k + 1));
                        break;
                    }
            }
            Invalidate();
            return true;
        }

        void VolumeAt(ControlTile c, Hit h, PointF p, bool send)
        {
            var r = h.R;
            float inner = r.Width - Theme.F(12);
            float v = Math.Max(0, Math.Min(100, (p.X - r.X - Theme.F(6)) / Math.Max(1, inner) * 100f));
            v = (float)Math.Round(v);
            c.PendingVolume = v; c.PendingUntil = DateTime.UtcNow.AddSeconds(2.5);
            if (send || (DateTime.UtcNow - lastVolumeSend).TotalMilliseconds > 150) { lastVolumeSend = DateTime.UtcNow; Do(c, "volume", v.ToString(Units.US)); }
            Invalidate();
        }

        /// <summary>The mouse wheel over the Sound tile changes the volume (2 per notch).</summary>
        bool ControlWheel(Tile t, int delta)
        {
            var c = t as ControlTile;
            if (c == null || c.Kind != "sound" || !(hub.IsRemote ? hub.Controls != null && hub.Controls.Actions : true)) return false;
            float v = c.Volume(hub);
            if (float.IsNaN(v)) return false;
            v = Math.Max(0, Math.Min(100, (float)Math.Round(v + 2 * delta / 120f)));
            c.PendingVolume = v; c.PendingUntil = DateTime.UtcNow.AddSeconds(2.5);
            Do(c, "volume", v.ToString(Units.US));
            Invalidate();
            return true;
        }

        void ChoiceMenu(ControlTile c, Hit h, List<Choice> list, string current, string act)
        {
            if (list == null || list.Count == 0) return;
            var m = Menus.New();
            foreach (var ch0 in list)
            {
                var ch = ch0;
                var it = Menus.Item(m, ch.Name, () => { if (ch.Id != current) Do(c, act, ch.Id); });
                it.Checked = ch.Id == current;
            }
            var at = new Point((int)(h.R.X * K), (int)((h.R.Bottom - scroll) * K));
            m.Show(this, at);
        }

        void Power(ControlTile c, string act, string arg)
        {
            if (act == "power" && arg != "lock")
            {
                string what = arg == "sleep" ? "Put " + hub.MachineName + " to sleep?" : arg == "restart" ? "Restart " + hub.MachineName + "?" : "Shut down " + hub.MachineName + "?";
                string extra = arg == "sleep" ? "" : "\r\n\r\nUnsaved work in open apps will be lost.";
                if (MessageBox.Show(FindForm(), what + extra, "Vitals", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            }
            Do(c, act, arg);
        }

        /// <summary>Runs a control here or on the other PC; asks for that PC's password when it's needed.</summary>
        void Do(ControlTile c, string act, string arg, bool retried = false)
        {
            if (hub.IsRemote && (hub.Controls == null || !hub.Controls.Actions)) { c.Say("Actions are off on " + hub.MachineName + "."); Invalidate(); return; }
            hub.Act(act, arg, err =>
            {
                if (err == null) { c.Msg = null; Invalidate(); return; }
                if (hub.IsRemote && !retried && (err == "Password needed." || err == "Wrong password."))
                {
                    string pw = Prompt.Password(FindForm(), "Password of " + hub.MachineName, err == "Wrong password." ? "Wrong password. Try again:" : "Set where that PC shares (Allow actions).");
                    if (pw != null) { hub.Cfg.remoteKey = Config.Protect(pw); if (LayoutChanged != null) LayoutChanged(this, EventArgs.Empty); Do(c, act, arg, true); return; }
                }
                c.PendingVolume = float.NaN; c.PendingMute = -1;
                c.Say(err);
                Invalidate();
            });
        }

        /// <summary>The tile's own right-click items: outputs, power plans and power actions.</summary>
        void ControlMenu(Tile t, ContextMenuStrip m)
        {
            var c = t as ControlTile;
            if (c == null || hub.Controls == null) return;
            var ctl = hub.Controls;
            if (c.Kind == "sound" && ctl.Outputs.Count > 0)
            {
                foreach (var ch0 in ctl.Outputs) { var ch = ch0; var it = Menus.Item(m, ch.Name, () => { if (ch.Id != ctl.Output) Do(c, "output", ch.Id); }); it.Checked = ch.Id == ctl.Output; }
                m.Items.Add(new ToolStripSeparator());
            }
            if (c.Kind == "pc")
            {
                foreach (var ch0 in ctl.Plans) { var ch = ch0; var it = Menus.Item(m, ch.Name, () => { if (ch.Id != ctl.Plan) Do(c, "plan", ch.Id); }); it.Checked = ch.Id == ctl.Plan; }
                m.Items.Add(new ToolStripSeparator());
            }
        }
    }
}
