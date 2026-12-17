using System;
using System.IO;
using System.Runtime.InteropServices;
using Steamworks;

namespace ProbablyStolenWorkshopUploader.Desktop
{
    /// <summary>
    /// Initialises Steamworks inside the desktop process with the game's AppID. This is the same
    /// "external uploader" flow used by community tools; it is not an official Steamworks partner app,
    /// so it is opt-in and clearly marked experimental in the UI.
    /// </summary>
    internal static class DirectSteam
    {
        internal static bool Initialized { get; private set; }
        internal static string Error { get; private set; } = "";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);

        internal static bool Init(string gameDirectory)
        {
            if (Initialized) return true;
            Error = "";
            try
            {
                var plugins = Path.Combine(gameDirectory, "Probably Stolen_Data", "Plugins", "x86_64");
                if (!Directory.Exists(plugins))
                {
                    Error = "找不到游戏的 Steam 插件目录：" + plugins;
                    return false;
                }

                SetDllDirectory(plugins);
                var appIdFile = Path.Combine(AppContext.BaseDirectory, "steam_appid.txt");
                // Published builds already carry this file. Do not require write access to the install directory.
                try
                {
                    if (!File.Exists(appIdFile)) File.WriteAllText(appIdFile, "4348910");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    AppLog.Write("无法写入 Steam App ID 文件，尝试使用进程的 SteamAppId：" + e.Message);
                }
                Environment.SetEnvironmentVariable("SteamAppId", "4348910");
                Initialized = SteamAPI.Init();
                if (!Initialized)
                    Error = "SteamAPI.Init 失败：请确认 Steam 正在运行、已登录，并且这个账号拥有《深空当铺》。";
                return Initialized;
            }
            catch (Exception e)
            {
                Error = e.Message;
                return false;
            }
        }

        internal static void Pump()
        {
            if (Initialized)
            {
                try { SteamAPI.RunCallbacks(); }
                catch { }
            }
        }

        internal static void Shutdown()
        {
            if (!Initialized) return;
            try { SteamAPI.Shutdown(); }
            catch { }
            Initialized = false;
        }
    }
}
