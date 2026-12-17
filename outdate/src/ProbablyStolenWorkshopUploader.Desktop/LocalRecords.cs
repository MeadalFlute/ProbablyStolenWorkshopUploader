using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProbablyStolenWorkshopUploader.Core;

namespace ProbablyStolenWorkshopUploader.Desktop
{
    /// <summary>
    /// When a mod folder is read-only (read-only Steam library, sandboxed launch, permissions), keep
    /// upload.xml/state.xml in a writable local directory instead. Existing records are copied once so
    /// old drafts and bindings still load. The game build never uses this path.
    /// </summary>
    internal static class LocalRecords
    {
        private static readonly Dictionary<string, string> Cache =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static string dataRoot;

        internal static string CurrentFallback { get; private set; } = "";

        internal static void Install()
        {
            ProjectStore.RecordRootOverride = Resolve;
        }

        private static string Resolve(LocalMod mod)
        {
            if (Cache.TryGetValue(mod.Directory, out var cached)) return cached;

            try
            {
                var recordDirectory = Path.Combine(mod.Directory, ProjectStore.RecordFolder);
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
                AppLog.Write("Mod 目录不可写（" + e.Message + "），改用本地记录目录：" + root);
                return root;
            }
        }

        private static string DataRoot()
        {
            if (dataRoot != null) return dataRoot;

            try
            {
                Directory.CreateDirectory(AppSettings.DataRoot);
                var probe = Path.Combine(AppSettings.DataRoot, ".pswu-write-test");
                File.WriteAllText(probe, "test");
                File.Delete(probe);
                dataRoot = AppSettings.DataRoot;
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
            var source = Path.Combine(mod.Directory, ProjectStore.RecordFolder);
            if (!Directory.Exists(source)) return;
            foreach (var name in new[] { "upload.xml", "state.xml", "upload.xml.bak", "state.xml.bak" })
            {
                var from = Path.Combine(source, name);
                var to = Path.Combine(destination, name);
                if (!File.Exists(from) || File.Exists(to)) continue;
                try { File.Copy(from, to); }
                catch (Exception e) { AppLog.Write("复制旧记录失败：" + name + " " + e.Message); }
            }
        }

        private static string SafeName(string value)
        {
            var invalid = Path.GetInvalidFileNameChars();
            return string.Concat((value ?? "mod").Select(c => invalid.Contains(c) ? '_' : c));
        }
    }
}
