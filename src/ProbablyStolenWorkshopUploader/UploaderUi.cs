using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProbablyStolenWorkshopUploader.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static ProbablyStolenWorkshopUploader.Core.Text;

namespace ProbablyStolenWorkshopUploader
{
    internal sealed partial class UploaderUi : IDisposable
    {
        private const string WindowId = "ps_workshop_uploader";
        private readonly UploaderHost host;
        private CustomUIManager manager;
        private CustomUIWindow window;
        private CustomUIElement status, progress, bindingLabel;
        private RectTransform body;
        private CanvasGroup editor, toolbar;
        private readonly List<LocalMod> mods = new List<LocalMod>();
        private LocalMod selected;
        private UploadMetadata metadata;
        private BindingState binding;
        private UploadPlan plan;
        private string pathInput = "", idInput = "";
        private bool review, confirmed, needsStatus = true, operationObserved;
        private CustomUIElement submitButton, completedButton, tagSummary, rulesButton, detailsButton, previewButton;
        private Texture2D coverTexture;
        private Sprite coverSprite;
        private readonly ToolbarIcons icons = new ToolbarIcons();

        internal UploaderUi(UploaderHost host)
        {
            this.host = host;
            host.Session.Changed = () => { needsStatus = true; operationObserved |= host.Session.Busy; };
        }

        private bool Open => window != null && window.IsAlive && window.root.activeInHierarchy;
        internal void Toggle()
        {
            if (AuxiliaryOpen || pickingCover) return;
            if (Open) { SaveDraft(); manager.CloseWindow(WindowId); return; }
            Reopen();
        }

        internal void Reopen()
        {
            if (AuxiliaryOpen || pickingCover) return;
            if (CustomUIManager.Instance == null)
            { host.Session.Message(T("界面尚未就绪，请进入主菜单后重试。", "UI is not ready; try again at the main menu.")); return; }
            SaveDraft();
            if (manager != null && window != null && window.IsAlive) manager.CloseWindow(WindowId);
            manager = CustomUIManager.Instance;
            var b = manager.CreateWindow(WindowId, T("创意工坊上传器", "Workshop Uploader"), "overlay", null)
                .UseMetaPrefabs().SetSize(1080, 760).SetDraggable(true).SetCloseOnEscape()
                .OnClose(() => CloseUploaderWindows(false, true)).Center();
            window = b.Handle;
            if (window?.ContentRoot == null) throw new InvalidOperationException("Native window content is unavailable.");
            var fitter = window.Rect.GetComponent<ContentSizeFitter>();
            if (fitter != null) fitter.enabled = false;
            Layout(window.ContentRoot, -1, -1, 1, 1);
            ConfigureWorkspace(window, 1080, 760);
            if (mods.Count == 0 && !host.Session.Busy) Scan(false);
            b.BeginColumn(6);
            ShadeFixedRegion(b.CurrentContainer);
            BuildToolbar(b);
            b.BeginRow(8);
            b.AddLabel("", "binding");
            bindingLabel = b.Last;
            Size(bindingLabel, -1, 30);
            b.AddFlexibleSpace();
            b.AddButton(T("打开创意工坊界面", "Open Workshop page"),
                () => OpenUrl("https://steamcommunity.com/sharedfiles/filedetails/?id=" + host.Session.CompletedItemId));
            completedButton = b.Last;
            Size(completedButton, 230, 36);
            completedButton.SetVisible(host.Session.CompletedItemId != 0);
            b.End();
            BuildNavigation(b);
            b.End();
            b.BeginColumn(6);
            body = b.CurrentContainer;
            Layout(body, -1, 0, 1, 1);
            b.End();
            b.BeginColumn(4);
            ShadeFixedRegion(b.CurrentContainer);
            b.AddSeparator();
            b.AddLabel("", "status");
            status = b.Last;
            Size(status, -1, 62);
            if (status.text != null) status.text.richText = false;
            b.AddLabel("", "progress");
            progress = b.Last;
            Size(progress, -1, 28);
            b.BeginRow(8);
            Icon(b, manager.spriteSteam, () => OpenPage(), T("工坊条目", "Workshop item"));
            b.AddButton(T("保存草稿", "Save draft"), () => Run(() =>
            { SaveDraftChecked(); host.Session.Message(T("草稿已保存。", "Draft saved.")); }));
            Size(b.Last, 144, 36);
            b.AddFlexibleSpace();
            b.AddButton(T("发布信息", "Details"), () => ShowPage(false));
            detailsButton = b.Last;
            Size(detailsButton, 144, 36);
            b.AddButton(T("上传预览", "Upload preview"), Preview);
            previewButton = b.Last;
            Size(previewButton, 160, 36);
            b.End();
            b.End();
            BuildBody();
            ApplyFont(window.root);
            needsStatus = true;
        }

