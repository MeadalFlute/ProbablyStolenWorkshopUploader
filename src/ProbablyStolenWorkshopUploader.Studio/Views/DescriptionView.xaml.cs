using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ProbablyStolenWorkshopUploader.Core;
using ProbablyStolenWorkshopUploader.Studio.BbCode;
using ProbablyStolenWorkshopUploader.Studio.Services;
using ProbablyStolenWorkshopUploader.Studio.ViewModels;

namespace ProbablyStolenWorkshopUploader.Studio.Views
{
    public partial class DescriptionView : UserControl, IPage
    {
        private readonly ShellWindow shell;
        private readonly Workspace workspace;
        private readonly DispatcherTimer previewTimer;
        private bool syncing;

        public DescriptionView(ShellWindow shell, Workspace workspace)
        {
            InitializeComponent();
            this.shell = shell;
            this.workspace = workspace;
            DataContext = workspace;

            Editor.ByteLimit = 8000;
            Editor.SetFontSize(shell.Settings.EditorFontSize);
            Editor.SetLineNumbers(shell.Settings.ShowLineNumbers);
            previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
            previewTimer.Tick += (_, __) => { previewTimer.Stop(); Preview.Render(Editor.Text); };

            Editor.TextEdited += (_, __) =>
            {
                if (syncing) return;
                workspace.SetDescription(Editor.Text);
                previewTimer.Stop();
                previewTimer.Start();
            };
            Editor.SubmitRequested += (_, __) => shell.ShowPage("publish");
            Loaded += (_, __) => workspace.Refreshed += OnRefreshed;
            Unloaded += (_, __) => workspace.Refreshed -= OnRefreshed;
            SyncFromWorkspace();
        }

        public void Refresh() => SyncFromWorkspace();

        public void RefreshTheme()
        {
            Editor.RefreshColors();
            Preview.Render(Editor.Text);
        }

        private void OnRefreshed() => SyncFromWorkspace();

        private void SyncFromWorkspace()
        {
            syncing = true;
            try
            {
                if (Editor.Text != workspace.Description) Editor.Text = workspace.Description ?? "";
                if (TitleBox.Text != workspace.Title) TitleBox.Text = workspace.Title ?? "";
            }
            finally
            {
                syncing = false;
            }
            UpdateTitleBytes();
            Preview.Render(workspace.Description);
            Preview.Subtitle = workspace.ActiveLanguageName;
            LoadRemoteButton.Visibility = workspace.RemoteNewer ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            RemoteBanner.Visibility = workspace.RemoteNewer ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            Sts2TextButton.Visibility = workspace.Sts2Store != null ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            XmlHistoryButton.Visibility = workspace.Sts2Store == null ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        }

        private void OnSts2Text(object sender, RoutedEventArgs e) =>
            Sts2TextActions.Open(Sts2TextButton, shell, workspace, false, SyncFromWorkspace);

        private void UpdateTitleBytes()
        {
            var bytes = Encoding.UTF8.GetByteCount(TitleBox.Text ?? "");
            TitleBytes.Text = bytes + " / 128";
            TitleBytes.Foreground = (System.Windows.Media.Brush)FindResource(
                bytes > 128 ? "App.Danger" : bytes > 110 ? "App.Warn" : "App.TextTertiary");
        }

        private void OnTitleChanged(object sender, TextChangedEventArgs e)
        {
            if (syncing) return;
            workspace.SetTitle(TitleBox.Text);
            UpdateTitleBytes();
        }

