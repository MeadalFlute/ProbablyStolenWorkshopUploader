using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using ProbablyStolenWorkshopUploader.Core;
using Steamworks;

namespace ProbablyStolenWorkshopUploader.Desktop
{
    /// <summary>
    /// End-to-end direct-mode upload against the private test item. This really calls
    /// SubmitItemUpdate, so it only runs when PSWU_ALLOW_UPLOAD_SMOKE=1.
    /// </summary>
    internal static class UploadSmokeTest
    {
        internal static int Run()
        {
            var report = new StringBuilder();
            if (Environment.GetEnvironmentVariable("PSWU_ALLOW_UPLOAD_SMOKE") != "1")
            {
                report.AppendLine("refused: set PSWU_ALLOW_UPLOAD_SMOKE=1 to allow a real submission");
                Write(report);
                return 3;
            }

            UploadPlan plan = null;
            DirectSteamBackend backend = null;
            UploadSession session = null;
            try
            {
                var settings = AppSettings.Load();
                var errors = new System.Collections.Generic.List<string>();
                var mods = ProjectStore.Scan(settings.ModsRoot, errors);
                var mod = mods.FirstOrDefault();
                if (mod == null) { report.AppendLine("no mod"); Write(report); return 2; }
                report.AppendLine("mod=" + mod.Id + " dir=" + mod.Directory);

                var store = new ProjectStore();
                var metadata = store.LoadMetadata(mod);
                var binding = store.LoadBinding(mod);
                report.AppendLine("binding=" + binding.ItemId);
                plan = PackageBuilder.Build(mod, metadata, binding, settings.StagingRoot);
                report.AppendLine("files=" + plan.Files.Count + " bytes=" + plan.TotalBytes + " new=" + plan.IsNew);

                if (!DirectSteam.Init(settings.GameDir))
                {
                    report.AppendLine("init failed: " + DirectSteam.Error);
                    Write(report);
                    return 2;
                }
                report.AppendLine("steamid=" + SteamUser.GetSteamID() + " appid=" + SteamUtils.GetAppID());
                backend = new DirectSteamBackend();
                session = new UploadSession(backend, store);
                backend.Tick();
                session.Start(plan);

                var deadline = DateTime.UtcNow.AddMinutes(3);
                while (session.Busy && DateTime.UtcNow < deadline)
                {
                    DirectSteam.Pump();
                    backend.Tick();
                    Thread.Sleep(50);
                }
                report.AppendLine("busy=" + session.Busy);
                report.AppendLine("status=" + session.Status);
                report.AppendLine("legal=" + session.LegalRequired);
                report.AppendLine("completed=" + session.CompletedItemId);
                Write(report);
                return session.Busy ? 1 : (session.CompletedItemId == binding.ItemId ? 0 : 1);
            }
            catch (Exception e)
            {
                report.AppendLine("FAIL: " + e);
                if (session != null) report.AppendLine("status=" + session.Status);
                Write(report);
                return 1;
            }
            finally
            {
                backend?.Dispose();
                DirectSteam.Shutdown();
                plan?.Dispose();
            }
        }

        private static void Write(StringBuilder report)
        {
            try
            {
                Directory.CreateDirectory(AppSettings.DataRoot);
                File.WriteAllText(Path.Combine(AppSettings.DataRoot, "upload-smoke.txt"), report.ToString(),
                    new UTF8Encoding(false));
            }
            catch
            {
            }
        }
    }
}
