using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ProbablyStolenWorkshopUploader.Studio.Controls;
using ProbablyStolenWorkshopUploader.Studio.Services;

namespace ProbablyStolenWorkshopUploader.Studio
{
    internal sealed class BackupManagerRequest
    {
        internal string Title = "备份管理";
        internal string Subtitle = "每次自动保存或手动备份都会留下记录；手动备份不会被自动清理。";
        internal string EmptyHint = "还没有备份。";
        internal Func<List<BackupEntry>> Reload;
        internal Func<BackupEntry, string> ReadText;
        internal Func<BackupEntry, string> CurrentText;
        internal Func<string, Task<BackupResult>> CreateManual;
        internal Func<BackupEntry, Task<bool>> Restore;
        internal Func<BackupEntry, Task<bool>> Delete;
        internal Func<int> CleanupAuto;
        internal Func<BackupEntry> Selected;
        internal bool? InitialMarkdown;
        internal bool OpenNewBackup;
        /// <summary>
        /// Scope requested by the menu that opened the manager (the "new backup" item lives inside a
        /// per-language / change-note group). Used while no specific backup is selected.
        /// </summary>
        internal (bool Note, string Language, bool Markdown)? InitialScope;
    }

    public partial class ShellWindow
    {
        /// <summary>
        /// Opens the backup manager for the selected mod. XML drafts show upload.xml snapshots;
        /// STS2 projects show every BBCode and Markdown text backup across languages and scopes.
        /// </summary>
        internal async Task ShowBackupManagerAsync(bool? markdown = null, bool openNewBackup = false,
            bool? note = null, string language = null, bool scopeFromMenu = false)
        {
            var ws = workspace;
            if (ws?.Mod == null)
            {
                Toast("请先选择一个 Mod", "warn");
                return;
            }
            var sts2 = ws.Sts2Store;
            var request = new BackupManagerRequest
            {
                InitialMarkdown = markdown,
                OpenNewBackup = openNewBackup,
                Subtitle = "自动备份带「自动备份」标记，手动备份可自定义名称且不会被自动清理；选中即可与当前版本比对。"
            };
            if (scopeFromMenu && sts2 != null)
                request.InitialScope = (note ?? false, language ?? "", markdown ?? false);
            if (sts2 != null)
            {
                var store = sts2;
                request.Title = "备份管理 · 文案";
                request.EmptyHint = "还没有文案备份。可在右下角新建手动备份。";
                request.Reload = () => store.AllBackupEntries(ws.Mod);
                request.ReadText = entry => ws.ReadBackupTextFor(entry);
                request.CurrentText = entry => ws.CurrentTextForBackup(entry);
                request.CreateManual = label =>
                {
                    var selected = request.Selected?.Invoke();
                    bool isNote, isMarkdown;
                    string source;
                    if (selected != null)
                    {
                        // The backup manager's "new backup" button backs up the selected backup's slot.
                        isNote = selected.Note;
                        isMarkdown = selected.Markdown;
                        source = selected.Language;
                    }
                    else if (request.InitialScope is { } initial)
                    {
                        // Opened from a "new backup" menu item: keep the language / change-note group
                        // (and the STS2 default Markdown slot) the author clicked, not the newest entry.
                        isNote = initial.Note;
                        isMarkdown = initial.Markdown;
                        source = initial.Language;
                    }
                    else
                    {
                        isNote = false;
                        isMarkdown = markdown ?? false;
                        source = ws.Language;
                    }
                    string slot = string.IsNullOrEmpty(source) ? null : source;
                    string text = isMarkdown
                        ? Sts2ProjectStore.ReadMarkdown(ws.Mod, isNote, slot)
                        : isNote ? ws.ChangeNote : ws.LocalizedDescription(slot);
                    // Non-note text backups capture the title of the same slot as well.
                    string title = isNote || isMarkdown
                        ? ""
                        : (slot == null ? ws.Title : ws.LocalizedTitle(slot));
                    return Task.Run(() => store.Snapshot(ws.Mod, isNote, slot, isMarkdown, text,
                        Settings.HistoryLimit, null, BackupKind.Manual, label, title));
                };
                request.Restore = entry => ws.RestoreTextBackupAsync(entry);
                request.Delete = entry => Task.FromResult(store.DeleteBackup(ws.Mod, entry.Path));
                request.CleanupAuto = () => store.CleanupAuto(ws.Mod, Settings.HistoryLimit);
            }
            else
            {
                request.Title = "备份管理 · 草稿";
                request.EmptyHint = "还没有草稿备份。可在右下角新建手动备份。";
                request.Reload = () => ws.BackupEntries();
                request.ReadText = entry => ws.ReadBackupTextFor(entry);
                request.CurrentText = _ => ws.CurrentDraftText();
                request.CreateManual = label => Task.FromResult(ws.CreateManualBackup(label));
                request.Restore = entry => ws.RestoreHistoryAsync(entry.Path);
                request.Delete = entry => Task.FromResult(ws.DeleteBackup(entry.Path));
                request.CleanupAuto = () => ws.CleanupAutoBackups();
            }
            if (await ShowBackupManagerAsync(request))
                Toast("已恢复所选备份", "ok");
        }

