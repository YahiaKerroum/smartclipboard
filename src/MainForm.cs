using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

namespace SmartClipboard
{
    /// <summary>
    /// The clipboard window. By default it never takes focus (WS_EX_NOACTIVATE), so clicking an item pastes
    /// straight into the app you were typing in and the window stays open. It switches to "keyboard mode"
    /// (focusable) when opened with the hotkey, when you click the search box, or when you start a
    /// Ctrl/Shift multi-selection; pasting then hands focus back to the previous app first.
    /// </summary>
    internal class MainForm : Form
    {
        readonly AppSettings settings;
        readonly List<ClipItem> items;
        readonly ClipList list;
        readonly SearchBox search;
        readonly FilterBar filters;
        readonly BottomBar bottom;
        readonly GlyphButton btnAdd, btnPause, btnTop, btnSettings, btnClose;
        readonly ToolTip tips = new ToolTip { ShowAlways = true, InitialDelay = 400 };
        readonly Worker worker = new Worker();
        readonly PreviewForm preview;
        readonly NotifyIcon tray;
        readonly ToolStripMenuItem trayPause;
        readonly Timer hoverTimer = new Timer { Interval = 450 };
        readonly Timer saveTimer = new Timer { Interval = 1500 };
        readonly Timer captureTimer = new Timer { Interval = 60 };
        readonly Timer pasteTimer = new Timer();
        readonly Timer clockTimer = new Timer { Interval = 30000 };
        readonly Queue<DataObject> pasteQueue = new Queue<DataObject>();
        readonly Icon appIcon;
        readonly Bitmap headerIcon;
        readonly uint myPid = (uint)Process.GetCurrentProcess().Id;
        readonly Native.WinEventProc winEventProc;
        IntPtr winEventHook, lastExternal;
        ClipItem pendingHover;
        Rectangle pendingHoverRect;
        SettingsForm settingsForm;
        bool keyboardMode, exiting, startHidden, openSettingsOnStart;
        int pasteWaitStart;
        const int HotkeyId = 1;

        static int S(int v) { return Theme.S(v); }
        int HeaderHeight { get { return S(50); } }

        public MainForm(bool hidden, bool openSettingsOnStart)
        {
            startHidden = hidden;
            this.openSettingsOnStart = openSettingsOnStart;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Theme.Scale = g.DpiX / 96f;
            settings = AppSettings.Load();
            Fonts.Init(settings.FontScale);
            Theme.Current = Theme.Build(settings);
            items = HistoryStore.Load();
            appIcon = LoadAppIcon(32);
            headerIcon = AppIconBitmap(S(20));

            Text = "Smart Clipboard";
            Icon = appIcon;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            MinimumSize = new Size(S(330), S(380));
            Bounds = InitialBounds();

            search = new SearchBox();
            filters = new FilterBar();
            list = new ClipList();
            bottom = new BottomBar();
            btnAdd = HeaderButton(Glyphs.Add, "New snippet (Ctrl+N)", CreateSnippet);
            btnPause = HeaderButton(Glyphs.Pause, "Pause capture", TogglePause);
            btnTop = HeaderButton(Glyphs.Pin, "Keep on top", () => { settings.TopMost = !settings.TopMost; settings.Save(); ApplySettings(); });
            btnSettings = HeaderButton(Glyphs.Settings, "Settings (Ctrl+,)", OpenSettings);
            btnClose = HeaderButton(Glyphs.Close, "Hide (Esc / " + settings.HotkeyText + ")", HideWindow);
            preview = new PreviewForm(worker);

            search.Box.TextChanged += (s, e) => RefreshView();
            filters.Changed += RefreshView;
            list.PasteRequested += PasteItems;
            list.ContextRequested += ShowItemMenu;
            list.CopyRequested += it => CopyItemOrPath(new List<ClipItem> { it });
            list.PinToggled += it => TogglePin(new List<ClipItem> { it });
            list.DeleteRequested += it => DeleteItems(new List<ClipItem> { it });
            list.ThumbNeeded += RequestThumb;
            list.HoverChanged += OnHoverChanged;
            list.SelectionChanged += UpdateBottom;
            list.DragDataProvider = its => { preview.HidePreview(); return ClipData.BuildDragData(Order(its), settings); };
            bottom.PasteClicked += () => PasteItems(new List<ClipItem>(list.Selection), false);
            bottom.PlainClicked += () => PasteItems(new List<ClipItem>(list.Selection), true);
            bottom.CopyPathsClicked += () => CopyPaths(new List<ClipItem>(list.Selection), null);
            bottom.ClearClicked += list.ClearSelection;
            bottom.ResumeClicked += TogglePause;
            bottom.SortClicked += ToggleSort;
            bottom.LimitClicked += ShowLimitMenu;
            Controls.AddRange(new Control[] { search, filters, list, bottom });

            // Tray icon
            var menu = new ContextMenuStrip { Font = Fonts.Ui };
            AddMenu(menu.Items, "Show / hide", null, ToggleVisible).Font = Fonts.UiSemi;
            AddMenu(menu.Items, "New snippet…", null, CreateSnippet);
            AddMenu(menu.Items, "Settings…", null, OpenSettings);
            trayPause = AddMenu(menu.Items, "Pause capture", null, TogglePause);
            menu.Items.Add(new ToolStripSeparator());
            AddMenu(menu.Items, "Clear history", null, ConfirmClearHistory);
            menu.Items.Add(new ToolStripSeparator());
            AddMenu(menu.Items, "Exit", null, ExitApp);
            tray = new NotifyIcon { Icon = LoadAppIcon(SystemInformation.SmallIconSize.Width), Text = "Smart Clipboard", ContextMenuStrip = menu, Visible = true };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ToggleVisible(); };

            hoverTimer.Tick += (s, e) => ShowPreviewNow();
            saveTimer.Tick += (s, e) => { saveTimer.Stop(); HistoryStore.Save(items, settings.PersistHistory); };
            captureTimer.Tick += (s, e) => CaptureClipboard();
            pasteTimer.Tick += PasteTick;
            clockTimer.Tick += (s, e) => list.Invalidate();
            clockTimer.Start();

            winEventProc = OnForegroundChanged;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            ApplySettings();
            LayoutUi();
        }

