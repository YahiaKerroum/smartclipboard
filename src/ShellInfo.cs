using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace SmartClipboard
{
    /// <summary>Windows shell helpers: real thumbnails (video frames, photos, documents), media info, app names.</summary>
    internal static class ShellInfo
    {
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(NativeSize size, int flags, out IntPtr phbm);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct NativeSize { public int cx, cy; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

        static readonly Guid ImageFactoryGuid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");

        /// <summary>Shell thumbnail for any file (video frame, photo, PDF page) or its icon as fallback.</summary>
        public static Bitmap GetThumbnail(string path, int size)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return null;
            IShellItemImageFactory factory = null;
            try
            {
                SHCreateItemFromParsingName(path, IntPtr.Zero, ImageFactoryGuid, out factory);
                IntPtr hbmp;
                var sz = new NativeSize { cx = size, cy = size };
                if (factory.GetImage(sz, 0x1 /* SIIGBF_BIGGERSIZEOK */, out hbmp) != 0 || hbmp == IntPtr.Zero) return null;
                try { return FromHBitmap(hbmp); }
                finally { DeleteObject(hbmp); }
            }
            catch { return null; }
            finally { if (factory != null) Marshal.ReleaseComObject(factory); }
        }

        /// <summary>Converts an HBITMAP to a Bitmap, keeping per-pixel alpha when present.</summary>
        static Bitmap FromHBitmap(IntPtr hbmp)
        {
            Bitmap bmp = Image.FromHbitmap(hbmp);
            if (Image.GetPixelFormatSize(bmp.PixelFormat) < 32) return bmp;
            var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            // Copy row by row: the stride is negative for bottom-up DIBs.
            int row = bmp.Width * 4;
            byte[] buf = new byte[row * bmp.Height];
            BitmapData bd = bmp.LockBits(rect, ImageLockMode.ReadOnly, bmp.PixelFormat);
            for (int y = 0; y < bmp.Height; y++)
                Marshal.Copy(new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), buf, y * row, row);
            bmp.UnlockBits(bd);

            bool hasAlpha = false;
            for (int i = 3; i < buf.Length; i += 4) if (buf[i] != 0) { hasAlpha = true; break; }
            if (!hasAlpha) return bmp;

            var res = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format32bppArgb);
            BitmapData rd = res.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            for (int y = 0; y < bmp.Height; y++)
                Marshal.Copy(buf, y * row, new IntPtr(rd.Scan0.ToInt64() + (long)y * rd.Stride), row);
            res.UnlockBits(rd);
            bmp.Dispose();
            return res;
        }

        [ThreadStatic] static object shellApp;

        /// <summary>"12.4 MB · 1:23 · 1920×1080" style summary for copied files.</summary>
        public static string Describe(string[] files)
        {
            try
            {
                if (files.Length == 1)
                {
                    string f = files[0];
                    if (Directory.Exists(f)) return "Folder";
                    if (!File.Exists(f)) return "Missing";
                    var parts = new List<string> { FormatSize(new FileInfo(f).Length) };
                    string media = MediaInfo(f);
                    if (!string.IsNullOrEmpty(media)) parts.Add(media);
                    return string.Join(" · ", parts.ToArray());
                }
                long total = 0; int missing = 0;
                foreach (string f in files)
                {
                    if (File.Exists(f)) total += new FileInfo(f).Length;
                    else if (!Directory.Exists(f)) missing++;
                }
                string s = FormatSize(total);
                if (missing > 0) s += " · " + missing + " missing";
                return s;
            }
            catch { return null; }
        }

        static string MediaInfo(string path)
        {
            FileGroup g = ClipItem.GroupOf(path);
            if (g != FileGroup.Video && g != FileGroup.Audio && g != FileGroup.Image) return null;
            try
            {
                if (shellApp == null) shellApp = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                object folder = Call(shellApp, "NameSpace", Path.GetDirectoryName(path));
                if (folder == null) return null;
                object item = Call(folder, "ParseName", Path.GetFileName(path));
                if (item == null) return null;
                var parts = new List<string>();
                if (g != FileGroup.Image)
                {
                    object dur = Call(item, "ExtendedProperty", "System.Media.Duration");
                    if (dur != null) parts.Add(FormatDuration(TimeSpan.FromTicks((long)Convert.ToUInt64(dur))));
                }
                object w = Call(item, "ExtendedProperty", g == FileGroup.Video ? "System.Video.FrameWidth" : "System.Image.HorizontalSize");
                object h = Call(item, "ExtendedProperty", g == FileGroup.Video ? "System.Video.FrameHeight" : "System.Image.VerticalSize");
                if (w != null && h != null) parts.Add(Convert.ToInt64(w) + "×" + Convert.ToInt64(h));
                return string.Join(" · ", parts.ToArray());
            }
            catch { return null; }
        }

        static object Call(object o, string method, params object[] args)
        {
            return o.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, o, args);
        }

        public static string FormatSize(long bytes)
        {
            string[] u = { "B", "KB", "MB", "GB", "TB" };
            double v = bytes; int i = 0;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            return (i == 0 ? v.ToString("0") : v.ToString(v < 10 ? "0.0" : "0")) + " " + u[i];
        }

        public static string FormatDuration(TimeSpan t)
        {
            return t.TotalHours >= 1 ? string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds)
                                     : string.Format("{0}:{1:00}", t.Minutes, t.Seconds);
        }

        public static string TimeAgo(DateTime t)
        {
            TimeSpan d = DateTime.Now - t;
            if (d.TotalSeconds < 45) return "now";
            if (d.TotalMinutes < 60) return (int)d.TotalMinutes + "m ago";
            if (d.TotalHours < 24 && t.Date == DateTime.Today) return (int)d.TotalHours + "h ago";
            if (t.Date == DateTime.Today.AddDays(-1)) return "Yesterday";
            if (d.TotalDays < 7) return t.ToString("dddd", CultureInfo.CurrentCulture);
            return t.ToString(t.Year == DateTime.Now.Year ? "MMM d" : "MMM d, yyyy", CultureInfo.CurrentCulture);
        }

        static readonly Dictionary<string, string> appNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Friendly app name ("Google Chrome") for an executable path.</summary>
        public static string AppName(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return "";
            string name;
            if (appNames.TryGetValue(exePath, out name)) return name;
            name = Path.GetFileNameWithoutExtension(exePath);
            try
            {
                string desc = FileVersionInfo.GetVersionInfo(exePath).FileDescription;
                if (!string.IsNullOrWhiteSpace(desc) && desc.Length <= 40) name = desc.Trim();
            }
            catch { }
            appNames[exePath] = name;
            return name;
        }
    }

    /// <summary>A single background STA thread for slow shell/image work.</summary>
    internal class Worker
    {
        readonly Queue<Action> queue = new Queue<Action>();
        readonly AutoResetEvent signal = new AutoResetEvent(false);

        public Worker()
        {
            var t = new Thread(Run) { IsBackground = true, Name = "SmartClipboard worker" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        public void Enqueue(Action a)
        {
            lock (queue) queue.Enqueue(a);
            signal.Set();
        }

        void Run()
        {
            while (true)
            {
                signal.WaitOne();
                while (true)
                {
                    Action a;
                    lock (queue)
                    {
                        if (queue.Count == 0) break;
                        a = queue.Dequeue();
                    }
                    try { a(); } catch { }
                }
            }
        }
    }
}
