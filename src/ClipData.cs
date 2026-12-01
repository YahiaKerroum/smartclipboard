using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace SmartClipboard
{
    /// <summary>Turns clipboard data into history items, and items back into clipboard data.</summary>
    internal static class ClipData
    {
        const int MaxTextLength = 4000000;
        const int MaxRichLength = 4000000;

        /// <summary>
        /// True when the source app asked clipboard managers to skip this content
        /// (password managers, Windows' own "don't include in history" flag, etc.).
        /// </summary>
        public static bool IsPrivate(IDataObject d)
        {
            string[] formats;
            try { formats = d.GetFormats(false); } catch { return false; }
            foreach (string f in formats)
            {
                if (f == "ExcludeClipboardContentFromMonitorProcessing" || f == "Clipboard Viewer Ignore") return true;
                if (f == "CanIncludeInClipboardHistory")
                {
                    try
                    {
                        var ms = d.GetData(f) as MemoryStream;
                        if (ms != null && ms.Length >= 4)
                        {
                            byte[] b = ms.ToArray();
                            if (BitConverter.ToInt32(b, 0) == 0) return true;
                        }
                    }
                    catch { }
                }
            }
            return false;
        }

        public static ClipItem Read(IDataObject d, AppSettings s)
        {
            if (s.CaptureFiles && d.GetDataPresent(DataFormats.FileDrop))
            {
                var files = d.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0)
                    return new ClipItem { Kind = ClipKind.Files, Files = files, Hash = "F:" + ClipItem.Md5(string.Join("|", files)) };
            }

            string text = null;
            if (d.GetDataPresent(DataFormats.UnicodeText)) text = d.GetData(DataFormats.UnicodeText) as string;
            else if (d.GetDataPresent(DataFormats.Text)) text = d.GetData(DataFormats.Text) as string;
            if (!string.IsNullOrEmpty(text) && text.Trim().Length > 0)
            {
                if (text.Length > MaxTextLength) text = text.Substring(0, MaxTextLength);
                var it = new ClipItem { Kind = ClipKind.Text, Text = text, Hash = "T:" + ClipItem.Md5(text) };
                try
                {
                    if (d.GetDataPresent(DataFormats.Html)) { var h = d.GetData(DataFormats.Html) as string; if (h != null && h.Length < MaxRichLength) it.Html = h; }
                    if (d.GetDataPresent(DataFormats.Rtf)) { var r = d.GetData(DataFormats.Rtf) as string; if (r != null && r.Length < MaxRichLength) it.Rtf = r; }
                }
                catch { }
                it.Classify();
                return it;
            }

            if (s.CaptureImages)
            {
                Bitmap bmp = null;
                byte[] png = null;
                try
                {
                    if (d.GetDataPresent("PNG"))
                    {
                        var ms = d.GetData("PNG") as MemoryStream;
                        if (ms != null)
                        {
                            png = ms.ToArray();
                            using (var tmp = new MemoryStream(png)) using (var img = Image.FromStream(tmp)) bmp = new Bitmap(img);
                        }
                    }
                }
                catch { png = null; bmp = null; }

                if (bmp == null && (d.GetDataPresent(DataFormats.Bitmap) || d.GetDataPresent(DataFormats.Dib)))
                {
                    try
                    {
                        var img = d.GetData(DataFormats.Bitmap, true) as Image;
                        if (img == null) img = Clipboard.GetImage();
                        if (img != null)
                        {
                            bmp = new Bitmap(img);
                            using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); png = ms.ToArray(); }
                        }
                    }
                    catch { bmp = null; png = null; }
                }

                if (bmp != null && png != null)
                {
                    var it = new ClipItem
                    {
                        Kind = ClipKind.Image,
                        PngBytes = png,
                        ImageW = bmp.Width,
                        ImageH = bmp.Height,
                        Hash = "I:" + ClipItem.Md5(png),
                        Thumb = Gfx.Thumb(bmp, Theme.S(208), Theme.S(152)),
                        ThumbRequested = true
                    };
                    bmp.Dispose();
                    return it;
                }
            }
            return null;
        }

        // ---------- building clipboard data for pasting ----------

        /// <summary>
        /// One clipboard payload per paste. Text items are merged into a single paste
        /// (joined by the separator); files are merged into one file list; mixed
        /// selections are pasted one after another.
        /// </summary>
        public static List<DataObject> BuildPasteSteps(List<ClipItem> items, bool plain, AppSettings s)
        {
            var steps = new List<DataObject>();
            if (items.Count == 0) return steps;
            bool allText = items.All(x => x.Kind == ClipKind.Text);
            bool allFiles = items.All(x => x.Kind == ClipKind.Files);

            if (allText)
            {
                if (items.Count == 1) steps.Add(TextData(items[0].Text, plain || !s.KeepFormatting ? null : items[0]));
                else steps.Add(TextData(string.Join(s.SeparatorText, items.Select(x => x.Text).ToArray()), null));
            }
            else if (allFiles)
            {
                var paths = items.SelectMany(x => x.Files).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                bool asPaths = plain || s.PasteFilesAsPaths;
                steps.Add(asPaths ? TextData(FormatPaths(paths, s.PathFormat, "\r\n"), null) : FileData(paths));
            }
            else
            {
                foreach (var it in items) steps.Add(SingleData(it, plain, s));
            }
            steps.RemoveAll(x => x == null);
            return steps;
        }

        public static DataObject SingleData(ClipItem it, bool plain, AppSettings s)
        {
            switch (it.Kind)
            {
                case ClipKind.Text: return TextData(it.Text, plain || !s.KeepFormatting ? null : it);
                case ClipKind.Files: return (plain || s.PasteFilesAsPaths) ? TextData(FormatPaths(it.Files, s.PathFormat, "\r\n"), null) : FileData(it.Files);
                default: return ImageData(it);
            }
        }

        public static string FormatPath(string path, PathFormat fmt)
        {
            if (string.IsNullOrEmpty(path)) return "";
            switch (fmt)
            {
                case PathFormat.Quoted: return "\"" + path + "\"";
                case PathFormat.ForwardSlashes: return path.Replace('\\', '/');
                default: return path;
            }
        }

        public static string FormatPaths(IEnumerable<string> paths, PathFormat fmt, string separator)
        {
            return string.Join(separator ?? "\r\n", paths.Select(p => FormatPath(p, fmt)).ToArray());
        }

        public static DataObject TextData(string text, ClipItem rich)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var d = new DataObject();
            d.SetText(text, TextDataFormat.UnicodeText);
            if (rich != null)
            {
                if (!string.IsNullOrEmpty(rich.Html)) d.SetData(DataFormats.Html, rich.Html);
                if (!string.IsNullOrEmpty(rich.Rtf)) d.SetData(DataFormats.Rtf, rich.Rtf);
            }
            return d;
        }

        public static DataObject FileData(IEnumerable<string> paths)
        {
            var sc = new StringCollection();
            foreach (string p in paths) if (File.Exists(p) || Directory.Exists(p)) sc.Add(p);
            if (sc.Count == 0) return null;
            var d = new DataObject();
            d.SetFileDropList(sc);
            d.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1))); // copy
            return d;
        }

        public static DataObject ImageData(ClipItem it)
        {
            string path = HistoryStore.ImagePath(it);
            if (path == null || !File.Exists(path)) return null;
            byte[] png = File.ReadAllBytes(path);
            var d = new DataObject();
            using (var ms = new MemoryStream(png)) using (var img = Image.FromStream(ms)) d.SetImage(new Bitmap(img));
            d.SetData("PNG", false, new MemoryStream(png));
            return d;
        }

        /// <summary>Data for dragging items out of the window (images become real PNG files).</summary>
        public static DataObject BuildDragData(List<ClipItem> items, AppSettings s)
        {
            var d = new DataObject();
            var files = new StringCollection();
            var texts = new List<string>();
            foreach (var it in items)
            {
                if (it.Kind == ClipKind.Text) texts.Add(it.Text);
                else if (it.Kind == ClipKind.Files) { foreach (string f in it.Files) if (File.Exists(f) || Directory.Exists(f)) files.Add(f); }
                else { string f = ExportImageToTemp(it); if (f != null) files.Add(f); }
            }
            if (files.Count > 0) d.SetFileDropList(files);
            string joined = string.Join(s.SeparatorText, texts.ToArray());
            if (joined.Length > 0) d.SetText(joined, TextDataFormat.UnicodeText);
            if (items.Count == 1 && items[0].Kind == ClipKind.Image)
            {
                try { using (var b = Gfx.LoadBitmap(HistoryStore.ImagePath(items[0]))) d.SetImage(new Bitmap(b)); } catch { }
            }
            return d;
        }

        /// <summary>Copies a stored image to %TEMP% under a friendly name so it can be dropped or pasted as a file.</summary>
        public static string ExportImageToTemp(ClipItem it)
        {
            try
            {
                string src = HistoryStore.ImagePath(it);
                if (src == null || !File.Exists(src)) return null;
                string dir = Path.Combine(Path.GetTempPath(), "SmartClipboard");
                Directory.CreateDirectory(dir);
                string dst = Path.Combine(dir, "Clipboard image " + it.Time.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture) + ".png");
                if (!File.Exists(dst)) File.Copy(src, dst);
                return dst;
            }
            catch { return null; }
        }
    }

    /// <summary>Text transformations offered in the item menu.</summary>
    internal static class TextTools
    {
        public static readonly string[] Names =
        {
            "UPPERCASE", "lowercase", "Title Case", "Sentence case", "Trim whitespace",
            "Join into one line", "Remove empty lines", "Number lines", "Sort lines", "Remove duplicate lines", "Reverse lines",
            "Format JSON", "Minify JSON", "Base64 encode", "Base64 decode", "URL encode", "URL decode"
        };

        public static string Apply(string name, string t)
        {
            var culture = CultureInfo.CurrentCulture;
            string nl = t.Contains("\r\n") ? "\r\n" : "\n";
            List<string> lines = t.Replace("\r\n", "\n").Split('\n').ToList();
            switch (name)
            {
                case "UPPERCASE": return t.ToUpper(culture);
                case "lowercase": return t.ToLower(culture);
                case "Title Case": return culture.TextInfo.ToTitleCase(t.ToLower(culture));
                case "Sentence case":
                    return Regex.Replace(t.ToLower(culture), @"(^\s*\p{Ll})|([.!?]\s+\p{Ll})", m => m.Value.ToUpper(culture));
                case "Trim whitespace": return string.Join(nl, lines.Select(l => l.Trim()).ToArray()).Trim();
                case "Join into one line": return Regex.Replace(t, @"\s*\r?\n\s*", " ").Trim();
                case "Remove empty lines": return string.Join(nl, lines.Where(l => l.Trim().Length > 0).ToArray());
                case "Number lines":
                    return string.Join(nl, lines.Select((l, i) => (i + 1) + ". " + l).ToArray());
                case "Sort lines": return string.Join(nl, lines.OrderBy(l => l, StringComparer.CurrentCultureIgnoreCase).ToArray());
                case "Remove duplicate lines": return string.Join(nl, lines.Distinct().ToArray());
                case "Reverse lines": lines.Reverse(); return string.Join(nl, lines.ToArray());
                case "Format JSON": return FormatJson(t, true);
                case "Minify JSON": return FormatJson(t, false);
                case "Base64 encode": return Convert.ToBase64String(Encoding.UTF8.GetBytes(t));
                case "Base64 decode":
                    try { return Encoding.UTF8.GetString(Convert.FromBase64String(t.Trim())); }
                    catch { return t; }
                case "URL encode": return Uri.EscapeDataString(t);
                case "URL decode":
                    try { return Uri.UnescapeDataString(t); }
                    catch { return t; }
                default: return t;
            }
        }

        static string FormatJson(string input, bool pretty)
        {
            if (string.IsNullOrWhiteSpace(input)) return input;
            var sb = new StringBuilder();
            int indent = 0;
            bool inStr = false;
            bool esc = false;
            for (int i = 0; i < input.Length; i++)
            {
                char ch = input[i];
                if (inStr)
                {
                    sb.Append(ch);
                    if (esc) esc = false;
                    else if (ch == '\\') esc = true;
                    else if (ch == '"') inStr = false;
                    continue;
                }
                if (char.IsWhiteSpace(ch)) continue;
                if (ch == '"')
                {
                    inStr = true;
                    sb.Append(ch);
                }
                else if (ch == '{' || ch == '[')
                {
                    sb.Append(ch);
                    // Check for empty {} or []
                    int j = i + 1;
                    while (j < input.Length && char.IsWhiteSpace(input[j])) j++;
                    if (j < input.Length && ((ch == '{' && input[j] == '}') || (ch == '[' && input[j] == ']')))
                    {
                        sb.Append(input[j]);
                        i = j;
                    }
                    else if (pretty)
                    {
                        indent++;
                        sb.Append("\r\n").Append(' ', indent * 2);
                    }
                }
                else if (ch == '}' || ch == ']')
                {
                    if (pretty)
                    {
                        indent = Math.Max(0, indent - 1);
                        sb.Append("\r\n").Append(' ', indent * 2);
                    }
                    sb.Append(ch);
                }
                else if (ch == ',')
                {
                    sb.Append(ch);
                    if (pretty) sb.Append("\r\n").Append(' ', indent * 2);
                }
                else if (ch == ':')
                {
                    sb.Append(pretty ? ": " : ":");
                }
                else
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }

        public static string ColorAs(Color c, string format)
        {
            switch (format)
            {
                case "RGB":
                    return c.A < 255
                        ? string.Format(CultureInfo.InvariantCulture, "rgba({0}, {1}, {2}, {3:0.##})", c.R, c.G, c.B, c.A / 255.0)
                        : string.Format("rgb({0}, {1}, {2})", c.R, c.G, c.B);
                case "HSL":
                    return string.Format(CultureInfo.InvariantCulture, "hsl({0:0}, {1:0}%, {2:0}%)", c.GetHue(), c.GetSaturation() * 100, c.GetBrightness() * 100);
                default:
                    return c.A < 255 ? string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", c.R, c.G, c.B, c.A) : string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
            }
        }
    }
}
