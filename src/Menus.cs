// Vitals - dark right-click menus.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Vitals
{
    static class Menus
    {
        sealed class Colors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Theme.Panel2; } }
            public override Color ImageMarginGradientBegin { get { return Theme.Panel2; } }
            public override Color ImageMarginGradientMiddle { get { return Theme.Panel2; } }
            public override Color ImageMarginGradientEnd { get { return Theme.Panel2; } }
            public override Color MenuBorder { get { return Theme.Border; } }
            public override Color MenuItemBorder { get { return Theme.Hover; } }
            public override Color MenuItemSelected { get { return Theme.Hover; } }
            public override Color MenuItemSelectedGradientBegin { get { return Theme.Hover; } }
            public override Color MenuItemSelectedGradientEnd { get { return Theme.Hover; } }
            public override Color SeparatorDark { get { return Theme.Border; } }
            public override Color SeparatorLight { get { return Theme.Panel2; } }
            public override Color CheckBackground { get { return Theme.A(Theme.Accent, 60); } }
            public override Color CheckSelectedBackground { get { return Theme.A(Theme.Accent, 90); } }
            public override Color CheckPressedBackground { get { return Theme.A(Theme.Accent, 90); } }
        }

        sealed class Renderer : ToolStripProfessionalRenderer
        {
            public Renderer() : base(new Colors()) { RoundedEdges = false; }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Text3;
                base.OnRenderItemText(e);
            }
            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Theme.Text2; base.OnRenderArrow(e); }
            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                var r = e.ImageRectangle;
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var pen = new Pen(Theme.Accent, Math.Max(1.5f, Theme.F(1.8f))))
                    e.Graphics.DrawLines(pen, new[] { new PointF(r.X + r.Width * 0.22f, r.Y + r.Height * 0.52f), new PointF(r.X + r.Width * 0.42f, r.Y + r.Height * 0.72f), new PointF(r.X + r.Width * 0.78f, r.Y + r.Height * 0.3f) });
            }
        }

        public static ContextMenuStrip New()
        {
            var m = new ContextMenuStrip { Renderer = new Renderer(), ShowImageMargin = true, Font = Theme.Font(13) };
            m.Closed += delegate { m.BeginInvoke(new Action(m.Dispose)); };
            return m;
        }

        public static ToolStripMenuItem Item(ToolStrip owner, string text, Action click)
        {
            var i = new ToolStripMenuItem(text) { ForeColor = Theme.Text };
            if (click != null) i.Click += delegate { click(); };
            owner.Items.Add(i);
            return i;
        }

        public static ToolStripMenuItem Item(ToolStripMenuItem parent, string text, Action click)
        {
            var i = new ToolStripMenuItem(text) { ForeColor = Theme.Text };
            if (click != null) i.Click += delegate { click(); };
            parent.DropDownItems.Add(i);
            return i;
        }

        /// <summary>A small dark box asking for one line of text. Null when cancelled.</summary>
        public static string Ask(IWin32Window owner, string title, string label, string initial)
        {
            using (var f = new Form())
            {
                f.Text = title; f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MaximizeBox = f.MinimizeBox = false; f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.CenterParent; f.BackColor = Theme.Bg; f.ForeColor = Theme.Text; f.Font = Theme.Font(12.5f);
                f.ClientSize = new System.Drawing.Size(Theme.S(380), Theme.S(140));
                f.HandleCreated += delegate { Native.DarkTitleBar(f.Handle, 0x14100E); };
                var l = new Label { Text = label, AutoSize = true, Location = new System.Drawing.Point(Theme.S(18), Theme.S(16)), ForeColor = Theme.Text2, BackColor = Theme.Bg };
                var box = new Field(label, false) { Location = new System.Drawing.Point(Theme.S(18), Theme.S(40)), Width = Theme.S(344) };
                box.Text = initial ?? "";
                var ok = new DarkButton("OK"); var cancel = new DarkButton("Cancel");
                cancel.Location = new System.Drawing.Point(f.ClientSize.Width - Theme.S(18) - cancel.Width, Theme.S(92));
                ok.Location = new System.Drawing.Point(cancel.Left - Theme.S(8) - ok.Width, Theme.S(92));
                ok.Click += delegate { f.DialogResult = DialogResult.OK; f.Close(); };
                cancel.Click += delegate { f.DialogResult = DialogResult.Cancel; f.Close(); };
                box.Box.KeyDown += (s, e) =>
                {
                    if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; f.DialogResult = DialogResult.OK; f.Close(); }
                    else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; f.DialogResult = DialogResult.Cancel; f.Close(); }
                };
                f.Controls.Add(l); f.Controls.Add(box); f.Controls.Add(ok); f.Controls.Add(cancel);
                f.Shown += delegate { box.Box.Focus(); box.Box.SelectAll(); };
                return f.ShowDialog(owner) == DialogResult.OK ? box.Text.Trim() : null;
            }
        }
    }
}
