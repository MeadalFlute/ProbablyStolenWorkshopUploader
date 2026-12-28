using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using ProbablyStolenWorkshopUploader.Core;
using ProbablyStolenWorkshopUploader.Studio.Controls;
using ProbablyStolenWorkshopUploader.Studio.Services;
using ProbablyStolenWorkshopUploader.Studio.ViewModels;
using ProbablyStolenWorkshopUploader.Studio.Views;

namespace ProbablyStolenWorkshopUploader.Studio
{
    public partial class ShellWindow : Window
    {
        private const int DwmwaWindowCornerPreference = 33;
        private const int DwmwcpRound = 2;

        private readonly ProjectStore store = new ProjectStore();

        /// <summary>Reads a mod's binding through whichever record format that folder uses.</summary>
        private static IProjectStore StoreFor(LocalMod mod) => RecordRedirect.StoreFor(mod);
        private readonly ObservableCollection<ModCardViewModel> cards = new ObservableCollection<ModCardViewModel>();
        private readonly ObservableCollection<LogEntry> logEntries = new ObservableCollection<LogEntry>();
        private readonly Dictionary<string, UserControl> pages = new Dictionary<string, UserControl>();
        private readonly DispatcherTimer toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };

        private StudioSettings settings;
        private SteamService steam;
        private Workspace workspace;
        private List<LocalMod> mods = new List<LocalMod>();
        private string currentPage = "overview";
        private bool navigating;
        private bool closing;
        private bool closed;
        private bool busyAnimation;

        internal static bool ScreenshotMode { get; set; }

        /// <summary>Screenshot mode normally stays offline; --steam opts into a live Steam session.</summary>
        internal static bool LiveSteam { get; set; }

        internal SteamService Steam => steam;
        internal StudioSettings Settings => settings;
        internal Workspace Workspace => workspace;

        public ShellWindow()
        {
            InitializeComponent();
            RecordRedirect.Install();
            settings = StudioSettings.Load();
            // Screenshot mode picks the theme from the command line; do not overwrite it here.
            ThemeService.Apply(ScreenshotMode ? ThemeService.Current : settings.Theme);
            ThemeService.Changed += OnThemeChanged;

            steam = new SteamService(settings);
            steam.StateChanged += OnSteamStateChanged;
            steam.Tick += OnSteamTick;

            workspace = new Workspace(settings, steam);
            WireWorkspace(workspace);

            ModList.ItemsSource = cards;
            LogList.ItemsSource = logEntries;
            BindGameList();
            StudioLog.Written += OnLogWritten;
            foreach (var entry in StudioLog.Entries) logEntries.Add(entry);

            toastTimer.Tick += (_, __) => { toastTimer.Stop(); ToastCard.Visibility = System.Windows.Visibility.Collapsed; };
            SearchBox.TextChanged += (_, __) => ApplyFilter();

            Loaded += OnLoadedShell;
            Closing += OnClosingShell;
            StateChanged += OnWindowStateChanged;
            PreviewKeyDown += OnShellKeyDown;
        }

        // ------------------------------------------------------------- game profiles
        private bool switchingGame;

        /// <summary>Fills the sidebar game picker and selects the active profile.</summary>
        internal void BindGameList()
        {
            switchingGame = true;
            try
            {
                GameSelect.ItemsSource = null;
                GameSelect.ItemsSource = settings.Games;
                GameSelect.SelectedItem = settings.Games.FirstOrDefault(g =>
                    string.Equals(g.Id, settings.ActiveGameId, StringComparison.OrdinalIgnoreCase));
            }
            finally { switchingGame = false; }
        }

        private void OnGameChanged(object sender, SelectionChangedEventArgs e)
        {
            if (switchingGame || GameSelect.SelectedItem is not GameProfile game) return;
            if (string.Equals(game.Id, settings.ActiveGameId, StringComparison.OrdinalIgnoreCase)) return;

            settings.SetActiveGame(game.Id);
            settings.Save();
            // The Workshop identity changed, so the Steam session must be rebuilt.
            steam?.Reset();
            ModsPath.Text = string.IsNullOrWhiteSpace(settings.ModsRoot) ? "未选择目录" : settings.ModsRoot;
            ScanMods();
            UpdateHeader();
            Toast("已切换到《" + game.Name + "》，AppID " + game.AppId, "info");
        }

        /// <summary>Called after the settings page edits the game list.</summary>
        internal void OnGamesEdited()
        {
            var previous = settings.ActiveGameId;
            settings.SetActiveGame(settings.ActiveGameId);
            BindGameList();
            if (!string.Equals(previous, settings.ActiveGameId, StringComparison.OrdinalIgnoreCase))
            {
                steam?.Reset();
                ScanMods();
            }
            else
            {
                ScanMods();
            }
            UpdateHeader();
        }

