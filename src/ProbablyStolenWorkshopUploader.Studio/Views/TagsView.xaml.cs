using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ProbablyStolenWorkshopUploader.Studio.ViewModels;

namespace ProbablyStolenWorkshopUploader.Studio.Views
{
    public partial class TagsView : UserControl, IPage
    {
        private readonly ShellWindow shell;
        private readonly Workspace workspace;

        public TagsView(ShellWindow shell, Workspace workspace)
        {
            InitializeComponent();
            this.shell = shell;
            this.workspace = workspace;
            DataContext = workspace;
            Loaded += (_, __) =>
            {
                workspace.Refreshed += OnRefreshed;
                workspace.PropertyChanged += OnPropertyChanged;
            };
            Unloaded += (_, __) =>
            {
                workspace.Refreshed -= OnRefreshed;
                workspace.PropertyChanged -= OnPropertyChanged;
            };
            UpdateSuggestions();
            UpdateHint();
        }

        public void Refresh()
        {
            UpdateSuggestions();
            UpdateHint();
        }

        private void OnRefreshed()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                UpdateSuggestions();
                UpdateHint();
            }));
        }

        private void OnPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Workspace.TagsText))
            {
                UpdateSuggestions();
                UpdateHint();
            }
        }

        private void UpdateSuggestions()
        {
            var existing = new HashSet<string>(workspace.Tags, StringComparer.OrdinalIgnoreCase);
            Suggestions.ItemsSource = Workspace.SuggestedTags.Where(t => !existing.Contains(t)).ToList();
            EmptyHint.Visibility = workspace.Tags.Count == 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        }

        private void UpdateHint()
        {
            var count = workspace.Tags.Count;
            var tooLong = workspace.Tags.Any(t => Encoding.UTF8.GetByteCount(t) >= 255);
            Hint.Text = count + " / 100 个标签" +
                        (tooLong ? "  ·  有标签超过 255 字节，Steam 会拒绝提交" : "") +
                        "  ·  修改后会自动勾选“标签”字段。";
            Hint.Foreground = (System.Windows.Media.Brush)FindResource(
                count > 100 || tooLong ? "App.Danger" : "App.TextTertiary");
        }

        private void OnAddTag(object sender, RoutedEventArgs e) => AddFromInput();

        private void OnTagKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            AddFromInput();
            e.Handled = true;
        }

        private void AddFromInput()
        {
            var text = TagInput.Text ?? "";
            var parts = text.Split(new[] { ',', '，', ';', '；' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts) workspace.AddTag(part);
            TagInput.Clear();
            UpdateSuggestions();
            UpdateHint();
        }

        private void OnRemoveTag(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string tag }) workspace.RemoveTag(tag);
            UpdateSuggestions();
            UpdateHint();
        }

        private void OnSuggestionClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Content: string tag })
            {
                workspace.AddTag(tag);
                UpdateSuggestions();
                UpdateHint();
            }
        }
    }
}
