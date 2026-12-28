using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    /// <summary>
    /// Opens a web page in the user's default browser. Two Windows traps are handled here:
    /// a Low-integrity / restricted session has no working shell handler, and an elevated process
    /// (or a leftover elevated Edge instance) makes Edge show the "existing instance is running
    /// with elevated privileges" prompt, whose own restart button often does nothing.
    /// </summary>
    internal static class UrlLauncher
    {
        private const uint ProcessQueryLimitedInformation = 0x1000;
        private const uint TokenQuery = 0x0008;
        private const int TokenElevation = 20;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int returned);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        /// <summary>
        /// Returns the canonical absolute form of an http(s) URL. Everything handed to a command
        /// line must go through this: the raw string may still contain quotes or spaces that
        /// Uri.TryCreate accepts but that would break the quoting of explorer / rundll32 / cmd.
        /// </summary>
        internal static string NormalizeWebUrl(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                ? uri.AbsoluteUri
                : null;

        internal static bool IsWebUrl(string url) => NormalizeWebUrl(url) != null;

        /// <summary>Returns "" on success, otherwise every failed attempt.</summary>
        internal static string Open(string url)
        {
            var target = NormalizeWebUrl(url);
            if (target == null) return "不是有效的网页地址：" + (url ?? "");
            url = target;
            var errors = new List<string>();
            var command = DefaultBrowserCommand(url);
            var browserExe = command?.FileName ?? "";
            var isEdge = Path.GetFileName(browserExe).Equals("msedge.exe", StringComparison.OrdinalIgnoreCase);

            // 1. Edge refuses to join an existing elevated instance from a normal process and its
            //    own "restart with normal privileges" prompt can silently do nothing. Give Edge an
            //    app-owned profile directory in that case so the page opens in a fresh instance.
            if (isEdge && File.Exists(browserExe) && HasElevatedProcess("msedge"))
            {
                try
                {
                    var profile = Path.Combine(StudioSettings.DataRoot, "edge-profile");
                    Directory.CreateDirectory(profile);
                    var arguments = "--user-data-dir=\"" + profile + "\" --no-first-run --no-default-browser-check \"" +
                                    url.Replace("\"", "") + "\"";
                    Process.Start(new ProcessStartInfo(browserExe, arguments) { UseShellExecute = false });
                    StudioLog.Info("检测到以管理员权限运行的 Edge，已用独立配置目录打开链接：" + url);
                    return "";
                }
                catch (Exception e)
                {
                    errors.Add("用独立配置目录打开 Edge 失败：" + e.Message);
                }
            }

            // 2. An elevated app must never ShellExecute the URL itself: Windows would start the
            //    browser elevated, which is exactly what leaves Edge stuck in that state. Ask the
            //    desktop shell (medium integrity) to open it instead.
            if (EnvironmentProbe.IsElevated())
            {
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + url + "\"") { UseShellExecute = false });
                    StudioLog.Info("当前进程为管理员权限，已通过桌面外壳打开链接：" + url);
                    return "";
                }
                catch (Exception e)
                {
                    errors.Add("通过桌面外壳打开失败：" + e.Message);
                }
            }

            // 3. The normal ShellExecute route (honours the user's default browser).
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                return "";
            }
            catch (Exception e)
            {
                errors.Add("默认方式失败：" + e.Message);
                StudioLog.Warn("打开链接的默认方式失败（" + url + "）：" + e.Message);
            }

            // 4. Launch the registered default browser directly, bypassing ShellExecute.
            try
            {
                if (command != null && File.Exists(command.Value.FileName))
                {
                    Process.Start(new ProcessStartInfo(command.Value.FileName, command.Value.Arguments)
                    {
                        UseShellExecute = false
                    });
                    StudioLog.Info("已直接调用默认浏览器打开链接：" + url);
                    return "";
                }
                if (command != null)
                    errors.Add("默认浏览器不存在：" + command.Value.FileName);
            }
            catch (Exception e)
            {
                errors.Add("直接调用默认浏览器失败：" + e.Message);
            }

            // 5. Let the shell's own helper handle the URL.
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + url + "\"") { UseShellExecute = true });
                return "";
            }
            catch (Exception e)
            {
                errors.Add("explorer 打开失败：" + e.Message);
            }

            // 6. Classic protocol handler (also avoids ShellExecute).
            try
            {
                Process.Start(new ProcessStartInfo("rundll32.exe", "url.dll,FileProtocolHandler \"" + url + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                return "";
            }
            catch (Exception e)
            {
                errors.Add("rundll32 打开失败：" + e.Message);
            }

            // 7. Last resort: cmd's start command.
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe", "/c start \"\" \"" + url + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                return "";
            }
            catch (Exception e)
            {
                errors.Add("cmd start 打开失败：" + e.Message);
            }

            var detail = string.Join("；", errors);
            StudioLog.Warn("打开链接失败（" + url + "）：" + detail);
            return detail;
        }

        /// <summary>
        /// True when any process with this name is elevated — or its token cannot be queried from
        /// this (medium integrity) process. Windows denies TOKEN_QUERY on a high-integrity process,
        /// so treating an unreadable live token as elevated is what catches the Edge dialog when
        /// the tool itself is not running as administrator.
        /// </summary>
        private static bool HasElevatedProcess(string processName)
        {
            Process[] processes;
            try { processes = Process.GetProcessesByName(processName); }
            catch { return false; }
            try
            {
                foreach (var process in processes)
                {
                    try
                    {
                        if (IsProcessElevated(process.Id)) return true;
                    }
                    catch { }
                }
                return false;
            }
            finally
            {
                foreach (var process in processes) process.Dispose();
            }
        }

        private static bool IsProcessElevated(int processId)
        {
            var process = IntPtr.Zero;
            var token = IntPtr.Zero;
            var buffer = IntPtr.Zero;
            try
            {
                process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
                if (process == IntPtr.Zero) return false;
                if (!OpenProcessToken(process, TokenQuery, out token) || token == IntPtr.Zero)
                {
                    // Access denied (5) means the other process has a higher integrity token.
                    return Marshal.GetLastWin32Error() == 5;
                }
                buffer = Marshal.AllocHGlobal(sizeof(int));
                if (!GetTokenInformation(token, TokenElevation, buffer, sizeof(int), out _))
                    return Marshal.GetLastWin32Error() == 5;
                return Marshal.ReadInt32(buffer) != 0;
            }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                if (token != IntPtr.Zero) CloseHandle(token);
                if (process != IntPtr.Zero) CloseHandle(process);
            }
        }

        private static (string FileName, string Arguments)? DefaultBrowserCommand(string url)
        {
            var progId = DefaultProgId("https") ?? DefaultProgId("http");
            if (string.IsNullOrWhiteSpace(progId)) return null;
            string raw;
            try
            {
                using var key = Registry.ClassesRoot.OpenSubKey(progId + @"\shell\open\command");
                raw = key?.GetValue(null) as string;
            }
            catch
            {
                return null;
            }
            if (string.IsNullOrWhiteSpace(raw)) return null;
            return ParseCommand(Environment.ExpandEnvironmentVariables(raw.Trim()), url);
        }

        /// <summary>Parses a Windows shell open command (with %1 / %L URL placeholder).</summary>
        internal static (string FileName, string Arguments)? ParseCommand(string raw, string url)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            raw = raw.Trim();

            string exe, rest;
            if (raw.StartsWith("\"", StringComparison.Ordinal))
            {
                var end = raw.IndexOf('"', 1);
                if (end < 0) return null;
                exe = raw.Substring(1, end - 1);
                rest = raw.Substring(end + 1).Trim();
            }
            else
            {
                var space = raw.IndexOf(' ');
                exe = space < 0 ? raw : raw.Substring(0, space);
                rest = space < 0 ? "" : raw.Substring(space + 1).Trim();
            }
            if (string.IsNullOrWhiteSpace(exe)) return null;

            var quoted = "\"" + url.Replace("\"", "") + "\"";
            string arguments;
            if (rest.Contains("%1")) arguments = rest.Replace("%1", quoted);
            else if (rest.Contains("%L")) arguments = rest.Replace("%L", quoted);
            else if (rest.Contains("%l")) arguments = rest.Replace("%l", quoted);
            else arguments = (rest + " " + quoted).Trim();
            return (exe, arguments);
        }

        private static string DefaultProgId(string scheme)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\" + scheme + @"\UserChoice");
                return key?.GetValue("ProgId") as string;
            }
            catch
            {
                return null;
            }
        }
    }
}