        // ---------- window plumbing ----------

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style |= Native.WS_THICKFRAME;          // native resize + DWM shadow and rounded corners
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW;     // keep out of Alt+Tab and the taskbar
                if (!keyboardMode) cp.ExStyle |= Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void SetVisibleCore(bool value)
        {
            if (startHidden)
            {
                startHidden = false;
                if (!IsHandleCreated) CreateHandle();
                base.SetVisibleCore(false);
                return;
            }
            base.SetVisibleCore(value);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.AddClipboardFormatListener(Handle);
            RegisterHotkey();
            ApplyDwm();
            if (winEventHook == IntPtr.Zero)
                winEventHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, winEventProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
            IntPtr fg = Native.GetForegroundWindow();
            if (!IsOurs(fg)) lastExternal = fg;
            if (items.Count == 0) captureTimer.Start(); // pick up what's on the clipboard right now
            if (openSettingsOnStart) BeginInvoke((MethodInvoker)OpenSettings);
            if (settings.FirstRun)
            {
                settings.FirstRun = false;
                settings.Save();
                tray.ShowBalloonTip(6000, "Smart Clipboard is running",
                    "Press " + settings.HotkeyText + " to open it. Everything you copy shows up there.", ToolTipIcon.None);
            }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            Native.RemoveClipboardFormatListener(Handle);
            Native.UnregisterHotKey(Handle, HotkeyId);
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case Native.WM_NCCALCSIZE:
                    if (m.WParam != IntPtr.Zero) { m.Result = IntPtr.Zero; return; }
                    break;
                case Native.WM_NCHITTEST:
                    m.Result = (IntPtr)NonClientHitTest(m.LParam);
                    return;
                case Native.WM_NCLBUTTONDBLCLK:
                    return; // no maximize on double-click
                case Native.WM_NCACTIVATE:
                    // lParam = -1 updates the active state without repainting the old system
                    // title bar/frame over our custom header (the white bar on focus change).
                    m.LParam = (IntPtr)(-1);
                    base.WndProc(ref m);
                    Invalidate();
                    return;
                case Native.WM_NCPAINT:
                case Native.WM_NCUAHDRAWCAPTION:
                case Native.WM_NCUAHDRAWFRAME:
                    m.Result = IntPtr.Zero; // DWM draws the border and shadow; nothing else to paint
                    return;
                case Native.WM_MOUSEACTIVATE:
                    if (!keyboardMode)
                    {
                        if (WantsActivation()) { EnterKeyboardMode(); m.Result = (IntPtr)Native.MA_ACTIVATE; }
                        else m.Result = (IntPtr)Native.MA_NOACTIVATE;
                        return;
                    }
                    break;
                case Native.WM_CLIPBOARDUPDATE:
                    captureTimer.Stop();
                    captureTimer.Start(); // debounce bursts of updates
                    break;
                case Native.WM_HOTKEY:
                    if ((int)m.WParam == HotkeyId) { OnHotkey(); return; }
                    break;
            }
            if (m.Msg == Program.ShowMessage) { ShowWindow(true); return; }
            base.WndProc(ref m);
        }

        int NonClientHitTest(IntPtr lParam)
        {
            long lp = lParam.ToInt64();
            var p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
            int g = S(6);
            bool l = p.X < g, r = p.X >= ClientSize.Width - g, t = p.Y < g, b = p.Y >= ClientSize.Height - g;
            if (t && l) return Native.HTTOPLEFT;
            if (t && r) return Native.HTTOPRIGHT;
            if (b && l) return Native.HTBOTTOMLEFT;
            if (b && r) return Native.HTBOTTOMRIGHT;
            if (l) return Native.HTLEFT;
            if (r) return Native.HTRIGHT;
            if (t) return Native.HTTOP;
            if (b) return Native.HTBOTTOM;
            if (p.Y < HeaderHeight) return Native.HTCAPTION;
            return Native.HTCLIENT;
        }

        bool WantsActivation()
        {
            Point p = PointToClient(Cursor.Position);
            if (search.Bounds.Contains(p)) return true;
            bool mods = (ModifierKeys & (Keys.Control | Keys.Shift)) != 0;
            return mods && list.Bounds.Contains(p);
        }

        bool IsOurs(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            uint pid;
            Native.GetWindowThreadProcessId(hwnd, out pid);
            return pid == myPid;
        }

        void OnForegroundChanged(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (hwnd != IntPtr.Zero && !IsOurs(hwnd)) lastExternal = hwnd;
        }

        void EnterKeyboardMode()
        {
            if (!keyboardMode)
            {
                keyboardMode = true;
                Native.SetExStyle(Handle, Native.GetExStyle(Handle) & ~Native.WS_EX_NOACTIVATE);
            }
            list.KeyboardActive = true;
            if (list.CursorIndex < 0 && list.Items.Count > 0) list.CursorIndex = 0;
            list.Invalidate();
            BeginInvoke((MethodInvoker)delegate
            {
                Native.SetForegroundWindow(Handle);
                Activate();
                search.Box.Focus();
            });
        }

        void LeaveKeyboardMode(bool restoreFocus)
        {
            if (keyboardMode)
            {
                keyboardMode = false;
                Native.SetExStyle(Handle, Native.GetExStyle(Handle) | Native.WS_EX_NOACTIVATE);
                list.KeyboardActive = false;
                list.Invalidate();
            }
            if (restoreFocus && lastExternal != IntPtr.Zero && Native.IsWindow(lastExternal))
                Native.SetForegroundWindow(lastExternal);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (keyboardMode) LeaveKeyboardMode(false);
        }

        void OnHotkey()
        {
            if (!Visible) { ShowWindow(true); return; }
            if (keyboardMode && Native.GetForegroundWindow() == Handle) { HideWindow(); return; }
            EnterKeyboardMode();
        }

        void ShowWindow(bool keyboard)
        {
            if (!Visible) Show();
            if (keyboard) EnterKeyboardMode();
        }

        void HideWindow()
        {
            preview.HidePreview();
            hoverTimer.Stop();
            LeaveKeyboardMode(keyboardMode);
            Hide();
        }

        void ToggleVisible()
        {
            if (Visible) HideWindow(); else ShowWindow(false);
        }

        void ExitApp()
        {
            exiting = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideWindow();
                return;
            }
            settings.Bounds = Bounds;
            settings.Save();
            HistoryStore.Save(items, settings.PersistHistory);
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            if (winEventHook != IntPtr.Zero) Native.UnhookWinEvent(winEventHook);
            tray.Visible = false;
            tray.Dispose();
            base.OnFormClosed(e);
        }

        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResizeEnd(e);
            settings.Bounds = Bounds;
            settings.Save();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutUi();
            Invalidate();
        }

        void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (settings.Theme == ThemeMode.System || settings.Accent == "System")
                BeginInvoke((MethodInvoker)delegate { ApplySettings(); });
        }

        Rectangle InitialBounds()
        {
            Rectangle b = settings.Bounds;
            if (b.Width >= MinimumSize.Width && b.Height >= MinimumSize.Height && Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(b)))
                return b;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int w = S(400), h = Math.Min(S(640), wa.Height - S(24));
            return new Rectangle(wa.Right - w - S(12), wa.Bottom - h - S(12), w, h);
        }

        /// <summary>Decodes the best PNG frame from the embedded .ico (Icon.ToBitmap mangles PNG frames).</summary>
        static Bitmap AppIconBitmap(int size)
        {
            try
            {
                using (Stream s = typeof(MainForm).Assembly.GetManifestResourceStream("SmartClipboard.app.ico"))
                using (var r = new BinaryReader(s))
                {
                    r.ReadUInt16(); r.ReadUInt16();
                    int count = r.ReadUInt16(), bestSize = int.MaxValue;
                    uint bestOffset = 0, bestLen = 0;
                    for (int i = 0; i < count; i++)
                    {
                        int w = r.ReadByte(); r.ReadBytes(7);
                        uint len = r.ReadUInt32(), off = r.ReadUInt32();
                        if (w == 0) w = 256;
                        bool better = w >= size ? (w < bestSize || bestSize < size) : (bestSize < size && w > bestSize);
                        if (bestLen == 0 || better) { bestSize = w; bestOffset = off; bestLen = len; }
                    }
                    s.Position = bestOffset;
                    using (var ms = new MemoryStream(r.ReadBytes((int)bestLen)))
                    using (var img = Image.FromStream(ms))
                        return Gfx.Thumb(img, size, size);
                }
            }
            catch { return SystemIcons.Application.ToBitmap(); }
        }

        static Icon LoadAppIcon(int size)
        {
            using (Stream s = typeof(MainForm).Assembly.GetManifestResourceStream("SmartClipboard.app.ico"))
                return s != null ? new Icon(s, size, size) : (Icon)SystemIcons.Application.Clone();
        }

        GlyphButton HeaderButton(string glyph, string tip, Action click)
        {
            var b = new GlyphButton(glyph);
            b.Click += (s, e) => click();
            tips.SetToolTip(b, tip);
            Controls.Add(b);
            return b;
        }

        static ToolStripMenuItem AddMenu(ToolStripItemCollection c, string text, string keys, Action click)
        {
            var mi = new ToolStripMenuItem(text);
            if (keys != null) mi.ShortcutKeyDisplayString = keys;
            if (click != null) mi.Click += (s, e) => click();
            c.Add(mi);
            return mi;
        }

        // ---------- settings / theme ----------

        bool ApplySettings()
        {
            Fonts.Init(settings.FontScale);
            Theme.Current = Theme.Build(settings);
            ToolStripManager.Renderer = new MenuRenderer(Theme.Current);
            BackColor = Theme.Current.Bg;
            TopMost = settings.TopMost;
            double op = Math.Max(60, Math.Min(100, settings.Opacity)) / 100.0;
            if (Math.Abs(Opacity - op) > 0.001) Opacity = op;
            list.ClickToPaste = settings.ClickToPaste;
            list.Density = settings.Density;
            foreach (var b in new[] { btnAdd, btnPause, btnTop, btnSettings, btnClose }) b.BgOverride = Theme.Current.HeaderBg;
            search.ApplyTheme();
            bottom.Hotkey = settings.HotkeyText;
            bottom.SortBy = settings.SortBy;
            tips.SetToolTip(btnClose, "Hide (Esc / " + settings.HotkeyText + ")");
            tray.Text = "Smart Clipboard  ·  " + settings.HotkeyText;
            bool ok = !IsHandleCreated || RegisterHotkey();
            if (IsHandleCreated) ApplyDwm();
            TrimHistory();
            UpdateChrome();
            RefreshView();
            Invalidate(true);
            return ok;
        }

        void ApplyDwm()
        {
            Native.SetDwm(Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, Theme.Current.Dark ? 1 : 0);
            Native.SetDwm(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, 2);
            Native.SetDwm(Handle, Native.DWMWA_BORDER_COLOR, Theme.ColorRef(Theme.Current.Border));
        }

        bool RegisterHotkey()
        {
            Native.UnregisterHotKey(Handle, HotkeyId);
            Keys key;
            if (!Enum.TryParse(settings.HotkeyKey, out key)) key = Keys.V;
            uint mods = settings.HotkeyModifiers;
            bool fkey = key >= Keys.F1 && key <= Keys.F24;
            if (!fkey && (mods == 0 || mods == Native.MOD_SHIFT)) return false; // would hijack normal typing
            return Native.RegisterHotKey(Handle, HotkeyId, mods | Native.MOD_NOREPEAT, (uint)key);
        }

        void UpdateChrome()
        {
            btnTop.Toggled = settings.TopMost;
            btnPause.Glyph = settings.Paused ? Glyphs.Play : Glyphs.Pause;
            btnPause.Toggled = settings.Paused;
            tips.SetToolTip(btnPause, settings.Paused ? "Resume capture" : "Pause capture");
            trayPause.Checked = settings.Paused;
            bottom.Paused = settings.Paused;
            bottom.Invalidate();
            Invalidate(new Rectangle(0, 0, Width, HeaderHeight));
        }

        void TogglePause()
        {
            settings.Paused = !settings.Paused;
            settings.Save();
            UpdateChrome();
            ShowToast(settings.Paused ? "Capture paused" : "Capture resumed", !settings.Paused);
        }

        void ToggleSort()
        {
            settings.SortBy = settings.SortBy == SortMode.Recent ? SortMode.MostUsed : SortMode.Recent;
            settings.Save();
            RefreshView();
            ShowToast(settings.SortBy == SortMode.MostUsed ? "Sorted by most used" : "Sorted by recent");
        }

        void ShowToast(string message, bool success = true)
        {
            if (settings.ShowToast) list.ShowToast(message, success);
        }

        void OpenSettings()
        {
            if (settingsForm != null && !settingsForm.IsDisposed) { settingsForm.Activate(); return; }
            preview.HidePreview();
            settingsForm = new SettingsForm(settings, items, ApplySettings, ClearHistory, ExportHistory, appIcon);
            settingsForm.FormClosed += (s, e) => { settingsForm = null; };
            settingsForm.Show();
            settingsForm.Activate();
        }

        // ---------- layout & painting ----------

        void LayoutUi()
        {
            if (search == null || btnClose == null) return;
            int w = ClientSize.Width, h = ClientSize.Height, m = S(12), edge = S(5);
            int hh = HeaderHeight, bs = S(28), by = (hh - bs) / 2;
            btnClose.SetBounds(w - S(10) - bs, by, bs, bs);
            btnSettings.SetBounds(btnClose.Left - bs - S(2), by, bs, bs);
            btnTop.SetBounds(btnSettings.Left - bs - S(2), by, bs, bs);
            btnPause.SetBounds(btnTop.Left - bs - S(2), by, bs, bs);
            btnAdd.SetBounds(btnPause.Left - bs - S(2), by, bs, bs);
            search.SetBounds(m, hh + S(8), w - m * 2, S(36));
            filters.SetBounds(m, search.Bottom + S(9), w - m * 2, S(28));
            int bh = S(46);
            bottom.SetBounds(0, h - bh, w, bh);
            list.SetBounds(edge, filters.Bottom + S(8), w - edge * 2, Math.Max(0, bottom.Top - filters.Bottom - S(8)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            g.Clear(t.Bg);
            int hh = HeaderHeight, ic = S(20);
            using (var hb = new SolidBrush(t.HeaderBg)) g.FillRectangle(hb, 0, 0, Width, hh);
            using (var hp = new Pen(t.Border)) g.DrawLine(hp, 0, hh - 1, Width, hh - 1);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(headerIcon, new Rectangle(S(14), (hh - ic) / 2, ic, ic));
            int tx = S(14) + ic + S(9);
            string title = "Smart Clipboard";
            Size tsz = TextRenderer.MeasureText(g, title, Fonts.Title, Size.Empty, TextFormatFlags.NoPadding);
            int maxTitleW = Math.Max(0, btnAdd.Left - tx - S(16));
            TextRenderer.DrawText(g, title, Fonts.Title, new Rectangle(tx, 0, maxTitleW, hh), t.Text, Gfx.Line);
            if (maxTitleW > tsz.Width + S(12))
            {
                int dot = S(7);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var db = new SolidBrush(settings.Paused ? t.Danger : t.Success))
                    g.FillEllipse(db, tx + tsz.Width + S(7), (hh - dot) / 2, dot, dot);
                g.SmoothingMode = SmoothingMode.None;
            }
        }

        // ---------- history ----------

        void RefreshView()
        {
            if (search == null) return;
            string[] terms = search.Box.Text.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int f = filters.Selected;
            IEnumerable<ClipItem> q = items.Where(it => MatchesFilter(it, f) && terms.All(term => it.SearchText.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0));
            if (settings.SortBy == SortMode.MostUsed) q = q.OrderByDescending(x => x.Uses);
            if (settings.PinnedOnTop) q = q.Where(x => x.Pinned).Concat(q.Where(x => !x.Pinned));
            var view = q.ToList();

            bool filtered = terms.Length > 0 || f != 0;
            list.EmptyTitle = !filtered ? (settings.Paused ? "Capture is paused" : "Your clipboard is empty") : "Nothing matches";
            list.EmptyHint = !filtered ? "Copy some text, a screenshot or a few files — they'll show up here." : "Try another search or filter.";
            list.SetItems(view);
            UpdateBottom();
        }

        static bool MatchesFilter(ClipItem it, int f)
        {
            switch (f)
            {
                case 1: return it.Kind == ClipKind.Text && it.TextKind != TextKind.Link && it.TextKind != TextKind.Email;
                case 2: return it.Kind == ClipKind.Text && (it.TextKind == TextKind.Code || it.TextKind == TextKind.Json);
                case 3: return it.Kind == ClipKind.Image || (it.Kind == ClipKind.Files && (it.Group == FileGroup.Image || it.Group == FileGroup.Video));
                case 4: return it.Kind == ClipKind.Files;
                case 5: return it.Kind == ClipKind.Text && (it.TextKind == TextKind.Link || it.TextKind == TextKind.Email);
                case 6: return it.Pinned;
                default: return true;
            }
        }

        void UpdateBottom()
        {
            bottom.SelectedCount = list.Selection.Count;
            bottom.SelectionAllFiles = list.Selection.Count > 0 && list.Selection.All(x => x.HasPaths);
            bottom.TotalCount = items.Count;
            bottom.Limit = settings.MaxItems;
            bottom.SortBy = settings.SortBy;
            bottom.Invalidate();
        }

        void ScheduleSave()
        {
            saveTimer.Stop();
            saveTimer.Start();
        }

        static readonly int[] LimitChoices = { 10, 25, 50, 100, 200, 500, 1000, 2000 };

        /// <summary>Quick menu for how many (unpinned) items to keep; the oldest unpinned ones are dropped first.</summary>
        void ShowLimitMenu(Point screen)
        {
            preview.HidePreview();
            var m = new ContextMenuStrip { Font = Fonts.Ui };
            var title = new ToolStripMenuItem("Keep the newest… (pinned items always stay)") { Enabled = false };
            m.Items.Add(title);
            m.Items.Add(new ToolStripSeparator());
            var choices = LimitChoices.ToList();
            if (!choices.Contains(settings.MaxItems)) { choices.Add(settings.MaxItems); choices.Sort(); }
            foreach (int n in choices)
            {
                int limit = n;
                var mi = AddMenu(m.Items, limit + " items", null, () => SetLimit(limit));
                mi.Checked = limit == settings.MaxItems;
            }
            m.Items.Add(new ToolStripSeparator());
            AddMenu(m.Items, "Custom…", null, OpenSettings);
            m.Closed += (s, e) => BeginInvoke((MethodInvoker)(() => m.Dispose()));
            m.Show(new Point(screen.X, screen.Y - m.PreferredSize.Height - S(4)));
        }

        void SetLimit(int limit)
        {
            int unpinned = items.Count(x => !x.Pinned);
            if (unpinned > limit &&
                MessageBox.Show(this, "This removes the " + (unpinned - limit) + " oldest unpinned item" + (unpinned - limit == 1 ? "" : "s") +
                    ". Pinned items are kept.", "Smart Clipboard", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                return;
            settings.MaxItems = limit;
            settings.Save();
            TrimHistory();
            RefreshView();
            ScheduleSave();
        }

        /// <summary>Drops the oldest unpinned items until at most MaxItems unpinned items remain.</summary>
        void TrimHistory()
        {
            int unpinned = items.Count(x => !x.Pinned);
            for (int i = items.Count - 1; i >= 0 && unpinned > settings.MaxItems; i--)
            {
                if (items[i].Pinned) continue;
                HistoryStore.DeleteFiles(items[i]);
                items.RemoveAt(i);
                unpinned--;
            }
        }

        void CaptureClipboard()
        {
            captureTimer.Stop();
            if (settings.Paused) return;

            IntPtr owner = Native.GetClipboardOwner();
            uint pid = 0;
            if (owner != IntPtr.Zero)
            {
                Native.GetWindowThreadProcessId(owner, out pid);
                if (pid == myPid) return; // we put it there (pasting) — don't reorder history
            }
            if (pid == 0 && lastExternal != IntPtr.Zero) Native.GetWindowThreadProcessId(lastExternal, out pid);
            string exe = Native.GetProcessPath(pid);
            if (IsIgnoredApp(exe)) return;

            IDataObject d = null;
            for (int i = 0; i < 6 && d == null; i++)
            {
                try { d = Clipboard.GetDataObject(); }
                catch (ExternalException) { Thread.Sleep(30); }
            }
            if (d == null) return;

            ClipItem it;
            try
            {
                if (settings.RespectPrivacy && ClipData.IsPrivate(d)) return;
                it = ClipData.Read(d, settings);
            }
            catch { return; }
            if (it == null) return;
            it.Source = ShellInfo.AppName(exe);
            AddItem(it);
        }

        bool IsIgnoredApp(string exePath)
        {
            if (string.IsNullOrEmpty(exePath) || string.IsNullOrWhiteSpace(settings.IgnoredApps)) return false;
            string exe = Path.GetFileNameWithoutExtension(exePath), friendly = ShellInfo.AppName(exePath);
            foreach (string raw in settings.IgnoredApps.Split(',', ';'))
            {
                string n = raw.Trim();
                if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
                if (n.Length == 0) continue;
                if (exe.Equals(n, StringComparison.OrdinalIgnoreCase) || friendly.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        void AddItem(ClipItem it)
        {
            ClipItem existing = items.FirstOrDefault(x => x.Hash == it.Hash);
            if (existing != null)
            {
                existing.Time = DateTime.Now;
                if (!string.IsNullOrEmpty(it.Source)) existing.Source = it.Source;
                existing.Invalidate();
                items.Remove(existing);
                items.Insert(0, existing);
                if (it.Thumb != null) it.Thumb.Dispose();
            }
            else
            {
                if (it.Kind == ClipKind.Image && it.PngBytes != null)
                {
                    try
                    {
                        Directory.CreateDirectory(HistoryStore.ImagesDir);
                        it.ImageFile = it.Id + ".png";
                        File.WriteAllBytes(HistoryStore.ImagePath(it), it.PngBytes);
                    }
                    catch { return; }
                    it.PngBytes = null;
                }
                items.Insert(0, it);
                TrimHistory();
            }
            RefreshView();
            ScheduleSave();
        }

        void RequestThumb(ClipItem it)
        {
            if (it.ThumbRequested) return;
            it.ThumbRequested = true;
            if (it.Kind == ClipKind.Image)
            {
                string path = HistoryStore.ImagePath(it);
                int w = S(208), h = S(152);
                worker.Enqueue(() =>
                {
                    Bitmap b = null;
                    try { using (var src = Gfx.LoadBitmap(path)) b = Gfx.Thumb(src, w, h); } catch { }
                    Deliver(it, b, null);
                });
            }
            else if (it.Kind == ClipKind.Files && it.Files.Length > 0)
            {
                string first = it.Files[0];
                string[] files = it.Files;
                int px = S(112);
                worker.Enqueue(() => Deliver(it, ShellInfo.GetThumbnail(first, px), ShellInfo.Describe(files)));
            }
        }

        void Deliver(ClipItem it, Bitmap b, string meta)
        {
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (it.Thumb != null && b != null) it.Thumb.Dispose();
                    if (b != null) it.Thumb = b;
                    if (meta != null) it.Meta = meta;
                    list.Invalidate();
                });
            }
            catch { if (b != null) b.Dispose(); }
        }

        // ---------- pasting ----------

        List<ClipItem> Order(List<ClipItem> sel)
        {
            if (settings.SelectionOrder || sel.Count < 2) return new List<ClipItem>(sel);
            return sel.OrderBy(x => { int i = list.Items.IndexOf(x); return i < 0 ? int.MaxValue : i; }).ToList();
        }

        void PasteItems(List<ClipItem> sel, bool plain)
        {
            if (sel == null || sel.Count == 0) return;
            sel = Order(sel);
            List<DataObject> steps;
            try { steps = ClipData.BuildPasteSteps(sel, plain, settings); }
            catch { return; }
            if (steps.Count == 0) return;

            foreach (var it in sel)
            {
                it.Uses++;
                if (settings.MovePastedToTop) { it.Time = DateTime.Now; items.Remove(it); items.Insert(0, it); }
            }
            list.ClearSelection();
            if (settings.MovePastedToTop) RefreshView();
            ScheduleSave();
            RunPaste(steps);
        }

        void PasteText(string text)
        {
            DataObject d = ClipData.TextData(text, null);
            if (d != null) RunPaste(new List<DataObject> { d });
        }

        /// <summary>Puts each payload on the clipboard and sends Ctrl+V to the app that had focus.</summary>
        void RunPaste(List<DataObject> steps)
        {
            preview.HidePreview();
            hoverTimer.Stop();
            bool refocus = keyboardMode;
            if (keyboardMode) LeaveKeyboardMode(true);
            if (settings.HideAfterPaste) Hide();
            pasteTimer.Stop();
            pasteQueue.Clear();
            foreach (var d in steps) pasteQueue.Enqueue(d);
            pasteWaitStart = Environment.TickCount;

            // Fast path: the target app already has focus and no modifier keys are held, so paste right now.
            if (!refocus && !Native.ModifiersDown())
            {
                PasteNext();
                if (pasteQueue.Count == 0) return;
            }
            pasteTimer.Interval = refocus ? 30 : 15; // refocus: give Windows a moment to switch the foreground app
            pasteTimer.Start();
        }

        void PasteTick(object sender, EventArgs e)
        {
            // Wait (briefly) until the user lets go of Shift/Ctrl/Alt so they don't mix into our Ctrl+V.
            if (Native.ModifiersDown() && unchecked(Environment.TickCount - pasteWaitStart) < 1500) return;
            PasteNext();
            if (pasteQueue.Count == 0) pasteTimer.Stop();
            else pasteTimer.Interval = 150; // let the target read the clipboard before the next item replaces it
        }

        /// <summary>Puts the next payload on the clipboard and sends Ctrl+V. SetDataObject(copy: true) flushes synchronously.</summary>
        void PasteNext()
        {
            if (pasteQueue.Count == 0) return;
            if (!SetClipboard(pasteQueue.Dequeue())) { pasteQueue.Clear(); return; }
            Native.SendCtrlV();
        }

        static bool SetClipboard(DataObject d)
        {
            if (d == null) return false;
            try { Clipboard.SetDataObject(d, true, 6, 40); return true; }
            catch { return false; }
        }

        void CopyOnly(List<ClipItem> targets, bool forceFiles = false)
        {
            if (targets == null || targets.Count == 0) return;
            var ordered = Order(targets);
            List<DataObject> steps;
            if (forceFiles && ordered.All(x => x.Kind == ClipKind.Files))
            {
                var paths = ordered.SelectMany(x => x.Files).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var d = ClipData.FileData(paths);
                steps = d != null ? new List<DataObject> { d } : new List<DataObject>();
            }
            else
            {
                steps = ClipData.BuildPasteSteps(ordered, false, settings);
            }
            if (steps.Count > 0 && SetClipboard(steps[0]))
                ShowToast(ordered.Count == 1 ? "Copied to clipboard" : "Copied " + ordered.Count + " items");
        }

        void CopyItemOrPath(List<ClipItem> targets)
        {
            if (targets == null || targets.Count == 0) return;
            if (targets.All(x => x.HasPaths)) CopyPaths(targets, null);
            else CopyOnly(targets);
        }

        void CopyPaths(List<ClipItem> targets, PathFormat? overrideFormat)
        {
            if (targets == null || targets.Count == 0) return;
            var paths = Order(targets).SelectMany(x => x.GetPaths()).Where(p => !string.IsNullOrEmpty(p))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (paths.Count == 0) return;
            string formatted = ClipData.FormatPaths(paths, overrideFormat ?? settings.PathFormat, "\r\n");
            if (SetClipboard(ClipData.TextData(formatted, null)))
                ShowToast(paths.Count == 1 ? "Copied path" : "Copied " + paths.Count + " paths");
        }

        void CopyTextValue(string text, string toast)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (SetClipboard(ClipData.TextData(text, null))) ShowToast(toast);
        }

        List<ClipItem> KeyboardTargets()
        {
            if (list.Selection.Count > 0) return Order(list.Selection);
            return list.CursorItem != null ? new List<ClipItem> { list.CursorItem } : new List<ClipItem>();
        }

        // ---------- item actions ----------

        void TogglePin(List<ClipItem> targets)
        {
            bool pin = !targets.All(x => x.Pinned);
            foreach (var it in targets) it.Pinned = pin;
            RefreshView();
            ScheduleSave();
            ShowToast(pin ? "Pinned" : "Unpinned");
        }

        void DeleteItems(List<ClipItem> targets)
        {
            if (targets.Contains(preview.Item)) preview.HidePreview();
            foreach (var it in targets)
            {
                items.Remove(it);
                HistoryStore.DeleteFiles(it);
            }
            RefreshView();
            ScheduleSave();
        }

        void ClearHistory()
        {
            DeleteItems(items.Where(x => !x.Pinned).ToList());
            ShowToast("Cleared unpinned history");
        }

        void ConfirmClearHistory()
        {
            if (MessageBox.Show("Delete all clipboard history except pinned items?", "Smart Clipboard",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) ClearHistory();
        }

        void Merge(List<ClipItem> targets)
        {
            var it = new ClipItem { Kind = ClipKind.Text, Text = string.Join(settings.SeparatorText, targets.Select(x => x.Text).ToArray()), Source = "Smart Clipboard" };
            it.TextChangedReset();
            list.ClearSelection();
            AddItem(it);
            ShowToast("Merged " + targets.Count + " items");
        }

        void CreateSnippet()
        {
            preview.HidePreview();
            using (var f = new EditForm("", appIcon, "New snippet", true))
            {
                if (f.ShowDialog(this) == DialogResult.OK && f.Box.Text.Trim().Length > 0)
                {
                    var it = new ClipItem
                    {
                        Kind = ClipKind.Text,
                        Text = f.Box.Text,
                        Label = f.LabelBox.Text.Trim(),
                        Pinned = f.PinBox != null && f.PinBox.Checked,
                        Source = "Smart Clipboard"
                    };
                    it.TextChangedReset();
                    AddItem(it);
                    ShowToast("Snippet added");
                }
            }
        }

        void EditItem(ClipItem it)
        {
            using (var f = new EditForm(it.Text, appIcon, "Edit clipboard item", false, it.Label))
            {
                if (f.ShowDialog(this) == DialogResult.OK && f.Box.Text.Trim().Length > 0)
                {
                    it.Text = f.Box.Text;
                    it.Label = f.LabelBox.Text.Trim();
                    it.TextChangedReset();
                    RefreshView();
                    ScheduleSave();
                    ShowToast("Item updated");
                }
            }
        }

        void LabelItem(ClipItem it)
        {
            using (var f = new LabelForm(it.Label, appIcon))
            {
                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    it.Label = f.Box.Text.Trim();
                    it.Invalidate();
                    RefreshView();
                    ScheduleSave();
                    ShowToast(string.IsNullOrEmpty(it.Label) ? "Label removed" : "Label saved");
                }
            }
        }

        void SaveTextAs(ClipItem it)
        {
            string ext = it.TextKind == TextKind.Json ? "json" : "txt";
            using (var dlg = new SaveFileDialog
            {
                Filter = "Text file|*.txt|JSON file|*.json|Markdown|*.md|All files|*.*",
                FilterIndex = it.TextKind == TextKind.Json ? 2 : 1,
                FileName = "Clipboard " + it.Time.ToString("yyyy-MM-dd HHmmss") + "." + ext,
                Title = "Save text as"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    File.WriteAllText(dlg.FileName, it.Text ?? "");
                    ShowToast("Saved file");
                }
                catch (Exception ex) { MessageBox.Show(this, "Couldn't save file: " + ex.Message, "Smart Clipboard"); }
            }
        }

        void ExportHistory()
        {
            using (var dlg = new SaveFileDialog
            {
                Filter = "Text file|*.txt|Markdown|*.md",
                FileName = "SmartClipboard-export-" + DateTime.Now.ToString("yyyy-MM-dd") + ".txt",
                Title = "Export clipboard text history"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var lines = new List<string>();
                    foreach (var it in items)
                    {
                        string head = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] ({1}{2})",
                            it.Time, it.KindLabel, string.IsNullOrEmpty(it.Label) ? "" : " - " + it.Label);
                        lines.Add(head);
                        if (it.Kind == ClipKind.Text) lines.Add(it.Text ?? "");
                        else if (it.Kind == ClipKind.Files) lines.Add(string.Join(Environment.NewLine, it.Files));
                        else lines.Add(string.Format("<Image {0}x{1}>", it.ImageW, it.ImageH));
                        lines.Add(new string('-', 40));
                    }
                    File.WriteAllLines(dlg.FileName, lines.ToArray());
                    ShowToast("Exported history");
                }
                catch (Exception ex) { MessageBox.Show(this, "Couldn't export history: " + ex.Message, "Smart Clipboard"); }
            }
        }

        void SaveImageAs(ClipItem it)
        {
            using (var dlg = new SaveFileDialog
            {
                Filter = "PNG image|*.png|JPEG image|*.jpg|Bitmap|*.bmp",
                FileName = "Clipboard image " + it.Time.ToString("yyyy-MM-dd HHmmss"),
                Title = "Save image"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    using (Bitmap b = Gfx.LoadBitmap(HistoryStore.ImagePath(it)))
                    {
                        if (dlg.FilterIndex == 1) { b.Save(dlg.FileName, ImageFormat.Png); return; }
                        using (var flat = new Bitmap(b.Width, b.Height))
                        {
                            using (var g = Graphics.FromImage(flat)) { g.Clear(Color.White); g.DrawImage(b, 0, 0, b.Width, b.Height); }
                            flat.Save(dlg.FileName, dlg.FilterIndex == 2 ? ImageFormat.Jpeg : ImageFormat.Bmp);
                        }
                    }
                    ShowToast("Image saved");
                }
                catch (Exception ex) { MessageBox.Show(this, "Couldn't save the image: " + ex.Message, "Smart Clipboard"); }
            }
        }

        static void Open(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
        }

        static void ShowInFolder(string path)
        {
            try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { }
        }

        void ShowItemMenu(ClipItem it, Point screen)
        {
            preview.HidePreview();
            hoverTimer.Stop();
            List<ClipItem> targets = list.Selection.Count > 1 && list.Selection.Contains(it) ? Order(list.Selection) : new List<ClipItem> { it };
            bool multi = targets.Count > 1;
            bool allPaths = targets.All(x => x.HasPaths);

            var m = new ContextMenuStrip { Font = Fonts.Ui, ShowImageMargin = false };
            AddMenu(m.Items, multi ? "Paste " + targets.Count + " items" : "Paste", "Enter", () => PasteItems(targets, false)).Font = Fonts.UiSemi;
            if (allPaths)
            {
                int totalPaths = targets.Sum(x => x.GetPaths().Count());
                AddMenu(m.Items, totalPaths > 1 ? "Paste paths as text" : "Paste path as text", "Shift+Enter", () => PasteItems(targets, true));
                AddMenu(m.Items, totalPaths > 1 ? "Copy paths" : "Copy path", "Ctrl+Shift+C", () => CopyPaths(targets, null));
                var pathSub = AddMenu(m.Items, "Copy path as", null, null);
                AddMenu(pathSub.DropDownItems, @"Standard (C:\...)", null, () => CopyPaths(targets, PathFormat.Standard));
                AddMenu(pathSub.DropDownItems, "Quoted (\"C:\\...\")", null, () => CopyPaths(targets, PathFormat.Quoted));
                AddMenu(pathSub.DropDownItems, "Forward slashes (C:/...)", null, () => CopyPaths(targets, PathFormat.ForwardSlashes));
                var allP = targets.SelectMany(x => x.GetPaths()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                AddMenu(pathSub.DropDownItems, "File name(s) only", null, () => CopyTextValue(string.Join("\r\n", allP.Select(p => Path.GetFileName(p.TrimEnd('\\'))).ToArray()), "Copied file name"));
                AddMenu(pathSub.DropDownItems, "Folder path(s)", null, () => CopyTextValue(string.Join("\r\n", allP.Select(p => Path.GetDirectoryName(p.TrimEnd('\\')) ?? p).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()), "Copied folder path"));
                if (targets.All(x => x.Kind == ClipKind.Files))
                    AddMenu(m.Items, multi ? "Copy files to clipboard" : "Copy file to clipboard", null, () => CopyOnly(targets, true));
            }
            else
            {
                if (targets.Any(x => x.Kind != ClipKind.Image)) AddMenu(m.Items, "Paste as plain text", "Shift+Enter", () => PasteItems(targets, true));
                AddMenu(m.Items, "Copy to clipboard", "Ctrl+C", () => CopyOnly(targets));
            }
            m.Items.Add(new ToolStripSeparator());

            if (!multi) AddSmartActions(m.Items, it);
            else if (targets.All(x => x.Kind == ClipKind.Text))
            {
                AddMenu(m.Items, "Merge into one item", null, () => Merge(targets));
                m.Items.Add(new ToolStripSeparator());
            }

            if (!multi) AddMenu(m.Items, string.IsNullOrEmpty(it.Label) ? "Add label…" : "Rename label…", "F2", () => LabelItem(it));
            AddMenu(m.Items, targets.All(x => x.Pinned) ? "Unpin" : "Pin", "Ctrl+P", () => TogglePin(targets));
            AddMenu(m.Items, multi ? "Delete " + targets.Count + " items" : "Delete", "Del", () => DeleteItems(targets));
            m.Closed += (s, e) => BeginInvoke((MethodInvoker)(() => m.Dispose()));
            m.Show(screen);
        }

        void AddSmartActions(ToolStripItemCollection c, ClipItem it)
        {
            int before = c.Count;
            if (it.Kind == ClipKind.Text)
            {
                string t = it.Text.Trim();
                switch (it.TextKind)
                {
                    case TextKind.Link:
                        AddMenu(c, "Open link", null, () => Open(t.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + t : t));
                        break;
                    case TextKind.Email:
                        AddMenu(c, "Write an email", null, () => Open("mailto:" + t));
                        break;
                    case TextKind.Color:
                        var sub = AddMenu(c, "Paste color as", null, null);
                        foreach (string fmt in new[] { "HEX", "RGB", "HSL" })
                        {
                            string v = TextTools.ColorAs(it.Swatch, fmt);
                            AddMenu(sub.DropDownItems, v, fmt, () => PasteText(v));
                        }
                        break;
                    case TextKind.Path:
                        if (File.Exists(t) || Directory.Exists(t))
                        {
                            AddMenu(c, "Open", null, () => Open(t));
                            AddMenu(c, "Show in folder", null, () => ShowInFolder(t));
                        }
                        break;
                }
                var tr = AddMenu(c, "Transform and paste", null, null);
                foreach (string name in TextTools.Names)
                {
                    string n = name;
                    AddMenu(tr.DropDownItems, n, null, () => PasteText(TextTools.Apply(n, it.Text)));
                }
                AddMenu(c, "Edit…", "Ctrl+E", () => EditItem(it));
                AddMenu(c, "Save text as…", null, () => SaveTextAs(it));
                if (it.TextKind != TextKind.Link && t.Length < 300)
                    AddMenu(c, "Search the web", null, () => Open("https://www.google.com/search?q=" + Uri.EscapeDataString(t)));
            }
            else if (it.Kind == ClipKind.Image)
            {
                AddMenu(c, "Open image", null, () => { string f = ClipData.ExportImageToTemp(it); if (f != null) Open(f); });
                AddMenu(c, "Save image as…", null, () => SaveImageAs(it));
                AddMenu(c, "Copy as file", null, () => { string f = ClipData.ExportImageToTemp(it); if (f != null && SetClipboard(ClipData.FileData(new[] { f }))) ShowToast("Copied image as file"); });
                AddMenu(c, "Copy temp file path", null, () => { string f = ClipData.ExportImageToTemp(it); if (f != null) CopyTextValue(ClipData.FormatPath(f, settings.PathFormat), "Copied image path"); });
            }
            else if (it.Kind == ClipKind.Files && it.Files.Length > 0)
            {
                string first = it.Files[0];
                if (it.Files.Length == 1) AddMenu(c, "Open", null, () => Open(first));
                AddMenu(c, "Show in folder", null, () => ShowInFolder(first));
            }
            if (c.Count > before) c.Add(new ToolStripSeparator());
        }

        // ---------- hover preview ----------

        void OnHoverChanged(ClipItem it, Rectangle rect)
        {
            hoverTimer.Stop();
            pendingHover = it;
            pendingHoverRect = rect;
            if (it == null) { preview.HidePreview(); return; }
            if (!settings.HoverPreview) return;
            if (preview.Visible) ShowPreviewNow(); else hoverTimer.Start();
        }

        void ShowPreviewNow()
        {
            hoverTimer.Stop();
            if (pendingHover != null && Visible && settings.HoverPreview && list.Items.Contains(pendingHover))
                preview.ShowFor(pendingHover, pendingHoverRect, Bounds);
        }

        // ---------- keyboard ----------

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            bool shift = (keyData & Keys.Shift) != 0, ctrl = (keyData & Keys.Control) != 0;
            bool searchEmpty = search.Box.TextLength == 0;
            switch (key)
            {
                case Keys.Down: list.MoveCursor(1, shift); return true;
                case Keys.Up: list.MoveCursor(-1, shift); return true;
                case Keys.PageDown: list.MoveCursor(6, shift); return true;
                case Keys.PageUp: list.MoveCursor(-6, shift); return true;
                case Keys.Home:
                    if (ctrl || searchEmpty) { list.MoveCursor(-1000000, shift); return true; }
                    break;
                case Keys.End:
                    if (ctrl || searchEmpty) { list.MoveCursor(1000000, shift); return true; }
                    break;
                case Keys.Enter:
                    PasteItems(KeyboardTargets(), shift);
                    return true;
                case Keys.Space:
                    if (ctrl || searchEmpty) { list.ToggleCursor(); return true; }
                    break;
                case Keys.Escape:
                    if (!searchEmpty) search.Box.Clear();
                    else if (list.Selection.Count > 0) list.ClearSelection();
                    else LeaveKeyboardMode(true);
                    return true;
                case Keys.Delete:
                    if (searchEmpty || ctrl)
                    {
                        var tg = KeyboardTargets();
                        if (tg.Count > 0) DeleteItems(tg);
                        return true;
                    }
                    break;
                case Keys.A:
                    if (ctrl && searchEmpty) { list.SelectAll(); return true; }
                    break;
                case Keys.C:
                    if (ctrl && shift)
                    {
                        var tg = KeyboardTargets();
                        if (tg.Count > 0)
                        {
                            if (tg.All(x => x.HasPaths)) CopyPaths(tg, null);
                            else CopyTextValue(string.Join(settings.SeparatorText, tg.Where(x => x.Kind == ClipKind.Text).Select(x => x.Text).ToArray()), "Copied plain text");
                            return true;
                        }
                    }
                    else if (ctrl && (!search.Box.Focused || search.Box.SelectionLength == 0))
                    {
                        var tg = KeyboardTargets();
                        if (tg.Count > 0) { CopyOnly(tg); return true; }
                    }
                    break;
                case Keys.E:
                    if (ctrl && list.CursorItem != null && list.CursorItem.Kind == ClipKind.Text)
                    {
                        EditItem(list.CursorItem);
                        return true;
                    }
                    break;
                case Keys.N:
                    if (ctrl) { CreateSnippet(); return true; }
                    break;
                case Keys.F2:
                    if (list.CursorItem != null) { LabelItem(list.CursorItem); return true; }
                    break;
                case Keys.P:
                    if (ctrl) { var tg = KeyboardTargets(); if (tg.Count > 0) TogglePin(tg); return true; }
                    break;
                case Keys.F:
                    if (ctrl) { search.Box.Focus(); search.Box.SelectAll(); return true; }
                    break;
                case Keys.Tab:
                    filters.Cycle(shift ? -1 : 1);
                    return true;
                case Keys.Oemcomma:
                    if (ctrl) { OpenSettings(); return true; }
                    break;
                case Keys.Apps:
                    if (list.CursorItem != null)
                    {
                        Rectangle r = list.CursorScreenRect();
                        ShowItemMenu(list.CursorItem, new Point(r.Left + S(40), r.Top + r.Height / 2));
                    }
                    return true;
            }
            if (ctrl && key >= Keys.D1 && key <= Keys.D9)
            {
                int n = key - Keys.D1;
                if (n < list.Items.Count) PasteItems(new List<ClipItem> { list.Items[n] }, shift);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