        /// <summary>
        /// Backup manager: search + filters on the left, diff preview against the current version
        /// on the right, with restore/delete/new-backup actions. Works for XML drafts and STS2 text.
        /// </summary>
        internal Task<bool> ShowBackupManagerAsync(BackupManagerRequest request)
        {
            var completion = new TaskCompletionSource<bool>();
            var all = new List<BackupEntry>();
            var suppressSelection = false;
            BackupEntry current = null;
            var startUnselected = request.OpenNewBackup && request.InitialScope != null;
            request.Selected = () => current;

            var root = new Grid { Margin = new Thickness(22, 20, 22, 18), Width = 920, Height = 640 };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---- header
            var header = new StackPanel();
            header.Children.Add(DialogTitle(request.Title));
            header.Children.Add(new TextBlock
            {
                Text = request.Subtitle, Margin = new Thickness(0, 6, 0, 0), FontSize = 12,
                Foreground = (Brush)FindResource("App.TextTertiary"), TextWrapping = TextWrapping.Wrap
            });
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            // ---- toolbar: search + filters
            var toolbar = new Grid { Margin = new Thickness(0, 14, 0, 12) };
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });

            var search = new TextBox
            {
                Style = (Style)FindResource("Input"), Tag = "搜索名称、时间、范围或内容…",
                Height = 34, Padding = new Thickness(32, 7, 10, 7)
            };
            var searchWrap = new Grid();
            searchWrap.Children.Add(search);
            searchWrap.Children.Add(new Icon
            {
                Data = (Geometry)FindResource("I.search"), Size = 14, Margin = new Thickness(11, 0, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false, Foreground = (Brush)FindResource("App.TextTertiary")
            });
            Grid.SetColumn(searchWrap, 0);
            toolbar.Children.Add(searchWrap);

            var kindFilter = new ComboBox { Style = (Style)FindResource("Select"), Height = 34 };
            kindFilter.Items.Add(new ComboBoxItem { Content = "全部类型", Tag = "" });
            kindFilter.Items.Add(new ComboBoxItem { Content = "手动备份", Tag = BackupKind.Manual });
            kindFilter.Items.Add(new ComboBoxItem { Content = "自动备份", Tag = BackupKind.Auto });
            kindFilter.Items.Add(new ComboBoxItem { Content = "同步远端前", Tag = BackupKind.Sync });
            kindFilter.SelectedIndex = 0;
            Grid.SetColumn(kindFilter, 2);
            toolbar.Children.Add(kindFilter);

            var timeFilter = new ComboBox { Style = (Style)FindResource("Select"), Height = 34 };
            timeFilter.Items.Add(new ComboBoxItem { Content = "全部时间", Tag = 0 });
            timeFilter.Items.Add(new ComboBoxItem { Content = "今天", Tag = 1 });
            timeFilter.Items.Add(new ComboBoxItem { Content = "最近 7 天", Tag = 7 });
            timeFilter.Items.Add(new ComboBoxItem { Content = "最近 30 天", Tag = 30 });
            timeFilter.SelectedIndex = 0;
            Grid.SetColumn(timeFilter, 4);
            toolbar.Children.Add(timeFilter);

            var formatFilter = new ComboBox { Style = (Style)FindResource("Select"), Height = 34 };
            formatFilter.Items.Add(new ComboBoxItem { Content = "全部格式", Tag = "" });
            formatFilter.Items.Add(new ComboBoxItem { Content = "BBCode", Tag = "BBCode" });
            formatFilter.Items.Add(new ComboBoxItem { Content = "Markdown", Tag = "Markdown" });
            formatFilter.Items.Add(new ComboBoxItem { Content = "XML 草稿", Tag = "XML" });
            if (request.InitialMarkdown.HasValue)
                formatFilter.SelectedIndex = request.InitialMarkdown.Value ? 2 : 1;
            else formatFilter.SelectedIndex = 0;
            Grid.SetColumn(formatFilter, 6);
            toolbar.Children.Add(formatFilter);
            Grid.SetRow(toolbar, 1);
            root.Children.Add(toolbar);

            // ---- main: list + preview
            var main = new Grid();
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var listBorder = new Border
            {
                Background = (Brush)FindResource("App.Sunken"),
                BorderBrush = (Brush)FindResource("App.Border"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10)
            };
            var list = new ListBox
            {
                Style = (Style)FindResource("ListBase"), Background = Brushes.Transparent,
                BorderThickness = new Thickness(0), Padding = new Thickness(4)
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Auto);
            Grid.SetColumn(listBorder, 0);
            main.Children.Add(listBorder);

            var emptyText = new TextBlock
            {
                Text = request.EmptyHint, Foreground = (Brush)FindResource("App.TextTertiary"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(20)
            };
            listBorder.Child = new Grid { Children = { list, emptyText } };

            var previewBorder = new Border
            {
                Background = (Brush)FindResource("App.Sunken"),
                BorderBrush = (Brush)FindResource("App.Border"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12)
            };
            var previewGrid = new Grid();
            previewGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            previewGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var previewHeader = new StackPanel { Margin = new Thickness(2, 0, 2, 10) };
            var previewTitle = new TextBlock
            {
                Text = "选择左侧的备份查看与当前版本的比对", FontWeight = FontWeights.SemiBold,
                FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis
            };
            var previewMeta = new TextBlock
            {
                Text = "", Margin = new Thickness(0, 4, 0, 0), FontSize = 11.5,
                Foreground = (Brush)FindResource("App.TextTertiary"), TextWrapping = TextWrapping.Wrap
            };
            previewHeader.Children.Add(previewTitle);
            previewHeader.Children.Add(previewMeta);
            Grid.SetRow(previewHeader, 0);
            previewGrid.Children.Add(previewHeader);

            var diff = new DiffView();
            Grid.SetRow(diff, 1);
            previewGrid.Children.Add(diff);
            previewBorder.Child = previewGrid;
            Grid.SetColumn(previewBorder, 2);
            main.Children.Add(previewBorder);
            Grid.SetRow(main, 2);
            root.Children.Add(main);

            // ---- inline strip (confirm / new backup name)
            var stripBorder = new Border
            {
                Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(12, 10, 12, 10),
                Background = (Brush)FindResource("App.SurfaceActive"),
                BorderBrush = (Brush)FindResource("App.Border"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8)
            };
            var stripHost = new StackPanel();
            stripBorder.Child = stripHost;
            Grid.SetRow(stripBorder, 3);
            root.Children.Add(stripBorder);

            // ---- footer
            var footer = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var status = new TextBlock
            {
                Text = "", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("App.TextSecondary"), TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 12, 0)
            };
            Grid.SetColumn(status, 0);
            footer.Children.Add(status);
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right
            };
            Grid.SetColumn(buttons, 1);
            footer.Children.Add(buttons);
            var cleanupButton = new Button
            {
                Content = "清理自动备份", Style = (Style)FindResource("Button.Ghost"),
                MinWidth = 100, Visibility = request.CleanupAuto != null ? Visibility.Visible : Visibility.Collapsed
            };
            var newButton = new Button
            {
                Content = "新建备份…", Style = (Style)FindResource("Button.Secondary"),
                MinWidth = 104, Margin = new Thickness(8, 0, 0, 0),
                Visibility = request.CreateManual != null ? Visibility.Visible : Visibility.Collapsed
            };
            var deleteButton = new Button
            {
                Content = "删除", Style = (Style)FindResource("Button.Danger"),
                MinWidth = 78, Margin = new Thickness(8, 0, 0, 0),
                Visibility = request.Delete != null ? Visibility.Visible : Visibility.Collapsed, IsEnabled = false
            };
            var restoreButton = new Button
            {
                Content = "恢复此备份", Style = (Style)FindResource("Button.Primary"),
                MinWidth = 110, Margin = new Thickness(8, 0, 0, 0),
                Visibility = request.Restore != null ? Visibility.Visible : Visibility.Collapsed, IsEnabled = false
            };
            var closeButton = new Button
            {
                Content = "关闭", Style = (Style)FindResource("Button.Ghost"),
                MinWidth = 80, Margin = new Thickness(8, 0, 0, 0)
            };
            buttons.Children.Add(cleanupButton);
            buttons.Children.Add(newButton);
            buttons.Children.Add(deleteButton);
            buttons.Children.Add(restoreButton);
            buttons.Children.Add(closeButton);
            Grid.SetRow(footer, 4);
            root.Children.Add(footer);

