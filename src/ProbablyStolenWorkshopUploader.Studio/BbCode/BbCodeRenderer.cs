using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Navigation;

namespace ProbablyStolenWorkshopUploader.Studio.BbCode
{
    internal sealed class BbRenderTheme
    {
        internal FontFamily Font = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI, Segoe UI");
        internal FontFamily Mono = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");
        internal double FontSize = 13.5;
        internal double LineHeight = 20.5;

        internal Brush Text = Frozen("#C9D6DF");
        internal Brush Strong = Frozen("#FFFFFF");
        internal Brush Muted = Frozen("#8B98A3");
        internal Brush Link = Frozen("#66C0F4");
        internal Brush Rule = Frozen("#2E4657");
        internal Brush CodeBg = Frozen("#0E141B");
        internal Brush CodeText = Frozen("#B9D4C9");
        internal Brush QuoteBg = Frozen("#16212B");
        internal Brush QuoteBorder = Frozen("#3E6A80");
        internal Brush SpoilerBg = Frozen("#0A0F14");
        internal Brush SpoilerText = Frozen("#5C6B77");
        internal Brush PlaceholderBg = Frozen("#111A22");
        internal Brush PlaceholderBorder = Frozen("#2A3D4C");
        internal Brush TableBorder = Frozen("#2A3D4C");
        internal Brush TableHeader = Frozen("#18242E");

        internal static SolidColorBrush Frozen(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
    }

    internal static class BbCodeRenderer
    {
        internal static FlowDocument Build(BbCodeDocument document, BbRenderTheme theme = null)
        {
            theme ??= new BbRenderTheme();
            var flow = new FlowDocument
            {
                PagePadding = new Thickness(0),
                FontFamily = theme.Font,
                FontSize = theme.FontSize,
                Foreground = theme.Text,
                Background = Brushes.Transparent,
                ColumnWidth = 999999,
                TextAlignment = TextAlignment.Left
            };
            if (document == null) return flow;

            var nodeCount = Count(document.Root, 0);
            if (nodeCount > 4000 || document.Source.Length > 60000)
            {
                flow.Blocks.Add(new Paragraph(new Run(document.Source)) { Margin = new Thickness(0) });
                return flow;
            }

            var renderer = new Renderer(theme);
            renderer.AddBlocks(document.Root.Children, flow.Blocks);
            if (flow.Blocks.Count == 0)
                flow.Blocks.Add(new Paragraph(new Run("")) { Margin = new Thickness(0) });
            return flow;
        }

        private static int Count(BbTag tag, int depth)
        {
            if (depth > 40) return 4000;
            var total = 1;
            foreach (var child in tag.Children)
            {
                total++;
                if (child is BbTag childTag) total += Count(childTag, depth + 1);
                if (total > 4000) return total;
            }
            return total;
        }

        private sealed class Renderer
        {
            private readonly BbRenderTheme theme;

            internal Renderer(BbRenderTheme theme) { this.theme = theme; }

            internal void AddBlocks(IEnumerable<BbNode> nodes, BlockCollection target, double spacing = 10)
            {
                Paragraph paragraph = null;

                void Flush()
                {
                    if (paragraph == null) return;
                    // A paragraph that only ever received whitespace (the newline between two block
                    // tags) is not content — dropping it avoids phantom gaps between sections.
                    if (paragraph.Inlines.Count == 0)
                    {
                        paragraph = null;
                        return;
                    }
                    target.Add(paragraph);
                    paragraph = null;
                }

                Paragraph Ensure()
                {
                    if (paragraph != null) return paragraph;
                    paragraph = new Paragraph
                    {
                        Margin = new Thickness(0, 0, 0, spacing),
                        LineHeight = theme.LineHeight,
                        LineStackingStrategy = LineStackingStrategy.BlockLineHeight
                    };
                    return paragraph;
                }

                foreach (var node in nodes)
                {
                    if (node is BbText text)
                    {
                        // Whitespace sitting between two block tags is layout noise, not content.
                        if (paragraph == null && string.IsNullOrWhiteSpace(text.Text)) continue;
                        var target2 = Ensure();
                        var value = text.Text;
                        if (target2.Inlines.Count == 0) value = value.TrimStart();
                        if (value.Length > 0) AppendText(target2.Inlines, value);
                        continue;
                    }
                    if (node is not BbTag tag) continue;

                    if (IsBlock(tag))
                    {
                        Flush();
                        AddBlock(tag, target);
                    }
                    else
                    {
                        AppendInline(tag, Ensure().Inlines);
                    }
                }
                Flush();
            }

