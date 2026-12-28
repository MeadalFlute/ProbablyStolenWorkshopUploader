using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ProbablyStolenWorkshopUploader.Core;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    /// <summary>What created a backup. Manual backups are named by the user and never pruned.</summary>
    internal static class BackupKind
    {
        internal const string Auto = "auto";
        internal const string Manual = "manual";
        internal const string Sync = "sync";

        internal static string Name(string kind) => kind switch
        {
            Manual => "手动备份",
            Sync => "同步远端前",
            _ => "自动备份"
        };

        internal static string DefaultLabel(string kind, DateTime localTime) => kind switch
        {
            Manual => "手动备份 " + localTime.ToString("yyyy-MM-dd HH:mm:ss"),
            Sync => "同步远端前 " + localTime.ToString("yyyy-MM-dd HH:mm:ss"),
            _ => "自动保存"
        };
    }

    internal sealed class BackupMeta
    {
        public string Kind { get; set; } = BackupKind.Auto;
        public string Label { get; set; } = "";
        public string CreatedUtc { get; set; } = "";
        /// <summary>Optional title captured with a text backup, so a sync backup can restore it too.</summary>
        public string Title { get; set; } = "";
    }

    internal sealed class BackupResult
    {
        internal bool Created;
        internal bool Duplicate;
        /// <summary>A backup meant to be written could not be written (or its index was unreadable).</summary>
        internal bool Failed;
        /// <summary>An existing auto backup was promoted to a named manual backup instead of duplicating it.</summary>
        internal bool Promoted;
        internal string Path = "";
        internal string Message = "";
    }

    /// <summary>One row in the backup manager, independent of whether it is XML, BBCode or Markdown.</summary>
    internal sealed class BackupEntry
    {
        internal string Path = "";
        internal string Key = "";
        internal string Kind = BackupKind.Auto;
        internal string Label = "";
        internal DateTime Time;
        internal long Size;
        internal string Format = "";
        internal string Scope = "";
        internal bool Note;
        internal bool Markdown;
        internal string Language = "";
        internal string Title = "";
        internal bool IsLegacy;
        internal bool IsCurrentScope;
        internal string Snippet = "";

        internal string KindName => BackupKind.Name(Kind);
        internal string TimeText => Time.ToString("yyyy-MM-dd HH:mm:ss");
        internal string SizeText => Size >= 1048576
            ? (Size / 1048576d).ToString("0.00") + " MB"
            : Size >= 1024 ? (Size / 1024d).ToString("0.0") + " KB" : Size + " B";
        internal string MetaLine => TimeText + "  ·  " + SizeText + "  ·  " + Format +
                                    (string.IsNullOrWhiteSpace(Scope) ? "" : "  ·  " + Scope);
    }

    /// <summary>
    /// Sidecar metadata for backup files, stored as history/backups.json next to the backups so a
    /// backup keeps its auto/manual marker and user-given name across restarts.
    /// </summary>
    internal static class BackupIndex
    {
        private static readonly object Gate = new object();
        private const string FileName = "backups.json";

        private sealed class FileModel
        {
            public Dictionary<string, BackupMeta> Entries { get; set; } =
                new Dictionary<string, BackupMeta>(StringComparer.OrdinalIgnoreCase);
        }

        internal static string KeyFor(string historyRoot, string file)
        {
            try
            {
                var relative = System.IO.Path.GetRelativePath(historyRoot, file).Replace('\\', '/');
                return relative.StartsWith("../", StringComparison.Ordinal) ? System.IO.Path.GetFileName(file) : relative;
            }
            catch
            {
                return System.IO.Path.GetFileName(file);
            }
        }

        internal static Dictionary<string, BackupMeta> Load(string historyRoot)
        {
            lock (Gate)
            {
                return LoadUnlocked(historyRoot);
            }
        }

        /// <summary>
        /// Reads the index and reports whether an existing file was readable. Callers that would
        /// delete backups or rewrite the index must leave everything untouched when this returns
        /// false: with no metadata every manual backup would look like an automatic one.
        /// </summary>
        internal static bool TryLoad(string historyRoot, out Dictionary<string, BackupMeta> entries)
        {
            lock (Gate)
            {
                return TryLoadUnlocked(historyRoot, out entries);
            }
        }

        private static Dictionary<string, BackupMeta> LoadUnlocked(string historyRoot)
        {
            var readable = TryLoadUnlocked(historyRoot, out var entries);
            return readable ? entries : new Dictionary<string, BackupMeta>(StringComparer.OrdinalIgnoreCase);
        }

        private static bool TryLoadUnlocked(string historyRoot, out Dictionary<string, BackupMeta> entries)
        {
            entries = new Dictionary<string, BackupMeta>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var path = System.IO.Path.Combine(historyRoot, FileName);
                if (!File.Exists(path)) return true;
                var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(path));
                if (model?.Entries != null)
                    foreach (var pair in model.Entries)
                        if (pair.Value != null) entries[pair.Key] = pair.Value;
                return true;
            }
            catch (Exception e)
            {
                StudioLog.Warn("读取备份索引失败（本次不清理、不改写备份索引以保护手动备份）：" + e.Message);
                entries = new Dictionary<string, BackupMeta>(StringComparer.OrdinalIgnoreCase);
                return false;
            }
        }

        private static bool SaveUnlocked(string historyRoot, Dictionary<string, BackupMeta> entries)
        {
            try
            {
                Directory.CreateDirectory(historyRoot);
                var path = System.IO.Path.Combine(historyRoot, FileName);
                var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, JsonSerializer.Serialize(new FileModel { Entries = entries },
                        new JsonSerializerOptions
                        {
                            WriteIndented = true,
                            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                        }), new UTF8Encoding(false));
                    File.Move(temp, path, overwrite: true);
                    return true;
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
            }
            catch (Exception e)
            {
                StudioLog.Warn("保存备份索引失败：" + e.Message);
                return false;
            }
        }

        /// <summary>Returns false when the index could not be read or written; nothing was changed then.</summary>
        internal static bool Set(string historyRoot, string key, BackupMeta meta)
        {
            lock (Gate)
            {
                if (!TryLoadUnlocked(historyRoot, out var entries)) return false;
                entries[key] = meta;
                return SaveUnlocked(historyRoot, entries);
            }
        }

        internal static bool Remove(string historyRoot, string key)
        {
            lock (Gate)
            {
                if (!TryLoadUnlocked(historyRoot, out var entries)) return false;
                if (!entries.Remove(key)) return true;
                return SaveUnlocked(historyRoot, entries);
            }
        }

        internal static void RemoveMissing(string historyRoot, IEnumerable<string> keysToRemove)
        {
            lock (Gate)
            {
                if (!TryLoadUnlocked(historyRoot, out var entries)) return;
                var changed = false;
                foreach (var key in keysToRemove)
                    if (entries.Remove(key)) changed = true;
                if (changed) SaveUnlocked(historyRoot, entries);
            }
        }
    }

    /// <summary>
    /// Automatic backup cleanup. Manual backups are never passed here.
    /// Keeps everything from the last 24 hours, then thins out: one per day for a week, one per
    /// week for a month, one per month after that. Finally the newest <c>limit</c> auto backups win.
    /// </summary>
    internal static class BackupPolicy
    {
        internal static HashSet<string> KeepAuto(IEnumerable<(string Path, DateTime TimeUtc)> autoBackups, int limit,
            DateTime utcNow)
        {
            var ordered = autoBackups.OrderByDescending(x => x.TimeUtc).ToList();
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (limit <= 0 || ordered.Count == 0) return keep;

            var days = new HashSet<string>(StringComparer.Ordinal);
            var weeks = new HashSet<string>(StringComparer.Ordinal);
            var months = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in ordered)
            {
                var age = utcNow - entry.TimeUtc;
                bool selected;
                if (age < TimeSpan.FromHours(24))
                    selected = true;
                else if (age < TimeSpan.FromDays(7))
                    selected = days.Add(entry.TimeUtc.ToString("yyyy-MM-dd"));
                else if (age < TimeSpan.FromDays(30))
                {
                    var day = entry.TimeUtc.Date;
                    var monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
                    selected = weeks.Add(monday.ToString("yyyy-MM-dd"));
                }
                else
                    selected = months.Add(entry.TimeUtc.ToString("yyyy-MM"));
                if (selected) keep.Add(entry.Path);
            }

            if (keep.Count > limit)
            {
                var newest = new HashSet<string>(
                    ordered.Take(limit).Select(x => x.Path), StringComparer.OrdinalIgnoreCase);
                keep.IntersectWith(newest);
            }
            return keep;
        }

        /// <summary>Deletes auto backups that fall outside the keep set; returns the deleted paths.</summary>
        internal static List<string> Prune(IEnumerable<(string Path, DateTime TimeUtc, bool Auto)> files, int limit)
        {
            var deleted = new List<string>();
            if (limit <= 0) return deleted;
            var all = files.ToList();
            var autos = all.Where(f => f.Auto).Select(f => (f.Path, f.TimeUtc)).ToList();
            if (autos.Count == 0) return deleted;
            var keep = KeepAuto(autos, limit, DateTime.UtcNow);
            foreach (var file in all.Where(f => f.Auto && !keep.Contains(f.Path)))
            {
                try
                {
                    File.Delete(file.Path);
                    deleted.Add(file.Path);
                }
                catch (Exception e)
                {
                    StudioLog.Warn("清理旧备份失败（" + System.IO.Path.GetFileName(file.Path) + "）：" + e.Message);
                }
            }
            return deleted;
        }

        internal static string Snippet(string text, int max = 120)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            var line = text.Replace("\r\n", "\n").Replace('\r', '\n')
                .Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
            return line.Length > max ? line.Substring(0, max) + "…" : line;
        }
    }
}
