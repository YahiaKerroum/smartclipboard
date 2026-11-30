<div align="center">

<img src="assets/screenshots/dark.png" alt="Smart Clipboard" width="360" align="right">

# Smart Clipboard

**A clipboard manager for Windows that stays open while you paste.**

Click an item and it pastes into the app you're typing in — the window doesn't close, so you can keep clicking.
Select several items and paste them in one go. Text, images, files and videos all get real previews.

![Windows 10 / 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows&logoColor=white)
![.NET Framework 4.8](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4)
![No dependencies](https://img.shields.io/badge/dependencies-none-success)
![License: MIT](https://img.shields.io/badge/license-MIT-green)

</div>

<br clear="right">

## Why

The built-in Windows clipboard history (<kbd>Win</kbd>+<kbd>V</kbd>) closes every time you paste. If you're
filling in a form, assembling a document, or moving several snippets between apps, you reopen it again and again.
Smart Clipboard is a small always-available window that **never steals focus**: clicking an item pastes it where
your cursor is, and the window stays right where it was.

## Features

**Paste without losing your place**
- One click pastes into the app you were typing in; the window stays open
- Middle-click pastes as plain text
- Drag any item straight into another app or a folder (images become `.png` files)

**Select several, paste once**
- <kbd>Ctrl</kbd>+click to pick items one by one — a numbered badge shows the paste order
- <kbd>Shift</kbd>+click or <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+click to select a range
- <kbd>↑</kbd>/<kbd>↓</kbd> to move, <kbd>Shift</kbd>+<kbd>↑</kbd>/<kbd>↓</kbd> to extend the selection
- Text is joined with a separator of your choice (new line, space, comma, tab, custom); files are pasted as one
  file list; mixed selections are pasted one after another

**Understands what you copied**
- Detects links, emails, colors, code, JSON, numbers and file paths, each with its own look
- Colors show a live swatch and can be pasted as HEX, RGB or HSL
- Code is shown in a monospace font; links open in your browser; paths open in Explorer
- *Transform and paste*: UPPERCASE, lowercase, Title Case, trim, join lines, sort, remove duplicates…
- Remembers which app each item came from

**Images, files and videos**
- Screenshots and copied pictures are kept with thumbnails and their dimensions
- Copied files show real Windows thumbnails — the actual frame of a video, the photo itself, the first page of a document
- Videos show duration and resolution; files show their size
- Hover any item for a large preview: the full image, full text, all files, or color values

**Fast to find things**
- Search across everything, plus filters for Text, Images, Files, Links and Pinned
- Pin items to keep them forever (pinned items survive "Clear history" and the history limit)
- Choose how many items to keep right from the bottom bar (**Limit ▾**); when the limit is reached, the oldest
  unpinned items are removed first
- Rich text and HTML formatting are kept when pasting (or turned off, per your preference)

**Respects your privacy**
- Skips content that password managers and other apps mark as private
- Ignore specific apps entirely
- Pause capture any time from the window or the tray
- Everything stays on your PC — no network access, no telemetry

**Looks at home on Windows 11**
- Dark and light themes that follow Windows, using your Windows accent color (or pick your own)
- Rounded corners, shadow, compact mode, adjustable opacity, always-on-top toggle

<p align="center">
  <img src="assets/screenshots/light.png" alt="Light theme" width="320">
  &nbsp;&nbsp;
  <img src="assets/screenshots/settings.png" alt="Settings" width="430">
</p>

## Getting started

Smart Clipboard is a single `.exe` with no dependencies. It is built with the C# compiler that ships with every
Windows 10 and 11 installation, so you don't need Visual Studio or an SDK.

```powershell
git clone https://github.com/YahiaKerroum/smartclipboard.git
cd smartclipboard
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Run
```

The app appears in the bottom-right corner and in the system tray. Press <kbd>Win</kbd>+<kbd>Alt</kbd>+<kbd>V</kbd>
to show or hide it from anywhere. To start it automatically, open **Settings → Start Smart Clipboard with Windows**.

## Controls

| Action | Mouse | Keyboard (after <kbd>Win</kbd>+<kbd>Alt</kbd>+<kbd>V</kbd>) |
|---|---|---|
| Paste an item | Click | <kbd>Enter</kbd> |
| Paste as plain text | Middle-click | <kbd>Shift</kbd>+<kbd>Enter</kbd> |
| Add / remove from selection | <kbd>Ctrl</kbd>+click | <kbd>Space</kbd> or <kbd>Ctrl</kbd>+<kbd>Space</kbd> |
| Select a range | <kbd>Shift</kbd>+click or <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+click | <kbd>Shift</kbd>+<kbd>↑</kbd> / <kbd>↓</kbd> |
| Select everything shown | | <kbd>Ctrl</kbd>+<kbd>A</kbd> |
| Paste the selection | **Paste** button in the bottom bar | <kbd>Enter</kbd> |
| Paste item 1–9 | | <kbd>Ctrl</kbd>+<kbd>1</kbd> … <kbd>Ctrl</kbd>+<kbd>9</kbd> |
| Pin / unpin | Pin button on hover | <kbd>Ctrl</kbd>+<kbd>P</kbd> |
| Delete | Trash button on hover | <kbd>Delete</kbd> |
| More actions | Right-click | <kbd>Menu</kbd> key |
| Search | Click the search box | Just start typing · <kbd>Ctrl</kbd>+<kbd>F</kbd> |
| Next / previous filter | Click a chip | <kbd>Tab</kbd> / <kbd>Shift</kbd>+<kbd>Tab</kbd> |
| Change the history limit | **Limit ▾** in the bottom bar | |
| Settings | Gear button | <kbd>Ctrl</kbd>+<kbd>,</kbd> |
| Give focus back / clear | | <kbd>Esc</kbd> |

When the window has keyboard focus, pasting first hands focus back to the app you came from, then pastes there.

## Settings

All settings apply instantly and are stored in `%APPDATA%\SmartClipboard\settings.ini`.

| Group | Options |
|---|---|
| Appearance | Theme (system / dark / light), accent color, opacity, compact list, always on top |
| Shortcut | Any combination of Win / Ctrl / Alt / Shift plus a key |
| Pasting | Click to paste or click to select, separator for multi-paste, paste order (selection order or list order), keep formatting, hide after pasting, move pasted items to top |
| History | Number of items to keep (oldest unpinned removed first), remember history after restart, capture images, capture files, hover previews, pinned items on top |
| Privacy | Skip private content, ignored apps, pause capture |
| System | Start with Windows |

## How it works

- **Never stealing focus.** The window uses the `WS_EX_NOACTIVATE` style and answers `WM_MOUSEACTIVATE` with
  `MA_NOACTIVATE`, so clicks reach it without taking focus from the app you're typing in. Pasting puts the item on
  the clipboard and sends <kbd>Ctrl</kbd>+<kbd>V</kbd> to that app. The window becomes focusable only when you need
  the keyboard (hotkey, search box, or <kbd>Ctrl</kbd>/<kbd>Shift</kbd> multi-select), and a foreground-window hook
  remembers where to send focus back.
- **Capturing.** `AddClipboardFormatListener` notifies the app of every change. It reads files, text (with HTML and
  RTF), and images (PNG first, to keep transparency). Content flagged with `ExcludeClipboardContentFromMonitorProcessing`
  or `CanIncludeInClipboardHistory = 0` is skipped, and anything the app itself puts on the clipboard is ignored.
- **Previews.** File and video thumbnails come from the Windows shell (`IShellItemImageFactory`), and durations and
  resolutions from shell properties. Both are loaded on a background thread so the list stays smooth.
- **Storage.** History lives in `%APPDATA%\SmartClipboard\history.bin`, with images saved as PNGs next to it.

## Project structure

```
src/
  Program.cs        entry point, single instance, command line
  MainForm.cs       main window: capture, paste pipeline, keyboard mode, tray, hotkey, menus
  ClipList.cs       owner-drawn list: selection, keyboard navigation, drag and drop, smooth scrolling
  ClipItem.cs       history item model, smart content detection, history persistence
  ClipData.cs       reading the clipboard, building paste/drag payloads, text transforms
  ShellInfo.cs      shell thumbnails, media info, app names, background worker
  PreviewForm.cs    large hover preview
  Controls.cs       search box, filter chips, buttons, bottom action bar
  Dialogs.cs        settings and edit windows
  Theme.cs          palettes, Windows accent, fonts, drawing helpers, menu renderer
  Settings.cs       settings model and persistence
  Native.cs         Win32 interop
assets/             icon, manifest, screenshots
tools/make-icon.ps1 regenerates assets/app.ico
build.ps1           builds bin/SmartClipboard.exe
```

## Command line

| Argument | Effect |
|---|---|
| `--hidden` | Start in the tray without showing the window (used by "Start with Windows") |
| `--settings` | Open the settings window on start |
| `--data <folder>` | Use another folder for settings and history (portable mode) |

Running the exe again while it's already open brings the existing window to the front.

## Limitations

- Pasting into apps running as administrator only works if Smart Clipboard also runs as administrator (a Windows
  security rule).
- Some apps read the clipboard lazily. If a multi-item paste into such an app comes out out of order, select
  **List order** or paste the items one at a time.

## License

[MIT](LICENSE)
