using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using FsDirectory = System.IO.Directory;

namespace ProbablyStolenWorkshopUploader.Core
{
    internal sealed class ProjectStore : IProjectStore
    {
        internal const string RecordFolder = ".ps-workshop-uploader";

        internal static XDocument ReadXml(string path)
        {
            using var reader = XmlReader.Create(path, new XmlReaderSettings
                { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2 * 1024 * 1024 });
            return XDocument.Load(reader);
        }

        internal static void RejectLink(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException(Text.T("不支持链接或联接目录：", "Links and junctions are not supported: ") + path);
        }

        internal static void CheckAncestors(string path)
        {
            for (var d = new DirectoryInfo(Path.GetFullPath(path)); d != null; d = d.Parent)
                RejectLink(d.FullName);
        }

        internal static string Inside(string root, string relative)
        {
            if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
                throw new IOException("Expected a relative path: " + relative);
            var full = Path.GetFullPath(Path.Combine(root, relative));
            var prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Path leaves the mod directory: " + relative);
            return full;
        }

        internal static bool IsValidModId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 64 || id[0] == '.') return false;
            foreach (var c in id)
                if (!(c >= 'a' && c <= 'z') && !(c >= 'A' && c <= 'Z') && !(c >= '0' && c <= '9')
                    && c != '_' && c != '-' && c != '.') return false;
            return true;
        }

        // The game's ModLoader.ParseManifestCore reads child elements from the root and never checks
        // the root element name: <Mod>, <manifest> and any other wrapper load identically. Match that,
        // or mods wrapped differently cannot be selected for upload. ID rules (trim, 64 chars, charset)
        // and assembly normalisation follow the same parser.
        internal static LocalMod ReadMod(string directory)
        {
            directory = Path.GetFullPath(directory);
            CheckAncestors(directory);
            var path = Path.Combine(directory, "manifest.xml");
            if (!File.Exists(path))
            {
                var json = ReadJsonMod(directory);
                if (json != null) return json;
                throw new IOException("manifest.xml is missing.");
            }
            RejectLink(path);
            var root = ReadXml(path).Root;
            if (root == null) throw new IOException("manifest.xml has no root element.");
            var id = ((string)root.Element("ID"))?.Trim();
            if (!IsValidModId(id)) throw new IOException("Invalid manifest ID.");
            var assemblies = root.Element("Assemblies")?.Elements("Assembly")
                .Select(x => x.Value.Trim().Replace('\\', '/'))
                .Where(x => x.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray() ?? Array.Empty<string>();
            foreach (var assembly in assemblies)
                if (!File.Exists(Inside(directory, assembly))) throw new IOException("Missing manifest assembly: " + assembly);
            return new LocalMod
            {
                Directory = directory, Id = id,
                Name = ((string)root.Element("Name"))?.Trim() ?? id,
                Author = ((string)root.Element("Author"))?.Trim() ?? "",
                Version = ((string)root.Element("ModVersion"))?.Trim() ?? "",
                Description = ((string)root.Element("Description"))?.Trim() ?? "",
                Assemblies = assemblies
            };
        }

        // Slay the Spire 2 and other Godot-style mods describe themselves with a JSON manifest that
        // sits next to the dll/pck (<Name>.json with id/name/author/version). Accept it as a mod
        // manifest so one build can scan several games.
        //
        // Only the desktop build needs this: the in-game mod targets netstandard2.1, which has no
        // System.Text.Json, and the game it ships with only uses manifest.xml anyway.
#if DESKTOP
        private static LocalMod ReadJsonMod(string directory)
        {
            foreach (var file in FsDirectory.GetFiles(directory, "*.json"))
            {
                try
                {
                    RejectLink(file);
                    using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
                    var root = document.RootElement;
                    if (root.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                    if (!root.TryGetProperty("id", out var idElement) &&
                        !root.TryGetProperty("name", out idElement)) continue;
                    var id = (idElement.ValueKind == System.Text.Json.JsonValueKind.String
                        ? idElement.GetString() : null)?.Trim();
                    if (!IsValidModId(id)) continue;
                    // A real mod manifest lists what the game has to load.
                    var hasPayload = FsDirectory.GetFiles(directory, "*.dll").Length > 0 ||
                                     FsDirectory.GetFiles(directory, "*.pck").Length > 0;
                    if (!hasPayload) continue;
                    string Text2(string name) =>
                        root.TryGetProperty(name, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String
                            ? value.GetString()?.Trim() ?? "" : "";
                    return new LocalMod
                    {
                        Directory = directory, Id = id,
                        Name = Text2("name").Length > 0 ? Text2("name") : id,
                        Author = Text2("author"),
                        Version = Text2("version"),
                        Description = Text2("description"),
                        Assemblies = Array.Empty<string>()
                    };
                }
                catch (Exception) { }
            }
            return null;
        }
#else
        private static LocalMod ReadJsonMod(string directory) => null;
#endif

        // Advisory only: these are the manifest rules the game's ModLoader.ParseManifestCore enforces
        // but this uploader deliberately does not, so a package that the game will reject can still be
        // submitted after the author acknowledges the warning.
        internal static List<string> ManifestWarnings(string directory)
        {
            var warnings = new List<string>();
            try
            {
                var root = ReadXml(Path.Combine(directory, "manifest.xml")).Root;
                if (root == null) return warnings;
                var assembliesElement = root.Element("Assemblies");
                var assemblies = assembliesElement?.Elements("Assembly")
                    .Select(x => x.Value.Trim().Replace('\\', '/'))
                    .Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
                    ?? Array.Empty<string>();
                if (assembliesElement == null)
                    warnings.Add(Text.T("缺少 <Assemblies>，游戏会拒绝加载这个 Mod。",
                        "Missing <Assemblies>; the game will refuse to load this mod."));
                else if (assemblies.Length == 0)
                    warnings.Add(Text.T("<Assemblies> 没有列出任何 DLL，游戏会拒绝加载。",
                        "<Assemblies> lists no DLL; the game will refuse to load it."));
                foreach (var assembly in assemblies)
                    if (assembly.Contains("..") || Path.IsPathRooted(assembly) ||
                        !assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                        warnings.Add(Text.T("程序集路径游戏不接受（只允许相对 .dll）：", "The game rejects this assembly path (relative .dll only): ") + assembly);
                if (root.Element("Capabilities") == null)
                    warnings.Add(Text.T("缺少 <Capabilities>（无权限时也应写 <Capabilities/>），游戏会拒绝加载。",
                        "Missing <Capabilities> (write <Capabilities/> when none are needed); the game will refuse to load it."));
            }
            catch (Exception) { }
            return warnings;
        }

        // Mods are often wrapped in an extra folder (for example ModName\ModName-1.2.3\manifest.xml
        // after extracting an archive, or a download folder with a version suffix). Keep looking
        // inside such wrapper folders instead of checking only the first level.
        private const int MaxScanDepth = 5;
        private static readonly HashSet<string> ScanIgnoredDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            RecordFolder, ".sts2-workshop-uploader", ".git", ".github", ".vs", ".idea", "bin", "obj", "node_modules"
        };

        internal static List<LocalMod> Scan(string root, List<string> errors)
        {
            var found = new List<LocalMod>();
            if (!FsDirectory.Exists(root)) return found;
            CheckAncestors(root);
            foreach (var directory in FsDirectory.GetDirectories(root).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                ScanDirectory(directory, errors, found, 1);
            return found;
        }

        private static void ScanDirectory(string directory, List<string> errors, List<LocalMod> found, int depth)
        {
            try { RejectLink(directory); }
            catch (Exception e)
            {
                errors.Add(Path.GetFileName(directory) + ": " + e.Message);
                return;
            }

            var hasManifest = File.Exists(Path.Combine(directory, "manifest.xml"));
            var hasJson = false;
            if (!hasManifest)
            {
                try { hasJson = FsDirectory.GetFiles(directory, "*.json").Length > 0; }
                catch (Exception) { hasJson = false; }
            }
            if (hasManifest || hasJson)
            {
                try
                {
                    found.Add(ReadMod(directory));
                    // A recognised mod owns everything below it: nested folders are mod content,
                    // not separate mods, so do not walk into them.
                    return;
                }
                catch (Exception e)
                {
                    if (hasManifest)
                    {
                        // A broken manifest.xml still marks an intended mod root; report it and
                        // do not treat its content folders as more mods.
                        errors.Add(Path.GetFileName(directory) + ": " + e.Message);
                        return;
                    }
                    // Loose JSON files are common in wrapper folders; keep looking deeper. But a
                    // directory that also carries a dll/pck looks like an STS2-style mod whose JSON
                    // manifest is broken: say so instead of making it vanish without a trace.
                    try
                    {
                        if (FsDirectory.GetFiles(directory, "*.dll").Length > 0 ||
                            FsDirectory.GetFiles(directory, "*.pck").Length > 0)
                            errors.Add(Path.GetFileName(directory) + ": JSON 清单无法识别（需要含 id 或 name）。");
                    }
                    catch (Exception) { }
                }
            }

            if (depth >= MaxScanDepth) return;
            string[] children;
            try { children = FsDirectory.GetDirectories(directory); }
            catch (Exception e)
            {
                errors.Add(Path.GetFileName(directory) + ": " + e.Message);
                return;
            }
            foreach (var child in children.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(child);
                if (name.StartsWith(".") || ScanIgnoredDirectories.Contains(name)) continue;
                ScanDirectory(child, errors, found, depth + 1);
            }
        }

#if DESKTOP
        /// <summary>
        /// Desktop-only redirect for mods whose folder cannot be written (read-only library,
        /// sandboxed launch, permissions). The game build never defines DESKTOP.
        /// </summary>
        internal static Func<LocalMod, string> RecordRootOverride;
#endif

        private static string Record(LocalMod mod, string name)
        {
#if DESKTOP
            var overrideRoot = RecordRootOverride?.Invoke(mod);
            if (!string.IsNullOrEmpty(overrideRoot))
            {
                FsDirectory.CreateDirectory(overrideRoot);
                CheckAncestors(overrideRoot);
                var redirected = Path.Combine(overrideRoot, name);
                if (File.Exists(redirected)) RejectLink(redirected);
                return redirected;
            }
#endif

            CheckAncestors(mod.Directory);
            var directory = Path.Combine(mod.Directory, RecordFolder);
            if (FsDirectory.Exists(directory)) RejectLink(directory);
            var path = Path.Combine(directory, name);
            if (File.Exists(path)) RejectLink(path);
            return path;
        }

        internal static void AtomicWrite(string path, XDocument document)
        {
            FsDirectory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    document.Save(stream);
                    stream.Flush(true);
                }
                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(temp, path, path + ".bak");
                    }
                    catch (IOException)
                    {
                        ReplaceFallback(temp, path);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        ReplaceFallback(temp, path);
                    }
                    catch (PlatformNotSupportedException)
                    {
                        ReplaceFallback(temp, path);
                    }
                }
                else
                {
                    File.Move(temp, path);
                }
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        // FAT/exFAT, antivirus filters and some network shares reject ReplaceFile. Keep a backup and
        // move the new file into place instead of failing the whole save.
        private static void ReplaceFallback(string temp, string path)
        {
            var backup = path + ".bak";
            if (File.Exists(backup)) File.Delete(backup);
            File.Copy(path, backup, true);
            File.Delete(path);
            File.Move(temp, path);
        }

        public BindingState LoadBinding(LocalMod mod)
        {
            var path = Record(mod, "state.xml");
            if (!File.Exists(path))
            {
                if (File.Exists(path + ".bak")) throw new IOException(Text.T("绑定记录缺失但备份存在，请先恢复 state.xml。", "Binding is missing but a backup exists; restore state.xml first."));
                return new BindingState { ModId = mod.Id };
            }
            var root = ReadXml(path).Root;
            if (root?.Name != "WorkshopBinding") throw new IOException("Invalid binding record.");
            if (root.Element("ItemId") == null || root.Element("CreationPending") == null)
                throw new IOException("Incomplete binding record.");
            var state = new BindingState
            {
                ModId = (string)root.Attribute("modId"), AppId = (uint?)root.Attribute("appId") ?? 0,
                ItemId = (ulong?)root.Element("ItemId") ?? 0,
                CreationPending = (bool?)root.Element("CreationPending") ?? false,
                LastUploadedUtc = (string)root.Element("LastUploadedUtc") ?? "",
                ContentHash = (string)root.Element("ContentHash") ?? ""
            };
            if (state.ModId != mod.Id || state.AppId != UploadSession.AppId)
                throw new IOException(Text.T("绑定记录的 Mod ID 或游戏不匹配。", "Binding belongs to a different mod or game."));
            foreach (var entry in root.Element("LocalDescriptionBaseline")?.Elements("Text") ?? Enumerable.Empty<XElement>())
            {
                var language = (string)entry.Attribute("language");
                if (!UploadMetadata.Languages.Contains(language) || state.PublishedDescriptions.ContainsKey(language))
                    throw new IOException("Invalid or duplicate local description baseline.");
                state.PublishedDescriptions.Add(language, entry.Value);
            }
            var files = root.Element("UploadedFiles");
            if (files != null)
            {
                state.UploadedFiles = files.Elements("File").Select(f => new PackageFile
                {
                    Path = (string)f.Attribute("path"), Hash = (string)f.Attribute("sha256"),
                    Size = (long?)f.Attribute("size") ?? -1
                }).ToList();
                ValidateReceipt(mod, state);
            }
            return state;
        }

        private static void ValidateReceipt(LocalMod mod, BindingState state)
        {
            if (state.UploadedFiles == null) return;
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in state.UploadedFiles)
            {
                if (string.IsNullOrWhiteSpace(file.Path) || file.Path.Contains("\\") ||
                    file.Path.Split('/').Any(p => p == "" || p == "." || p == ".." ||
                        p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ||
                    !paths.Add(file.Path) || file.Size < 0 || file.Hash == null ||
                    file.Hash.Length != 64 || file.Hash.Any(c => !Uri.IsHexDigit(c)))
                    throw new IOException("Invalid uploaded-file receipt.");
                Inside(mod.Directory, file.Path);
            }
            if (state.ItemId == 0 || state.UploadedFiles.Count == 0 ||
                PackageBuilder.Fingerprint(state.UploadedFiles) != state.ContentHash)
                throw new IOException("Uploaded-file receipt does not match its content hash.");
        }

        public void SaveBinding(LocalMod mod, BindingState state)
        {
            if (state.ModId != mod.Id || state.AppId != UploadSession.AppId) throw new IOException("Binding identity mismatch.");
            ValidateReceipt(mod, state);
            AtomicWrite(Record(mod, "state.xml"), new XDocument(new XElement("WorkshopBinding",
                new XAttribute("modId", mod.Id), new XAttribute("appId", state.AppId),
                new XElement("ItemId", state.ItemId), new XElement("CreationPending", state.CreationPending),
                new XElement("LastUploadedUtc", state.LastUploadedUtc), new XElement("ContentHash", state.ContentHash),
                state.ItemId == 0 || state.PublishedDescriptions.Count == 0 ? null : new XElement("LocalDescriptionBaseline",
                    state.PublishedDescriptions.OrderBy(p => p.Key, StringComparer.Ordinal)
                        .Select(p => new XElement("Text", new XAttribute("language", p.Key), p.Value))),
                state.UploadedFiles == null ? null : new XElement("UploadedFiles",
                    state.UploadedFiles.Select(f => new XElement("File", new XAttribute("path", f.Path),
                        new XAttribute("size", f.Size), new XAttribute("sha256", f.Hash)))))));
        }

        public UploadMetadata LoadMetadata(LocalMod mod)        {
            var metadata = new UploadMetadata { Title = mod.Name, Description = mod.Description };
            var path = Record(mod, "upload.xml");
            if (!File.Exists(path))
            {
                if (File.Exists(path + ".bak"))
                    throw new IOException("Upload draft is missing but a backup exists; restore upload.xml first.");
                return metadata;
            }
            var root = ReadXml(path).Root;
            if (root?.Name != "WorkshopUpload") throw new IOException("Invalid upload.xml.");
            metadata.Title = (string)root.Element("Title") ?? metadata.Title;
            metadata.Description = (string)root.Element("Description") ?? metadata.Description;
            metadata.Tags = (string)root.Element("Tags") ?? "";
            metadata.Preview = (string)root.Element("Preview") ?? "";
            metadata.ChangeNote = (string)root.Element("ChangeNote") ?? "";
            metadata.Exclude = (string)root.Element("Exclude") ?? "";
            metadata.Language = (string)root.Element("Language") ?? "english";
            if (!UploadMetadata.Languages.Contains(metadata.Language)) throw new IOException("Invalid draft language.");
            foreach (var item in root.Element("LocalizedTexts")?.Elements("Text") ?? Enumerable.Empty<XElement>())
            {
                var language = (string)item.Attribute("language");
                if (!UploadMetadata.Languages.Contains(language) || metadata.LocalizedTexts.ContainsKey(language))
                    throw new IOException("Invalid or duplicate draft language.");
                metadata.SetLocalizedText(language, (string)item.Element("Title") ?? "",
                    (string)item.Element("Description") ?? "");
            }
            // Legacy fields remain authoritative for the currently selected language.
            metadata.RememberLanguage();
            metadata.IncludeContent = (bool?)root.Element("IncludeContent") ?? true;
            if (!Enum.TryParse((string)root.Element("Visibility") ?? "Private", out metadata.Visibility))
                throw new IOException("Invalid visibility.");
            return metadata;
        }

        public void SaveMetadata(LocalMod mod, UploadMetadata m)
        {
            m = m.Copy();
            AtomicWrite(Record(mod, "upload.xml"), new XDocument(new XElement("WorkshopUpload",
                new XElement("Title", m.Title), new XElement("Description", m.Description),
                new XElement("Tags", m.Tags), new XElement("Preview", m.Preview),
                new XElement("ChangeNote", m.ChangeNote), new XElement("Exclude", m.Exclude),
                new XElement("Language", m.Language), new XElement("Visibility", m.Visibility),
                new XElement("IncludeContent", m.IncludeContent),
                new XElement("LocalizedTexts", m.LocalizedTexts.OrderBy(p => p.Key, StringComparer.Ordinal)
                    .Select(p => new XElement("Text", new XAttribute("language", p.Key),
                        new XElement("Title", p.Value.Title), new XElement("Description", p.Value.Description)))))));
        }
    }
}