        private void BuildToolbar(CustomUIBuilder b)
        {
            b.BeginColumn(6);
            Layout(b.CurrentContainer, -1, -1, 1, 0);
            toolbar = b.CurrentContainer.gameObject.AddComponent<CanvasGroup>();
            toolbar.interactable = !host.Session.Busy;
            b.BeginRow(8);
            var options = mods.Select(m => m.Label).ToList();
            if (options.Count == 0) options.Add(T("未找到本地 Mod", "No local mods found"));
            var index = Math.Max(0, mods.FindIndex(m => m.Directory == selected?.Directory));
            b.AddDropdown(options, index, i => { if (i < mods.Count) Select(mods[i]); }, "mods");
            Size(b.Last, -1, 38);
            b.Last.SetFlexible(1, 0);
            Icon(b, manager.spriteMagnifier, () => Run(() => { Scan(true); Reopen(); }), T("刷新本地 Mod", "Refresh local mods"));
            Icon(b, manager.spriteFile, () => Run(() => OpenUrl(new Uri(selected?.Directory ?? host.ModsRoot).AbsoluteUri)),
                T("打开 Mod 目录", "Open mod folder"));
            LanguageButton(b, host.SetLanguage);
            Icon(b, manager.spriteSetting, () => OpenSettings(), T("上传器设置", "Uploader settings"));
            b.End();
            b.End();
        }

        private void Scan(bool announce)
        {
            if (host.Session.Busy) return;
            SaveDraftChecked();
            var errors = new List<string>();
            var result = ProjectStore.Scan(host.ModsRoot, errors);
            var previous = selected?.Directory;
            mods.Clear();
            mods.AddRange(result);
            var next = mods.FirstOrDefault(m => m.Directory == previous) ?? mods.FirstOrDefault();
            if (next != null) Load(next);
            else { selected = null; metadata = null; binding = null; DropPlan(); }
            if (announce || errors.Count != 0)
                host.Session.Message(T("本地 Mod：", "Local mods: ") + mods.Count +
                    (errors.Count == 0 ? "" : "\n" + string.Join("\n", errors.Take(2))));
        }

        private void Select(LocalMod mod) => Run(() => { SelectChecked(mod); Reopen(); });
        private void SelectChecked(LocalMod mod)
        {
            if (host.Session.Busy) throw new InvalidOperationException(T("请等待上传完成。", "Wait until the upload finishes."));
            SaveDraftChecked();
            Load(mod);
        }
        private void Load(LocalMod mod)
        {
            var state = host.Store.LoadBinding(mod);
            var draft = host.Store.LoadMetadata(mod);
            DropPlan();
            selected = mod;
            binding = state;
            metadata = draft;
            pathInput = mod.Directory;
            idInput = state.ItemId == 0 ? "" : state.ItemId.ToString();
            review = false;
        }

        private void ShowPage(bool preview)
        {
            if (host.Session.Busy) return;
            review = preview;
            BuildBody();
        }

        private void BuildBody()
        {
            if (body == null || closingWindows) return;
            try { BuildBodyContents(); }
            catch
            {
                SuspendAfterFault();
                throw;
            }
        }

        private void BuildBodyContents()
        {
            if (body == null) return;
            if (plan == null) review = false;
            sectionAnchors.Clear();
            detailsButton?.SetText(review ? T("返回编辑", "Back to edit") : T("发布信息", "Details"));
            DestroyCover();
            CustomUIBuilder.ClearContainer(body);
            var b = new CustomUIBuilder(manager, window, body);
            submitButton = null;
            editor = body.GetComponent<CanvasGroup>() ?? body.gameObject.AddComponent<CanvasGroup>();
            editor.interactable = !host.Session.Busy;
            if (selected == null || metadata == null)
            {
                b.AddLabel(T("没有可上传的 Mod。", "No mod selected."));
                return;
            }
            if (review && plan != null) BuildReview(b);
            else BuildDetails(b);
            ApplyFont(body.gameObject);
            RefreshBinding();
            CustomUIBuilder.RebuildLayout(window.Rect);
        }

