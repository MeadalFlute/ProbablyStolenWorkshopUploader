using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ProbablyStolenWorkshopUploader.Core;

namespace ProbablyStolenWorkshopUploader.Desktop
{
    internal sealed class UploadOutcome
    {
        internal bool Success;
        internal string Message = "";
        internal ulong ItemId;
        internal string RunDirectory = "";
        internal string VdfPath = "";
        internal int ExitCode = -1;
    }

    /// <summary>
    /// Publishes a staged package through Valve's SteamCMD. SteamCMD runs in its own console so the
    /// operator can type the password and Steam Guard code there; this tool never stores credentials.
    /// </summary>
    internal static class SteamCmdRunner
    {
        internal static UploadOutcome Upload(AppSettings settings, UploadPlan plan, Action<string> log)
        {
            plan.ValidateStaging();
            if (!File.Exists(settings.SteamCmdPath))
                throw new InvalidOperationException("找不到 steamcmd.exe：" + settings.SteamCmdPath);
            if (string.IsNullOrWhiteSpace(settings.SteamAccount))
                throw new InvalidOperationException("请先在设置里填写 Steam 账号名（只填账号名，不填密码）。");
            if (plan.ContentPath == null)
                throw new InvalidOperationException("本地版只支持包含内容的包：仅更新发布信息时请选择直接 Steam 模式。");

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var runDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ProbablyStolenWorkshopUploaderDesktop", "runs", stamp);
            Directory.CreateDirectory(runDirectory);

            var vdfPath = Path.Combine(runDirectory, "workshop.vdf");
            var cmdPath = Path.Combine(runDirectory, "upload.cmd");
            var resultPath = Path.Combine(runDirectory, "exit-code.txt");
            var steamCmdDirectory = Path.GetDirectoryName(settings.SteamCmdPath) ?? "";
            var workshopLog = Path.Combine(steamCmdDirectory, "logs", "workshop_log.txt");
            var logOffset = File.Exists(workshopLog) ? new FileInfo(workshopLog).Length : 0;

            WriteVdf(vdfPath, plan);
            log("已生成 VDF：" + vdfPath);

            var script = new StringBuilder();
            script.AppendLine("@echo off");
            script.AppendLine("chcp 65001 >nul");
            script.AppendLine("cd /d \"" + steamCmdDirectory + "\"");
            if (!string.IsNullOrWhiteSpace(settings.Proxy))
            {
                script.AppendLine("set \"HTTP_PROXY=" + settings.Proxy + "\"");
                script.AppendLine("set \"HTTPS_PROXY=" + settings.Proxy + "\"");
            }
            script.AppendLine("\"" + settings.SteamCmdPath + "\" +login \"" + settings.SteamAccount +
                              "\" +workshop_build_item \"" + vdfPath + "\" +quit");
            script.AppendLine("set RC=%ERRORLEVEL%");
            script.AppendLine("echo %RC%>\"" + resultPath + "\"");
            script.AppendLine("echo.");
            script.AppendLine("echo SteamCMD exit code: %RC%");
            script.AppendLine("echo.");
            script.AppendLine("pause");
            File.WriteAllText(cmdPath, script.ToString(), new UTF8Encoding(false));

            var outcome = new UploadOutcome { RunDirectory = runDirectory, VdfPath = vdfPath };
            try
            {
                var start = new ProcessStartInfo(cmdPath)
                {
                    UseShellExecute = true,
                    WorkingDirectory = runDirectory
                };
                using var process = Process.Start(start);
                process?.WaitForExit();
            }
            catch (Exception e)
            {
                outcome.Message = "无法启动 SteamCMD：" + e.Message;
                return outcome;
            }

            if (File.Exists(resultPath) && int.TryParse(File.ReadAllText(resultPath).Trim(), out var exitCode))
                outcome.ExitCode = exitCode;

            outcome.ItemId = ReadVdfItemId(vdfPath);
            ParseWorkshopLog(workshopLog, logOffset, outcome, log);

            if (outcome.ItemId == 0)
                outcome.ItemId = ParseCreatedItemId(workshopLog, logOffset);

            if (outcome.Success && outcome.ExitCode == 0)
            {
                outcome.Message = "上传成功";
            }
            else if (outcome.Success && outcome.ExitCode != 0)
            {
                // SteamCMD sometimes reports OK and still returns a non-zero code after cleanup.
                outcome.Message = "上传成功（SteamCMD 退出码 " + outcome.ExitCode + "）";
            }
            else if (string.IsNullOrEmpty(outcome.Message))
            {
                outcome.Message = "SteamCMD 未记录成功信息（退出码 " + outcome.ExitCode +
                                  "）。请查看命令行窗口或 " + workshopLog + "。";
            }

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
            sb.AppendLine("\t\"appid\"\t\t\t\"4348910\"");
            sb.AppendLine("\t\"publishedfileid\"\t\t\"" + plan.Binding.ItemId + "\"");
            if (plan.ContentPath != null) sb.AppendLine("\t\"contentfolder\"\t\t" + Quote(plan.ContentPath));
            if (!string.IsNullOrEmpty(plan.PreviewPath))
                sb.AppendLine("\t\"previewfile\"\t\t" + Quote(plan.PreviewPath));
            if (plan.Includes(UploadFields.Visibility)) sb.AppendLine("\t\"visibility\"\t\t\"" + VisibilityValue(metadata.Visibility) + "\"");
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

        /// <summary>Quotes a KeyValues string; newlines become \n escapes so the VDF stays one value.</summary>
        private static string Quote(string value)
        {
            value ??= "";
            return "\"" + value
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r\n", "\\n")
                .Replace("\n", "\\n")
                .Replace("\r", "\\n") + "\"";
        }

        private static ulong ReadVdfItemId(string path)
        {
            try
            {
                foreach (var line in File.ReadAllLines(path))
                {
                    var match = Regex.Match(line, "\"publishedfileid\"\\s+\"(\\d+)\"");
                    if (match.Success && ulong.TryParse(match.Groups[1].Value, out var id) && id != 0)
                        return id;
                }
            }
            catch
            {
                // The VDF may be locked while SteamCMD is still closing; the workshop log is authoritative.
            }
            return 0;
        }

        private static ulong ParseCreatedItemId(string logPath, long offset)
        {
            var text = ReadNewLogText(logPath, offset);
            var match = Regex.Match(text, @"Create new workshop item .*?:\s*(\d+)\s*\(OK\)");
            return match.Success && ulong.TryParse(match.Groups[1].Value, out var id) ? id : 0;
        }

        private static void ParseWorkshopLog(string logPath, long offset, UploadOutcome outcome, Action<string> log)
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
