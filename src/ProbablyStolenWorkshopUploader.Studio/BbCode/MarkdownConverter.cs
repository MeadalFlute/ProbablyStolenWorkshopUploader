using System;
using System.Collections.Generic;
using System.Text;
using System.Linq;
using System.Text.RegularExpressions;

namespace ProbablyStolenWorkshopUploader.Studio.BbCode
{
    /// <summary>
    /// Converts pasted Markdown into Steam BBCode. Deliberately conservative: it only rewrites
    /// constructs it understands and leaves everything else untouched.
    /// </summary>
    internal static class MarkdownConverter
    {
        private static readonly Regex ImagePattern = new Regex(@"!\[([^\]]*)\]\((?:<([^>\r\n]+)>|([^)\s]+))\)", RegexOptions.Compiled);
        private static readonly Regex LinkPattern = new Regex(@"\[([^\]]+)\]\((?:<([^>\r\n]+)>|([^)\s]+))\)", RegexOptions.Compiled);
        private static readonly Regex BoldPattern = new Regex(@"\*\*([^*\r\n]+)\*\*", RegexOptions.Compiled);
        private static readonly Regex StrikePattern = new Regex(@"~~([^~\r\n]+)~~", RegexOptions.Compiled);
        private static readonly Regex InlineCodePattern = new Regex(@"`([^`\r\n]+)`", RegexOptions.Compiled);
        private static readonly Regex ItalicStarPattern = new Regex(@"(?<!\*)\*([^*\r\n]+)\*(?!\*)", RegexOptions.Compiled);
        private static readonly Regex ItalicUnderscorePattern = new Regex(@"(?<![A-Za-z0-9_])_([^_\r\n]+)_(?![A-Za-z0-9_])", RegexOptions.Compiled);

