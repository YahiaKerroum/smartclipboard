using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace SmartClipboard
{
    /// <summary>Base for custom-painted controls that must never steal focus.</summary>
    internal class FlatControl : Control
    {
        public FlatControl()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected static int S(int v) { return Theme.S(v); }
    }

    internal class GlyphButton : FlatControl
    {
        string glyph;
        bool hover, toggled;
        public Font GlyphFont = Fonts.Icon;
        public Color? BgOverride;

        public GlyphButton(string glyph) { this.glyph = glyph; Cursor = Cursors.Hand; Size = new Size(S(32), S(32)); }

        public string Glyph { get { return glyph; } set { glyph = value; Invalidate(); } }
        public bool Toggled { get { return toggled; } set { toggled = value; Invalidate(); } }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Color bg = BgOverride ?? (Parent != null ? Parent.BackColor : t.Bg);
            e.Graphics.Clear(bg);
            if (hover) Gfx.FillRound(e.Graphics, t.SurfaceHover, ClientRectangle, t.SmallRadius);
            Gfx.Glyph(e.Graphics, glyph, GlyphFont, toggled ? t.Accent : hover ? t.Text : t.SubText, ClientRectangle);
        }
    }

    /// <summary>Rounded search field with a cue banner and clear button.</summary>
    internal class SearchBox : FlatControl
    {
        public readonly TextBox Box = new TextBox();
        readonly GlyphButton clear = new GlyphButton(Glyphs.Clear);

        public SearchBox()
        {
            Box.BorderStyle = BorderStyle.None;
            Box.Font = Fonts.Ui;
            Box.HandleCreated += (s, e) => Native.SendMessage(Box.Handle, Native.EM_SETCUEBANNER, (IntPtr)1, "Search clipboard, apps, or labels…");
            Box.TextChanged += (s, e) => { clear.Visible = Box.TextLength > 0; };
            Box.GotFocus += (s, e) => Invalidate();
            Box.LostFocus += (s, e) => Invalidate();
            clear.GlyphFont = Fonts.IconSmall;
            clear.Visible = false;
            clear.Click += (s, e) => Box.Clear();
            Controls.Add(Box);
            Controls.Add(clear);
            Height = S(36);
            ApplyTheme();
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Current.Input;
            Box.Font = Fonts.Ui;
            Box.BackColor = Theme.Current.Input;
            Box.ForeColor = Theme.Current.Text;
            clear.BgOverride = Theme.Current.Input;
            PerformLayout();
            Invalidate(true);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int cb = Height - S(10);
            clear.Bounds = new Rectangle(Width - cb - S(5), S(5), cb, cb);
            Box.Left = S(34);
            Box.Width = clear.Left - Box.Left - S(4);
            Box.Top = (Height - Box.Height) / 2;
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Box.Focus(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : t.Bg);
            var r = new Rectangle(0, 0, Width, Height);
            int rad = t.SmallRadius;
            Gfx.FillRound(g, t.Input, r, rad);
            Gfx.DrawRound(g, Box.Focused ? t.Accent : t.Border, r, rad, Box.Focused ? 1.5f : 1f);
            Gfx.Glyph(g, Glyphs.Search, Fonts.IconSmall, Box.Focused ? t.Accent : t.SubText, new Rectangle(S(8), 0, S(22), Height));
        }
    }

    /// <summary>Row of filter chips: All, Text, Code, Images, Files, Links, Pinned.</summary>
    internal class FilterBar : FlatControl
    {
        public static readonly string[] Labels = { "All", "Text", "Code", "Images", "Files", "Links", "Pinned" };
        public int Selected;
        public event Action Changed;
        readonly List<Rectangle> chips = new List<Rectangle>();
        int hover = -1;

        public FilterBar() { Height = S(28); Cursor = Cursors.Hand; }

        public void Cycle(int dir)
        {
            Selected = (Selected + dir + Labels.Length) % Labels.Length;
            Invalidate();
            if (Changed != null) Changed();
        }

        void Measure(Graphics g)
        {
            chips.Clear();
            int x = 0;
            int pad = S(16);
            int gap = S(5);
            int total = 0;
            var widths = new int[Labels.Length];
            for (int i = 0; i < Labels.Length; i++)
            {
                widths[i] = TextRenderer.MeasureText(g, Labels[i], Fonts.UiSmall, Size.Empty, TextFormatFlags.NoPadding).Width + pad;
                total += widths[i] + (i > 0 ? gap : 0);
            }
            if (total > Width && Width > 0)
            {
                pad = Math.Max(S(10), pad - (total - Width) / Labels.Length);
                gap = S(3);
            }
            for (int i = 0; i < Labels.Length; i++)
            {
                int w = TextRenderer.MeasureText(g, Labels[i], Fonts.UiSmall, Size.Empty, TextFormatFlags.NoPadding).Width + pad;
                chips.Add(new Rectangle(x, 0, w, Height));
                x += w + gap;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = chips.FindIndex(r => r.Contains(e.Location));
            if (h != hover) { hover = h; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int h = chips.FindIndex(r => r.Contains(e.Location));
            if (h >= 0 && h != Selected)
            {
                Selected = h;
                Invalidate();
                if (Changed != null) Changed();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : t.Bg);
            Measure(g);
            for (int i = 0; i < chips.Count; i++)
            {
                Rectangle r = chips[i];
                bool sel = i == Selected;
                int rad = t.SmallRadius == S(2) ? S(3) : r.Height / 2;
                Color fill = sel ? t.Accent : i == hover ? t.SurfaceHover : t.Surface;
                Gfx.FillRound(g, fill, r, rad);
                if (!sel) Gfx.DrawRound(g, t.Border, r, rad, 1f);
                TextRenderer.DrawText(g, Labels[i], Fonts.UiSmall, r, sel ? t.AccentText : t.Text, Gfx.Center);
            }
        }
    }

    /// <summary>Status line; turns into the multi-paste action bar when items are selected.</summary>
    internal class BottomBar : FlatControl
    {
        public int SelectedCount, TotalCount;
        public bool Paused, SelectionAllFiles;
        public int Limit;
        public SortMode SortBy = SortMode.Recent;
        public string Hotkey = "";
        public event Action PasteClicked, PlainClicked, CopyPathsClicked, ClearClicked, ResumeClicked, SortClicked;
        /// <summary>Raised with the screen point to drop the history-limit menu at.</summary>
        public event Action<Point> LimitClicked;

        class Btn { public Rectangle R; public string Text; public bool Primary; public Action Click; }
        readonly List<Btn> buttons = new List<Btn>();
        int hover = -1;

        public BottomBar() { Height = S(46); }

        void LayoutButtons(Graphics g)
        {
            buttons.Clear();
            var defs = new List<Btn>();
            bool narrow = Width < S(385);
            if (SelectedCount > 0)
            {
                defs.Add(new Btn { Text = "Clear", Click = () => Fire(ClearClicked) });
                if (SelectionAllFiles)
                {
                    defs.Add(new Btn { Text = narrow ? "Copy path" : (SelectedCount > 1 ? "Copy paths" : "Copy path"), Click = () => Fire(CopyPathsClicked) });
                    defs.Add(new Btn { Text = narrow ? "As text" : (SelectedCount > 1 ? "Paste paths" : "Paste path"), Click = () => Fire(PlainClicked) });
                }
                else
                {
                    defs.Add(new Btn { Text = narrow ? "Plain" : "Plain text", Click = () => Fire(PlainClicked) });
                }
                defs.Add(new Btn { Text = SelectedCount > 1 ? "Paste " + SelectedCount : "Paste", Primary = true, Click = () => Fire(PasteClicked) });
            }
            else
            {
                if (!narrow)
                    defs.Add(new Btn { Text = SortBy == SortMode.MostUsed ? "Most used" : "Recent", Click = () => Fire(SortClicked) });
                Btn limit = new Btn { Text = "Limit " + Limit + " \u25BE" };
                limit.Click = () => { if (LimitClicked != null) LimitClicked(PointToScreen(new Point(limit.R.Left, limit.R.Top))); };
                defs.Add(limit);
                if (Paused) defs.Add(new Btn { Text = "Resume", Primary = true, Click = () => Fire(ResumeClicked) });
            }

            int h = S(30), x = Width - S(10), y = (Height - h) / 2;
            for (int i = defs.Count - 1; i >= 0; i--)
            {
                int w = TextRenderer.MeasureText(g, defs[i].Text, Fonts.UiSemi, Size.Empty, TextFormatFlags.NoPadding).Width + S(20);
                x -= w;
                defs[i].R = new Rectangle(x, y, w, h);
                x -= S(6);
            }
            buttons.AddRange(defs);
        }

        static void Fire(Action a) { if (a != null) a(); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = buttons.FindIndex(b => b.R.Contains(e.Location));
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            if (h != hover) { hover = h; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            Btn b = buttons.Find(x => x.R.Contains(e.Location));
            if (b != null && e.Button == MouseButtons.Left) b.Click();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            g.Clear(t.HeaderBg);
            using (var p = new Pen(t.Border)) g.DrawLine(p, 0, 0, Width, 0);
            LayoutButtons(g);

            int textRight = buttons.Count > 0 ? buttons[0].R.Left - S(8) : Width - S(12);
            var tr = new Rectangle(S(14), 0, Math.Max(0, textRight - S(14)), Height);
            if (SelectedCount > 0)
            {
                TextRenderer.DrawText(g, SelectedCount + " selected", Fonts.UiSemi, tr, t.Text, Gfx.Line);
            }
            else if (Paused)
            {
                TextRenderer.DrawText(g, "Capture paused", Fonts.UiSemi, tr, t.Danger, Gfx.Line);
            }
            else
            {
                string s = TotalCount == 1 ? "1 item" : TotalCount + " items";
                Size sz = TextRenderer.MeasureText(g, s, Fonts.UiSemi, Size.Empty, TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, s, Fonts.UiSemi, tr, t.Text, Gfx.Line);
                if (tr.Width - sz.Width > S(50))
                {
                    var hr = new Rectangle(tr.X + sz.Width + S(10), 0, tr.Width - sz.Width - S(10), Height);
                    TextRenderer.DrawText(g, Hotkey, Fonts.UiSmall, hr, t.SubText, Gfx.Line);
                }
            }

            for (int i = 0; i < buttons.Count; i++)
            {
                Btn b = buttons[i];
                Color fill = b.Primary ? (i == hover ? Theme.Blend(t.Accent, t.Text, 0.12f) : t.Accent) : (i == hover ? t.SurfaceHover : t.Surface);
                Gfx.FillRound(g, fill, b.R, t.SmallRadius);
                if (!b.Primary) Gfx.DrawRound(g, t.Border, b.R, t.SmallRadius, 1f);
                TextRenderer.DrawText(g, b.Text, Fonts.UiSemi, b.R, b.Primary ? t.AccentText : t.Text, Gfx.Center);
            }
        }
    }
}