        private void BuildDetails(CustomUIBuilder b)
        {
            b.BeginScrollFlexible(100);
            b.AddLabel(selected.Id + " · " + selected.Version);
            Small(b.Last, 26);
            sectionAnchors["details"] = b.Last.Rect;
            b.BeginRow(8);
            Label(b, T("正在编辑的语言", "Editing language"));
            SystemFontFallback.AttachToLoaded();
            b.AddDropdown(UploadMetadata.Languages.Select(UploadMetadata.LanguageName).ToList(),
                Math.Max(0, Array.IndexOf(UploadMetadata.Languages, metadata.Language)), i => Run(() =>
                {
                    if (host.Session.Busy) return;
                    try
                    {
                        var next = metadata.Copy();
                        next.SwitchLanguage(UploadMetadata.Languages[i]);
                        host.Store.SaveMetadata(selected, next);
                        metadata = next;
                        Dirty();
                    }
                    finally { RebuildPreservingScroll(); }
                }));
            Size(b.Last, 250, 36);
            b.Last.SetTooltip(T("各语言分别保存标题与描述；每次提交当前语言。", "Title and description are saved per language; each submission uses the selected language."));
            b.End();
            Field(b, T("标题", "Title"), metadata.Title, v => { metadata.Title = v; Dirty(); });
            b.BeginRow(8);
            Label(b, T("描述 · Steam BBCode", "Description · Steam BBCode"));
            b.AddFlexibleSpace();
            b.AddButton(T("同步远端", "Sync from Workshop"), SyncDescription);
            Size(b.Last, 180, 34);
            b.Last.SetInteractable(binding?.ItemId > 0 && binding?.CreationPending != true && !host.Session.Busy);
            b.AddButton(T("套用模板", "Use template"), () => OpenTemplates(TemplateKind.Publishing,
                fill => ApplyDraftTemplate(TemplateKind.Publishing, fill)));
            Size(b.Last, 150, 34);
            b.AddButton(T("打开编辑器", "Open editor"), () => OpenTextEditor(false));
            Size(b.Last, 150, 34);
            b.End();
            AddTextField(b, metadata.Description, v => { metadata.Description = v; Dirty(); }, 148);
            Label(b, T("可见性", "Visibility"));
            b.AddDropdown(new List<string> { T("公开", "Public"), T("仅好友", "Friends only"), T("私密", "Private"), T("不公开列出", "Unlisted") },
                (int)metadata.Visibility, i => { metadata.Visibility = (Visibility)i; Dirty(); });
            Size(b.Last, -1, 36);
            BuildTagField(b);
            Label(b, T("封面路径（PNG / JPEG）", "Preview path (PNG / JPEG)"));
            b.BeginRow(8);
            AddTextField(b, metadata.Preview, v => { metadata.Preview = v; Dirty(); }, 36);
            var previewInput = b.Last;
            Icon(b, manager.spriteFile, () => PickCover(previewInput), T("浏览图片…", "Browse image…"));
            b.End();
            b.BeginRow(8);
            sectionAnchors["changes"] = b.CurrentContainer;
            Label(b, T("本次更新说明", "Change note"));
            b.AddFlexibleSpace();
            b.AddButton(T("新建", "New"), () => OpenTextEditor(true, true));
            Size(b.Last, 100, 34);
            b.AddButton(T("套用模板", "Use template"), () => OpenTemplates(TemplateKind.ChangeNote,
                fill => ApplyDraftTemplate(TemplateKind.ChangeNote, fill)));
            Size(b.Last, 150, 34);
            b.AddButton(T("编辑", "Edit"), () => OpenTextEditor(true));
            Size(b.Last, 100, 34);
            b.End();
            AddTextField(b, metadata.ChangeNote, v => { metadata.ChangeNote = v; Dirty(); }, 208);
            b.End();
        }