        private void WireWorkspace(Workspace ws)
        {            ws.Refreshed += UpdateHeader;
            ws.FilesUpdated += UpdateStatus;
            ws.NavigateRequested += ShowPage;
            ws.Notice += (message, tone) => Toast(message, tone);
            ws.PropertyChanged += (_, e) =>
            {
                UpdateBusy();
                // CanPublish/IsBusy gate the header buttons; without this they can stay
                // stuck disabled after a scan finishes.
                if (e.PropertyName == nameof(Workspace.IsBusy)) UpdateHeader();
            };
        }

        private void UnwireWorkspace(Workspace ws)
        {
            if (ws == null) return;
            ws.Refreshed -= UpdateHeader;
            ws.FilesUpdated -= UpdateStatus;
            ws.NavigateRequested -= ShowPage;
        }

        // ------------------------------------------------------------- startup
        private void OnLoadedShell(object sender, RoutedEventArgs e)
        {
            try
            {
                var handle = new WindowInteropHelper(this).Handle;
                var preference = DwmwcpRound;
                DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref preference, sizeof(int));
            }
            catch { }

            ApplyWindowBounds();
            UpdateThemeIcon();
            UpdateMaxIcon();
            ScanMods(settings.LastModId);
            ActivityPanel.Visibility = settings.ActivityPanelOpen ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

