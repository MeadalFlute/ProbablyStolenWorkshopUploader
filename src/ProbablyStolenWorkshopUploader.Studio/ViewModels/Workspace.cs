using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ProbablyStolenWorkshopUploader.Core;
using ProbablyStolenWorkshopUploader.Studio.Services;

namespace ProbablyStolenWorkshopUploader.Studio.ViewModels
{
    internal enum FieldKey { Title, Description, ChangeNote, Tags, Visibility, Cover, Content }

    public sealed class FieldChange : ObservableObject
    {
        private bool selected;
        private bool enabled = true;
        private string statusText;
        private string tone;
        private string summary;
        private string hint;

        internal FieldKey Key { get; set; }
        internal string Language { get; set; } = "";
        internal Action<bool> OnSelection { get; set; }

        public string Label { get; set; }
        public string Summary { get => summary; set => Set(ref summary, value); }
        public string StatusText { get => statusText; set => Set(ref statusText, value); }
        public string Tone { get => tone; set => Set(ref tone, value); }
        public string Hint { get => hint; set => Set(ref hint, value); }
        public bool IsEnabled { get => enabled; set => Set(ref enabled, value); }
        public bool IsSelected
        {
            get => selected;
            set
            {
                if (selected == value) return;
                if (!enabled) value = false;
                selected = value;
                Raise();
                OnSelection?.Invoke(value);
            }
        }

        /// <summary>Jumps to the page where this field is edited.</summary>
        public System.Windows.Input.ICommand OpenCommand { get; set; }
    }

    public sealed class LanguageItem : ObservableObject
    {
        private bool isActive;
        private string badge;
        private string tone;
        private int bytes;

        public string Code { get; set; }
        public string Name { get; set; }
        public bool IsActive { get => isActive; set => Set(ref isActive, value); }
        public string Badge { get => badge; set => Set(ref badge, value); }
        public string Tone { get => tone; set => Set(ref tone, value); }
        public int Bytes { get => bytes; set => Set(ref bytes, value); }
        public bool HasContent => bytes > 0;
        internal bool RemoteNewer { get; set; }
        internal bool LocallyChanged { get; set; }
    }

    public sealed class FileRow : ObservableObject
    {
        private bool included;
        private string statusText;
        private string tone;

        internal string Path { get; set; }
        internal long Size { get; set; }
        internal bool Required { get; set; }
        internal bool Changed { get; set; }
        internal bool Removed { get; set; }
        internal bool ExcludedByPattern { get; set; }
        internal Func<FileRow, bool, bool> OnToggle { get; set; }

        public string Name => System.IO.Path.GetFileName(Path);
        public string Directory
        {
            get
            {
                var dir = System.IO.Path.GetDirectoryName(Path)?.Replace('\\', '/') ?? "";
                return dir.Length == 0 ? "根目录" : dir;
            }
        }
        public string SizeText => Size >= 1048576
            ? (Size / 1048576d).ToString("0.00") + " MB"
            : Size >= 1024 ? (Size / 1024d).ToString("0.0") + " KB" : Size + " B";
        public string StatusText { get => statusText; set => Set(ref statusText, value); }
        public string Tone { get => tone; set => Set(ref tone, value); }
        public bool IsIncluded { get => included; set { if (included == value) return; included = value; Raise(); OnToggle?.Invoke(this, value); } }
        public bool CanToggle => !Required && !Removed;
    }

    internal sealed class PublishRequest
    {
        internal UploadPlan Plan;
        internal UploadFields Fields;
        internal bool ViaSteamCmd;
        internal bool NeedsRemoteAck;
        internal string RemoteAckMessage = "";
        internal List<string> Warnings = new List<string>();
        internal string Summary = "";
    }

    internal sealed class RemoteSyncResult
    {
        internal bool Ok;
        internal string Message = "";
        internal int Fetched;
        internal int Changed;
        internal int SkippedFallback;
        internal List<string> ChangedLanguages = new List<string>();
        internal List<string> FallbackLanguages = new List<string>();
    }

    internal sealed class PublishResult
    {
        internal bool Success;
        internal bool Uncertain;
        internal bool LegalRequired;
        internal ulong ItemId;
        internal string Message = "";
    }

    /// <summary>
    /// One mod's editable state: draft, binding, baseline, staged plan and the auto-save loop.
    /// Everything here runs on the UI thread except explicit background file work.
    /// </summary>
    public sealed class Workspace : ObservableObject
    {
        private IProjectStore store = new ProjectStore();

        /// <summary>
        /// Picks the record format that already lives in this mod folder, so a project created by
        /// another uploader is read and updated in place instead of being duplicated.
        /// </summary>
        private static IProjectStore ForMod(LocalMod mod) => RecordRedirect.StoreFor(mod);
        private readonly StudioSettings settings;
        private readonly SteamService steam;
        private readonly DispatcherTimer saveTimer;
        private readonly DispatcherTimer planTimer;
        private readonly SemaphoreSlim saveGate = new SemaphoreSlim(1, 1);
        private readonly Dictionary<string, bool> selectionOverrides = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly HashSet<string> remoteNewerLanguages = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, RemoteItemInfo> freshRemote = new Dictionary<string, RemoteItemInfo>(StringComparer.Ordinal);
        private readonly HashSet<string> fallbackRemoteLanguages = new HashSet<string>(StringComparer.Ordinal);
        private int editVersion;
        private bool buildingPlan;
        private bool loading;
        private bool planDirty = true;
        private UploadPlan plan;
        private string scanError;
        private CancellationTokenSource reviewQuery;
        private string reviewStatus = "";
        private string reviewDetail = "";

