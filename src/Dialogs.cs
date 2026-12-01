using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SmartClipboard
{
    /// <summary>Modern categorized settings window. Every change applies immediately.</summary>
    internal class SettingsForm : Form
    {
        readonly AppSettings s;
        readonly List<ClipItem> items;
        readonly Func<bool> apply;          // applies settings, returns whether the hotkey registered
        readonly Action clearHistory, exportHistory;
        readonly Panel sidebar, content, footer;
        readonly TableLayoutPanel table;
        readonly List<NavButton> navButtons = new List<NavButton>();
        Label hotkeyStatus, opacityLabel, statsLabel;
        TextBox customSep;
        AccentPicker accentPicker;
        int currentTab, row;

        static int S(int v) { return Theme.S(v); }
        static readonly string[] HotkeyKeys = BuildKeyList();

        static string[] BuildKeyList()
        {
            var keys = new List<string>();
            for (char c = 'A'; c <= 'Z'; c++) keys.Add(c.ToString());
            for (int i = 0; i <= 9; i++) keys.Add("D" + i);
            for (int i = 1; i <= 12; i++) keys.Add("F" + i);
            keys.Add("Space"); keys.Add("Insert"); keys.Add("Oemtilde");
            return keys.ToArray();
        }

        public SettingsForm(AppSettings settings, List<ClipItem> items, Func<bool> apply, Action clearHistory, Action exportHistory, Icon icon)
        {
            s = settings;
            this.items = items;
            this.apply = apply;
            this.clearHistory = clearHistory;
            this.exportHistory = exportHistory;

            Text = "Smart Clipboard settings";
            Icon = icon;
            Font = Fonts.Ui;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(S(680), S(560));
            MinimumSize = new Size(S(560), S(440));

            sidebar = new Panel { Dock = DockStyle.Left, Width = S(178), Padding = new Padding(S(10), S(14), S(10), S(12)) };
            sidebar.Paint += (o, e) =>
            {
                using (var p = new Pen(Theme.Current.Border))
                    e.Graphics.DrawLine(p, sidebar.Width - 1, 0, sidebar.Width - 1, sidebar.Height);
            };

            content = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(S(24), S(14), S(24), S(16)) };
            table = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
            content.Controls.Add(table);

            footer = new Panel { Dock = DockStyle.Bottom, Height = S(54), Padding = new Padding(S(16), S(10), S(18), S(10)) };
            footer.Paint += (o, e) =>
            {
                using (var p = new Pen(Theme.Current.Border))
                    e.Graphics.DrawLine(p, 0, 0, footer.Width, 0);
            };
            var footerFlow = new FlowLayoutPanel { Dock = DockStyle.Right, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false };
            var done = MakeButton("Done", true);
            done.Click += (o, e) => Close();
            footerFlow.Controls.Add(done);
            footer.Controls.Add(footerFlow);

            Controls.Add(content);
            Controls.Add(sidebar);
            Controls.Add(footer);
            AcceptButton = done;
            CancelButton = done;

            BuildSidebar();
            SelectTab(0);
            ApplyTheme();
        }

        void BuildSidebar()
        {
            var tabs = new[]
            {
                new { Glyph = Glyphs.Palette, Text = "Appearance" },
                new { Glyph = Glyphs.Paste, Text = "Pasting & Paths" },
                new { Glyph = Glyphs.History, Text = "History & Sort" },
                new { Glyph = Glyphs.Shield, Text = "Shortcuts & Privacy" },
                new { Glyph = Glyphs.Info, Text = "Data & Stats" }
            };
            int y = S(14);
            for (int i = 0; i < tabs.Length; i++)
            {
                int idx = i;
                var nb = new NavButton(tabs[i].Glyph, tabs[i].Text)
                {
                    Bounds = new Rectangle(S(10), y, sidebar.Width - S(20), S(36)),
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
                };
                nb.Click += (o, e) => SelectTab(idx);
                navButtons.Add(nb);
                sidebar.Controls.Add(nb);
                y += S(42);
            }
        }

        void SelectTab(int index)
        {
            currentTab = index;
            for (int i = 0; i < navButtons.Count; i++) navButtons[i].Active = i == index;
            BuildTab(index);
            ApplyTheme();
        }

        void BuildTab(int tab)
        {
            table.SuspendLayout();
            table.Controls.Clear();
            table.RowStyles.Clear();
            row = 0;
            hotkeyStatus = null;
            opacityLabel = null;
            statsLabel = null;
            customSep = null;
            accentPicker = null;

            switch (tab)
            {
                case 0: BuildAppearance(); break;
                case 1: BuildPasting(); break;
                case 2: BuildHistory(); break;
                case 3: BuildShortcutsPrivacy(); break;
                case 4: BuildData(); break;
            }
            table.ResumeLayout(true);
            content.AutoScrollPosition = new Point(0, 0);
        }

        void BuildAppearance()
        {
            Section("Theme & Colors", "Customize the look and color palette of Smart Clipboard.");
            Combo("Color theme", AppSettings.ThemeNames, AppSettings.ThemeLabels, s.Theme.ToString(),
                v => { s.Theme = (ThemeMode)Enum.Parse(typeof(ThemeMode), v); }, true);

            accentPicker = new AccentPicker(s, () => Changed(true));
            Row("Accent color", accentPicker);

            var opRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, S(2), 0, S(2)) };
            var opacity = new TrackBar { Minimum = 60, Maximum = 100, TickFrequency = 10, SmallChange = 5, LargeChange = 10, Value = Math.Max(60, Math.Min(100, s.Opacity)), Width = S(180), AutoSize = false, Height = S(30) };
            opacityLabel = new Label { Text = opacity.Value + "%", AutoSize = true, Tag = "sub", Margin = new Padding(S(6), S(6), 0, 0) };
            opacity.ValueChanged += (o, e) => { s.Opacity = opacity.Value; if (opacityLabel != null) opacityLabel.Text = opacity.Value + "%"; Changed(false); };
            opRow.Controls.Add(opacity);
            opRow.Controls.Add(opacityLabel);
            Row("Window opacity", opRow);

            Section("Layout & Typography", null);
            Combo("Card density", new[] { "Compact", "Comfortable", "Expanded" }, new[] { "Compact", "Comfortable", "Expanded" },
                s.Density.ToString(), v => { s.Density = (CardDensity)Enum.Parse(typeof(CardDensity), v); }, true);
            Combo("Corner style", new[] { "Sharp", "Rounded", "Pill" }, new[] { "Sharp", "Rounded", "Extra rounded" },
                s.CornerStyle.ToString(), v => { s.CornerStyle = (CornerStyle)Enum.Parse(typeof(CornerStyle), v); }, true);
            Combo("Text size", new[] { "Small", "Normal", "Large" }, new[] { "Small", "Normal", "Large" },
                s.FontScale.ToString(), v => { s.FontScale = (FontScale)Enum.Parse(typeof(FontScale), v); }, true);

            Section("Card Details", null);
            Check("Show color accent stripe on items", s.ShowTypeStripe, v => s.ShowTypeStripe = v, true);
            Check("Show subtle borders around cards", s.ShowCardBorders, v => s.ShowCardBorders = v, true);
            Check("Show type badges and usage counts", s.ShowBadges, v => s.ShowBadges = v, true);
            Check("Show source app and timestamp", s.ShowMetadata, v => s.ShowMetadata = v, true);
            Check("Keep window above other windows", s.TopMost, v => s.TopMost = v, false);
        }

        void BuildPasting()
        {
            Section("File Paths", "Control how copied files behave when copying or pasting.");
            Combo("Path copy format", new[] { "Standard", "Quoted", "ForwardSlashes" },
                new[] { @"Standard (C:\folder\file.txt)", "Quoted (\"C:\\folder\\file.txt\")", "Forward slashes (C:/folder/file.txt)" },
                s.PathFormat.ToString(), v => { s.PathFormat = (PathFormat)Enum.Parse(typeof(PathFormat), v); }, false);
            Check("Paste files as text paths by default (instead of file objects)", s.PasteFilesAsPaths, v => s.PasteFilesAsPaths = v, false);

            Section("Pasting Behavior", null);
            Combo("Clicking an item", new[] { "paste", "select" }, new[] { "Pastes it right away", "Selects it (double-click pastes)" },
                s.ClickToPaste ? "paste" : "select", v => s.ClickToPaste = v == "paste", false);
            Combo("Between multiple items", AppSettings.SeparatorNames, AppSettings.SeparatorLabels, s.Separator, v =>
            {
                s.Separator = v;
                if (customSep != null) customSep.Enabled = v == "Custom";
            }, false);
            customSep = new TextBox { Text = (s.CustomSeparator ?? "").Replace("\r\n", "\\n").Replace("\t", "\\t"), Width = S(220), Enabled = s.Separator == "Custom" };
            customSep.TextChanged += (o, e) => { s.CustomSeparator = customSep.Text.Replace("\\n", "\r\n").Replace("\\t", "\t"); Changed(false); };
            Row("Custom separator (\\n = new line)", customSep);
            Combo("Paste multiple items in", new[] { "selection", "list" }, new[] { "The order I selected them", "List order" },
                s.SelectionOrder ? "selection" : "list", v => s.SelectionOrder = v == "selection", false);
            Check("Keep formatting (rich text / HTML) when pasting", s.KeepFormatting, v => s.KeepFormatting = v, false);
            Check("Hide the window after pasting", s.HideAfterPaste, v => s.HideAfterPaste = v, false);
            Check("Move pasted items to the top", s.MovePastedToTop, v => s.MovePastedToTop = v, false);
        }

        void BuildHistory()
        {
            Section("History & Sorting", null);
            var max = new NumericUpDown { Minimum = 1, Maximum = 5000, Increment = 10, Value = Math.Max(1, Math.Min(5000, s.MaxItems)), Width = S(100) };
            max.ValueChanged += (o, e) => { s.MaxItems = (int)max.Value; Changed(false); };
            Row("Items to keep (pinned always stay)", max);

            Combo("Sort items by", new[] { "Recent", "MostUsed" }, new[] { "Most recently copied", "Most frequently used" },
                s.SortBy.ToString(), v => { s.SortBy = (SortMode)Enum.Parse(typeof(SortMode), v); }, false);
            Check("Keep pinned items at the top", s.PinnedOnTop, v => s.PinnedOnTop = v, false);
            Check("Remember history after restart", s.PersistHistory, v => s.PersistHistory = v, false);

            Section("Capture & Previews", null);
            Check("Capture images (screenshots, copied pictures)", s.CaptureImages, v => s.CaptureImages = v, false);
            Check("Capture copied files, photos and videos", s.CaptureFiles, v => s.CaptureFiles = v, false);
            Check("Show a large preview when hovering", s.HoverPreview, v => s.HoverPreview = v, false);
            Check("Show confirmation toasts (copied path, pinned, etc.)", s.ShowToast, v => s.ShowToast = v, false);
        }

        void BuildShortcutsPrivacy()
        {
            Section("Global Shortcut", "Press this shortcut anywhere to show or hide Smart Clipboard.");
            var hk = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, S(2), 0, S(2)) };
            hk.Controls.Add(Mod("Win", s.HotkeyWin, v => s.HotkeyWin = v));
            hk.Controls.Add(Mod("Ctrl", s.HotkeyCtrl, v => s.HotkeyCtrl = v));
            hk.Controls.Add(Mod("Alt", s.HotkeyAlt, v => s.HotkeyAlt = v));
            hk.Controls.Add(Mod("Shift", s.HotkeyShift, v => s.HotkeyShift = v));
            var key = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = S(90) };
            foreach (string k in HotkeyKeys) key.Items.Add(AppSettings.KeyLabel(k));
            key.SelectedIndex = Math.Max(0, Array.IndexOf(HotkeyKeys, s.HotkeyKey));
            key.SelectedIndexChanged += (o, e) => { s.HotkeyKey = HotkeyKeys[key.SelectedIndex]; Changed(false); };
            hk.Controls.Add(key);
            Span(hk);
            hotkeyStatus = new Label { AutoSize = true, Margin = new Padding(0, S(2), 0, S(6)) };
            Span(hotkeyStatus);
            UpdateHotkeyStatus(true);

            Section("Privacy & System", null);
            Check("Skip passwords and content apps mark as private", s.RespectPrivacy, v => s.RespectPrivacy = v, false);
            var ignored = new TextBox { Text = s.IgnoredApps, Width = S(230) };
            ignored.TextChanged += (o, e) => { s.IgnoredApps = ignored.Text; Changed(false); };
            Row("Never capture from these apps", ignored);
            Span(new Label { Text = "Program names separated by commas, e.g. KeePass, 1Password", AutoSize = true, Tag = "sub", Margin = new Padding(0, 0, 0, S(6)) });
            Check("Pause capturing", s.Paused, v => s.Paused = v, false);

            var startup = new CheckBox { Text = "Start Smart Clipboard with Windows", Checked = AppSettings.StartWithWindows, AutoSize = true, Margin = new Padding(0, S(6), 0, S(4)) };
            startup.CheckedChanged += (o, e) => { AppSettings.StartWithWindows = startup.Checked; };
            Span(startup);
        }

        void BuildData()
        {
            Section("Storage & Summary", "All history and settings stay locally on your PC.");
            statsLabel = new Label { AutoSize = true, Tag = "sub", Margin = new Padding(0, S(2), 0, S(10)) };
            Span(statsLabel);
            UpdateStats();

            var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, S(4), 0, S(8)) };
            var exportBtn = MakeButton("Export text history…", false);
            exportBtn.Click += (o, e) => { if (exportHistory != null) exportHistory(); };
            var folderBtn = MakeButton("Open data folder", false);
            folderBtn.Click += (o, e) => { try { Process.Start("explorer.exe", "\"" + Program.DataDir + "\""); } catch { } };
            var resetBtn = MakeButton("Reset appearance", false);
            resetBtn.Click += (o, e) =>
            {
                s.Theme = ThemeMode.System;
                s.Accent = "System";
                s.Opacity = 100;
                s.Density = CardDensity.Comfortable;
                s.CornerStyle = CornerStyle.Rounded;
                s.FontScale = FontScale.Normal;
                s.ShowTypeStripe = true;
                s.ShowCardBorders = true;
                s.ShowBadges = true;
                s.ShowMetadata = true;
                Changed(true);
            };
            var clearBtn = MakeButton("Clear unpinned history", false);
            clearBtn.Tag = "dangerbtn";
            clearBtn.Click += (o, e) =>
            {
                if (MessageBox.Show(this, "Delete all clipboard history except pinned items?", "Smart Clipboard",
                        MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
                {
                    clearHistory();
                    UpdateStats();
                }
            };
            actions.Controls.Add(exportBtn);
            actions.Controls.Add(folderBtn);
            actions.Controls.Add(resetBtn);
            actions.Controls.Add(clearBtn);
            Span(actions);

            Section("Quick Shortcuts", null);
            var tipsText = new Label
            {
                AutoSize = true,
                Tag = "sub",
                Text =
                    "Ctrl+C               Copy selected item(s)\r\n" +
                    "Ctrl+Shift+C     Copy file path(s) / plain text\r\n" +
                    "Ctrl+N              New text snippet\r\n" +
                    "Ctrl+E              Edit text item\r\n" +
                    "F2                     Rename / set item label\r\n" +
                    "Ctrl+P              Pin / unpin item\r\n" +
                    "Ctrl+1..9          Quick paste item 1–9",
                Margin = new Padding(0, S(2), 0, S(6))
            };
            Span(tipsText);
        }

        void UpdateStats()
        {
            if (statsLabel == null) return;
            int total = items.Count;
            int pinned = items.Count(x => x.Pinned);
            int texts = items.Count(x => x.Kind == ClipKind.Text);
            int imgs = items.Count(x => x.Kind == ClipKind.Image);
            int files = items.Count(x => x.Kind == ClipKind.Files);
            long imgBytes = 0;
            try
            {
                if (Directory.Exists(HistoryStore.ImagesDir))
                    foreach (string f in Directory.GetFiles(HistoryStore.ImagesDir, "*.png"))
                        imgBytes += new FileInfo(f).Length;
            }
            catch { }
            statsLabel.Text = string.Format(
                "Total items: {0} ({1} pinned)\r\nBreakdown: {2} text  ·  {3} images  ·  {4} file entries\r\nImage cache size: {5}\r\nData folder: {6}",
                total, pinned, texts, imgs, files, ShellInfo.FormatSize(imgBytes), Program.DataDir);
        }

        Button MakeButton(string text, bool primary)
        {
            return new Button
            {
                Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat,
                Padding = new Padding(S(10), S(4), S(10), S(4)),
                Margin = new Padding(0, 0, S(8), S(6)),
                Tag = primary ? "primary" : null,
                Cursor = Cursors.Hand
            };
        }

        void Section(string title, string subtitle)
        {
            var l = new Label { Text = title, AutoSize = true, Font = Fonts.Title, Tag = "accent", Margin = new Padding(0, S(row == 0 ? 2 : 16), 0, S(subtitle != null ? 2 : 6)) };
            Span(l);
            if (!string.IsNullOrEmpty(subtitle))
            {
                var sub = new Label { Text = subtitle, AutoSize = true, Tag = "sub", Margin = new Padding(0, 0, 0, S(8)) };
                Span(sub);
            }
        }

        void Span(Control c)
        {
            table.Controls.Add(c, 0, row);
            table.SetColumnSpan(c, 2);
            row++;
        }

        void Row(string label, Control c)
        {
            var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, S(7), S(12), S(7)) };
            c.Anchor = AnchorStyles.Left;
            if (c.Margin == new Padding(3)) c.Margin = new Padding(0, S(3), 0, S(3));
            table.Controls.Add(l, 0, row);
            table.Controls.Add(c, 1, row);
            row++;
        }

        void Check(string text, bool value, Action<bool> set, bool rethemes)
        {
            var cb = new CheckBox { Text = text, Checked = value, AutoSize = true, Margin = new Padding(0, S(4), 0, S(4)) };
            cb.CheckedChanged += (o, e) => { set(cb.Checked); Changed(rethemes); };
            Span(cb);
        }

        CheckBox Mod(string text, bool value, Action<bool> set)
        {
            var cb = new CheckBox { Text = text, Checked = value, AutoSize = true, Margin = new Padding(0, S(4), S(8), 0) };
            cb.CheckedChanged += (o, e) => { set(cb.Checked); Changed(false); };
            return cb;
        }

        void Combo(string label, string[] values, string[] labels, string current, Action<string> set, bool rethemes)
        {
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = S(245) };
            cb.Items.AddRange(labels);
            cb.SelectedIndex = Math.Max(0, Array.IndexOf(values, current));
            cb.SelectedIndexChanged += (o, e) => { set(values[cb.SelectedIndex]); Changed(rethemes); };
            Row(label, cb);
        }

        void Changed(bool rethemes)
        {
            bool ok = apply();
            s.Save();
            UpdateHotkeyStatus(ok);
            if (rethemes) ApplyTheme();
        }

        void UpdateHotkeyStatus(bool ok)
        {
            if (hotkeyStatus == null) return;
            hotkeyStatus.Text = ok ? "Press " + s.HotkeyText + " anywhere to open Smart Clipboard."
                                   : s.HotkeyText + " is unavailable (used by another app, or needs a modifier). Try another.";
            hotkeyStatus.ForeColor = ok ? Theme.Current.SubText : Theme.Current.Danger;
            hotkeyStatus.Tag = ok ? "sub" : "danger";
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.SetDwm(Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, Theme.Current.Dark ? 1 : 0);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ActiveControl = (Control)AcceptButton;
        }

        void ApplyTheme()
        {
            Theme t = Theme.Current;
            if (IsHandleCreated) Native.SetDwm(Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, t.Dark ? 1 : 0);
            Font = Fonts.Ui;
            BackColor = t.Bg;
            ForeColor = t.Text;
            sidebar.BackColor = t.HeaderBg;
            footer.BackColor = t.HeaderBg;
            content.BackColor = t.Bg;
            ThemeControls(content, t);
            ThemeControls(footer, t);
            foreach (var nb in navButtons) nb.Invalidate();
            if (accentPicker != null) accentPicker.Invalidate();
            Invalidate(true);
        }

        static void ThemeControls(Control parent, Theme t)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is AccentPicker) { c.BackColor = t.Bg; continue; }
                string tag = c.Tag as string;
                if (c is TextBox || c is ComboBox || c is NumericUpDown)
                {
                    c.BackColor = t.Input;
                    c.ForeColor = t.Text;
                }
                else if (c is Button)
                {
                    var b = (Button)c;
                    bool primary = tag == "primary";
                    bool danger = tag == "dangerbtn";
                    b.BackColor = primary ? t.Accent : t.Surface;
                    b.ForeColor = primary ? t.AccentText : danger ? t.Danger : t.Text;
                    b.FlatAppearance.BorderColor = primary ? t.Accent : t.Border;
                    b.FlatAppearance.MouseOverBackColor = primary ? Theme.Blend(t.Accent, t.Text, 0.12f) : t.SurfaceHover;
                }
                else
                {
                    c.BackColor = parent.BackColor;
                    c.ForeColor = tag == "accent" ? t.Accent : tag == "sub" ? t.SubText : tag == "danger" ? t.Danger : t.Text;
                }
                if (tag == "accent") c.Font = Fonts.Title;
                else if (!(c is Button)) c.Font = Fonts.Ui;
                ThemeControls(c, t);
            }
        }

        class NavButton : FlatControl
        {
            readonly string glyph, text;
            bool hover;
            public bool Active;

            public NavButton(string glyph, string text)
            {
                this.glyph = glyph;
                this.text = text;
                Cursor = Cursors.Hand;
            }

            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                Theme t = Theme.Current;
                Graphics g = e.Graphics;
                g.Clear(t.HeaderBg);
                if (Active || hover)
                    Gfx.FillRound(g, Active ? t.SurfaceSel : t.SurfaceHover, ClientRectangle, t.SmallRadius);
                if (Active)
                {
                    int ph = S(16);
                    Gfx.FillRound(g, t.Accent, new Rectangle(S(2), (Height - ph) / 2, S(3), ph), S(2));
                }
                Gfx.Glyph(g, glyph, Fonts.Icon, Active ? t.Accent : t.SubText, new Rectangle(S(8), 0, S(24), Height));
                TextRenderer.DrawText(g, text, Active ? Fonts.UiSemi : Fonts.Ui,
                    new Rectangle(S(34), 0, Width - S(38), Height), Active ? t.Text : t.SubText, Gfx.Line);
            }
        }

        class AccentPicker : FlatControl
        {
            readonly AppSettings s;
            readonly Action changed;
            readonly List<Rectangle> swatches = new List<Rectangle>();
            int hover = -1;

            public AccentPicker(AppSettings s, Action changed)
            {
                this.s = s;
                this.changed = changed;
                Cursor = Cursors.Hand;
                Height = S(32);
                Width = S(260);
            }

            void LayoutSwatches()
            {
                swatches.Clear();
                int d = S(22), gap = S(6), x = 0, y = (Height - d) / 2;
                for (int i = 0; i < Theme.AccentNames.Length; i++)
                {
                    swatches.Add(new Rectangle(x, y, d, d));
                    x += d + gap;
                }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int h = swatches.FindIndex(r => r.Contains(e.Location));
                if (h != hover) { hover = h; Invalidate(); }
            }

            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                int h = swatches.FindIndex(r => r.Contains(e.Location));
                if (h < 0) return;
                string name = Theme.AccentNames[h];
                if (name == "Custom")
                {
                    using (var cd = new ColorDialog { FullOpen = true, Color = Theme.AccentSwatchColor("Custom", Theme.Current.Dark, s.CustomAccentHex) })
                    {
                        if (cd.ShowDialog(FindForm()) != DialogResult.OK) return;
                        s.CustomAccentHex = string.Format("#{0:X2}{1:X2}{2:X2}", cd.Color.R, cd.Color.G, cd.Color.B);
                    }
                }
                s.Accent = name;
                Invalidate();
                if (changed != null) changed();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Theme t = Theme.Current;
                Graphics g = e.Graphics;
                g.Clear(t.Bg);
                LayoutSwatches();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = 0; i < Theme.AccentNames.Length; i++)
                {
                    string name = Theme.AccentNames[i];
                    Rectangle r = swatches[i];
                    Color c = Theme.AccentSwatchColor(name, t.Dark, s.CustomAccentHex);
                    bool sel = string.Equals(s.Accent, name, StringComparison.OrdinalIgnoreCase);

                    using (var b = new SolidBrush(c)) g.FillEllipse(b, r);
                    if (sel || i == hover)
                    {
                        var ring = Rectangle.Inflate(r, S(2), S(2));
                        using (var p = new Pen(sel ? t.Text : t.SubText, 1.5f)) g.DrawEllipse(p, ring);
                    }
                    if (name == "Custom" && !sel)
                    {
                        Gfx.Glyph(g, Glyphs.Palette, Fonts.IconSmall, Theme.Luma(c) > 0.55 ? Color.Black : Color.White, r);
                    }
                    else if (sel)
                    {
                        Gfx.Glyph(g, Glyphs.Check, Fonts.IconSmall, Theme.Luma(c) > 0.55 ? Color.Black : Color.White, r);
                    }
                }
            }
        }
    }

    /// <summary>Editor for changing a text item or creating a new snippet.</summary>
    internal class EditForm : Form
    {
        public readonly TextBox Box;
        public readonly TextBox LabelBox;
        public readonly CheckBox PinBox;
        readonly Label countLabel;

        public EditForm(string text, Icon icon, string title = "Edit clipboard item", bool showSnippetOptions = false, string initialLabel = "")
        {
            Theme t = Theme.Current;
            Text = title;
            Icon = icon;
            Font = Fonts.Ui;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = false;
            MinimizeBox = false;
            ClientSize = new Size(Theme.S(580), Theme.S(410));
            BackColor = t.Bg;
            ForeColor = t.Text;

            var topBar = new Panel { Dock = DockStyle.Top, Height = Theme.S(42), Padding = new Padding(Theme.S(14), Theme.S(8), Theme.S(14), Theme.S(4)) };
            var lblHint = new Label { Text = "Label (optional):", AutoSize = true, Dock = DockStyle.Left, ForeColor = t.SubText, TextAlign = ContentAlignment.MiddleLeft };
            LabelBox = new TextBox
            {
                Text = initialLabel ?? "", Dock = DockStyle.Fill, Font = Fonts.Ui, BackColor = t.Input, ForeColor = t.Text,
                BorderStyle = BorderStyle.FixedSingle
            };
            topBar.Controls.Add(LabelBox);
            topBar.Controls.Add(lblHint);

            Box = new TextBox
            {
                Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, AcceptsReturn = true, AcceptsTab = true,
                Dock = DockStyle.Fill, Text = text ?? "", Font = Fonts.Mono, BackColor = t.Input, ForeColor = t.Text, BorderStyle = BorderStyle.None
            };
            var holder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(14), Theme.S(8), Theme.S(14), 0) };
            holder.Controls.Add(Box);

            var footer = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(50), Padding = new Padding(Theme.S(14), Theme.S(10), Theme.S(14), Theme.S(10)) };
            countLabel = new Label { AutoSize = true, Dock = DockStyle.Left, ForeColor = t.SubText, Font = Fonts.UiSmall, TextAlign = ContentAlignment.MiddleLeft };
            var right = new FlowLayoutPanel { Dock = DockStyle.Right, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false };
            var save = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = t.Accent, ForeColor = t.AccentText, Padding = new Padding(Theme.S(12), Theme.S(3), Theme.S(12), Theme.S(3)) };
            save.FlatAppearance.BorderColor = t.Accent;
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = t.Surface, ForeColor = t.Text, Padding = new Padding(Theme.S(12), Theme.S(3), Theme.S(12), Theme.S(3)) };
            cancel.FlatAppearance.BorderColor = t.Border;
            right.Controls.Add(save);
            right.Controls.Add(cancel);

            if (showSnippetOptions)
            {
                PinBox = new CheckBox { Text = "Pin snippet", Checked = true, AutoSize = true, ForeColor = t.Text, Margin = new Padding(0, Theme.S(5), Theme.S(12), 0) };
                right.Controls.Add(PinBox);
            }

            footer.Controls.Add(countLabel);
            footer.Controls.Add(right);
            Controls.Add(holder);
            Controls.Add(topBar);
            Controls.Add(footer);
            CancelButton = cancel;

            Box.TextChanged += (o, e) => UpdateCounts();
            Box.KeyDown += (o, e) => { if (e.Control && e.KeyCode == Keys.Enter) { DialogResult = DialogResult.OK; Close(); } };
            UpdateCounts();
        }

        void UpdateCounts()
        {
            string s = Box.Text ?? "";
            int lines = s.Length == 0 ? 0 : s.Split('\n').Length;
            countLabel.Text = s.Length.ToString("N0") + " chars  ·  " + lines + (lines == 1 ? " line" : " lines") + "  ·  Ctrl+Enter to save";
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.SetDwm(Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, Theme.Current.Dark ? 1 : 0);
        }
    }

    /// <summary>Compact modal for setting or clearing an item's custom label.</summary>
    internal class LabelForm : Form
    {
        public readonly TextBox Box;

        public LabelForm(string current, Icon icon)
        {
            Theme t = Theme.Current;
            Text = "Set item label";
            Icon = icon;
            Font = Fonts.Ui;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = false;
            ClientSize = new Size(Theme.S(380), Theme.S(136));
            BackColor = t.Bg;
            ForeColor = t.Text;

            var lbl = new Label { Text = "Label (leave empty to remove):", AutoSize = true, Location = new Point(Theme.S(16), Theme.S(14)), ForeColor = t.SubText };
            Box = new TextBox
            {
                Text = current ?? "", Location = new Point(Theme.S(16), Theme.S(38)), Width = Theme.S(348),
                BackColor = t.Input, ForeColor = t.Text, Font = Fonts.Ui
            };
            var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = t.Accent, ForeColor = t.AccentText, Location = new Point(Theme.S(204), Theme.S(82)), Padding = new Padding(Theme.S(10), Theme.S(2), Theme.S(10), Theme.S(2)) };
            ok.FlatAppearance.BorderColor = t.Accent;
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = t.Surface, ForeColor = t.Text, Location = new Point(Theme.S(284), Theme.S(82)), Padding = new Padding(Theme.S(10), Theme.S(2), Theme.S(10), Theme.S(2)) };
            cancel.FlatAppearance.BorderColor = t.Border;

            Controls.AddRange(new Control[] { lbl, Box, ok, cancel });
            AcceptButton = ok;
            CancelButton = cancel;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.SetDwm(Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, Theme.Current.Dark ? 1 : 0);
        }
    }
}
