using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ProbablyStolenWorkshopUploader.Core
{
    // Each undo step includes every language buffer, so a cross-language template is reversible.
    internal sealed class DescriptionEditorDraft
    {
        private readonly List<(UploadMetadata Draft, int Anchor, int Focus)> entries =
            new List<(UploadMetadata, int, int)>();
        private int cursor;
        internal DescriptionEditorDraft(UploadMetadata draft)
        {
            var initial = draft.Copy();
            initial.Description = TextEdit.NormalizeNewlines(initial.Description);
            initial.RememberLanguage();
            entries.Add((initial, initial.Description.Length, initial.Description.Length));
        }
        private UploadMetadata Current => entries[cursor].Draft;
        internal string Language => Current.Language;
        internal string Value => Current.Description;
        internal int Anchor => entries[cursor].Anchor;
        internal int Focus => entries[cursor].Focus;
        internal void TrackSelection(int anchor, int focus) =>
            entries[cursor] = (Current, TextEdit.ClampPosition(Value, anchor), TextEdit.ClampPosition(Value, focus));
        internal bool CanUndo => cursor > 0;
        internal bool CanRedo => cursor + 1 < entries.Count;
        internal bool WouldReplace(TemplateText fill)
        {
            var target = Current.Copy();
            if (!string.IsNullOrEmpty(fill.Language)) target.SwitchLanguage(fill.Language);
            return target.Description.Length != 0 || !string.IsNullOrEmpty(fill.Title) && target.Title.Length != 0
                || target.Language != Language;
        }

        internal void SwitchLanguage(string language)
        {
            if (language == Language) return;
            var next = Current.Copy();
            next.SwitchLanguage(language);
            next.Description = TextEdit.NormalizeNewlines(next.Description);
            next.RememberLanguage();
            Push(next);
        }
        internal void Record(string value, string language = null, string title = null, int anchor = -1, int focus = -1)
        {
            value = TextEdit.NormalizeNewlines(value);
            if (value == Value && (language == null || language == Language) && string.IsNullOrEmpty(title))
            {
                if (anchor >= 0 && focus >= 0) TrackSelection(anchor, focus);
                return;
            }
            var next = Current.Copy();
            if (language != null) next.SwitchLanguage(language);
            next.Description = value ?? "";
            if (!string.IsNullOrEmpty(title)) next.Title = title;
            next.RememberLanguage();
            Push(next, anchor, focus);
        }
        private void Push(UploadMetadata next, int anchor = -1, int focus = -1)
        {
            entries.RemoveRange(cursor + 1, entries.Count - cursor - 1);
            entries.Add((next, anchor < 0 ? next.Description.Length : TextEdit.ClampPosition(next.Description, anchor),
                focus < 0 ? next.Description.Length : TextEdit.ClampPosition(next.Description, focus)));
            if (entries.Count > 100) entries.RemoveAt(0);
            cursor = entries.Count - 1;
        }
        internal string Undo() { if (CanUndo) cursor--; return Value; }
        internal string Redo() { if (CanRedo) cursor++; return Value; }
        internal void ApplyTo(UploadMetadata draft)
        {
            if (Current.LocalizedTexts.Values.Any(t => Encoding.UTF8.GetByteCount(t.Description) >= 8000))
                throw new InvalidOperationException(Text.T("各语言正文须少于 8000 个 UTF-8 字节。",
                    "Each language's description must be under 8000 UTF-8 bytes."));
            draft.CopyLocalizedTextsFrom(Current);
        }
    }
}