        private void BuildReview(CustomUIBuilder b)
        {
            b.BeginScrollFlexible(100);
            b.AddHeader(plan.IsNew ? T("新建条目", "Create item") : T("更新条目：", "Update item: ") + plan.Binding.ItemId);
            Small(b.Last, 32);
            Plain(b, T("标题：", "Title: ") + plan.Metadata.Title);
            Plain(b, T("可见性：", "Visibility: ") + VisibilityName(plan.Metadata.Visibility)
                + " · " + UploadMetadata.LanguageName(plan.Metadata.Language));
            Plain(b, T("标签：", "Tags: ") + string.Join(", ", plan.Metadata.TagList));
            if (plan.PreviewPath != null)
            {
                coverTexture = new Texture2D(2, 2);
                if (ImageConversion.LoadImage(coverTexture, File.ReadAllBytes(plan.PreviewPath), true))
                {
                    coverSprite = Sprite.Create(coverTexture, new Rect(0, 0, coverTexture.width, coverTexture.height),
                        new Vector2(0.5f, 0.5f));
                    b.AddImage(coverSprite, 200, 112);
                    if (b.Last.image != null) b.Last.image.preserveAspect = true;
                }
            }
            b.AddSeparator();
            if (!plan.Metadata.IncludeContent) Plain(b, T("仅更新发布信息，远端 Mod 文件保留。", "Metadata only. Remote mod files are retained."));
            else
            {
                Plain(b, $"{plan.Files.Count} " + T("个文件", "files") + $" · {plan.TotalBytes / 1048576d:0.00} MiB"
                    + (plan.ContentHash == plan.Binding.ContentHash ? T(" · 与上次上传内容一致", " · Same content as last upload") : ""));
                Plain(b, plan.FileComparisonKnown
                    ? T("橙色：新增或修改", "Orange: new or modified") + $" ({plan.Files.Count(f => f.Changed)})" +
                        (plan.RemovedFiles == 0 ? "" : T(" · 已移除：", " · Removed: ") + plan.RemovedFiles)
                    : T("旧记录缺少逐文件基准，暂将文件标橙；成功上传后可精确比较。",
                        "No per-file baseline in the old record. Orange is provisional until a successful upload."), 42);
                foreach (var file in plan.Files)
                {
                    b.BeginRow(10);
                    Plain(b, file.Path, 26);
                    if (file.Changed && b.Last.text != null) b.Last.text.color = new Color(1f, .58f, .16f, 1f);
                    Plain(b, $"{file.Size:N0} B", 26);
                    Size(b.Last, 160, 26);
                    b.Last.SetFlexible(0, 0);
                    b.End();
                }
                // 描述与更新说明也属于本次上传的内容，列在这里让“要提交什么”一目了然。
                b.AddSeparator();
                Plain(b, T("描述文本（随条目一起提交）", "Description (submitted with the item)"), 26);
                Plain(b, string.IsNullOrWhiteSpace(plan.Metadata.Description)
                    ? T("（空）", "(empty)") : plan.Metadata.Description, 95);
                if (plan.DescriptionUnchanged)
                    Plain(b, T("与上次发布一致，本次不重复上传描述字段。",
                        "Identical to the last upload; the description will not be sent again."), 26);
                Plain(b, T("更新说明", "Change note"), 26);
                Plain(b, string.IsNullOrWhiteSpace(plan.Metadata.ChangeNote)
                    ? T("（未填写）", "(empty)") : plan.Metadata.ChangeNote, 62);
                if (plan.Warnings.Count > 0)
                {
                    b.AddSeparator();
                    b.AddHeader(T("上架前检查", "Before uploading"));
                    Plain(b, T("这些问题不会阻止提交，但游戏可能拒绝加载这个 Mod；建议先修正 manifest.xml。",
                        "These issues do not block the submission, but the game may refuse to load this mod. Fix manifest.xml first."), 42);
                    foreach (var warning in plan.Warnings)
                    {
                        Plain(b, "· " + warning, 42);
                        if (b.Last.text != null) b.Last.text.color = new Color(1f, .72f, .2f, 1f);
                    }
                }
            }
            b.End();
            b.AddToggle(T("确认将以上内容提交到当前 Steam 账号", "Submit the reviewed content using the current Steam account"), false,
                value => { confirmed = value; UpdateSubmit(); });
            Size(b.Last, -1, 34);
            confirmed = false;
            b.BeginRow(8);
            b.AddFlexibleSpace();
            b.AddButton(plan.IsNew ? T("创建并上传", "Create & upload") : T("提交更新", "Submit update"),
                () => Run(() =>
                {
                    if (!confirmed || plan == null) return;
                    host.Session.Start(plan);
                    UpdateSubmit();
                }));
            submitButton = b.Last;
            Size(submitButton, 190, 38);
            UpdateSubmit();
            b.End();
        }

