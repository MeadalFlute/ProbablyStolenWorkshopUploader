using System;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    /// <summary>
    /// Persisted application settings. The file is shared with the old WinForms uploader
    /// (<c>settings.json</c> in the same data root), so every legacy field keeps its name and meaning;
    /// studio-only fields are additive and ignored by the old build.
    /// </summary>
    internal sealed class StudioSettings
    {
        public string ModsRoot { get; set; } = "";
        public string GameDir { get; set; } = "";
        public string SteamCmdPath { get; set; } = @"D:\Program\GameProject\tools\steamcmd\steamcmd.exe";
        public string SteamAccount { get; set; } = "";
        public string Proxy { get; set; } = "";
        public string StagingRoot { get; set; } = "";
        public bool UseDirectSteam { get; set; } = true;

        // ---- Studio only ----
        public string Theme { get; set; } = "dark";            // dark | light | system
        public double EditorFontSize { get; set; } = 13.5;
        public int AutoSaveDelayMs { get; set; } = 700;
        public int HistoryLimit { get; set; } = 40;
        public bool AutoFetchRemote { get; set; } = true;
        public bool ShowLineNumbers { get; set; }
        public string LastModId { get; set; } = "";
        public string LastPage { get; set; } = "overview";
        public double WindowWidth { get; set; } = 1440;
        public double WindowHeight { get; set; } = 920;
        public bool WindowMaximized { get; set; }
        public bool ActivityPanelOpen { get; set; }

        // ---- Multi-game (studio only) ----
        /// <summary>Every game this tool can publish for. Empty on first run; Normalize seeds it.</summary>
        public System.Collections.Generic.List<GameProfile> Games { get; set; } =
            new System.Collections.Generic.List<GameProfile>();
        public string ActiveGameId { get; set; } = "";

        [JsonIgnore]
        public static string DataRoot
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

        [JsonIgnore]
        public string EffectiveStagingRoot =>
            string.IsNullOrWhiteSpace(StagingRoot) ? Path.Combine(DataRoot, "staging") : StagingRoot;

        private static string FilePath => Path.Combine(DataRoot, "settings.json");

        internal static StudioSettings Load()
        {
            StudioSettings settings = null;
            try
            {
                if (File.Exists(FilePath))
                    settings = JsonSerializer.Deserialize<StudioSettings>(File.ReadAllText(FilePath));
            }
            catch
            {
                // A broken settings file must not stop the tool.
            }
            settings ??= new StudioSettings();
            settings.Normalize();
            return settings;
        }

        private void Normalize()
        {
            if (string.IsNullOrWhiteSpace(GameDir) || !Directory.Exists(GameDir))
                GameDir = GameLocator.DetectGameDirectory(ModsRoot);
            if (string.IsNullOrWhiteSpace(ModsRoot) || !Directory.Exists(ModsRoot))
                ModsRoot = GameLocator.DetectModsDirectory(GameDir);

            Games ??= new System.Collections.Generic.List<GameProfile>();
            Games.RemoveAll(g => g == null);
            if (Games.Count == 0)
                Games.Add(GameProfile.ProbablyStolen(ModsRoot, GameDir));
            foreach (var game in Games)
            {
                game.Guess();
                if (string.IsNullOrWhiteSpace(game.Id)) game.Id = GameProfile.Slug(game.Name);
            }
            // Duplicate ids would collide on the per-game data folder.
            var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var game in Games)
            {
                var baseId = game.Id;
                var suffix = 2;
                while (!seen.Add(game.Id)) game.Id = baseId + "-" + suffix++;
            }

            var active = Games.Find(g => string.Equals(g.Id, ActiveGameId, StringComparison.OrdinalIgnoreCase));
            if (active == null)
            {
                active = Games.Find(g => g.HasModsRoot) ?? Games[0];
                ActiveGameId = active.Id;
            }
            // The legacy single-game fields stay authoritative for the old WinForms build.
            if (!string.IsNullOrWhiteSpace(active.ModsRoot)) ModsRoot = active.ModsRoot;
            if (!string.IsNullOrWhiteSpace(active.GameDir)) GameDir = active.GameDir;
            if (active.AppId != 0) Core.UploadSession.AppId = active.AppId;
            RecordRedirect.PreferredFolder = active.NewRecordFolder;

            if (string.IsNullOrWhiteSpace(StagingRoot)) StagingRoot = Path.Combine(DataRoot, "staging");
            if (AutoSaveDelayMs < 200) AutoSaveDelayMs = 200;
            if (AutoSaveDelayMs > 5000) AutoSaveDelayMs = 5000;
            if (HistoryLimit < 0) HistoryLimit = 0;
            if (HistoryLimit > 200) HistoryLimit = 200;
            if (EditorFontSize < 10) EditorFontSize = 10;
            if (EditorFontSize > 24) EditorFontSize = 24;
            if (Theme != "light" && Theme != "dark") Theme = "dark";
        }

        /// <summary>The game currently being published.</summary>
        [JsonIgnore]
        internal GameProfile ActiveGame
        {
            get
            {
                var game = Games?.Find(g => string.Equals(g.Id, ActiveGameId, StringComparison.OrdinalIgnoreCase));
                if (game != null) return game;
                game = GameProfile.ProbablyStolen(ModsRoot, GameDir);
                Games ??= new System.Collections.Generic.List<GameProfile>();
                Games.Add(game);
                ActiveGameId = game.Id;
                return game;
            }
        }

        /// <summary>
        /// Makes <paramref name="id"/> the active game and pushes its AppID into the core so every
        /// Workshop call (bind, query, upload) targets the right game.
        /// </summary>
        internal void SetActiveGame(string id)
        {
            ActiveGameId = id ?? "";
            var game = ActiveGame;
            if (!string.IsNullOrWhiteSpace(game.ModsRoot)) ModsRoot = game.ModsRoot;
            if (!string.IsNullOrWhiteSpace(game.GameDir)) GameDir = game.GameDir;
            if (game.AppId != 0) Core.UploadSession.AppId = game.AppId;
            RecordRedirect.PreferredFolder = game.NewRecordFolder;
        }


        /// <summary>
        /// Writes settings atomically. <see cref="File.Replace(string,string,string,bool)"/> fails with
        /// "无法将替换文件移到要被替换的文件" when a second copy of the tool — or an antivirus scan —
        /// holds settings.json, so retry briefly and fall back to an in-place write. A leftover
        /// .tmp file is always cleaned up.
        /// </summary>
        internal void Save()
        {
            string temp = null;
            try
            {
                Directory.CreateDirectory(DataRoot);
                temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                var json = JsonSerializer.Serialize(this, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
                File.WriteAllText(temp, json);
                for (var attempt = 0; ; attempt++)
                {
                    try
                    {
                        if (File.Exists(FilePath)) File.Replace(temp, FilePath, FilePath + ".bak", true);
                        else File.Move(temp, FilePath);
                        temp = null;
                        return;
                    }
                    catch (Exception e) when ((e is IOException || e is UnauthorizedAccessException) && attempt < 4)
                    {
                        System.Threading.Thread.Sleep(80 * (attempt + 1));
                    }
                }
            }
            catch (Exception e)
            {
                // Last resort: overwrite in place. A torn file is worse than none, but the JSON is
                // small and this path only runs when the atomic swap is being blocked.
                try { File.Copy(temp, FilePath, true); StudioLog.Warn("设置已就地覆盖保存（原子替换被占用）：" + e.Message); }
                catch { StudioLog.Warn("保存设置失败：" + e.Message); }
            }
            finally
            {
                try { if (temp != null && File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }

        internal StudioSettings Copy() => (StudioSettings)MemberwiseClone();
    }
}
