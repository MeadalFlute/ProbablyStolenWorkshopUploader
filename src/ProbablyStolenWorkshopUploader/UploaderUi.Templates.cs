using System;
using System.Linq;
using System.Text;
using ProbablyStolenWorkshopUploader.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static ProbablyStolenWorkshopUploader.Core.Text;

namespace ProbablyStolenWorkshopUploader
{
    internal sealed partial class UploaderUi
    {
        private void ApplyDraftTemplate(TemplateKind kind, TemplateText fill) => Run(() =>
        {
            if (metadata == null || selected == null || host.Session.Busy) return;
            var draft = metadata;
            bool replace = kind == TemplateKind.Publishing
                ? !string.IsNullOrEmpty(draft.Description) || !string.IsNullOrEmpty(fill.Title) && !string.IsNullOrEmpty(draft.Title)
                    || !string.IsNullOrEmpty(fill.Language) && fill.Language != draft.Language
                : !string.IsNullOrEmpty(draft.ChangeNote);
            ConfirmTemplateReplace(replace, () =>
            {
                if (metadata != draft || host.Session.Busy) return;
                var previousScroll = body != null ? body.GetComponentInChildren<ScrollRect>() : null;
                float position = previousScroll != null ? previousScroll.verticalNormalizedPosition : 1;
                CloseTemplateDialog("_templates");
                TemplateStore.Apply(draft, kind, fill);
                Dirty();
                SaveDraftChecked();
                review = false;
                if (Open)
                {
                    BuildBody();
                    var scroll = body.GetComponentInChildren<ScrollRect>();
                    if (scroll != null)
                    {
                        scroll.StopMovement();
                        scroll.verticalNormalizedPosition = position;
                        host.Dispatch(() =>
                        {
                            if (scroll == null || !scroll.isActiveAndEnabled) return;
                            CustomUIBuilder.RebuildLayout(window.Rect);
                            scroll.verticalNormalizedPosition = position;
                        });
                    }
                }
                host.Session.Message(T("已套用模板。", "Template applied."));
            }, kind == TemplateKind.Publishing && !string.IsNullOrEmpty(fill.Language)
                ? T("标题／描述语言将设为：", "Title/description language will be set to: ") + UploadMetadata.LanguageName(fill.Language)
                : null);
        });

        private void CloseTemplateDialog(string suffix)
        {
            var item = manager.GetWindow(WindowId + suffix);
            if (item != null && item.IsAlive)
            {
                var focus = EventSystem.current?.currentSelectedGameObject;
                if (focus != null && focus.transform.IsChildOf(item.root.transform))
                    EventSystem.current.SetSelectedGameObject(null);
                item.root.SetActive(false);
            }
            manager.CloseWindow(WindowId + suffix);
            TickAuxiliaryWindows();
        }

        private void ConfirmTemplateReplace(bool replace, Action apply, string note = null)
        {
            if (!replace) { apply(); return; }
            var b = Dialog("_replace", T("套用模板", "Apply template"), 620, 300);
            Plain(b, T("替换当前文本？上传草稿会在本地更新。", "Replace the current text? This updates the local draft.") +
                (string.IsNullOrEmpty(note) ? "" : "\n" + note), 120);
            b.BeginRow(10);
            b.AddButton(T("替换", "Replace"), () => Run(() =>
            {
                CloseTemplateDialog("_replace");
                apply();
            }));
            Size(b.Last, 150, 38);
            b.AddButton(T("取消", "Cancel"), () => CloseTemplateDialog("_replace"));
            Size(b.Last, 150, 38);
            b.End();
            ApplyFont(b.Handle.root);
            b.Show();
        }