            private static bool IsBlock(BbTag tag) => tag.Name switch
            {
                "h1" or "h2" or "h3" or "list" or "olist" or "quote" or "code" or "noparse" or "hr"
                    or "table" or "previewyoutube" or "img" => true,
                _ => false
            };

            private void AddBlock(BbTag tag, BlockCollection target)
            {
                switch (tag.Name)
                {
                    case "h1":
                    case "h2":
                    case "h3":
                    {
                        var size = tag.Name == "h1" ? 23.0 : tag.Name == "h2" ? 19.0 : 16.0;
                        var heading = new Paragraph
                        {
                            Margin = new Thickness(0, tag.Name == "h1" ? 6 : 14, 0, 8),
                            FontSize = size,
                            FontWeight = FontWeights.Bold,
                            Foreground = theme.Strong,
                            LineHeight = size * 1.35,
                            LineStackingStrategy = LineStackingStrategy.BlockLineHeight
                        };
                        if (tag.Name != "h3")
                        {
                            heading.BorderBrush = theme.Rule;
                            heading.BorderThickness = new Thickness(0, 0, 0, 1);
                            heading.Padding = new Thickness(0, 0, 0, 6);
                        }
                        foreach (var child in tag.Children) AppendInline(child, heading.Inlines);
                        target.Add(heading);
                        break;
                    }
                    case "list":
                    case "olist":
                        target.Add(BuildList(tag));
                        break;
                    case "quote":
                    {
                        var section = new Section
                        {
                            Background = theme.QuoteBg,
                            BorderBrush = theme.QuoteBorder,
                            BorderThickness = new Thickness(3, 0, 0, 0),
                            Padding = new Thickness(14, 10, 12, 2),
                            Margin = new Thickness(0, 0, 0, 12)
                        };
                        AddBlocks(tag.Children, section.Blocks);
                        if (section.Blocks.Count == 0) section.Blocks.Add(new Paragraph());
                        target.Add(section);
                        break;
                    }
                    case "code":
                    case "noparse":
                    {
                        var code = new Paragraph
                        {
                            FontFamily = theme.Mono,
                            FontSize = theme.FontSize - 1,
                            Foreground = theme.CodeText,
                            Background = theme.CodeBg,
                            BorderBrush = theme.Rule,
                            BorderThickness = new Thickness(1),
                            Padding = new Thickness(12, 10, 12, 10),
                            Margin = new Thickness(0, 0, 0, 12),
                            LineHeight = theme.LineHeight
                        };
                        var raw = string.Concat(tag.Children.OfType<BbText>().Select(t => t.Text));
                        var lines = (raw ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                        for (var i = 0; i < lines.Length; i++)
                        {
                            if (i > 0) code.Inlines.Add(new LineBreak());
                            code.Inlines.Add(new Run(lines[i]));
                        }
                        target.Add(code);
                        break;
                    }
                    case "hr":
                    {
                        var rule = new Paragraph
                        {
                            Margin = new Thickness(0, 10, 0, 16),
                            BorderBrush = theme.Rule,
                            BorderThickness = new Thickness(0, 1, 0, 0),
                            LineHeight = 1
                        };
                        target.Add(rule);
                        break;
                    }
                    case "table":
                        target.Add(BuildTable(tag));
                        break;
                    case "img":
                    {
                        var url = string.IsNullOrWhiteSpace(tag.Value)
                            ? string.Concat(tag.Children.OfType<BbText>().Select(t => t.Text)).Trim()
                            : tag.Value.Trim();
                        target.Add(new BlockUIContainer(BuildImage(url))
                        {
                            Margin = new Thickness(0, 2, 0, 12)
                        });
                        break;
                    }
                    case "previewyoutube":
                        target.Add(Placeholder("视频", "youtube.com/watch?v=" + (tag.Value ?? ""), theme));
                        break;
                }
            }

            private List BuildList(BbTag tag)
            {
                var list = new List
                {
                    MarkerStyle = tag.Name == "olist" ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                    Margin = new Thickness(22, 0, 0, 12),
                    Padding = new Thickness(0),
                    MarkerOffset = 8
                };
                var current = new List<BbNode>();
                var started = false;

                void FlushItem()
                {
                    if (!started && current.All(n => n is BbText t && string.IsNullOrWhiteSpace(t.Text))) return;
                    var item = new ListItem { Margin = new Thickness(0, 0, 0, 6) };
                    AddBlocks(current.ToList(), item.Blocks, 2);
                    if (item.Blocks.Count == 0) item.Blocks.Add(new Paragraph { Margin = new Thickness(0) });
                    list.ListItems.Add(item);
                    current.Clear();
                }

                foreach (var child in tag.Children)
                {
                    if (child is BbTag marker && marker.Name == "*")
                    {
                        if (started) FlushItem();
                        started = true;
                        current.Clear();
                        continue;
                    }
                    current.Add(child);
                }
                if (started) FlushItem();
                else if (current.Count > 0)
                {
                    started = true;
                    FlushItem();
                }
                if (list.ListItems.Count == 0) list.ListItems.Add(new ListItem(new Paragraph()));
                return list;
            }

            private Table BuildTable(BbTag tag)
            {
                var table = new Table
                {
                    CellSpacing = 0,
                    Margin = new Thickness(0, 0, 0, 12),
                    BorderBrush = theme.TableBorder,
                    BorderThickness = new Thickness(1)
                };
                var rows = tag.Children.OfType<BbTag>().Where(t => t.Name == "tr").ToList();
                var columns = Math.Max(1, rows.Select(r => r.Children.OfType<BbTag>()
                    .Count(c => c.Name is "td" or "th")).DefaultIfEmpty(1).Max());
                for (var i = 0; i < columns; i++) table.Columns.Add(new TableColumn());
                var group = new TableRowGroup();
                table.RowGroups.Add(group);
                foreach (var rowTag in rows)
                {
                    var row = new TableRow();
                    var cells = rowTag.Children.OfType<BbTag>().Where(c => c.Name is "td" or "th").ToList();
                    for (var i = 0; i < columns; i++)
                    {
                        var cell = new TableCell
                        {
                            BorderBrush = theme.TableBorder,
                            BorderThickness = new Thickness(0, 0, 1, 1),
                            Padding = new Thickness(10, 7, 10, 7)
                        };
                        if (i < cells.Count)
                        {
                            if (cells[i].Name == "th") cell.Background = theme.TableHeader;
                            AddBlocks(cells[i].Children, cell.Blocks, 0);
                        }
                        if (cell.Blocks.Count == 0) cell.Blocks.Add(new Paragraph { Margin = new Thickness(0) });
                        row.Cells.Add(cell);
                    }
                    group.Rows.Add(row);
                }
                if (group.Rows.Count == 0) group.Rows.Add(new TableRow { Cells = { new TableCell(new Paragraph()) } });
                return table;
            }

            private void AppendText(InlineCollection target, string text)
            {
                text ??= "";
                var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                for (var i = 0; i < lines.Length; i++)
                {
                    if (i > 0) target.Add(new LineBreak());
                    if (lines[i].Length > 0) target.Add(new Run(lines[i]));
                }
            }

            private void AppendInline(BbNode node, InlineCollection target)
            {
                if (node is BbText text)
                {
                    AppendText(target, text.Text);
                    return;
                }
                if (node is not BbTag tag) return;

                switch (tag.Name)
                {
                    case "b":
                    {
                        var span = new Bold();
                        foreach (var child in tag.Children) AppendInline(child, span.Inlines);
                        target.Add(span);
                        break;
                    }
                    case "i":
                    {
                        var span = new Italic();
                        foreach (var child in tag.Children) AppendInline(child, span.Inlines);
                        target.Add(span);
                        break;
                    }
                    case "u":
                    {
                        var span = new Underline();
                        foreach (var child in tag.Children) AppendInline(child, span.Inlines);
                        target.Add(span);
                        break;
                    }
                    case "strike":
                    case "s":
                    {
                        var span = new Span { TextDecorations = TextDecorations.Strikethrough };
                        foreach (var child in tag.Children) AppendInline(child, span.Inlines);
                        target.Add(span);
                        break;
                    }
                    case "url":
                    {
                        var link = new Hyperlink
                        {
                            Foreground = theme.Link,
                            TextDecorations = null,
                            Cursor = System.Windows.Input.Cursors.Hand
                        };
                        var url = string.IsNullOrWhiteSpace(tag.Value)
                            ? string.Concat(tag.Children.OfType<BbText>().Select(t => t.Text)).Trim()
                            : tag.Value.Trim();
                        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                        {
                            link.NavigateUri = uri;
                            link.RequestNavigate += OnNavigate;
                        }
                        foreach (var child in tag.Children) AppendInline(child, link.Inlines);
                        target.Add(link);
                        break;
                    }
                    case "img":
                    {
                        // [img] is block level (see IsBlock); if it ever reaches the inline path,
                        // fall back to the address so nothing is silently dropped.
                        var url = string.IsNullOrWhiteSpace(tag.Value)
                            ? string.Concat(tag.Children.OfType<BbText>().Select(t => t.Text)).Trim()
                            : tag.Value.Trim();
                        target.Add(new Run(url) { Foreground = theme.Link });
                        break;
                    }
                    case "previewyoutube":
                        target.Add(new InlineUIContainer(BuildMediaPlaceholder("视频", "youtube.com/watch?v=" + (tag.Value ?? "")))
                            { BaselineAlignment = BaselineAlignment.Center });
                        break;
                    case "code":
                    case "noparse":
                    {
                        var span = new Span
                        {
                            FontFamily = theme.Mono,
                            Background = theme.CodeBg,
                            Foreground = theme.CodeText,
                            FontSize = theme.FontSize - 1
                        };
                        foreach (var child in tag.Children) AppendInline(child, span.Inlines);
                        target.Add(span);
                        break;
                    }
                    case "spoiler":
                    {
                        var span = new Span { Background = theme.SpoilerBg, Foreground = theme.SpoilerText };
                        foreach (var child in tag.Children) AppendInline(child, span.Inlines);
                        target.Add(span);
                        break;
                    }
                    case "center":
                    case "left":
                    case "right":
                    {
                        var span = new Span();
                        foreach (var child in tag.Children) AppendInline(child, span.Inlines);
                        target.Add(span);
                        break;
                    }
                    default:
                        foreach (var child in tag.Children) AppendInline(child, target);
                        break;
                }
            }

            private void OnNavigate(object sender, RequestNavigateEventArgs e)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
                }
                catch
                {
                    // Opening a browser is best-effort.
                }
                e.Handled = true;
            }