        private static string VisibilityName(Visibility v) => v switch
        {
            Visibility.Public => T("公开", "Public"), Visibility.FriendsOnly => T("仅好友", "Friends only"),
            Visibility.Unlisted => T("不公开列出", "Unlisted"), _ => T("私密", "Private")
        };
        private void Preview() => Run(() =>
        {
            if (host.Session.Busy || selected == null) return;
            SaveDraftChecked();
            DropPlan();
            binding = host.Store.LoadBinding(selected);
            plan = PackageBuilder.Build(selected, metadata, binding, host.StagingRoot);
            review = true;
            host.Session.Message(T("暂存包已准备。", "Staging package prepared."));
            BuildBody();
            LogUiState("Preview ready");
        });
        private void Dirty() { if (!host.Session.Busy) DropPlan(); }
        private void DropPlan()
        {
            confirmed = false;
            if (host.Session.Busy) return;
            try { plan?.Dispose(); }
            catch (Exception e) { Debug.LogWarning("[PS Workshop Uploader] Staging cleanup: " + e.Message); }
            plan = null;
        }

        internal void Tick()
        {
            if (uiFaulted || closingWindows) return;
            RefreshFullscreenBounds();
            TickTextEditor();
            TickAuxiliaryWindows();
            if (operationObserved && !host.Session.Busy)
            {
                operationObserved = false;
                confirmed = false;
                if (selected != null)
                    Run(() => { binding = host.Store.LoadBinding(selected); idInput = binding.ItemId == 0 ? "" : binding.ItemId.ToString(); });
                if (Open) BuildBody();
                if (WindowVisible(WindowId + "_settings") && !SettingsChildOpen) OpenSettings();
            }
            if (!Open) return;
            var rootGroup = window.root.GetComponent<CanvasGroup>();
            if (rootGroup != null) rootGroup.interactable = true;
            var interaction = window.ContentRoot.GetComponent<CanvasGroup>() ?? window.ContentRoot.gameObject.AddComponent<CanvasGroup>();
            interaction.interactable = !AuxiliaryOpen && !pickingCover;
            if (editor != null) editor.interactable = !host.Session.Busy;
            if (toolbar != null) toolbar.interactable = !host.Session.Busy;
            if (navigationGroup != null) navigationGroup.interactable = !host.Session.Busy;
            if (needsStatus)
            {
                status?.SetText(host.Session.Status);
                RefreshBinding();
                needsStatus = false;
            }
            progress?.SetText(host.Session.Busy ? host.Steam.Progress : "");
            completedButton?.SetVisible(host.Session.CompletedItemId != 0);
            detailsButton?.SetInteractable(!host.Session.Busy);
            previewButton?.SetInteractable(!host.Session.Busy && selected != null);
            UpdateSubmit();
        }
        private void UpdateSubmit() => submitButton?.SetInteractable(confirmed && !host.Session.Busy && plan != null);
        private void RefreshBinding()
        {
            if (selected == null) { bindingLabel?.SetText(""); return; }
            var id = binding?.ItemId ?? 0;
            bindingLabel?.SetText(binding?.CreationPending == true ? T("上次新建结果待确认", "Previous creation unresolved") :
                id == 0 ? T("未绑定 · 默认新建", "Unbound · New item") : "ID: " + id);
        }
        private void SaveDraft() => Run(SaveDraftChecked);
        private void SaveDraftChecked()
        {
            if (selected != null && metadata != null && !host.Session.Busy) host.Store.SaveMetadata(selected, metadata);
        }
        private void ConfirmUnbind() => Run(() =>
        {
            if (host.Session.Busy || selected == null || binding == null ||
                binding.ItemId == 0 && !binding.CreationPending) return;
            SaveDraftChecked();
            var target = selected;
            var id = binding.ItemId;
            var pending = binding.CreationPending;
            var b = manager.CreateWindow(WindowId + "_unbind",
                pending ? T("确认新建结果", "Resolve creation") : T("解除工坊绑定", "Unbind Workshop item"), "overlay", null)
                .UseMetaPrefabs().SetSize(520, 240).SetCloseOnEscape().SetDraggable(true).Center();
            Plain(b, pending ? T("请先检查“我的工坊”。若已有新条目，取消并绑定其 ID；只有确认没有条目时才清除此状态。",
                "Check My Workshop first. If an item exists, cancel and bind its ID. Clear this state only after confirming no item was created.") :
                T("解除本地绑定后，下次上传会创建新条目。现有条目保留。", "Unbinding makes the next upload create a new item. The existing item is retained."), 88);
            if (pending)
            {
                b.AddButton(T("我的工坊", "My Workshop"), () => OpenUrl("https://steamcommunity.com/my/myworkshopfiles/?appid=4348910"));
                Size(b.Last, 180, 32);
            }
            else Plain(b, "ID: " + id);
            b.BeginRow(10);
            b.AddButton(pending ? T("确认未创建条目", "No item was created") : T("确认解除", "Unbind"), () => Run(() =>
            {
                if (host.Session.Busy) return;
                var latest = host.Store.LoadBinding(target);
                if (latest.ItemId != id || latest.CreationPending != pending) throw new InvalidOperationException("Binding changed.");
                if (pending) host.Session.ResolveUncreated(target);
                else host.Session.Unbind(target);
                manager.CloseWindow(WindowId + "_unbind");
                if (selected?.Directory == target.Directory)
                {
                    Load(target);
                    if (Open) BuildBody();
                    if (WindowVisible(WindowId + "_settings")) OpenSettings();
                }
            }));
            Size(b.Last, 180, 38);
            b.AddButton(T("取消", "Cancel"), () => manager.CloseWindow(WindowId + "_unbind"));
            Size(b.Last, 120, 38);
            b.End();
            ApplyFont(b.Handle.root);
        });
        private void OpenPage()
        {
            ulong id = binding?.ItemId ?? 0;
            if (plan?.Mod.Directory == selected?.Directory && plan?.Binding.ItemId > 0) id = plan.Binding.ItemId;
            if (id == 0 && binding?.CreationPending == true)
            { OpenUrl("https://steamcommunity.com/my/myworkshopfiles/?appid=4348910"); return; }
            OpenUrl(id == 0 ? "https://steamcommunity.com/app/4348910/workshop/" :
                "https://steamcommunity.com/sharedfiles/filedetails/?id=" + id);
        }
        internal static void OpenUrl(string url)
        {
            if (url.StartsWith("https://", StringComparison.Ordinal) && SteamManager.Initialized && Steamworks.SteamUtils.IsOverlayEnabled())
                Steamworks.SteamFriends.ActivateGameOverlayToWebPage(url);
            else Application.OpenURL(url);
        }
        private void Run(Action action)
        {
            try { action(); }
            catch (Exception e)
            {
                Debug.LogError("[PS Workshop Uploader] " + e);
                host.Session.Message(e.Message);
            }
        }
        private static void Field(CustomUIBuilder b, string label, string value, Action<string> change, float height = 36)
        {
            Label(b, label);
            AddTextField(b, value, change, height);
        }
        private static void AddTextField(CustomUIBuilder b, string value, Action<string> change, float height)
        {
            b.AddInput("", TextEdit.NormalizeNewlines(value), null, null, change);
            Size(b.Last, -1, height);
            b.Last.SetFlexible(1, 0);
            if (b.Last.input != null)
            {
                b.Last.input.gameObject.AddComponent<UploaderInputScroll>();
                b.Last.input.contentType = TMP_InputField.ContentType.Standard;
                b.Last.input.lineType = height > 40 ? TMP_InputField.LineType.MultiLineNewline : TMP_InputField.LineType.SingleLine;
                b.Last.input.richText = false;
                b.Last.input.isRichTextEditingAllowed = true;
                b.Last.input.onFocusSelectAll = false;
                b.Last.input.restoreOriginalTextOnEscape = false;
                b.Last.input.lineLimit = 0;
                b.Last.input.characterLimit = 16000;
                b.Last.input.scrollSensitivity = 2;
                if (b.Last.input.placeholder is TMP_Text placeholder)
                    placeholder.alignment = height > 40 ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft;
                if (b.Last.input.textComponent != null)
                {
                    b.Last.input.textComponent.fontSize = 20;
                    b.Last.input.textComponent.enableAutoSizing = false;
                    b.Last.input.textComponent.richText = false;
                    b.Last.input.textComponent.parseCtrlCharacters = false;
                    b.Last.input.textComponent.fontStyle = FontStyles.Normal;
                    b.Last.input.textComponent.characterSpacing = 0;
                    b.Last.input.textComponent.lineSpacing = 0;
                    b.Last.input.textComponent.paragraphSpacing = 0;
                    b.Last.input.textComponent.overflowMode = TextOverflowModes.Overflow;
                    b.Last.input.textComponent.alignment = height > 40 ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft;
                }
                b.Last.input.gameObject.AddComponent<UploaderTextInput>().Initialize(b.Last.input);
            }
        }
        private static void Label(CustomUIBuilder b, string text)
        { b.AddLabel(text); Small(b.Last, 26); }
        private static void Plain(CustomUIBuilder b, string text, float height = 30)
        {
            b.AddLabel(text);
            Size(b.Last, -1, height);
            b.Last.SetFlexible(1, 0);
            if (b.Last.text != null) b.Last.text.richText = false;
        }
        private static void Icon(CustomUIBuilder b, Sprite sprite, Action click, string tooltip)
        { b.AddIconButton(sprite, 36, click); b.Last.SetTooltip(tooltip); Size(b.Last, 36, 36); }
        private void Tool(CustomUIBuilder b, string name, string tooltip, Action action)
        {
            b.AddButton("", action);
            Size(b.Last, 40, 36);
            if (b.Last.text != null) b.Last.text.gameObject.SetActive(false);
            AddButtonImage(b.Last, icons.Get(name));
            b.Last.SetTooltip(tooltip);
        }
        private static Image AddButtonImage(CustomUIElement element, Sprite sprite)
        {
            var root = new GameObject("uploader_icon", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            root.transform.SetParent(element.button != null ? element.button.transform : element.root.transform, false);
            root.GetComponent<LayoutElement>().ignoreLayout = true;
            var rect = (RectTransform)root.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(22, 22);
            var image = root.GetComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            image.preserveAspect = true;
            image.color = element.text != null ? element.text.color : Color.white;
            var color = image.color;
            color.a = 1;
            image.color = color;
            return image;
        }
        private static void LanguageButton(CustomUIBuilder b, Action click)
        {
            b.AddButton("EN/文", click);
            Size(b.Last, 84, 38);
            b.Last.SetTooltip(T("切换界面语言", "Switch interface language"));
            var font = FontLoader.Instance?.simplifiedChineseFont;
            if (font != null && b.Last.text != null)
            { b.Last.text.font = font; b.Last.text.fontSharedMaterial = font.material; }
        }
        private static void Small(CustomUIElement element, float height) => Size(element, -1, height);
        private static void Size(CustomUIElement element, float width, float height)
        {
            element.SetPreferredSize(width, height);
            if (element.Rect != null) Layout(element.Rect, width, height, width < 0 ? 1 : 0, 0);
            if (element.text != null)
            {
                element.text.fontSize = 20;
                element.text.characterSpacing = 0;
                element.text.enableAutoSizing = true;
                element.text.fontSizeMin = 14;
                element.text.fontSizeMax = 20;
                element.text.enableWordWrapping = true;
                element.text.overflowMode = TextOverflowModes.Ellipsis;
            }
        }
        private static void Layout(RectTransform rect, float width, float height, float flexW, float flexH)
        {
            var layout = rect.GetComponent<LayoutElement>() ?? rect.gameObject.AddComponent<LayoutElement>();
            layout.minWidth = width < 0 ? 0 : width;
            layout.preferredWidth = width;
            layout.flexibleWidth = flexW;
            layout.minHeight = height < 0 ? 0 : height;
            layout.preferredHeight = height;
            layout.flexibleHeight = flexH;
        }
        private static void ApplyFont(GameObject root)
        {
            var font = Core.Text.Chinese ? FontLoader.Instance?.simplifiedChineseFont : null;
            if (font == null || root == null) return;
            foreach (var text in root.GetComponentsInChildren<TMP_Text>(true))
            { text.font = font; text.fontSharedMaterial = font.material; text.characterSpacing = 0; }
        }
        private void DestroyCover()
        {
            if (coverSprite != null) UnityEngine.Object.Destroy(coverSprite);
            if (coverTexture != null) UnityEngine.Object.Destroy(coverTexture);
            coverSprite = null;
            coverTexture = null;
        }
        public void Dispose()
        {
            CloseUploaderWindows(false);
            icons.Dispose();
            DropPlan();
            host.Session.Changed = null;
        }
    }
}
