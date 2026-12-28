using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ProbablyStolenWorkshopUploader.Core;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    internal sealed class TextSnapshot
    {
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public TextSnapshot Copy() => new TextSnapshot { Title = Title ?? "", Description = Description ?? "" };
    }

    /// <summary>Everything that was actually submitted in the last successful publish.</summary>
    internal sealed class UploadSnapshot
    {
        public string Utc { get; set; } = "";
        public ulong ItemId { get; set; }
        public Dictionary<string, TextSnapshot> Languages { get; set; } =
            new Dictionary<string, TextSnapshot>(StringComparer.Ordinal);
        public string Tags { get; set; } = "";
        public string Visibility { get; set; } = "";
        public string CoverHash { get; set; } = "";
        public string ChangeNote { get; set; } = "";
        public string ContentHash { get; set; } = "";

        internal TextSnapshot Language(string code)
        {
            if (Languages == null) Languages = new Dictionary<string, TextSnapshot>(StringComparer.Ordinal);
            if (!Languages.TryGetValue(code, out var value)) Languages[code] = value = new TextSnapshot();
            return value;
        }
    }

    /// <summary>What the Workshop looked like the last time we read it. Used to detect remote edits.</summary>
    internal sealed class RemoteSnapshot
    {
        public string FetchedUtc { get; set; } = "";
        public ulong ItemId { get; set; }
        public int Visibility { get; set; } = -1;
        /// <summary>Comma separated tags as Steam reported them.</summary>
        public string Tags { get; set; } = "";
        public string PreviewUrl { get; set; } = "";
        /// <summary>True when Tags/Visibility/PreviewUrl were captured by this version of the app.</summary>
        public bool Meta { get; set; }
        public Dictionary<string, TextSnapshot> Languages { get; set; } =
            new Dictionary<string, TextSnapshot>(StringComparer.Ordinal);

        internal TextSnapshot Language(string code)
        {
            if (Languages == null) Languages = new Dictionary<string, TextSnapshot>(StringComparer.Ordinal);
            if (!Languages.TryGetValue(code, out var value)) Languages[code] = value = new TextSnapshot();
            return value;
        }
    }

    internal sealed class StudioState
    {
        public int Version { get; set; } = 1;
        public UploadSnapshot LastUploaded { get; set; }
        public RemoteSnapshot Remote { get; set; }
        public string ActiveLanguage { get; set; } = "";
        public string ActivePage { get; set; } = "";
        /// <summary>Files the author explicitly removed from the package (relative paths).</summary>
        public List<string> ManualExcludes { get; set; } = new List<string>();
        /// <summary>Set once the user explicitly reviewed an unknown baseline.</summary>
        public bool BaselineAcknowledged { get; set; }
    }

    internal static class StudioStore
    {
        private const string FileName = "studio.json";

        private static string PathFor(LocalMod mod) =>
            Path.Combine(RecordRedirect.RecordDirectory(mod), FileName);

        internal static StudioState Load(LocalMod mod)
        {
            var path = PathFor(mod);
            try
            {
                if (!File.Exists(path)) return new StudioState();
                var state = JsonSerializer.Deserialize<StudioState>(File.ReadAllText(path));
                return state ?? new StudioState();
            }
            catch (Exception e)
            {
                StudioLog.Warn("读取 studio.json 失败（" + Path.GetFileName(mod.Directory) + "）：" + e.Message);
                return new StudioState();
            }
        }

        internal static void Save(LocalMod mod, StudioState state)
        {
            var path = PathFor(mod);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(state, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                }));
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak", true);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        // ---------------------------------------------------------------- history
        internal static string HistoryDirectory(LocalMod mod) =>
            Path.Combine(RecordRedirect.RecordDirectory(mod), "history");

        /// <summary>
        /// Stores a copy of upload.xml unless identical content already exists among the backups.
        /// Automatic saves are tagged as such; manual backups keep the user-given name.
        /// </summary>
        internal static BackupResult SnapshotDraft(LocalMod mod, string xml, int limit,
            string kind = BackupKind.Auto, string label = null)
        {
            if (string.IsNullOrEmpty(xml)) return new BackupResult { Message = "没有可备份的内容" };
            if (kind == BackupKind.Auto && limit <= 0) return new BackupResult { Message = "已关闭自动备份" };
            try
            {
                var directory = HistoryDirectory(mod);
                Directory.CreateDirectory(directory);
                if (!BackupIndex.TryLoad(directory, out _))
                    return new BackupResult
                    {
                        Failed = true,
                        Message = "备份索引无法读取，未创建备份。请先修复或移走 history\\backups.json。"
                    };
                var hash = Hash(xml);
                var existing = Directory.GetFiles(directory, "upload-*.xml")
                    .OrderByDescending(File.GetLastWriteTimeUtc).ToList();
                foreach (var file in existing)
                {
                    if (Hash(File.ReadAllText(file)) != hash) continue;
                    // Same content is already kept: never pile up identical snapshots. A manual
                    // request promotes the existing auto backup instead, so it survives cleanup
                    // and carries the user's chosen name.
                    if (kind == BackupKind.Manual)
                    {
                        var existingName = Path.GetFileName(file);
                        if (!BackupIndex.TryLoad(directory, out var metas))
                            return new BackupResult { Failed = true, Message = "备份索引无法读取，未创建手动备份。" };
                        metas.TryGetValue(existingName, out var current);
                        var promoted = current == null || current.Kind != BackupKind.Manual;
                        var manualLabel = (label ?? "").Trim();
                        var meta = new BackupMeta
                        {
                            Kind = BackupKind.Manual,
                            Label = manualLabel.Length == 0
                                ? BackupKind.DefaultLabel(BackupKind.Manual, new FileInfo(file).LastWriteTime)
                                : manualLabel,
                            CreatedUtc = current?.CreatedUtc ?? DateTime.UtcNow.ToString("O")
                        };
                        if (!BackupIndex.Set(directory, existingName, meta))
                            return new BackupResult { Failed = true, Message = "备份索引写入失败，未能标记为手动备份。" };
                        return new BackupResult
                        {
                            Duplicate = true, Promoted = promoted, Path = file,
                            Message = promoted
                                ? "内容与已有备份相同，已把它标记为手动备份，不再重复保存"
                                : "内容与已有手动备份相同，未重复备份"
                        };
                    }
                    return new BackupResult
                    {
                        Duplicate = true, Path = file,
                        Message = "内容与已有备份相同，未重复备份"
                    };
                }
                var now = DateTime.Now;
                var name = "upload-" + now.ToString("yyyyMMdd-HHmmss-fff") + ".xml";
                var path = Path.Combine(directory, name);
                File.WriteAllText(path, xml, new UTF8Encoding(false));
                var trimmed = (label ?? "").Trim();
                var saved = BackupIndex.Set(directory, name, new BackupMeta
                {
                    Kind = kind,
                    Label = trimmed.Length == 0 ? BackupKind.DefaultLabel(kind, now) : trimmed,
                    CreatedUtc = DateTime.UtcNow.ToString("O")
                });
                if (!saved)
                {
                    // A file without metadata would later be treated as automatic (and prunable).
                    try { File.Delete(path); } catch { }
                    return new BackupResult { Failed = true, Message = "备份索引写入失败，未创建备份。" };
                }
                Prune(directory, limit);
                return new BackupResult { Created = true, Path = path, Message = "已创建备份" };
            }
            catch (Exception e)
            {
                StudioLog.Warn("写入历史快照失败：" + e.Message);
                return new BackupResult { Failed = true, Message = "备份失败：" + e.Message };
            }
        }

        internal static List<string> HistoryFiles(LocalMod mod)
        {
            try
            {
                var directory = HistoryDirectory(mod);
                if (!Directory.Exists(directory)) return new List<string>();
                return Directory.GetFiles(directory, "upload-*.xml")
                    .OrderByDescending(File.GetLastWriteTimeUtc).ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        internal static List<BackupEntry> HistoryEntries(LocalMod mod)
        {
            var list = new List<BackupEntry>();
            try
            {
                var directory = HistoryDirectory(mod);
                if (!Directory.Exists(directory)) return list;
                var metas = BackupIndex.Load(directory);
                foreach (var file in Directory.GetFiles(directory, "upload-*.xml"))
                {
                    var info = new FileInfo(file);
                    metas.TryGetValue(info.Name, out var meta);
                    var kind = string.IsNullOrWhiteSpace(meta?.Kind) ? BackupKind.Auto : meta.Kind;
                    var label = string.IsNullOrWhiteSpace(meta?.Label)
                        ? BackupKind.DefaultLabel(kind, info.LastWriteTime)
                        : meta.Label;
                    var entry = new BackupEntry
                    {
                        Path = file, Key = info.Name, Kind = kind, Label = label,
                        Time = info.LastWriteTime, Size = info.Length, Format = "XML",
                        Scope = "草稿", Title = meta?.Title ?? "", IsCurrentScope = true
                    };
                    try { entry.Snippet = BackupPolicy.Snippet(File.ReadAllText(file)); } catch { }
                    list.Add(entry);
                }
            }
            catch (Exception e)
            {
                StudioLog.Warn("读取历史快照失败：" + e.Message);
            }
            return list.OrderByDescending(e => e.Time).ToList();
        }

        internal static string ReadBackupText(string path)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : ""; }
            catch { return ""; }
        }

        internal static bool DeleteBackup(LocalMod mod, string path)
        {
            try
            {
                var directory = Path.GetFullPath(HistoryDirectory(mod));
                var full = Path.GetFullPath(path);
                if (!string.Equals(Path.GetDirectoryName(full), directory, StringComparison.OrdinalIgnoreCase)) return false;
                if (!Path.GetFileName(full).StartsWith("upload-", StringComparison.OrdinalIgnoreCase) ||
                    !full.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) return false;
                if (File.Exists(full)) File.Delete(full);
                BackupIndex.Remove(directory, Path.GetFileName(full));
                return true;
            }
            catch (Exception e)
            {
                StudioLog.Warn("删除备份失败：" + e.Message);
                return false;
            }
        }

        /// <summary>Runs the automatic cleanup; returns the number of auto backups deleted.</summary>
        internal static int CleanupAuto(LocalMod mod, int limit)
        {
            if (limit <= 0) return 0;
            var directory = HistoryDirectory(mod);
            if (!Directory.Exists(directory)) return 0;
            var before = HistoryFiles(mod).Count;
            Prune(directory, limit);
            return Math.Max(0, before - HistoryFiles(mod).Count);
        }

        private static void Prune(string directory, int limit)
        {
            if (limit <= 0) return;
            try
            {
                if (!BackupIndex.TryLoad(directory, out var metas))
                {
                    StudioLog.Warn("备份索引无法读取，已跳过自动清理以保护手动备份。");
                    return;
                }
                var files = Directory.GetFiles(directory, "upload-*.xml")
                    .Select(file => (Path: file, TimeUtc: File.GetLastWriteTimeUtc(file),
                        Auto: !metas.TryGetValue(Path.GetFileName(file), out var meta) ||
                              string.IsNullOrWhiteSpace(meta.Kind) || meta.Kind != BackupKind.Manual))
                    .ToList();
                var deleted = BackupPolicy.Prune(files, limit);
                if (deleted.Count == 0) return;
                BackupIndex.RemoveMissing(directory, deleted.Select(Path.GetFileName));
            }
            catch (Exception e)
            {
                StudioLog.Warn("清理历史快照失败：" + e.Message);
            }
        }

        private static string Hash(string text)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "");
        }
    }
}
