using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Steamworks;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    internal static class DirectSteam
    {
        internal static bool Initialized { get; private set; }
        internal static string Error { get; private set; } = "";
        private static nint steamNative;

        internal static bool Init(uint appId, string staging)
        {
            if (Initialized) return SteamUtils.GetAppID().m_AppId == appId;
            Error = "";
            try
            {
                if (steamNative == 0)
                {
                    // Both halves of Steamworks must come from the same SDK. A selected game's
                    // DLL may expose a different UGC interface than our managed assembly.
                    var path = Path.Combine(AppContext.BaseDirectory, "steam_api64.dll");
                    var handle = NativeLibrary.Load(path);
                    try
                    {
                        NativeLibrary.SetDllImportResolver(typeof(SteamAPI).Assembly, (name, _, _) =>
                            name is "steam_api64" or "steam_api64.dll" ? handle : 0);
                    }
                    catch
                    {
                        NativeLibrary.Free(handle);
                        throw;
                    }
                    steamNative = handle;
                }

                var appIdText = appId.ToString(CultureInfo.InvariantCulture);
                var context = Path.Combine(staging, "steam-context", appIdText);
                Directory.CreateDirectory(context);
                var appIdFile = Path.Combine(context, "steam_appid.txt");
                if (!File.Exists(appIdFile) || File.ReadAllText(appIdFile).Trim() != appIdText)
                    File.WriteAllText(appIdFile, appIdText);

                // Steam also looks in the working directory for AppID. Keep the context private
                // to this app ID, and restore the caller's directory and environment after init.
                var previousDirectory = Environment.CurrentDirectory;
                var previousAppId = Environment.GetEnvironmentVariable("SteamAppId");
                var previousGameId = Environment.GetEnvironmentVariable("SteamGameId");
                ESteamAPIInitResult result;
                string detail;
                try
                {
                    Environment.CurrentDirectory = context;
                    Environment.SetEnvironmentVariable("SteamAppId", appIdText);
                    Environment.SetEnvironmentVariable("SteamGameId", appIdText);
                    result = SteamAPI.InitEx(out detail);
                }
                finally
                {
                    Environment.CurrentDirectory = previousDirectory;
                    Environment.SetEnvironmentVariable("SteamAppId", previousAppId);
                    Environment.SetEnvironmentVariable("SteamGameId", previousGameId);
                }

                Initialized = (int)result == 0;
                if (!Initialized)
                {
                    Error = $"Steam 初始化失败（AppID {appId}，{result}）：{detail}";
                    if (EnvironmentProbe.IntegrityLevel() is "Low" or "Untrusted")
                        Error += "\n当前程序处于受限环境。请从资源管理器启动 Studio，并用同一 Windows 用户启动 Steam。";
                    return false;
                }
                var actualApp = SteamUtils.GetAppID().m_AppId;
                if (actualApp == appId) return true;
                Shutdown();
                Error = $"Steam 连接到了 AppID {actualApp}，应为 {appId}。请重启 Studio 后重试。";
                return false;
            }
            catch (Exception e)
            {
                Shutdown();
                Error = "无法连接 Steam：" + e.Message;
                return false;
            }
        }

        internal static void Pump()
        {
            if (!Initialized) return;
            try { SteamAPI.RunCallbacks(); }
            catch (Exception e) { StudioLog.Warn("Steam 回调失败：" + e.Message); }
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
