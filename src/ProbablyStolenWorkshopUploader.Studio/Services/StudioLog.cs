using System;
using System.Collections.Generic;
using System.IO;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    internal enum LogLevel { Debug, Info, Warn, Error, Success }

    internal sealed class LogEntry
    {
        internal DateTime Time;
        internal LogLevel Level;
        internal string Message;
        internal string Display => Time.ToString("HH:mm:ss") + "  " + Message;
    }

    /// <summary>In-memory + file log. The UI subscribes to <see cref="Written"/>.</summary>
    internal static class StudioLog
    {
        private static readonly object Gate = new object();
        private static readonly List<LogEntry> Buffer = new List<LogEntry>();

        internal static event Action<LogEntry> Written;

        internal static IReadOnlyList<LogEntry> Entries
        {
            get { lock (Gate) return Buffer.ToArray(); }
        }

        internal static string FilePath => Path.Combine(StudioSettings.DataRoot, "studio.log");

        /// <summary>
        /// Set when the preferred log file could not be written and logging fell back to the
        /// program folder. Silence here used to hide real failures, so the UI can surface this.
        /// </summary>
        internal static string FallbackPath { get; private set; } = "";

        private static bool reportedFallback;

        internal static void Debug(string message) => Write(LogLevel.Debug, message);
        internal static void Info(string message) => Write(LogLevel.Info, message);
        internal static void Success(string message) => Write(LogLevel.Success, message);
        internal static void Warn(string message) => Write(LogLevel.Warn, message);
        internal static void Error(string message) => Write(LogLevel.Error, message);

        internal static void Write(LogLevel level, string message)
        {
            var entry = new LogEntry { Time = DateTime.Now, Level = level, Message = message ?? "" };
            lock (Gate)
            {
                Buffer.Add(entry);
                if (Buffer.Count > 800) Buffer.RemoveRange(0, Buffer.Count - 800);
                Append(FilePath, entry);
            }
            try { Written?.Invoke(entry); }
            catch { }
        }

        /// <summary>
        /// Appends one line. Uses <see cref="FileShare.ReadWrite"/> so a second copy of the tool (or a
        /// log viewer) can never turn a log write into a sharing violation, and falls back to
        /// <c>&lt;程序目录&gt;\logs</c> when %LOCALAPPDATA% itself is not writable.
        /// </summary>
        private static void Append(string path, LogEntry entry)
        {
            var line = "[" + entry.Time.ToString("O") + "] " + entry.Level.ToString().ToUpperInvariant() + " " +
                       entry.Message + Environment.NewLine;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write,
                    FileShare.ReadWrite | FileShare.Delete);
                var bytes = System.Text.Encoding.UTF8.GetBytes(line);
                stream.Write(bytes, 0, bytes.Length);
                return;
            }
            catch (Exception e)
            {
                if (string.IsNullOrEmpty(FallbackPath))
                {
                    FallbackPath = Path.Combine(AppContext.BaseDirectory, "logs", "studio.log");
                    if (!reportedFallback)
                    {
                        reportedFallback = true;
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(FallbackPath));
                            File.AppendAllText(FallbackPath,
                                "[" + entry.Time.ToString("O") + "] WARN 无法写入 " + path + "：" + e.Message +
                                "，日志改存这里。" + Environment.NewLine);
                        }
                        catch { }
                    }
                }
                try
                {
                    using var fallback = new FileStream(FallbackPath, FileMode.Append, FileAccess.Write,
                        FileShare.ReadWrite | FileShare.Delete);
                    var bytes = System.Text.Encoding.UTF8.GetBytes(line);
                    fallback.Write(bytes, 0, bytes.Length);
                }
                catch { /* logging must never break the app */ }
            }
        }

        internal static void Clear()
        {
            lock (Gate) Buffer.Clear();
        }

        internal static void Startup()
        {
            Info("启动 · " + Environment.UserName + " · " + Environment.OSVersion.VersionString);
        }
    }
}
