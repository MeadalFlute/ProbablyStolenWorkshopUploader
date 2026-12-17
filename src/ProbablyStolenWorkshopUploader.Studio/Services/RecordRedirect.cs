using System;
using System.IO;
using System.Linq;
using ProbablyStolenWorkshopUploader.Core;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    /// <summary>
    /// Read-only mod folders (a locked Steam library, a sandboxed launch) still need writable
    /// upload.xml / state.xml. Mirrors the old desktop behaviour: probe the mod folder once, and if it
    /// is not writable redirect records to %LOCALAPPDATA%, copying existing records over once.
    /// </summary>
    internal static class RecordRedirect
    {
        private static readonly System.Collections.Generic.Dictionary<string, string> Cache =
            new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static string dataRoot;

        internal static string CurrentFallback { get; private set; } = "";

        internal static void Install()
        {
            ProjectStore.RecordRootOverride = Resolve;
        }

        internal static string RecordDirectory(LocalMod mod)
        {
            var overrideRoot = Resolve(mod);
            return string.IsNullOrEmpty(overrideRoot)
                ? Path.Combine(mod.Directory, FolderName(mod))
                : overrideRoot;
        }

        /// <summary>
        /// Folder new records use when a mod has none yet. Follows the active game's format, so a
        /// fresh Slay the Spire 2 project gets <c>.sts2-workshop-uploader</c> and stays readable by
        /// the STS2 uploader instead of being littered with a foreign <c>.ps-workshop-uploader</c>.
        /// </summary>
        internal static string PreferredFolder { get; set; } = ProjectStore.RecordFolder;

        /// <summary>
        /// Reads and writes a mod through whichever record format it actually uses, so the store
        /// and the folder it writes to can never disagree.
        /// </summary>
        internal static IProjectStore StoreFor(LocalMod mod) =>
            FolderName(mod) == Sts2ProjectStore.RecordFolder
                ? (IProjectStore)new Sts2ProjectStore(RecordDirectory)
                : new ProjectStore();
        /// <summary>Each project format keeps its records in its own folder; sts2 mods keep theirs.</summary>
        private static string FolderName(LocalMod mod)
        {
            MigrateStray(mod);
            // 1. Whatever this folder already uses wins — never split a project's records.
            if (Sts2ProjectStore.HasRecord(mod)) return Sts2ProjectStore.RecordFolder;
            if (Directory.Exists(Path.Combine(mod.Directory, ProjectStore.RecordFolder))) return ProjectStore.RecordFolder;
            // 2. Otherwise the manifest decides: XML is the game's own format, JSON is the sts2 one.
            if (File.Exists(Path.Combine(mod.Directory, "manifest.xml"))) return ProjectStore.RecordFolder;
            if (Directory.Exists(mod.Directory) && Directory.GetFiles(mod.Directory, "*.json").Length > 0)
                return Sts2ProjectStore.RecordFolder;
            // 3. A folder with neither (fresh, half-built project) follows the active game.
            return PreferredFolder;
        }

        private static readonly System.Collections.Generic.HashSet<string> Migrated =
            new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// An earlier build created <c>.ps-workshop-uploader</c> inside Slay the Spire 2 projects
        /// (the record format was picked from "has a record?" instead of "which game is active").
        /// Move the app's own studio.json across and drop that folder, but only when it holds
        /// nothing but that file — a real draft or binding is never touched.
        /// </summary>
        private static void MigrateStray(LocalMod mod)
        {
            if (!Migrated.Add(mod.Directory)) return;
            try
            {
                if (!Sts2ProjectStore.LooksLike(mod)) return;
                var stray = Path.Combine(mod.Directory, ProjectStore.RecordFolder);
                if (!Directory.Exists(stray)) return;
                var allowed = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    { "studio.json", "studio.json.bak" };
                var files = Directory.GetFiles(stray, "*", SearchOption.AllDirectories);
                if (files.Length == 0 || files.Any(f => !allowed.Contains(Path.GetFileName(f)))) return;
                var target = Path.Combine(mod.Directory, Sts2ProjectStore.RecordFolder);
                Directory.CreateDirectory(target);
                foreach (var file in files)
                {
                    var to = Path.Combine(target, Path.GetFileName(file));
                    if (!File.Exists(to)) File.Copy(file, to);
                }
                Directory.Delete(stray, true);
                StudioLog.Info("把误建的 .ps-workshop-uploader 记录并入了 " + Sts2ProjectStore.RecordFolder +
                               "（" + mod.Name + "）");
            }
            catch (Exception e)
            {
                StudioLog.Warn("整理旧记录目录失败：" + e.Message);
            }
        }

        private static string Resolve(LocalMod mod)
        {
            if (Cache.TryGetValue(mod.Directory, out var cached)) return cached;
            try
            {
                var recordDirectory = Path.Combine(mod.Directory, FolderName(mod));
                Directory.CreateDirectory(recordDirectory);
                var probe = Path.Combine(recordDirectory, ".pswu-write-test");
                File.WriteAllText(probe, "test");
                File.Delete(probe);
                Cache[mod.Directory] = null;
                return null;
            }
            catch (Exception e)
            {
                var root = Path.Combine(DataRoot(), "records", SafeName(mod.Id));
                Directory.CreateDirectory(root);
                CopyExisting(mod, root);
                Cache[mod.Directory] = root;
                CurrentFallback = root;
                StudioLog.Warn("Mod 目录不可写（" + e.Message + "），记录改存：" + root);
                return root;
            }
        }

        private static string DataRoot()
        {
            if (dataRoot != null) return dataRoot;
            try
            {
                Directory.CreateDirectory(StudioSettings.DataRoot);
                var probe = Path.Combine(StudioSettings.DataRoot, ".pswu-write-test");
                File.WriteAllText(probe, "test");
                File.Delete(probe);
                dataRoot = StudioSettings.DataRoot;
            }
            catch
            {
                dataRoot = Path.Combine(AppContext.BaseDirectory, "data");
                Directory.CreateDirectory(dataRoot);
            }
            return dataRoot;
        }

        private static void CopyExisting(LocalMod mod, string destination)
        {
            // STS2 has shared source files. Read them in place rather than creating a stale
            // second set of Markdown files in a desktop fallback directory.
            if (FolderName(mod) == Sts2ProjectStore.RecordFolder) return;
            var source = Path.Combine(mod.Directory, ProjectStore.RecordFolder);
            var names = new[] { "upload.xml", "state.xml", "upload.xml.bak", "state.xml.bak" };
            if (!Directory.Exists(source)) return;
            foreach (var name in names)
            {
                var from = Path.Combine(source, name);
                var to = Path.Combine(destination, name);
                if (!File.Exists(from) || File.Exists(to)) continue;
                try { File.Copy(from, to); }
                catch (Exception e) { StudioLog.Warn("复制旧记录失败：" + name + " " + e.Message); }
            }
        }

        private static string SafeName(string value)
        {
            var invalid = Path.GetInvalidFileNameChars();
            return string.Concat((value ?? "mod").Select(c => invalid.Contains(c) ? '_' : c));
        }
    }
}