            void HideStrip()
            {
                stripBorder.Visibility = Visibility.Collapsed;
                stripHost.Children.Clear();
            }

            void ShowStrip(string message, string confirmLabel, bool danger, string inputPlaceholder,
                Func<string, Task> onConfirm)
            {
                stripHost.Children.Clear();
                stripBorder.Visibility = Visibility.Visible;
                var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var text = new TextBlock
                {
                    Text = message, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("App.Text"), TextWrapping = TextWrapping.Wrap,
                    MaxWidth = inputPlaceholder == null ? 560 : 320
                };
                row.Children.Add(text);
                TextBox input = null;
                if (inputPlaceholder != null)
                {
                    input = new TextBox
                    {
                        Style = (Style)FindResource("Input"), Tag = inputPlaceholder, Width = 240, Height = 32,
                        Margin = new Thickness(12, 0, 0, 0)
                    };
                    row.Children.Add(input);
                }
                var cancel = new Button
                {
                    Content = "取消", Style = (Style)FindResource("Button.Secondary"),
                    MinWidth = 72, Height = 30, Margin = new Thickness(12, 0, 0, 0)
                };
                var confirm = new Button
                {
                    Content = confirmLabel,
                    Style = (Style)FindResource(danger ? "Button.Danger" : "Button.Primary"),
                    MinWidth = 86, Height = 30, Margin = new Thickness(8, 0, 0, 0)
                };
                cancel.Click += (_, __) => HideStrip();
                confirm.Click += async (_, __) =>
                {
                    confirm.IsEnabled = false;
                    try { await onConfirm(input?.Text ?? ""); }
                    catch (Exception e) { previewMeta.Text = "操作失败：" + e.Message; }
                    finally { confirm.IsEnabled = true; }
                };
                row.Children.Add(cancel);
                row.Children.Add(confirm);
                stripHost.Children.Add(row);
                if (input != null)
                {
                    input.Loaded += (_, __) => input.Focus();
                }
            }

