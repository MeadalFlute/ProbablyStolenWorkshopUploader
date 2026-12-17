using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ProbablyStolenWorkshopUploader.Studio.BbCode
{
    public enum BbIssueKind { UnknownTag, UnclosedTag, StrayClose, UnclosedBracket }

    public sealed class BbIssue
    {
        public BbIssueKind Kind { get; set; }
        public string Tag { get; set; }
        public int Position { get; set; }
        public string Message { get; set; }
    }

    public abstract class BbNode
    {
        public int Start { get; set; }
    }

    public sealed class BbText : BbNode
    {
        public string Text { get; set; }
    }

    public sealed class BbTag : BbNode
    {
        public string Name { get; set; }
        public string Value { get; set; }
        public bool SelfClosing { get; set; }
        public List<BbNode> Children { get; } = new List<BbNode>();
    }

    public sealed class BbCodeDocument
    {
        public BbTag Root { get; } = new BbTag { Name = "#root" };
        public List<BbIssue> Issues { get; } = new List<BbIssue>();
        public string Source { get; set; } = "";

        public bool HasIssues => Issues.Count > 0;
    }

    /// <summary>
    /// Permissive Steam BBCode parser. Unknown or malformed markup is kept as literal text so the
    /// preview never loses the author's words, while structural problems are reported separately.
    /// </summary>
    public static class BbCodeParser
    {
        private static readonly HashSet<string> KnownTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "b", "i", "u", "strike", "s", "h1", "h2", "h3", "url", "img", "quote", "code", "spoiler",
            "list", "olist", "*", "table", "tr", "td", "th", "noparse", "previewyoutube", "hr", "center",
            "left", "right", "pre", "sub", "sup", "small", "large"
        };

        private static readonly HashSet<string> RawTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "code", "noparse"
        };

        private static readonly HashSet<string> VoidTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "hr", "*", "previewyoutube"
        };

        public static BbCodeDocument Parse(string source)
        {
            var document = new BbCodeDocument { Source = source ?? "" };
            var stack = new List<BbTag> { document.Root };
            var text = document.Source;
            var buffer = new StringBuilder();
            var unknownNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var i = 0;

            void FlushText()
            {
                if (buffer.Length == 0) return;
                stack[stack.Count - 1].Children.Add(new BbText { Text = buffer.ToString() });
                buffer.Clear();
            }

            while (i < text.Length)
            {
                var open = text.IndexOf('[', i);
                if (open < 0)
                {
                    buffer.Append(text, i, text.Length - i);
                    break;
                }
                if (open > i) buffer.Append(text, i, open - i);

                var close = text.IndexOf(']', open + 1);
                if (close < 0 || close - open > 260 || text.IndexOf('\n', open + 1, close - open - 1) >= 0)
                {
                    buffer.Append('[');
                    i = open + 1;
                    continue;
                }

                var inner = text.Substring(open + 1, close - open - 1).Trim();
                if (inner.Length == 0)
                {
                    buffer.Append("[]");
                    i = close + 1;
                    continue;
                }

                if (inner[0] == '/')
                {
                    var name = inner.Substring(1).Trim();
                    if (!IsTagName(name))
                    {
                        buffer.Append(text, open, close - open + 1);
                        i = close + 1;
                        continue;
                    }
                    FlushText();
                    var index = stack.FindLastIndex(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (index <= 0)
                    {
                        if (!unknownNames.Contains(name))
                        {
                            document.Issues.Add(new BbIssue
                            {
                                Kind = BbIssueKind.StrayClose, Tag = name, Position = open,
                                Message = "多余的结束标签 [/" + name + "]"
                            });
                        }
                        buffer.Append(text, open, close - open + 1);
                        i = close + 1;
                        continue;
                    }
                    for (var k = stack.Count - 1; k > index; k--)
                    {
                        document.Issues.Add(new BbIssue
                        {
                            Kind = BbIssueKind.UnclosedTag, Tag = stack[k].Name, Position = stack[k].Start,
                            Message = "[" + stack[k].Name + "] 没有对应的结束标签"
                        });
                        stack.RemoveAt(k);
                    }
                    stack.RemoveAt(index);
                    i = close + 1;
                    continue;
                }

                var equals = inner.IndexOf('=');
                var tagName = (equals < 0 ? inner : inner.Substring(0, equals)).Trim();
                if (!IsTagName(tagName))
                {
                    buffer.Append(text, open, close - open + 1);
                    i = close + 1;
                    continue;
                }

                var value = equals < 0 ? "" : inner.Substring(equals + 1).Trim();
                if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
                    value = value.Substring(1, value.Length - 2);

                FlushText();
                var isKnown = KnownTags.Contains(tagName);
                if (!isKnown)
                {
                    unknownNames.Add(tagName);
                    document.Issues.Add(new BbIssue
                    {
                        Kind = BbIssueKind.UnknownTag, Tag = tagName, Position = open,
                        Message = "预览不认识的标签 [" + tagName + "]（仍会原样提交）"
                    });
                    buffer.Append(text, open, close - open + 1);
                    i = close + 1;
                    continue;
                }

                var tag = new BbTag
                {
                    Name = tagName.ToLowerInvariant(), Value = value, Start = open,
                    SelfClosing = VoidTags.Contains(tagName)
                };
                stack[stack.Count - 1].Children.Add(tag);
                i = close + 1;

                if (RawTags.Contains(tagName))
                {
                    var endTag = "[/" + tag.Name + "]";
                    var endIndex = text.IndexOf(endTag, i, StringComparison.OrdinalIgnoreCase);
                    if (endIndex < 0)
                    {
                        document.Issues.Add(new BbIssue
                        {
                            Kind = BbIssueKind.UnclosedTag, Tag = tag.Name, Position = open,
                            Message = "[" + tag.Name + "] 没有对应的结束标签"
                        });
                        tag.Children.Add(new BbText { Text = text.Substring(i) });
                        i = text.Length;
                    }
                    else
                    {
                        tag.Children.Add(new BbText { Text = text.Substring(i, endIndex - i) });
                        i = endIndex + endTag.Length;
                    }
                    continue;
                }

                if (tagName.Equals("hr", StringComparison.OrdinalIgnoreCase))
                {
                    // Steam authors write [hr][/hr]; swallow the redundant close tag.
                    if (string.Compare(text, i, "[/hr]", 0, 5, StringComparison.OrdinalIgnoreCase) == 0) i += 5;
                    continue;
                }
                if (tagName.Equals("previewyoutube", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.Compare(text, i, "[/previewyoutube]", 0, 17, StringComparison.OrdinalIgnoreCase) == 0)
                        i += 17;
                    continue;
                }
                if (!tag.SelfClosing) stack.Add(tag);
            }

            FlushText();
            for (var k = stack.Count - 1; k > 0; k--)
            {
                document.Issues.Add(new BbIssue
                {
                    Kind = BbIssueKind.UnclosedTag, Tag = stack[k].Name, Position = stack[k].Start,
                    Message = "[" + stack[k].Name + "] 没有对应的结束标签"
                });
            }
            return document;
        }

        public static bool IsKnownTag(string name) => KnownTags.Contains(name ?? "");

        private static bool IsTagName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 24) return false;
            foreach (var c in name)
            {
                if (c == '*' || c == '#') continue;
                if (c >= 'a' && c <= 'z') continue;
                if (c >= 'A' && c <= 'Z') continue;
                if (c >= '0' && c <= '9') continue;
                return false;
            }
            return true;
        }

        public static string PlainText(BbCodeDocument document)
        {
            var builder = new StringBuilder();
            void Walk(BbNode node)
            {
                if (node is BbText text) builder.Append(text.Text);
                else if (node is BbTag tag)
                {
                    if (tag.Name == "hr") builder.Append('\n');
                    if (tag.Name == "*") builder.Append("• ");
                    foreach (var child in tag.Children) Walk(child);
                    if (tag.Name is "h1" or "h2" or "h3" or "list" or "olist" or "quote" or "tr") builder.Append('\n');
                }
            }
            Walk(document.Root);
            return builder.ToString();
        }
    }
}
