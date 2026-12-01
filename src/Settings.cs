using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SmartClipboard
{
    internal enum ThemeMode { System, Dark, Light, Midnight, Nord, Dracula, WarmLight }
    internal enum CardDensity { Compact, Comfortable, Expanded }
    internal enum CornerStyle { Sharp, Rounded, Pill }
    internal enum FontScale { Small, Normal, Large }
    internal enum PathFormat { Standard, Quoted, ForwardSlashes }
    internal enum SortMode { Recent, MostUsed }

    /// <summary>User preferences, persisted as a simple key=value file in the data folder.</summary>
    internal class AppSettings
    {
        // Appearance
        public ThemeMode Theme = ThemeMode.System;
        public string Accent = "System";
        public string CustomAccentHex = "#0078D4";
        public bool TopMost = true;
        public int Opacity = 100;
        public CardDensity Density = CardDensity.Comfortable;
        public CornerStyle CornerStyle = CornerStyle.Rounded;
        public FontScale FontScale = FontScale.Normal;
        public bool ShowTypeStripe = true;
        public bool ShowCardBorders = true;
        public bool ShowBadges = true;
        public bool ShowMetadata = true;

        // Global shortcut that opens the window
        public bool HotkeyCtrl = false, HotkeyAlt = true, HotkeyShift = false, HotkeyWin = true;
        public string HotkeyKey = "V";

        // Pasting & Paths
        public bool ClickToPaste = true;
        public bool HideAfterPaste = false;
        public bool MovePastedToTop = false;
        public bool KeepFormatting = true;
        public PathFormat PathFormat = PathFormat.Standard;
        public bool PasteFilesAsPaths = false;
        public string Separator = "NewLine";
        public string CustomSeparator = " | ";
        public bool SelectionOrder = true;

        // History & privacy
        public int MaxItems = 200;
        public SortMode SortBy = SortMode.Recent;
        public bool PersistHistory = true;
        public bool CaptureImages = true;
        public bool CaptureFiles = true;
        public bool RespectPrivacy = true;
        public string IgnoredApps = "";
        public bool PinnedOnTop = true;
        public bool HoverPreview = true;
        public bool ShowToast = true;
        public bool Paused = false;

        // State
        public bool FirstRun = true;
        public Rectangle Bounds = Rectangle.Empty;

        public static readonly string[] SeparatorNames = { "NewLine", "BlankLine", "Space", "Comma", "Tab", "None", "Custom" };
        public static readonly string[] SeparatorLabels = { "New line", "Blank line", "Space", "Comma", "Tab", "Nothing", "Custom…" };

        public static readonly string[] ThemeNames = { "System", "Dark", "Light", "Midnight", "Nord", "Dracula", "WarmLight" };
        public static readonly string[] ThemeLabels = { "Match Windows", "Dark", "Light", "Midnight (OLED)", "Nord", "Dracula", "Warm Paper" };

        static string FilePath { get { return Path.Combine(Program.DataDir, "settings.ini"); } }

        public string SeparatorText
        {
            get
            {
                switch (Separator)
                {
                    case "NewLine": return "\r\n";
                    case "BlankLine": return "\r\n\r\n";
                    case "Space": return " ";
                    case "Comma": return ", ";
                    case "Tab": return "\t";
                    case "None": return "";
                    default: return CustomSeparator ?? "";
                }
            }
        }

        public uint HotkeyModifiers
        {
            get
            {
                uint m = 0;
                if (HotkeyCtrl) m |= Native.MOD_CONTROL;
                if (HotkeyAlt) m |= Native.MOD_ALT;
                if (HotkeyShift) m |= Native.MOD_SHIFT;
                if (HotkeyWin) m |= Native.MOD_WIN;
                return m;
            }
        }

        public string HotkeyText
        {
            get
            {
                var parts = new List<string>();
                if (HotkeyWin) parts.Add("Win");
                if (HotkeyCtrl) parts.Add("Ctrl");
                if (HotkeyAlt) parts.Add("Alt");
                if (HotkeyShift) parts.Add("Shift");
                parts.Add(KeyLabel(HotkeyKey));
                return string.Join("+", parts.ToArray());
            }
        }

        public static string KeyLabel(string keyName)
        {
            if (keyName != null && keyName.Length == 2 && keyName[0] == 'D' && char.IsDigit(keyName[1])) return keyName.Substring(1);
            return keyName;
        }

        public static AppSettings Load()
        {
            var s = new AppSettings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1);
                    if (key == "Compact")
                    {
                        if (val.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)) s.Density = CardDensity.Compact;
                        continue;
                    }
                    FieldInfo f = typeof(AppSettings).GetField(key, BindingFlags.Public | BindingFlags.Instance);
                    if (f == null) continue;
                    try { f.SetValue(s, Parse(f.FieldType, val)); } catch { }
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# Smart Clipboard settings");
                foreach (FieldInfo f in typeof(AppSettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                    sb.Append(f.Name).Append('=').AppendLine(Format(f.GetValue(this)));
                Directory.CreateDirectory(Program.DataDir);
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        static string Format(object v)
        {
            if (v == null) return "";
            if (v is bool) return (bool)v ? "true" : "false";
            if (v is int) return ((int)v).ToString(CultureInfo.InvariantCulture);
            if (v is Rectangle) { var r = (Rectangle)v; return r.X + "," + r.Y + "," + r.Width + "," + r.Height; }
            if (v is string) return Escape((string)v);
            return v.ToString();
        }

        static object Parse(Type t, string v)
        {
            if (t == typeof(string)) return Unescape(v);
            if (t == typeof(bool)) return v.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
            if (t == typeof(int)) return int.Parse(v.Trim(), CultureInfo.InvariantCulture);
            if (t.IsEnum) return Enum.Parse(t, v.Trim(), true);
            if (t == typeof(Rectangle))
            {
                string[] p = v.Split(',');
                return new Rectangle(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]));
            }
            throw new NotSupportedException();
        }

        static string Escape(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
        }

        static string Unescape(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char n = s[++i];
                    sb.Append(n == 'n' ? '\n' : n == 'r' ? '\r' : n == 't' ? '\t' : n);
                }
                else sb.Append(s[i]);
            }
            return sb.ToString();
        }

        // ---- Start with Windows (HKCU Run key) ----
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool StartWithWindows
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                        return k != null && k.GetValue("SmartClipboard") != null;
                }
                catch { return false; }
            }
            set
            {
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if (value) k.SetValue("SmartClipboard", "\"" + Application.ExecutablePath + "\" --hidden");
                        else k.DeleteValue("SmartClipboard", false);
                    }
                }
                catch { }
            }
        }
    }
}
