using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolenWorkshopUploader.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static ProbablyStolenWorkshopUploader.Core.Text;

namespace ProbablyStolenWorkshopUploader
{
    internal sealed partial class UploaderUi
    {
        private bool pickingCover;
        private readonly string[] editingWindows = { "_text", "_rules", "_tags", "_insert", "_settings", "_unbind", "_templates", "_replace", "_template_delete", "_sync" };
        private bool AuxiliaryOpen => manager != null && editingWindows.Any(s => WindowVisible(WindowId + s));

        private CustomUIBuilder Dialog(string suffix, string title, float width, float height)
        {
            manager = CustomUIManager.Instance;
            if (manager == null) throw new InvalidOperationException(T("界面尚未就绪。", "UI is not ready."));
            var b = manager.CreateWindow(WindowId + suffix, title, "overlay", null)
                .UseMetaPrefabs().SetSize(width, height).SetDraggable(true).SetCloseOnEscape().Center();
            var fitter = b.Handle.Rect.GetComponent<ContentSizeFitter>();
            if (fitter != null) fitter.enabled = false;
            var parent = b.Handle.Rect.parent as RectTransform;
            if (new[] { "_text", "_templates", "_settings", "_rules", "_tags" }.Contains(suffix))
                ConfigureWorkspace(b.Handle, width, height);
            else if (parent != null && parent.rect.width > 0)
                b.Handle.SetSize(Mathf.Min(width, parent.rect.width - 32), Mathf.Min(height, parent.rect.height - 32));
            Layout(b.Handle.ContentRoot, -1, -1, 1, 1);
            return b;
        }

        private void PickCover(CustomUIElement input) => Run(() =>
        {
            if (pickingCover || host.Session.Busy || selected == null) return;
            var target = metadata;
            var directory = selected.Directory;
            var generation = recoveryGeneration;
            pickingCover = true;
            try
            {
                WindowsFilePicker.SelectImage(target.Preview, directory, host.Dispatch, (path, error) => Run(() =>
                {
                    pickingCover = false;
                    if (generation != recoveryGeneration) return;
                    if (error != null) throw new InvalidOperationException(error);
                    if (string.IsNullOrEmpty(path)) return;
                    PackageBuilder.ValidatePreview(path);
                    target.Preview = path;
                    if (metadata == target)
                    {
                        Dirty();
                        if (input.IsAlive) input.SetString(path);
                        SaveDraftChecked();
                    }
                }));
            }
            catch { pickingCover = false; throw; }
        });

        private void SyncDescription() => Run(() =>
        {
            if (host.Session.Busy || selected == null || metadata == null) return;
            SaveDraftChecked();
            var target = selected;
            var draft = metadata;
            var itemId = host.Store.LoadBinding(target).ItemId;
            var generation = recoveryGeneration;
            host.Session.FetchAll(target, remote =>
            {
                if (generation != recoveryGeneration || !Open || selected != target || metadata != draft) return;
                if (remote.Count == 0)
                {
                    host.Session.Message(T("远端没有可同步的文本。", "The Workshop item has no text to sync."));
                    return;
                }
                var b = Dialog("_sync", T("同步远端文本", "Sync Workshop text"), 820, 620);
                Plain(b, T("将用下列远端文本覆盖所有语言的标题与描述；未列出的语言保持不变。",
                    "Titles and descriptions below replace every language; languages not listed stay untouched."), 46);
                b.BeginScrollFlexible(100);
                foreach (var entry in remote)
                {
                    Plain(b, UploadMetadata.LanguageName(entry.Language) + " · " + (entry.Title ?? ""), 28);
                    if (entry.Fallback)
                        Plain(b, T("Steam 未提供该语言译文（回退为英文），覆盖时会跳过。",
                            "Steam has no translation for this language (falls back to English); it will be skipped."), 34);
                    else
                        Plain(b, string.IsNullOrWhiteSpace(entry.Description)
                            ? T("（空描述）", "(empty)") : entry.Description, 62);
                }
                b.End();
                b.BeginRow(10);
                b.AddFlexibleSpace();
                b.AddButton(T("覆盖全部语言", "Replace all languages"), () => Run(() =>
                {
                    if (generation != recoveryGeneration || selected != target || host.Session.Busy) return;
                    var latest = host.Store.LoadBinding(target);
                    if (latest.ItemId != itemId || latest.CreationPending)
                        throw new InvalidOperationException(T("绑定已变化，请重新同步。", "Binding changed; sync again."));
                    var next = metadata.Copy();
                    foreach (var entry in remote)
                    {
                        if (entry.Fallback) continue;   // 回退成英文的条目不写回，避免污染该语言
                        next.SetLocalizedText(entry.Language, entry.Title, entry.Description);
                    }
                    var current = remote.Find(x => x.Language == next.Language);
                    if (current != null && !current.Fallback) { next.Title = current.Title; next.Description = current.Description; }
                    next.RememberLanguage();
                    host.Store.SaveMetadata(target, next);
                    metadata = next;
                    CloseTemplateDialog("_sync");
                    Dirty();
                    review = false;
                    RebuildPreservingScroll();
                    host.Session.Message(T("已用远端文本覆盖全部语言。", "All languages updated from the Workshop."));
                }));
                Size(b.Last, 220, 38);
                b.AddButton(T("取消", "Cancel"), () => CloseTemplateDialog("_sync"));
                Size(b.Last, 150, 38);
                b.End();
                ApplyFont(b.Handle.root);
                b.Show();
            });
        });
        private void BuildTagField(CustomUIBuilder b)
        {
            b.BeginRow(8);
            sectionAnchors["tags"] = b.CurrentContainer;
            Label(b, T("标签", "Tags"));
            b.AddFlexibleSpace();
            b.AddButton(T("选择 Steam 标签", "Select Steam tags"), OpenTags);
            Size(b.Last, 205, 34);
            b.End();
            AddTextField(b, metadata.Tags, v => { metadata.Tags = v; Dirty(); }, 36);
            tagSummary = b.Last;
        }

