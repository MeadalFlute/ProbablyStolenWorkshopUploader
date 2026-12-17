using System;
using System.IO;
using System.Text.Json;

namespace ProbablyStolenWorkshopUploader.Desktop
{
    internal sealed class AppSettings
    {
        public string ModsRoot { get; set; } =
            @"E:\SteamLibrary\steamapps\common\Probably Stolen\Mods";

        /// <summary>Game install folder used to load steam_api64.dll for the direct Steam mode.</summary>
        public string GameDir { get; set; } =
            @"E:\SteamLibrary\steamapps\common\Probably Stolen";

        public string SteamCmdPath { get; set; } =
            @"D:\Program\GameProject\tools\steamcmd\steamcmd.exe";

        /// <summary>Steam login name only. Passwords and Steam Guard codes are typed into the SteamCMD console.</summary>
        public string SteamAccount { get; set; } = "";

        /// <summary>Optional proxy exported to the SteamCMD process (HTTP_PROXY / HTTPS_PROXY).</summary>
        public string Proxy { get; set; } = "";

        public string StagingRoot { get; set; } = Path.Combine(DataRoot, "staging");

        /// <summary>Experimental: initialise Steamworks with the game's AppID instead of launching SteamCMD.</summary>
        public bool UseDirectSteam { get; set; } = true;

        /// <summary>PSWU_DATA_ROOT relocates settings/staging (portable use and headless tests).</summary>
        internal static string DataRoot
        {
            get
            {
                var custom = Environment.GetEnvironmentVariable("PSWU_DATA_ROOT");
                if (!string.IsNullOrWhiteSpace(custom)) return Path.GetFullPath(custom);
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ProbablyStolenWorkshopUploaderDesktop");
            }
        }

        private static string FilePath => Path.Combine(DataRoot, "settings.json");

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
            }
            catch
            {
                // A broken settings file must not stop the tool; fall back to defaults.
            }
            return new AppSettings();
        }

        public void Save()
        {
            Directory.CreateDirectory(DataRoot);
            File.WriteAllText(FilePath,
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }

        public AppSettings Copy() => new AppSettings
        {
            ModsRoot = ModsRoot,
            GameDir = GameDir,
            SteamCmdPath = SteamCmdPath,
            SteamAccount = SteamAccount,
            Proxy = Proxy,
            StagingRoot = StagingRoot,
            UseDirectSteam = UseDirectSteam
        };
    }
}
