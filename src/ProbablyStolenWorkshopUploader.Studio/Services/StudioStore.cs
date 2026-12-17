using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ProbablyStolenWorkshopUploader.Core;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    internal sealed class TextSnapshot
    {
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public TextSnapshot Copy() => new TextSnapshot { Title = Title ?? "", Description = Description ?? "" };
    }

    /// <summary>Everything that was actually submitted in the last successful publish.</summary>
    internal sealed class UploadSnapshot
    {
        public string Utc { get; set; } = "";
        public ulong ItemId { get; set; }
        public Dictionary<string, TextSnapshot> Languages { get; set; } =
            new Dictionary<string, TextSnapshot>(StringComparer.Ordinal);
        public string Tags { get; set; } = "";
        public string Visibility { get; set; } = "";
        public string CoverHash { get; set; } = "";
        public string ChangeNote { get; set; } = "";
        public string ContentHash { get; set; } = "";

        internal TextSnapshot Language(string code)
        {
            if (Languages == null) Languages = new Dictionary<string, TextSnapshot>(StringComparer.Ordinal);
            if (!Languages.TryGetValue(code, out var value)) Languages[code] = value = new TextSnapshot();
            return value;
        }
    }

    /// <summary>What the Workshop looked like the last time we read it. Used to detect remote edits.</summary>
    internal sealed class RemoteSnapshot
    {
        public string FetchedUtc { get; set; } = "";
        public ulong ItemId { get; set; }
        public int Visibility { get; set; } = -1;
        /// <summary>Comma separated tags as Steam reported them.</summary>
        public string Tags { get; set; } = "";
        public string PreviewUrl { get; set; } = "";
        /// <summary>True when Tags/Visibility/PreviewUrl were captured by this version of the app.</summary>
        public bool Meta { get; set; }
        public Dictionary<string, TextSnapshot> Languages { get; set; } =
            new Dictionary<string, TextSnapshot>(StringComparer.Ordinal);

        internal TextSnapshot Language(string code)
        {
            if (Languages == null) Languages = new Dictionary<string, TextSnapshot>(StringComparer.Ordinal);
            if (!Languages.TryGetValue(code, out var value)) Languages[code] = value = new TextSnapshot();
            return value;
        }
    }

    internal sealed class StudioState
    {
        public int Version { get; set; } = 1;
        public UploadSnapshot LastUploaded { get; set; }
        public RemoteSnapshot Remote { get; set; }
        public string ActiveLanguage { get; set; } = "";
        public string ActivePage { get; set; } = "";
        /// <summary>Files the author explicitly removed from the package (relative paths).</summary>
        public List<string> ManualExcludes { get; set; } = new List<string>();
        /// <summary>Set once the user explicitly reviewed an unknown baseline.</summary>
        public bool BaselineAcknowledged { get; set; }
    }

    internal static class StudioStore
    {
        private const string FileName = "studio.json";

        private static string PathFor(LocalMod mod) =>
            Path.Combine(RecordRedirect.RecordDirectory(mod), FileName);

        internal static StudioState Load(LocalMod mod)
        {
            var path = PathFor(mod);
            try
            {
                if (!File.Exists(path)) return new StudioState();
                var state = JsonSerializer.Deserialize<StudioState>(File.ReadAllText(path));
                return state ?? new StudioState();
            }
            catch (Exception e)
            {
                StudioLog.Warn("读取 studio.json 失败（" + Path.GetFileName(mod.Directory) + "）：" + e.Message);
                return new StudioState();
            }
        }

        internal static void Save(LocalMod mod, StudioState state)
        {
            var path = PathFor(mod);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(state, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                }));
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak", true);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        // ---------------------------------------------------------------- history
        internal static string HistoryDirectory(LocalMod mod) =>
            Path.Combine(RecordRedirect.RecordDirectory(mod), "history");

        /// <summary>Stores a copy of upload.xml when its content differs from the newest snapshot.</summary>
        internal static void SnapshotDraft(LocalMod mod, string xml, int limit)
        {
            if (limit <= 0 || string.IsNullOrEmpty(xml)) return;
            try
            {
                var directory = HistoryDirectory(mod);
                Directory.CreateDirectory(directory);
                var hash = Hash(xml);
                var newest = Directory.GetFiles(directory, "upload-*.xml")
                    .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                if (newest != null && Hash(File.ReadAllText(newest)) == hash) return;
                var name = "upload-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".xml";
                File.WriteAllText(Path.Combine(directory, name), xml, new UTF8Encoding(false));
                Prune(directory, limit);
            }
            catch (Exception e)
            {
                StudioLog.Warn("写入历史快照失败：" + e.Message);
            }
        }

        internal static List<string> HistoryFiles(LocalMod mod)
        {
            try
            {
                var directory = HistoryDirectory(mod);
                if (!Directory.Exists(directory)) return new List<string>();
                return Directory.GetFiles(directory, "upload-*.xml")
                    .OrderByDescending(File.GetLastWriteTimeUtc).ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        private static void Prune(string directory, int limit)
        {
            var files = Directory.GetFiles(directory, "upload-*.xml")
                .OrderByDescending(File.GetLastWriteTimeUtc).Skip(limit).ToList();
            foreach (var file in files)
            {
                try { File.Delete(file); } catch { }
            }
        }

        private static string Hash(string text)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "");
        }
    }
}