        internal Workspace(StudioSettings settings, SteamService steam)
        {
            this.settings = settings;
            this.steam = steam;
            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(250, settings.AutoSaveDelayMs)) };
            saveTimer.Tick += async (_, __) => { saveTimer.Stop(); await SaveAsync(); };
            planTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            planTimer.Tick += async (_, __) => { planTimer.Stop(); await BuildPlanAsync(); };
        }

        internal event Action Refreshed;
        internal event Action FilesUpdated;
        internal event Action<string> NavigateRequested;
        internal event Action<string, string> Notice; // message, tone

        internal LocalMod Mod { get; private set; }
        internal UploadMetadata Draft { get; private set; }
        internal BindingState Binding { get; private set; }
        internal StudioState Studio { get; private set; }
        internal UploadPlan Plan => plan;
        internal Sts2ProjectStore Sts2Store => store as Sts2ProjectStore;
        internal int HistoryLimit => settings.HistoryLimit;
        internal string Language => Draft?.Language ?? "schinese";
        internal bool IsBound => Binding != null && Binding.ItemId != 0;
        internal bool IsNew => !IsBound;
        internal ulong ItemId => Binding?.ItemId ?? 0;
        internal bool IsLoading => loading;

        public ObservableCollection<FieldChange> Changes { get; } = new ObservableCollection<FieldChange>();
        public ObservableCollection<FileRow> Files { get; } = new ObservableCollection<FileRow>();
        public ObservableCollection<LanguageItem> Languages { get; } = new ObservableCollection<LanguageItem>();
        public ObservableCollection<string> Warnings { get; } = new ObservableCollection<string>();
        public ObservableCollection<string> Tags { get; } = new ObservableCollection<string>();

        // ------------------------------------------------------------- bindable state
        private string title = "";
        private string description = "";
        private string changeNote = "";
        private string tagsText = "";
        private int visibilityIndex = 2;
        private string coverPath = "";
        private ImageSource coverImage;
        private string coverFile = "";
        private string coverSummary = "未选择封面";
        private bool coverValid = true;
        private bool dirty;
        private string saveStatus = "就绪";
        private string saveTone = "muted";
        private string remoteStatus = "未绑定工坊条目";
        private string remoteTone = "muted";
        private bool remoteNewer;
        private string lastUploadText = "从未发布";
        private string packageSummary = "尚未扫描";
        private string fileSummary = "";
        private string itemIdText = "";
        private bool busy;
        private string busyText = "";
        private double progress;
        private string activeLanguageName = "";
        private bool remoteVerified;

        public string Title { get => title; private set => Set(ref title, value); }
        public string Description { get => description; private set => Set(ref description, value); }
        public string ChangeNote { get => changeNote; private set => Set(ref changeNote, value); }
        public string TagsText { get => tagsText; private set => Set(ref tagsText, value); }
        public int VisibilityIndex
        {
            get => visibilityIndex;
            set
            {
                if (!Set(ref visibilityIndex, value)) return;
                Draft.Visibility = (Visibility)value;
                Raise(nameof(VisibilityText));
                MarkEdited();
            }
        }
        public string VisibilityText => VisibilityName((Visibility)Math.Max(0, Math.Min(3, visibilityIndex)));
        public string CoverPath { get => coverPath; private set => Set(ref coverPath, value); }
        public ImageSource CoverImage { get => coverImage; private set => Set(ref coverImage, value); }
        /// <summary>Absolute path of the cover, used by the animated GIF renderer.</summary>
        public string CoverFile { get => coverFile; private set => Set(ref coverFile, value); }
        public string CoverSummary { get => coverSummary; private set => Set(ref coverSummary, value); }
        public bool CoverValid { get => coverValid; private set => Set(ref coverValid, value); }
        public bool HasCover => !string.IsNullOrWhiteSpace(coverPath);
        public bool IsDirty { get => dirty; private set => Set(ref dirty, value); }
        public string SaveStatus { get => saveStatus; private set => Set(ref saveStatus, value); }
        public string SaveTone { get => saveTone; private set => Set(ref saveTone, value); }
        public string RemoteStatus { get => remoteStatus; private set => Set(ref remoteStatus, value); }
        public string ReviewStatus { get => reviewStatus; private set => Set(ref reviewStatus, value); }
        public string ReviewDetail { get => reviewDetail; private set => Set(ref reviewDetail, value); }
        public bool CanCheckReview => IsBound && reviewQuery == null;
        public bool HasSts2Review => IsBound && UploadSession.AppId == WorkshopReview.Sts2AppId;
        public string RemoteTone { get => remoteTone; private set => Set(ref remoteTone, value); }
        public bool RemoteNewer { get => remoteNewer; private set => Set(ref remoteNewer, value); }
        public bool RemoteVerified { get => remoteVerified; private set => Set(ref remoteVerified, value); }
        public string LastUploadText { get => lastUploadText; private set => Set(ref lastUploadText, value); }
        public string PackageSummary { get => packageSummary; private set => Set(ref packageSummary, value); }
        public string FileSummary { get => fileSummary; private set => Set(ref fileSummary, value); }
        public bool ScanFailed => plan == null && !string.IsNullOrEmpty(scanError);
        /// <summary>Why the last scan failed, in words the user can act on.</summary>
        public string ScanError => plan == null ? (scanError ?? "") : "";
        public string ItemIdText { get => itemIdText; private set => Set(ref itemIdText, value); }
        public bool IsBusy { get => busy; private set => Set(ref busy, value); }
        public string BusyText { get => busyText; private set => Set(ref busyText, value); }
        public double Progress { get => progress; private set => Set(ref progress, value); }
        public string ActiveLanguageName { get => activeLanguageName; private set => Set(ref activeLanguageName, value); }
        public string WorkshopUrl => ItemId == 0 ? "" : "https://steamcommunity.com/sharedfiles/filedetails/?id=" + ItemId;
        public string ModFolder => Mod?.Directory ?? "";
        public string VersionText => string.IsNullOrWhiteSpace(Mod?.Version) ? "" : "v" + Mod.Version;
        public string AuthorText => Mod?.Author ?? "";
        public string ModName => Mod?.Name ?? "";
        public bool HasPlan => plan != null;
        public bool CanPublish => Mod != null && !IsBusy;
        public string DescriptionBytesText => Encoding.UTF8.GetByteCount(Draft?.Description ?? "").ToString("N0") + " / 8,000";

        /// <summary>Fields whose baseline is still unknown — nothing will be submitted for them by default.</summary>
        public string PendingFieldsHint
        {
            get
            {
                var labels = Changes.Where(c => c.Tone == "unknown" && c.IsEnabled).Select(c => c.Label).ToList();
                if (labels.Count == 0) return "";
                return "「" + string.Join("」「", labels) + "」还没有可比较的记录，默认不会提交。";
            }
        }

        // ------------------------------------------------------------- loading
        internal async Task LoadAsync(LocalMod mod)
        {
            loading = true;
            try
            {
                Mod = mod;
                store = ForMod(mod);
                var errors = new List<string>();
                Draft = LoadDraft(mod, errors);
                Binding = LoadBinding(mod, errors);
                Studio = StudioStore.Load(mod);
                if (string.IsNullOrWhiteSpace(Studio.ActiveLanguage) || !UploadMetadata.Languages.Contains(Studio.ActiveLanguage))
                {
                    Studio.ActiveLanguage = (mod.Description ?? "").Any(IsCjk) ? "schinese" : "english";
                }
                if (!UploadMetadata.Languages.Contains(Draft.Language)) Draft.Language = Studio.ActiveLanguage;
                Draft.SwitchLanguage(Studio.ActiveLanguage);
                Draft.IncludeContent = true;

                selectionOverrides.Clear();
                remoteNewerLanguages.Clear();
                freshRemote.Clear();
                fallbackRemoteLanguages.Clear();
                RemoteVerified = false;
                planDirty = true;
                DisposePlan();

                foreach (var error in errors) Notice?.Invoke(error, "warn");
                RefreshLanguageList();
                PullDraftToProperties();
                RecomputeChanges();
                UpdateBindingTexts();
                UpdateSaveStatus("已载入", "muted");
                IsDirty = false;
                StudioLog.Info("载入 " + mod.Name + " · " + mod.Directory);
            }
            finally
            {
                loading = false;
            }
            Refreshed?.Invoke();
            await BuildPlanAsync();
            if (IsBound && settings.AutoFetchRemote) _ = RefreshRemoteAsync(true);
        }

        private UploadMetadata LoadDraft(LocalMod mod, List<string> errors)        {
            try
            {
                return store.LoadMetadata(mod);
            }
            catch (Exception e)
            {
                errors.Add("草稿读取失败，已用清单内容代替：" + e.Message);
                StudioLog.Error("读取草稿失败：" + e);
                return new UploadMetadata { Title = mod.Name, Description = mod.Description };
            }
        }

        private BindingState LoadBinding(LocalMod mod, List<string> errors)
        {
            try
            {
                return store.LoadBinding(mod);
            }
            catch (Exception e)
            {
                errors.Add("绑定读取失败：" + e.Message);
                StudioLog.Error("读取绑定失败：" + e);
                return new BindingState { ModId = mod.Id };
            }
        }

        internal void Unload()
        {
            ResetReview();
            saveTimer.Stop();
            planTimer.Stop();
            DisposePlan();
            Mod = null;
            Draft = null;
            Binding = null;
            Studio = null;
        }

        private static bool IsCjk(char c) => c >= 0x4E00 && c <= 0x9FFF;

        private void PullDraftToProperties()
        {
            Title = Draft.Title ?? "";
            Description = Draft.Description ?? "";
            ChangeNote = Draft.ChangeNote ?? "";
            TagsText = Draft.Tags ?? "";
            VisibilityIndex = Math.Max(0, Math.Min(3, (int)Draft.Visibility));
            SetCoverInternal(Draft.Preview ?? "", false);
            ActiveLanguageName = UploadMetadata.LanguageName(Draft.Language);
            RefreshTags();
        }

        private void UpdateBindingTexts()
        {
            ResetReview();
            ItemIdText = ItemId == 0 ? "" : ItemId.ToString();
            LastUploadText = Binding != null && !string.IsNullOrWhiteSpace(Binding.LastUploadedUtc)
                ? FormatLocal(Binding.LastUploadedUtc)
                : "从未发布";
            if (!IsBound)
            {
                RemoteStatus = "未绑定工坊条目";
                RemoteTone = "muted";
                RemoteNewer = false;
            }
            else if (!steam.DirectReady)
            {
                RemoteStatus = "Steam 未连接，无法核对远端";
                RemoteTone = "muted";
            }
        }

        private void ResetReview()
        {
            reviewQuery?.Cancel();
            reviewQuery = null;
            ReviewStatus = IsBound ? "尚未查询" : "未绑定工坊条目";
            ReviewDetail = "";
            Raise(nameof(CanCheckReview));
            Raise(nameof(HasSts2Review));
        }

        internal async Task CheckReviewAsync()
        {
            if (!CanCheckReview || Mod == null) return;
            var mod = Mod;
            var id = ItemId;
            var app = UploadSession.AppId;
            using var request = new CancellationTokenSource();
            reviewQuery = request;
            Raise(nameof(CanCheckReview));
            ReviewStatus = "正在查询…";
            ReviewDetail = "";
            try
            {
                ReviewDisplay result;
                if (app == WorkshopReview.Sts2AppId)
                {
                    var sts2 = Sts2Store ?? new Sts2ProjectStore();
                    var target = await Task.Run(() => sts2.LoadReviewTarget(mod, id), request.Token);
                    result = await WorkshopReview.QuerySts2Async(id, target, settings.Proxy, request.Token);
                }
                else result = await QuerySteamReviewAsync(id, app, request.Token);
                if (reviewQuery != request || Mod != mod || ItemId != id || UploadSession.AppId != app) return;
                ReviewStatus = result.Status;
                ReviewDetail = result.Detail;
            }
            catch (Exception e)
            {
                if (reviewQuery != request || request.IsCancellationRequested || UploadSession.AppId != app) return;
                ReviewStatus = "审核查询失败";
                ReviewDetail = e.Message;
            }
            finally
            {
                if (reviewQuery == request)
                {
                    reviewQuery = null;
                    Raise(nameof(CanCheckReview));
                }
            }
        }

        private async Task<ReviewDisplay> QuerySteamReviewAsync(ulong id, uint app, CancellationToken token)
        {
            RemoteItemInfo live = null;
            if (settings.UseDirectSteam && steam.TryEnsureReady())
            {
                try { live = await steam.QueryAsync(id, null, token); }
                catch (Exception e) when (!token.IsCancellationRequested)
                { StudioLog.Warn("Steam 审核标记读取失败：" + e.Message); }
            }
            token.ThrowIfCancellationRequested();
            if (live == null)
            {
                var web = await SteamWeb.FetchAsync(id, settings.Proxy, token);
                token.ThrowIfCancellationRequested();
                if (!web.Ok)
                {
                    if (web.Result == 9)
                        return new("尚未公开", "Steam 工坊 · 公开接口暂时查不到该条目，可能仍在审核中，或条目已设为私密/仅好友可见。可稍后再查。");
                    return new("审核查询失败", "Steam · " + web.Error);
                }
                if (web.ConsumerAppId != app)
                    return new("审核查询失败", "工坊条目与当前游戏档案不匹配。");
                return WorkshopReview.SteamStatus(web, true);
            }
            if (live.Id != id || live.ConsumerAppId != app)
                return new("审核查询失败", "工坊条目与当前游戏档案不匹配。");
            // A banned/private/friends-only item is already decided by the owner-side data alone.
            if (live.Banned == true || live.AcceptedForUse == true || live.Visibility != 0)
                return WorkshopReview.SteamStatus(live, null);

            // Visibility=Public on the owner side. Ask the anonymous Web API whether it is really live:
            // a public item that anonymous callers cannot see is normally waiting for Steam's review.
            bool? publiclyVisible = null;
            var publicInfo = await SteamWeb.FetchAsync(id, settings.Proxy, token);
            token.ThrowIfCancellationRequested();
            if (publicInfo.Ok) publiclyVisible = true;
            else if (publicInfo.Result == 9) publiclyVisible = false;
            else StudioLog.Warn("无法核对条目 " + id + " 的公开可见性：" + publicInfo.Error);
            return WorkshopReview.SteamStatus(live, publiclyVisible);
        }

        private static string FormatLocal(string utc)
        {
            if (DateTime.TryParse(utc, null, System.Globalization.DateTimeStyles.RoundtripKind, out var value))
                return value.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            return utc;
        }

        // ------------------------------------------------------------- editing
        internal void SetTitle(string value)
        {
            if (Draft == null) return;
            value ??= "";
            if (Draft.Title == value) return;
            Draft.Title = value;
            Draft.RememberLanguage();
            Title = value;
            MarkEdited();
        }

        internal void SetDescription(string value)
        {
            if (Draft == null) return;
            value = (value ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            if (Draft.Description == value) return;
            Draft.Description = value;
            Draft.RememberLanguage();
            Description = value;
            MarkEdited();
        }

        internal void SetChangeNote(string value)
        {
            if (Draft == null) return;
            value = (value ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            if (Draft.ChangeNote == value) return;
            Draft.ChangeNote = value;
            ChangeNote = value;
            MarkEdited();
        }

        internal void SetTagsText(string value)
        {
            if (Draft == null) return;
            value ??= "";
            if (Draft.Tags == value) return;
            Draft.Tags = value;
            TagsText = value;
            RefreshTags();
            MarkEdited();
        }

        internal void SetLanguage(string code)
        {
            if (Draft == null || !UploadMetadata.Languages.Contains(code) || code == Draft.Language) return;
            Draft.SwitchLanguage(code);
            Studio.ActiveLanguage = code;
            selectionOverrides.Clear();
            PullDraftToProperties();
            RecomputeChanges();
            UpdateSaveStatus("已切换语言", "muted");
            RemoteVerified = freshRemote.ContainsKey(code) || fallbackRemoteLanguages.Contains(code);
            _ = SaveStudioAsync();
            Refreshed?.Invoke();
        }

        internal void SetVisibility(Visibility visibility)
        {
            VisibilityIndex = (int)visibility;
        }

        internal void AddTag(string tag)
        {
            tag = (tag ?? "").Trim().Trim(',');
            if (tag.Length == 0) return;
            var list = Draft.TagList.ToList();
            if (list.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase))) return;
            list.Add(tag);
            SetTagsText(string.Join(", ", list));
        }

        internal void RemoveTag(string tag)
        {
            var list = Draft.TagList.Where(t => !string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)).ToList();
            SetTagsText(string.Join(", ", list));
        }

        private void RefreshTags()
        {
            Tags.Clear();
            foreach (var tag in Draft.TagList) Tags.Add(tag);
        }

        internal static readonly string[] SuggestedTags =
        {
            "Mod", "Gameplay", "Mono", "Translation", "Tools", "Quality of Life", "Utility",
            "Bug Fix", "Chinese", "English", "Interface", "Audio"
        };

        private void MarkEdited(bool schedule = true)
        {
            if (loading) return;
            editVersion++;
            IsDirty = true;
            UpdateSaveStatus("未保存", "warn");
            if (schedule)
            {
                saveTimer.Stop();
                saveTimer.Start();
            }
        }

        private void UpdateSaveStatus(string text, string tone)
        {
            SaveStatus = text;
            SaveTone = tone;
        }

        internal async Task<bool> SaveAsync(bool force = false)
        {
            if (Mod == null || Draft == null) return false;
            saveTimer.Stop();
            var version = editVersion;
            await saveGate.WaitAsync().ConfigureAwait(true);
            try
            {
                var copy = Draft.Copy();
                UpdateSaveStatus("正在保存…", "muted");
                var mod = Mod;
                var targetStore = store;
                var historyLimit = settings.HistoryLimit;
                await Task.Run(() =>
                {
                    if (targetStore is Sts2ProjectStore sts2) sts2.SaveMetadata(mod, copy, historyLimit);
                    else targetStore.SaveMetadata(mod, copy);
                }).ConfigureAwait(true);
                if (store is ProjectStore)
                {
                    var path = Path.Combine(RecordRedirect.RecordDirectory(Mod), "upload.xml");
                    try
                    {
                        var xml = await Task.Run(() => File.ReadAllText(path)).ConfigureAwait(true);
                        StudioStore.SnapshotDraft(Mod, xml, settings.HistoryLimit);
                    }
                    catch (Exception e)
                    {
                        StudioLog.Warn("历史快照失败：" + e.Message);
                    }
                }
                if (version == editVersion)
                {
                    IsDirty = false;
                    UpdateSaveStatus("已保存 " + DateTime.Now.ToString("HH:mm:ss"), "ok");
                }
                else
                {
                    UpdateSaveStatus("还有未保存的修改", "warn");
                    saveTimer.Start();
                }
                RecomputeChanges();
                return true;
            }
            catch (Exception e)
            {
                UpdateSaveStatus("保存失败", "error");
                StudioLog.Error("保存草稿失败：" + e);
                Notice?.Invoke("保存草稿失败：" + e.Message, "error");
                return false;
            }
            finally
            {
                saveGate.Release();
            }
        }

        private async Task SaveStudioAsync()
        {
            if (Mod == null || Studio == null) return;
            try
            {
                Studio.ActivePage = Studio.ActivePage ?? "";
                StudioStore.Save(Mod, Studio);
            }
            catch (Exception e)
            {
                StudioLog.Warn("保存 studio.json 失败：" + e.Message);
            }
            await Task.CompletedTask;
        }

        internal void SetActivePage(string page)
        {
            if (Studio == null || Studio.ActivePage == page) return;
            Studio.ActivePage = page;
            _ = SaveStudioAsync();
        }

        internal async Task<bool> RestoreHistoryAsync(string path)
        {
            try
            {
                var xml = await Task.Run(() => File.ReadAllText(path)).ConfigureAwait(true);
                var root = System.Xml.Linq.XDocument.Parse(xml).Root;
                if (root?.Name != "WorkshopUpload") throw new IOException("无法识别的历史文件。");
                var restored = new UploadMetadata
                {
                    Title = (string)root.Element("Title") ?? Draft.Title,
                    Description = (string)root.Element("Description") ?? "",
                    Tags = (string)root.Element("Tags") ?? "",
                    Preview = (string)root.Element("Preview") ?? "",
                    ChangeNote = (string)root.Element("ChangeNote") ?? "",
                    Exclude = (string)root.Element("Exclude") ?? "",
                    Language = (string)root.Element("Language") ?? Draft.Language,
                    Visibility = Enum.TryParse((string)root.Element("Visibility") ?? "Private", out Visibility visibility)
                        ? visibility : Visibility.Private,
                    IncludeContent = true
                };
                if (!UploadMetadata.Languages.Contains(restored.Language)) restored.Language = Draft.Language;
                foreach (var item in root.Element("LocalizedTexts")?.Elements("Text") ?? Enumerable.Empty<System.Xml.Linq.XElement>())
                {
                    var language = (string)item.Attribute("language");
                    if (!UploadMetadata.Languages.Contains(language)) continue;
                    restored.SetLocalizedText(language, (string)item.Element("Title") ?? "",
                        (string)item.Element("Description") ?? "");
                }
                restored.RememberLanguage();
                var currentXml = CurrentDraftText();
                if (!string.IsNullOrEmpty(currentXml))
                {
                    var before = StudioStore.SnapshotDraft(Mod, currentXml, settings.HistoryLimit, BackupKind.Auto, "恢复前自动备份");
                    if (before.Failed)
                    {
                        Notice?.Invoke("恢复已取消：恢复前自动备份失败（" + before.Message + "）。", "error");
                        return false;
                    }
                }
                var previousDraft = Draft;
                Draft = restored;
                Studio.ActiveLanguage = restored.Language;
                selectionOverrides.Clear();
                PullDraftToProperties();
                MarkEdited();
                if (!await SaveAsync(true).ConfigureAwait(true))
                {
                    // Keep the editor and the saved draft in step when the write failed.
                    Draft = previousDraft;
                    Studio.ActiveLanguage = previousDraft.Language;
                    PullDraftToProperties();
                    MarkEdited();
                    RecomputeChanges();
                    RefreshLanguageList();
                    return false;
                }
                RecomputeChanges();
                RefreshLanguageList();
                StudioStore.Save(Mod, Studio);
                Refreshed?.Invoke();
                StudioLog.Info("已恢复历史版本：" + Path.GetFileName(path));
                return true;
            }
            catch (Exception e)
            {
                StudioLog.Error("恢复历史版本失败：" + e);
                Notice?.Invoke("恢复失败：" + e.Message, "error");
                return false;
            }
        }

        internal List<BackupEntry> BackupEntries() =>
            Mod == null ? new List<BackupEntry>() : StudioStore.HistoryEntries(Mod);

        internal string BackupText(string path) => StudioStore.ReadBackupText(path);

        internal string CurrentDraftText()
        {
            if (Mod == null) return "";
            try
            {
                var path = Path.Combine(RecordRedirect.RecordDirectory(Mod), "upload.xml");
                return File.Exists(path) ? File.ReadAllText(path) : "";
            }
            catch
            {
                return "";
            }
        }

        internal BackupResult CreateManualBackup(string label)
        {
            if (Mod == null) return new BackupResult { Message = "没有打开的 Mod" };
            var xml = CurrentDraftText();
            if (string.IsNullOrEmpty(xml)) return new BackupResult { Message = "还没有可备份的草稿" };
            var result = StudioStore.SnapshotDraft(Mod, xml, settings.HistoryLimit, BackupKind.Manual, label);
            if (result.Created)
                Notice?.Invoke("已创建备份" + (string.IsNullOrWhiteSpace(label) ? "" : "：" + label.Trim()), "ok");
            else if (result.Duplicate) Notice?.Invoke(result.Message, "info");
            else if (!string.IsNullOrEmpty(result.Message)) Notice?.Invoke(result.Message, "error");
            return result;
        }

        internal bool DeleteBackup(string path)
        {
            if (Mod == null) return false;
            return StudioStore.DeleteBackup(Mod, path);
        }

        /// <summary>Current text for the same scope as a selected backup, for side-by-side comparison.</summary>
        internal string CurrentTextForBackup(BackupEntry entry)
        {
            if (Mod == null || entry == null) return "";
            if (store is Sts2ProjectStore sts2)
            {
                if (entry.Markdown)
                    return Sts2ProjectStore.ReadMarkdown(Mod, entry.Note,
                        string.IsNullOrEmpty(entry.Language) ? null : entry.Language);
                if (entry.Note) return Draft?.ChangeNote ?? "";
                var description = string.IsNullOrEmpty(entry.Language)
                    ? Draft?.Description ?? ""
                    : LocalText(entry.Language).Description;
                if (string.IsNullOrEmpty(entry.Title)) return description;
                // Text backups also carry the title they were taken with; show it in the diff,
                // otherwise a title-only difference would preview as "两侧内容完全一致" while
                // restoring would still change the title.
                var title = string.IsNullOrEmpty(entry.Language)
                    ? Draft?.Title ?? ""
                    : LocalText(entry.Language).Title;
                return "标题：" + title + "\n" + description;
            }
            return CurrentDraftText();
        }

        internal string ReadBackupTextFor(BackupEntry entry)
        {
            if (entry == null) return "";
            var text = StudioStore.ReadBackupText(entry.Path);
            if (store is Sts2ProjectStore && !entry.Markdown && !entry.Note && !string.IsNullOrEmpty(entry.Title))
                return "标题：" + entry.Title + "\n" + text;
            return text;
        }

        internal async Task<bool> RestoreTextBackupAsync(BackupEntry entry)
        {
            if (Mod == null || entry == null || store is not Sts2ProjectStore sts2) return false;
            // Unlike the preview reader, a restore must never turn an unreadable backup into "".
            string text;
            try
            {
                if (!File.Exists(entry.Path)) throw new FileNotFoundException("备份文件已不存在", entry.Path);
                text = File.ReadAllText(entry.Path);
            }
            catch (Exception e)
            {
                Notice?.Invoke("恢复失败：无法读取所选备份（" + e.Message + "）。当前文案未改变。", "error");
                StudioLog.Warn("恢复文案备份失败：无法读取 " + entry.Path + "：" + e.Message);
                return false;
            }
            if (entry.Markdown)
            {
                var language = string.IsNullOrEmpty(entry.Language) ? null : entry.Language;
                var current = Sts2ProjectStore.ReadMarkdown(Mod, entry.Note, language);
                if (current == text) return true;
                if (!await SaveAsync(true).ConfigureAwait(true)) return false;
                sts2.SaveMarkdown(Mod, entry.Note, language, current, text, settings.HistoryLimit);
                Refreshed?.Invoke();
                return true;
            }
            if (!await SaveAsync(true).ConfigureAwait(true)) return false;
            // 0 ("不保留") disables automatic backups; the snapshot helpers create manual/sync
            // backups anyway and just skip pruning in that mode.
            var limit = settings.HistoryLimit;
            if (entry.Note)
            {
                var current = Draft?.ChangeNote ?? "";
                if (current == text) return true;
                var before = sts2.Snapshot(Mod, true, null, false, current, limit, null, BackupKind.Auto, "恢复前自动备份");
                if (before.Failed)
                {
                    Notice?.Invoke("恢复已取消：恢复前自动备份失败（" + before.Message + "）。", "error");
                    return false;
                }
                SetChangeNote(text);
            }
            else
            {
                var code = entry.Language;
                if (string.IsNullOrEmpty(code) || !UploadMetadata.Languages.Contains(code)) return false;
                SetLanguage(code);
                var current = LocalText(code).Description;
                var titleDiffers = !string.IsNullOrEmpty(entry.Title) && !TextEquals(entry.Title, LocalText(code).Title);
                if (current == text && !titleDiffers) return true;
                var before = sts2.Snapshot(Mod, false, code, false, current, limit, null, BackupKind.Auto,
                    "恢复前自动备份", LocalText(code).Title);
                if (before.Failed)
                {
                    Notice?.Invoke("恢复已取消：恢复前自动备份失败（" + before.Message + "）。", "error");
                    return false;
                }
                SetDescription(text);
                // A sync backup also stores the title that was replaced; restore it when present so
                // a locally authored title is not lost after syncing the remote one.
                if (!string.IsNullOrEmpty(entry.Title)) SetTitle(entry.Title);
            }
            var saved = await SaveAsync(true).ConfigureAwait(true);
            Refreshed?.Invoke();
            return saved;
        }

        internal int CleanupAutoBackups()
        {
            if (Mod == null) return 0;
            return store is Sts2ProjectStore sts2
                ? sts2.CleanupAuto(Mod, settings.HistoryLimit)
                : StudioStore.CleanupAuto(Mod, settings.HistoryLimit);
        }

        // ------------------------------------------------------------- cover
        internal bool SetCover(string path, bool persist = true)
        {
            if (Draft == null) return false;
            path = (path ?? "").Trim();
            if (path.Length > 0)
            {
                try
                {
                    PackageBuilder.ValidatePreview(path);
                }
                catch (Exception e)
                {
                    CoverValid = false;
                    CoverSummary = e.Message;
                    Notice?.Invoke(e.Message, "error");
                    return false;
                }
            }
            Draft.Preview = path;
            SetCoverInternal(path, true);
            if (persist)
            {
                MarkEdited();
                planDirty = true;
                planTimer.Stop();
                planTimer.Start();
            }
            RecomputeChanges();
            return true;
        }

        private void SetCoverInternal(string path, bool raise)
        {
            CoverPath = path ?? "";
            CoverImage = null;
            CoverFile = "";
            CoverValid = true;
            if (string.IsNullOrWhiteSpace(path))
            {
                CoverSummary = "未选择封面";
                if (raise) Raise(nameof(HasCover));
                return;
            }
            var resolved = ResolvePath(path);
            try
            {
                PackageBuilder.ValidatePreview(resolved);
                var info = new FileInfo(resolved);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 720;
                bitmap.UriSource = new Uri(resolved, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();
                CoverImage = bitmap;
                CoverFile = resolved;
                CoverSummary = Path.GetFileName(resolved) + "  ·  " + bitmap.PixelWidth + "×" + bitmap.PixelHeight +
                               "  ·  " + (info.Length / 1024d).ToString("0.0") + " KB" +
                               (resolved.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) ? "  ·  GIF" : "");
            }
            catch (Exception e)
            {
                CoverValid = false;
                CoverSummary = e.Message;
            }
            if (raise) Raise(nameof(HasCover));
        }

        internal string ResolvePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            if (Path.IsPathRooted(path)) return path;
            return Mod == null ? path : Path.Combine(Mod.Directory, path);
        }

        internal string CurrentCoverHash()
        {
            if (!HasCover) return "";
            try { return PackageBuilder.HashFile(ResolvePath(coverPath)); }
            catch { return ""; }
        }

        // ------------------------------------------------------------- changes
        private string BaselineTitle(string language)
        {
            var remote = RemoteSnapshot(language);
            if (remote != null) return remote.Title;
            var uploaded = UploadedSnapshot(language);
            return uploaded?.Title;
        }

        private string BaselineDescription(string language)
        {
            var remote = RemoteSnapshot(language);
            if (remote != null) return remote.Description;
            var uploaded = UploadedSnapshot(language);
            if (uploaded != null) return uploaded.Description;
            if (Binding?.PublishedDescriptions != null &&
                Binding.PublishedDescriptions.TryGetValue(language, out var published)) return published;
            return null;
        }

        private TextSnapshot RemoteSnapshot(string language)
        {
            if (Studio?.Remote == null || Studio.Remote.ItemId != ItemId || ItemId == 0) return null;
            return Studio.Remote.Languages != null && Studio.Remote.Languages.TryGetValue(language, out var snapshot)
                ? snapshot : null;
        }

        private TextSnapshot UploadedSnapshot(string language)
        {
            if (Studio?.LastUploaded == null || Studio.LastUploaded.ItemId != ItemId || ItemId == 0) return null;
            return Studio.LastUploaded.Languages != null && Studio.LastUploaded.Languages.TryGetValue(language, out var snapshot)
                ? snapshot : null;
        }

        private static bool TextEquals(string a, string b) =>
            string.Equals(Normalize(a), Normalize(b), StringComparison.Ordinal);

        private static string Normalize(string text) => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');

        internal void RecomputeChanges()
        {
            if (Draft == null) return;
            var existing = Changes.ToDictionary(c => c.Key + ":" + c.Language);
            Changes.Clear();

            void Add(FieldKey key, string label, string summary, string status, string tone, bool selected,
                bool enabled, string hint, string language = "")
            {
                var id = key + ":" + language;
                var item = existing.TryGetValue(id, out var old) ? old : new FieldChange { Key = key, Language = language };
                item.Label = label;
                item.Summary = summary;
                item.StatusText = status;
                item.Tone = tone;
                item.IsEnabled = enabled;
                item.Hint = hint;
                item.OnSelection = null;
                var useOverride = selectionOverrides.TryGetValue(id, out var forced);
                item.IsSelected = enabled && (useOverride ? forced : selected);
                item.OnSelection = value => OnFieldSelection(key, language, value);
                var target = PageForField(key);
                item.OpenCommand = target == null ? null : new RelayCommand(() => NavigateRequested?.Invoke(target));
                Changes.Add(item);
            }

            // "Remote is newer" only matters when the remote text would actually be replaced.
            var freshRemoteItem = FreshRemote(Language);
            var titleRemoteNewer = remoteNewerLanguages.Contains(Language) && freshRemoteItem != null &&
                                   !TextEquals(freshRemoteItem.Title, Draft.Title);
            var descRemoteNewer = remoteNewerLanguages.Contains(Language) && freshRemoteItem != null &&
                                  !TextEquals(freshRemoteItem.Description, Draft.Description);

            // Title
            var baseTitle = BaselineTitle(Language);
            var titleTone = "same";
            var titleStatus = "未变";
            var titleSelected = false;
            if (IsNew)
            {
                titleTone = "new"; titleStatus = "新建"; titleSelected = true;
            }
            else if (titleRemoteNewer)
            {
                titleTone = "remote"; titleStatus = "远端较新"; titleSelected = false;
            }
            else if (baseTitle == null)
            {
                titleTone = "unknown"; titleStatus = "待确认"; titleSelected = false;
            }
            else if (!TextEquals(baseTitle, Draft.Title))
            {
                titleTone = "changed"; titleStatus = "已修改"; titleSelected = true;
            }
            Add(FieldKey.Title, "标题", TrimPreview(Draft.Title), titleStatus, titleTone, titleSelected,
                !string.IsNullOrWhiteSpace(Draft.Title),
                baseTitle == null ? "没有可比较的历史标题；请手动确认是否提交。" : "与 " + (RemoteSnapshot(Language) != null ? "远端" : "上次发布") + " 比较",
                Language);

            // Description
            var baseDescription = BaselineDescription(Language);
            var descTone = "same";
            var descStatus = "未变";
            var descSelected = false;
            if (IsNew)
            {
                descTone = "new"; descStatus = "新建"; descSelected = true;
            }
            else if (descRemoteNewer)
            {
                descTone = "remote"; descStatus = "远端较新"; descSelected = false;
            }
            else if (baseDescription == null)
            {
                descTone = "unknown"; descStatus = "待确认"; descSelected = false;
            }
            else if (!TextEquals(baseDescription, Draft.Description))
            {
                descTone = "changed"; descStatus = "已修改"; descSelected = true;
            }
            Add(FieldKey.Description, "描述", TrimPreview(BbCodePlain(Draft.Description)), descStatus, descTone,
                descSelected, !string.IsNullOrWhiteSpace(Draft.Description),
                descRemoteNewer
                    ? "远端描述在上次同步后被修改过，默认不覆盖。请先在描述页核对。"
                    : baseDescription == null
                        ? "没有可比较的历史描述；请先在描述页确认内容。"
                        : "与 " + (RemoteSnapshot(Language) != null ? "远端" : "上次发布") + " 比较",
                Language);

            // Change note
            var uploadedNote = Studio?.LastUploaded?.ItemId == ItemId ? Studio.LastUploaded.ChangeNote : null;
            var noteChanged = uploadedNote != null && !TextEquals(uploadedNote, Draft.ChangeNote);
            var noteUnknown = uploadedNote == null;
            Add(FieldKey.ChangeNote, "更新说明", TrimPreview(BbCodePlain(Draft.ChangeNote)),
                string.IsNullOrWhiteSpace(Draft.ChangeNote) ? "未填写"
                    : noteUnknown ? "待确认" : noteChanged ? "已修改" : "未变",
                string.IsNullOrWhiteSpace(Draft.ChangeNote) ? "same"
                    : noteUnknown ? "unknown" : noteChanged ? "changed" : "same",
                noteChanged && !string.IsNullOrWhiteSpace(Draft.ChangeNote),
                !string.IsNullOrWhiteSpace(Draft.ChangeNote),
                noteUnknown ? "首次使用本工具，无法与历史更新说明比较。" : "与上次发布比较");

            // Tags — prefer what Steam itself reports, fall back to our own last submission.
            var remoteState = Studio?.Remote != null && Studio.Remote.ItemId == ItemId && ItemId != 0
                ? Studio.Remote : null;
            var remoteTags = remoteState != null && remoteState.Meta ? remoteState.Tags : null;
            var uploadedTags = Studio?.LastUploaded?.ItemId == ItemId ? Studio.LastUploaded.Tags : null;
            var baseTags = remoteTags ?? uploadedTags;
            var tagsChanged = baseTags != null && !SameTags(baseTags, Draft.Tags);
            Add(FieldKey.Tags, "标签", Draft.TagList.Length == 0 ? "无标签" : string.Join(" · ", Draft.TagList),
                baseTags == null ? "待确认" : tagsChanged ? "已修改" : "未变",
                baseTags == null ? "unknown" : tagsChanged ? "changed" : "same",
                tagsChanged, true,
                baseTags == null ? "还没有可比较的标签记录；勾选后才会提交。" : "与" + (remoteTags != null ? "远端" : "上次发布") + "比较");

            // Visibility
            var remoteVisibility = remoteState != null && remoteState.Visibility >= 0
                ? ((Visibility)remoteState.Visibility).ToString() : null;
            var uploadedVisibility = Studio?.LastUploaded?.ItemId == ItemId ? Studio.LastUploaded.Visibility : null;
            var baseVisibility = remoteVisibility ?? uploadedVisibility;
            var visibilityChanged = baseVisibility != null && baseVisibility != Draft.Visibility.ToString();
            Add(FieldKey.Visibility, "可见性", VisibilityName(Draft.Visibility),
                baseVisibility == null ? "待确认" : visibilityChanged ? "已修改" : "未变",
                baseVisibility == null ? "unknown" : visibilityChanged ? "changed" : "same",
                visibilityChanged, true,
                baseVisibility == null ? "还没有可比较的可见性记录；勾选后才会提交。" : "与" + (remoteVisibility != null ? "远端" : "上次发布") + "比较");

            // Cover
            var uploadedCover = Studio?.LastUploaded?.ItemId == ItemId ? Studio.LastUploaded.CoverHash : null;
            var currentCover = CurrentCoverHash();
            var coverChanged = uploadedCover != null && !string.Equals(uploadedCover, currentCover, StringComparison.OrdinalIgnoreCase);
            Add(FieldKey.Cover, "封面", HasCover ? CoverSummary : "无封面",
                !HasCover ? "未设置" : uploadedCover == null ? "待确认" : coverChanged ? "已修改" : "未变",
                !HasCover ? "same" : uploadedCover == null ? "unknown" : coverChanged ? "changed" : "same",
                HasCover && uploadedCover != null && coverChanged, HasCover && CoverValid,
                "封面须为 PNG / JPEG / GIF，且小于 1 MiB。");

            // Content
            string contentStatus;
            string contentTone;
            bool contentSelected;
            string contentSummary;
            if (plan == null)
            {
                if (!string.IsNullOrEmpty(scanError))
                {
                    contentStatus = "扫描失败"; contentTone = "danger"; contentSelected = false;
                    contentSummary = scanError;
                }
                else
                {
                    contentStatus = "扫描中"; contentTone = "unknown"; contentSelected = IsNew;
                    contentSummary = "正在扫描…";
                }
            }
            else if (plan.IsNew)
            {
                contentStatus = "新建"; contentTone = "new"; contentSelected = true;
                contentSummary = plan.Files.Count + " 个文件 · " + FormatSize(plan.TotalBytes);
            }
            else if (!plan.FileComparisonKnown)
            {
                contentStatus = "基准未知"; contentTone = "unknown"; contentSelected = true;
                contentSummary = plan.Files.Count + " 个文件 · " + FormatSize(plan.TotalBytes);
            }
            else if (plan.Files.Any(f => f.Changed) || plan.RemovedFiles > 0)
            {
                contentStatus = "已修改"; contentTone = "changed"; contentSelected = true;
                contentSummary = plan.Files.Count + " 个文件 · " + FormatSize(plan.TotalBytes);
            }
            else
            {
                contentStatus = "未变"; contentTone = "same"; contentSelected = false;
                contentSummary = plan.Files.Count + " 个文件 · " + FormatSize(plan.TotalBytes);
            }
            Add(FieldKey.Content, "Mod 文件", contentSummary,
                contentStatus, contentTone, contentSelected, plan != null,
                plan == null ? "内容包还没有扫描成功。" : "Steam 会用这次的文件包替换工坊上的整个内容目录。");

            Raise(nameof(PendingFieldsHint));
        }

        private void OnFieldSelection(FieldKey key, string language, bool value)
        {
            selectionOverrides[key + ":" + language] = value;
            Raise(nameof(PackageSummary));
        }

        private static string BbCodePlain(string text) =>
            BbCode.BbCodeParser.PlainText(BbCode.BbCodeParser.Parse(text)).Replace("\n", " ").Trim();

        private static string TrimPreview(string text, int max = 90)
        {
            text = (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            return text.Length <= max ? text : text.Substring(0, max - 1) + "…";
        }

        private static bool SameTags(string a, string b)
        {
            var left = (a ?? "").Split(new[] { ',', ';', '\n', '，' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim()).Where(t => t.Length > 0).OrderBy(t => t, StringComparer.OrdinalIgnoreCase);
            var right = (b ?? "").Split(new[] { ',', ';', '\n', '，' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim()).Where(t => t.Length > 0).OrderBy(t => t, StringComparer.OrdinalIgnoreCase);
            return left.SequenceEqual(right, StringComparer.OrdinalIgnoreCase);
        }

        internal static string VisibilityName(Visibility visibility) => visibility switch
        {
            Visibility.Public => "公开",
            Visibility.FriendsOnly => "仅好友",
            Visibility.Private => "私密",
            Visibility.Unlisted => "不公开列出",
            _ => "私密"
        };

        internal static string FormatSize(long bytes) =>
            bytes >= 1048576 ? (bytes / 1048576d).ToString("0.00") + " MB"
            : bytes >= 1024 ? (bytes / 1024d).ToString("0.0") + " KB" : bytes + " B";

        private UploadFields SelectedFields()
        {
            var fields = (UploadFields)0;
            foreach (var change in Changes.Where(c => c.IsSelected && c.IsEnabled))
            {
                fields |= change.Key switch
                {
                    FieldKey.Title => UploadFields.Title,
                    FieldKey.Description => UploadFields.Description,
                    FieldKey.ChangeNote => UploadFields.ChangeNote,
                    FieldKey.Tags => UploadFields.Tags,
                    FieldKey.Visibility => UploadFields.Visibility,
                    FieldKey.Cover => UploadFields.Cover,
                    FieldKey.Content => UploadFields.Content,
                    _ => 0
                };
            }
            return fields;
        }

        internal UploadFields CurrentSelection() => SelectedFields();

        // ------------------------------------------------------------- plan
        internal async Task BuildPlanAsync(bool force = false)
        {
            if (Mod == null || Draft == null || buildingPlan) return;
            if (!planDirty && !force && plan != null) return;
            buildingPlan = true;
            planDirty = false;
            var version = editVersion;
            var mod = Mod;
            IsBusy = true;
            BusyText = "正在扫描文件…";
            var started = DateTime.UtcNow;
            try
            {
                var metadata = Draft.Copy();
                metadata.Exclude = ComposeExclude();
                metadata.Preview = HasCover && CoverValid ? Draft.Preview : "";
                metadata.IncludeContent = true;
                var binding = Binding.Copy();
                var stageRoot = StagingRoot.Resolve(settings);
                StudioLog.Info("开始扫描 " + mod.Name + " · " + stageRoot);
                var task = Task.Run(() =>
                    PackageBuilder.Build(mod, metadata, binding, stageRoot,
                        UploadFields.Content | UploadFields.Cover, null, true));
                // A wedged network path or a locked file must never leave the UI on "扫描中".
                var finished = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(45))).ConfigureAwait(true);
                if (finished != task)
                {
                    _ = task.ContinueWith(t =>
                    {
                        if (t.Status == TaskStatus.RanToCompletion) t.Result.Dispose();
                    }, TaskScheduler.Default);
                    throw new TimeoutException("扫描超过 45 秒仍未完成，可能是文件被占用或磁盘过慢。");
                }
                var built = await task.ConfigureAwait(true);
                if (Mod != mod)
                {
                    built.Dispose();
                    return;
                }
                var old = plan;
                plan = built;
                old?.Dispose();
                scanError = null;
                UpdateFiles();
                Warnings.Clear();
                foreach (var warning in plan.Warnings) Warnings.Add(warning);
                PackageSummary = plan.Files.Count + " 个文件 · " + FormatSize(plan.TotalBytes) +
                                 (plan.RemovedFiles > 0 ? "  ·  将移除 " + plan.RemovedFiles + " 个" : "");
                FileSummary = plan.FileComparisonKnown
                    ? (plan.Files.Count(f => f.Changed) + " 个新增或修改" + (plan.RemovedFiles > 0 ? " · " + plan.RemovedFiles + " 个移除" : ""))
                    : "文件基准未知（首次上传会建立基准）";
                StudioLog.Info("扫描 " + mod.Name + "：" + PackageSummary + " · " +
                               (int)(DateTime.UtcNow - started).TotalMilliseconds + " ms");
                FilesUpdated?.Invoke();
                RecomputeChanges();
            }
            catch (Exception e)
            {
                scanError = Describe(e);
                StudioLog.Error("扫描文件失败：" + e);
                PackageSummary = "扫描失败";
                FileSummary = "看下面的原因，处理后点「重新扫描」。";
                Notice?.Invoke("扫描文件失败：" + scanError, "error");
                // Keep the change list honest: without this the row stays on "扫描中" forever.
                RecomputeChanges();
            }
            finally
            {
                IsBusy = false;
                BusyText = "";
                buildingPlan = false;
                Raise(nameof(ScanFailed));
                Raise(nameof(ScanError));
            }
            if (version != editVersion) planDirty = true;
        }

        internal static string PageForField(FieldKey key) => key switch
        {
            FieldKey.Title => "description",
            FieldKey.Description => "description",
            FieldKey.ChangeNote => "changenote",
            FieldKey.Tags => "tags",
            FieldKey.Visibility => "publish",
            FieldKey.Cover => "overview",
            FieldKey.Content => "files",
            _ => null
        };

        /// <summary>
        /// Turns an exception into something the user can act on. "Access denied" on a mod file is
        /// almost never about administrator rights — it is a running game, a virus scanner or a
        /// read-only library — so say which file and what to do about it.
        /// </summary>
        private static string Describe(Exception e)
        {
            var text = (e.Message ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (e is UnauthorizedAccessException)
                return "没有读写权限：" + Clip(text) +
                       "。本工具不需要管理员权限——多半是文件被占用、目录的「完整性级别」被设成了低" +
                       "（属性 → 安全 → 高级 里能看到，用 icacls \"路径\" /setintegritylevel Medium 改回来），" +
                       "或者目录被系统/杀毒软件保护。关掉游戏再试，或在「设置」里换一个暂存目录。";
            if (e is FileNotFoundException || e is DirectoryNotFoundException)
                return "文件或目录不存在：" + Clip(text) + "。可能在扫描过程中被移动或删除了，重新扫描即可。";
            if (e is PathTooLongException)
                return "路径过长：" + Clip(text) + "。把 Mod 目录移到更浅的位置（例如 D:\\Mods）再试。";
            if (e is IOException io && (uint)io.HResult == 0x80070020)
                return "文件被占用：" + Clip(text) + "。关闭游戏或编辑器后重新扫描。";
            if (e is IOException io2 && (uint)io2.HResult == 0x80070021)
                return "文件正在被写入：" + Clip(text) + "。等游戏/编辑器保存完再重新扫描。";
            if (e is IOException)
                return Clip(text) + "。多半是文件被占用或磁盘写入失败，重新扫描一次；仍然失败请看日志。";
            if (e is InvalidOperationException)
                return Clip(text);
            return Clip(text.Length == 0 ? e.GetType().Name : text);
        }

        private static string Clip(string text)
        {
            text = (text ?? "").Trim();
            return text.Length > 160 ? text.Substring(0, 159) + "…" : text;
        }

        internal string ExcludeText => Draft?.Exclude ?? "";

        internal void SetExcludeText(string value)
        {
            if (Draft == null) return;
            value = (value ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            if (Draft.Exclude == value) return;
            Draft.Exclude = value;
            MarkEdited();
            planDirty = true;
            planTimer.Stop();
            planTimer.Start();
        }

        private string ComposeExclude()
        {
            var patterns = new List<string>();
            patterns.AddRange(UploadMetadata.Rules(Draft.Exclude));
            if (Studio?.ManualExcludes != null) patterns.AddRange(Studio.ManualExcludes);
            return string.Join("\n", patterns.Distinct(StringComparer.OrdinalIgnoreCase));
        }

        private void UpdateFiles()
        {
            Files.Clear();
            if (plan == null) return;
            foreach (var file in plan.Files.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
            {
                var required = file.Path.Equals("manifest.xml", StringComparison.OrdinalIgnoreCase) ||
                               plan.Mod.Assemblies.Any(a => a.Replace('\\', '/')
                                   .Equals(file.Path, StringComparison.OrdinalIgnoreCase));
                var row = new FileRow
                {
                    Path = file.Path, Size = file.Size, Required = required, Changed = file.Changed
                };
                row.IsIncluded = !Studio.ManualExcludes.Contains(file.Path, StringComparer.OrdinalIgnoreCase);
                row.OnToggle = OnFileToggle;
                row.StatusText = required ? "必需" : !plan.FileComparisonKnown ? "基准未知" : file.Changed ? "新增 / 修改" : "未变";
                row.Tone = required ? "accent" : !plan.FileComparisonKnown ? "unknown" : file.Changed ? "changed" : "same";
                Files.Add(row);
            }
            if (plan.Binding.UploadedFiles != null)
            {
                var current = new HashSet<string>(plan.Files.Select(f => f.Path), StringComparer.OrdinalIgnoreCase);
                foreach (var removed in plan.Binding.UploadedFiles.Where(f => !current.Contains(f.Path)))
                {
                    Files.Add(new FileRow
                    {
                        Path = removed.Path, Size = removed.Size, Removed = true,
                        StatusText = "将从工坊移除", Tone = "danger", IsIncluded = false
                    });
                }
            }
        }

        private bool OnFileToggle(FileRow row, bool include)
        {
            if (row.Required || row.Removed) return false;
            if (include) Studio.ManualExcludes.RemoveAll(p => p.Equals(row.Path, StringComparison.OrdinalIgnoreCase));
            else if (!Studio.ManualExcludes.Contains(row.Path, StringComparer.OrdinalIgnoreCase))
                Studio.ManualExcludes.Add(row.Path);
            planDirty = true;
            planTimer.Stop();
            planTimer.Start();
            _ = SaveStudioAsync();
            return true;
        }

        private void DisposePlan()
        {
            try { plan?.Dispose(); } catch { }
            plan = null;
        }

        // ------------------------------------------------------------- remote
        private (string Title, string Description) LocalText(string language)
        {
            if (Draft == null) return ("", "");
            if (language == Draft.Language || string.IsNullOrEmpty(language))
                return (Draft.Title ?? "", Draft.Description ?? "");
            return Draft.LocalizedTexts.TryGetValue(language, out var text)
                ? (text.Title ?? "", text.Description ?? "")
                : ("", "");
        }

        internal string LocalizedDescription(string language) => LocalText(language).Description;

        internal string LocalizedTitle(string language) => LocalText(language).Title;

        internal async Task<RemoteSyncResult> RefreshRemoteAsync(bool silent, bool allLanguages = true)
        {
            var result = new RemoteSyncResult();
            if (!IsBound)
            {
                result.Message = "未绑定工坊条目";
                return result;
            }
            IsBusy = true;
            BusyText = "正在读取远端…";
            try
            {
                var languages = allLanguages
                    ? UploadMetadata.Languages.ToList()
                    : new List<string> { Language };
                var fetched = new Dictionary<string, RemoteItemInfo>(StringComparer.Ordinal);
                string failure = null;
                // Connect only now — a read is the first thing that needs the game's AppID.
                if (settings.UseDirectSteam) steam.TryEnsureReady();
                if (steam.DirectReady)
                {
                    // Steam queries one language at a time, so read every language in turn.
                    foreach (var code in languages)
                    {
                        try
                        {
                            var item = await steam.QueryAsync(ItemId, code, CancellationToken.None).ConfigureAwait(true);
                            if (item != null) fetched[code] = item;
                        }
                        catch (Exception e)
                        {
                            failure = e.Message;
                            StudioLog.Warn("读取远端 " + code + " 失败：" + e.Message);
                        }
                    }
                }
                if (fetched.Count == 0)
                {
                    // The public Web API needs no Steamworks session, so a machine without the game
                    // installed (or without Steam running) can still compare against the Workshop.
                    var web = await SteamWeb.FetchAsync(ItemId, settings.Proxy, CancellationToken.None).ConfigureAwait(true);
                    if (web != null && web.Ok) fetched[Language] = web;
                    else failure ??= web?.Error;
                }
                if (fetched.Count == 0) throw new InvalidOperationException(failure ?? "无法读取工坊条目");
                var first = fetched.Values.First();
                if (first.ConsumerAppId != UploadSession.AppId)
                {
                    RemoteStatus = "条目不属于《" + settings.ActiveGame.Name + "》";
                    RemoteTone = "error";
                    result.Message = RemoteStatus;
                    return result;
                }

                if (allLanguages)
                {
                    freshRemote.Clear();
                    fallbackRemoteLanguages.Clear();
                    // Steam falls back to English for languages without a translation; skip those
                    // so English is never compared against, or written into, another language.
                    fetched.TryGetValue("english", out var english);
                    foreach (var pair in fetched)
                    {
                        if (pair.Key == "english")
                        {
                            freshRemote[pair.Key] = pair.Value;
                            continue;
                        }
                        if (english == null)
                        {
                            // Without the English reference a real translation cannot be told apart
                            // from Steam's English fallback, so do not sync any of them.
                            continue;
                        }
                        if (
                            TextEquals(pair.Value.Title, english.Title) &&
                            TextEquals(pair.Value.Description, english.Description))
                        {
                            fallbackRemoteLanguages.Add(pair.Key);
                            continue;
                        }
                        freshRemote[pair.Key] = pair.Value;
                    }
                }
                else
                {
                    var code = Language;
                    if (fetched.TryGetValue(code, out var item))
                    {
                        var trusted = true;
                        var fallback = false;
                        if (code != "english" && item.Source == "steam")
                        {
                            // The single-language path (publishing) must make the same English
                            // fallback check as the full refresh; otherwise a missing translation
                            // looks like an updated remote description.
                            RemoteItemInfo english = null;
                            try { english = await steam.QueryAsync(ItemId, "english", CancellationToken.None).ConfigureAwait(true); }
                            catch (Exception e) { StudioLog.Warn("读取远端 english 对照失败：" + e.Message); }
                            if (english == null)
                            {
                                // Fail closed: without the English reference this text cannot be
                                // told apart from Steam's fallback, so do not trust it as a translation.
                                trusted = false;
                            }
                            else fallback = TextEquals(item.Title, english.Title) &&
                                             TextEquals(item.Description, english.Description);
                        }
                        if (!trusted)
                        {
                            freshRemote.Remove(code);
                            fallbackRemoteLanguages.Remove(code);
                        }
                        else if (fallback)
                        {
                            fallbackRemoteLanguages.Add(code);
                            freshRemote.Remove(code);
                        }
                        else
                        {
                            fallbackRemoteLanguages.Remove(code);
                            freshRemote[code] = item;
                        }
                    }
                }

                result.Fetched = fetched.Count;
                result.SkippedFallback = languages.Count(fallbackRemoteLanguages.Contains);
                result.FallbackLanguages.AddRange(languages.Where(fallbackRemoteLanguages.Contains));

                foreach (var code in languages)
                {
                    if (!freshRemote.TryGetValue(code, out var item))
                    {
                        // A language Steam only fills with the English fallback has no translatable
                        // remote text: an earlier "remote newer" flag for it is no longer valid.
                        if (fallbackRemoteLanguages.Contains(code)) remoteNewerLanguages.Remove(code);
                        continue;
                    }
                    var (_, localDescription) = LocalText(code);
                    var seen = RemoteSnapshot(code);
                    var published = Binding.PublishedDescriptions != null &&
                                    Binding.PublishedDescriptions.TryGetValue(code, out var text) ? text : null;
                    // The comparison dialog compares descriptions, so the "remote newer" warning
                    // uses the same basis: a changed remote description that the local draft does
                    // not already contain. A title-only difference must not claim a description
                    // conflict when the diff view would say both sides are identical.
                    var remoteChanged =
                        (seen != null && !TextEquals(item.Description, seen.Description)) ||
                        (published != null && !TextEquals(item.Description, published));
                    var differsFromDraft = !TextEquals(item.Description, localDescription);
                    if (remoteChanged && differsFromDraft)
                    {
                        remoteNewerLanguages.Add(code);
                        result.ChangedLanguages.Add(code);
                    }
                    else remoteNewerLanguages.Remove(code);
                }
                result.Changed = result.ChangedLanguages.Count;
                // Verification is about the language that is about to be compared or published.
                RemoteVerified = freshRemote.ContainsKey(Language) || fallbackRemoteLanguages.Contains(Language);
                RemoteNewer = remoteNewerLanguages.Count > 0;
                RemoteStatus = RemoteNewer
                    ? (result.Changed > 1
                        ? result.Changed + " 种语言的远端文本与本地不同"
                        : "远端描述与本地不同，请核对或同步远端")
                    : fallbackRemoteLanguages.Contains(Language)
                        ? "远端没有当前语言的译文（仅英文回退） · " + DateTime.Now.ToString("HH:mm")
                        : freshRemote.Count == 0
                            ? "无法确认远端文本（缺少英文对照）"
                            : "远端与本地一致 · " + DateTime.Now.ToString("HH:mm");
                RemoteTone = RemoteNewer ? "warn" : !RemoteVerified ? "warn" : "ok";
                result.Ok = true;
                result.Message = RemoteStatus;

                if (Studio.Remote == null || Studio.Remote.ItemId != ItemId)
                    Studio.Remote = new RemoteSnapshot { ItemId = ItemId };
                Studio.Remote.ItemId = ItemId;
                Studio.Remote.FetchedUtc = DateTime.UtcNow.ToString("O");
                if (!RemoteNewer)
                {
                    var source = fetched.TryGetValue(Language, out var current) ? current : first;
                    Studio.Remote.Visibility = source.Visibility;
                    Studio.Remote.Tags = source.Tags ?? "";
                    Studio.Remote.PreviewUrl = source.PreviewUrl ?? "";
                    Studio.Remote.Meta = true;
                }
                // Do not advance the baseline of a language still flagged as newer: otherwise the
                // next refresh would compare against the new remote text and silently drop the
                // warning while the local draft still differs.
                foreach (var pair in freshRemote)
                {
                    if (remoteNewerLanguages.Contains(pair.Key)) continue;
                    var snapshot = Studio.Remote.Language(pair.Key);
                    snapshot.Title = pair.Value.Title ?? "";
                    snapshot.Description = pair.Value.Description ?? "";
                }
                await SaveStudioAsync();
                StudioLog.Info("远端读取 " + ItemId + "：" + (RemoteNewer ? result.Changed + " 种语言有更新" : "一致"));
                RecomputeChanges();
                RefreshLanguageList();
                Refreshed?.Invoke();
            }
            catch (Exception e)
            {
                RemoteStatus = "远端读取失败：" + e.Message;
                RemoteTone = "error";
                result.Ok = false;
                result.Message = e.Message;
                RemoteVerified = false;
                StudioLog.Warn("远端读取失败：" + e.Message);
                if (!silent) Notice?.Invoke("远端读取失败：" + e.Message, "error");
            }
            finally
            {
                IsBusy = false;
                BusyText = "";
            }
            return result;
        }

        internal RemoteItemInfo FreshRemote(string language) =>
            freshRemote.TryGetValue(language, out var item) ? item : null;

        internal string RemoteDescriptionText =>
            FreshRemote(Language)?.Description ?? RemoteSnapshot(Language)?.Description ?? "";

        internal string RemoteTitleText =>
            FreshRemote(Language)?.Title ?? RemoteSnapshot(Language)?.Title ?? "";

        internal string UploadedDescriptionText =>
            UploadedSnapshot(Language)?.Description ??
            (Binding?.PublishedDescriptions != null && Binding.PublishedDescriptions.TryGetValue(Language, out var text)
                ? text : "");

        internal string UploadedTitleText => UploadedSnapshot(Language)?.Title ?? "";

        internal bool HasRemoteText => !string.IsNullOrWhiteSpace(RemoteDescriptionText);

        internal bool HasUploadedText => UploadedSnapshot(Language) != null ||
                                         (Binding?.PublishedDescriptions?.ContainsKey(Language) ?? false);

        /// <summary>Languages whose Workshop text differs from the local draft.</summary>
        internal List<string> RemoteNewerLanguageList =>
            UploadMetadata.Languages.Where(remoteNewerLanguages.Contains).ToList();

        /// <summary>
        /// Reads every language from the Workshop and replaces the local draft texts with them.
        /// Local texts are backed up first; languages Steam only returns as English fallback are skipped.
        /// </summary>
        internal async Task<string> LoadRemoteIntoDraftAsync()
        {
            if (!IsBound) return "";
            var missing = UploadMetadata.Languages.Any(code =>
                !freshRemote.ContainsKey(code) && !fallbackRemoteLanguages.Contains(code));
            if (missing)
            {
                var refresh = await RefreshRemoteAsync(true).ConfigureAwait(true);
                if (!refresh.Ok && freshRemote.Count == 0)
                {
                    Notice?.Invoke("读取远端失败：" + refresh.Message, "error");
                    return "";
                }
            }
            if (freshRemote.Count == 0)
            {
                var message = fallbackRemoteLanguages.Count > 0
                    ? "远端只有英文回退文本，没有可同步的译文"
                    : "远端没有可同步的文本";
                RemoteStatus = message;
                RemoteTone = "muted";
                Notice?.Invoke(message, "warn");
                return "";
            }

            // Flush pending local edits first: the XML draft backup is read from the saved
            // upload.xml, so an autosave timer that has not fired yet would otherwise leave the
            // newest local text out of the backup even though the notice says it was backed up.
            if (!await SaveAsync(true).ConfigureAwait(true))
            {
                RemoteStatus = "同步远端已取消：本地草稿保存失败";
                RemoteTone = "error";
                Notice?.Invoke("同步远端已取消：本地草稿保存失败，请查看状态栏或日志后重试。", "error");
                return "";
            }

            var changes = new List<(string Language, string Title, string Description)>();
            foreach (var code in UploadMetadata.Languages)
            {
                if (fallbackRemoteLanguages.Contains(code)) continue;
                if (!freshRemote.TryGetValue(code, out var item)) continue;
                var (localTitle, localDescription) = LocalText(code);
                var title = string.IsNullOrWhiteSpace(item.Title) ? localTitle : item.Title;
                var description = item.Description ?? "";
                if (TextEquals(title, localTitle) && TextEquals(description, localDescription)) continue;
                if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(description)) continue;
                changes.Add((code, title, description));
            }

            if (changes.Count == 0)
            {
                if (Studio.Remote == null || Studio.Remote.ItemId != ItemId)
                    Studio.Remote = new RemoteSnapshot { ItemId = ItemId };
                Studio.Remote.ItemId = ItemId;
                Studio.Remote.FetchedUtc = DateTime.UtcNow.ToString("O");
                foreach (var pair in freshRemote)
                {
                    var snapshot = Studio.Remote.Language(pair.Key);
                    snapshot.Title = pair.Value.Title ?? "";
                    snapshot.Description = pair.Value.Description ?? "";
                    remoteNewerLanguages.Remove(pair.Key);
                }
                foreach (var code in fallbackRemoteLanguages) remoteNewerLanguages.Remove(code);
                RemoteNewer = remoteNewerLanguages.Count > 0;
                RemoteVerified = freshRemote.ContainsKey(Language) || fallbackRemoteLanguages.Contains(Language);
                RemoteStatus = "远端与本地一致 · " + DateTime.Now.ToString("HH:mm");
                RemoteTone = "ok";
                await SaveStudioAsync().ConfigureAwait(true);
                RecomputeChanges();
                RefreshLanguageList();
                Refreshed?.Invoke();
                Notice?.Invoke("远端与本地一致，无需同步", "ok");
                return "远端与本地一致，无需同步";
            }

            // Keep a tagged backup of the local texts before replacing them.
            var backup = await BackupLocalTextsBeforeSyncAsync(changes.Select(c => c.Language).ToList())
                .ConfigureAwait(true);
            if (backup.Failed)
            {
                // Never overwrite local text when the promised safety copy did not get written.
                RemoteStatus = "同步远端已取消：本地文案备份失败";
                RemoteTone = "error";
                Refreshed?.Invoke();
                Notice?.Invoke("同步远端已取消：本地文案备份失败（" + backup.Message + "），本地草稿未改变。", "error");
                return "";
            }
            var previous = Draft.Copy();
            foreach (var change in changes)
                Draft.SetLocalizedText(change.Language, change.Title, change.Description);
            if (Draft.LocalizedTexts.TryGetValue(Draft.Language, out var active))
            {
                Draft.Title = active.Title;
                Draft.Description = active.Description;
            }
            Draft.RememberLanguage();
            PullDraftToProperties();
            MarkEdited();
            if (!await SaveAsync(true).ConfigureAwait(true))
            {
                // Without a saved draft the synced text would silently be lost on the next launch.
                // Put the in-memory draft back and keep the old baseline so the warning stays.
                Draft = previous;
                PullDraftToProperties();
                MarkEdited();
                RemoteStatus = "同步远端失败：草稿保存失败";
                RemoteTone = "error";
                RecomputeChanges();
                RefreshLanguageList();
                Refreshed?.Invoke();
                Notice?.Invoke("同步远端失败：草稿保存失败，本地草稿未改变。请查看状态栏或日志后重试。", "error");
                return "";
            }

            if (Studio.Remote == null || Studio.Remote.ItemId != ItemId)
                Studio.Remote = new RemoteSnapshot { ItemId = ItemId };
            Studio.Remote.ItemId = ItemId;
            Studio.Remote.FetchedUtc = DateTime.UtcNow.ToString("O");
            foreach (var pair in freshRemote)
            {
                var snapshot = Studio.Remote.Language(pair.Key);
                snapshot.Title = pair.Value.Title ?? "";
                snapshot.Description = pair.Value.Description ?? "";
                remoteNewerLanguages.Remove(pair.Key);
            }
            foreach (var code in fallbackRemoteLanguages) remoteNewerLanguages.Remove(code);
            RemoteNewer = remoteNewerLanguages.Count > 0;
            RemoteVerified = freshRemote.ContainsKey(Language) || fallbackRemoteLanguages.Contains(Language);
            RemoteStatus = "已同步远端文本 · " + DateTime.Now.ToString("HH:mm");
            RemoteTone = "ok";
            try { StudioStore.Save(Mod, Studio); }
            catch (Exception e) { StudioLog.Warn("保存远端快照失败：" + e.Message); }

            var summary = "已同步远端文本（" + changes.Count + " 种语言：" +
                          string.Join("、", changes.Select(c => UploadMetadata.LanguageName(c.Language))) + "）";
            if (backup.Created) summary += " · 已备份本地文案";
            else if (backup.Duplicate) summary += " · 本地文案此前已备份";
            else if (!string.IsNullOrEmpty(backup.Message)) summary += " · 本地文案备份：" + backup.Message;
            if (fallbackRemoteLanguages.Count > 0)
                summary += " · 跳过 " + fallbackRemoteLanguages.Count + " 种无译文的语言";
            StudioLog.Info(summary);
            RecomputeChanges();
            RefreshLanguageList();
            Refreshed?.Invoke();
            Notice?.Invoke(summary, "ok");
            return summary;
        }

        private async Task<BackupResult> BackupLocalTextsBeforeSyncAsync(List<string> languages)
        {
            if (store is Sts2ProjectStore sts2)
            {
                var mod = Mod;
                var limit = settings.HistoryLimit;
                var snapshot = Draft.Copy();
                return await Task.Run(() =>
                {
                    var created = new List<BackupResult>();
                    var duplicates = new List<BackupResult>();
                    var failures = new List<BackupResult>();
                    foreach (var language in languages)
                    {
                        snapshot.LocalizedTexts.TryGetValue(language, out var value);
                        var text = value?.Description ?? "";
                        if (string.IsNullOrEmpty(text)) continue;
                        var result = sts2.Snapshot(mod, false, language, false, text, limit, null,
                            BackupKind.Sync, null, value?.Title ?? "");
                        if (result.Created) created.Add(result);
                        else if (result.Duplicate) duplicates.Add(result);
                        else if (!string.IsNullOrEmpty(result.Message)) failures.Add(result);
                    }
                    if (failures.Count > 0)
                        return new BackupResult
                        {
                            Failed = true,
                            Message = "备份失败：" + failures[0].Message +
                                      (failures.Count > 1 ? "（另有 " + (failures.Count - 1) + " 种语言）" : "")
                        };
                    if (created.Count > 0)
                        return new BackupResult
                        {
                            Created = true, Path = created[0].Path,
                            Message = "已备份 " + created.Count + " 种语言的本地文案"
                        };
                    if (duplicates.Count > 0)
                        return new BackupResult { Duplicate = true, Path = duplicates[0].Path, Message = "本地文案此前已备份" };
                    return new BackupResult { Message = "本地文案为空，无需备份" };
                }).ConfigureAwait(true);
            }
            var xml = CurrentDraftText();
            if (string.IsNullOrEmpty(xml)) return new BackupResult { Message = "没有可备份的本地文案" };
            return await Task.Run(() =>
                StudioStore.SnapshotDraft(Mod, xml, settings.HistoryLimit, BackupKind.Sync, null)).ConfigureAwait(true);
        }

        // ------------------------------------------------------------- languages
        private void RefreshLanguageList()
        {
            var active = Draft?.Language ?? "schinese";
            Languages.Clear();
            foreach (var code in UploadMetadata.Languages)
            {
                Draft.LocalizedTexts.TryGetValue(code, out var text);
                var bytes = Encoding.UTF8.GetByteCount(text?.Description ?? "");
                var item = new LanguageItem
                {
                    Code = code,
                    Name = UploadMetadata.LanguageName(code),
                    Bytes = bytes,
                    IsActive = code == active,
                    RemoteNewer = remoteNewerLanguages.Contains(code)
                };
                item.Badge = item.RemoteNewer ? "远端较新" : bytes == 0 ? "空" : code == active ? "编辑中" : "已填写";
                item.Tone = item.RemoteNewer ? "warn" : bytes == 0 ? "muted" : "ok";
                Languages.Add(item);
            }
            ActiveLanguageName = UploadMetadata.LanguageName(active);
        }

        // ------------------------------------------------------------- publish
        internal async Task<PublishRequest> PreparePublishAsync()
        {
            if (Mod == null || Draft == null) throw new InvalidOperationException("尚未选择 Mod。");
            if (!await SaveAsync(true).ConfigureAwait(true))
                throw new InvalidOperationException("草稿保存失败。请根据保存提示处理后再发布。");
            var fields = SelectedFields();
            if (fields == 0) throw new InvalidOperationException("没有选择任何要提交的内容。");
            if ((fields & UploadFields.Title) != 0 && string.IsNullOrWhiteSpace(Draft.Title))
                throw new InvalidOperationException("标题不能为空。");
            if ((fields & UploadFields.Description) != 0 && string.IsNullOrWhiteSpace(Draft.Description))
                throw new InvalidOperationException("描述为空，不能覆盖远端描述。请先填写描述或取消勾选。");
            var direct = settings.UseDirectSteam && steam.TryEnsureReady();
            var fallbackFields = UploadFields.Content | UploadFields.Cover | UploadFields.ChangeNote | UploadFields.Visibility;
            var fallback = settings.UseDirectSteam && !direct && IsBound && (fields & UploadFields.Content) != 0
                && (fields & ~fallbackFields) == 0 && SteamCmdUploader.IsConfigured(settings);
            if (settings.UseDirectSteam && !direct && !fallback)
                throw new InvalidOperationException(steam.LastError +
                    "\n也可以在设置中配置 SteamCMD，切换上传方式。");
            if (!direct && (fields & UploadFields.Content) == 0)
                throw new InvalidOperationException("SteamCMD 模式需要包含 Mod 文件；只改发布信息请启用直接 Steam 模式。");
            if (!direct && !SteamCmdUploader.IsConfigured(settings))
                throw new InvalidOperationException("请在设置中确认 steamcmd.exe 路径并填写 Steam 账号名。");

            var request = new PublishRequest { Fields = fields, ViaSteamCmd = !direct };
            if (fallback) request.Warnings.Add("直接 Steam 连接失败，本次确认后将改用 SteamCMD。\n" + steam.LastError);

            if (IsBound && (fields & (UploadFields.Title | UploadFields.Description)) != 0)
            {
                if ((!RemoteVerified || FreshRemote(Language)?.Source != "steam") && steam.DirectReady)
                {
                    try { await RefreshRemoteAsync(true, false).ConfigureAwait(true); }
                    catch { }
                }
                if (!RemoteVerified)
                {
                    request.NeedsRemoteAck = true;
                    request.RemoteAckMessage =
                        "未能核对远端内容（Steam 未连接或读取失败）。继续提交可能覆盖你在网页上做的修改。";
                }
                else if (remoteNewerLanguages.Contains(Language))
                {
                    request.NeedsRemoteAck = true;
                    request.RemoteAckMessage =
                        "远端描述在本地上次同步后被修改过。继续提交会用本地版本覆盖它。";
                }
            }

            var metadata = Draft.Copy();
            metadata.Exclude = ComposeExclude();
            metadata.Preview = (fields & UploadFields.Cover) != 0 ? Draft.Preview : "";
            metadata.IncludeContent = (fields & UploadFields.Content) != 0;
            var binding = Binding.Copy();
            request.Plan = await Task.Run(() => PackageBuilder.Build(Mod, metadata, binding,
                StagingRoot.Resolve(settings), fields)).ConfigureAwait(true);
            request.Plan.SelectedFields = fields;
            request.Warnings.AddRange(request.Plan.Warnings);
            request.Summary = "上传方式：" + (request.ViaSteamCmd ? "SteamCMD" : "直接 Steam") +
                "\n" + BuildSummary(request.Plan, fields);
            return request;
        }

        private string BuildSummary(UploadPlan submission, UploadFields fields)
        {
            var lines = new List<string>();
            if (submission.IsNew) lines.Add("将新建一个工坊条目（默认私密）。");
            else lines.Add("将更新条目 " + submission.Binding.ItemId + "。");
            if ((fields & UploadFields.Content) != 0)
                lines.Add("文件包：" + submission.Files.Count + " 个文件 · " + FormatSize(submission.TotalBytes) +
                          "（会替换工坊上的整个内容目录）");
            if ((fields & UploadFields.Title) != 0) lines.Add("标题：" + submission.Metadata.Title);
            if ((fields & UploadFields.Description) != 0)
                lines.Add("描述：" + submission.Metadata.Language + " · " + Encoding.UTF8.GetByteCount(submission.Metadata.Description).ToString("N0") + " 字节");
            if ((fields & UploadFields.Tags) != 0) lines.Add("标签：" + string.Join(" · ", submission.Metadata.TagList));
            if ((fields & UploadFields.Visibility) != 0) lines.Add("可见性：" + VisibilityName(submission.Metadata.Visibility));
            if ((fields & UploadFields.Cover) != 0) lines.Add("封面：" + Path.GetFileName(ResolvePath(submission.Metadata.Preview)));
            if ((fields & UploadFields.ChangeNote) != 0) lines.Add("更新说明：" + TrimPreview(submission.Metadata.ChangeNote, 60));
            return string.Join("\n", lines);
        }

        internal async Task<PublishResult> ExecutePublishAsync(PublishRequest request, IProgress<string> progress,
            CancellationToken token)
        {
            if (request?.Plan == null) return new PublishResult { Message = "没有可提交的内容。" };
            IsBusy = true;
            BusyText = "正在上传…";
            Progress = 0;
            var planToSend = request.Plan;
            try
            {
                if (!request.ViaSteamCmd)
                {
                    var result = await steam.UploadAsync(planToSend, store, progress, token).ConfigureAwait(true);
                    if (!result.Success) StudioLog.Warn("发布失败：" + result.Message);
                    if (!result.Success) return new PublishResult
                    {
                        Success = false, Uncertain = result.Uncertain, LegalRequired = result.LegalRequired,
                        ItemId = result.ItemId, Message = result.Message
                    };
                    await AfterSuccessfulPublishAsync(planToSend, request.Fields).ConfigureAwait(true);
                    return new PublishResult { Success = true, ItemId = result.ItemId, Message = result.Message };
                }

                var latest = store.LoadBinding(Mod);
                if (latest.ItemId != planToSend.Binding.ItemId || latest.CreationPending)
                    throw new InvalidOperationException("本地绑定已变化，请重新准备发布。");
                var outcome = await steam.UploadViaSteamCmdAsync(planToSend,
                    message => StudioLog.Info("[SteamCMD] " + message)).ConfigureAwait(true);
                if (outcome.ItemId != 0 && latest.ItemId == 0)
                {
                    latest.ItemId = outcome.ItemId;
                    latest.SeedLocalDescriptions(null);
                    store.SaveBinding(Mod, latest);
                }
                if (!outcome.Success) return new PublishResult
                {
                    Success = false, ItemId = outcome.ItemId, Message = outcome.Message
                };
                latest.LastUploadedUtc = DateTime.UtcNow.ToString("O");
                if (planToSend.Metadata.IncludeContent)
                {
                    latest.ContentHash = planToSend.ContentHash;
                    latest.UploadedFiles = planToSend.Files.Select(file => file.Copy()).ToList();
                    latest.ContentReceiptUpdated = true;
                }
                planToSend.Binding = latest;
                planToSend.RememberPublishedDescription();
                try { store.SaveBinding(Mod, latest); }
                catch (Exception e) { StudioLog.Warn("SteamCMD 上传成功，但记录写入失败：" + e.Message); }
                await AfterSuccessfulPublishAsync(planToSend, request.Fields).ConfigureAwait(true);
                return new PublishResult { Success = true, ItemId = outcome.ItemId, Message = outcome.Message };
            }
            catch (Exception e)
            {
                StudioLog.Error("发布失败：" + e);
                return new PublishResult { Success = false, Message = e.Message };
            }
            finally
            {
                IsBusy = false;
                BusyText = "";
                Progress = 0;
                planToSend.Dispose();
                request.Plan = null;
            }
        }

        private async Task AfterSuccessfulPublishAsync(UploadPlan submission, UploadFields fields)
        {
            try
            {
                Binding = store.LoadBinding(Mod);
            }
            catch (Exception e)
            {
                StudioLog.Warn("发布后读取绑定失败：" + e.Message);
            }

            var metadata = submission.Metadata;
            var itemId = submission.Binding.ItemId;
            var now = DateTime.UtcNow.ToString("O");
            if (Studio.LastUploaded == null || Studio.LastUploaded.ItemId != itemId)
                Studio.LastUploaded = new UploadSnapshot { ItemId = itemId };
            var uploaded = Studio.LastUploaded;
            uploaded.ItemId = itemId;
            uploaded.Utc = now;
            if ((fields & UploadFields.Title) != 0 || (fields & UploadFields.Description) != 0)
            {
                var text = uploaded.Language(metadata.Language);
                if ((fields & UploadFields.Title) != 0) text.Title = metadata.Title;
                if ((fields & UploadFields.Description) != 0) text.Description = metadata.Description;
            }
            if ((fields & UploadFields.Tags) != 0) uploaded.Tags = metadata.Tags;
            if ((fields & UploadFields.Visibility) != 0) uploaded.Visibility = metadata.Visibility.ToString();
            if ((fields & UploadFields.ChangeNote) != 0) uploaded.ChangeNote = metadata.ChangeNote;
            if ((fields & UploadFields.Cover) != 0) uploaded.CoverHash = submission.PreviewHash ?? CurrentCoverHash();
            if ((fields & UploadFields.Content) != 0) uploaded.ContentHash = submission.ContentHash ?? "";

            if (Studio.Remote == null || Studio.Remote.ItemId != itemId)
                Studio.Remote = new RemoteSnapshot { ItemId = itemId };
            Studio.Remote.ItemId = itemId;
            Studio.Remote.FetchedUtc = now;
            var remote = Studio.Remote.Language(metadata.Language);
            if ((fields & UploadFields.Title) != 0) remote.Title = metadata.Title;
            if ((fields & UploadFields.Description) != 0) remote.Description = metadata.Description;
            remoteNewerLanguages.Remove(metadata.Language);
            RemoteNewer = remoteNewerLanguages.Count > 0;
            RemoteVerified = true;
            RemoteStatus = "已发布 · " + DateTime.Now.ToString("HH:mm");
            RemoteTone = "ok";

            try { StudioStore.Save(Mod, Studio); }
            catch (Exception e) { StudioLog.Warn("保存发布基线失败：" + e.Message); }

            IsDirty = false;
            UpdateSaveStatus("已发布 " + DateTime.Now.ToString("HH:mm:ss"), "ok");
            UpdateBindingTexts();
            RecomputeChanges();
            RefreshLanguageList();
            planDirty = true;
            DisposePlan();
            _ = BuildPlanAsync(true);
            Refreshed?.Invoke();
            StudioLog.Success("发布成功 · 条目 " + itemId);
        }

        // ------------------------------------------------------------- binding
        internal async Task<(bool Ok, string Message, RemoteItemInfo Info)> VerifyItemAsync(ulong id)
        {
            RemoteItemInfo info;
            if (settings.UseDirectSteam) steam.TryEnsureReady();
            if (steam.DirectReady)
            {
                try
                {
                    info = await steam.QueryAsync(id, Language, CancellationToken.None).ConfigureAwait(true);
                }
                catch (Exception e)
                {
                    info = new RemoteItemInfo { Id = id, Error = e.Message };
                }
            }
            else
            {
                info = await SteamWeb.FetchAsync(id, settings.Proxy, CancellationToken.None).ConfigureAwait(true);
            }
            if (!info.Ok) return (false, string.IsNullOrWhiteSpace(info.Error) ? "无法读取条目" : info.Error, info);
            if (info.ConsumerAppId != UploadSession.AppId)
                return (false, "条目 " + id + " 属于 AppID " + info.ConsumerAppId + "，不是《" + settings.ActiveGame.Name + "》。", info);
            return (true, "", info);
        }

        internal async Task BindAsync(ulong id, bool verify)
        {
            if (Mod == null) return;
            var state = store.LoadBinding(Mod);
            if (state.ItemId != id)
            {
                state.ItemId = id;
                state.LastUploadedUtc = "";
                state.ContentHash = "";
                state.UploadedFiles = null;
                state.PublishedDescriptions.Clear();
                state.SeedLocalDescriptions(Draft);
                selectionOverrides.Clear();
                ClearRemoteCache();
            }
            state.CreationPending = false;
            store.SaveBinding(Mod, state);
            Binding = state;
            if (Studio.LastUploaded != null && Studio.LastUploaded.ItemId != id) Studio.LastUploaded = null;
            if (Studio.Remote != null && Studio.Remote.ItemId != id) Studio.Remote = null;
            StudioStore.Save(Mod, Studio);
            UpdateBindingTexts();
            RecomputeChanges();
            Refreshed?.Invoke();
            StudioLog.Info("已绑定条目 " + id);
            await BuildPlanAsync(true);
            if (verify) await RefreshRemoteAsync(false);
        }

        internal void Unbind()
        {
            if (Mod == null) return;
            var state = new BindingState { ModId = Mod.Id };
            store.SaveBinding(Mod, state);
            Binding = state;
            Studio.LastUploaded = null;
            Studio.Remote = null;
            StudioStore.Save(Mod, Studio);
            selectionOverrides.Clear();
            ClearRemoteCache();
            UpdateBindingTexts();
            RecomputeChanges();
            Refreshed?.Invoke();
            StudioLog.Info("已解除绑定");
        }

        internal void OpenWorkshop()
        {
            if (ItemId == 0)
            {
                Notice?.Invoke("还没有绑定工坊条目", "warn");
                return;
            }
            var error = UrlLauncher.Open(WorkshopUrl);
            if (error.Length > 0) Notice?.Invoke("无法打开浏览器：" + error, "error");
        }

        internal void OpenSts2ReviewPolicy()
        {
            var error = UrlLauncher.Open(WorkshopReview.Sts2PolicyUrl);
            if (error.Length > 0) Notice?.Invoke("无法打开浏览器：" + error, "error");
        }

        internal void OpenFolder()
        {
            if (Mod == null) return;
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Mod.Directory + "\"") { UseShellExecute = true }); }
            catch (Exception e) { Notice?.Invoke("无法打开文件夹：" + e.Message, "error"); }
        }

        internal void SetActivePagePublic(string page) => SetActivePage(page);

        /// <summary>Drops everything cached from the previous Workshop item's reads.</summary>
        private void ClearRemoteCache()
        {
            freshRemote.Clear();
            fallbackRemoteLanguages.Clear();
            remoteNewerLanguages.Clear();
            RemoteVerified = false;
            RemoteNewer = false;
        }
    }
}