        private void OpenTemplates(TemplateKind kind, Action<TemplateText> apply = null, string publishingLanguage = null) => Run(() =>
        {
            var templates = host.Templates.Load();
            var working = templates.ToDictionary(t => t.Id, t => t.Copy(), StringComparer.Ordinal);
            var options = templates.Where(t => t.Kind == kind).ToList();
            TextTemplate current = working[TemplateStore.Preferred(options, kind, publishingLanguage ?? metadata?.Language, host.English).Id];
            var b = Dialog("_templates", kind == TemplateKind.Publishing
                ? T("发布信息模板", "Description templates") : T("更新说明模板", "Change note templates"), 960, 740);
            b.BeginRow(10);
            ShadeFixedRegion(b.CurrentContainer);
            b.AddDropdown(options.Select(t => t.Name).ToList(), options.FindIndex(t => t.Id == current.Id), null);
            var selector = b.Last.dropdown;
            Size(b.Last, -1, 36);
            b.AddDropdown(TemplateStore.Languages.Select(LanguageLabel).ToList(),
                Math.Max(0, Array.IndexOf(TemplateStore.Languages, current.Language)), null);
            var languageSelector = b.Last.dropdown;
            Size(b.Last, 220, 36);
            b.Last.SetTooltip(T("模板正文语言", "Template text language"));
            b.End();
            Field(b, T("模板名称", "Template name"), current.Name, value => current.Name = value);
            var nameInput = b.Last.input;
            if (nameInput != null) nameInput.characterLimit = 100;
            TMP_InputField titleInput = null;
            if (kind == TemplateKind.Publishing)
            {
                Field(b, T("标题模板（可留空）", "Title template (optional)"), current.Title, value => current.Title = value);
                titleInput = b.Last.input;
            }
            Label(b, T("模板正文 · Steam BBCode", "Template body · Steam BBCode"));
            AddTextField(b, current.Body, value => current.Body = value, 180);
            var bodyInput = b.Last.input;
            Layout(b.Last.Rect, -1, 0, 1, 1);
            b.BeginColumn(6);
            ShadeFixedRegion(b.CurrentContainer);
            b.AddLabel("");
            var message = b.Last;
            Size(message, -1, 92);
            if (message.text != null) message.text.richText = false;
            CustomUIElement saveButton = null, deleteButton = null;
            b.BeginRow(10);
            b.AddButton(T("新建模板", "New template"), () =>
            {
                current = new TextTemplate { Id = Guid.NewGuid().ToString("N"), Kind = kind,
                    Name = T("我的模板", "My template"), Title = "", Body = "",
                    Language = current.Language };
                working[current.Id] = current;
                options.Add(current);
                ReloadOptions(current.Id);
                LoadFields();
            });
            Size(b.Last, 180, 38);
            b.AddButton(T("保存模板", "Save template"), () => Run(() =>
            {
                var saved = current.Copy();
                if (saved.BuiltIn) { saved.Id = Guid.NewGuid().ToString("N"); saved.BuiltIn = false; }
                var proposed = templates.Where(t => t.Id != saved.Id).Select(t => t.Copy()).ToList();
                proposed.Add(saved);
                host.Templates.Save(proposed);
                templates = proposed;
                working[saved.Id] = saved.Copy();
                if (!options.Any(t => t.Id == saved.Id)) options.Add(saved);
                current = working[saved.Id];
                ReloadOptions(saved.Id);
                LoadFields();
                ShowHint(T("模板已保存。", "Template saved."));
            }));
            saveButton = b.Last;
            Size(saveButton, 180, 38);
            b.AddButton(T("删除模板", "Delete template"), () => Run(() =>
            {
                if (current.BuiltIn) return;
                var targetId = current.Id;
                var confirm = Dialog("_template_delete", T("删除模板", "Delete template"), 560, 250);
                Plain(confirm, current.Name, 68);
                confirm.BeginRow(10);
                confirm.AddButton(T("删除", "Delete"), () => Run(() =>
                {
                    var proposed = templates.Where(t => t.Id != targetId).ToList();
                    host.Templates.Save(proposed);
                    templates = proposed;
                    options.RemoveAll(t => t.Id == targetId);
                    working.Remove(targetId);
                    current = working[options[0].Id];
                    ReloadOptions(current.Id);
                    LoadFields();
                    CloseTemplateDialog("_template_delete");
                }));
                Size(confirm.Last, 150, 38);
                confirm.AddButton(T("取消", "Cancel"), () => CloseTemplateDialog("_template_delete"));
                Size(confirm.Last, 150, 38);
                confirm.End();
                ApplyFont(confirm.Handle.root);
                confirm.Show();
            }));
            deleteButton = b.Last;
            Size(deleteButton, 180, 38);
            b.End();
            b.BeginRow(10);
            if (apply != null)
            {
                b.AddButton(T("套用模板", "Use template"), () => Run(() =>
                {
                    var fill = TemplateStore.Render(current, selected, DateTime.Now);
                    if (Encoding.UTF8.GetByteCount(fill.Body) >= 8000 || Encoding.UTF8.GetByteCount(fill.Title) >= 129)
                        throw new InvalidOperationException(T("替换变量后文本超出 Steam 长度限制。", "Expanded template exceeds Steam text limits."));
                    apply(fill);
                }));
                Size(b.Last, 180, 38);
            }
            b.End();
            b.End();
            b.OnClose(() =>
            {
                manager.CloseWindow(WindowId + "_replace");
                manager.CloseWindow(WindowId + "_template_delete");
            });
            if (selector != null)
                selector.onValueChanged.AddListener(index =>
                {
                    if (index < 0 || index >= options.Count) return;
                    current = working[options[index].Id];
                    LoadFields();
                });
            if (languageSelector != null)
                languageSelector.onValueChanged.AddListener(index =>
                {
                    if (index < 0 || index >= TemplateStore.Languages.Length) return;
                    current.Language = TemplateStore.Languages[index];
                    ShowHint();
                });
            LoadFields();
            ApplyFont(b.Handle.root);
            b.Show();

            void ReloadOptions(string id)
            {
                if (selector == null) return;
                selector.ClearOptions();
                selector.AddOptions(options.Select(t => working[t.Id].Name).ToList());
                selector.SetValueWithoutNotify(options.FindIndex(t => t.Id == id));
                selector.RefreshShownValue();
            }
            void LoadFields()
            {
                nameInput?.SetTextWithoutNotify(current.Name);
                titleInput?.SetTextWithoutNotify(current.Title);
                bodyInput?.SetTextWithoutNotify(TextEdit.NormalizeNewlines(current.Body));
                bodyInput?.MoveTextStart(false);
                bodyInput?.ForceLabelUpdate();
                languageSelector?.SetValueWithoutNotify(Math.Max(0, Array.IndexOf(TemplateStore.Languages, current.Language)));
                languageSelector?.RefreshShownValue();
                saveButton?.SetText(current.BuiltIn ? T("另存为我的模板", "Save as my template") : T("保存模板", "Save template"));
                deleteButton?.SetInteractable(!current.BuiltIn);
                ShowHint();
            }
            void ShowHint(string prefix = null)
            {
                var language = LanguageLabel(current.Language);
                var hint = string.IsNullOrEmpty(current.Language)
                    ? T("作者提示：请选择正文语言，分别改写简体中文与 English 文案。", "Author reminder: choose a text language and rewrite both the English and Simplified Chinese versions.")
                    : T("作者提示：请用", "Author reminder: rewrite the text in ") + language +
                        (kind == TemplateKind.Publishing
                            ? T("改写标题与正文，并补齐另一语言版本。", ", including the title, and maintain the other language version.")
                            : T("改写更新内容，并补齐另一语言版本。", " and maintain the other language version."));
                if (kind == TemplateKind.ChangeNote)
                    hint += T("双语更新内容请合并在同一条说明中。", " Combine both languages in the same change note when needed.");
                else
                    hint += T("套用后请核对标题／描述语言。", " Check the title/description language after applying.");
                message.SetText((prefix ?? (current.BuiltIn ? T("内置预设", "Built-in preset") : T("我的模板", "My template"))) +
                    "\n" + hint + T("（此提示不会上传）", " (This reminder is not uploaded.)"));
            }
        });

        private static string LanguageLabel(string language) => string.IsNullOrEmpty(language)
            ? T("不指定语言", "Unspecified language") : UploadMetadata.LanguageName(language);
    }
}
