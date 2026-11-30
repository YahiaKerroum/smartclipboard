using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace SmartClipboard
{
    internal static class Program
    {
        /// <summary>Where settings, history and images are stored (%APPDATA%\SmartClipboard by default).</summary>
        public static string DataDir;

        /// <summary>Broadcast by a second launch to make the running instance show itself.</summary>
        public static readonly int ShowMessage = Native.RegisterWindowMessage("SmartClipboard.ShowWindow");

        [STAThread]
        static void Main(string[] args)
        {
            bool startHidden = false, openSettings = false;
            DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SmartClipboard");
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--hidden") startHidden = true;
                else if (args[i] == "--settings") openSettings = true;
                else if (args[i] == "--data" && i + 1 < args.Length) DataDir = Path.GetFullPath(args[++i]);
            }
            Directory.CreateDirectory(DataDir);

            bool created;
            string mutexName = "Local\\SmartClipboard_" + DataDir.ToLowerInvariant().GetHashCode().ToString("X8");
            using (var mutex = new Mutex(true, mutexName, out created))
            {
                if (!created)
                {
                    Native.PostMessage((IntPtr)0xFFFF, ShowMessage, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                Native.SetProcessDPIAware();
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => Log(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log(e.ExceptionObject as Exception);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm(startHidden, openSettings));
            }
        }

        /// <summary>Appends unexpected errors to error.log in the data folder instead of crashing.</summary>
        static void Log(Exception ex)
        {
            if (ex == null) return;
            try { File.AppendAllText(Path.Combine(DataDir, "error.log"), DateTime.Now.ToString("s") + "  " + ex + Environment.NewLine + Environment.NewLine); }
            catch { }
        }
    }
}