            void UpdatePreview()
            {
                if (current == null)
                {
                    previewTitle.Text = "选择左侧的备份查看与当前版本的比对";
                    previewMeta.Text = "";
                    diff.SetDiff("备份 → 当前版本", "", "");
                    restoreButton.IsEnabled = false;
                    deleteButton.IsEnabled = false;
                    return;
                }
                previewTitle.Text = current.Label;
                previewMeta.Text = current.KindName + "  ·  " + current.MetaLine;
                var backupText = request.ReadText?.Invoke(current) ?? "";
                var currentText = request.CurrentText?.Invoke(current) ?? "";
                diff.SetDiff("备份（左） → 当前版本（右）", backupText, currentText);
                restoreButton.IsEnabled = request.Restore != null;
                deleteButton.IsEnabled = request.Delete != null && !current.IsLegacy;
            }

            void RebuildList()
            {
                var query = (search.Text ?? "").Trim();
                var kind = (kindFilter.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
                var format = (formatFilter.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
                var days = (timeFilter.SelectedItem as ComboBoxItem)?.Tag is int value ? value : 0;
                var now = DateTime.Now;
                IEnumerable<BackupEntry> filtered = all;
                if (kind.Length > 0) filtered = filtered.Where(e => string.Equals(e.Kind, kind, StringComparison.Ordinal));
                if (format.Length > 0) filtered = filtered.Where(e => string.Equals(e.Format, format, StringComparison.OrdinalIgnoreCase));
                if (days > 0)
                {
                    var cutoff = now.AddDays(-days);
                    filtered = filtered.Where(e => e.Time >= cutoff);
                }
                if (query.Length > 0)
                    filtered = filtered.Where(e =>
                        (e.Label ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (e.KindName ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (e.Scope ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (e.Format ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (e.Title ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (e.Snippet ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        e.TimeText.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
                var list2 = filtered.ToList();

                suppressSelection = true;
                try
                {
                    list.Items.Clear();
                    foreach (var entry in list2)
                        list.Items.Add(BuildBackupRow(entry));
                    var keepKey = current?.Key;
                    var match = keepKey == null
                        ? null
                        : list2.FirstOrDefault(e => string.Equals(e.Key, keepKey, StringComparison.OrdinalIgnoreCase));
                    // A manager opened from a menu group starts without a selection, so the pending
                    // "new backup" request targets that group instead of the newest unrelated entry.
                    var index = match != null
                        ? list2.IndexOf(match)
                        : list2.Count > 0 && !(startUnselected && keepKey == null) ? 0 : -1;
                    if (index >= 0)
                    {
                        list.SelectedIndex = index;
                        current = list2[index];
                    }
                    else
                    {
                        list.SelectedIndex = -1;
                        current = null;
                    }
                }
                finally
                {
                    suppressSelection = false;
                }
                emptyText.Visibility = list2.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                emptyText.Text = all.Count == 0 ? request.EmptyHint : "没有符合搜索或筛选条件的备份。";
                UpdatePreview();
            }

            ListBoxItem BuildBackupRow(BackupEntry entry)
            {
                var stack = new StackPanel();
                var titleRow = new DockPanel { LastChildFill = true };
                var badge = new Border
                {
                    Style = (Style)FindResource("Chip"),
                    Background = (Brush)FindResource(entry.Kind == BackupKind.Manual ? "App.AccentSoft"
                        : entry.Kind == BackupKind.Sync ? "App.WarnSoft" : "App.SurfaceActive"),
                    Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                badge.Child = new TextBlock
                {
                    Text = entry.KindName, FontSize = 10.5,
                    Foreground = (Brush)FindResource(entry.Kind == BackupKind.Manual ? "App.Accent"
                        : entry.Kind == BackupKind.Sync ? "App.Warn" : "App.TextSecondary")
                };
                DockPanel.SetDock(badge, Dock.Right);
                titleRow.Children.Add(badge);
                titleRow.Children.Add(new TextBlock
                {
                    Text = entry.Label, FontWeight = FontWeights.SemiBold, FontSize = 12.5,
                    TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
                });
                stack.Children.Add(titleRow);
                stack.Children.Add(new TextBlock
                {
                    Text = entry.MetaLine, Margin = new Thickness(0, 3, 0, 0), FontSize = 11,
                    Foreground = (Brush)FindResource("App.TextTertiary"), TextTrimming = TextTrimming.CharacterEllipsis
                });
                if (!string.IsNullOrWhiteSpace(entry.Snippet))
                    stack.Children.Add(new TextBlock
                    {
                        Text = entry.Snippet, Margin = new Thickness(0, 2, 0, 0), FontSize = 11,
                        Foreground = (Brush)FindResource("App.TextSecondary"), TextTrimming = TextTrimming.CharacterEllipsis
                    });
                return new ListBoxItem { Content = stack, Tag = entry, Padding = new Thickness(8, 7, 8, 7) };
            }

            void ReloadAll()
            {
                all = request.Reload?.Invoke() ?? new List<BackupEntry>();
                RebuildList();
            }

            search.TextChanged += (_, __) => RebuildList();
            kindFilter.SelectionChanged += (_, __) => { if (list != null) RebuildList(); };
            timeFilter.SelectionChanged += (_, __) => { if (list != null) RebuildList(); };
            formatFilter.SelectionChanged += (_, __) => { if (list != null) RebuildList(); };
            list.SelectionChanged += (_, __) =>
            {
                if (suppressSelection) return;
                startUnselected = false;
                current = (list.SelectedItem as ListBoxItem)?.Tag as BackupEntry;
                HideStrip();
                UpdatePreview();
            };

            newButton.Click += (_, __) =>
            {
                ShowStrip("新备份名称（留空使用默认名称）：", "创建备份", false, "例如：发布前 / 手动备份", async text =>
                {
                    if (request.CreateManual == null) return;
                    var result = await request.CreateManual(text);
                    HideStrip();
                    all = request.Reload?.Invoke() ?? new List<BackupEntry>();
                    if (result != null && result.Created && !string.IsNullOrEmpty(result.Path))
                        current = all.FirstOrDefault(e => string.Equals(e.Path, result.Path, StringComparison.OrdinalIgnoreCase))
                                  ?? current;
                    else if (result != null && result.Duplicate && !string.IsNullOrEmpty(result.Path))
                        current = all.FirstOrDefault(e => string.Equals(e.Path, result.Path, StringComparison.OrdinalIgnoreCase))
                                  ?? current;
                    status.Text = result?.Message ?? "";
                    RebuildList();
                });
            };

            cleanupButton.Click += (_, __) =>
            {
                try
                {
                    if (request.CleanupAuto == null) return;
                    var removed = request.CleanupAuto();
                    status.Text = removed > 0
                        ? "已清理 " + removed + " 份旧自动备份；手动备份均已保留。"
                        : "自动备份无需清理（都在保留期内，或索引暂时无法读取）。";
                    ReloadAll();
                }
                catch (Exception e)
                {
                    // A plain Click handler must not let an I/O error escape to the dispatcher.
                    StudioLog.Warn("清理自动备份失败：" + e);
                    status.Text = "清理自动备份失败：" + e.Message;
                }
            };

            deleteButton.Click += (_, __) =>
            {
                if (current == null || request.Delete == null) return;
                var target = current;
                ShowStrip("删除备份「" + target.Label + "」？此操作不可撤销。", "删除", true, null, async _ =>
                {
                    var ok = await request.Delete(target);
                    HideStrip();
                    if (ok)
                    {
                        if (ReferenceEquals(current, target)) current = null;
                        status.Text = "已删除「" + target.Label + "」。";
                        ReloadAll();
                    }
                    else status.Text = "删除失败，请查看日志。";
                });
            };

            restoreButton.Click += (_, __) =>
            {
                if (current == null || request.Restore == null) return;
                var target = current;
                ShowStrip("用备份「" + target.Label + "」覆盖当前版本？当前内容会先自动备份。", "恢复", false, null, async _ =>
                {
                    var ok = await request.Restore(target);
                    HideStrip();
                    if (ok)
                    {
                        CloseDialog();
                        completion.TrySetResult(true);
                    }
                    else ReloadAll();
                });
            };

            closeButton.Click += (_, __) => { CloseDialog(); completion.TrySetResult(false); };

            ReloadAll();
            ShowDialog(root, 980);
            if (request.OpenNewBackup && newButton.Visibility == Visibility.Visible)
                newButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return completion.Task;
        }
    }
}
