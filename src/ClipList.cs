using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace SmartClipboard
{
    /// <summary>
    /// Owner-drawn, virtualized history list. Never takes keyboard focus on its own, so clicking
    /// an item leaves the app you are typing in focused and the paste lands there.
    /// </summary>
    internal class ClipList : Control
    {
        public List<ClipItem> Items = new List<ClipItem>();
        public readonly List<ClipItem> Selection = new List<ClipItem>(); // in the order the user picked them
        public int CursorIndex = -1;
        public bool KeyboardActive;
        public bool ClickToPaste = true;
        public bool Compact;
        public string EmptyTitle = "", EmptyHint = "";

        public event Action<List<ClipItem>, bool> PasteRequested;     // items, plain text
        public event Action<ClipItem, Point> ContextRequested;          // item, screen point
        public event Action<ClipItem> PinToggled, DeleteRequested, ThumbNeeded;
        public event Action<ClipItem, Rectangle> HoverChanged;          // item (or null), screen rect
        public event Action SelectionChanged;
        public Func<List<ClipItem>, DataObject> DragDataProvider;

        readonly List<int> tops = new List<int>(), heights = new List<int>();
        int contentHeight;
        float scroll, targetScroll;
        readonly Timer anim = new Timer { Interval = 15 };
        int hover = -1, hoverPart;   // hoverPart: 0 body, 1 pin button, 2 delete button
        int anchor = -1, downIndex = -1, lastClickIndex = -1, lastClickTick;
        Point downPt;
        bool scrollDrag, overScrollbar;
        float scrollDragOffset;

        static int S(int v) { return Theme.S(v); }

        public ClipList()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            anim.Tick += (s, e) => Animate();
        }

        // ---------- data ----------

        public void SetItems(List<ClipItem> items)
        {
            ClipItem cur = CursorItem;
            Items = items;
            int before = Selection.Count;
            Selection.RemoveAll(x => !items.Contains(x));
            CursorIndex = cur != null ? items.IndexOf(cur) : -1;
            if (CursorIndex < 0 && KeyboardActive && items.Count > 0) CursorIndex = 0;
            if (anchor >= items.Count) anchor = -1;
            hover = -1;
            Relayout();
            if (before != Selection.Count) RaiseSelection();
        }

        public ClipItem CursorItem { get { return CursorIndex >= 0 && CursorIndex < Items.Count ? Items[CursorIndex] : null; } }

        public void Relayout()
        {
            tops.Clear(); heights.Clear();
            int y = S(2);
            foreach (var it in Items)
            {
                int h = HeightOf(it);
                tops.Add(y); heights.Add(h);
                y += h + S(6);
            }
            contentHeight = y + S(4);
            ClampScroll();
            Invalidate();
        }

        int HeightOf(ClipItem it)
        {
            switch (it.Kind)
            {
                case ClipKind.Image: return Compact ? S(60) : S(92);
                case ClipKind.Files: return Compact ? S(52) : S(72);
                default:
                    if (it.TextKind == TextKind.Code || it.TextKind == TextKind.Json) return Compact ? S(48) : S(72);
                    if (it.TextKind == TextKind.Color) return Compact ? S(46) : S(72);
                    return Compact ? S(46) : S(70);
            }
        }

        Rectangle ItemRect(int i)
        {
            return new Rectangle(S(8), tops[i] - (int)Math.Round(scroll), Width - S(16), heights[i]);
        }

        int HitTest(Point p)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                Rectangle r = ItemRect(i);
                if (r.Bottom < 0) continue;
                if (r.Top > Height) break;
                if (r.Contains(p)) return i;
            }
            return -1;
        }

        Rectangle ButtonsRect(Rectangle r)
        {
            int bw = S(64), bh = S(30);
            return new Rectangle(r.Right - S(8) - bw, r.Top + (r.Height - bh) / 2, bw, bh);
        }

        Rectangle PinButton(Rectangle r) { Rectangle b = ButtonsRect(r); return new Rectangle(b.X + S(2), b.Y + S(2), b.Height - S(4), b.Height - S(4)); }
        Rectangle DeleteButton(Rectangle r) { Rectangle b = ButtonsRect(r); return new Rectangle(b.Right - b.Height + S(2), b.Y + S(2), b.Height - S(4), b.Height - S(4)); }

        // ---------- scrolling ----------

        bool ScrollbarVisible { get { return contentHeight > Height; } }
        float MaxScroll { get { return Math.Max(0, contentHeight - Height); } }

        void ClampScroll()
        {
            targetScroll = Math.Max(0, Math.Min(MaxScroll, targetScroll));
            scroll = Math.Max(0, Math.Min(MaxScroll, scroll));
        }

        void Animate()
        {
            float d = targetScroll - scroll;
            if (Math.Abs(d) < 0.6f) { scroll = targetScroll; anim.Stop(); }
            else scroll += d * 0.3f;
            Invalidate();
        }

        void ScrollTo(float y)
        {
            targetScroll = y;
            ClampScroll();
            anim.Start();
        }

        public void EnsureVisible(int i)
        {
            if (i < 0 || i >= tops.Count) return;
            int top = tops[i] - S(4), bottom = tops[i] + heights[i] + S(4);
            if (top < targetScroll) ScrollTo(top);
            else if (bottom > targetScroll + Height) ScrollTo(bottom - Height);
        }

        Rectangle ThumbRect()
        {
            float h = Height;
            int th = Math.Max(S(32), (int)(h * h / contentHeight));
            int ty = MaxScroll <= 0 ? 0 : (int)((h - th) * (scroll / MaxScroll));
            int w = overScrollbar || scrollDrag ? S(6) : S(3);
            return new Rectangle(Width - S(2) - w, ty, w, th);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            SetHover(-1, 0);
            ScrollTo(targetScroll - e.Delta / 120f * S(96));
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); ClampScroll(); }

        // ---------- selection ----------

        void RaiseSelection() { if (SelectionChanged != null) SelectionChanged(); }

        public void ClearSelection()
        {
            if (Selection.Count == 0) return;
            Selection.Clear();
            Invalidate();
            RaiseSelection();
        }

        public void SelectAll()
        {
            foreach (var it in Items) if (!Selection.Contains(it)) Selection.Add(it);
            Invalidate();
            RaiseSelection();
        }

        void Toggle(ClipItem it)
        {
            if (!Selection.Remove(it)) Selection.Add(it);
        }

        public void ToggleCursor()
        {
            if (CursorItem == null) return;
            Toggle(CursorItem);
            anchor = CursorIndex;
            Invalidate();
            RaiseSelection();
        }

        void SelectRange(int from, int to)
        {
            int step = to >= from ? 1 : -1;
            for (int k = from; ; k += step)
            {
                if (!Selection.Contains(Items[k])) Selection.Add(Items[k]);
                if (k == to) break;
            }
        }

        /// <summary>Arrow-key navigation; with extend=true behaves like Shift+arrows in Explorer.</summary>
        public void MoveCursor(int delta, bool extend)
        {
            if (Items.Count == 0) return;
            int old = CursorIndex;
            int n = old < 0 ? (delta > 0 ? 0 : Items.Count - 1) : Math.Max(0, Math.Min(Items.Count - 1, old + delta));
            if (extend)
            {
                if (anchor < 0) anchor = old < 0 ? n : old;
                var keep = Selection.Where(x => { int ix = Items.IndexOf(x); return ix < Math.Min(anchor, old < 0 ? anchor : old) || ix > Math.Max(anchor, old < 0 ? anchor : old); }).ToList();
                Selection.Clear();
                Selection.AddRange(keep);
                SelectRange(anchor, n);
                RaiseSelection();
            }
            else anchor = n;
            CursorIndex = n;
            EnsureVisible(n);
            Invalidate();
        }

        // ---------- mouse ----------

        void SetHover(int idx, int part)
        {
            if (idx == hover && part == hoverPart) return;
            bool itemChanged = idx != hover;
            hover = idx; hoverPart = part;
            Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
            if (itemChanged && HoverChanged != null)
                HoverChanged(idx >= 0 ? Items[idx] : null, idx >= 0 ? RectangleToScreen(ItemRect(idx)) : Rectangle.Empty);
        }

        void UpdateHover(Point p)
        {
            bool sb = ScrollbarVisible && p.X >= Width - S(12);
            if (sb != overScrollbar) { overScrollbar = sb; Invalidate(); }
            int idx = sb ? -1 : HitTest(p);
            int part = 0;
            if (idx >= 0)
            {
                Rectangle r = ItemRect(idx);
                if (PinButton(r).Contains(p)) part = 1;
                else if (DeleteButton(r).Contains(p)) part = 2;
            }
            SetHover(idx, part);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (scrollDrag)
            {
                float track = Height - ThumbRect().Height;
                float y = e.Y - scrollDragOffset;
                scroll = targetScroll = track <= 0 ? 0 : y / track * MaxScroll;
                ClampScroll();
                Invalidate();
                return;
            }
            if (e.Button == MouseButtons.Left && downIndex >= 0 && downIndex < Items.Count)
            {
                Size ds = SystemInformation.DragSize;
                if (Math.Abs(e.X - downPt.X) > ds.Width || Math.Abs(e.Y - downPt.Y) > ds.Height)
                {
                    int idx = downIndex;
                    downIndex = -1;
                    StartDrag(idx);
                    return;
                }
            }
            UpdateHover(e.Location);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!scrollDrag) { overScrollbar = false; SetHover(-1, 0); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && ScrollbarVisible && e.X >= Width - S(12))
            {
                Rectangle th = ThumbRect();
                if (e.Y >= th.Top && e.Y <= th.Bottom) scrollDragOffset = e.Y - th.Top;
                else
                {
                    scrollDragOffset = th.Height / 2f;
                    float track = Height - th.Height;
                    scroll = targetScroll = track <= 0 ? 0 : (e.Y - scrollDragOffset) / track * MaxScroll;
                    ClampScroll();
                }
                scrollDrag = true;
                Invalidate();
                return;
            }
            downPt = e.Location;
            downIndex = HitTest(e.Location);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (scrollDrag) { scrollDrag = false; Invalidate(); return; }
            int idx = HitTest(e.Location);
            int down = downIndex;
            downIndex = -1;
            if (idx < 0 || idx != down) return;

            ClipItem it = Items[idx];
            Rectangle r = ItemRect(idx);
            Keys mods = ModifierKeys;
            bool ctrl = (mods & Keys.Control) != 0, alt = (mods & Keys.Alt) != 0, shift = (mods & Keys.Shift) != 0;

            if (e.Button == MouseButtons.Left)
            {
                if (mods == Keys.None && PinButton(r).Contains(e.Location)) { if (PinToggled != null) PinToggled(it); return; }
                if (mods == Keys.None && DeleteButton(r).Contains(e.Location)) { if (DeleteRequested != null) DeleteRequested(it); return; }

                if (shift || (ctrl && alt))
                {
                    SelectRange(anchor >= 0 && anchor < Items.Count ? anchor : idx, idx);
                    CursorIndex = idx;
                    RaiseSelection();
                }
                else if (ctrl)
                {
                    Toggle(it);
                    anchor = CursorIndex = idx;
                    RaiseSelection();
                }
                else if (ClickToPaste)
                {
                    // Ignore the second click of a double-click so it doesn't paste twice.
                    bool isDouble = idx == lastClickIndex && unchecked(Environment.TickCount - lastClickTick) < SystemInformation.DoubleClickTime;
                    lastClickIndex = idx; lastClickTick = Environment.TickCount;
                    anchor = CursorIndex = idx;
                    if (!isDouble) RequestPaste(Selection.Contains(it) ? new List<ClipItem>(Selection) : new List<ClipItem> { it }, false);
                }
                else
                {
                    Selection.Clear();
                    Selection.Add(it);
                    anchor = CursorIndex = idx;
                    RaiseSelection();
                }
                Invalidate();
            }
            else if (e.Button == MouseButtons.Middle)
            {
                RequestPaste(new List<ClipItem> { it }, true);
            }
            else if (e.Button == MouseButtons.Right)
            {
                CursorIndex = idx;
                if (!Selection.Contains(it) && Selection.Count > 0) { Selection.Clear(); RaiseSelection(); }
                Invalidate();
                if (ContextRequested != null) ContextRequested(it, PointToScreen(e.Location));
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (ClickToPaste || e.Button != MouseButtons.Left) return;
            int idx = HitTest(e.Location);
            if (idx >= 0) RequestPaste(Selection.Count > 1 && Selection.Contains(Items[idx]) ? new List<ClipItem>(Selection) : new List<ClipItem> { Items[idx] }, false);
        }

        void RequestPaste(List<ClipItem> items, bool plain)
        {
            if (PasteRequested != null) PasteRequested(items, plain);
        }

        public Rectangle CursorScreenRect()
        {
            return CursorIndex >= 0 && CursorIndex < tops.Count ? RectangleToScreen(ItemRect(CursorIndex)) : RectangleToScreen(ClientRectangle);
        }

        void StartDrag(int idx)
        {
            if (DragDataProvider == null) return;
            ClipItem it = Items[idx];
            var items = Selection.Count > 1 && Selection.Contains(it) ? new List<ClipItem>(Selection) : new List<ClipItem> { it };
            SetHover(-1, 0);
            DataObject d = DragDataProvider(items);
            if (d != null) DoDragDrop(d, DragDropEffects.Copy);
        }

        // ---------- painting ----------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme t = Theme.Current;
            g.Clear(t.Bg);

            if (Items.Count == 0) { PaintEmpty(g, t); return; }

            for (int i = 0; i < Items.Count; i++)
            {
                Rectangle r = ItemRect(i);
                if (r.Bottom < 0) continue;
                if (r.Top > Height) break;
                PaintItem(g, t, i, r);
            }

            if (ScrollbarVisible)
            {
                Rectangle th = ThumbRect();
                Gfx.FillRound(g, overScrollbar || scrollDrag ? t.SubText : t.Track, th, th.Width / 2);
            }
        }

        void PaintEmpty(Graphics g, Theme t)
        {
            int cy = Height / 2 - S(40);
            Gfx.Glyph(g, Glyphs.Paste, Fonts.IconLarge, t.SubText, new Rectangle(0, cy - S(30), Width, S(60)));
            TextRenderer.DrawText(g, EmptyTitle, Fonts.UiSemi, new Rectangle(S(20), cy + S(36), Width - S(40), S(24)), t.Text, Gfx.Center);
            TextRenderer.DrawText(g, EmptyHint, Fonts.Ui, new Rectangle(S(28), cy + S(62), Width - S(56), S(60)), t.SubText,
                Gfx.Wrap | TextFormatFlags.HorizontalCenter);
        }

        void PaintItem(Graphics g, Theme t, int i, Rectangle r)
        {
            ClipItem it = Items[i];
            int selIndex = Selection.IndexOf(it);
            bool sel = selIndex >= 0, hov = i == hover, cur = KeyboardActive && i == CursorIndex;
            Color fill = sel ? t.SurfaceSel : hov ? t.SurfaceHover : t.Surface;
            int rad = S(8);

            Gfx.FillRound(g, fill, r, rad);
            if (sel) Gfx.DrawRound(g, t.Accent, r, rad, Math.Max(1.5f, 1.5f * Theme.Scale));
            else if (cur) Gfx.DrawRound(g, Theme.Blend(fill, t.Accent, 0.7f), r, rad, Math.Max(1.5f, 1.5f * Theme.Scale));
            else if (!t.Dark) Gfx.DrawRound(g, t.Border, r, rad, 1f);

            // Visual on the left: glyph tile, color swatch, image or file thumbnail
            Rectangle vis = VisualRect(it, r);
            PaintVisual(g, t, it, vis, fill);

            int tx = vis.Right + S(12);
            int rightPad = S(30);
            int metaH = S(16);
            var titleR = new Rectangle(tx, r.Top + S(9), r.Right - rightPad - tx, r.Height - S(18) - metaH - S(2));
            var metaR = new Rectangle(tx, r.Bottom - S(8) - metaH, r.Right - S(12) - tx, metaH);
            PaintTitle(g, t, it, titleR);

            string meta = it.KindLabel;
            if (!string.IsNullOrEmpty(it.Meta)) meta += "  ·  " + it.Meta;
            if (!string.IsNullOrEmpty(it.Source)) meta += "  ·  " + it.Source;
            meta += "  ·  " + ShellInfo.TimeAgo(it.Time);
            TextRenderer.DrawText(g, meta, Fonts.UiSmall, metaR, t.SubText, Gfx.Line);

            if (it.Pinned && !hov)
                Gfx.Glyph(g, Glyphs.Pin, Fonts.IconSmall, t.Accent, new Rectangle(r.Right - S(26), r.Top + S(6), S(18), S(18)));

            if (sel)
            {
                // Selection order badge — this is the order multi-paste uses.
                var b = new Rectangle(r.Left + S(3), r.Top + S(3), S(18), S(18));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var br = new SolidBrush(t.Accent)) g.FillEllipse(br, b);
                g.SmoothingMode = SmoothingMode.None;
                TextRenderer.DrawText(g, (selIndex + 1).ToString(), Fonts.UiSmall, b, t.AccentText, Gfx.Center);
            }

            if (hov && !overScrollbar)
            {
                Rectangle br = ButtonsRect(r);
                Gfx.FillRound(g, t.Bg, br, br.Height / 2);
                Rectangle pin = PinButton(r), del = DeleteButton(r);
                if (hoverPart == 1) Gfx.FillRound(g, t.SurfaceHover, pin, pin.Height / 2);
                if (hoverPart == 2) Gfx.FillRound(g, t.SurfaceHover, del, del.Height / 2);
                Gfx.Glyph(g, it.Pinned ? Glyphs.Unpin : Glyphs.Pin, Fonts.IconSmall, it.Pinned || hoverPart == 1 ? t.Accent : t.SubText, pin);
                Gfx.Glyph(g, Glyphs.Delete, Fonts.IconSmall, hoverPart == 2 ? t.Danger : t.SubText, del);
            }
        }

        Rectangle VisualRect(ClipItem it, Rectangle r)
        {
            int pad = S(10);
            if (it.Kind == ClipKind.Image)
            {
                int h = r.Height - pad * 2;
                return new Rectangle(r.Left + pad, r.Top + pad, (int)(h * 1.45), h);
            }
            if (it.Kind == ClipKind.Files)
            {
                int h = r.Height - pad * 2;
                return new Rectangle(r.Left + pad, r.Top + pad, h, h);
            }
            int s = Compact ? S(28) : S(36);
            return new Rectangle(r.Left + pad, r.Top + (Compact ? (r.Height - s) / 2 : pad), s, s);
        }

        void PaintVisual(Graphics g, Theme t, ClipItem it, Rectangle vis, Color fill)
        {
            Color tc = t.TypeColor(it);
            int rad = S(6);
            if (it.Kind == ClipKind.Text && it.TextKind == TextKind.Color)
            {
                if (it.Swatch.A < 255) Gfx.DrawChecker(g, vis, fill);
                Gfx.FillRound(g, it.Swatch, vis, rad);
                Gfx.DrawRound(g, Color.FromArgb(60, t.Text), vis, rad, 1f);
                return;
            }

            if (it.Kind != ClipKind.Text && !it.ThumbRequested && ThumbNeeded != null) ThumbNeeded(it);

            if (it.Kind != ClipKind.Text && it.Thumb != null)
            {
                bool isPhoto = it.Kind == ClipKind.Image || it.Group == FileGroup.Video || it.Group == FileGroup.Image;
                if (isPhoto)
                {
                    Gfx.FillRound(g, Theme.Blend(fill, t.Bg, 0.6f), vis, rad);
                    Gfx.DrawImage(g, it.Thumb, vis, rad, true, null);
                }
                else Gfx.DrawImage(g, it.Thumb, Rectangle.Inflate(vis, -S(4), -S(4)), 0, false, null);

                if (it.Kind == ClipKind.Files && it.Group == FileGroup.Video)
                {
                    int ps = S(22);
                    var pr = new Rectangle(vis.X + (vis.Width - ps) / 2, vis.Y + (vis.Height - ps) / 2, ps, ps);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillEllipse(b, pr);
                    g.SmoothingMode = SmoothingMode.None;
                    Gfx.Glyph(g, Glyphs.Play, Fonts.IconSmall, Color.White, new Rectangle(pr.X + S(1), pr.Y, pr.Width, pr.Height));
                }
            }
            else
            {
                Gfx.FillRound(g, Theme.Blend(fill, tc, t.Dark ? 0.16f : 0.12f), vis, rad);
                Gfx.Glyph(g, Glyphs.For(it), it.Kind == ClipKind.Text ? Fonts.Icon : Fonts.Icon, tc, vis);
            }

            if (it.Kind == ClipKind.Files && it.Files.Length > 1)
            {
                string n = it.Files.Length > 99 ? "99+" : it.Files.Length.ToString();
                Size sz = TextRenderer.MeasureText(n, Fonts.UiSmall);
                var b = new Rectangle(vis.Right - sz.Width - S(8), vis.Bottom - S(16), sz.Width + S(8), S(16));
                Gfx.FillRound(g, t.Accent, b, S(8));
                TextRenderer.DrawText(g, n, Fonts.UiSmall, b, t.AccentText, Gfx.Center);
            }
        }

        void PaintTitle(Graphics g, Theme t, ClipItem it, Rectangle r)
        {
            if (it.Kind == ClipKind.Files)
            {
                int lh = S(18);
                TextRenderer.DrawText(g, it.Preview, Fonts.UiSemi, new Rectangle(r.X, r.Y, r.Width, lh), t.Text, Gfx.Line | TextFormatFlags.PathEllipsis);
                if (!Compact)
                    TextRenderer.DrawText(g, it.FileSubtitle, Fonts.UiSmall, new Rectangle(r.X, r.Y + lh + S(2), r.Width, S(16)), t.SubText, Gfx.Line | TextFormatFlags.PathEllipsis);
                return;
            }
            if (it.Kind == ClipKind.Image)
            {
                string dims = it.ImageW > 0 ? it.ImageW + " × " + it.ImageH : "";
                TextRenderer.DrawText(g, "Image", Fonts.UiSemi, new Rectangle(r.X, r.Y, r.Width, S(18)), t.Text, Gfx.Line);
                TextRenderer.DrawText(g, dims, Fonts.UiSmall, new Rectangle(r.X, r.Y + S(20), r.Width, S(16)), t.SubText, Gfx.Line);
                return;
            }
            switch (it.TextKind)
            {
                case TextKind.Code:
                case TextKind.Json:
                    TextRenderer.DrawText(g, it.Preview, Fonts.Mono, r, t.Text,
                        (Compact ? Gfx.Line : TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis) | TextFormatFlags.ExpandTabs);
                    break;
                case TextKind.Color:
                    TextRenderer.DrawText(g, it.Text.Trim(), Fonts.UiSemi, new Rectangle(r.X, r.Y, r.Width, S(18)), t.Text, Gfx.Line);
                    if (!Compact)
                        TextRenderer.DrawText(g, TextTools.ColorAs(it.Swatch, "RGB"), Fonts.UiSmall, new Rectangle(r.X, r.Y + S(20), r.Width, S(16)), t.SubText, Gfx.Line);
                    break;
                case TextKind.Link:
                    TextRenderer.DrawText(g, it.Preview, Fonts.Ui, r, t.TypeColor(it), Compact ? Gfx.Line : Gfx.Wrap);
                    break;
                default:
                    TextRenderer.DrawText(g, it.Preview, Fonts.Ui, r, t.Text, Compact ? Gfx.Line : Gfx.Wrap);
                    break;
            }
        }
    }
}