        private void OnLanguageClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string code }) workspace.SetLanguage(code);
        }

        private async void OnLoadRemote(object sender, RoutedEventArgs e)
        {
            if (!await shell.ConfirmAsync("载入远端版本",
                    "将用远端 " + workspace.ActiveLanguageName + " 的标题与描述替换当前编辑内容。\n\n" +
                    "当前文本会留在草稿历史里，但编辑框会被覆盖。", "载入远端")) return;
            await workspace.LoadRemoteIntoDraftAsync();
            SyncFromWorkspace();
        }

        private void OnTemplates(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button) return;
            var menu = new ContextMenu();
            var templates = TemplateStore.BuiltIns().Where(t => t.Kind == TemplateKind.Publishing).ToList();

            foreach (var template in templates)
            {
                var item = new MenuItem
                {
                    Header = template.Name + (template.Language == "schinese" ? "" : "  ·  English")
                };
                item.Click += async (_, __) => await ApplyTemplate(template);
                menu.Items.Add(item);
            }

            menu.Items.Add(new Separator());
            var markdown = new MenuItem { Header = "粘贴 Markdown 并转换…" };
            markdown.Click += async (_, __) => await PasteMarkdown();
            menu.Items.Add(markdown);

            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private async System.Threading.Tasks.Task ApplyTemplate(TextTemplate template)
        {
            var fill = TemplateStore.Render(template, workspace.Mod, DateTime.Now);
            if (!string.IsNullOrWhiteSpace(workspace.Description))
            {
                if (!await shell.ConfirmAsync("替换当前描述？",
                        "模板会替换当前语言的整段描述。当前文本会保留在草稿历史中。", "替换")) return;
            }
            workspace.SetDescription(fill.Body);
            SyncFromWorkspace();
            shell.Toast("已应用模板", "ok");
        }

        private async System.Threading.Tasks.Task PasteMarkdown()
        {
            string text;
            try { text = Clipboard.GetText(); }
            catch (Exception e)
            {
                await shell.ShowMessageAsync("无法读取剪贴板", e.Message);
                return;
            }
            if (string.IsNullOrWhiteSpace(text))
            {
                await shell.ShowMessageAsync("剪贴板是空的", "先复制一段 Markdown 文本再试。");
                return;
            }
            var converted = MarkdownConverter.ToBbCode(text);
            if (!await shell.ConfirmAsync("转换为 BBCode？",
                    "将把剪贴板里的 Markdown 转换成 Steam BBCode 并替换当前描述。\n\n" +
                    "转换是保守的：只处理标题、列表、链接、图片、粗体、斜体、代码块和引用。",
                    "转换并替换")) return;
            workspace.SetDescription(converted);
            SyncFromWorkspace();
        }

        private void OnCompare(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button) return;
            var menu = new ContextMenu();
            var remote = new MenuItem { Header = "与远端描述比较", IsEnabled = workspace.HasRemoteText };
            remote.Click += async (_, __) => await shell.ShowDiffAsync("本地与远端描述",
                "本地 · " + workspace.ActiveLanguageName, workspace.Description,
                "远端 · " + workspace.ActiveLanguageName, workspace.RemoteDescriptionText);
            menu.Items.Add(remote);

            var uploaded = new MenuItem { Header = "与上次发布比较", IsEnabled = workspace.HasUploadedText };
            uploaded.Click += async (_, __) => await shell.ShowDiffAsync("本地与上次发布",
                "上次发布 · " + workspace.ActiveLanguageName, workspace.UploadedDescriptionText,
                "本地 · " + workspace.ActiveLanguageName, workspace.Description);
            menu.Items.Add(uploaded);

            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private async void OnDiffRemote(object sender, RoutedEventArgs e)
        {
            if (!workspace.HasRemoteText)
            {
                await shell.ShowMessageAsync("还没有远端文本", "请先同步远端。");
                return;
            }
            await shell.ShowDiffAsync("本地与远端描述",
                "本地 · " + workspace.ActiveLanguageName, workspace.Description,
                "远端 · " + workspace.ActiveLanguageName, workspace.RemoteDescriptionText);
        }

        private async void OnHistory(object sender, RoutedEventArgs e)
        {
            var files = StudioStore.HistoryFiles(workspace.Mod);
            if (files.Count == 0)
            {
                await shell.ShowMessageAsync("还没有历史版本", "每次自动保存都会生成一份快照。");
                return;
            }
            var path = await shell.PickHistoryAsync(files);
            if (path == null) return;
            if (await workspace.RestoreHistoryAsync(path))
            {
                SyncFromWorkspace();
                shell.Toast("已恢复历史版本", "ok");
            }
        }
    }
}
