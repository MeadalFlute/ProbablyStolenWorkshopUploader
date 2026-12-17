using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProbablyStolenWorkshopUploader.Core;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    /// <summary>
    /// One game this tool can publish for: where its mods live and which Workshop it belongs to.
    /// A single installation can hold several profiles (Probably Stolen, Slay the Spire 2, …).
    /// </summary>
    internal sealed class GameProfile
    {
        /// <summary>Stable key used for per-game data folders and the active-game setting.</summary>
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public uint AppId { get; set; }
        public string ModsRoot { get; set; } = "";
        public string GameDir { get; set; } = "";

        /// <summary>auto | ps | sts2 — which record format new projects use.</summary>
        public string Format { get; set; } = "auto";

        public GameProfile Copy() => (GameProfile)MemberwiseClone();

        internal bool HasModsRoot => !string.IsNullOrWhiteSpace(ModsRoot) && Directory.Exists(ModsRoot);

        /// <summary>Folder name for records this app creates for a mod in this game.</summary>
        internal string NewRecordFolder => string.Equals(Format, "sts2", StringComparison.OrdinalIgnoreCase)
            ? Sts2ProjectStore.RecordFolder
            : ProjectStore.RecordFolder;

        internal static string Slug(string value)
        {
            var builder = new System.Text.StringBuilder();
            foreach (var c in (value ?? "").ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(c)) builder.Append(c);
                else if (builder.Length > 0 && builder[^1] != '-') builder.Append('-');
            }
            var slug = builder.ToString().Trim('-');
            return slug.Length == 0 ? "game" : slug;
        }

        /// <summary>
        /// Fills in whatever the user left blank: name from the folder, AppID and format from the
        /// files that are actually on disk.
        /// </summary>
        internal void Guess()
        {
            if (string.IsNullOrWhiteSpace(GameDir) && !string.IsNullOrWhiteSpace(ModsRoot))
                GameDir = GameLocator.DetectGameDirectory(ModsRoot);
            if (string.IsNullOrWhiteSpace(ModsRoot) && !string.IsNullOrWhiteSpace(GameDir))
                ModsRoot = GameLocator.DetectModsDirectory(GameDir);
            // Normalise separators so `E:/a//b` and `E://a//b` behave identically downstream.
            ModsRoot = Normalize(ModsRoot);
            GameDir = Normalize(GameDir);
            if (string.IsNullOrWhiteSpace(Name))
                Name = string.IsNullOrWhiteSpace(GameDir)
                    ? (string.IsNullOrWhiteSpace(ModsRoot) ? "未命名游戏" : new DirectoryInfo(ModsRoot).Name)
                    : new DirectoryInfo(GameDir).Name;
            if (string.IsNullOrWhiteSpace(Id)) Id = Slug(Name);

            var appId = GameLocator.DetectAppId(GameDir);
            if (AppId == 0 && appId != 0) AppId = appId;
            if (string.IsNullOrWhiteSpace(Format) || Format == "auto")
                Format = LooksLikeSts2(ModsRoot) ? "sts2" : "auto";
        }

        internal static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return path ?? "";
            try { return Path.GetFullPath(path.Trim().Trim('"')); }
            catch (Exception) { return path.Trim(); }
        }

        internal static bool LooksLikeSts2(string modsRoot)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(modsRoot) || !Directory.Exists(modsRoot)) return false;
                foreach (var directory in Directory.GetDirectories(modsRoot))
                {
                    if (Directory.Exists(Path.Combine(directory, Sts2ProjectStore.RecordFolder))) return true;
                    if (File.Exists(Path.Combine(directory, "manifest.xml"))) continue;
                    if (Directory.GetFiles(directory, "*.pck").Length > 0) return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        internal static GameProfile ProbablyStolen(string modsRoot, string gameDir)
        {
            var profile = new GameProfile
            {
                Id = "probably-stolen",
                Name = "Probably Stolen",
                AppId = 4348910,
                ModsRoot = modsRoot ?? "",
                GameDir = gameDir ?? "",
                Format = "auto"
            };
            return profile;
        }

        internal static List<string> KnownFormats => new List<string> { "auto", "ps", "sts2" };
    }
}
