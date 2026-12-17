using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FsDirectory = System.IO.Directory;

namespace ProbablyStolenWorkshopUploader.Core
{
    internal static class PackageBuilder
    {
        private static readonly HashSet<string> IgnoredDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ProjectStore.RecordFolder, ".sts2-workshop-uploader", ".git", ".github", ".vs", ".idea", "bin", "obj", "out", "logs",
            "backup", "backups", "backup_save", "SaveData", "UserData", "node_modules"
        };
        private static readonly HashSet<string> IgnoredExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".cs", ".csproj", ".sln", ".user", ".pdb", ".tmp", ".log", ".bak", ".es3" };

        internal static string HashFile(string path)
        {
            using var stream = File.OpenRead(path);
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
        }

        /// <summary>
        /// Copies one file into the staging folder. Antivirus scanners, the game holding a DLL open
        /// and cloud-sync clients all cause one-off sharing violations, so retry briefly before
        /// failing the whole scan. A read-only source is retried with the attribute cleared.
        /// </summary>
        private static void CopyWithRetry(string source, string target)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Copy(source, target, true);
                    return;
                }
                catch (Exception e) when ((e is IOException || e is UnauthorizedAccessException) && attempt < 3)
                {
                    if (e is UnauthorizedAccessException)
                    {
                        try { File.SetAttributes(source, File.GetAttributes(source) & ~FileAttributes.ReadOnly); }
                        catch { }
                    }
                    System.Threading.Thread.Sleep(120 * (attempt + 1));
                }
            }
        }

        internal static string Fingerprint(IEnumerable<PackageFile> files)
        {
            using var sha = SHA256.Create();
            var value = string.Join("\n", files.OrderBy(f => f.Path, StringComparer.Ordinal)
                .Select(f => f.Path + ":" + f.Size + ":" + f.Hash));
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
        }

        private static void CompareFiles(UploadPlan plan)
        {
            var previous = plan.Binding.UploadedFiles;
            plan.FileComparisonKnown = previous != null || plan.IsNew || plan.ContentHash == plan.Binding.ContentHash;
            if (previous != null)
            {
                var baseline = previous.ToDictionary(f => f.Path, StringComparer.Ordinal);
                foreach (var file in plan.Files)
                    file.Changed = !baseline.TryGetValue(file.Path, out var old) || old.Hash != file.Hash || old.Size != file.Size;
                var paths = new HashSet<string>(plan.Files.Select(f => f.Path), StringComparer.Ordinal);
                plan.RemovedFiles = previous.Count(f => !paths.Contains(f.Path));
            }
            else
                foreach (var file in plan.Files)
                    file.Changed = plan.IsNew || plan.ContentHash != plan.Binding.ContentHash;
        }

        internal static void ValidatePreview(string path)
        {
            if (!File.Exists(path)) throw new IOException(Text.T("封面文件不存在：", "Preview does not exist: ") + path);
            ProjectStore.CheckAncestors(Path.GetDirectoryName(path));
            ProjectStore.RejectLink(path);
            var size = new FileInfo(path).Length;
            if (size <= 0 || size >= 1024 * 1024)
                throw new IOException(Text.T("封面必须小于 1 MiB。", "Preview must be under 1 MiB."));
            using var stream = File.OpenRead(path);
            var header = new byte[8];
            var count = stream.Read(header, 0, header.Length);
            var ext = Path.GetExtension(path).ToLowerInvariant();
            bool valid = ext == ".png" && count == 8 && header.SequenceEqual(new byte[] {137,80,78,71,13,10,26,10})
                || (ext == ".jpg" || ext == ".jpeg") && count >= 3 && header[0] == 255 && header[1] == 216 && header[2] == 255
                || ext == ".gif" && count >= 6 && (System.Text.Encoding.ASCII.GetString(header, 0, 6) is "GIF87a" or "GIF89a");
            if (!valid) throw new IOException(Text.T("封面须为 PNG、JPEG 或 GIF 图片。", "Preview must be a PNG, JPEG or GIF image."));
        }

        private static bool Excluded(string relative, string patterns)
        {
            var name = Path.GetFileName(relative);
            if (name.StartsWith(".") || IgnoredExtensions.Contains(Path.GetExtension(name))) return true;
            foreach (var pattern in patterns.Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var normalized = pattern.Trim().Replace('\\', '/').Trim('/');
                if (normalized.Length == 0) continue;
                var expression = "^" + Regex.Escape(normalized).Replace("\\*", ".*").Replace("\\?", ".") + "(/.*)?$";
                if (Regex.IsMatch(relative, expression, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return true;
                if (!normalized.Contains("/") && relative.Split('/').Any(s =>
                    Regex.IsMatch(s, expression, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))) return true;
            }
            return false;
        }

        private static IEnumerable<string> Walk(string root)
        {
            ProjectStore.RejectLink(root);
            foreach (var file in FsDirectory.GetFiles(root).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                ProjectStore.RejectLink(file);
                yield return file;
            }
            foreach (var sub in FsDirectory.GetDirectories(root).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                if (IgnoredDirectories.Contains(Path.GetFileName(sub)) || Path.GetFileName(sub).StartsWith(".")) continue;
                foreach (var file in Walk(sub)) yield return file;
            }
        }

        internal static IEnumerable<string> AllStagedFiles(string root)
        {
            ProjectStore.RejectLink(root);
            foreach (var file in FsDirectory.GetFiles(root))
            { ProjectStore.RejectLink(file); yield return file; }
            foreach (var directory in FsDirectory.GetDirectories(root))
                foreach (var file in AllStagedFiles(directory)) yield return file;
        }

        internal static UploadPlan Build(LocalMod mod, UploadMetadata metadata, BindingState binding, string stageBase,
            UploadFields? fields = null, ISet<string> selectedFiles = null, bool preview = false)
        {
            if (fields.HasValue)
            {
                metadata = metadata.Copy();
                metadata.IncludeContent = (fields.Value & UploadFields.Content) != 0;
                if ((fields.Value & UploadFields.Cover) == 0) metadata.Preview = "";
            }
            metadata.Validate(fields ?? UploadFields.All);
            var live = ProjectStore.ReadMod(mod.Directory);
            if (live.Id != mod.Id) throw new IOException(Text.T("清单已变化，请刷新列表。", "Manifest changed; refresh the mod list."));
            // A pending creation blocks *publishing*, not scanning: the file list must still be
            // readable so the user can see what would be uploaded before binding an item.
            if (!preview && binding.CreationPending)
                throw new InvalidOperationException(Text.T("上次新建结果未确定，请先在工坊查找条目并绑定 ID。", "Previous creation is unresolved; find the item in Workshop and bind its ID."));
            if (binding.ItemId == 0 && !metadata.IncludeContent)
                throw new InvalidOperationException(Text.T("新条目必须包含 Mod 文件。", "A new item must include mod content."));
            // Only publish needs a title; a preview scan must not fail just because the field
            // is not part of the current selection.
            if (!preview && binding.ItemId == 0 && fields.HasValue && (fields.Value & UploadFields.Title) == 0)
                throw new InvalidOperationException(Text.T("新条目必须包含标题。", "A new item must include a title."));
            var plan = new UploadPlan { Mod = live, Metadata = metadata.Copy(), Binding = binding.Copy(), SelectedFields = fields };
            try
            {
                // Staging is where the upload is assembled, but a *preview* only needs the file list
                // and hashes. A Low-integrity or read-only environment makes staging unwritable;
                // failing the whole scan there is wrong, so read the sources directly instead.
                var staging = TryCreateStaging(stageBase, plan, preview);
                if (preview && binding.CreationPending)
                    plan.Warnings.Add(Text.T("上次新建的结果还没有确认：先在工坊里找到条目并绑定 ID，才能发布。",
                        "The previous creation is unconfirmed; find the item in Workshop and bind its ID before publishing."));
                if (metadata.IncludeContent)
                {
                    if (staging)
                    {
                        plan.ContentPath = Path.Combine(plan.StageRoot, "content");
                        FsDirectory.CreateDirectory(plan.ContentPath);
                    }
                    foreach (var file in Walk(mod.Directory))
                    {
                        var relative = Path.GetRelativePath(mod.Directory, file).Replace('\\', '/');
                        if (Excluded(relative, metadata.Exclude)) continue;
                        if (selectedFiles != null && !selectedFiles.Contains(relative)) continue;
                        if (!staging)
                        {
                            // No copy: hash the source. Publishing still needs staging and will
                            // refuse with the original error, so nothing silently uploads half a pack.
                            plan.Files.Add(new PackageFile
                            {
                                Path = relative,
                                Size = new FileInfo(file).Length,
                                Hash = HashFile(file)
                            });
                            continue;
                        }
                        var target = ProjectStore.Inside(plan.ContentPath, relative);
                        FsDirectory.CreateDirectory(Path.GetDirectoryName(target));
                        CopyWithRetry(file, target);
                        plan.Files.Add(new PackageFile { Path = relative, Size = new FileInfo(target).Length, Hash = HashFile(target) });
                    }
                    // Every game has its own manifest name; require whichever one this mod uses.
                    var manifestName = File.Exists(Path.Combine(mod.Directory, "manifest.xml"))
                        ? "manifest.xml"
                        : live.Id + ".json";
                    var requiredNames = File.Exists(Path.Combine(mod.Directory, manifestName))
                        ? new[] { manifestName }
                        : Array.Empty<string>();
                    foreach (var required in requiredNames.Concat(live.Assemblies).Select(p => p.Replace('\\', '/')))
                        if (!plan.Files.Any(f => f.Path.Equals(required, StringComparison.OrdinalIgnoreCase)))
                            throw new IOException(Text.T("排除规则删掉了必需文件：", "Excludes removed a required file: ") + required);
                    if (selectedFiles != null && plan.Files.Count != selectedFiles.Count)
                        throw new IOException(Text.T("勾选的文件已变化，请重建预览。", "Selected files changed; rebuild the preview."));
                    if (staging)
                    {
                        var staged = ProjectStore.ReadMod(plan.ContentPath);
                        if (staged.Id != mod.Id) throw new IOException("Staged manifest identity changed.");
                        plan.Warnings.AddRange(ProjectStore.ManifestWarnings(plan.ContentPath));
                    }
                    else
                        plan.Warnings.AddRange(ProjectStore.ManifestWarnings(mod.Directory));
                    plan.ContentHash = Fingerprint(plan.Files);
                    CompareFiles(plan);
                }
                if (!string.IsNullOrWhiteSpace(metadata.Preview))
                {
                    var previewFile = Path.IsPathRooted(metadata.Preview) ? metadata.Preview : ProjectStore.Inside(mod.Directory, metadata.Preview);
                    ValidatePreview(previewFile);
                    if (staging)
                    {
                        plan.PreviewPath = Path.Combine(plan.StageRoot, "preview" + Path.GetExtension(previewFile).ToLowerInvariant());
                        CopyWithRetry(previewFile, plan.PreviewPath);
                        ValidatePreview(plan.PreviewPath);
                        plan.PreviewHash = HashFile(plan.PreviewPath);
                    }
                    else
                    {
                        plan.PreviewPath = previewFile;
                        plan.PreviewHash = HashFile(previewFile);
                    }
                }
                return plan;
            }
            catch { plan.Dispose(); throw; }
        }

        /// <summary>
        /// Creates the staging folder and proves it accepts a write. Returns false only for a
        /// preview; a real upload rethrows, because an upload with no staging would ship nothing.
        /// </summary>
        private static bool TryCreateStaging(string stageBase, UploadPlan plan, bool preview)
        {
            try
            {
                FsDirectory.CreateDirectory(stageBase);
                ProjectStore.CheckAncestors(stageBase);
                plan.StageRoot = Path.Combine(stageBase, Guid.NewGuid().ToString("N"));
                FsDirectory.CreateDirectory(plan.StageRoot);
                var probe = Path.Combine(plan.StageRoot, ".pswu-write-test");
                File.WriteAllText(probe, "test");
                File.Delete(probe);
                return true;
            }
            catch (Exception e) when (preview)
            {
                plan.StageRoot = null;
                plan.Warnings.Add(Text.T(
                    "暂存目录不可写（" + e.Message.Trim() + "），这次只读取文件清单，不复制内容。" +
                    "发布前需要一个可写的暂存目录，可在「设置 → 路径」里换一个。",
                    "Staging is not writable (" + e.Message.Trim() + "); this preview only reads the file list. " +
                    "Publishing still needs a writable staging folder."));
                return false;
            }
        }
    }
}