        private void UpdateRulesCount() => rulesButton?.SetText(T("管理条目", "Manage rules") +
            " (" + UploadMetadata.Rules(metadata?.Exclude).Count + ")");

        private void OpenExcludes() => Run(() =>
        {
            if (metadata == null || host.Session.Busy) return;
            var draft = metadata;
            var rules = UploadMetadata.Rules(draft.Exclude);
            var b = Dialog("_rules", T("额外排除规则", "Additional excludes"), 780, 600);
            Action rebuild = null;
            b.BeginRow(10);
            ShadeFixedRegion(b.CurrentContainer);
            var preset = 0;
            b.AddDropdown(ExcludePresets.Names(), 0, i => preset = i);
            Size(b.Last, -1, 38);
            b.Last.SetFlexible(1, 0);
            b.AddButton(T("加入预设", "Add preset"), () => { rules = ExcludePresets.Add(rules, preset); rebuild(); });
            Size(b.Last, 160, 38);
            b.End();
            b.BeginScrollFlexible(100);
            var list = b.CurrentContainer;
            b.End();
            rebuild = () =>
            {
                CustomUIBuilder.ClearContainer(list);
                var rows = new CustomUIBuilder(manager, b.Handle, list);
                for (int index = 0; index < rules.Count; index++)
                {
                    var i = index;
                    rows.BeginRow(8);
                    AddTextField(rows, rules[i], value => rules[i] = value, 38);
                    rows.AddCloseButton(() => { rules.RemoveAt(i); rebuild(); });
                    Size(rows.Last, 36, 36);
                    rows.Last.SetTooltip(T("删除条目", "Delete rule"));
                    rows.End();
                }
                ApplyFont(b.Handle.root);
                CustomUIBuilder.RebuildLayout(b.Handle.Rect);
            };
            b.BeginRow(10);
            ShadeFixedRegion(b.CurrentContainer);
            b.AddButton("+", () => { rules.Add(""); rebuild(); });
            Size(b.Last, 42, 38);
            b.Last.SetTooltip(T("新增规则", "Add rule"));
            b.AddFlexibleSpace();
            b.AddButton(T("应用", "Apply"), () => Run(() =>
            {
                if (host.Session.Busy) return;
                draft.Exclude = string.Join("\n", rules.SelectMany(UploadMetadata.Rules).Distinct(StringComparer.OrdinalIgnoreCase));
                if (metadata == draft) { Dirty(); SaveDraftChecked(); UpdateRulesCount(); }
                manager.CloseWindow(WindowId + "_rules");
            }));
            Size(b.Last, 150, 38);
            b.AddButton(T("取消", "Cancel"), () => manager.CloseWindow(WindowId + "_rules"));
            Size(b.Last, 120, 38);
            b.End();
            rebuild();
            b.Show();
        });
    }
}
