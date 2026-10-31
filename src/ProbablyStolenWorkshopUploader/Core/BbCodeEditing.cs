using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CodeKicker.BBCode;
using CodeKicker.BBCode.SyntaxTree;

namespace ProbablyStolenWorkshopUploader.Core
{
    internal sealed class TextEdit
    {
        internal string Value;
        internal int Start, End;
        internal static string NormalizeNewlines(string value) => (value ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        internal static int ClampPosition(string value, int position) => Math.Max(0, Math.Min(value.Length, position));
        internal static TextEdit Wrap(string value, int anchor, int focus, string open, string close)
        {
            value ??= "";
            var start = Math.Max(0, Math.Min(value.Length, Math.Min(anchor, focus)));
            var end = Math.Max(start, Math.Min(value.Length, Math.Max(anchor, focus)));
            return new TextEdit
            {
                Value = value.Substring(0, start) + open + value.Substring(start, end - start) + close + value.Substring(end),
                Start = start + open.Length, End = end + open.Length
            };
        }
    }

    internal sealed class EditHistory
    {
        private readonly List<(string Text, string Language, int Anchor, int Focus)> entries =
            new List<(string, string, int, int)>();
        private int cursor;
        internal EditHistory(string initial, string language = "")
        {
            initial ??= "";
            entries.Add((initial, language, initial.Length, initial.Length));
        }
        internal bool CanUndo => cursor > 0;
        internal bool CanRedo => cursor + 1 < entries.Count;
        internal string Language => entries[cursor].Language;
        internal string Value => entries[cursor].Text;
        internal int Anchor => entries[cursor].Anchor;
        internal int Focus => entries[cursor].Focus;
        internal void TrackSelection(int anchor, int focus)
        {
            var current = entries[cursor];
            entries[cursor] = (current.Text, current.Language, TextEdit.ClampPosition(current.Text, anchor),
                TextEdit.ClampPosition(current.Text, focus));
        }
        internal void Record(string text, string language = null, int anchor = -1, int focus = -1)
        {
            text ??= "";
            language ??= Language;
            if (entries[cursor].Text == text && entries[cursor].Language == language)
            {
                if (anchor >= 0 && focus >= 0) TrackSelection(anchor, focus);
                return;
            }
            entries.RemoveRange(cursor + 1, entries.Count - cursor - 1);
            entries.Add((text, language, anchor < 0 ? text.Length : TextEdit.ClampPosition(text, anchor),
                focus < 0 ? text.Length : TextEdit.ClampPosition(text, focus)));
            if (entries.Count > 100) entries.RemoveAt(0);
            cursor = entries.Count - 1;
        }
        internal string Undo() { if (CanUndo) cursor--; return entries[cursor].Text; }
        internal string Redo() { if (CanRedo) cursor++; return entries[cursor].Text; }
    }

    internal static class BbCodePreview
    {
        private static readonly BBCodeParser Parser = CreateParser();
        private static BBCodeParser CreateParser()
        {
            var names = new[] { "b", "i", "u", "strike", "h1", "h2", "h3", "url", "img", "quote",
                "code", "spoiler", "list", "olist", "table", "tr", "td", "th", "noparse", "previewyoutube" };
            var tags = names.Select(name => new BBTag(name, "", "", new BBAttribute("value", ""))
            { GreedyAttributeProcessing = true, StopProcessing = name == "code" || name == "noparse" }).ToList();
            tags.Add(new BBTag("*", "", "", true, BBTagClosingStyle.AutoCloseElement, null, true));
            tags.Add(new BBTag("hr", "", "", true, BBTagClosingStyle.LeafElementWithoutContent, null));
            return new BBCodeParser(ErrorMode.ErrorFree, null, tags);
        }

        internal static string Render(string source)
        {
            source ??= "";
            // Keep preview recursion bounded without changing the submitted BBCode.
            if (source.Length > 16000 || source.Count(c => c == '[') > 512) return Escape(source);
            try { return RenderNode(Parser.ParseSyntaxTree(source.Replace("\\", "\\\\")), 0); }
            catch { return Escape(source); }
        }
        internal static string Escape(string value) => (value ?? "").Replace("<", "＜").Replace(">", "＞");
        private static string RenderNode(SyntaxTreeNode node, int depth)
        {
            if (depth > 64) return Escape(node.ToText());
            if (node is TextNode text) return Escape(text.Text);
            if (node is not TagNode tag) return string.Concat(node.SubNodes.Select(n => RenderNode(n, depth + 1)));
            if (tag.Tag.Name == "code" || tag.Tag.Name == "noparse")
                return "<color=#C2D6C6>" + Escape(tag.ToText()) + "</color>";
            var content = string.Concat(tag.SubNodes.Select(n => RenderNode(n, depth + 1)));
            return tag.Tag.Name switch
            {
                "b" => "<b>" + content + "</b>", "i" => "<i>" + content + "</i>",
                "u" => "<u>" + content + "</u>", "strike" => "<s>" + content + "</s>",
                "h1" => "<size=30><b>" + content + "</b></size>\n",
                "h2" => "<size=26><b>" + content + "</b></size>\n",
                "h3" => "<size=23><b>" + content + "</b></size>\n",
                "url" => "<color=#8ABFBB><u>" + content + "</u></color>",
                "quote" => "<color=#B5B5B5>▎" + content + "</color>\n",
                "img" => "<color=#8ABFBB>[" + Text.T("图片", "Image") + ": " + Escape(tag.ToText()) + "]</color>",
                "previewyoutube" => "[" + Text.T("视频", "Video") + "]",
                "spoiler" => "<mark=#44444499>" + content + "</mark>",
                "*" => "• " + content + "\n", "hr" => "\n────────────────────\n",
                "tr" => content + "\n", "td" => content + "  |  ", "th" => "<b>" + content + "</b>  |  ",
                _ => content
            };
        }
    }
}
