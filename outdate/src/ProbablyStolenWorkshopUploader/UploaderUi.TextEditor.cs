using System;
using System.Linq;
using System.Text;
using ProbablyStolenWorkshopUploader.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static ProbablyStolenWorkshopUploader.Core.Text;

namespace ProbablyStolenWorkshopUploader
{
    internal sealed partial class UploaderUi
    {
        private TMP_InputField textInput;
        private CustomUIWindow textWindow;
        private EditHistory editHistory;
        private DescriptionEditorDraft descriptionEdit;
        private TMP_Dropdown textLanguage;
        private int selectionAnchor, selectionFocus;
        private bool restoringText, textPreview, editingDescription;
        private CustomUIElement undoButton, redoButton, byteCount;

        private void OpenTextEditor(bool changeNote, bool newNote = false) => Run(() =>
        {
            if (metadata == null || host.Session.Busy) return;
            var draft = metadata;
            var original = TextEdit.NormalizeNewlines(newNote ? "" : changeNote ? draft.ChangeNote : draft.Description);
            var b = Dialog("_text", changeNote ? T("编辑更新说明", "Edit change note") : T("编辑描述", "Edit description"), 1040, 760);
            textWindow = b.Handle;
            editingDescription = !changeNote;
            editHistory = changeNote ? new EditHistory(original, draft.Language) : null;
            descriptionEdit = changeNote ? null : new DescriptionEditorDraft(draft);
            textLanguage = null;
            textPreview = false;
            selectionAnchor = selectionFocus = original.Length;
            b.BeginColumn(6);
            ShadeFixedRegion(b.CurrentContainer);
            if (!changeNote)
            {
                b.BeginRow(8);
                Label(b, T("正在编辑的语言", "Editing language"));
                b.AddDropdown(UploadMetadata.Languages.Select(UploadMetadata.LanguageName).ToList(),
                    Math.Max(0, Array.IndexOf(UploadMetadata.Languages, draft.Language)), i =>
                    {
                        if (descriptionEdit == null || textInput == null) return;
                        RememberEditorSelection();
                        descriptionEdit.SwitchLanguage(UploadMetadata.Languages[i]);
                        ApplyText(descriptionEdit.Value, 0, 0, false);
                    });
                textLanguage = b.Last.dropdown;
                Size(b.Last, 250, 36);
                b.AddFlexibleSpace();
                b.End();
            }
            b.BeginRow(6);
            Tool(b, "undo", T("撤销", "Undo"), () => History(false)); undoButton = b.Last;
            Tool(b, "redo", T("重做", "Redo"), () => History(true)); redoButton = b.Last;
            Tool(b, "bold", T("粗体", "Bold"), () => Wrap("[b]", "[/b]"));
            Tool(b, "italic", T("斜体", "Italic"), () => Wrap("[i]", "[/i]"));
            Tool(b, "underline", T("下划线", "Underline"), () => Wrap("[u]", "[/u]"));
            Tool(b, "strike", T("删除线", "Strikethrough"), () => Wrap("[strike]", "[/strike]"));
            b.AddDropdown(new[] { T("标题", "Heading"), "H1", "H2", "H3" }, 0, i =>
            { if (i > 0) Wrap("[h" + i + "]", "[/h" + i + "]"); });
            var heading = b.Last.dropdown;
            if (heading != null) heading.onValueChanged.AddListener(_ => heading.SetValueWithoutNotify(0));
            Size(b.Last, 140, 36);
            Tool(b, "list", T("项目列表", "Bullet list"), () => Wrap("[list]\n[*]", "\n[/list]"));
            Tool(b, "ordered", T("编号列表", "Numbered list"), () => Wrap("[olist]\n[*]", "\n[/olist]"));
            Tool(b, "quote", T("引用", "Quote"), () => Wrap("[quote]", "[/quote]"));
            Tool(b, "code", T("代码", "Code"), () => Wrap("[code]", "[/code]"));
            b.End();
            b.BeginRow(8);
            b.AddButton(T("链接", "Link"), () => InsertLink(false)); Size(b.Last, 100, 34);
            b.AddButton(T("图片", "Image"), () => InsertLink(true)); Size(b.Last, 100, 34);
            b.AddButton(T("剧透", "Spoiler"), () => Wrap("[spoiler]", "[/spoiler]")); Size(b.Last, 100, 34);
            b.AddButton(T("分隔线", "Rule"), () => Wrap("\n[hr]\n", "")); Size(b.Last, 100, 34);
            b.AddFlexibleSpace();
            b.AddButton(T("套用模板", "Use template"), () => OpenTemplates(
                changeNote ? TemplateKind.ChangeNote : TemplateKind.Publishing, fill =>
                    ConfirmTemplateReplace(descriptionEdit != null ? descriptionEdit.WouldReplace(fill) :
                        textInput != null && textInput.text.Length != 0, () =>
                    {
                        CloseTemplateDialog("_templates");
                        ApplyText(fill.Body, 0, 0, true,
                            !changeNote && !string.IsNullOrEmpty(fill.Language) ? fill.Language : null,
                            !changeNote ? fill.Title : null);
                    }, !changeNote && !string.IsNullOrEmpty(fill.Language)
                        ? T("应用编辑后标题／描述语言将设为：", "Applying the editor will set title/description language to: ") +
                            UploadMetadata.LanguageName(fill.Language)
                        : null), descriptionEdit?.Language));
            Size(b.Last, 150, 34);
            b.AddDropdown(new[] { T("编辑", "Edit"), T("预览", "Preview") }, 0, i => ToggleTextPreview(i == 1));
            var mode = b.Last;
            Size(mode, 160, 34);
            b.End();
            b.End();
            b.BeginColumn(0);
            var writing = b.CurrentContainer;
            Layout(writing, -1, 0, 1, 1);
            AddTextField(b, original, value =>
            {
                if (!restoringText)
                {
                    int anchor = textInput != null ? textInput.selectionStringAnchorPosition : value.Length;
                    int focus = textInput != null ? textInput.selectionStringFocusPosition : value.Length;
                    if (descriptionEdit != null) descriptionEdit.Record(value, anchor: anchor, focus: focus);
                    else editHistory?.Record(value, anchor: anchor, focus: focus);
                }
                UpdateTextEditorStatus();
            }, 80);
            var field = b.Last;
            Layout(field.Rect, -1, 0, 1, 1);
            textInput = field.input;
            if (textInput != null)
            {
                textInput.GetComponent<UploaderTextInput>().UseHistory(() => History(false), () => History(true), (anchor, focus) =>
                {
                    if (descriptionEdit != null) descriptionEdit.TrackSelection(anchor, focus);
                    else editHistory?.TrackSelection(anchor, focus);
                });
                textInput.textComponent.enableWordWrapping = true;
                textInput.textComponent.overflowMode = TextOverflowModes.Overflow;
                textInput.textComponent.alignment = TextAlignmentOptions.TopLeft;
            }
            b.End();
            b.BeginScrollFlexible(100);
            var previewContent = b.CurrentContainer;
            var previewRoot = previewContent.GetComponentInParent<ScrollRect>().gameObject;
            b.AddLabel("");
            var preview = b.Last;
            if (preview.text != null)
            {
                preview.text.fontSize = 20;
                preview.text.enableWordWrapping = true;
                preview.text.richText = true;
                preview.text.overflowMode = TextOverflowModes.Overflow;
                preview.text.alignment = TextAlignmentOptions.TopLeft;
            }
            preview.SetFlexible(1, 0);
            b.End();
            previewRoot.SetActive(false);
            setTextPreview = on =>
            {
                textPreview = on;
                if (on) preview.SetText(BbCodePreview.Render(textInput.text));
                writing.gameObject.SetActive(!on);
                previewRoot.SetActive(on);
                CustomUIBuilder.RebuildLayout(textWindow.Rect);
            };
            b.BeginColumn(4);
            ShadeFixedRegion(b.CurrentContainer);
            b.AddLabel("");
            byteCount = b.Last;
            Size(byteCount, -1, 28);
            b.BeginRow(10);
            b.AddButton(T("应用", "Apply"), () => Run(() =>
            {
                if (host.Session.Busy) return;
                var value = textInput.text;
                if (Encoding.UTF8.GetByteCount(value) >= 8000) throw new InvalidOperationException(T("文本须少于 8000 个 UTF-8 字节。", "Text must be under 8000 UTF-8 bytes."));
                if (changeNote) draft.ChangeNote = value;
                else descriptionEdit.ApplyTo(draft);
                manager.CloseWindow(WindowId + "_text");
                if (metadata == draft) { Dirty(); SaveDraftChecked(); BuildBody(); }
            }));
            Size(b.Last, 150, 38);
            b.AddButton(T("取消", "Cancel"), () => manager.CloseWindow(WindowId + "_text"));
            Size(b.Last, 150, 38);
            b.End();
            b.End();
            b.OnClose(() =>
            {
                manager.CloseWindow(WindowId + "_insert");
                textInput = null; editHistory = null; descriptionEdit = null; textLanguage = null; setTextPreview = null;
            });
            ApplyFont(b.Handle.root);
            UpdateTextEditorStatus();
            b.Show();
            if (textInput != null) textInput.ActivateInputField();
        });

