using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using ProbablyStolenWorkshopUploader.Core;
using Steamworks;

namespace ProbablyStolenWorkshopUploader.Desktop
{
    /// <summary>
    /// Read-only direct-Steam check: initialise Steamworks with the game AppID and query one item.
    /// It never creates or submits anything. Run with: ProbablyStolenWorkshopUploader.Desktop.exe --steam-smoke
    /// </summary>
    internal static class SteamSmokeTest
    {
        internal static int Run()
        {
            var report = new StringBuilder();
            try
            {
                var settings = AppSettings.Load();
                var gameDirectory = settings.GameDir;
                if (string.IsNullOrWhiteSpace(gameDirectory) || !Directory.Exists(gameDirectory))
                {
                    var modsRoot = (settings.ModsRoot ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    gameDirectory = Path.GetFileName(modsRoot).Equals("Mods", StringComparison.OrdinalIgnoreCase)
                        ? Directory.GetParent(modsRoot)?.FullName ?? modsRoot
                        : modsRoot;
                }
                report.AppendLine("game=" + gameDirectory);

                if (!DirectSteam.Init(gameDirectory))
                {
                    report.AppendLine("init failed: " + DirectSteam.Error);
                    Write(report);
                    return 2;
                }
                report.AppendLine("init=true steamid=" + SteamUser.GetSteamID());
                report.AppendLine("appid=" + SteamUtils.GetAppID());

                var store = new ProjectStore();
                var backend = new DirectSteamBackend();
                RemoteItem item = null;
                string error = null;
                var itemId = 3829188627UL;
                if (ulong.TryParse(Environment.GetEnvironmentVariable("PSWU_SMOKE_ITEM"), out var requested))
                    itemId = requested;
                backend.Query(itemId, (value, message) => { item = value; error = message; }, "schinese");
                for (var i = 0; i < 100 && item == null && error == null; i++)
                {
                    DirectSteam.Pump();
                    Thread.Sleep(100);
                }
                report.AppendLine("query error=" + (error ?? ""));
                if (item != null)
                {
                    report.AppendLine("item=" + item.Id + " owner=" + item.Owner + " app=" + item.ConsumerApp);
                    report.AppendLine("title=" + item.Title);
                    report.AppendLine("description length=" + (item.Description?.Length ?? 0));
                }

                // Local update-handle validation only. Nothing is submitted to Steam.
                try
                {
                    var update = SteamUGC.StartItemUpdate(SteamUtils.GetAppID(), new PublishedFileId_t(itemId));
                    report.AppendLine("startUpdate=" + (update != UGCUpdateHandle_t.Invalid));
                    if (update != UGCUpdateHandle_t.Invalid)
                    {
                        report.AppendLine("setLanguage=" + SteamUGC.SetItemUpdateLanguage(update, "english"));
                        report.AppendLine("setTitle=" + SteamUGC.SetItemTitle(update, "PSWU field probe"));
                        report.AppendLine("setDescription=" + SteamUGC.SetItemDescription(update, "probe"));
                        report.AppendLine("setTagsEmpty=" + SteamUGC.SetItemTags(update, Array.Empty<string>()));
                        report.AppendLine("setTagsQol=" + SteamUGC.SetItemTags(update,
                            new[] { "Quality of Life", "tools", "Simplified Chinese" }));
                        report.AppendLine("setVisibility=" + SteamUGC.SetItemVisibility(update,
                            ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPrivate));
                        var content = Path.Combine(AppSettings.DataRoot, "content-probe");
                        Directory.CreateDirectory(content);
                        File.WriteAllText(Path.Combine(content, "probe.txt"), "probe");
                        report.AppendLine("setContent=" + SteamUGC.SetItemContent(update, content));
                    }
                }
                catch (Exception e)
                {
                    report.AppendLine("field probe FAIL: " + e);
                }
                backend.Dispose();
                DirectSteam.Shutdown();
                Write(report);
                return item != null ? 0 : 1;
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
                File.WriteAllText(Path.Combine(AppSettings.DataRoot, "steam-smoke.txt"), report.ToString(),
                    new UTF8Encoding(false));
            }
            catch
            {
            }
        }
    }
}
