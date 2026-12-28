using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ProbablyStolenWorkshopUploader.Core;
using ProbablyStolenWorkshopUploader.Studio.BbCode;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    /// <summary>Shares the STS2 binding, but saves Studio drafts independently of the mod's source files.</summary>
    internal sealed class Sts2ProjectStore : IProjectStore
    {
        internal const string RecordFolder = ".sts2-workshop-uploader";
        private const string WorkshopFile = "workshop.workshop";
        private const string StateFile = "state.workshop";
        private const string PreviewFile = "preview.jpg";
        private const string DraftFile = "studio-draft.json";
        private readonly Func<LocalMod, string> writableFolder;

        internal Sts2ProjectStore(Func<LocalMod, string> writableFolder = null) =>
            this.writableFolder = writableFolder ?? Folder;

        private sealed class DesktopDraft
        {
            public UploadMetadata Metadata { get; set; }
            public Dictionary<string, TextSnapshot> Localized { get; set; }
        }

        private static readonly JsonSerializerOptions WriteOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            IncludeFields = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        internal static bool HasRecord(LocalMod mod) =>
            mod != null && Directory.Exists(Path.Combine(mod.Directory, RecordFolder));

        /// <summary>True when this folder belongs to an sts2-style project (record or json manifest).</summary>
        internal static bool LooksLike(LocalMod mod)
        {
            if (mod == null) return false;
            if (HasRecord(mod)) return true;
            return !File.Exists(Path.Combine(mod.Directory, "manifest.xml"));
        }

        private static string Folder(LocalMod mod) => Path.Combine(mod.Directory, RecordFolder);
        private static string PathOf(LocalMod mod, string name) => Path.Combine(Folder(mod), name);

        private string WritablePath(LocalMod mod, string name) => Path.Combine(writableFolder(mod), name);
        private string BindingPath(LocalMod mod)
        {
            var local = WritablePath(mod, StateFile);
            return File.Exists(local) ? local : PathOf(mod, StateFile);
        }

        // ------------------------------------------------------------------ binding

        public BindingState LoadBinding(LocalMod mod)
        {
            var state = new BindingState { ModId = mod.Id, AppId = UploadSession.AppId };
            var node = ReadNode(BindingPath(mod));
            if (node == null) return state;

            if (node["workshopItemId"] is JsonValue id && ulong.TryParse(id.ToString(), out var itemId))
                state.ItemId = itemId;
            state.CreationPending = node["studioCreationPending"]?.GetValue<bool>() == true;
            state.ContentHash = node["studioContentHash"]?.GetValue<string>() ?? "";
            if (node["studioPublishedDescriptions"] is JsonObject descriptions)
            {
                foreach (var pair in descriptions)
                    if (UploadMetadata.Languages.Contains(pair.Key) && pair.Value is JsonValue value &&
                        value.TryGetValue<string>(out var text)) state.PublishedDescriptions[pair.Key] = text;
            }
            state.LastUploadedUtc = node["lastUploadedUtc"]?.GetValue<string>() ?? "";
            state.UploadedFiles = ReadContentFiles(node);
            return state;
        }

        private static List<PackageFile> ReadContentFiles(JsonObject node)
        {
            if (node["contentFiles"] is not JsonObject files || files.Count == 0) return null;
            var list = new List<PackageFile>();
            foreach (var entry in files)
            {
                if (entry.Value is not JsonObject meta) continue;
                list.Add(new PackageFile
                {
                    Path = entry.Key.Replace('\\', '/'),
                    Size = meta["size"] is JsonValue size && size.TryGetValue<long>(out var bytes) ? bytes : -1,
                    Hash = meta["hash"]?.ToString() ?? ""
                });
            }
            return list.Count == files.Count ? list : null;
        }

        public void SaveBinding(LocalMod mod, BindingState state)
        {
            var node = ReadNode(BindingPath(mod)) ?? new JsonObject();
            var rebound = (ulong.TryParse(node["workshopItemId"]?.ToString(), out var oldId) ? oldId : 0) != state.ItemId;
            if (rebound || state.ContentReceiptUpdated)
            {
                var previousKey = node["uploadedContentKey"]?.ToString();
                var nextKey = state.ContentReceiptUpdated ? WorkshopReview.ContentKey(state.UploadedFiles) : null;
                node["uploadedContentKey"] = nextKey == null ? null : JsonValue.Create(nextKey);
                if (rebound || !string.Equals(previousKey, nextKey, StringComparison.OrdinalIgnoreCase))
                    node["lastReview"] = null;
                node["studioIgnoreReviewSidecar"] = true;
            }
            node["workshopItemId"] = state.ItemId == 0 ? null : JsonValue.Create(state.ItemId);
            node["studioCreationPending"] = state.CreationPending ? JsonValue.Create(true) : null;
            node["studioContentHash"] = state.ContentHash ?? "";
            node["studioPublishedDescriptions"] = JsonSerializer.SerializeToNode(state.PublishedDescriptions);
            node["lastUploadedUtc"] = string.IsNullOrWhiteSpace(state.LastUploadedUtc)
                ? null
                : JsonValue.Create(state.LastUploadedUtc);

            if (state.UploadedFiles != null && state.UploadedFiles.Count > 0)
            {
                var files = new JsonObject();
                foreach (var file in state.UploadedFiles.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
                {
                    var full = Path.Combine(mod.Directory, file.Path.Replace('/', Path.DirectorySeparatorChar));
                    files[file.Path] = new JsonObject
                    {
                        ["hash"] = file.Hash ?? "",
                        ["size"] = file.Size,
                        ["lastWriteUtc"] = File.Exists(full)
                            ? File.GetLastWriteTimeUtc(full).ToString("O", CultureInfo.InvariantCulture)
                            : ""
                    };
                }
                node["contentFiles"] = files;
            }
            else node["contentFiles"] = new JsonObject();
            WriteText(WritablePath(mod, StateFile), node.ToJsonString(WriteOptions), keepPrevious: true);
            state.ContentReceiptUpdated = false;
        }

        internal Sts2ReviewTarget LoadReviewTarget(LocalMod mod, ulong itemId)
        {
            var node = ReadNode(BindingPath(mod));
            if (itemId == 0 || !ulong.TryParse(node?["workshopItemId"]?.ToString(), out var savedId) || savedId != itemId)
                return null;

            var key = node["uploadedContentKey"]?.ToString().Trim();
            if (!WorkshopReview.IsContentKey(key) && node["studioIgnoreReviewSidecar"]?.GetValue<bool>() != true)
                key = TryLoadReviewSidecar(mod);
            if (!WorkshopReview.IsContentKey(key))
                key = WorkshopReview.ContentKey(ReadContentFiles(node));
            if (!WorkshopReview.IsContentKey(key)) return null;

            ReviewDisplay cached = null;
            if (node["lastReview"] is JsonObject last &&
                ulong.TryParse(last["itemId"]?.ToString(), out var cachedId) && cachedId == itemId &&
                string.Equals(last["contentKey"]?.ToString(), key, StringComparison.OrdinalIgnoreCase))
            {
                using var review = JsonDocument.Parse(last.ToJsonString());
                var rules = WorkshopReview.Rules(review.RootElement, "rules");
                cached = WorkshopReview.Sts2Status(last["reviewState"]?.ToString(), rules);
            }
            return new Sts2ReviewTarget(key.ToLowerInvariant(), cached);
        }

        private static string TryLoadReviewSidecar(LocalMod mod)
        {
            try
            {
                var path = PathOf(mod, "uploaded_content.txt");
                if (!File.Exists(path) || new FileInfo(path).Length > 256) return null;
                var key = File.ReadAllText(path).Trim();
                return WorkshopReview.IsContentKey(key) ? key : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                StudioLog.Warn("无法读取 STS2 审核版本文件：" + e.Message);
                return null;
            }
        }

        // ------------------------------------------------------------------ metadata

        public UploadMetadata LoadMetadata(LocalMod mod)
        {
            var path = WritablePath(mod, DraftFile);
            if (!File.Exists(path) && !string.Equals(path, PathOf(mod, DraftFile), StringComparison.OrdinalIgnoreCase))
                path = PathOf(mod, DraftFile);
            if (!File.Exists(path)) return LoadLegacyDraft(mod);
            var draft = JsonSerializer.Deserialize<DesktopDraft>(File.ReadAllText(path), WriteOptions);
            if (draft?.Metadata == null || !UploadMetadata.Languages.Contains(draft.Metadata.Language))
                throw new IOException("Studio 的 BBCode 草稿格式无效：" + path);
            if (draft.Localized != null)
                foreach (var pair in draft.Localized)
                    if (pair.Value != null && UploadMetadata.Languages.Contains(pair.Key))
                        draft.Metadata.SetLocalizedText(pair.Key, pair.Value.Title, pair.Value.Description);
            draft.Metadata.RememberLanguage();
            return draft.Metadata;
        }

        private static UploadMetadata LoadLegacyDraft(LocalMod mod)
        {
            var node = ReadNode(PathOf(mod, WorkshopFile));
            var metadata = new UploadMetadata
            {
                Title = mod.Name ?? mod.Id,
                Description = mod.Description ?? ""
            };
            var fallbackTitle = ReadText(PathOf(mod, "title.txt"));
            if (!string.IsNullOrWhiteSpace(fallbackTitle)) metadata.Title = fallbackTitle.Trim();

            // Seed one Studio draft from existing records. After the first save only the
            // Studio draft supplies BBCode, including intentionally empty values.
            var language2 = DetectLanguage(mod, node);
            var title = LocalizedText(mod, node, language2, "title");
            var description = LocalizedText(mod, node, language2, "description");
            if (string.IsNullOrWhiteSpace(title)) title = node?["title"]?.GetValue<string>() ?? metadata.Title;
            description ??= node?["description"]?.GetValue<string>() ??
                (File.Exists(PathOf(mod, "description.md"))
                    ? MarkdownConverter.ToBbCode(ReadText(PathOf(mod, "description.md")))
                    : metadata.Description);

            metadata.Language = language2;
            metadata.Title = title ?? "";
            metadata.Description = description ?? "";
            metadata.Tags = node?["tags"] is JsonArray tags
                ? string.Join(", ", tags.Select(t => t?.ToString() ?? "").Where(t => t.Length > 0))
                : "";
            metadata.ChangeNote = node?["changeNote"]?.GetValue<string>() ??
                MarkdownConverter.ToBbCode(ReadText(PathOf(mod, "change_note.md")));
            metadata.Visibility = ParseVisibility(node?["visibility"]?.GetValue<string>());
            metadata.Exclude = node?["exclude"] is JsonArray exclude
                ? string.Join(Environment.NewLine, exclude.Select(e => e?.ToString() ?? "").Where(e => e.Length > 0))
                : "";
            metadata.Preview = File.Exists(PathOf(mod, PreviewFile)) ? RecordFolder + "/" + PreviewFile : "";
            metadata.SetLocalizedText(language2, metadata.Title, metadata.Description);

            // Every language the other tool knows about, so the language chips are populated.
            foreach (var code in UploadMetadata.Languages)
            {
                if (code == language2) continue;
                var localizedTitle = LocalizedText(mod, node, code, "title");
                var localizedDescription = LocalizedText(mod, node, code, "description");
                if (localizedTitle == null && localizedDescription == null) continue;
                metadata.SetLocalizedText(code, localizedTitle, localizedDescription);
            }
            metadata.RememberLanguage();
            return metadata;
        }

        public void SaveMetadata(LocalMod mod, UploadMetadata metadata) => SaveMetadata(mod, metadata, 40);

        internal void SaveMetadata(LocalMod mod, UploadMetadata metadata, int historyLimit)
        {
            var before = LoadMetadata(mod);
            metadata = metadata.Copy();
            var draft = new DesktopDraft
            {
                Metadata = metadata,
                Localized = metadata.LocalizedTexts.ToDictionary(p => p.Key,
                    p => new TextSnapshot { Title = p.Value.Title, Description = p.Value.Description })
            };
            var content = JsonSerializer.Serialize(draft, WriteOptions);
            var path = WritablePath(mod, DraftFile);
            if (File.Exists(path) && File.ReadAllText(path) == content) return;
            foreach (var pair in before.LocalizedTexts)
            {
                var next = metadata.LocalizedTexts.GetValueOrDefault(pair.Key)?.Description ?? "";
                if (pair.Value.Description != next)
                    Snapshot(mod, false, pair.Key, false, pair.Value.Description, historyLimit, null,
                        BackupKind.Auto, null, pair.Value.Title);
            }
            if (before.ChangeNote != metadata.ChangeNote)
                Snapshot(mod, true, null, false, before.ChangeNote, historyLimit);
            WriteText(path, content, keepPrevious: true);
        }

        internal static string MarkdownPath(LocalMod mod, bool note, string language)
        {
            if (note) return PathOf(mod, "change_note.md");
            if (language == null) return PathOf(mod, "description.md");
            if (!UploadMetadata.Languages.Contains(language)) throw new InvalidOperationException("Invalid Steam language.");
            return Path.Combine(Folder(mod), "localized", language, "description.md");
        }

        internal static string ReadMarkdown(LocalMod mod, bool note, string language) => ReadText(MarkdownPath(mod, note, language));

        internal void SaveMarkdown(LocalMod mod, bool note, string language, string expected, string text, int historyLimit)
        {
            var path = MarkdownPath(mod, note, language);
            var ancestor = new DirectoryInfo(Path.GetDirectoryName(path));
            while (ancestor != null && !ancestor.Exists) ancestor = ancestor.Parent;
            if (ancestor != null) ProjectStore.CheckAncestors(ancestor.FullName);
            if (File.Exists(path)) ProjectStore.RejectLink(path);
            var exists = File.Exists(path);
            var before = ReadText(path);
            if (!string.Equals(before, expected, StringComparison.Ordinal))
                throw new IOException("Markdown 原稿已被另一个工具修改，请重新打开后再保存。");
            if (before == text) return;
            // Freeze the legacy seed before editing Markdown for the first time. Otherwise
            // reopening a project that has no Studio draft yet would reseed from the edit.
            if (!File.Exists(WritablePath(mod, DraftFile)))
                SaveMetadata(mod, LoadMetadata(mod), historyLimit);
            if (exists) Snapshot(mod, note, language, true, before, historyLimit, path);
            WriteText(path, text);
        }

        internal string HistoryFolder(LocalMod mod, bool note, string language, bool markdown) =>
            Path.Combine(writableFolder(mod), "history", markdown ? "markdown" : "bbcode",
                note ? "change_note" : "description-" + (language ?? "default"));

        private string HistoryRoot(LocalMod mod) => Path.Combine(writableFolder(mod), "history");

        internal List<string> TextHistory(LocalMod mod, bool note, string language, bool markdown)
        {
            var dir = HistoryFolder(mod, note, language, markdown);
            var files = Directory.Exists(dir)
                ? Directory.GetFiles(dir, markdown ? "*.md" : "*.bbcode").OrderByDescending(Path.GetFileName).ToList()
                : new List<string>();
            if (markdown)
            {
                var legacy = MarkdownPath(mod, note, language) + ".bak";
                if (File.Exists(legacy)) files.Add(legacy);
            }
            return files;
        }

        internal static string ReadBackupText(string path) => ReadText(path);

        internal List<BackupEntry> TextHistoryEntries(LocalMod mod, bool note, string language, bool markdown) =>
            EntriesForScope(mod, note, language, markdown);

        /// <summary>All text backups (BBCode and Markdown, every language and change-note scope).</summary>
        internal List<BackupEntry> AllBackupEntries(LocalMod mod, bool? markdown = null)
        {
            var result = new List<BackupEntry>();
            var slots = new List<(bool Note, string Language)> { (true, null), (false, null) };
            foreach (var code in UploadMetadata.Languages) slots.Add((false, code));
            foreach (var slot in slots)
            {
                foreach (var isMarkdown in new[] { false, true })
                {
                    if (markdown.HasValue && markdown.Value != isMarkdown) continue;
                    result.AddRange(EntriesForScope(mod, slot.Note, slot.Language, isMarkdown));
                }
            }
            return result.OrderByDescending(e => e.Time).ToList();
        }

        private List<BackupEntry> EntriesForScope(LocalMod mod, bool note, string language, bool markdown)
        {
            var result = new List<BackupEntry>();
            var root = HistoryRoot(mod);
            var dir = HistoryFolder(mod, note, language, markdown);
            var metas = BackupIndex.Load(root);
            var scope = ScopeName(note, language);
            if (Directory.Exists(dir))
            {
                foreach (var file in Directory.GetFiles(dir, markdown ? "*.md" : "*.bbcode"))
                {
                    var info = new FileInfo(file);
                    var key = BackupIndex.KeyFor(root, file);
                    metas.TryGetValue(key, out var meta);
                    var kind = string.IsNullOrWhiteSpace(meta?.Kind) ? BackupKind.Auto : meta.Kind;
                    var entry = new BackupEntry
                    {
                        Path = file, Key = key, Kind = kind,
                        Label = string.IsNullOrWhiteSpace(meta?.Label)
                            ? BackupKind.DefaultLabel(kind, info.LastWriteTime)
                            : meta.Label,
                        Time = info.LastWriteTime, Size = info.Length,
                        Format = markdown ? "Markdown" : "BBCode", Scope = scope,
                        Note = note, Markdown = markdown, Language = language ?? "", Title = meta?.Title ?? "",
                        IsCurrentScope = true
                    };
                    try { entry.Snippet = BackupPolicy.Snippet(File.ReadAllText(file)); } catch { }
                    result.Add(entry);
                }
            }
            if (markdown)
            {
                var legacy = MarkdownPath(mod, note, language) + ".bak";
                if (File.Exists(legacy))
                {
                    var info = new FileInfo(legacy);
                    var entry = new BackupEntry
                    {
                        Path = legacy, Key = BackupIndex.KeyFor(root, legacy), Kind = BackupKind.Auto,
                        Label = "旧版 Markdown 备份（.bak）", Time = info.LastWriteTime, Size = info.Length,
                        Format = "Markdown", Scope = scope, Note = note, Markdown = true,
                        Language = language ?? "", IsLegacy = true, IsCurrentScope = true
                    };
                    try { entry.Snippet = BackupPolicy.Snippet(File.ReadAllText(legacy)); } catch { }
                    result.Add(entry);
                }
            }
            return result.OrderByDescending(e => e.Time).ToList();
        }

        private static string ScopeName(bool note, string language) => note
            ? "更新说明"
            : "描述 · " + (language == null ? "默认" : UploadMetadata.LanguageName(language));

        internal BackupResult Snapshot(LocalMod mod, bool note, string language, bool markdown, string text, int limit,
            string copyFrom = null, string kind = BackupKind.Auto, string label = null, string title = null)
        {
            if (string.IsNullOrEmpty(text)) return new BackupResult { Message = "没有可备份的内容" };
            if (kind == BackupKind.Auto && limit <= 0) return new BackupResult { Message = "已关闭自动备份" };
            try
            {
                var root = HistoryRoot(mod);
                if (!BackupIndex.TryLoad(root, out _))
                    return new BackupResult
                    {
                        Failed = true,
                        Message = "备份索引无法读取，未创建备份。请先修复或移走 history\\backups.json。"
                    };
                var folder = HistoryFolder(mod, note, language, markdown);
                Directory.CreateDirectory(folder);
                var ext = markdown ? ".md" : ".bbcode";
                var files = Directory.GetFiles(folder, "*" + ext).OrderByDescending(Path.GetFileName).ToList();
                foreach (var file in files)
                {
                    // Any identical backup (manual or automatic) means there is nothing new to keep.
                    if (File.ReadAllText(file) != text) continue;
                    var key = BackupIndex.KeyFor(root, file);
                    if (kind == BackupKind.Manual)
                    {
                        if (!BackupIndex.TryLoad(root, out var metas))
                            return new BackupResult { Failed = true, Message = "备份索引无法读取，未创建手动备份。" };
                        metas.TryGetValue(key, out var existing);
                        var manualLabel = (label ?? "").Trim();
                        var promoted = existing == null || existing.Kind != BackupKind.Manual;
                        metas[key] = new BackupMeta
                        {
                            Kind = BackupKind.Manual,
                            Label = manualLabel.Length == 0
                                ? BackupKind.DefaultLabel(BackupKind.Manual, new FileInfo(file).LastWriteTime)
                                : manualLabel,
                            CreatedUtc = existing?.CreatedUtc ?? DateTime.UtcNow.ToString("O"),
                            Title = title ?? existing?.Title ?? ""
                        };
                        if (!BackupIndex.Set(root, key, metas[key]))
                            return new BackupResult { Failed = true, Message = "备份索引写入失败，未能标记为手动备份。" };
                        return new BackupResult
                        {
                            Duplicate = true, Promoted = promoted, Path = file,
                            Message = promoted
                                ? "内容与已有备份相同，已把它标记为手动备份，不再重复保存"
                                : "内容与已有手动备份相同，未重复备份"
                        };
                    }
                    return new BackupResult { Duplicate = true, Path = file, Message = "内容与已有备份相同，未重复备份" };
                }
                var now = DateTime.Now;
                var name = now.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture)
                    + "-" + Guid.NewGuid().ToString("N")[..8] + ext;
                var path = Path.Combine(folder, name);
                if (copyFrom != null) File.Copy(copyFrom, path);
                else WriteText(path, text);
                var trimmed = (label ?? "").Trim();
                var saved = BackupIndex.Set(root, BackupIndex.KeyFor(root, path), new BackupMeta
                {
                    Kind = kind,
                    Label = trimmed.Length == 0 ? BackupKind.DefaultLabel(kind, now) : trimmed,
                    CreatedUtc = DateTime.UtcNow.ToString("O"),
                    Title = title ?? ""
                });
                if (!saved)
                {
                    // A file without metadata would later be treated as automatic (and prunable).
                    try { File.Delete(path); } catch { }
                    return new BackupResult { Failed = true, Message = "备份索引写入失败，未创建备份。" };
                }
                PruneHistoryFolder(root, folder, ext, limit);
                return new BackupResult { Created = true, Path = path, Message = "已创建备份" };
            }
            catch (Exception e)
            {
                StudioLog.Warn("写入文案备份失败：" + e.Message);
                return new BackupResult { Failed = true, Message = "备份失败：" + e.Message };
            }
        }

        /// <summary>Runs the automatic cleanup over every text backup scope; manual backups survive.</summary>
        internal int CleanupAuto(LocalMod mod, int limit)
        {
            if (limit <= 0) return 0;
            var root = HistoryRoot(mod);
            if (!Directory.Exists(root)) return 0;
            if (!BackupIndex.TryLoad(root, out _))
            {
                StudioLog.Warn("备份索引无法读取，已跳过自动清理以保护手动备份。");
                return 0;
            }
            var deleted = 0;
            foreach (var folder in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
            {
                var ext = folder.Contains(Path.Combine("history", "markdown"), StringComparison.OrdinalIgnoreCase) ? ".md" : ".bbcode";
                try
                {
                    if (!BackupIndex.TryLoad(root, out var metas)) return deleted;
                    var files = Directory.GetFiles(folder, "*" + ext)
                        .Select(file =>
                        {
                            var key = BackupIndex.KeyFor(root, file);
                            var auto = !metas.TryGetValue(key, out var meta) ||
                                       string.IsNullOrWhiteSpace(meta.Kind) || meta.Kind != BackupKind.Manual;
                            return (Path: file, TimeUtc: File.GetLastWriteTimeUtc(file), Auto: auto);
                        }).ToList();
                    var removed = BackupPolicy.Prune(files, limit);
                    if (removed.Count > 0)
                    {
                        BackupIndex.RemoveMissing(root, removed.Select(file => BackupIndex.KeyFor(root, file)));
                        deleted += removed.Count;
                    }
                }
                catch (Exception e)
                {
                    StudioLog.Warn("清理旧文案备份失败：" + e.Message);
                }
            }
            return deleted;
        }

        internal bool DeleteBackup(LocalMod mod, string path)
        {
            try
            {
                var root = Path.GetFullPath(HistoryRoot(mod));
                var full = Path.GetFullPath(path);
                if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
                var name = Path.GetFileName(full);
                if (name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) return false;
                if (!name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) &&
                    !name.EndsWith(".bbcode", StringComparison.OrdinalIgnoreCase)) return false;
                if (File.Exists(full)) File.Delete(full);
                BackupIndex.Remove(root, BackupIndex.KeyFor(root, full));
                return true;
            }
            catch (Exception e)
            {
                StudioLog.Warn("删除文案备份失败：" + e.Message);
                return false;
            }
        }

        private static void PruneHistoryFolder(string root, string folder, string ext, int limit)
        {
            if (limit <= 0) return;
            try
            {
                if (!BackupIndex.TryLoad(root, out var metas))
                {
                    StudioLog.Warn("备份索引无法读取，已跳过自动清理以保护手动备份。");
                    return;
                }
                var files = Directory.GetFiles(folder, "*" + ext)
                    .Select(file =>
                    {
                        var key = BackupIndex.KeyFor(root, file);
                        var auto = !metas.TryGetValue(key, out var meta) ||
                                   string.IsNullOrWhiteSpace(meta.Kind) || meta.Kind != BackupKind.Manual;
                        return (Path: file, TimeUtc: File.GetLastWriteTimeUtc(file), Auto: auto);
                    }).ToList();
                var deleted = BackupPolicy.Prune(files, limit);
                if (deleted.Count > 0)
                    BackupIndex.RemoveMissing(root, deleted.Select(file => BackupIndex.KeyFor(root, file)));
            }
            catch (Exception e)
            {
                StudioLog.Warn("清理旧文案备份失败：" + e.Message);
            }
        }

        // ------------------------------------------------------------------ helpers

        private static Visibility ParseVisibility(string value) => (value ?? "").Trim().ToLowerInvariant() switch
        {
            "public" => Visibility.Public,
            "unlisted" => Visibility.Unlisted,
            "friends" or "friendsonly" => Visibility.FriendsOnly,
            _ => Visibility.Private
        };

        private static string DetectLanguage(LocalMod mod, JsonNode node)
        {
            if (node?["localized"] is JsonObject localized)
            {
                foreach (var code in UploadMetadata.Languages)
                    if (localized.ContainsKey(code)) return code;
            }
            if (Directory.Exists(Path.Combine(Folder(mod), "localized")))
            {
                foreach (var code in UploadMetadata.Languages)
                    if (Directory.Exists(Path.Combine(Folder(mod), "localized", code))) return code;
            }
            return "english";
        }

        private static string LocalizedText(LocalMod mod, JsonNode node, string language, string field)
        {
            if (node?["localized"]?[language]?[field] is JsonValue value && value.TryGetValue<string>(out var fromJson))
                return fromJson;
            var path = field == "title"
                ? Path.Combine(Folder(mod), "localized", language, "title.txt")
                : MarkdownPath(mod, false, language);
            if (!File.Exists(path)) return null;
            var text = ReadText(path);
            return field == "title" ? text.Trim() : MarkdownConverter.ToBbCode(text);
        }

        private static JsonObject ReadNode(string path) => File.Exists(path)
            ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new IOException("记录格式无效：" + path)
            : null;

        private static string ReadText(string path) => File.Exists(path) ? File.ReadAllText(path) : "";

        private static void WriteText(string path, string text, bool keepPrevious = false)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, text ?? "", new UTF8Encoding(false));
                if (keepPrevious && File.Exists(path)) File.Copy(path, path + ".bak", overwrite: true);
                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