        private Action<bool> setTextPreview;
        private void ToggleTextPreview(bool on) => setTextPreview?.Invoke(on);
        private void TickTextEditor()
        {
            if (textInput == null || textWindow == null || !textWindow.IsAlive) return;
            if (WindowVisible(WindowId + "_templates") || WindowVisible(WindowId + "_insert") ||
                WindowVisible(WindowId + "_replace")) return;
            if (textInput.isFocused)
            {
                selectionAnchor = textInput.selectionStringAnchorPosition;
                selectionFocus = textInput.selectionStringFocusPosition;
            }
        }
        private void UpdateTextEditorStatus()
        {
            if (textInput == null) return;
            byteCount?.SetText(Encoding.UTF8.GetByteCount(textInput.text) + " / 7999 UTF-8 bytes" +
                (editingDescription && descriptionEdit != null
                    ? " · " + UploadMetadata.LanguageName(descriptionEdit.Language) : ""));
            undoButton?.SetInteractable(descriptionEdit?.CanUndo ?? editHistory?.CanUndo == true);
            redoButton?.SetInteractable(descriptionEdit?.CanRedo ?? editHistory?.CanRedo == true);
            if (textLanguage != null && descriptionEdit != null)
            {
                textLanguage.SetValueWithoutNotify(Math.Max(0, Array.IndexOf(UploadMetadata.Languages, descriptionEdit.Language)));
                textLanguage.RefreshShownValue();
            }
        }
        private void Wrap(string open, string close)
        {
            if (textInput == null || textPreview) return;
            RememberEditorSelection();
            var edit = TextEdit.Wrap(textInput.text, selectionAnchor, selectionFocus, open, close);
            ApplyText(edit.Value, edit.Start, edit.End, true);
        }
        private void RememberEditorSelection()
        {
            selectionAnchor = textInput.selectionStringAnchorPosition;
            selectionFocus = textInput.selectionStringFocusPosition;
            if (descriptionEdit != null) descriptionEdit.TrackSelection(selectionAnchor, selectionFocus);
            else editHistory?.TrackSelection(selectionAnchor, selectionFocus);
        }
        private void ApplyText(string value, int start, int end, bool record, string language = null, string title = null)
        {
            if (textInput == null) return;
            value = TextEdit.NormalizeNewlines(value);
            if (record)
            {
                RememberEditorSelection();
                if (descriptionEdit != null) descriptionEdit.Record(value, language, title, start, end);
                else editHistory?.Record(value, language, start, end);
            }
            selectionAnchor = start;
            selectionFocus = end;
            restoringText = true;
            try
            {
                if (!textPreview) UploaderTextInput.Focus(textInput);
                UploaderTextInput.SetTextAndSelection(textInput, value, start, end, true);
            }
            finally { restoringText = false; }
            if (textPreview) setTextPreview?.Invoke(true);
            UpdateTextEditorStatus();
        }
        private void History(bool redo)
        {
            if (textInput == null || editHistory == null && descriptionEdit == null) return;
            RememberEditorSelection();
            var value = descriptionEdit != null
                ? redo ? descriptionEdit.Redo() : descriptionEdit.Undo()
                : redo ? editHistory.Redo() : editHistory.Undo();
            ApplyText(value, descriptionEdit?.Anchor ?? editHistory.Anchor, descriptionEdit?.Focus ?? editHistory.Focus, false);
        }
        private void InsertLink(bool image)
        {
            if (textInput == null || textPreview) return;
            RememberEditorSelection();
            var b = Dialog("_insert", image ? T("插入图片", "Insert image") : T("插入链接", "Insert link"), 620, 250);
            string url = "";
            Field(b, "URL", "", value => url = value);
            b.BeginRow(10);
            b.AddButton(T("插入", "Insert"), () => Run(() =>
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" && uri.Scheme != "http"
                    || url.IndexOfAny(new[] { '[', ']', '\r', '\n' }) >= 0)
                    throw new InvalidOperationException(T("请输入有效的 HTTP / HTTPS 地址。", "Enter a valid HTTP / HTTPS URL."));
                if (image)
                {
                    var edit = TextEdit.Wrap(textInput.text, selectionAnchor, selectionFocus, "", "");
                    var value = edit.Value.Substring(0, edit.Start) + "[img]" + url + "[/img]" + edit.Value.Substring(edit.End);
                    var caret = edit.Start + url.Length + 11;
                    ApplyText(value, caret, caret, true);
                }
                else if (selectionAnchor == selectionFocus) Wrap("[url=" + url + "]" + url, "[/url]");
                else Wrap("[url=" + url + "]", "[/url]");
                manager.CloseWindow(WindowId + "_insert");
            }));
            Size(b.Last, 140, 36);
            b.AddButton(T("取消", "Cancel"), () => manager.CloseWindow(WindowId + "_insert"));
            Size(b.Last, 120, 36);
            b.End();
            ApplyFont(b.Handle.root);
            b.Show();
        }
    }
}