            private UIElement BuildImage(string url)
            {
                var host = new Border
                {
                    Background = theme.PlaceholderBg,
                    BorderBrush = theme.PlaceholderBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    MaxWidth = 520
                };
                var panel = new StackPanel();

                var image = new Image
                {
                    Stretch = Stretch.Uniform,
                    MaxWidth = 500,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    SnapsToDevicePixels = true,
                    Visibility = Visibility.Collapsed
                };
                panel.Children.Add(image);

                var note = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(url) ? "图片（未填写地址）" : "正在载入图片…",
                    Foreground = theme.Muted,
                    FontSize = 11.5,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                panel.Children.Add(note);
                host.Child = panel;

                if (string.IsNullOrWhiteSpace(url))
                {
                    note.Text = "图片（未填写地址）";
                    return host;
                }

                var cached = BbCodeImageLoader.Cached(url);
                if (cached != null)
                {
                    image.Source = cached;
                    image.Visibility = Visibility.Visible;
                    note.Visibility = Visibility.Collapsed;
                    return host;
                }

                if (BbCodeImageLoader.HasFailed(url))
                {
                    note.Text = "图片无法载入 · " + url;
                    return host;
                }

                BbCodeImageLoader.Begin(url, bitmap =>
                {
                    var dispatcher = host.Dispatcher;
                    if (dispatcher == null || dispatcher.HasShutdownStarted) return;
                    dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (bitmap == null)
                        {
                            note.Text = "图片无法载入 · " + url;
                            return;
                        }
                        image.Source = bitmap;
                        image.Visibility = Visibility.Visible;
                        note.Visibility = Visibility.Collapsed;
                    }));
                });
                return host;
            }

            private UIElement BuildMediaPlaceholder(string kind, string url)
            {
                var border = new Border
                {
                    Background = theme.PlaceholderBg,
                    BorderBrush = theme.PlaceholderBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 8, 12, 8),
                    Margin = new Thickness(0, 4, 0, 4)
                };
                var panel = new StackPanel { Orientation = Orientation.Horizontal };
                panel.Children.Add(new TextBlock
                {
                    Text = kind,
                    Foreground = theme.Link,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                });
                panel.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(url) ? "（未填写地址）" : url,
                    Foreground = theme.Muted,
                    FontSize = 11.5,
                    Margin = new Thickness(8, 0, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 360,
                    VerticalAlignment = VerticalAlignment.Center
                });
                border.Child = panel;
                return border;
            }

            private Paragraph Placeholder(string kind, string url, BbRenderTheme _)
            {
                return new Paragraph(new InlineUIContainer(BuildMediaPlaceholder(kind, url)))
                {
                    Margin = new Thickness(0, 0, 0, 12)
                };
            }
        }
    }
}
