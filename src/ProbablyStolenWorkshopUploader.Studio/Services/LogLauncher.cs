using System;
using System.Diagnostics;
using System.IO;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    /// <summary>
    /// Opens the log file for the user. <c>Process.Start</c> with a shell execute fails outright when
    /// Windows has no default handler for <c>.log</c> — which reads as "the log is broken" even
    /// though the file is right there. Fall back to Notepad, then to opening the folder.
    /// </summary>
    internal static class LogLauncher
    {
        /// <summary>The log actually being written: the fallback path once the primary failed.</summary>
        internal static string CurrentFile =>
            string.IsNullOrEmpty(StudioLog.FallbackPath) ? StudioLog.FilePath : StudioLog.FallbackPath;

        /// <summary>Returns "" on success, otherwise why every attempt failed.</summary>
        internal static string Open()
        {
            var path = CurrentFile;
            string firstError = null;
            try
            {
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                if (!File.Exists(path)) File.WriteAllText(path, "");
            }
            catch (Exception e)
            {
                firstError = "创建日志失败：" + e.Message;
            }

            if (File.Exists(path))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                    return "";
                }
                catch (Exception e)
                {
                    firstError ??= "系统没有关联 .log 的打开方式：" + e.Message;
                }
                try
                {
                    Process.Start(new ProcessStartInfo("notepad.exe", "\"" + path + "\"") { UseShellExecute = true });
                    return "";
                }
                catch (Exception e)
                {
                    firstError ??= "记事本打不开：" + e.Message;
                }
            }

            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
                return "";
            }
            catch (Exception e)
            {
                return (firstError ?? "") + " 打开所在文件夹也失败：" + e.Message;
            }
        }
    }
}
