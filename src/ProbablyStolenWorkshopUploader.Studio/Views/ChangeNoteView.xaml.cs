using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ProbablyStolenWorkshopUploader.Core;
using ProbablyStolenWorkshopUploader.Studio.ViewModels;

namespace ProbablyStolenWorkshopUploader.Studio.Views
{
    public partial class ChangeNoteView : UserControl, IPage
    {
        private readonly ShellWindow shell;
        private readonly Workspace workspace;
        private readonly DispatcherTimer previewTimer;
        private bool syncing;

        public ChangeNoteView(ShellWindow shell, Workspace workspace)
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
                workspace.SetChangeNote(Editor.Text);
                previewTimer.Stop();
                previewTimer.Start();
            };
            Editor.SubmitRequested += (_, __) => shell.ShowPage("publish");
            Loaded += (_, __) => workspace.Refreshed += OnRefreshed;
            Unloaded += (_, __) => workspace.Refreshed -= OnRefreshed;
            Sync();
        }

        public void Refresh() => Sync();
        public void RefreshTheme() { Editor.RefreshColors(); Preview.Render(Editor.Text); }
        private void OnRefreshed() => Sync();

        private void Sync()
        {
            syncing = true;
            try
            {
                if (Editor.Text != workspace.ChangeNote) Editor.Text = workspace.ChangeNote ?? "";
            }
            finally
            {
                syncing = false;
            }
            Preview.Render(workspace.ChangeNote);
            Sts2TextButton.Visibility = workspace.Sts2Store != null ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        }

        private void OnSts2Text(object sender, RoutedEventArgs e) =>
            Sts2TextActions.Open(Sts2TextButton, shell, workspace, true, Sync);

        private void OnTemplates(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button) return;
            var menu = new ContextMenu();
            foreach (var template in TemplateStore.BuiltIns().Where(t => t.Kind == TemplateKind.ChangeNote))
            {
                var item = new MenuItem { Header = template.Name };
                item.Click += async (_, __) =>
                {
                    var fill = TemplateStore.Render(template, workspace.Mod, DateTime.Now);
                    if (!string.IsNullOrWhiteSpace(workspace.ChangeNote) &&
                        !await shell.ConfirmAsync("替换当前更新说明？", "当前内容会保留在草稿历史中。", "替换")) return;
                    workspace.SetChangeNote(fill.Body);
                    Sync();
                };
                menu.Items.Add(item);
            }
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private void OnUsePrevious(object sender, RoutedEventArgs e)
        {
            var note = workspace.Studio?.LastUploaded?.ChangeNote ?? "";
            if (string.IsNullOrWhiteSpace(note))
            {
                shell.Toast("上次发布没有填写更新说明", "warn");
                return;
            }
            workspace.SetChangeNote(note);
            Sync();
            shell.Toast("已沿用上次的更新说明", "ok");
        }
    }
}
