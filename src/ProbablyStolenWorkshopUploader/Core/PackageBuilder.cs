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
            ProjectStore.RecordFolder, ".git", ".github", ".vs", ".idea", "bin", "obj", "out", "logs",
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
                || (ext == ".jpg" || ext == ".jpeg") && count >= 3 && header[0] == 255 && header[1] == 216 && header[2] == 255;
            if (!valid) throw new IOException(Text.T("封面须为 PNG 或 JPEG 图片。", "Preview must be a PNG or JPEG image."));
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

        internal static UploadPlan Build(LocalMod mod, UploadMetadata metadata, BindingState binding, string stageBase)
        {
            metadata.Validate();
            var live = ProjectStore.ReadMod(mod.Directory);
            if (live.Id != mod.Id) throw new IOException(Text.T("清单已变化，请刷新列表。", "Manifest changed; refresh the mod list."));
            if (binding.CreationPending)
                throw new InvalidOperationException(Text.T("上次新建结果未确定，请先在工坊查找条目并绑定 ID。", "Previous creation is unresolved; find the item in Workshop and bind its ID."));
            if (binding.ItemId == 0 && !metadata.IncludeContent)
                throw new InvalidOperationException(Text.T("新条目必须包含 Mod 文件。", "A new item must include mod content."));
            var plan = new UploadPlan { Mod = live, Metadata = metadata.Copy(), Binding = binding.Copy() };
            try
            {
                FsDirectory.CreateDirectory(stageBase);
                ProjectStore.CheckAncestors(stageBase);
                plan.StageRoot = Path.Combine(stageBase, Guid.NewGuid().ToString("N"));
                FsDirectory.CreateDirectory(plan.StageRoot);
                if (metadata.IncludeContent)
                {
                    plan.ContentPath = Path.Combine(plan.StageRoot, "content");
                    FsDirectory.CreateDirectory(plan.ContentPath);
                    foreach (var file in Walk(mod.Directory))
                    {
                        var relative = Path.GetRelativePath(mod.Directory, file).Replace('\\', '/');
                        if (Excluded(relative, metadata.Exclude)) continue;
                        var target = ProjectStore.Inside(plan.ContentPath, relative);
                        FsDirectory.CreateDirectory(Path.GetDirectoryName(target));
                        File.Copy(file, target);
                        plan.Files.Add(new PackageFile { Path = relative, Size = new FileInfo(target).Length, Hash = HashFile(target) });
                    }
                    foreach (var required in new[] { "manifest.xml" }.Concat(live.Assemblies).Select(p => p.Replace('\\', '/')))
                        if (!plan.Files.Any(f => f.Path.Equals(required, StringComparison.OrdinalIgnoreCase)))
                            throw new IOException(Text.T("排除规则删掉了必需文件：", "Excludes removed a required file: ") + required);
                    var staged = ProjectStore.ReadMod(plan.ContentPath);
                    if (staged.Id != mod.Id) throw new IOException("Staged manifest identity changed.");
                    plan.Warnings = ProjectStore.ManifestWarnings(plan.ContentPath);
                    plan.ContentHash = Fingerprint(plan.Files);
                    CompareFiles(plan);
                }
                if (!string.IsNullOrWhiteSpace(metadata.Preview))
                {
                    var preview = Path.IsPathRooted(metadata.Preview) ? metadata.Preview : ProjectStore.Inside(mod.Directory, metadata.Preview);
                    ValidatePreview(preview);
                    plan.PreviewPath = Path.Combine(plan.StageRoot, "preview" + Path.GetExtension(preview).ToLowerInvariant());
                    File.Copy(preview, plan.PreviewPath);
                    ValidatePreview(plan.PreviewPath);
                    plan.PreviewHash = HashFile(plan.PreviewPath);
                }
                return plan;
            }
            catch { plan.Dispose(); throw; }
        }
    }
}
