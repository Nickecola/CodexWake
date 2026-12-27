using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

internal static class Program
{
    const string Instance = @"Local\CodexWake.Win11.";
    internal static readonly string Data = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexWake");
    internal static readonly string Shortcut = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Codex 语音唤醒.lnk");
    internal static readonly string Startup = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), Path.GetFileName(Shortcut));
    static readonly object LogLock = new object();

    internal static void Log(string message)
    {
        lock (LogLock) {
            try {
                string path = Path.Combine(Data, "status.log");
                if (File.Exists(path) && new FileInfo(path).Length > 65536) File.Delete(path);
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + message + Environment.NewLine);
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);
        Directory.CreateDirectory(Data);
        string command = args.Length == 0 ? "" : args[0];
        bool first;
        using (var stop = new EventWaitHandle(false, EventResetMode.AutoReset, Instance + "Stop", out first))
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, Instance + "Show")) {
            if (command == "--stop") {
                if (!first) stop.Set();
                return 0;
            }
            if (!first) {
                if (command != "--startup") show.Set();
                return 0;
            }
            if (command == "--settings") show.Set();
            try {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                using (var tray = new WakeTray(stop, show, command != "--startup"))
                    Application.Run(tray);
                return 0;
            } catch (Exception e) {
                Log("Error: " + e);
                MessageBox.Show("语音唤醒未能运行。\n" + e.Message, "Codex 语音唤醒",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }
}
