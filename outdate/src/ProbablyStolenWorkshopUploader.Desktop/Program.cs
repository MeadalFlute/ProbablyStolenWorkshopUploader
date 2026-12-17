using System;
using System.IO;
using System.Windows.Forms;

namespace ProbablyStolenWorkshopUploader.Desktop
{
    internal static class Program
    {
        internal static bool SuppressDialogs;

        [STAThread]
        private static void Main(string[] args)
        {
            try
            {
                Run(args);
            }
            catch (Exception e)
            {
                Environment.ExitCode = 1;
                AppLog.Write("启动失败：" + e);
                if (SuppressDialogs) return;
                try
                {
                    MessageBox.Show("程序启动失败：\n" + e + "\n\n日志：" + AppLog.PathName, "启动失败",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch
                {
                }
            }
        }

        private static void Run(string[] args)
        {
            if (args.Length > 0) SuppressDialogs = true;
            LocalRecords.Install();
            if (args.Length > 0 && args[0] == "--smoke")
            {
                Environment.ExitCode = SmokeTest.Run();
                return;
            }
            if (args.Length > 0 && args[0] == "--ui-smoke")
            {
                Environment.ExitCode = UiSmokeTest.Run();
                return;
            }
            if (args.Length > 0 && args[0] == "--ui-shot")
            {
                Environment.ExitCode = UiShotTest.Run();
                return;
            }
            if (args.Length > 0 && args[0] == "--steam-smoke")
            {
                Environment.ExitCode = SteamSmokeTest.Run();
                return;
            }
            if (args.Length > 0 && args[0] == "--save-smoke")
            {
                Environment.ExitCode = SaveSmokeTest.Run();
                return;
            }
            if (args.Length > 0 && args[0] == "--upload-smoke")
            {
                Environment.ExitCode = UploadSmokeTest.Run();
                return;
            }
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            CrashReporter.Install();
            try
            {
                Application.Run(new MainForm());
            }
            catch (Exception e)
            {
                CrashReporter.Report(e);
            }
        }
    }
}
