using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ProbablyStolenWorkshopUploader.Core;

namespace ProbablyStolenWorkshopUploader.Desktop
{
    /// <summary>
    /// Headless check for read-only mod folders: selects the first mod, saves a draft and a binding,
    /// and verifies the local fallback records. It never touches Steam.
    /// </summary>
    internal static class SaveSmokeTest
    {
        internal static int Run()
        {
            var report = new StringBuilder();
            try
            {
                var settings = AppSettings.Load();
                var errors = new List<string>();
                var mods = ProjectStore.Scan(settings.ModsRoot, errors);
                report.AppendLine("mods=" + mods.Count + " errors=" + errors.Count);
                var mod = mods.FirstOrDefault(m => m.Assemblies.Length > 0) ?? mods.FirstOrDefault();
                if (mod == null)
                {
                    Write(report);
                    return 2;
                }

                var store = new ProjectStore();
                var metadata = store.LoadMetadata(mod);
                metadata.Title = "PSWU save smoke";
                metadata.Description = "line1\nline2";
                store.SaveMetadata(mod, metadata);

                var state = store.LoadBinding(mod);
                state.ItemId = 3830799497;
                state.LastUploadedUtc = "";
                state.ContentHash = "";
                state.UploadedFiles = null;
                store.SaveBinding(mod, state);

                var reloaded = store.LoadMetadata(mod);
                var reloadedState = store.LoadBinding(mod);
                report.AppendLine("directory=" + mod.Directory);
                report.AppendLine("fallback=" + (LocalRecords.CurrentFallback ?? ""));
                report.AppendLine("title=" + reloaded.Title);
                report.AppendLine("newlines=" + (reloaded.Description?.Count(c => c == '\n') ?? 0));
                report.AppendLine("item=" + reloadedState.ItemId);
                Write(report);
                return reloaded.Title == metadata.Title && reloadedState.ItemId == 3830799497 ? 0 : 1;
            }
            catch (Exception e)
            {
                report.AppendLine("FAIL: " + e);
                Write(report);
                return 1;
            }
        }

        private static void Write(StringBuilder report)
        {
            try
            {
                Directory.CreateDirectory(AppSettings.DataRoot);
                File.WriteAllText(Path.Combine(AppSettings.DataRoot, "save-smoke.txt"), report.ToString(),
                    new UTF8Encoding(false));
            }
            catch
            {
            }
        }
    }
}
