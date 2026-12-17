using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ProbablyStolenWorkshopUploader.Core;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    internal sealed class SteamCmdOutcome
    {
        internal bool Success;
        internal string Message = "";
        internal ulong ItemId;
        internal string RunDirectory = "";
        internal int ExitCode = -1;
    }

    /// <summary>
    /// Fallback publisher through Valve's SteamCMD. It opens its own console so the operator can type
    /// the password and Steam Guard code there; this tool never stores credentials.
    /// </summary>
    internal static class SteamCmdUploader
    {
        internal static bool IsConfigured(StudioSettings settings) =>
            File.Exists(settings.SteamCmdPath) && !string.IsNullOrWhiteSpace(settings.SteamAccount);

        internal static SteamCmdOutcome Upload(StudioSettings settings, UploadPlan plan, Action<string> log)
        {
            plan.ValidateStaging();
            if (!File.Exists(settings.SteamCmdPath))
                throw new InvalidOperationException("找不到 steamcmd.exe：" + settings.SteamCmdPath);
            if (string.IsNullOrWhiteSpace(settings.SteamAccount))
                throw new InvalidOperationException("请先在设置里填写 Steam 账号名（只填账号名，不填密码）。");
            if (plan.ContentPath == null)
                throw new InvalidOperationException("SteamCMD 模式需要包含 Mod 文件；只改发布信息请使用直接 Steam 模式。");

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8];
            var runDirectory = Path.Combine(StagingRoot.Resolve(settings), "steamcmd-runs", stamp);
            Directory.CreateDirectory(runDirectory);

            var vdfPath = Path.Combine(runDirectory, "workshop.vdf");
            var steamCmd = Path.GetFullPath(settings.SteamCmdPath);
            var steamCmdDirectory = Path.GetDirectoryName(steamCmd);
            var workshopLog = Path.Combine(steamCmdDirectory, "logs", "workshop_log.txt");
            var logOffset = File.Exists(workshopLog) ? new FileInfo(workshopLog).Length : 0;

            WriteVdf(vdfPath, plan);
            log("已生成 VDF：" + vdfPath);

            var outcome = new SteamCmdOutcome { RunDirectory = runDirectory };
            try
            {
                var start = new ProcessStartInfo(steamCmd) { WorkingDirectory = steamCmdDirectory };
                foreach (var arg in new[] { "+login", settings.SteamAccount.Trim(), "+workshop_build_item", vdfPath, "+quit" })
                    start.ArgumentList.Add(arg);
                if (!string.IsNullOrWhiteSpace(settings.Proxy))
                {
                    start.Environment["HTTP_PROXY"] = settings.Proxy;
                    start.Environment["HTTPS_PROXY"] = settings.Proxy;
                }
                using var process = Process.Start(start) ?? throw new InvalidOperationException("SteamCMD 没有启动。");
                process.WaitForExit();
                outcome.ExitCode = process.ExitCode;
            }
            catch (Exception e)
            {
                outcome.Message = "无法启动 SteamCMD：" + e.Message;
                return outcome;
            }

            outcome.ItemId = ReadVdfItemId(vdfPath);
            ParseWorkshopLog(workshopLog, logOffset, outcome, log);
            if (outcome.ItemId == 0) outcome.ItemId = ParseCreatedItemId(workshopLog, logOffset);

            if (outcome.Success && outcome.ExitCode == 0) outcome.Message = "上传成功";
            else if (outcome.Success) outcome.Message = "上传成功（SteamCMD 退出码 " + outcome.ExitCode + "）";
            else if (string.IsNullOrEmpty(outcome.Message))
                outcome.Message = "SteamCMD 未记录成功信息（退出码 " + outcome.ExitCode + "）。请查看命令行窗口或 " +
                                  workshopLog + "。";

            log("SteamCMD 退出码：" + outcome.ExitCode);
            log("条目 ID：" + outcome.ItemId);
            return outcome;
        }

        internal static string WriteVdf(string path, UploadPlan plan)
        {
            var metadata = plan.Metadata;
            var sb = new StringBuilder();
            sb.AppendLine("\"workshopitem\"");
            sb.AppendLine("{");
            sb.AppendLine("\t\"appid\"\t\t\t\"" + Core.UploadSession.AppId + "\"");
            sb.AppendLine("\t\"publishedfileid\"\t\t\"" + plan.Binding.ItemId + "\"");
            if (plan.ContentPath != null) sb.AppendLine("\t\"contentfolder\"\t\t" + Quote(plan.ContentPath));
            if (!string.IsNullOrEmpty(plan.PreviewPath)) sb.AppendLine("\t\"previewfile\"\t\t" + Quote(plan.PreviewPath));
            if (plan.Includes(UploadFields.Visibility))
                sb.AppendLine("\t\"visibility\"\t\t\"" + VisibilityValue(metadata.Visibility) + "\"");
            if (plan.Includes(UploadFields.Title)) sb.AppendLine("\t\"title\"\t\t\t" + Quote(metadata.Title));
            if (plan.SelectedFields.HasValue ? plan.Includes(UploadFields.Description) : !plan.DescriptionUnchanged)
                sb.AppendLine("\t\"description\"\t\t" + Quote(metadata.Description));
            if (!string.IsNullOrWhiteSpace(plan.SubmitNote))
                sb.AppendLine("\t\"changenote\"\t\t" + Quote(plan.SubmitNote));
            if (plan.Includes(UploadFields.Title) || plan.Includes(UploadFields.Description))
                sb.AppendLine("\t\"language\"\t\t" + Quote(metadata.Language));
            var tags = metadata.TagList;
            if (plan.Includes(UploadFields.Tags) && tags.Length > 0)
            {
                sb.AppendLine("\t\"tags\"");
                sb.AppendLine("\t{");
                for (var i = 0; i < tags.Length; i++)
                    sb.AppendLine("\t\t\"" + i + "\"\t\t" + Quote(tags[i]));
                sb.AppendLine("\t}");
            }
            sb.AppendLine("}");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            return path;
        }

        private static int VisibilityValue(Visibility visibility) => visibility switch
        {
            Visibility.FriendsOnly => 1,
            Visibility.Private => 2,
            Visibility.Unlisted => 3,
            _ => 0
        };

        private static string Quote(string value)
        {
            value ??= "";
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"")
                .Replace("\r\n", "\\n").Replace("\n", "\\n").Replace("\r", "\\n") + "\"";
        }

        private static ulong ReadVdfItemId(string path)
        {
            try
            {
                foreach (var line in File.ReadAllLines(path))
                {
                    var match = Regex.Match(line, "\"publishedfileid\"\\s+\"(\\d+)\"");
                    if (match.Success && ulong.TryParse(match.Groups[1].Value, out var id) && id != 0) return id;
                }
            }
            catch { }
            return 0;
        }

        private static ulong ParseCreatedItemId(string logPath, long offset)
        {
            var text = ReadNewLogText(logPath, offset);
            var match = Regex.Match(text, @"Create new workshop item .*?:\s*(\d+)\s*\(OK\)");
            return match.Success && ulong.TryParse(match.Groups[1].Value, out var id) ? id : 0;
        }

        private static void ParseWorkshopLog(string logPath, long offset, SteamCmdOutcome outcome, Action<string> log)
        {
            var text = ReadNewLogText(logPath, offset);
            if (string.IsNullOrWhiteSpace(text)) return;
            foreach (var line in text.Split('\n'))
            {
                var finished = Regex.Match(line, @"Upload finished for workshop item\s+(\d+)\s*:\s*OK");
                if (finished.Success)
                {
                    outcome.Success = true;
                    outcome.ItemId = ulong.Parse(finished.Groups[1].Value);
                    continue;
                }
                var failed = Regex.Match(line, @"Upload workshop item\s+(\d+)\s+failed\s*\((.*?)\)");
                if (failed.Success)
                {
                    outcome.Success = false;
                    outcome.ItemId = ulong.Parse(failed.Groups[1].Value);
                    outcome.Message = failed.Groups[2].Value;
                }
            }
            log(text.TrimEnd());
        }

        private static string ReadNewLogText(string logPath, long offset)
        {
            try
            {
                if (!File.Exists(logPath)) return "";
                using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (offset > stream.Length) offset = 0;
                stream.Seek(offset, SeekOrigin.Begin);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                return reader.ReadToEnd();
            }
            catch
            {
                return "";
            }
        }
    }
}
