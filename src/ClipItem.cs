using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SmartClipboard
{
    internal enum ClipKind { Text = 0, Image = 1, Files = 2 }
    internal enum TextKind { Plain = 0, Link, Email, Color, Code, Number, Path, Json }
    internal enum FileGroup { Mixed, Image, Video, Audio, Document, Folder }

    /// <summary>One entry in the clipboard history.</summary>
    internal class ClipItem
    {
        public string Id = Guid.NewGuid().ToString("N");
        public ClipKind Kind;
        public TextKind TextKind;
        public string Text, Html, Rtf;
        public string[] Files = new string[0];
        public string ImageFile;          // file name inside the images folder
        public int ImageW, ImageH;
        public string Hash;
        public DateTime Time = DateTime.Now;
        public string Source = "";
        public string Label = "";
        public bool Pinned;
        public int Uses;

        // Runtime-only state
        public Bitmap Thumb;
        public bool ThumbRequested;
        public string Meta;
        public byte[] PngBytes;
        public Color Swatch;
        string preview, searchText;

        static readonly Regex UrlRx = new Regex(@"^(https?://|ftp://|www\.)\S+$", RegexOptions.IgnoreCase);
        static readonly Regex EmailRx = new Regex(@"^[^@\s]+@[^@\s]+\.[a-z]{2,}$", RegexOptions.IgnoreCase);
        static readonly Regex HexRx = new Regex(@"^#([0-9a-f]{3}|[0-9a-f]{6}|[0-9a-f]{8})$", RegexOptions.IgnoreCase);
        static readonly Regex RgbRx = new Regex(@"^rgba?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*(?:,\s*([\d.]+%?)\s*)?\)$", RegexOptions.IgnoreCase);
        static readonly Regex NumberRx = new Regex(@"^[-+]?[\d]+([.,\s]\d+)*([.,]\d+)?%?$");
        static readonly Regex PathRx = new Regex(@"^([a-zA-Z]:\\|\\\\)[^<>""|?*\r\n]*$");
        static readonly Regex CodeLineRx = new Regex(
            @"(^\s*(def|class|function|import|from|const|let|var|public|private|protected|static|return|if|else|for|foreach|while|switch|case|#include|using|namespace|package|SELECT|INSERT|UPDATE|CREATE|async|await|fn|func)\b)|([;{}]\s*$)|(=>)|(\)\s*\{)|(^\s*</?\w+[^>]*>)|(^\s*[\w.]+\(.*\)\s*;?\s*$)",
            RegexOptions.IgnoreCase | RegexOptions.Multiline);

        static readonly HashSet<string> VideoExt = Set("mp4 mkv mov avi wmv webm m4v flv mpg mpeg 3gp ts m2ts");
        static readonly HashSet<string> ImageExt = Set("png jpg jpeg gif bmp webp tif tiff heic heif ico svg avif raw");
        static readonly HashSet<string> AudioExt = Set("mp3 wav flac m4a aac ogg wma opus");

        static HashSet<string> Set(string s)
        {
            return new HashSet<string>(s.Split(' ').Select(x => "." + x), StringComparer.OrdinalIgnoreCase);
        }

        // ---------- classification ----------

        public void Classify()
        {
            TextKind = TextKind.Plain;
            if (Kind != ClipKind.Text || Text == null) return;
            string t = Text.Trim();
            bool singleLine = t.IndexOf('\n') < 0;
            Color c;
            if (singleLine && t.Length < 2048 && UrlRx.IsMatch(t)) TextKind = TextKind.Link;
            else if (singleLine && t.Length < 256 && EmailRx.IsMatch(t)) TextKind = TextKind.Email;
            else if (singleLine && TryParseColor(t, out c)) { TextKind = TextKind.Color; Swatch = c; }
            else if (singleLine && t.Length < 40 && NumberRx.IsMatch(t)) TextKind = TextKind.Number;
            else if (singleLine && t.Length < 400 && PathRx.IsMatch(t)) TextKind = TextKind.Path;
            else if (LooksLikeJson(t)) TextKind = TextKind.Json;
            else if (LooksLikeCode(t)) TextKind = TextKind.Code;
            preview = null;
        }

        static bool LooksLikeJson(string t)
        {
            if (t.Length < 2) return false;
            bool obj = t[0] == '{' && t[t.Length - 1] == '}';
            bool arr = t[0] == '[' && t[t.Length - 1] == ']';
            return (obj && t.Contains(":") && t.Contains("\"")) || (arr && (t.Contains("{") || t.Contains("\"")));
        }

        static bool LooksLikeCode(string t)
        {
            string[] lines = t.Split('\n');
            int nonEmpty = lines.Count(l => l.Trim().Length > 0);
            int hits = CodeLineRx.Matches(t).Count;
            if (nonEmpty >= 2) return hits >= Math.Max(2, nonEmpty / 3);
            return hits >= 2 && t.Length < 300;
        }

        public static bool TryParseColor(string t, out Color c)
        {
            c = Color.Empty;
            Match m = HexRx.Match(t);
            if (m.Success)
            {
                string h = m.Groups[1].Value;
                if (h.Length == 3) h = new string(new[] { h[0], h[0], h[1], h[1], h[2], h[2] });
                int r = Convert.ToInt32(h.Substring(0, 2), 16), g = Convert.ToInt32(h.Substring(2, 2), 16), b = Convert.ToInt32(h.Substring(4, 2), 16);
                int a = h.Length == 8 ? Convert.ToInt32(h.Substring(6, 2), 16) : 255;
                c = Color.FromArgb(a, r, g, b);
                return true;
            }
            m = RgbRx.Match(t);
            if (m.Success)
            {
                int r = int.Parse(m.Groups[1].Value), g = int.Parse(m.Groups[2].Value), b = int.Parse(m.Groups[3].Value);
                if (r > 255 || g > 255 || b > 255) return false;
                int a = 255;
                if (m.Groups[4].Success)
                {
                    string av = m.Groups[4].Value;
                    double d;
                    if (av.EndsWith("%") && double.TryParse(av.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) a = (int)Math.Round(d * 2.55);
                    else if (double.TryParse(av, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) a = (int)Math.Round(d * 255);
                    a = Math.Max(0, Math.Min(255, a));
                }
                c = Color.FromArgb(a, r, g, b);
                return true;
            }
            return false;
        }

        public FileGroup Group
        {
            get
            {
                if (Kind != ClipKind.Files || Files.Length == 0) return FileGroup.Mixed;
                FileGroup? g = null;
                foreach (string f in Files)
                {
                    FileGroup x = GroupOf(f);
                    if (g == null) g = x;
                    else if (g.Value != x) return FileGroup.Mixed;
                }
                return g ?? FileGroup.Mixed;
            }
        }

        public static FileGroup GroupOf(string path)
        {
            string ext = System.IO.Path.GetExtension(path);
            if (VideoExt.Contains(ext)) return FileGroup.Video;
            if (ImageExt.Contains(ext)) return FileGroup.Image;
            if (AudioExt.Contains(ext)) return FileGroup.Audio;
            if (string.IsNullOrEmpty(ext) && Directory.Exists(path)) return FileGroup.Folder;
            return FileGroup.Document;
        }

        // ---------- display ----------

        public string KindLabel
        {
            get
            {
                switch (Kind)
                {
                    case ClipKind.Image: return "Image";
                    case ClipKind.Files:
                        if (Files.Length > 1) return Files.Length + " items";
                        switch (Group)
                        {
                            case FileGroup.Video: return "Video";
                            case FileGroup.Image: return "Image file";
                            case FileGroup.Audio: return "Audio";
                            case FileGroup.Folder: return "Folder";
                            default: return "File";
                        }
                    default:
                        switch (TextKind)
                        {
                            case TextKind.Link: return "Link";
                            case TextKind.Email: return "Email";
                            case TextKind.Color: return "Color";
                            case TextKind.Code: return "Code";
                            case TextKind.Number: return "Number";
                            case TextKind.Path: return "Path";
                            case TextKind.Json: return "JSON";
                            default: return "Text";
                        }
                }
            }
        }

        /// <summary>Short text shown in the list.</summary>
        public string Preview
        {
            get
            {
                if (preview != null) return preview;
                if (Kind == ClipKind.Text)
                {
                    if (TextKind == TextKind.Code || TextKind == TextKind.Json)
                    {
                        var lines = Text.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).Take(2).Select(l => l.TrimEnd().Replace("\t", "    "));
                        preview = Dedent(lines.ToList());
                    }
                    else
                    {
                        string t = Regex.Replace(Text.Trim(), @"\s+", " ");
                        preview = t.Length > 400 ? t.Substring(0, 400) : t;
                    }
                }
                else if (Kind == ClipKind.Image) preview = "Image";
                else preview = Files.Length == 1 ? System.IO.Path.GetFileName(Files[0].TrimEnd('\\')) : Files.Length + " items";
                if (string.IsNullOrEmpty(preview)) preview = Files.Length == 1 ? Files[0] : "";
                return preview;
            }
        }

        static string Dedent(List<string> lines)
        {
            int min = int.MaxValue;
            foreach (string l in lines) min = Math.Min(min, l.Length - l.TrimStart().Length);
            if (min == int.MaxValue) min = 0;
            return string.Join("\n", lines.Select(l => l.Length >= min ? l.Substring(min) : l).ToArray());
        }

        /// <summary>Second line for file items (folder or list of names).</summary>
        public string FileSubtitle
        {
            get
            {
                if (Kind != ClipKind.Files || Files.Length == 0) return "";
                if (Files.Length == 1) return System.IO.Path.GetDirectoryName(Files[0].TrimEnd('\\')) ?? "";
                return string.Join(", ", Files.Take(6).Select(f => System.IO.Path.GetFileName(f.TrimEnd('\\'))).ToArray());
            }
        }

        public bool HasPaths
        {
            get { return (Kind == ClipKind.Files && Files.Length > 0) || (Kind == ClipKind.Text && TextKind == TextKind.Path); }
        }

        public IEnumerable<string> GetPaths()
        {
            if (Kind == ClipKind.Files) return Files;
            if (Kind == ClipKind.Text && TextKind == TextKind.Path && Text != null) return new[] { Text.Trim() };
            return new string[0];
        }

        public string SearchText
        {
            get
            {
                if (searchText == null)
                {
                    string body = Kind == ClipKind.Text ? Text : Kind == ClipKind.Files ? string.Join(" ", Files) : "image picture screenshot";
                    searchText = (Label ?? "") + " " + body + " " + Source + " " + KindLabel;
                }
                return searchText;
            }
        }

        public void TextChangedReset()
        {
            preview = null; searchText = null; Html = null; Rtf = null;
            Hash = "T:" + Md5(Text);
            Classify();
        }

        public void Invalidate() { preview = null; searchText = null; }

        public static string Md5(string s)
        {
            using (var md5 = MD5.Create()) return Convert.ToBase64String(md5.ComputeHash(Encoding.UTF8.GetBytes(s ?? "")));
        }

        public static string Md5(byte[] b)
        {
            using (var md5 = MD5.Create()) return Convert.ToBase64String(md5.ComputeHash(b));
        }
    }

    /// <summary>Loads and saves the history (binary file + PNGs for images).</summary>
    internal static class HistoryStore
    {
        const int Version = 2;
        static string FilePath { get { return Path.Combine(Program.DataDir, "history.bin"); } }
        public static string ImagesDir { get { return Path.Combine(Program.DataDir, "images"); } }

        public static string ImagePath(ClipItem it)
        {
            return it.ImageFile == null ? null : Path.Combine(ImagesDir, it.ImageFile);
        }

        public static void DeleteFiles(ClipItem it)
        {
            try { string p = ImagePath(it); if (p != null && File.Exists(p)) File.Delete(p); } catch { }
            if (it.Thumb != null) { it.Thumb.Dispose(); it.Thumb = null; }
        }

        public static List<ClipItem> Load()
        {
            var list = new List<ClipItem>();
            try
            {
                if (!File.Exists(FilePath)) return list;
                using (var r = new BinaryReader(File.OpenRead(FilePath), Encoding.UTF8))
                {
                    int ver = r.ReadInt32();
                    if (ver < 1 || ver > Version) return list;
                    int n = r.ReadInt32();
                    for (int i = 0; i < n; i++)
                    {
                        var it = new ClipItem();
                        it.Id = r.ReadString();
                        it.Kind = (ClipKind)r.ReadInt32();
                        it.TextKind = (TextKind)r.ReadInt32();
                        it.Text = Str(r); it.Html = Str(r); it.Rtf = Str(r);
                        int fc = r.ReadInt32();
                        it.Files = new string[fc];
                        for (int f = 0; f < fc; f++) it.Files[f] = r.ReadString();
                        it.ImageFile = Str(r);
                        it.ImageW = r.ReadInt32(); it.ImageH = r.ReadInt32();
                        it.Hash = Str(r);
                        it.Time = DateTime.FromBinary(r.ReadInt64());
                        it.Source = Str(r) ?? "";
                        it.Pinned = r.ReadBoolean();
                        it.Uses = r.ReadInt32();
                        if (ver >= 2) it.Label = Str(r) ?? "";
                        if (it.Kind == ClipKind.Text && it.TextKind == TextKind.Color) it.Classify();
                        if (it.Kind == ClipKind.Image && !File.Exists(ImagePath(it) ?? "")) continue;
                        list.Add(it);
                    }
                }
            }
            catch { }
            CleanupOrphans(list);
            return list;
        }

        public static void Save(List<ClipItem> items, bool persistAll)
        {
            try
            {
                Directory.CreateDirectory(Program.DataDir);
                var keep = items.Where(x => persistAll || x.Pinned).ToList();
                string tmp = FilePath + ".tmp";
                using (var w = new BinaryWriter(File.Create(tmp), Encoding.UTF8))
                {
                    w.Write(Version);
                    w.Write(keep.Count);
                    foreach (var it in keep)
                    {
                        w.Write(it.Id);
                        w.Write((int)it.Kind);
                        w.Write((int)it.TextKind);
                        Str(w, it.Text); Str(w, it.Html); Str(w, it.Rtf);
                        w.Write(it.Files.Length);
                        foreach (string f in it.Files) w.Write(f);
                        Str(w, it.ImageFile);
                        w.Write(it.ImageW); w.Write(it.ImageH);
                        Str(w, it.Hash);
                        w.Write(it.Time.ToBinary());
                        Str(w, it.Source);
                        w.Write(it.Pinned);
                        w.Write(it.Uses);
                        Str(w, it.Label);
                    }
                }
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch { }
        }

        static void CleanupOrphans(List<ClipItem> items)
        {
            try
            {
                if (!Directory.Exists(ImagesDir)) return;
                var used = new HashSet<string>(items.Where(x => x.ImageFile != null).Select(x => x.ImageFile), StringComparer.OrdinalIgnoreCase);
                foreach (string f in Directory.GetFiles(ImagesDir, "*.png"))
                    if (!used.Contains(Path.GetFileName(f))) File.Delete(f);
            }
            catch { }
        }

        static string Str(BinaryReader r) { return r.ReadBoolean() ? r.ReadString() : null; }
        static void Str(BinaryWriter w, string s) { w.Write(s != null); if (s != null) w.Write(s); }
    }
}
