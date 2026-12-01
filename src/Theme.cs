using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SmartClipboard
{
    /// <summary>Color palette, resolved from the user's theme + accent settings.</summary>
    internal class Theme
    {
        public bool Dark;
        public Color Bg, HeaderBg, Surface, SurfaceHover, SurfaceSel, Border, Text, SubText, Accent, AccentText, Input, Danger, Success, Track;
        public int CardRadius, SmallRadius;
        public bool ShowCardBorders, ShowTypeStripe, ShowBadges, ShowMetadata;

        public static Theme Current;
        public static float Scale = 1f;

        public static int S(int v) { return (int)Math.Round(v * Scale); }

        public static readonly string[] AccentNames = { "System", "Blue", "Purple", "Green", "Orange", "Pink", "Red", "Teal", "Custom" };

        static readonly Dictionary<string, int[]> Named = new Dictionary<string, int[]>
        {
            // { dark-mode color, light-mode color }
            { "Blue",   new[] { 0x60CDFF, 0x005FB8 } },
            { "Purple", new[] { 0xC5A3FF, 0x7A4FD6 } },
            { "Green",  new[] { 0x6CCB5F, 0x0F7B0F } },
            { "Orange", new[] { 0xFFB35C, 0xC75100 } },
            { "Pink",   new[] { 0xFF8AC8, 0xBF0077 } },
            { "Red",    new[] { 0xFF8A80, 0xC42B1C } },
            { "Teal",   new[] { 0x4FD8C8, 0x00777A } },
        };

        public static Theme Build(AppSettings s)
        {
            ThemeMode mode = s.Theme;
            if (mode == ThemeMode.System) mode = SystemUsesLightTheme() ? ThemeMode.Light : ThemeMode.Dark;
            bool dark = mode != ThemeMode.Light && mode != ThemeMode.WarmLight;
            var t = new Theme
            {
                Dark = dark,
                ShowCardBorders = s.ShowCardBorders,
                ShowTypeStripe = s.ShowTypeStripe,
                ShowBadges = s.ShowBadges,
                ShowMetadata = s.ShowMetadata,
                CardRadius = s.CornerStyle == CornerStyle.Sharp ? S(3) : s.CornerStyle == CornerStyle.Pill ? S(13) : S(8),
                SmallRadius = s.CornerStyle == CornerStyle.Sharp ? S(2) : s.CornerStyle == CornerStyle.Pill ? S(9) : S(6)
            };

            switch (mode)
            {
                case ThemeMode.Midnight:
                    t.Bg = C(0x0B0D12); t.HeaderBg = C(0x11141C); t.Surface = C(0x161A24); t.Border = C(0x282E3F);
                    t.Text = C(0xF0F4FC); t.SubText = C(0x8D97AC); t.Input = C(0x141822); t.Danger = C(0xFF6B6B);
                    t.Success = C(0x4ADE80); t.Track = C(0x3D465C);
                    break;
                case ThemeMode.Nord:
                    t.Bg = C(0x242933); t.HeaderBg = C(0x2A303C); t.Surface = C(0x2E3440); t.Border = C(0x434C5E);
                    t.Text = C(0xECEFF4); t.SubText = C(0xA5B1C6); t.Input = C(0x2B303B); t.Danger = C(0xBF616A);
                    t.Success = C(0xA3BE8C); t.Track = C(0x4C566A);
                    break;
                case ThemeMode.Dracula:
                    t.Bg = C(0x191A24); t.HeaderBg = C(0x20222F); t.Surface = C(0x252736); t.Border = C(0x3B3E54);
                    t.Text = C(0xF8F8F2); t.SubText = C(0x9FA8C7); t.Input = C(0x21222C); t.Danger = C(0xFF5555);
                    t.Success = C(0x50FA7B); t.Track = C(0x4D526D);
                    break;
                case ThemeMode.WarmLight:
                    t.Bg = C(0xF5F1EB); t.HeaderBg = C(0xEDE7DD); t.Surface = C(0xFFFDF9); t.Border = C(0xDFD7CA);
                    t.Text = C(0x241F1A); t.SubText = C(0x6E655B); t.Input = C(0xFFFDF9); t.Danger = C(0xC42B1C);
                    t.Success = C(0x15803D); t.Track = C(0xC2B8A8);
                    break;
                case ThemeMode.Light:
                    t.Bg = C(0xF3F3F5); t.HeaderBg = C(0xEAECEF); t.Surface = C(0xFFFFFF); t.Border = C(0xDFDFE4);
                    t.Text = C(0x1B1B1E); t.SubText = C(0x5E6068); t.Input = C(0xFFFFFF); t.Danger = C(0xC42B1C);
                    t.Success = C(0x0F7B0F); t.Track = C(0xBDBDC4);
                    break;
                default: // Dark
                    t.Bg = C(0x1B1C20); t.HeaderBg = C(0x212328); t.Surface = C(0x27292F); t.Border = C(0x383B44);
                    t.Text = C(0xF3F4F6); t.SubText = C(0x9CA0AB); t.Input = C(0x22242A); t.Danger = C(0xFF6B6B);
                    t.Success = C(0x4ADE80); t.Track = C(0x525663);
                    break;
            }

            Color customColor;
            int[] named;
            if (string.Equals(s.Accent, "Custom", StringComparison.OrdinalIgnoreCase) && ClipItem.TryParseColor(s.CustomAccentHex ?? "", out customColor))
                t.Accent = Color.FromArgb(255, customColor.R, customColor.G, customColor.B);
            else if (Named.TryGetValue(s.Accent ?? "", out named))
                t.Accent = C(dark ? named[0] : named[1]);
            else
                t.Accent = SystemAccent(dark);

            t.AccentText = Luma(t.Accent) > 0.55 ? Color.Black : Color.White;
            t.SurfaceHover = dark ? Blend(t.Surface, Color.White, 0.06f) : Blend(t.Surface, t.Accent, 0.05f);
            t.SurfaceSel = Blend(t.Surface, t.Accent, dark ? 0.22f : 0.13f);
            return t;
        }

        public static Color AccentSwatchColor(string name, bool dark, string customHex)
        {
            if (name == "Custom")
            {
                Color c;
                if (ClipItem.TryParseColor(customHex ?? "", out c)) return Color.FromArgb(255, c.R, c.G, c.B);
                return C(0x0078D4);
            }
            int[] named;
            if (Named.TryGetValue(name ?? "", out named)) return C(dark ? named[0] : named[1]);
            return SystemAccent(dark);
        }

        public static bool SystemUsesLightTheme()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return v is int && (int)v != 0;
                }
            }
            catch { return false; }
        }

        static Color SystemAccent(bool dark)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
                {
                    var p = k == null ? null : k.GetValue("AccentPalette") as byte[];
                    if (p != null && p.Length >= 32)
                    {
                        int i = dark ? 1 : 4; // Light2 for dark mode, Dark1 for light mode (as Windows 11 does)
                        return Color.FromArgb(p[i * 4], p[i * 4 + 1], p[i * 4 + 2]);
                    }
                }
            }
            catch { }
            return dark ? C(0x60CDFF) : C(0x005FB8);
        }

        public static Color C(int rgb) { return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF); }

        public static Color Blend(Color a, Color b, float t)
        {
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static double Luma(Color c) { return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0; }

        public static int ColorRef(Color c) { return c.R | (c.G << 8) | (c.B << 16); }

        /// <summary>Accent color for each kind of content.</summary>
        public Color TypeColor(ClipItem it)
        {
            if (it.Kind == ClipKind.Image) return C(0x3DD68C);
            if (it.Kind == ClipKind.Files)
            {
                switch (it.Group)
                {
                    case FileGroup.Video: return C(0xFF6B6B);
                    case FileGroup.Image: return C(0x3DD68C);
                    case FileGroup.Audio: return C(0xFF8AC8);
                    case FileGroup.Folder: return C(0xF5B342);
                    default: return C(0x5AA9FF);
                }
            }
            switch (it.TextKind)
            {
                case TextKind.Link: return Dark ? C(0x5CB3FF) : C(0x0067C0);
                case TextKind.Email: return C(0x2EC4B6);
                case TextKind.Code:
                case TextKind.Json: return Dark ? C(0xC39BFF) : C(0x7A4FD6);
                case TextKind.Number: return C(0xFF9F43);
                case TextKind.Path: return C(0xF5B342);
                default: return Accent;
            }
        }
    }

    /// <summary>Segoe Fluent Icons code points.</summary>
    internal static class Glyphs
    {
        public const string Text = "\uE8D2", Link = "\uE71B", Mail = "\uE715", Color = "\uE790", Code = "\uE943",
            Number = "\uE8EF", Folder = "\uE8B7", Image = "\uEB9F", Video = "\uE714", Audio = "\uE8D6", Document = "\uE8A5",
            Search = "\uE721", Settings = "\uE713", Close = "\uE8BB", Pin = "\uE718", Unpin = "\uE77A", Delete = "\uE74D",
            Pause = "\uE769", Play = "\uE768", Paste = "\uE77F", Check = "\uE73E", Clear = "\uE711", OnTop = "\uE8A7",
            Copy = "\uE8C8", Edit = "\uE70F", Tag = "\uE8EC", Add = "\uE710", Sort = "\uE8CB", FolderOpen = "\uE838",
            Palette = "\uE790", Info = "\uE946", History = "\uE81C", Shield = "\uEA18";

        public static string For(ClipItem it)
        {
            if (it.Kind == ClipKind.Image) return Image;
            if (it.Kind == ClipKind.Files)
            {
                switch (it.Group)
                {
                    case FileGroup.Video: return Video;
                    case FileGroup.Image: return Image;
                    case FileGroup.Audio: return Audio;
                    case FileGroup.Folder: return Folder;
                    default: return Document;
                }
            }
            switch (it.TextKind)
            {
                case TextKind.Link: return Link;
                case TextKind.Email: return Mail;
                case TextKind.Color: return Color;
                case TextKind.Code:
                case TextKind.Json: return Code;
                case TextKind.Number: return Number;
                case TextKind.Path: return Folder;
                default: return Text;
            }
        }
    }

    internal static class Fonts
    {
        public static Font Ui, UiSmall, UiSemi, Title, Mono, Icon, IconSmall, IconLarge;
        static FontScale currentScale = (FontScale)(-1);

        public static void Init(FontScale scale = FontScale.Normal)
        {
            if (Ui != null && scale == currentScale) return;
            currentScale = scale;
            float delta = scale == FontScale.Small ? -0.75f : scale == FontScale.Large ? 1.0f : 0f;
            string ui = Has("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
            string semi = Has("Segoe UI Variable Text Semibold") ? "Segoe UI Variable Text Semibold" : null;
            Ui = new Font(ui, 9.75f + delta);
            UiSmall = new Font(ui, 8.25f + delta * 0.7f);
            UiSemi = semi != null ? new Font(semi, 9.75f + delta) : new Font(ui, 9.75f + delta, FontStyle.Bold);
            Title = semi != null ? new Font(semi, 10.5f + delta * 0.5f) : new Font(ui, 10.5f + delta * 0.5f, FontStyle.Bold);
            Mono = new Font(Has("Cascadia Mono") ? "Cascadia Mono" : "Consolas", 9f + delta);
            string ic = Has("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
            Icon = new Font(ic, 11f);
            IconSmall = new Font(ic, 8.5f);
            IconLarge = new Font(ic, 30f);
        }

        static bool Has(string name)
        {
            using (var f = new Font(name, 10f)) return string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal static class Gfx
    {
        public const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
        public const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.TextBoxControl;
        public const TextFormatFlags Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            if (rad <= 0.5f) { p.AddRectangle(r); return p; }
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, Color c, Rectangle r, int rad)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Round(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
            g.SmoothingMode = old;
        }

        public static void DrawRound(Graphics g, Color c, Rectangle r, int rad, float width)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float inset = width / 2f;
            var rf = new RectangleF(r.X + inset, r.Y + inset, r.Width - width, r.Height - width);
            using (var p = Round(rf, rad)) using (var pen = new Pen(c, width)) g.DrawPath(pen, p);
            g.SmoothingMode = old;
        }

        public static void Glyph(Graphics g, string glyph, Font f, Color c, Rectangle r)
        {
            TextRenderer.DrawText(g, glyph, f, r, c, Center);
        }

        /// <summary>High-quality downscale that fits inside maxW×maxH.</summary>
        public static Bitmap Thumb(Image src, int maxW, int maxH)
        {
            double k = Math.Min(1.0, Math.Min(maxW / (double)src.Width, maxH / (double)src.Height));
            int w = Math.Max(1, (int)(src.Width * k)), h = Math.Max(1, (int)(src.Height * k));
            var b = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(b))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, 0, 0, w, h);
            }
            return b;
        }

        public static Bitmap LoadBitmap(string path)
        {
            using (var ms = new MemoryStream(File.ReadAllBytes(path)))
            using (var img = Image.FromStream(ms))
                return new Bitmap(img);
        }

        /// <summary>Draws an image into r (cover = fill and crop, otherwise fit), clipped to rounded corners.</summary>
        public static void DrawImage(Graphics g, Image img, Rectangle r, int radius, bool cover, Color? checkerBg)
        {
            double k = cover ? Math.Max(r.Width / (double)img.Width, r.Height / (double)img.Height)
                             : Math.Min(r.Width / (double)img.Width, r.Height / (double)img.Height);
            int w = (int)Math.Round(img.Width * k), h = (int)Math.Round(img.Height * k);
            var dst = new Rectangle(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
            var state = g.Save();
            using (var p = Round(r, radius))
            {
                g.SetClip(p, CombineMode.Intersect);
                if (checkerBg.HasValue) DrawChecker(g, cover ? r : dst, checkerBg.Value);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(img, dst);
            }
            g.Restore(state);
        }

        public static void DrawChecker(Graphics g, Rectangle r, Color baseColor)
        {
            int cell = Theme.S(6);
            using (var b1 = new SolidBrush(baseColor))
            using (var b2 = new SolidBrush(Theme.Blend(baseColor, Theme.Luma(baseColor) > 0.5 ? Color.Black : Color.White, 0.08f)))
            {
                g.FillRectangle(b1, r);
                for (int y = r.Top; y < r.Bottom; y += cell)
                    for (int x = r.Left + (((y - r.Top) / cell) % 2) * cell; x < r.Right; x += cell * 2)
                        g.FillRectangle(b2, x, y, Math.Min(cell, r.Right - x), Math.Min(cell, r.Bottom - y));
            }
        }
    }

    /// <summary>Themed renderer for all context menus.</summary>
    internal class MenuRenderer : ToolStripProfessionalRenderer
    {
        readonly Theme t;

        public MenuRenderer(Theme t) : base(new MenuColors(t)) { this.t = t; RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? t.Text : t.SubText;
            if (e.Item is ToolStripMenuItem && !string.IsNullOrEmpty(((ToolStripMenuItem)e.Item).ShortcutKeyDisplayString)
                && e.Text == ((ToolStripMenuItem)e.Item).ShortcutKeyDisplayString) e.TextColor = t.SubText;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = t.SubText;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = new Rectangle(e.ImageRectangle.X - 2, e.ImageRectangle.Y - 2, e.ImageRectangle.Width + 4, e.ImageRectangle.Height + 4);
            Gfx.FillRound(e.Graphics, t.Accent, r, Theme.S(4));
            Gfx.Glyph(e.Graphics, Glyphs.Check, Fonts.IconSmall, t.AccentText, r);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            var r = new Rectangle(Theme.S(4), 1, e.Item.Width - Theme.S(8), e.Item.Height - 2);
            Gfx.FillRound(e.Graphics, t.SurfaceHover, r, Theme.S(4));
        }

        class MenuColors : ProfessionalColorTable
        {
            readonly Theme t;
            public MenuColors(Theme t) { this.t = t; UseSystemColors = false; }
            public override Color ToolStripDropDownBackground { get { return t.Surface; } }
            public override Color ImageMarginGradientBegin { get { return t.Surface; } }
            public override Color ImageMarginGradientMiddle { get { return t.Surface; } }
            public override Color ImageMarginGradientEnd { get { return t.Surface; } }
            public override Color MenuBorder { get { return t.Border; } }
            public override Color MenuItemBorder { get { return Color.Transparent; } }
            public override Color MenuItemSelected { get { return t.SurfaceHover; } }
            public override Color MenuItemSelectedGradientBegin { get { return t.SurfaceHover; } }
            public override Color MenuItemSelectedGradientEnd { get { return t.SurfaceHover; } }
            public override Color MenuItemPressedGradientBegin { get { return t.SurfaceHover; } }
            public override Color MenuItemPressedGradientEnd { get { return t.SurfaceHover; } }
            public override Color SeparatorDark { get { return t.Border; } }
            public override Color SeparatorLight { get { return t.Border; } }
        }
    }
}
