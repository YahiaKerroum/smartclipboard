using System;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace SmartClipboard
{
    /// <summary>Large hover preview shown beside the main window (full image, video frame, full text, color values).</summary>
    internal class PreviewForm : Form
    {
        readonly Worker worker;
        ClipItem item;
        Bitmap big;
        Rectangle anchor, host;
        string textCache;

        static int S(int v) { return Theme.S(v); }
        int Pad { get { return S(14); } }

        public PreviewForm(Worker worker)
        {
            this.worker = worker;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            IntPtr h = Handle; // create now so background results can be marshalled back
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST;
                cp.ClassStyle |= Native.CS_DROPSHADOW;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.SetDwm(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, 2);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_MOUSEACTIVATE) { m.Result = (IntPtr)Native.MA_NOACTIVATE; return; }
            if (m.Msg == Native.WM_NCHITTEST) { m.Result = (IntPtr)(-1); return; } // HTTRANSPARENT
            base.WndProc(ref m);
        }

        public ClipItem Item { get { return item; } }

        public void ShowFor(ClipItem it, Rectangle itemScreenRect, Rectangle hostBounds)
        {
            if (it != item)
            {
                item = it;
                textCache = null;
                if (big != null) { big.Dispose(); big = null; }
                LoadBig(it);
            }
            anchor = itemScreenRect;
            host = hostBounds;
            Native.SetDwm(Handle, Native.DWMWA_BORDER_COLOR, Theme.ColorRef(Theme.Current.Border));
            Reposition();
            if (!Visible) Show();
            Invalidate();
        }

        public void HidePreview()
        {
            if (Visible) Hide();
            item = null;
            if (big != null) { big.Dispose(); big = null; }
        }

        void LoadBig(ClipItem it)
        {
            if (it.Kind == ClipKind.Image)
            {
                string p = HistoryStore.ImagePath(it);
                int mw = S(560), mh = S(440);
                worker.Enqueue(() =>
                {
                    Bitmap b = null;
                    try { using (var src = Gfx.LoadBitmap(p)) b = Gfx.Thumb(src, mw, mh); } catch { }
                    Deliver(it, b);
                });
            }
            else if (it.Kind == ClipKind.Files && it.Files.Length > 0)
            {
                string f = it.Files[0];
                int size = S(320);
                worker.Enqueue(() => Deliver(it, ShellInfo.GetThumbnail(f, size)));
            }
        }

        void Deliver(ClipItem it, Bitmap b)
        {
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (it != item) { if (b != null) b.Dispose(); return; }
                    if (big != null) big.Dispose();
                    big = b;
                    if (Visible) { Reposition(); Invalidate(); }
                });
            }
            catch { if (b != null) b.Dispose(); }
        }

        static Size Fit(int w, int h, int maxW, int maxH)
        {
            if (w <= 0 || h <= 0) return new Size(maxW / 2, maxH / 2);
            double k = Math.Min(1.0, Math.Min(maxW / (double)w, maxH / (double)h));
            return new Size(Math.Max(1, (int)(w * k)), Math.Max(1, (int)(h * k)));
        }

        string PreviewText()
        {
            if (textCache != null) return textCache;
            string t = item.Text ?? "";
            if (t.Length > 5000) t = t.Substring(0, 5000) + "…";
            var lines = t.Replace("\r\n", "\n").Split('\n');
            if (lines.Length > 40) t = string.Join("\n", lines.Take(40).ToArray()) + "\n…";
            textCache = t.Replace("\t", "    ");
            return textCache;
        }

        Font TextFont { get { return item.TextKind == TextKind.Code || item.TextKind == TextKind.Json ? Fonts.Mono : Fonts.Ui; } }
        const TextFormatFlags TextFlags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding;

        Size ContentSize()
        {
            int pad = Pad, footer = S(26);
            switch (item.Kind)
            {
                case ClipKind.Image:
                {
                    Size s = big != null ? big.Size : Fit(item.ImageW, item.ImageH, S(560), S(440));
                    return new Size(Math.Max(s.Width, S(200)) + pad * 2, s.Height + pad * 2 + footer);
                }
                case ClipKind.Files:
                {
                    Size s = big != null ? Fit(big.Width, big.Height, S(320), S(240)) : new Size(S(96), S(96));
                    int rows = Math.Min(item.Files.Length, 8) + (item.Files.Length > 8 ? 1 : 0);
                    int w = Math.Max(s.Width, S(360)) + pad * 2;
                    return new Size(w, pad + s.Height + S(12) + rows * S(20) + footer + pad);
                }
                default:
                {
                    if (item.TextKind == TextKind.Color) return new Size(S(280), S(208));
                    int maxW = S(480);
                    Size m = TextRenderer.MeasureText(PreviewText(), TextFont, new Size(maxW - pad * 2, int.MaxValue), TextFlags);
                    int w = Math.Max(S(220), Math.Min(maxW, m.Width + pad * 2 + S(4)));
                    int h = Math.Min(S(480), m.Height + pad * 2 + footer);
                    return new Size(w, h);
                }
            }
        }

        void Reposition()
        {
            if (item == null) return;
            Size sz = ContentSize();
            Rectangle wa = Screen.FromRectangle(host).WorkingArea;
            int x = host.Left - sz.Width - S(10);
            if (x < wa.Left) x = host.Right + S(10);
            if (x + sz.Width > wa.Right) x = wa.Right - sz.Width;
            int y = anchor.Top + anchor.Height / 2 - sz.Height / 2;
            y = Math.Max(wa.Top + S(8), Math.Min(wa.Bottom - sz.Height - S(8), y));
            Bounds = new Rectangle(x, y, sz.Width, sz.Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            g.Clear(t.Surface);
            if (item == null) return;
            int pad = Pad;
            var footerR = new Rectangle(pad, Height - pad - S(18), Width - pad * 2, S(18));
            string footer = "";

            switch (item.Kind)
            {
                case ClipKind.Image:
                {
                    var r = new Rectangle(pad, pad, Width - pad * 2, Height - pad * 2 - S(26));
                    if (big != null) Gfx.DrawImage(g, big, r, S(6), false, Theme.Blend(t.Surface, t.Bg, 0.6f));
                    else Gfx.Glyph(g, Glyphs.Image, Fonts.IconLarge, t.SubText, r);
                    footer = item.ImageW + " × " + item.ImageH + Source();
                    break;
                }
                case ClipKind.Files:
                {
                    Size s = big != null ? Fit(big.Width, big.Height, S(320), S(240)) : new Size(S(96), S(96));
                    var r = new Rectangle((Width - s.Width) / 2, pad, s.Width, s.Height);
                    if (big != null) Gfx.DrawImage(g, big, r, S(6), false, null);
                    else Gfx.Glyph(g, Glyphs.For(item), Fonts.IconLarge, t.TypeColor(item), r);
                    int y = r.Bottom + S(12);
                    foreach (string f in item.Files.Take(8))
                    {
                        TextRenderer.DrawText(g, f, Fonts.Ui, new Rectangle(pad, y, Width - pad * 2, S(20)), t.Text, Gfx.Line | TextFormatFlags.PathEllipsis);
                        y += S(20);
                    }
                    if (item.Files.Length > 8)
                        TextRenderer.DrawText(g, "+ " + (item.Files.Length - 8) + " more", Fonts.Ui, new Rectangle(pad, y, Width - pad * 2, S(20)), t.SubText, Gfx.Line);
                    footer = (item.Meta ?? item.KindLabel) + LabelInfo() + Source();
                    break;
                }
                default:
                    if (item.TextKind == TextKind.Color)
                    {
                        var sw = new Rectangle(pad, pad, Width - pad * 2, S(96));
                        if (item.Swatch.A < 255) Gfx.DrawChecker(g, sw, t.Surface);
                        Gfx.FillRound(g, item.Swatch, sw, t.CardRadius);
                        Gfx.DrawRound(g, Color.FromArgb(50, t.Text), sw, t.CardRadius, 1f);
                        int y = sw.Bottom + S(10);
                        foreach (string fmt in new[] { "HEX", "RGB", "HSL" })
                        {
                            TextRenderer.DrawText(g, fmt, Fonts.UiSmall, new Rectangle(pad, y, S(40), S(20)), t.SubText, Gfx.Line);
                            TextRenderer.DrawText(g, TextTools.ColorAs(item.Swatch, fmt), Fonts.Mono, new Rectangle(pad + S(44), y, Width - pad * 2 - S(44), S(20)), t.Text, Gfx.Line);
                            y += S(22);
                        }
                        return;
                    }
                    var tr = new Rectangle(pad, pad, Width - pad * 2, Height - pad * 2 - S(26));
                    TextRenderer.DrawText(g, PreviewText(), TextFont, tr, item.TextKind == TextKind.Link ? t.TypeColor(item) : t.Text, TextFlags | TextFormatFlags.EndEllipsis);
                    string txt = item.Text ?? "";
                    int words = Regex.Matches(txt, @"\S+").Count;
                    int lines = txt.Split('\n').Length;
                    string extra = "";
                    if (item.TextKind == TextKind.Path)
                    {
                        string pt = txt.Trim();
                        extra = System.IO.Directory.Exists(pt) ? "  \u00B7  Folder" : System.IO.File.Exists(pt) ? "  \u00B7  File exists" : "  \u00B7  Not found";
                    }
                    footer = txt.Length.ToString("N0") + " chars  \u00B7  " + words.ToString("N0") + " words  \u00B7  " + lines.ToString("N0") + (lines == 1 ? " line" : " lines") + extra + LabelInfo() + Source();
                    break;
            }
            using (var p = new Pen(t.Border)) g.DrawLine(p, pad, footerR.Top - S(6), Width - pad, footerR.Top - S(6));
            TextRenderer.DrawText(g, footer, Fonts.UiSmall, footerR, t.SubText, Gfx.Line);
        }

        string LabelInfo() { return string.IsNullOrEmpty(item.Label) ? "" : "  \u00B7  [" + item.Label + "]"; }
        string Source() { return string.IsNullOrEmpty(item.Source) ? "" : "  \u00B7  from " + item.Source; }

        protected override void Dispose(bool disposing)
        {
            if (disposing && big != null) big.Dispose();
            base.Dispose(disposing);
        }
    }
}
