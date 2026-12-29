using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Vitals
{
    /// <summary>One tile's own settings: its name, what it shows, and how Top processes is ordered. Changes apply as they are made.</summary>
    static class CardSettings
    {
        public static void Show(IWin32Window owner, Dashboard d, string key, string baseKey, string title)
        {
            using (var f = Build(d, key, baseKey, title)) f.ShowDialog(owner);
        }

        public static Form Build(Dashboard d, string key, string baseKey, string title)
        {
            var cfg = d.Hub.Cfg;
            var f = new Form();
            f.Text = title; f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MaximizeBox = f.MinimizeBox = false; f.ShowInTaskbar = false;
            f.StartPosition = FormStartPosition.CenterParent; f.BackColor = Theme.Bg; f.ForeColor = Theme.Text; f.Font = Theme.Font(12.5f);
            f.HandleCreated += delegate { Theme.TitleBar(f.Handle); };
            int pad = Theme.S(18), w = Theme.S(344), y = Theme.S(14);
            Func<string, Label> head = t =>
            {
                var l = new Label { Text = t, AutoSize = true, Location = new Point(pad, y), ForeColor = Theme.Text2, BackColor = Theme.Bg };
                f.Controls.Add(l); y += Theme.S(24); return l;
            };

            head("Name");
            var name = new Field(title, false) { Location = new Point(pad, y), Width = w };
            name.Text = cfg.Opt(key, "name") ?? "";
            name.Box.TextChanged += delegate { cfg.SetOpt(key, "name", name.Text.Trim()); d.OptsChanged(); };
            f.Controls.Add(name); y += name.Height + Theme.S(16);

            if (baseKey == "card:top")
            {
                head("Order by");
                var seg = new Segmented("CPU", "Memory") { Location = new Point(pad, y) };
                seg.Selected = cfg.Opt(key, "sort") == "mem" ? 1 : 0;
                seg.Changed += delegate { cfg.SetOpt(key, "sort", seg.Selected == 1 ? "mem" : null); d.OptsChanged(); };
                f.Controls.Add(seg); y += seg.Height + Theme.S(16);
            }

            var items = d.InstancesOf(key, baseKey);
            if (items.Count > 0)
            {
                head("Show");
                int rowH = Theme.S(34);
                var panel = new Panel { Location = new Point(pad, y), Width = w, Height = Math.Min(items.Count, 9) * rowH, AutoScroll = items.Count > 9, BackColor = Theme.Bg };
                int ry = 0;
                foreach (var it in items)
                {
                    var id = it.Key;
                    var tg = new Toggle { Location = new Point(0, ry + (rowH - Theme.S(24)) / 2), Checked = !cfg.IsHidden(key, id) };
                    var lb = new Label { Text = it.Value, AutoEllipsis = true, Location = new Point(Theme.S(54), ry), Size = new Size(w - Theme.S(74), rowH), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Text, BackColor = Theme.Bg };
                    tg.Changed += delegate { cfg.SetHidden(key, id, !tg.Checked); d.OptsChanged(); };
                    lb.Click += delegate { tg.Checked = !tg.Checked; cfg.SetHidden(key, id, !tg.Checked); d.OptsChanged(); };
                    panel.Controls.Add(tg); panel.Controls.Add(lb);
                    ry += rowH;
                }
                f.Controls.Add(panel); y += panel.Height + Theme.S(12);
            }

            var close = new DarkButton("Close");
            close.Location = new Point(pad + w - close.Width, y + Theme.S(4));
            close.Click += delegate { f.Close(); };
            f.Controls.Add(close);
            f.ClientSize = new Size(w + pad * 2, close.Bottom + Theme.S(16));
            f.KeyPreview = true;
            f.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape || (e.KeyCode == Keys.Enter && !(f.ActiveControl is Field))) f.Close(); };
            return f;
        }
    }
}
