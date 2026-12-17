using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ProbablyStolenWorkshopUploader.Studio.BbCode;

namespace ProbablyStolenWorkshopUploader.Studio.Controls
{
    public partial class BbCodeEditor : UserControl
    {
        private static readonly Regex HeadingPattern = new Regex(@"\[/?(h[1-3])\]", RegexOptions.IgnoreCase);
        private static readonly Regex AnyTagPattern = new Regex(
            @"\[/?(b|i|u|s|strike|h[1-3]|url|img|quote|spoiler|list|olist|\*|table|tr|td|th|center|left|right|code|noparse|previewyoutube|hr)(=[^\]\r\n]*)?\]",
            RegexOptions.IgnoreCase);

        private readonly DispatcherTimer parseTimer;
        private bool suppress;
        private BbCodeDocument parsed;

        public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
            nameof(Text), typeof(string), typeof(BbCodeEditor),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnTextPropertyChanged));

        public static readonly DependencyProperty ByteLimitProperty = DependencyProperty.Register(
            nameof(ByteLimit), typeof(int), typeof(BbCodeEditor), new FrameworkPropertyMetadata(8000, OnLimitChanged));

        public string Text
        {
            get => (string)GetValue(TextProperty);
            set => SetValue(TextProperty, value);
        }

        public int ByteLimit
        {
            get => (int)GetValue(ByteLimitProperty);
            set => SetValue(ByteLimitProperty, value);
        }

        public BbCodeDocument Parsed => parsed;

        /// <summary>Raised for user edits (not for programmatic text replacement).</summary>
        public event EventHandler TextEdited;
        public event EventHandler SubmitRequested;
        public event Action<BbCodeDocument> ParsedChanged;

        public BbCodeEditor()
        {
            InitializeComponent();
            Editor.TextChanged += OnEditorTextChanged;
            Editor.TextArea.PreviewKeyDown += OnEditorKeyDown;
            Editor.Options.EnableHyperlinks = false;
            Editor.Options.EnableEmailHyperlinks = false;
            Editor.Options.ConvertTabsToSpaces = true;
            Editor.Options.IndentationSize = 2;
            Editor.Options.HighlightCurrentLine = true;
            Editor.Options.AllowScrollBelowDocument = true;
            Editor.Document.UndoStack.SizeLimit = 200;

            parseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            parseTimer.Tick += (_, __) => { parseTimer.Stop(); ParseNow(); };

            BuildToolbar();
            RefreshColors();
            UpdateFooter();
            Loaded += (_, __) =>
            {
                RefreshColors();
                Editor.Focus();
            };
        }

        public void SetFontSize(double size) => Editor.FontSize = Math.Max(10, Math.Min(24, size));

        public void SetLineNumbers(bool show) => Editor.ShowLineNumbers = show;

        public void RefreshColors()
        {
            var bracket = Res("App.TextTertiary");
            var name = Res("App.Accent");
            var value = Res("App.Warn");
            var unknown = Res("App.Danger");
            var comment = Res("App.TextSecondary");
            Editor.TextArea.TextView.LineTransformers.Clear();
            Editor.TextArea.TextView.LineTransformers.Add(new BbCodeColorizer(bracket, name, value, unknown, comment));
            Editor.TextArea.SelectionBrush = Res("App.Selection");
            Editor.TextArea.SelectionBorder = null;
            Editor.TextArea.SelectionForeground = null;
            Editor.LineNumbersForeground = Res("App.TextTertiary");
            Editor.TextArea.Caret.CaretBrush = Res("App.Accent");
            try
            {
                Editor.TextArea.TextView.CurrentLineBackground = Res("App.SurfaceHover");
                Editor.TextArea.TextView.CurrentLineBorder = null;
            }
            catch
            {
                // Older AvalonEdit builds may not expose the current-line brushes.
            }
            Editor.TextArea.TextView.Redraw();
        }

        private static Brush Res(string key) =>
            Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;

        private void BuildToolbar()
        {
            void Add(string icon, string tip, Action action)
            {
                var button = new Button
                {
                    Style = (Style)FindResource("Button.Icon"),
                    Width = 26,
                    Height = 26,
                    Content = new Icon
                    {
                        Data = (Geometry)FindResource("I." + icon), Size = 13,
                        Foreground = Res("App.TextSecondary")
                    },
                    ToolTip = tip,
                    Margin = new Thickness(1, 0, 1, 0)
                };
                button.Click += (_, __) => action();
                Toolbar.Children.Add(button);
            }

            void Sep()
            {
                Toolbar.Children.Add(new Border
                {
                    Width = 1, Height = 16, Background = Res("App.Border"),
                    Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center
                });
            }

            Add("bold", "加粗 (Ctrl+B)", () => ToggleWrap("[b]", "[/b]", "粗体"));
            Add("italic", "斜体 (Ctrl+I)", () => ToggleWrap("[i]", "[/i]", "斜体"));
            Add("underline", "下划线 (Ctrl+U)", () => ToggleWrap("[u]", "[/u]", "下划线"));
            Add("strike", "删除线", () => ToggleWrap("[strike]", "[/strike]", "删除线"));
            Sep();
            Add("h1", "大标题", () => ApplyHeading(1));
            Add("h2", "中标题", () => ApplyHeading(2));
            Add("h3", "小标题", () => ApplyHeading(3));
            Sep();
            Add("list", "无序列表", () => ApplyList(false));
            Add("listOrdered", "有序列表", () => ApplyList(true));
            Sep();
            Add("quote", "引用", () => ToggleWrap("[quote]", "[/quote]", "引用内容"));
            Add("code", "代码块", () => ApplyCodeBlock());
            Sep();
            Add("link", "链接 (Ctrl+K)", InsertLink);
            Add("imagePlus", "图片", () => ToggleWrap("[img]", "[/img]", "https://"));
            Add("video", "YouTube 视频", InsertVideo);
            Sep();
            Add("separator", "分隔线", InsertRule);
            Add("eyeOff", "剧透", () => ToggleWrap("[spoiler]", "[/spoiler]", "剧透内容"));
            Add("eraser", "清除所选文字的格式", ClearFormatting);
        }

        private void OnEditorTextChanged(object sender, EventArgs e)
        {
            if (suppress) return;
            var text = Editor.Text ?? "";
            suppress = true;
            SetCurrentValue(TextProperty, text);
            suppress = false;
            EmptyHint.Visibility = text.Length == 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            UpdateFooter();
            parseTimer.Stop();
            parseTimer.Start();
            TextEdited?.Invoke(this, EventArgs.Empty);
        }

        private static void OnTextPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not BbCodeEditor editor || editor.suppress) return;
            if (editor.Editor == null || editor.EmptyHint == null) return;
            var text = e.NewValue as string ?? "";
            if (editor.Editor.Text == text) return;
            editor.suppress = true;
            editor.Editor.Text = text;
            editor.suppress = false;
            editor.Editor.CaretOffset = 0;
            editor.Editor.ScrollToHome();
            editor.EmptyHint.Visibility = text.Length == 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            editor.UpdateFooter();
            editor.ParseNow();
        }

        private static void OnLimitChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is BbCodeEditor editor) editor.UpdateFooter();
        }

        private void UpdateFooter()
        {
            var text = Editor.Text ?? "";
            var bytes = Encoding.UTF8.GetByteCount(text);
            var limit = Math.Max(1, ByteLimit);
            var fraction = Math.Min(1.0, bytes / (double)limit);
            MeterFill.Width = Math.Round(90 * fraction);
            var over = bytes > limit;
            var near = !over && bytes > limit * 0.9;
            MeterFill.Background = Res(over ? "App.Danger" : near ? "App.Warn" : "App.Accent");
            ByteText.Text = bytes.ToString("N0") + " / " + limit.ToString("N0") + " 字节";
            ByteText.Foreground = Res(over ? "App.Danger" : near ? "App.Warn" : "App.TextSecondary");
        }

        private void ParseNow()
        {
            parsed = BbCodeParser.Parse(Editor.Text ?? "");
            var issues = parsed.Issues;
            if (issues.Count == 0)
            {
                IssueIcon.Data = (Geometry)FindResource("I.checkCircle");
                IssueIcon.Foreground = Res("App.Success");
                IssueText.Text = "格式正常";
                IssueText.Foreground = Res("App.TextTertiary");
                IssueText.ToolTip = null;
            }
            else
            {
                IssueIcon.Data = (Geometry)FindResource("I.alert");
                IssueIcon.Foreground = Res("App.Warn");
                IssueText.Text = issues.Count + " 处需要留意";
                IssueText.Foreground = Res("App.Warn");
                IssueText.ToolTip = string.Join("\n", issues.Take(8).Select(i => "· " + i.Message));
            }
            ParsedChanged?.Invoke(parsed);
        }

        // ------------------------------------------------------------- commands
        private void ToggleWrap(string open, string close, string placeholder)
        {
            var start = Editor.SelectionStart;
            var length = Editor.SelectionLength;
            var selected = Editor.SelectedText;
            var document = Editor.Document;

            if (length > 0 && selected.StartsWith(open, StringComparison.Ordinal) &&
                selected.EndsWith(close, StringComparison.Ordinal) && selected.Length >= open.Length + close.Length)
            {
                var inner = selected.Substring(open.Length, selected.Length - open.Length - close.Length);
                using (document.RunUpdate()) document.Replace(start, length, inner);
                Editor.Select(start, inner.Length);
            }
            else if (length > 0 && start >= open.Length &&
                     document.GetText(start - open.Length, open.Length) == open &&
                     start + length + close.Length <= document.TextLength &&
                     document.GetText(start + length, close.Length) == close)
            {
                using (document.RunUpdate())
                {
                    document.Remove(start + length, close.Length);
                    document.Remove(start - open.Length, open.Length);
                }
                Editor.Select(start - open.Length, length);
            }
            else
            {
                using (document.RunUpdate())
                {
                    if (length == 0)
                    {
                        document.Insert(start, open + placeholder + close);
                    }
                    else
                    {
                        document.Insert(start + length, close);
                        document.Insert(start, open);
                    }
                }
                if (length == 0) Editor.Select(start + open.Length, placeholder.Length);
                else Editor.Select(start + open.Length, length);
            }
            Editor.TextArea.Focus();
        }

        private void ApplyHeading(int level)
        {
            var line = Editor.Document.GetLineByOffset(Math.Min(Editor.CaretOffset, Editor.Document.TextLength));
            var text = Editor.Document.GetText(line);
            var stripped = HeadingPattern.Replace(text, "").Trim();
            var current = Regex.Match(text, @"^\s*\[h([1-3])\]", RegexOptions.IgnoreCase);
            string replacement;
            if (current.Success && current.Groups[1].Value == level.ToString())
                replacement = stripped;
            else
                replacement = "[h" + level + "]" + stripped + "[/h" + level + "]";
            using (Editor.Document.RunUpdate())
                Editor.Document.Replace(line.Offset, line.Length, replacement);
            Editor.CaretOffset = line.Offset + replacement.Length;
            Editor.TextArea.Focus();
        }

        private void ApplyList(bool ordered)
        {
            var document = Editor.Document;
            var start = Math.Min(Editor.SelectionStart, document.TextLength);
            var end = Math.Min(Editor.SelectionStart + Editor.SelectionLength, document.TextLength);
            var firstLine = document.GetLineByOffset(start);
            var lastLine = document.GetLineByOffset(end);
            var lines = new List<string>();
            for (var line = firstLine; line != null; line = line.NextLine)
            {
                lines.Add(document.GetText(line));
                if (line.LineNumber >= lastLine.LineNumber) break;
            }

            if (lines.Count == 1 && string.IsNullOrWhiteSpace(lines[0]))
            {
                var open = ordered ? "[olist]" : "[list]";
                var close = ordered ? "[/olist]" : "[/list]";
                var insert = open + "\n[*] \n" + close;
                using (document.RunUpdate()) document.Replace(firstLine.Offset, firstLine.Length, insert);
                Editor.Select(firstLine.Offset + open.Length + 5, 0);
                Editor.TextArea.Focus();
                return;
            }

            var builder = new StringBuilder();
            builder.Append(ordered ? "[olist]" : "[list]").Append('\n');
            foreach (var line in lines)
            {
                var indent = new string(line.TakeWhile(char.IsWhiteSpace).ToArray());
                var body = line.Trim();
                if (body.Length == 0) continue;
                builder.Append(indent).Append("[*] ").Append(body).Append('\n');
            }
            builder.Append(ordered ? "[/olist]" : "[/list]");
            var replacement = builder.ToString();
            using (document.RunUpdate())
                document.Replace(firstLine.Offset, lastLine.Offset + lastLine.Length - firstLine.Offset, replacement);
            Editor.Select(firstLine.Offset, replacement.Length);
            Editor.TextArea.Focus();
        }

        private void ApplyCodeBlock()
        {
            var start = Editor.SelectionStart;
            var length = Editor.SelectionLength;
            var selected = Editor.SelectedText;
            var body = length == 0 ? "代码" : selected;
            var insert = "[code]\n" + body + "\n[/code]";
            using (Editor.Document.RunUpdate())
            {
                if (length == 0) Editor.Document.Insert(start, insert);
                else Editor.Document.Replace(start, length, insert);
            }
            Editor.Select(start + 7, body.Length);
            Editor.TextArea.Focus();
        }

        private void InsertLink()
        {
            var selected = Editor.SelectedText ?? "";
            var trimmed = selected.Trim();
            var start = Editor.SelectionStart;
            var length = Editor.SelectionLength;
            if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                var insert = "[url=" + trimmed + "]" + trimmed + "[/url]";
                using (Editor.Document.RunUpdate()) Editor.Document.Replace(start, length, insert);
                Editor.Select(start, insert.Length);
            }
            else
            {
                var label = trimmed.Length == 0 ? "链接文字" : selected;
                var insert = "[url=https://]" + label + "[/url]";
                using (Editor.Document.RunUpdate())
                {
                    if (length == 0) Editor.Document.Insert(start, insert);
                    else Editor.Document.Replace(start, length, insert);
                }
                Editor.Select(start + 5, 8);
            }
            Editor.TextArea.Focus();
        }

        private void InsertVideo()
        {
            var start = Editor.SelectionStart;
            const string insert = "[previewyoutube=视频ID][/previewyoutube]";
            using (Editor.Document.RunUpdate()) Editor.Document.Insert(start, insert);
            Editor.Select(start + 17, 4);
            Editor.TextArea.Focus();
        }

        private void InsertRule()
        {
            var line = Editor.Document.GetLineByOffset(Math.Min(Editor.CaretOffset, Editor.Document.TextLength));
            var insert = (line.Length == 0 ? "" : "\n") + "[hr][/hr]\n";
            using (Editor.Document.RunUpdate())
                Editor.Document.Insert(line.Offset + line.Length, insert);
            Editor.CaretOffset = line.Offset + line.Length + insert.Length;
            Editor.TextArea.Focus();
        }

        private void ClearFormatting()
        {
            if (Editor.SelectionLength == 0) return;
            var start = Editor.SelectionStart;
            var cleaned = AnyTagPattern.Replace(Editor.SelectedText, "");
            using (Editor.Document.RunUpdate())
                Editor.Document.Replace(start, Editor.SelectionLength, cleaned);
            Editor.Select(start, cleaned.Length);
            Editor.TextArea.Focus();
        }

        private void OnEditorKeyDown(object sender, KeyEventArgs e)
        {
            var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (ctrl && e.Key == Key.B) { ToggleWrap("[b]", "[/b]", "粗体"); e.Handled = true; return; }
            if (ctrl && e.Key == Key.I) { ToggleWrap("[i]", "[/i]", "斜体"); e.Handled = true; return; }
            if (ctrl && e.Key == Key.U) { ToggleWrap("[u]", "[/u]", "下划线"); e.Handled = true; return; }
            if (ctrl && e.Key == Key.K) { InsertLink(); e.Handled = true; return; }
            if (ctrl && e.Key == Key.Enter)
            {
                SubmitRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Tab && !ctrl)
            {
                var offset = Editor.CaretOffset;
                Editor.Document.Insert(offset, "  ");
                Editor.CaretOffset = offset + 2;
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Enter && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == 0)
            {
                ContinueList(e);
            }
        }

        private void ContinueList(KeyEventArgs e)
        {
            var document = Editor.Document;
            var offset = Math.Min(Editor.CaretOffset, document.TextLength);
            var line = document.GetLineByOffset(offset);
            var text = document.GetText(line);
            var marker = text.IndexOf("[*]", StringComparison.Ordinal);
            if (marker < 0 || text.Substring(0, marker).Trim().Length != 0) return;
            var body = text.Substring(marker + 3).Trim();
            if (body.Length == 0)
            {
                var indent = text.Substring(0, marker);
                using (document.RunUpdate())
                {
                    document.Replace(line.Offset, line.Length, indent + "[/list]");
                }
                Editor.CaretOffset = line.Offset + indent.Length + 7;
                e.Handled = true;
                return;
            }
            var prefix = text.Substring(0, marker);
            var insert = "\n" + prefix + "[*] ";
            using (document.RunUpdate()) document.Insert(offset, insert);
            Editor.CaretOffset = offset + insert.Length;
            e.Handled = true;
        }

        public void InsertSnippet(string text, bool replaceSelection = true)
        {
            var start = Editor.SelectionStart;
            var length = replaceSelection ? Editor.SelectionLength : 0;
            using (Editor.Document.RunUpdate())
            {
                if (length > 0) Editor.Document.Replace(start, length, text);
                else Editor.Document.Insert(start, text);
            }
            Editor.CaretOffset = start + text.Length;
            Editor.TextArea.Focus();
        }

        public void FocusEditor() => Editor.TextArea.Focus();
        public void SelectAll() => Editor.SelectAll();
    }
}
