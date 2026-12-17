using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace ProbablyStolenWorkshopUploader.Desktop
{
    internal static class CrashReporter
    {
        internal static void Install()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) => Report(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Report(e.ExceptionObject as Exception);
        }

        internal static void Report(Exception exception)
        {
            var path = Path.Combine(AppSettings.DataRoot, "crash.log");
            try
            {
                Directory.CreateDirectory(AppSettings.DataRoot);
                File.AppendAllText(path,
                    "[" + DateTime.Now.ToString("O") + "]" + Environment.NewLine +
                    (exception?.ToString() ?? "unknown error") + Environment.NewLine + Environment.NewLine);
            }
            catch
            {
                // Never let the reporter throw.
            }

            try
            {
                MessageBox.Show(
                    "程序遇到错误，已写入日志：\n" + path + "\n\n" + exception?.Message,
                    "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch
            {
                // A message box is best effort only.
            }
        }
    }
}
