using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ProbablyStolenWorkshopUploader.Core;
using ProbablyStolenWorkshopUploader.Studio.ViewModels;

namespace ProbablyStolenWorkshopUploader.Studio.Views
{
    public partial class FilesView : UserControl, IPage
    {
        private readonly ShellWindow shell;
        private readonly Workspace workspace;

        public FilesView(ShellWindow shell, Workspace workspace)
        {
            InitializeComponent();
            this.shell = shell;
            this.workspace = workspace;
            DataContext = workspace;
            FileList.ItemsSource = workspace.Files;
            Loaded += (_, __) =>
            {
                workspace.FilesUpdated += OnFilesUpdated;
                workspace.Refreshed += OnRefreshed;
                workspace.PropertyChanged += OnWorkspacePropertyChanged;
            };
            Unloaded += (_, __) =>
            {
                workspace.FilesUpdated -= OnFilesUpdated;
                workspace.Refreshed -= OnRefreshed;
                workspace.PropertyChanged -= OnWorkspacePropertyChanged;
            };
            ExcludeBox.Text = workspace.ExcludeText;
            UpdateWarnings();
        }

        public void Refresh()
        {
            ExcludeBox.Text = workspace.ExcludeText;
            UpdateWarnings();
        }

        private void OnFilesUpdated() => Dispatcher.BeginInvoke(new Action(UpdateWarnings));
        private void OnRefreshed() => Dispatcher.BeginInvoke(new Action(UpdateWarnings));

        private void OnWorkspacePropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            // The failure banner follows ScanFailed/ScanError, which change without a file refresh.
            if (e.PropertyName == nameof(Workspace.ScanFailed) || e.PropertyName == nameof(Workspace.ScanError))
                Dispatcher.BeginInvoke(new Action(UpdateWarnings));
        }

        private void UpdateWarnings()
        {
            var failed = workspace.ScanFailed;
            ErrorCard.Visibility = failed ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            WarningCard.Visibility = !failed && workspace.Warnings.Count > 0
                ? System.Windows.Visibility.Visible
                : System.Windows.Visibility.Collapsed;
        }

        private void OnOpenLog(object sender, RoutedEventArgs e)
        {
            var error = Services.LogLauncher.Open();
            if (error.Length != 0) shell.Toast("无法打开日志：" + error, "error");
        }

        private async void OnRescan(object sender, RoutedEventArgs e)
        {
            await workspace.BuildPlanAsync(true);
            UpdateWarnings();
            shell.Toast("已重新扫描内容包", "ok");
        }

        private void OnToggleExclude(object sender, RoutedEventArgs e)
        {
            var open = ExcludePanel.Visibility != System.Windows.Visibility.Visible;
            ExcludePanel.Visibility = open ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            if (open)
            {
                ExcludeBox.Text = workspace.ExcludeText;
                ExcludeBox.Focus();
            }
        }

        private void OnPreset(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: string tag } || !int.TryParse(tag, out var index)) return;
            var rules = ExcludePresets.Add(UploadMetadata.Rules(ExcludeBox.Text), index);
            ExcludeBox.Text = string.Join("\n", rules);
        }

        private async void OnApplyExclude(object sender, RoutedEventArgs e)
        {
            workspace.SetExcludeText(ExcludeBox.Text);
            await workspace.SaveAsync(true);
            await workspace.BuildPlanAsync(true);
            UpdateWarnings();
            shell.Toast("排除规则已应用", "ok");
        }
    }
}