            // Steam is connected lazily: the first remote read or upload initialises it with the
            // active game's AppID. Nothing game-specific happens at startup, so switching games
            // never requires a restart.
            SteamText.Text = "Steam 待连接";
            SteamStatusText.Text = "首次读取或上传时连接 Steam";
            OnSteamStateChanged();
        }

        private void ApplyWindowBounds()
        {
            if (ScreenshotMode)
            {
                Width = settings.WindowWidth;
                Height = settings.WindowHeight;
                Left = -6000;
                Top = -6000;
                return;
            }
            var area = SystemParameters.WorkArea;
            Width = Math.Max(MinWidth, Math.Min(settings.WindowWidth, area.Width - 40));
            Height = Math.Max(MinHeight, Math.Min(settings.WindowHeight, area.Height - 40));
            Left = area.Left + (area.Width - Width) / 2;
            Top = area.Top + (area.Height - Height) / 2;
            if (settings.WindowMaximized) WindowState = WindowState.Maximized;
        }

        /// <summary>
        /// A workspace folder can carry a Deny ACE for the normal user group (some harnesses do
        /// exactly that, and only their own identity group keeps read/write). The tool then starts,
        /// but every write — staging, records, logs — is refused, which looks like "scanning is
        /// broken". Say it once at startup instead of letting the file page fail mysteriously.
        /// </summary>
        private void WarnAboutRestrictedEnvironment()
        {
            var staging = StagingRoot.Resolve(settings);
            var stagingOk = EnvironmentProbe.WriteProbe(staging).StartsWith("可写", StringComparison.Ordinal);
            if (stagingOk && string.IsNullOrEmpty(StagingRoot.FallbackReason)) return;
            var level = EnvironmentProbe.IntegrityLevel();
            StudioLog.Warn("环境受限：完整性级别=" + level + " · 暂存 " + staging + " · " +
                           EnvironmentProbe.WriteProbe(staging));
            Toast("当前环境写不进暂存目录，扫描会退化为只读（不复制内容）。" +
                  "多半是这个文件夹的权限里有「拒绝」条目，或进程被沙箱以低完整性级别启动。", "error");
        }

        private void ScanMods(string selectId = null)
        {
            var errors = new List<string>();
            try
            {
                mods = ProjectStore.Scan(settings.ModsRoot, errors);
            }
            catch (Exception e)
            {
                mods = new List<LocalMod>();
                StudioLog.Error("扫描 Mods 失败：" + e.Message);
                Toast("扫描 Mods 失败：" + e.Message, "error");
            }

            cards.Clear();
            foreach (var mod in mods)
            {
                var card = new ModCardViewModel
                {
                    Mod = mod,
                    Name = mod.Name,
                    SearchText = (mod.Name + " " + mod.Id + " " + mod.Version).ToLowerInvariant()
                };
                try
                {
                    var binding = StoreFor(mod).LoadBinding(mod);
                    card.IsBound = binding.ItemId != 0;
                    card.Badge = binding.ItemId != 0 ? "已绑定" : "未绑定";
                    card.Meta = (string.IsNullOrWhiteSpace(mod.Version) ? "" : "v" + mod.Version + "  ·  ") +
                                (binding.ItemId != 0 ? binding.ItemId.ToString() : mod.Id);
                }
                catch (Exception e)
                {
                    card.Badge = "记录异常";
                    card.Meta = mod.Id;
                    StudioLog.Warn("读取绑定失败（" + mod.Name + "）：" + e.Message);
                }
                cards.Add(card);
            }

            ModCount.Text = mods.Count.ToString();
            ModsPath.Text = string.IsNullOrWhiteSpace(settings.ModsRoot) ? "未选择目录" : settings.ModsRoot;
            StudioLog.Info("扫描目录 " + settings.ModsRoot + "：找到 " + mods.Count + " 个 mod，跳过 " + errors.Count + " 个");
            foreach (var error in errors) StudioLog.Warn("跳过：" + error);
            WarnAboutRestrictedEnvironment();
            ApplyFilter();

            if (cards.Count == 0)
            {
                ShowEmptyState();
                return;
            }
            var target = selectId ?? settings.LastModId;
            var selectedCard = cards.FirstOrDefault(c => ((LocalMod)c.Mod).Id == target) ?? cards.FirstOrDefault();
            if (selectedCard != null && ModList.SelectedItem != selectedCard) ModList.SelectedItem = selectedCard;
        }

        private void ApplyFilter()
        {
            var query = (SearchBox.Text ?? "").Trim().ToLowerInvariant();
            var selected = ModList.SelectedItem as ModCardViewModel;
            var visible = new List<ModCardViewModel>();
            foreach (var card in cards)
            {
                if (query.Length == 0 || (card.SearchText ?? "").Contains(query)) visible.Add(card);
            }
            ModList.ItemsSource = visible;
            if (selected != null && visible.Contains(selected)) ModList.SelectedItem = selected;
            else if (selected == null && visible.Count > 0) ModList.SelectedItem = visible[0];
        }

        private void ShowEmptyState()
        {
            EmptyState.Visibility = System.Windows.Visibility.Visible;
            PageHost.Content = null;
            ModTitle.Text = "Workshop Studio";
            ModSubtitle.Text = "没有找到 Mod。选择一个包含 manifest.xml 的 Mods 目录。";
            VersionChip.Visibility = System.Windows.Visibility.Collapsed;
            PublishButton.IsEnabled = false;
            SyncButton.IsEnabled = false;
        }

        private async void OnModSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (navigating) return;
            if (ModList.SelectedItem is not ModCardViewModel card || card.Mod is not LocalMod mod) return;
            if (workspace.Mod == mod) return;
            await SelectModAsync(mod);
        }

        private async Task SelectModAsync(LocalMod mod)
        {
            if (workspace.IsDirty) await workspace.SaveAsync(true);
            UnwireWorkspace(workspace);
            workspace.Unload();
            workspace = new Workspace(settings, steam);
            WireWorkspace(workspace);
            pages.Clear();
            PageHost.Content = null;
            await workspace.LoadAsync(mod);
            settings.LastModId = mod.Id;
            settings.Save();
            var page = string.IsNullOrWhiteSpace(workspace.Studio?.ActivePage) ? currentPage : workspace.Studio.ActivePage;
            ShowPage(page ?? "overview");
            UpdateHeader();
        }

        // ------------------------------------------------------------- navigation
        private void OnNavChecked(object sender, RoutedEventArgs e)
        {
            if (navigating) return;
            if (sender is RadioButton { Tag: string page }) ShowPage(page);
        }

        internal void ShowPage(string page)
        {
            page ??= "overview";
            currentPage = page;
            if (workspace?.Mod == null)
            {
                ShowEmptyState();
                return;
            }
            EmptyState.Visibility = System.Windows.Visibility.Collapsed;
            if (!pages.TryGetValue(page, out var view))
            {
                view = CreatePage(page);
                if (view == null) return;
                pages[page] = view;
            }
            PageHost.Content = view;
            (view as IPage)?.Refresh();
            workspace.SetActivePage(page);
            navigating = true;
            var tabs = new[] { TabOverview, TabDescription, TabChangeNote, TabFiles, TabTags, TabPublish };
            var matched = false;
            foreach (var tab in tabs)
            {
                if ((tab.Tag as string) != page) continue;
                tab.IsChecked = true;
                matched = true;
            }
            // Settings (and any future non-tab page) must not leave a stale tab highlighted.
            if (!matched)
            {
                foreach (var tab in tabs) tab.IsChecked = false;
            }
            navigating = false;
        }

        private UserControl CreatePage(string page) => page switch
        {
            "overview" => new OverviewView(this, workspace),
            "description" => new DescriptionView(this, workspace),
            "changenote" => new ChangeNoteView(this, workspace),
            "files" => new FilesView(this, workspace),
            "tags" => new TagsView(this, workspace),
            "publish" => new PublishView(this, workspace),
            "settings" => new SettingsView(this),
            _ => null
        };

        // ------------------------------------------------------------- header/status
        private void UpdateHeader()
        {
            if (workspace?.Mod == null) return;
            TitleMod.Text = workspace.ModName;
            ModTitle.Text = workspace.ModName;
            VersionText.Text = workspace.VersionText;
            VersionChip.Visibility = string.IsNullOrWhiteSpace(workspace.VersionText) ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(workspace.AuthorText)) parts.Add("作者 " + workspace.AuthorText);
            parts.Add(workspace.IsBound ? "已绑定工坊条目 " + workspace.ItemId : "尚未绑定工坊条目");
            parts.Add("上次发布 " + workspace.LastUploadText);
            ModSubtitle.Text = string.Join("  ·  ", parts);
            PublishButton.IsEnabled = workspace.CanPublish;
            // Reading the Workshop works through the public Web API, so syncing never needs a
            // Steamworks session (and therefore never needs the game's AppID at startup).
            SyncButton.IsEnabled = workspace.IsBound && !workspace.IsBusy;
            UpdateStatus();
            UpdateBusy();
        }

        private void UpdateStatus()
        {
            if (workspace == null) return;
            SaveStatus.Text = workspace.SaveStatus;
            SaveIcon.Data = (Geometry)FindResource(workspace.SaveTone switch
            {
                "error" => "I.error", "warn" => "I.alert", "ok" => "I.checkCircle", _ => "I.dotCircle"
            });
            SaveIcon.Foreground = (Brush)FindResource(workspace.SaveTone switch
            {
                "error" => "App.Danger", "warn" => "App.Warn", "ok" => "App.Success", _ => "App.TextTertiary"
            });
            var middle = new List<string>();
            if (!string.IsNullOrWhiteSpace(workspace.PackageSummary)) middle.Add(workspace.PackageSummary);
            if (!string.IsNullOrWhiteSpace(workspace.FileSummary)) middle.Add(workspace.FileSummary);
            StatusMiddle.Text = string.Join("  ·  ", middle);
        }

        private void UpdateBusy()
        {
            if (workspace == null) return;
            var busy = workspace.IsBusy;
            BusyChip.Visibility = busy ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            BusyText.Text = workspace.BusyText;
            if (busy && !busyAnimation)
            {
                busyAnimation = true;
                var animation = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.1))
                {
                    RepeatBehavior = RepeatBehavior.Forever
                };
                BusyRotate.BeginAnimation(RotateTransform.AngleProperty, animation);
            }
            else if (!busy && busyAnimation)
            {
                busyAnimation = false;
                BusyRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            }
        }

        private void OnSteamStateChanged()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(OnSteamStateChanged));
                return;
            }
            var ready = steam.DirectReady;
            // Nothing touches Steam until the first read or upload, so say so instead of "未连接".
            var idle = !ready && !steam.Initialized && string.IsNullOrWhiteSpace(steam.LastError);
            SteamText.Text = ready ? "Steam 已连接" : idle ? "Steam 待连接" : steam.StatusText;
            SteamDot.Background = (Brush)FindResource(ready ? "App.Success" : "App.Warn");
            SteamStatusText.Text = ready
                ? "Steam 已连接 · " + steam.UserId
                : idle
                    ? "首次读取或上传时自动连接"
                    : steam.StatusText + (string.IsNullOrWhiteSpace(steam.LastError) ? "" : " · " + steam.LastError);
            SyncButton.IsEnabled = workspace?.IsBound == true && workspace?.IsBusy == false;
        }

        private void OnSteamTick()
        {
            // The publish page polls progress itself; the shell only owns connection state.
        }

        // ------------------------------------------------------------- actions
        private void OnRefreshMods(object sender, RoutedEventArgs e)
        {
            ScanMods(workspace?.Mod?.Id ?? settings.LastModId);
            Toast("已重新扫描 Mods 目录", "ok");
        }

        private async void OnSyncRemote(object sender, RoutedEventArgs e)
        {
            if (workspace == null || !workspace.IsBound) return;
            await workspace.RefreshRemoteAsync(false);
            Toast(workspace.RemoteNewer ? "远端有更新，请先核对描述" : "远端已同步", workspace.RemoteNewer ? "warn" : "ok");
        }

        private async void OnOpenBackupManager(object sender, RoutedEventArgs e) => await ShowBackupManagerAsync();

        private void OnPublish(object sender, RoutedEventArgs e) => ShowPage("publish");

        private void OnSettingsClick(object sender, RoutedEventArgs e) => ShowPage("settings");

        /// <summary>The "+" next to the game picker: jump to the settings page and start a new profile.</summary>
        private void OnAddGameClick(object sender, RoutedEventArgs e)
        {
            ShowPage("settings");
            if (pages.TryGetValue("settings", out var view) && view is SettingsView settingsView)
                settingsView.BeginAddGame();
        }

        private void OnOpenModsFolder(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(settings.ModsRoot) || !Directory.Exists(settings.ModsRoot)) return;
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + settings.ModsRoot + "\"") { UseShellExecute = true });
        }

        private void OnBrowseMods(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog
            {
                Title = "选择游戏的 Mods 目录",
                InitialDirectory = Directory.Exists(settings.ModsRoot) ? settings.ModsRoot : settings.GameDir
            };
            if (dialog.ShowDialog(this) != true) return;
            settings.ModsRoot = dialog.FolderName;
            if (!GameLocator.IsGameDirectory(settings.GameDir))
                settings.GameDir = GameLocator.DetectGameDirectory(settings.ModsRoot);
            settings.Save();
            ScanMods(null);
            Toast("Mods 目录已更新", "ok");
        }

        private void OnOpenActivity(object sender, RoutedEventArgs e)
        {
            var open = ActivityPanel.Visibility != System.Windows.Visibility.Visible;
            ActivityPanel.Visibility = open ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            settings.ActivityPanelOpen = open;
            settings.Save();
        }

        private void OnCloseActivity(object sender, RoutedEventArgs e) => OnOpenActivity(sender, e);

        private void OnCopyLog(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(string.Join(Environment.NewLine,
                    logEntries.Select(entry => entry.Time.ToString("HH:mm:ss") + "  " + entry.Message)));
                Toast("日志已复制", "ok");
            }
            catch (Exception ex)
            {
                Toast("复制失败：" + ex.Message, "error");
            }
        }

        private void OnClearLog(object sender, RoutedEventArgs e)
        {
            logEntries.Clear();
            StudioLog.Clear();
        }

        private void OnOpenLogFile(object sender, RoutedEventArgs e)
        {
            var error = LogLauncher.Open();
            if (error.Length != 0) Toast("无法打开日志：" + error, "error");
        }

        private void OnLogWritten(LogEntry entry)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                logEntries.Add(entry);
                if (logEntries.Count > 500) logEntries.RemoveAt(0);
                if (ActivityPanel.Visibility == System.Windows.Visibility.Visible) LogList.ScrollIntoView(entry);
            }));
        }

        private void OnShellKeyDown(object sender, KeyEventArgs e)
        {
            // An open dialog owns the keyboard: global shortcuts (F5 rescans and rebuilds the
            // selected Mod, Ctrl+1..6 swap pages behind the overlay, Ctrl+S saves a hidden
            // workspace) must not run underneath it.
            if (DialogLayer.Visibility == System.Windows.Visibility.Visible) return;
            var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            // Ctrl+S is the reflex for many authors; Ctrl+Shift+S (save-as elsewhere) is handled
            // the same way. Both save the draft and confirm it visibly instead of doing nothing.
            if (ctrl && e.Key == Key.S && workspace != null)
            {
                e.Handled = true;
                _ = SaveFromShortcutAsync();
            }
            else if (ctrl && e.Key == Key.D1) { ShowPage("overview"); e.Handled = true; }
            else if (ctrl && e.Key == Key.D2) { ShowPage("description"); e.Handled = true; }
            else if (ctrl && e.Key == Key.D3) { ShowPage("changenote"); e.Handled = true; }
            else if (ctrl && e.Key == Key.D4) { ShowPage("files"); e.Handled = true; }
            else if (ctrl && e.Key == Key.D5) { ShowPage("tags"); e.Handled = true; }
            else if (ctrl && e.Key == Key.D6) { ShowPage("publish"); e.Handled = true; }
            else if (e.Key == Key.F5) { OnRefreshMods(sender, e); e.Handled = true; }
        }

        private async Task SaveFromShortcutAsync()
        {
            if (workspace?.Mod == null) return;
            var saved = await workspace.SaveAsync(true);
            Toast(saved ? "已保存" : "保存失败，请看状态栏提示", saved ? "ok" : "error");
        }

        // ------------------------------------------------------------- toasts & dialogs
        internal void Toast(string message, string tone = "info")
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(() => Toast(message, tone)));
                return;
            }
            ToastText.Text = message ?? "";
            ToastIcon.Data = (Geometry)FindResource(tone switch
            {
                "error" => "I.error", "warn" => "I.alert", "ok" => "I.checkCircle", _ => "I.info"
            });
            ToastIcon.Foreground = (Brush)FindResource(tone switch
            {
                "error" => "App.Danger", "warn" => "App.Warn", "ok" => "App.Success", _ => "App.TextSecondary"
            });
            ToastCard.Visibility = System.Windows.Visibility.Visible;
            toastTimer.Stop();
            toastTimer.Start();
        }

        private void ShowDialog(UIElement content, double width)
        {
            DialogContent.Content = content;
            DialogCard.Width = width;
            DialogLayer.Visibility = System.Windows.Visibility.Visible;
            // Move keyboard focus off the button that opened the dialog. Otherwise Space/Enter
            // would activate that still-focused button again and replace the open dialog
            // (orphaning its TaskCompletionSource). Controls that want focus call Focus() after
            // calling ShowDialog, as the Markdown editor does.
            DialogLayer.Focusable = true;
            var focused = Keyboard.FocusedElement as DependencyObject;
            if (focused == null || (!ReferenceEquals(focused, DialogLayer) && !DialogLayer.IsAncestorOf(focused)))
                Keyboard.Focus(DialogLayer);
        }

        private void CloseDialog()
        {
            DialogLayer.Visibility = System.Windows.Visibility.Collapsed;
            DialogContent.Content = null;
        }

        private static TextBlock DialogTitle(string text) => new TextBlock
        {
            Text = text, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
        };

        private static TextBlock DialogBody(string text) => new TextBlock
        {
            Text = text, Margin = new Thickness(0, 10, 0, 0), FontSize = 12.5,
            Foreground = (Brush)Application.Current.TryFindResource("App.TextSecondary"),
            TextWrapping = TextWrapping.Wrap, LineHeight = 21
        };

        internal Task<bool> ConfirmAsync(string title, string message, string primary, bool danger = false,
            bool requireAck = false, string ackText = null)
        {
            var completion = new TaskCompletionSource<bool>();
            var panel = new StackPanel { Margin = new Thickness(24, 22, 24, 20) };
            panel.Children.Add(DialogTitle(title));
            panel.Children.Add(DialogBody(message));

            CheckBox ack = null;
            if (requireAck)
            {
                ack = new CheckBox
                {
                    Content = ackText ?? "我确认继续",
                    Margin = new Thickness(0, 16, 0, 0),
                    IsChecked = false
                };
                panel.Children.Add(ack);
            }

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 22, 0, 0)
            };
            var cancel = new Button
            {
                Content = "取消", Style = (Style)FindResource("Button.Secondary"), MinWidth = 88
            };
            var ok = new Button
            {
                Content = primary, Style = (Style)FindResource(danger ? "Button.Danger" : "Button.Primary"),
                MinWidth = 110, Margin = new Thickness(8, 0, 0, 0), IsEnabled = !requireAck
            };
            if (ack != null)
            {
                ack.Checked += (_, __) => ok.IsEnabled = true;
                ack.Unchecked += (_, __) => ok.IsEnabled = false;
            }
            cancel.Click += (_, __) => { CloseDialog(); completion.TrySetResult(false); };
            ok.Click += (_, __) => { CloseDialog(); completion.TrySetResult(true); };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            panel.Children.Add(buttons);

            ShowDialog(panel, 520);
            return completion.Task;
        }

        internal Task ShowMessageAsync(string title, string message)
        {
            var completion = new TaskCompletionSource<bool>();
            var panel = new StackPanel { Margin = new Thickness(24, 22, 24, 20) };
            panel.Children.Add(DialogTitle(title));
            panel.Children.Add(DialogBody(message));
            var ok = new Button
            {
                Content = "知道了", Style = (Style)FindResource("Button.Primary"),
                HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 96, Margin = new Thickness(0, 22, 0, 0)
            };
            ok.Click += (_, __) => { CloseDialog(); completion.TrySetResult(true); };
            panel.Children.Add(ok);
            ShowDialog(panel, 520);
            return completion.Task;
        }

        internal Task ShowDiffAsync(string title, string leftLabel, string leftText, string rightLabel, string rightText)
        {
            // A full diff dialog for two identical texts only showed a faint grey line buried in a
            // huge empty box, so authors thought the comparison was broken. Show a compact popup
            // with an explicit close button instead.
            var lines = Services.DiffEngine.Compute(leftText, rightText);
            var changed = lines.Any(l => l.Kind == Services.DiffKind.Added || l.Kind == Services.DiffKind.Removed);
            if (!changed)
                return ShowMessageAsync("比对结果", "两侧内容完全一致。\n\n" + title + "：" +
                    leftLabel + " 与 " + rightLabel + " 没有差异。");

            var completion = new TaskCompletionSource<bool>();
            var root = new Grid { Margin = new Thickness(22) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = new StackPanel();
            header.Children.Add(DialogTitle(title));
            header.Children.Add(new TextBlock
            {
                Text = leftLabel + "  →  " + rightLabel,
                Margin = new Thickness(0, 6, 0, 12), FontSize = 12,
                Foreground = (Brush)FindResource("App.TextTertiary")
            });
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            var diff = new DiffView { Height = 460 };
            diff.SetDiff(leftLabel + " → " + rightLabel, leftText, rightText);
            Grid.SetRow(diff, 1);
            root.Children.Add(diff);

            var close = new Button
            {
                Content = "关闭", Style = (Style)FindResource("Button.Secondary"),
                HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 90, Margin = new Thickness(0, 16, 0, 0)
            };
            close.Click += (_, __) => { CloseDialog(); completion.TrySetResult(true); };
            Grid.SetRow(close, 2);
            root.Children.Add(close);

            ShowDialog(root, 900);
            return completion.Task;
        }

        internal Task<string> EditMarkdownAsync(string title, string message, string text, string saveLabel)
        {
            var completion = new TaskCompletionSource<string>();
            var root = new StackPanel { Margin = new Thickness(24, 22, 24, 20) };
            root.Children.Add(DialogTitle(title));
            root.Children.Add(DialogBody(message));
            var editor = new TextBox
            {
                Text = text, AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 350, Margin = new Thickness(0, 12, 0, 0),
                FontFamily = new FontFamily("Consolas"), FontSize = 14,
                Background = (Brush)FindResource("App.Sunken"), Foreground = (Brush)FindResource("App.Text"),
                BorderBrush = (Brush)FindResource("App.Border"), Padding = new Thickness(10)
            };
            root.Children.Add(editor);
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 16, 0, 0)
            };
            var cancel = new Button { Content = "取消", Style = (Style)FindResource("Button.Secondary"), MinWidth = 88 };
            var save = new Button
            {
                Content = saveLabel, Style = (Style)FindResource("Button.Primary"),
                Margin = new Thickness(8, 0, 0, 0), MinWidth = 110
            };
            cancel.Click += (_, __) => { CloseDialog(); completion.TrySetResult(null); };
            save.Click += (_, __) => { CloseDialog(); completion.TrySetResult(editor.Text); };
            buttons.Children.Add(cancel);
            buttons.Children.Add(save);
            root.Children.Add(buttons);
            ShowDialog(root, 780);
            editor.Focus();
            return completion.Task;
        }

        internal Task<string> PickHistoryAsync(List<string> files, string title = "草稿历史", string message = null)
        {
            var completion = new TaskCompletionSource<string>();
            var root = new StackPanel { Margin = new Thickness(24, 22, 24, 20), Width = 560 };
            root.Children.Add(DialogTitle(title));
            root.Children.Add(DialogBody(message ?? "每次保存都会留下一份快照。恢复后仍可再撤销（会生成新的快照）。"));

            var list = new ListBox
            {
                Height = 320, Margin = new Thickness(0, 14, 0, 0),
                Background = (Brush)FindResource("App.Sunken"),
                BorderBrush = (Brush)FindResource("App.Border"),
                BorderThickness = new Thickness(1)
            };
            foreach (var file in files)
            {
                var info = new FileInfo(file);
                list.Items.Add(new ListBoxItem
                {
                    Content = info.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss") + "  ·  " +
                              (info.Length / 1024d).ToString("0.0") + " KB  ·  " + info.Name,
                    Tag = file
                });
            }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            root.Children.Add(list);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 16, 0, 0)
            };
            var cancel = new Button { Content = "取消", Style = (Style)FindResource("Button.Secondary"), MinWidth = 88 };
            var restore = new Button
            {
                Content = "恢复此版本", Style = (Style)FindResource("Button.Primary"), MinWidth = 110,
                Margin = new Thickness(8, 0, 0, 0)
            };
            cancel.Click += (_, __) => { CloseDialog(); completion.TrySetResult(null); };
            restore.Click += (_, __) =>
            {
                var path = (list.SelectedItem as ListBoxItem)?.Tag as string;
                CloseDialog();
                completion.TrySetResult(path);
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(restore);
            root.Children.Add(buttons);

            ShowDialog(root, 620);
            return completion.Task;
        }

        internal Task ShowBindDialogAsync()
        {
            var completion = new TaskCompletionSource<bool>();
            var root = new StackPanel { Margin = new Thickness(24, 22, 24, 20), Width = 520 };
            root.Children.Add(DialogTitle("绑定工坊条目"));
            root.Children.Add(DialogBody("输入已存在的工坊条目 ID。绑定只影响本地记录，不会修改远端条目。"));

            var input = new TextBox
            {
                Style = (Style)FindResource("Input"), Margin = new Thickness(0, 14, 0, 0),
                Tag = "例如 3829188627", Text = workspace?.ItemIdText ?? ""
            };
            root.Children.Add(input);

            var verify = new CheckBox
            {
                Content = "核验条目（读取标题、作者与游戏 AppID）", IsChecked = true,
                Margin = new Thickness(0, 12, 0, 0)
            };
            root.Children.Add(verify);

            var status = new TextBlock
            {
                Margin = new Thickness(0, 10, 0, 0), FontSize = 12, TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("App.TextTertiary")
            };
            root.Children.Add(status);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 18, 0, 0)
            };
            var cancel = new Button { Content = "取消", Style = (Style)FindResource("Button.Secondary"), MinWidth = 88 };
            var ok = new Button
            {
                Content = "绑定", Style = (Style)FindResource("Button.Primary"), MinWidth = 100,
                Margin = new Thickness(8, 0, 0, 0)
            };
            cancel.Click += (_, __) => { CloseDialog(); completion.TrySetResult(false); };
            ok.Click += async (_, __) =>
            {
                if (!ulong.TryParse((input.Text ?? "").Trim(), out var id) || id == 0)
                {
                    status.Text = "请输入数字工坊 ID。";
                    status.Foreground = (Brush)FindResource("App.Danger");
                    return;
                }
                ok.IsEnabled = false;
                try
                {
                    if (verify.IsChecked == true)
                    {
                        status.Text = "正在核验条目 " + id + "…";
                        var (success, message, info) = await workspace.VerifyItemAsync(id);
                        if (!success)
                        {
                            status.Text = "无法核验：" + message;
                            status.Foreground = (Brush)FindResource("App.Danger");
                            return;
                        }
                        if (!await ConfirmAsync("绑定到 " + id + "？",
                                "标题：" + info.Title + "\n作者 SteamID：" + info.Creator +
                                "\n\n公开接口无法证明作者是你本人，请自行确认。",
                                "绑定"))
                            return;
                    }
                    await workspace.BindAsync(id, verify.IsChecked == true);
                    CloseDialog();
                    completion.TrySetResult(true);
                    Toast("已绑定条目 " + id, "ok");
                }
                catch (Exception e)
                {
                    status.Text = e.Message;
                    status.Foreground = (Brush)FindResource("App.Danger");
                }
                finally
                {
                    ok.IsEnabled = true;
                }
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            root.Children.Add(buttons);

            ShowDialog(root, 560);
            return completion.Task;
        }

        // ------------------------------------------------------------- settings
        internal async Task ApplySettingsAsync(StudioSettings updated, bool restartSteam)
        {
            updated.Save();
            settings = updated;
            ThemeService.Apply(settings.Theme);
            if (restartSteam)
            {
                steam.Dispose();
                steam = new SteamService(settings);
                steam.StateChanged += OnSteamStateChanged;
                steam.Tick += OnSteamTick;
                // No eager init here: the next remote read or upload connects with the new AppID.
                OnSteamStateChanged();
            }
            var currentMod = workspace?.Mod;
            UnwireWorkspace(workspace);
            workspace?.Unload();
            workspace = new Workspace(settings, steam);
            WireWorkspace(workspace);
            pages.Clear();
            PageHost.Content = null;
            navigating = true;
            ScanMods(currentMod?.Id);
            navigating = false;
            if (currentMod != null)
            {
                await workspace.LoadAsync(currentMod);
                UpdateHeader();
                ShowPage("overview");
            }
            Toast("设置已应用", "ok");
        }

        internal async Task WaitReadyAsync()
        {
            for (var i = 0; i < 150; i++)
            {
                if (workspace?.Mod != null && !workspace.IsBusy) return;
                await Task.Delay(100);
            }
        }

        // ------------------------------------------------------------- theme/window
        private void OnThemeChanged()
        {
            UpdateThemeIcon();
            foreach (var page in pages.Values)
            {
                if (page is DescriptionView description) description.RefreshTheme();
                if (page is ChangeNoteView note) note.RefreshTheme();
            }
        }

        private void OnThemeClick(object sender, RoutedEventArgs e)
        {
            settings.Theme = ThemeService.Current == "dark" ? "light" : "dark";
            settings.Save();
            ThemeService.Apply(settings.Theme);
        }

        private void UpdateThemeIcon()
        {
            if (ThemeIcon == null) return;
            ThemeIcon.Data = (Geometry)FindResource(ThemeService.Current == "dark" ? "I.sun" : "I.moon");
        }

        private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void OnMaximize(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void OnClose(object sender, RoutedEventArgs e) => Close();

        private void OnWindowStateChanged(object sender, EventArgs e) => UpdateMaxIcon();

        private void UpdateMaxIcon()
        {
            if (MaxIcon == null) return;
            MaxIcon.Data = (Geometry)FindResource(WindowState == WindowState.Maximized ? "I.restore" : "I.maximize");
        }

        /// <summary>
        /// Closing is asynchronous (it saves the draft first), so the window is cancelled and closed
        /// again from the continuation. Two things must hold: a second X click while the save is
        /// running is ignored instead of closing underneath the continuation, and the final Close()
        /// is skipped when the window is already gone — calling it on a closed window throws
        /// "在窗口关闭期间，无法将可见性设置为可见" and aborts the rest of shutdown.
        /// </summary>
        private async void OnClosingShell(object sender, CancelEventArgs e)
        {
            if (ScreenshotMode) { steam?.Dispose(); return; }
            if (closed) return;
            e.Cancel = true;
            if (closing) return;
            closing = true;
            try
            {
                if (workspace?.IsDirty == true) await workspace.SaveAsync(true);
                settings.WindowMaximized = WindowState == WindowState.Maximized;
                if (WindowState == WindowState.Normal)
                {
                    settings.WindowWidth = Width;
                    settings.WindowHeight = Height;
                }
                settings.Theme = ThemeService.Current;
                settings.Save();
                steam.Dispose();
            }
            catch (Exception ex)
            {
                StudioLog.Warn("关闭时保存失败：" + ex.Message);
            }
            closed = true;
            try { Close(); }
            catch (InvalidOperationException) { /* window already torn down */ }
        }

        // ------------------------------------------------------------- screenshot helpers
        internal void SetSampleMods()
        {
            if (cards.Count == 0)
            {
                cards.Add(new ModCardViewModel { Name = "QuickSL", Meta = "v1.4.2  ·  3829188627", Badge = "已绑定", IsBound = true, HasChanges = true });
                cards.Add(new ModCardViewModel { Name = "Shift 工具箱", Meta = "v0.9.8  ·  3848864649", Badge = "已绑定", IsBound = true });
            }
        }

        internal void Navigate(string page) => ShowPage(page);

        /// <summary>Screenshot helper: scrolls the current page down, so long forms can be captured.</summary>
        internal void ScrollPage(double offset)
        {
            if (!(pages.TryGetValue(currentPage, out var page) && page != null)) return;
            foreach (var viewer in Descendants(page).OfType<ScrollViewer>())
            {
                if (viewer.ScrollableHeight <= 0) continue;
                viewer.ScrollToVerticalOffset(Math.Min(offset, viewer.ScrollableHeight));
                return;
            }
        }

        private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            if (root == null) yield break;
            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var index = 0; index < count; index++)
            {
                var child = VisualTreeHelper.GetChild(root, index);
                yield return child;
                foreach (var descendant in Descendants(child)) yield return descendant;
            }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }

    internal interface IPage
    {
        void Refresh();
    }
}