        internal static string ToBbCode(string markdown)
        {
            if (string.IsNullOrWhiteSpace(markdown)) return "";
            var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var output = new List<string>();
            var i = 0;

            while (i < lines.Length)
            {
                var line = lines[i];
                var trimmed = line.TrimStart();

                if (trimmed.StartsWith("```", StringComparison.Ordinal))
                {
                    i++;
                    var code = new List<string>();
                    while (i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                    {
                        code.Add(lines[i]);
                        i++;
                    }
                    if (i < lines.Length) i++;
                    output.Add("[code]");
                    output.AddRange(code);
                    output.Add("[/code]");
                    continue;
                }

                var heading = Regex.Match(trimmed, "^(#{1,6})\\s+(.*)$");
                if (heading.Success)
                {
                    var level = Math.Min(3, heading.Groups[1].Value.Length);
                    output.Add("[h" + level + "]" + Inline(heading.Groups[2].Value.Trim()) + "[/h" + level + "]");
                    i++;
                    continue;
                }

                if (Regex.IsMatch(trimmed, "^([-*_])\\1{2,}\\s*$"))
                {
                    output.Add("[hr][/hr]");
                    i++;
                    continue;
                }

                if (trimmed.StartsWith("> ", StringComparison.Ordinal) || trimmed == ">")
                {
                    var quote = new List<string>();
                    while (i < lines.Length &&
                           (lines[i].TrimStart().StartsWith("> ", StringComparison.Ordinal) || lines[i].Trim() == ">"))
                    {
                        var value = lines[i].TrimStart();
                        quote.Add(value.Length > 2 ? value.Substring(2) : "");
                        i++;
                    }
                    output.Add("[quote]");
                    output.AddRange(quote.Select(Inline));
                    output.Add("[/quote]");
                    continue;
                }

                var unordered = Regex.Match(trimmed, "^[-*+]\\s+(.*)$");
                if (unordered.Success)
                {
                    output.Add("[list]");
                    while (i < lines.Length)
                    {
                        var item = Regex.Match(lines[i].TrimStart(), "^[-*+]\\s+(.*)$");
                        if (!item.Success) break;
                        output.Add("[*] " + Inline(item.Groups[1].Value));
                        i++;
                    }
                    output.Add("[/list]");
                    continue;
                }

                var ordered = Regex.Match(trimmed, "^\\d+[.)]\\s+(.*)$");
                if (ordered.Success)
                {
                    output.Add("[olist]");
                    while (i < lines.Length)
                    {
                        var item = Regex.Match(lines[i].TrimStart(), "^\\d+[.)]\\s+(.*)$");
                        if (!item.Success) break;
                        output.Add("[*] " + Inline(item.Groups[1].Value));
                        i++;
                    }
                    output.Add("[/olist]");
                    continue;
                }

                output.Add(Inline(line));
                i++;
            }

            return string.Join("\n", output).Trim();
        }

        private static string Inline(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var value = text;
            value = ImagePattern.Replace(value, m => "[img]" + (m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value) + "[/img]");
            value = LinkPattern.Replace(value, m => "[url=" + (m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value) +
                "]" + m.Groups[1].Value + "[/url]");
            value = InlineCodePattern.Replace(value, "[noparse]$1[/noparse]");
            value = BoldPattern.Replace(value, "[b]$1[/b]");
            value = StrikePattern.Replace(value, "[strike]$1[/strike]");
            value = ItalicStarPattern.Replace(value, "[i]$1[/i]");
            value = ItalicUnderscorePattern.Replace(value, "[i]$1[/i]");
            return value;
        }

        internal static string ToMarkdown(string bbcode)
        {
            var document = BbCodeParser.Parse((bbcode ?? "").Replace("\r\n", "\n").Replace('\r', '\n'));
            // Keep malformed source intact instead of inventing closing tags or losing bytes.
            if (document.Issues.Any(issue => issue.Kind is BbIssueKind.UnclosedTag or BbIssueKind.StrayClose))
                return document.Source;
            return RenderMarkdown(document.Root.Children).Trim('\n');
        }

        private static string RenderMarkdown(IEnumerable<BbNode> nodes) =>
            string.Concat(nodes.Select(node => node is BbText text ? text.Text : RenderTag((BbTag)node)));

        private static string RenderTag(BbTag tag)
        {
            var content = RenderMarkdown(tag.Children);
            return tag.Name switch
            {
                "b" => "**" + content + "**",
                "i" => "*" + content + "*",
                "strike" or "s" => "~~" + content + "~~",
                "h1" or "h2" or "h3" => "\n" + new string('#', tag.Name[1] - '0') + " " + content.Trim() + "\n",
                "quote" when string.IsNullOrEmpty(tag.Value) => "\n" +
                    string.Join("\n", content.Trim('\n').Split('\n').Select(line => "> " + line)) + "\n",
                "code" => Fence(content.Trim('\n')),
                "noparse" when !content.Contains('\n') && !content.Contains('`') => "`" + content + "`",
                "hr" => "\n---\n",
                "url" when tag.Value.Length > 0 => "[" + content + "](<" + tag.Value + ">)",
                "url" => "[" + content + "](<" + content + ">)",
                "img" => "![](<" + content.Trim() + ">)",
                "list" or "olist" when tag.Children.OfType<BbTag>().Any(child => child.Name == "*") => RenderList(tag),
                _ => "[" + tag.Name + (tag.Value.Length > 0 ? "=" + tag.Value : "") + "]" + content +
                     (tag.SelfClosing ? "" : "[/" + tag.Name + "]")
            };
        }

        private static string Fence(string content)
        {
            var fence = "```";
            while (content.Contains(fence, StringComparison.Ordinal)) fence += "`";
            return "\n" + fence + "\n" + content + "\n" + fence + "\n";
        }

        private static string RenderList(BbTag tag)
        {
            var output = new StringBuilder("\n");
            var item = new StringBuilder();
            var number = 0;
            void Flush()
            {
                var text = item.ToString().Trim();
                if (number == 0)
                {
                    if (text.Length > 0) output.Append(text).Append('\n');
                }
                else
                {
                    var prefix = tag.Name == "list" ? "- " : number + ". ";
                    output.Append(prefix).Append(text.Replace("\n", "\n" + new string(' ', prefix.Length))).Append('\n');
                }
                item.Clear();
            }
            foreach (var child in tag.Children)
            {
                if (child is BbTag { Name: "*" })
                {
                    Flush();
                    number++;
                }
                else item.Append(RenderMarkdown(new[] { child }));
            }
            Flush();
            return output.ToString();
        }
    }
}
