using System;
using System.Windows;
using System.Windows.Controls;
using ProbablyStolenWorkshopUploader.Studio.ViewModels;

namespace ProbablyStolenWorkshopUploader.Studio.Views
{
    public partial class OverviewView : UserControl, IPage
    {
        private readonly ShellWindow shell;
        private readonly Workspace workspace;

        public OverviewView(ShellWindow shell, Workspace workspace)
        {
            InitializeComponent();
            this.shell = shell;
            this.workspace = workspace;
            DataContext = workspace;
            workspace.Refreshed += OnRefreshed;
            Unloaded += (_, __) => workspace.Refreshed -= OnRefreshed;
            UpdateBanners();
        }

        private void OnRefreshed() => UpdateBanners();

        public void Refresh() => UpdateBanners();

        private void UpdateBanners()
        {
            RemoteBanner.Visibility = workspace.RemoteNewer ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            var hasWarnings = workspace.Warnings.Count > 0;
            WarningsCard.Visibility = hasWarnings ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            // When the scan is clean the card would leave a hole, so show what was checked instead.
            AllClearCard.Visibility = hasWarnings || workspace.ScanFailed
                ? System.Windows.Visibility.Collapsed
                : System.Windows.Visibility.Visible;
        }

        private void OnGoPublish(object sender, RoutedEventArgs e) => shell.ShowPage("publish");
        private void OnGoFiles(object sender, RoutedEventArgs e) => shell.ShowPage("files");
        private async void OnCheckReview(object sender, RoutedEventArgs e) => await workspace.CheckReviewAsync();
        private void OnReviewPolicy(object sender, RoutedEventArgs e) => workspace.OpenSts2ReviewPolicy();

        private async void OnSync(object sender, RoutedEventArgs e)
        {
            if (!workspace.IsBound)
            {
                shell.Toast("请先绑定工坊条目", "warn");
                return;
            }
            await workspace.RefreshRemoteAsync(false);
            UpdateBanners();
        }

        private async void OnLoadRemote(object sender, RoutedEventArgs e)
        {
            if (!await shell.ConfirmAsync("载入远端版本",
                    "将用远端 " + workspace.ActiveLanguageName + " 的标题与描述替换当前编辑内容。\n\n" +
                    "本地未保存的改动会保留在草稿历史中，但当前编辑框会被覆盖。",
                    "载入远端")) return;
            await workspace.LoadRemoteIntoDraftAsync();
            UpdateBanners();
            shell.Toast("已载入远端版本", "ok");
        }

        private async void OnDiffRemote(object sender, RoutedEventArgs e)
        {
            if (!workspace.HasRemoteText)
            {
                await shell.ShowMessageAsync("还没有远端文本",
                    "请先同步远端，或确认这个条目在 Steam 上已经有描述。");
                return;
            }
            await shell.ShowDiffAsync("本地与远端描述",
                "本地 · " + workspace.ActiveLanguageName, workspace.Description,
                "远端 · " + workspace.ActiveLanguageName, workspace.RemoteDescriptionText);
        }

        private void OnSelectChanged(object sender, RoutedEventArgs e)
        {
            foreach (var change in workspace.Changes)
                if (change.IsEnabled) change.IsSelected = true;
        }

        private void OnSelectNone(object sender, RoutedEventArgs e)
        {
            foreach (var change in workspace.Changes) change.IsSelected = false;
        }

        private void OnOpenWorkshop(object sender, RoutedEventArgs e) => workspace.OpenWorkshop();
        private void OnOpenFolder(object sender, RoutedEventArgs e) => workspace.OpenFolder();

        private void OnCopyId(object sender, RoutedEventArgs e)
        {
            if (workspace.ItemId == 0)
            {
                shell.Toast("还没有绑定工坊条目", "warn");
                return;
            }
            try
            {
                Clipboard.SetText(workspace.ItemId.ToString());
                shell.Toast("工坊 ID 已复制", "ok");
            }
            catch (Exception ex)
            {
                shell.Toast("复制失败：" + ex.Message, "error");
            }
        }

        private async void OnBind(object sender, RoutedEventArgs e) => await shell.ShowBindDialogAsync();
    }
}
