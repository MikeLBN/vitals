// Vitals - small dark controls drawn by Vitals itself: canvas base, button, toggle switch, segmented picker, text field.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Vitals
{
    /// <summary>A double-buffered surface that paints everything itself.</summary>
    class Canvas : Control
    {
        public Canvas()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
        }

        /// <summary>Draws the control. A drawing error never takes the app down: it's logged and the control shows a short note.</summary>
        protected virtual void Render(PaintEventArgs e) { }

        protected sealed override void OnPaint(PaintEventArgs e)
        {
            try { Render(e); }
            catch (Exception ex)
            {
                App.LogQuiet(ex);
                try
                {
                    var g = e.Graphics;
                    g.ResetTransform(); g.ResetClip();
                    g.Clear(Theme.Bg);
                    Draw.TextFit(g, "Couldn't draw this part (" + ex.GetType().Name + "). Details are in " + App.ErrorLog, Theme.Font(12), Theme.Warn, Theme.F(12), Theme.F(12), Width - Theme.F(24), 0);
                }
                catch { }
            }
        }
    }

    sealed class DarkButton : Canvas
    {
        bool hover, down;
        public bool Primary;
        string icon;
        /// <summary>A Fluent icon before the text (null for none).</summary>
        public string Icon { get { return icon; } set { icon = value; OnTextChanged(EventArgs.Empty); } }
        int IconRoom { get { return icon != null ? Theme.S(22) : 0; } }
        public DarkButton(string text)
        {
            Text = text;
            Cursor = Cursors.Hand;
            Height = Theme.S(32);
            Width = Theme.S(28) + TextRenderer.MeasureText(text, Theme.Bold(13)).Width;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnTextChanged(EventArgs e) { Width = Theme.S(28) + IconRoom + TextRenderer.MeasureText(Text, Theme.Bold(13)).Width; Invalidate(); base.OnTextChanged(e); }
        protected override void Render(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            Draw.Setup(g);
            Color fill = Primary ? Theme.Accent : Theme.Panel2;
            if (hover) fill = Theme.Mix(fill, Color.White, Primary ? 0.12f : 0.06f);
            if (down) fill = Theme.Mix(fill, Color.Black, 0.15f);
            if (!Enabled) fill = Theme.Panel;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Draw.FillRound(g, r, Theme.F(4), fill);
            if (!Primary) using (var p = Theme.Round(r, Theme.F(4))) using (var pen = new Pen(Theme.Grid)) g.DrawPath(pen, p);
            var f = Theme.Bold(13);
            var sz = Draw.Measure(g, Text, f);
            Color tc = Enabled ? (Primary ? Theme.OnAccent : Theme.Text) : Theme.Text3;
            if (icon != null)
            {
                float isz = Theme.F(16), x0 = (Width - (isz + Theme.F(6) + sz.Width)) / 2f;
                Icons.Draw(g, icon, new RectangleF(x0, (Height - isz) / 2f, isz, isz), tc);
                Draw.Text(g, Text, f, tc, x0 + isz + Theme.F(6), (Height - sz.Height) / 2f, 0);
            }
            else Draw.Text(g, Text, f, tc, Width / 2f, (Height - sz.Height) / 2f, 1);
        }
    }

    sealed class Toggle : Canvas
    {
        bool on, hover;
        public event EventHandler Changed;
        public Toggle() { Size = new Size(Theme.S(44), Theme.S(24)); Cursor = Cursors.Hand; }
        public bool Checked { get { return on; } set { if (on != value) { on = value; Invalidate(); } } }
        protected override void OnClick(EventArgs e) { on = !on; Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); base.OnClick(e); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void Render(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            Draw.Setup(g);
            var r = new RectangleF(1, 1, Width - 2, Height - 2);
            Color fill = on ? Theme.Accent : Theme.Panel2;
            if (hover) fill = Theme.Mix(fill, Color.White, 0.08f);
            Draw.FillRound(g, r, r.Height / 2, fill);
            if (!on) using (var p = Theme.Round(r, r.Height / 2)) using (var pen = new Pen(Theme.Text3)) g.DrawPath(pen, p);
            float d = r.Height - Theme.F(8);
            float x = on ? r.Right - d - Theme.F(4) : r.X + Theme.F(4);
            Draw.Dot(g, x + d / 2, r.Y + r.Height / 2, d / 2, on ? Theme.OnAccent : Theme.Text2);
        }
    }

    sealed class Segmented : Canvas
    {
        readonly string[] items;
        int sel, hover = -1;
        public event EventHandler Changed;
        public Segmented(params string[] options)
        {
            items = options;
            Height = Theme.S(30);
            int w = 0;
            foreach (var s in items) w += TextRenderer.MeasureText(s, Theme.Font(12.5f)).Width + Theme.S(22);
            Width = w + Theme.S(6);
            Cursor = Cursors.Hand;
        }
        public int Selected { get { return sel; } set { if (sel != value) { sel = value; Invalidate(); } } }
        int[] swatches;
        /// <summary>Colors (0xRRGGBB) to show as small squares in place of the texts.</summary>
        public int[] Swatches { get { return swatches; } set { swatches = value; Width = Theme.S(36) * items.Length + Theme.S(6); Invalidate(); } }
        float[] Edges(Graphics g)
        {
            var e = new float[items.Length + 1];
            float total = 0;
            var ws = new float[items.Length];
            for (int i = 0; i < items.Length; i++) { ws[i] = swatches != null ? Theme.F(36) : Draw.Measure(g, items[i], Theme.Font(12.5f)).Width + Theme.F(22); total += ws[i]; }
            float k = (Width - Theme.F(6)) / total;
            e[0] = Theme.F(3);
            for (int i = 0; i < items.Length; i++) e[i + 1] = e[i] + ws[i] * k;
            return e;
        }
        int Hit(int x)
        {
            using (var g = CreateGraphics())
            {
                var e = Edges(g);
                for (int i = 0; i < items.Length; i++) if (x >= e[i] && x < e[i + 1]) return i;
            }
            return -1;
        }
        protected override void OnMouseMove(MouseEventArgs e) { int h = Hit(e.X); if (h != hover) { hover = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            int h = Hit(e.X);
            if (h >= 0 && h != sel) { sel = h; Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); }
            base.OnMouseDown(e);
        }
        protected override void Render(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            Draw.Setup(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Draw.FillRound(g, r, Theme.F(4), Theme.Panel2);
            var ed = Edges(g);
            var f = Theme.Font(12.5f);
            for (int i = 0; i < items.Length; i++)
            {
                var cr = new RectangleF(ed[i], Theme.F(3), ed[i + 1] - ed[i], Height - Theme.F(6.5f));
                if (i == sel) Draw.FillRound(g, cr, Theme.F(3), Theme.Hover);
                else if (i == hover) Draw.FillRound(g, cr, Theme.F(3), Theme.A(Theme.Hover, 120));
                if (swatches != null && i < swatches.Length)
                {
                    float q = Math.Min(cr.Height - Theme.F(8), cr.Width - Theme.F(12));
                    var sq = new RectangleF(cr.X + (cr.Width - q) / 2, cr.Y + (cr.Height - q) / 2, q, q);
                    Draw.FillRound(g, sq, Theme.F(3), Theme.C(swatches[i]));
                    using (var p = Theme.Round(sq, Theme.F(3))) using (var pen = new Pen(i == sel ? Theme.Accent : Theme.Text3, i == sel ? Theme.F(2) : 1)) g.DrawPath(pen, p);
                    continue;
                }
                var sz = Draw.Measure(g, items[i], f);
                Draw.Text(g, items[i], i == sel ? Theme.Bold(12.5f) : f, i == sel ? Theme.Text : Theme.Text2, cr.X + cr.Width / 2, cr.Y + (cr.Height - sz.Height) / 2, 1);
            }
        }
    }

    /// <summary>A text box inside a rounded dark field.</summary>
    sealed class Field : Control
    {
        public readonly TextBox Box = new TextBox();
        bool focused;
        public Field(string cue, bool password)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = Theme.S(34);
            Box.BorderStyle = BorderStyle.None;
            Box.BackColor = Theme.Panel2;
            Box.ForeColor = Theme.Text;
            Box.Font = Theme.Font(13);
            if (password) Box.UseSystemPasswordChar = true;
            Controls.Add(Box);
            Box.GotFocus += delegate { focused = true; Invalidate(); };
            Box.LostFocus += delegate { focused = false; Invalidate(); };
            Box.HandleCreated += delegate { if (!string.IsNullOrEmpty(cue)) SendMessage(Box.Handle, 0x1501, (IntPtr)1, cue); };
            Cursor = Cursors.IBeam;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        public override string Text { get { return Box.Text; } set { Box.Text = value; } }
        protected override void OnClick(EventArgs e) { Box.Focus(); base.OnClick(e); }
        protected override void OnLayout(LayoutEventArgs e)
        {
            int pad = Theme.S(10);
            Box.Location = new Point(pad, (Height - Box.PreferredHeight) / 2 + 1);
            Box.Width = Width - pad * 2;
            base.OnLayout(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            Draw.Setup(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Draw.FillRound(g, r, Theme.F(4), Theme.Panel2);
            using (var p = Theme.Round(r, Theme.F(4))) using (var pen = new Pen(focused ? Theme.Accent : Theme.Grid, focused ? Theme.F(1.4f) : 1)) g.DrawPath(pen, p);
        }
    }
}

namespace Vitals
{
    /// <summary>A small dark dialog that asks for a password.</summary>
    static class Prompt
    {
        public static string Password(IWin32Window owner, string title, string text)
        {
            using (var f = new Form
            {
                Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent, BackColor = Theme.Bg, ForeColor = Theme.Text, ClientSize = new Size(Theme.S(360), Theme.S(150))
            })
            {
                var l = new Label { Text = text, Font = Theme.Font(12.5f), ForeColor = Theme.Text2, AutoSize = false, Location = new Point(Theme.S(18), Theme.S(16)), Size = new Size(Theme.S(324), Theme.S(36)), BackColor = Theme.Bg };
                var box = new Field("Password", true) { Location = new Point(Theme.S(18), Theme.S(54)), Width = Theme.S(324) };
                var ok = new DarkButton("OK") { Location = new Point(Theme.S(18), Theme.S(102)) };
                var cancel = new DarkButton("Cancel") { Location = new Point(Theme.S(18) + ok.Width + Theme.S(8), Theme.S(102)) };
                f.Controls.AddRange(new Control[] { l, box, ok, cancel });
                ok.Click += delegate { f.DialogResult = DialogResult.OK; };
                cancel.Click += delegate { f.DialogResult = DialogResult.Cancel; };
                box.Box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; f.DialogResult = DialogResult.OK; } else if (e.KeyCode == Keys.Escape) f.DialogResult = DialogResult.Cancel; };
                f.Shown += delegate { box.Box.Focus(); try { Theme.TitleBar(f.Handle); } catch { } };
                return f.ShowDialog(owner) == DialogResult.OK && box.Text.Length > 0 ? box.Text : null;
            }
        }
    }
}
