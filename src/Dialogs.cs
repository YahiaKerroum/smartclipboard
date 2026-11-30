using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SmartClipboard
{
    /// <summary>Settings window. Every change applies immediately.</summary>
    internal class SettingsForm : Form
    {
        readonly AppSettings s;
        readonly Func<bool> apply;          // applies settings, returns whether the hotkey registered
        readonly Action clearHistory;
        readonly TableLayoutPanel table;
        readonly Panel scroller;
        Label hotkeyStatus;
        TextBox customSep;
        int row;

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

        public SettingsForm(AppSettings settings, Func<bool> apply, Action clearHistory, Icon icon)
        {
            s = settings;
            this.apply = apply;
            this.clearHistory = clearHistory;
            Text = "Smart Clipboard settings";
            Icon = icon;
            Font = Fonts.Ui;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(S(540), S(660));
            MinimumSize = new Size(S(460), S(400));

            scroller = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(S(24), S(8), S(24), S(16)) };
            table = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
            scroller.Controls.Add(table);

            var footer = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true,
                Padding = new Padding(S(16), S(10), S(16), S(12))
            };
            var done = MakeButton("Done", true);
            done.Click += (o, e) => Close();
            var clear = MakeButton("Clear history", false);
            clear.Click += (o, e) =>
            {
                if (MessageBox.Show(this, "Delete all clipboard history except pinned items?", "Smart Clipboard",
                        MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) clearHistory();
            };
            var folder = MakeButton("Open data folder", false);
            folder.Click += (o, e) => { try { Process.Start("explorer.exe", "\"" + Program.DataDir + "\""); } catch { } };
            footer.Controls.Add(done);
            footer.Controls.Add(clear);
            footer.Controls.Add(folder);

            Controls.Add(scroller);
            Controls.Add(footer);
            AcceptButton = done;
            CancelButton = done;

            Build();
            ApplyTheme();
        }

        Button MakeButton(string text, bool primary)
        {
            var b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Padding = new Padding(S(10), S(3), S(10), S(3)), Margin = new Padding(S(6), 0, 0, 0), Tag = primary ? "primary" : null };
            return b;
        }

        void Build()
        {
            Section("Appearance");
            Combo("Theme", new[] { "System", "Dark", "Light" }, new[] { "Match Windows", "Dark", "Light" }, s.Theme.ToString(),
                v => { s.Theme = (ThemeMode)Enum.Parse(typeof(ThemeMode), v); }, true);
            Combo("Accent color", Theme.AccentNames, Theme.AccentNames.Select(a => a == "System" ? "Windows accent" : a).ToArray(), s.Accent,
                v => { s.Accent = v; }, true);
            var opacity = new TrackBar { Minimum = 60, Maximum = 100, TickFrequency = 10, SmallChange = 5, LargeChange = 10, Value = Math.Max(60, Math.Min(100, s.Opacity)), Width = S(200), AutoSize = false, Height = S(30) };
            opacity.ValueChanged += (o, e) => { s.Opacity = opacity.Value; Changed(false); };
            Row("Window opacity", opacity);
            Check("Compact list", s.Compact, v => s.Compact = v);
            Check("Keep the window above other windows", s.TopMost, v => s.TopMost = v);

            Section("Shortcut to show / hide the window");
            var hk = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, S(2), 0, S(2)) };
            hk.Controls.Add(Mod("Win", s.HotkeyWin, v => s.HotkeyWin = v));
            hk.Controls.Add(Mod("Ctrl", s.HotkeyCtrl, v => s.HotkeyCtrl = v));
            hk.Controls.Add(Mod("Alt", s.HotkeyAlt, v => s.HotkeyAlt = v));
            hk.Controls.Add(Mod("Shift", s.HotkeyShift, v => s.HotkeyShift = v));
            var key = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = S(84) };
            foreach (string k in HotkeyKeys) key.Items.Add(AppSettings.KeyLabel(k));
            key.SelectedIndex = Math.Max(0, Array.IndexOf(HotkeyKeys, s.HotkeyKey));
            key.SelectedIndexChanged += (o, e) => { s.HotkeyKey = HotkeyKeys[key.SelectedIndex]; Changed(false); };
            hk.Controls.Add(key);
            Span(hk);
            hotkeyStatus = new Label { AutoSize = true, Margin = new Padding(0, 0, 0, S(6)) };
            Span(hotkeyStatus);

            Section("Pasting");
            Combo("Clicking an item", new[] { "paste", "select" }, new[] { "Pastes it right away", "Selects it (double-click pastes)" },
                s.ClickToPaste ? "paste" : "select", v => s.ClickToPaste = v == "paste", false);
            Combo("Between multiple items", AppSettings.SeparatorNames, AppSettings.SeparatorLabels, s.Separator, v =>
            {
                s.Separator = v;
                if (customSep != null) customSep.Enabled = v == "Custom";
            }, false);
            customSep = new TextBox { Text = (s.CustomSeparator ?? "").Replace("\r\n", "\\n").Replace("\t", "\\t"), Width = S(200), Enabled = s.Separator == "Custom" };
            customSep.TextChanged += (o, e) => { s.CustomSeparator = customSep.Text.Replace("\\n", "\r\n").Replace("\\t", "\t"); Changed(false); };
            Row("Custom separator (\\n = new line)", customSep);
            Combo("Paste multiple items in", new[] { "selection", "list" }, new[] { "The order I selected them", "List order" },
                s.SelectionOrder ? "selection" : "list", v => s.SelectionOrder = v == "selection", false);
            Check("Keep formatting (rich text / HTML) when pasting", s.KeepFormatting, v => s.KeepFormatting = v);
            Check("Hide the window after pasting", s.HideAfterPaste, v => s.HideAfterPaste = v);
            Check("Move pasted items to the top", s.MovePastedToTop, v => s.MovePastedToTop = v);

            Section("History");
            var max = new NumericUpDown { Minimum = 1, Maximum = 5000, Increment = 10, Value = Math.Max(1, Math.Min(5000, s.MaxItems)), Width = S(100) };
            max.ValueChanged += (o, e) => { s.MaxItems = (int)max.Value; Changed(false); };
            Row("Items to keep (oldest removed first, pinned always stay)", max);
            Check("Remember history after restart", s.PersistHistory, v => s.PersistHistory = v);
            Check("Capture images (screenshots, copied pictures)", s.CaptureImages, v => s.CaptureImages = v);
            Check("Capture copied files, photos and videos", s.CaptureFiles, v => s.CaptureFiles = v);
            Check("Show a large preview when hovering", s.HoverPreview, v => s.HoverPreview = v);
            Check("Keep pinned items at the top", s.PinnedOnTop, v => s.PinnedOnTop = v);

            Section("Privacy");
            Check("Skip passwords and content apps mark as private", s.RespectPrivacy, v => s.RespectPrivacy = v);
            var ignored = new TextBox { Text = s.IgnoredApps, Width = S(220) };
            ignored.TextChanged += (o, e) => { s.IgnoredApps = ignored.Text; Changed(false); };
            Row("Never capture from these apps", ignored);
            Span(new Label { Text = "Program names separated by commas, e.g. KeePass, 1Password", AutoSize = true, Tag = "sub", Margin = new Padding(0, 0, 0, S(6)) });
            Check("Pause capturing", s.Paused, v => s.Paused = v);

            Section("System");
            var startup = new CheckBox { Text = "Start Smart Clipboard with Windows", Checked = AppSettings.StartWithWindows, AutoSize = true, Margin = new Padding(0, S(4), 0, S(4)) };
            startup.CheckedChanged += (o, e) => { AppSettings.StartWithWindows = startup.Checked; };
            Span(startup);

            UpdateHotkeyStatus(true);
        }

        void Section(string title)
        {
            var l = new Label { Text = title, AutoSize = true, Font = Fonts.Title, Tag = "accent", Margin = new Padding(0, S(row == 0 ? 6 : 18), 0, S(6)) };
            Span(l);
        }

        void Span(Control c)
        {
            table.Controls.Add(c, 0, row);
            table.SetColumnSpan(c, 2);
            row++;
        }

        void Row(string label, Control c)
        {
            var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, S(6), S(12), S(6)) };
            c.Anchor = AnchorStyles.Left;
            if (c.Margin == new Padding(3)) c.Margin = new Padding(0, S(3), 0, S(3));
            table.Controls.Add(l, 0, row);
            table.Controls.Add(c, 1, row);
            row++;
        }

        void Check(string text, bool value, Action<bool> set)
        {
            var cb = new CheckBox { Text = text, Checked = value, AutoSize = true, Margin = new Padding(0, S(4), 0, S(4)) };
            cb.CheckedChanged += (o, e) => { set(cb.Checked); Changed(false); };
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
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = S(230) };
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
            BackColor = t.Bg;
            ForeColor = t.Text;
            ThemeControls(this, t);
            Invalidate(true);
        }

        static void ThemeControls(Control parent, Theme t)
        {
            foreach (Control c in parent.Controls)
            {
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
                    b.BackColor = primary ? t.Accent : t.Surface;
                    b.ForeColor = primary ? t.AccentText : t.Text;
                    b.FlatAppearance.BorderColor = primary ? t.Accent : t.Border;
                    b.FlatAppearance.MouseOverBackColor = primary ? Theme.Blend(t.Accent, t.Text, 0.12f) : t.SurfaceHover;
                }
                else
                {
                    c.BackColor = t.Bg;
                    c.ForeColor = tag == "accent" ? t.Accent : tag == "sub" ? t.SubText : tag == "danger" ? t.Danger : t.Text;
                }
                ThemeControls(c, t);
            }
        }
    }

    /// <summary>Simple editor for changing a text item.</summary>
    internal class EditForm : Form
    {
        public readonly TextBox Box;

        public EditForm(string text, Icon icon)
        {
            Theme t = Theme.Current;
            Text = "Edit clipboard item";
            Icon = icon;
            Font = Fonts.Ui;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = false;
            MinimizeBox = false;
            ClientSize = new Size(Theme.S(560), Theme.S(380));
            BackColor = t.Bg;
            ForeColor = t.Text;

            Box = new TextBox
            {
                Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, AcceptsReturn = true, AcceptsTab = true,
                Dock = DockStyle.Fill, Text = text, Font = Fonts.Mono, BackColor = t.Input, ForeColor = t.Text, BorderStyle = BorderStyle.None
            };
            var holder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(14), Theme.S(14), Theme.S(14), 0) };
            holder.Controls.Add(Box);

            var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(Theme.S(12)) };
            var save = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = t.Accent, ForeColor = t.AccentText, Padding = new Padding(Theme.S(10), Theme.S(3), Theme.S(10), Theme.S(3)) };
            save.FlatAppearance.BorderColor = t.Accent;
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = t.Surface, ForeColor = t.Text, Padding = new Padding(Theme.S(10), Theme.S(3), Theme.S(10), Theme.S(3)) };
            cancel.FlatAppearance.BorderColor = t.Border;
            footer.Controls.Add(save);
            footer.Controls.Add(cancel);
            Controls.Add(holder);
            Controls.Add(footer);
            CancelButton = cancel;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.SetDwm(Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, Theme.Current.Dark ? 1 : 0);
        }
    }
}
