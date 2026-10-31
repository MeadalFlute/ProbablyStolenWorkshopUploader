using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ProbablyStolenWorkshopUploader.Core
{
    internal static class Text
    {
        internal static bool Chinese = true;
        internal static string T(string zh, string en) => Chinese ? zh : en;
    }

    internal sealed class LocalMod
    {
        internal string Directory, Id, Name, Author, Version, Description;
        internal string[] Assemblies;
        internal string Label => Name + "  " + Version;
    }

    internal enum Visibility { Public, FriendsOnly, Private, Unlisted }

    internal sealed class LocalizedUploadText
    {
        internal string Title = "", Description = "";
        internal LocalizedUploadText Copy() => (LocalizedUploadText)MemberwiseClone();
    }

    internal sealed class UploadMetadata
    {
        public string Title = "", Description = "", Tags = "", Preview = "", ChangeNote = "", Exclude = "";
        public string Language = "english";
        public Visibility Visibility = Visibility.Private;
        public bool IncludeContent = true;
        internal string[] TagList => Tags.Split(new[] { ',', ';', '\n', '，' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim()).Where(t => t.Length != 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        private Dictionary<string, LocalizedUploadText> localizedTexts =
            new Dictionary<string, LocalizedUploadText>(StringComparer.Ordinal);
        internal IReadOnlyDictionary<string, LocalizedUploadText> LocalizedTexts => localizedTexts;

        internal void RememberLanguage()
        {
            SetLocalizedText(Language, Title, Description);
        }
        internal void SetLocalizedText(string language, string title, string description)
        {
            if (!Languages.Contains(language)) throw new InvalidOperationException("Invalid Steam language.");
            localizedTexts[language] = new LocalizedUploadText { Title = title ?? "", Description = description ?? "" };
        }
        internal void SwitchLanguage(string language)
        {
            if (!Languages.Contains(language)) throw new InvalidOperationException("Invalid Steam language.");
            RememberLanguage();
            if (!localizedTexts.TryGetValue(language, out var text))
                text = new LocalizedUploadText { Title = Title };   // 新语言继承标题，描述留空
            Language = language;
            Title = text.Title;
            Description = text.Description;
            RememberLanguage();
        }
        internal UploadMetadata Copy()
        {
            var result = (UploadMetadata)MemberwiseClone();
            result.localizedTexts = localizedTexts.ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal);
            result.RememberLanguage();
            return result;
        }
        internal void CopyLocalizedTextsFrom(UploadMetadata other)
        {
            var copy = other.Copy();
            localizedTexts = copy.localizedTexts;
            Title = copy.Title;
            Description = copy.Description;
            Language = copy.Language;
        }

        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(Title) || Encoding.UTF8.GetByteCount(Title) >= 129)
                throw new InvalidOperationException(Text.T("标题不能为空，且须少于 129 个 UTF-8 字节。", "Title is required and must be under 129 UTF-8 bytes."));
            if (Encoding.UTF8.GetByteCount(Description) >= 8000)
                throw new InvalidOperationException(Text.T("描述须少于 8000 个 UTF-8 字节。", "Description must be under 8000 UTF-8 bytes."));
            if (!Enum.IsDefined(typeof(Visibility), Visibility))
                throw new InvalidOperationException("Invalid visibility.");
            if (!Languages.Contains(Language)) throw new InvalidOperationException("Invalid Steam language.");
            if (TagList.Length > 100 || TagList.Any(t => Encoding.UTF8.GetByteCount(t) >= 255))
                throw new InvalidOperationException(Text.T("标签数量或长度超出限制。", "Too many tags or a tag is too long."));
            if (Encoding.UTF8.GetByteCount(ChangeNote) > 8000)
                throw new InvalidOperationException(Text.T("更新说明过长。", "Change note is too long."));
        }

        internal static readonly string[] Languages =
            { "english", "schinese", "tchinese", "japanese", "koreana", "french", "german", "spanish", "russian" };
        internal static string LanguageName(string code) => code switch
        {
            "schinese" => Text.T("简体中文", "Simplified Chinese"),
            "tchinese" => Text.T("繁體中文", "Traditional Chinese"),
            "english" => "English", "japanese" => "日本語",
            // 游戏字体不含韩文；系统字体回退不可用时改用译名，避免出现方块
            "koreana" => SystemFontFallback.CanRenderHangul ? "한국어" : Text.T("韩语", "Korean"),
            "french" => "Français", "german" => "Deutsch", "spanish" => "Español", "russian" => "Русский",
            _ => code
        };
        internal static List<string> Rules(string value) => (value ?? "")
            .Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
    }

    internal sealed class BindingState
    {
        internal string ModId = "", LastUploadedUtc = "", ContentHash = "";
        // 上次成功提交到工坊的描述（按语言）。用于判断“描述没变就不重复上传”。
        internal Dictionary<string, string> PublishedDescriptions = new Dictionary<string, string>();
        internal ulong ItemId;
        internal uint AppId = UploadSession.AppId;
        internal bool CreationPending;
        internal List<PackageFile> UploadedFiles;
        internal BindingState Copy()
        {
            var copy = (BindingState)MemberwiseClone();
            copy.UploadedFiles = UploadedFiles?.Select(f => f.Copy()).ToList();
            copy.PublishedDescriptions = PublishedDescriptions == null
                ? new Dictionary<string, string>()
                : new Dictionary<string, string>(PublishedDescriptions, StringComparer.Ordinal);
            return copy;
        }
    }

    internal sealed class PackageFile
    {
        internal string Path, Hash;
        internal long Size;
        internal bool Changed;
        internal PackageFile Copy() => (PackageFile)MemberwiseClone();
    }

    internal sealed class UploadPlan : IDisposable
    {
        internal LocalMod Mod;
        internal UploadMetadata Metadata;
        internal BindingState Binding;
        internal List<PackageFile> Files = new List<PackageFile>();
        internal List<string> Warnings = new List<string>();
        internal string StageRoot, ContentPath, PreviewPath, PreviewHash, ContentHash;
        internal bool FileComparisonKnown;
        internal int RemovedFiles;
        internal long TotalBytes => Files.Sum(f => f.Size);
        internal bool IsNew => Binding.ItemId == 0;

        /// <summary>本地描述与该语言上次成功上传的一致时为 true，提交时跳过描述字段。</summary>
        internal bool DescriptionUnchanged
            => Binding?.PublishedDescriptions != null
               && Binding.PublishedDescriptions.TryGetValue(Metadata.Language, out var published)
               && published == Metadata.Description;

        internal void RememberPublishedDescription()
        {
            if (Binding == null) return;
            if (Binding.PublishedDescriptions == null)
                Binding.PublishedDescriptions = new Dictionary<string, string>();
            Binding.PublishedDescriptions[Metadata.Language] = Metadata.Description ?? "";
        }
        internal void ValidateStaging()
        {
            if (Metadata.IncludeContent)
            {
                var staged = PackageBuilder.AllStagedFiles(ContentPath).ToArray();
                if (staged.Length != Files.Count)
                    throw new InvalidOperationException(Text.T("暂存包文件数已变化，请重新预览。", "Staging file count changed; rebuild the preview."));
                foreach (var file in Files)
                {
                    var path = System.IO.Path.Combine(ContentPath, file.Path);
                    if (!System.IO.File.Exists(path) || new System.IO.FileInfo(path).Length != file.Size
                        || PackageBuilder.HashFile(path) != file.Hash)
                        throw new InvalidOperationException(Text.T("暂存包已变化，请重新预览。", "Staging changed; rebuild the preview."));
                }
            }
            if (!string.IsNullOrEmpty(PreviewPath))
            {
                PackageBuilder.ValidatePreview(PreviewPath);
                if (PackageBuilder.HashFile(PreviewPath) != PreviewHash)
                    throw new InvalidOperationException(Text.T("暂存封面已变化，请重新预览。", "Staged preview changed; rebuild the preview."));
            }
        }
        public void Dispose()
        {
            if (StageRoot == null) return;
            // StageRoot is only assigned a freshly created GUID directory by PackageBuilder.
            if (System.IO.Directory.Exists(StageRoot)) System.IO.Directory.Delete(StageRoot, true);
            StageRoot = null;
        }
    }

    internal sealed class RemoteItem
    {
        internal ulong Id, Owner;
        internal uint ConsumerApp;
        internal string Title;
        internal string Description;
    }

    internal sealed class RemoteText
    {
        internal string Language, Title, Description;
        // Steam 对没有译文的语言会回退返回英文，这里标记出来以免把英文写进别的语言。
        internal bool Fallback;
    }
    internal sealed class SteamReply
    {
        internal bool Ok, LegalRequired, Uncertain;
        internal string Error = "";
        internal ulong ItemId;
    }

    internal interface IWorkshopBackend
    {
        bool Available { get; }
        ulong CurrentUser { get; }
        void Query(ulong id, Action<RemoteItem, string> done, string language = null);
        void Create(Action<SteamReply> done);
        void Submit(ulong id, UploadPlan plan, Action<SteamReply> done);
        string Progress { get; }
    }

    internal interface IBindingStore
    {
        BindingState LoadBinding(LocalMod mod);
        void SaveBinding(LocalMod mod, BindingState state);
    }
}
