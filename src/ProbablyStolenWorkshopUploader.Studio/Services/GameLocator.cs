using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    /// <summary>Locates the game and its Mods folder without asking the user to browse first.</summary>
    internal static class GameLocator
    {
        internal const string GameFolderName = "Probably Stolen";
        internal const string ModsFolderName = "Mods";

        internal static string DetectGameDirectory(string modsRootHint)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(modsRootHint))
            {
                var trimmed = Trim(modsRootHint);
                if (Path.GetFileName(trimmed).Equals(ModsFolderName, StringComparison.OrdinalIgnoreCase))
                {
                    var parent = Directory.GetParent(trimmed)?.FullName;
                    if (parent != null) candidates.Add(parent);
                }
                candidates.Add(trimmed);
            }

            foreach (var library in SteamLibraries())
                candidates.Add(Path.Combine(library, "steamapps", "common", GameFolderName));

            candidates.Add(@"C:\Program Files (x86)\Steam\steamapps\common\" + GameFolderName);
            candidates.Add(@"D:\SteamLibrary\steamapps\common\" + GameFolderName);
            candidates.Add(@"E:\SteamLibrary\steamapps\common\" + GameFolderName);

            return candidates.FirstOrDefault(IsGameDirectory) ?? "";
        }

        internal static string DetectModsDirectory(string gameDirectory)
        {
            if (!string.IsNullOrWhiteSpace(gameDirectory))
            {
                var mods = Path.Combine(Trim(gameDirectory), ModsFolderName);
                if (Directory.Exists(mods)) return mods;
            }
            foreach (var library in SteamLibraries())
            {
                var mods = Path.Combine(library, "steamapps", "common", GameFolderName, ModsFolderName);
                if (Directory.Exists(mods)) return mods;
            }
            return string.IsNullOrWhiteSpace(gameDirectory) ? "" : Path.Combine(Trim(gameDirectory), ModsFolderName);
        }

        internal static bool IsGameDirectory(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                return Directory.Exists(Path.Combine(Trim(path), "Probably Stolen_Data"));
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Best-effort AppID for an arbitrary game folder: the game's own steam_appid.txt, or the
        /// matching appmanifest_*.acf in the same library. Returns 0 when it cannot tell.
        /// </summary>
        internal static uint DetectAppId(string gameDirectory)
        {
            if (string.IsNullOrWhiteSpace(gameDirectory)) return 0;
            try
            {
                var directory = Trim(gameDirectory);
                var appIdFile = Path.Combine(directory, "steam_appid.txt");
                if (File.Exists(appIdFile) &&
                    uint.TryParse(File.ReadAllText(appIdFile).Trim(), out var fromFile) && fromFile != 0)
                    return fromFile;

                var folder = Path.GetFileName(directory);
                var steamApps = Directory.GetParent(directory)?.FullName;   // …\steamapps\common
                if (steamApps == null) return 0;
                var library = Directory.GetParent(steamApps)?.FullName;     // …\<library>
                if (library == null) return 0;
                foreach (var manifest in Directory.GetFiles(steamApps, "appmanifest_*.acf"))
                {
                    string text;
                    try { text = File.ReadAllText(manifest); }
                    catch { continue; }
                    var installDir = Regex.Match(text, "\"installdir\"\\s*\"([^\"]+)\"");
                    if (!installDir.Success) continue;
                    if (!string.Equals(installDir.Groups[1].Value, folder, StringComparison.OrdinalIgnoreCase)) continue;
                    var name = Path.GetFileNameWithoutExtension(manifest);
                    if (uint.TryParse(name.Replace("appmanifest_", ""), out var id)) return id;
                }
            }
            catch (Exception) { }
            return 0;
        }

        internal static IEnumerable<string> SteamLibraries()
        {
            var roots = new List<string>();
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                var steamPath = key?.GetValue("SteamPath") as string;
                if (!string.IsNullOrWhiteSpace(steamPath)) roots.Add(steamPath.Replace('/', '\\'));
            }
            catch { }
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
                var install = key?.GetValue("InstallPath") as string;
                if (!string.IsNullOrWhiteSpace(install)) roots.Add(install.Replace('/', '\\'));
            }
            catch { }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots)
            {
                if (!seen.Add(root)) continue;
                yield return root;
                var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
                if (!File.Exists(vdf)) continue;
                string text;
                try { text = File.ReadAllText(vdf); }
                catch { continue; }
                foreach (Match match in Regex.Matches(text, "\"path\"\\s*\"([^\"]+)\""))
                {
                    var library = match.Groups[1].Value.Replace(@"\\", @"\");
                    if (Directory.Exists(library) && seen.Add(library)) yield return library;
                }
            }
        }

        private static string Trim(string path) =>
            (path ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}
