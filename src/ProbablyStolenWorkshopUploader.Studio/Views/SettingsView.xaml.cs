using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ProbablyStolenWorkshopUploader.Core;
using ProbablyStolenWorkshopUploader.Studio.Services;

namespace ProbablyStolenWorkshopUploader.Studio.Views
{
    public partial class SettingsView : UserControl, IPage
    {
        private readonly ShellWindow shell;
        private bool loading;

        public SettingsView(ShellWindow shell)
        {
            InitializeComponent();
            this.shell = shell;
            LoadFromSettings(shell.Settings);
            AboutText.Text =
                "Workshop Studio 1.1.1  ·  多游戏创意工坊上传器（Probably Stolen / Slay the Spire 2 / 其它）\n" +
                "数据目录：" + StudioSettings.DataRoot + "\n" +
                "日志：" + StudioLog.FilePath + "\n" +
                "通过 Valve 的 Steamworks / SteamCMD 上传，不修改游戏文件，也不注入游戏进程。源码 AGPL-3.0。";
        }

        public void Refresh() => LoadFromSettings(shell.Settings);

        private void LoadFromSettings(StudioSettings settings)
        {
            loading = true;
            try
            {
                ModsBox.Text = settings.ModsRoot ?? "";
                GameBox.Text = settings.GameDir ?? "";
                StagingBox.Text = settings.EffectiveStagingRoot ?? "";
                DirectSwitch.IsChecked = settings.UseDirectSteam;
                CmdBox.Text = settings.SteamCmdPath ?? "";
                AccountBox.Text = settings.SteamAccount ?? "";
                ProxyBox.Text = settings.Proxy ?? "";
                ThemeDark.IsChecked = settings.Theme != "light";
                ThemeLight.IsChecked = settings.Theme == "light";
                FontSlider.Value = Math.Max(FontSlider.Minimum, Math.Min(FontSlider.Maximum, settings.EditorFontSize));
                FontValue.Text = FontSlider.Value.ToString("0.#");
                LineNumbersSwitch.IsChecked = settings.ShowLineNumbers;
                SelectByTag(AutoSaveBox, settings.AutoSaveDelayMs.ToString());
                SelectByTag(HistoryBox, settings.HistoryLimit.ToString());
                AutoFetchSwitch.IsChecked = settings.AutoFetchRemote;
                SteamStatus.Text = shell.Steam.StatusText;
                LoadGameList();
            }
            finally
            {
                loading = false;
            }
        }

        // ------------------------------------------------------------ game profiles
        private GameProfile editingGame;

        private void LoadGameList()
        {
            var settings = shell.Settings;
            var previous = editingGame?.Id;
            GamePicker.ItemsSource = null;
            GamePicker.ItemsSource = settings.Games;
            var target = settings.Games.FirstOrDefault(g => g.Id == previous)
                         ?? settings.Games.FirstOrDefault(g => g.Id == settings.ActiveGameId)
                         ?? settings.Games.FirstOrDefault();
            GamePicker.SelectedItem = target;
            ShowGame(target);
        }

        private void ShowGame(GameProfile game)
        {
            editingGame = game;
            loading = true;
            try
            {
                GameNameBox.Text = game?.Name ?? "";
                GameAppIdBox.Text = game == null || game.AppId == 0 ? "" : game.AppId.ToString();
                GameModsBox.Text = game?.ModsRoot ?? "";
                GameRootBox.Text = game?.GameDir ?? "";
                SelectByTag(GameFormatBox, game?.Format ?? "auto");
                var isActive = game != null && string.Equals(game.Id, shell.Settings.ActiveGameId, StringComparison.OrdinalIgnoreCase);
                GameHint.Text = game == null ? "还没有档案" : (isActive ? "当前正在使用" : "未使用");
            }
            finally { loading = false; }
        }

        private void OnGamePicked(object sender, SelectionChangedEventArgs e)
        {
            if (loading) return;
            ShowGame(GamePicker.SelectedItem as GameProfile);
        }

        private void OnBrowseGameMods(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog
            {
                Title = "选择这个游戏的 Mods 目录",
                InitialDirectory = Directory.Exists(GameModsBox.Text) ? GameModsBox.Text : shell.Settings.ModsRoot
            };
            if (dialog.ShowDialog() != true) return;
            GameModsBox.Text = dialog.FolderName;
            if (string.IsNullOrWhiteSpace(GameRootBox.Text))
                GameRootBox.Text = GameLocator.DetectGameDirectory(dialog.FolderName);
        }

        private void OnBrowseGameRoot(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog
            {
                Title = "选择游戏安装目录",
                InitialDirectory = Directory.Exists(GameRootBox.Text) ? GameRootBox.Text : shell.Settings.GameDir
            };
            if (dialog.ShowDialog() != true) return;
            GameRootBox.Text = dialog.FolderName;
            if (string.IsNullOrWhiteSpace(GameModsBox.Text))
                GameModsBox.Text = GameLocator.DetectModsDirectory(dialog.FolderName);
        }

        private void OnGuessGame(object sender, RoutedEventArgs e)
        {
            var guess = new GameProfile
            {
                ModsRoot = GameModsBox.Text.Trim(),
                GameDir = GameRootBox.Text.Trim()
            };
            guess.Guess();
            if (string.IsNullOrWhiteSpace(GameNameBox.Text)) GameNameBox.Text = guess.Name;
            if (string.IsNullOrWhiteSpace(GameAppIdBox.Text) && guess.AppId != 0) GameAppIdBox.Text = guess.AppId.ToString();
            if (string.IsNullOrWhiteSpace(GameModsBox.Text)) GameModsBox.Text = guess.ModsRoot;
            if (string.IsNullOrWhiteSpace(GameRootBox.Text)) GameRootBox.Text = guess.GameDir;
            SelectByTag(GameFormatBox, guess.Format);
            GameHint.Text = guess.AppId == 0 ? "没能识别 AppID，请手动填写" : "识别到 AppID " + guess.AppId;
        }

        private void OnAddGame(object sender, RoutedEventArgs e)
        {
            var game = new GameProfile
            {
                Name = "新游戏",
                ModsRoot = shell.Settings.ModsRoot,
                GameDir = shell.Settings.GameDir
            };
            game.Guess();
            game.Id = GameProfile.Slug(game.Name) + "-" + Guid.NewGuid().ToString("N").Substring(0, 4);
            shell.Settings.Games.Add(game);
            shell.Settings.Save();
            LoadGameList();
            GamePicker.SelectedItem = game;
            ShowGame(game);
            GameHint.Text = "填写目录与 AppID 后点「保存这条档案」";
            GameNameBox.Focus();
            GameNameBox.SelectAll();
        }

        /// <summary>Called from the "+" next to the sidebar game picker.</summary>
        internal void BeginAddGame() => OnAddGame(this, null);

        private void OnRemoveGame(object sender, RoutedEventArgs e)
        {
            if (editingGame == null) return;
            if (shell.Settings.Games.Count <= 1)
            {
                shell.Toast("至少要保留一个游戏档案", "warn");
                return;
            }
            var removed = editingGame;
            shell.Settings.Games.Remove(removed);
            if (string.Equals(shell.Settings.ActiveGameId, removed.Id, StringComparison.OrdinalIgnoreCase))
                shell.Settings.SetActiveGame(shell.Settings.Games[0].Id);
            shell.Settings.Save();
            editingGame = null;
            LoadGameList();
            shell.OnGamesEdited();
        }

        private bool ApplyGameFields(GameProfile game)
        {
            if (!uint.TryParse(GameAppIdBox.Text.Trim(), out var appId) || appId == 0)
            {
                shell.Toast("AppID 必须是数字", "error");
                return false;
            }
            var modsRoot = GameModsBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(modsRoot) && !Directory.Exists(modsRoot))
            {
                shell.Toast("Mods 目录不存在：" + modsRoot, "error");
                return false;
            }
            game.Name = string.IsNullOrWhiteSpace(GameNameBox.Text) ? game.Name : GameNameBox.Text.Trim();
            game.AppId = appId;
            game.ModsRoot = modsRoot;
            game.GameDir = GameRootBox.Text.Trim();
            game.Format = (GameFormatBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "auto";
            return true;
        }

        private void OnSaveGame(object sender, RoutedEventArgs e)
        {
            if (editingGame == null) return;
            if (!ApplyGameFields(editingGame)) return;
            shell.Settings.Save();
            LoadGameList();
            shell.OnGamesEdited();
            GameHint.Text = "已保存";
            shell.Toast("已保存《" + editingGame.Name + "》的档案", "success");
        }

        private void OnUseGame(object sender, RoutedEventArgs e)
        {
            if (editingGame == null) return;
            if (!ApplyGameFields(editingGame)) return;
            shell.Settings.SetActiveGame(editingGame.Id);
            shell.Settings.Save();
            LoadGameList();
            shell.OnGamesEdited();
            shell.Toast("已切换到《" + editingGame.Name + "》，AppID " + editingGame.AppId, "info");
        }

        private static void SelectByTag(ComboBox box, string tag)        {
            foreach (var item in box.Items.OfType<ComboBoxItem>())
            {
                if (string.Equals(item.Tag as string, tag, StringComparison.Ordinal))
                {
                    box.SelectedItem = item;
                    return;
                }
            }
            if (box.Items.Count > 0) box.SelectedIndex = 0;
        }

        private static int TagValue(ComboBox box, int fallback)
        {
            return box.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag as string, out var value)
                ? value : fallback;
        }

        private void OnThemeChanged(object sender, RoutedEventArgs e)
        {
            if (loading) return;
            var theme = ThemeLight.IsChecked == true ? "light" : "dark";
            ThemeService.Apply(theme);
            shell.Settings.Theme = theme;
            shell.Settings.Save();
        }

        private void OnFontChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (FontValue != null) FontValue.Text = e.NewValue.ToString("0.#");
        }

        private void OnBrowseMods(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "选择 Mods 目录", InitialDirectory = ModsBox.Text };
            if (dialog.ShowDialog() != true) return;
            ModsBox.Text = dialog.FolderName;
            var game = GameLocator.DetectGameDirectory(dialog.FolderName);
            if (!string.IsNullOrWhiteSpace(game)) GameBox.Text = game;
        }

        private void OnBrowseGame(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "选择游戏安装目录", InitialDirectory = GameBox.Text };
            if (dialog.ShowDialog() == true) GameBox.Text = dialog.FolderName;
        }

        private void OnBrowseStaging(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "选择暂存目录", InitialDirectory = StagingBox.Text };
            if (dialog.ShowDialog() == true) StagingBox.Text = dialog.FolderName;
        }

        private void OnBrowseSteamCmd(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择 steamcmd.exe",
                Filter = "steamcmd.exe|steamcmd.exe|可执行文件|*.exe",
                FileName = CmdBox.Text
            };
            if (dialog.ShowDialog() == true) CmdBox.Text = dialog.FileName;
        }

        private void OnAutoDetect(object sender, RoutedEventArgs e)
        {
            var game = GameLocator.DetectGameDirectory(ModsBox.Text);
            if (string.IsNullOrWhiteSpace(game))
            {
                shell.Toast("没有找到游戏目录，请手动选择", "warn");
                return;
            }
            GameBox.Text = game;
            var mods = GameLocator.DetectModsDirectory(game);
            if (!string.IsNullOrWhiteSpace(mods)) ModsBox.Text = mods;
            shell.Toast("已找到：" + game, "ok");
        }

        private void OnTestSteam(object sender, RoutedEventArgs e)
        {
            var ready = shell.Steam.TryInitialize();
            SteamStatus.Text = ready
                ? "已连接 · SteamID " + shell.Steam.UserId
                : "未连接：" + shell.Steam.LastError;
            SteamStatus.Foreground = (System.Windows.Media.Brush)FindResource(ready ? "App.Success" : "App.Danger");
        }

        private async void OnSave(object sender, RoutedEventArgs e)
        {
            var old = shell.Settings;
            var updated = old.Copy();
            updated.ModsRoot = ModsBox.Text.Trim();
            updated.GameDir = GameBox.Text.Trim();
            updated.StagingRoot = StagingBox.Text.Trim();
            updated.UseDirectSteam = DirectSwitch.IsChecked == true;
            updated.SteamCmdPath = CmdBox.Text.Trim();
            updated.SteamAccount = AccountBox.Text.Trim();
            updated.Proxy = ProxyBox.Text.Trim();
            updated.Theme = ThemeLight.IsChecked == true ? "light" : "dark";
            updated.EditorFontSize = FontSlider.Value;
            updated.ShowLineNumbers = LineNumbersSwitch.IsChecked == true;
            updated.AutoSaveDelayMs = TagValue(AutoSaveBox, 700);
            updated.HistoryLimit = TagValue(HistoryBox, 40);
            updated.AutoFetchRemote = AutoFetchSwitch.IsChecked == true;

            if (!string.IsNullOrWhiteSpace(updated.ModsRoot) && !Directory.Exists(updated.ModsRoot))
            {
                shell.Toast("Mods 目录不存在：" + updated.ModsRoot, "error");
                return;
            }

            var restartSteam = old.UseDirectSteam != updated.UseDirectSteam ||
                               !string.Equals(old.GameDir, updated.GameDir, StringComparison.OrdinalIgnoreCase) ||
                               !string.Equals(old.Proxy, updated.Proxy, StringComparison.Ordinal) ||
                               !string.Equals(old.SteamCmdPath, updated.SteamCmdPath, StringComparison.OrdinalIgnoreCase);
            await shell.ApplySettingsAsync(updated, restartSteam);
        }

        private void OnReload(object sender, RoutedEventArgs e) => LoadFromSettings(shell.Settings);

        private void OnOpenData(object sender, RoutedEventArgs e)
        {
            Directory.CreateDirectory(StudioSettings.DataRoot);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + StudioSettings.DataRoot + "\"")
                { UseShellExecute = true });
        }

        private async void OnOpenBackupManager(object sender, RoutedEventArgs e) =>
            await shell.ShowBackupManagerAsync();

        private void OnOpenLog(object sender, RoutedEventArgs e)
        {
            var error = LogLauncher.Open();
            if (error.Length != 0) shell.Toast("无法打开日志：" + error, "error");
        }

        /// <summary>
        /// Writes everything needed to explain a failure on someone else's machine: paths, record
        /// format, scan result and the tail of the log. No network, no admin rights.
        /// </summary>
        private void OnDiagnose(object sender, RoutedEventArgs e)
        {
            try
            {
                var settings = shell.Settings;
                var game = settings.ActiveGame;
                var builder = new System.Text.StringBuilder();
                builder.AppendLine("Workshop Studio 诊断报告 · " + DateTime.Now.ToString("O"));
                builder.AppendLine("系统：" + Environment.OSVersion + " · 64 位进程=" + Environment.Is64BitProcess);
                builder.AppendLine("进程完整性级别：" + EnvironmentProbe.IntegrityLevel() +
                                   "（Low 时普通权限写不进 Medium 目录，扫描会失败；用管理员跑能过就是这个原因）");
                builder.AppendLine("数据目录：" + StudioSettings.DataRoot + " · " + EnvironmentProbe.WriteProbe(StudioSettings.DataRoot));
                builder.AppendLine("程序目录：" + AppContext.BaseDirectory);
                builder.AppendLine("当前游戏：" + game.Name + " · AppID " + game.AppId + " · 格式 " + game.Format);
                builder.AppendLine("Mods 目录：" + settings.ModsRoot + " · 存在=" + Directory.Exists(settings.ModsRoot));
                builder.AppendLine("游戏目录：" + settings.GameDir + " · 存在=" + Directory.Exists(settings.GameDir));
                builder.AppendLine("暂存目录：" + settings.EffectiveStagingRoot);
                builder.AppendLine("暂存目录可写：" + ProbeWritable(settings.EffectiveStagingRoot));
                builder.AppendLine("实际使用的暂存目录：" + StagingRoot.Resolve(settings) +
                                   (string.IsNullOrEmpty(StagingRoot.FallbackReason)
                                       ? "" : "（" + StagingRoot.FallbackReason + "）"));
                builder.AppendLine("Mods 目录可写：" + ProbeWritable(settings.ModsRoot) +
                                   "（只读也能扫描，记录会改存到数据目录）");
                builder.AppendLine("管理员权限：" + (IsElevated() ? "是" : "否") + "（本工具不需要）");
                builder.AppendLine("Steam：" + shell.Steam.StatusText + " · 直连=" + settings.UseDirectSteam +
                                   " · 错误=" + (shell.Steam.LastError ?? ""));
                builder.AppendLine("记录重定向：" + (string.IsNullOrWhiteSpace(RecordRedirect.CurrentFallback)
                    ? "未启用（直接写在 Mod 目录里）" : RecordRedirect.CurrentFallback));
                builder.AppendLine();
                builder.AppendLine("---- Mods 扫描 ----");
                try
                {
                    var errors = new System.Collections.Generic.List<string>();
                    var mods = ProjectStore.Scan(settings.ModsRoot, errors);
                    foreach (var mod in mods)
                        builder.AppendLine("  " + mod.Id + " | " + mod.Name + " | v" + mod.Version + " | " +
                                           (Sts2ProjectStore.HasRecord(mod) ? "sts2 记录" :
                                               File.Exists(Path.Combine(mod.Directory, "manifest.xml")) ? "ps 记录" : "无记录"));
                    foreach (var error in errors) builder.AppendLine("  跳过：" + error);
                }
                catch (Exception scan)
                {
                    builder.AppendLine("  扫描异常：" + scan);
                }
                builder.AppendLine();
                builder.AppendLine("---- 日志末尾 ----");
                try
                {
                    var lines = File.ReadAllLines(StudioLog.FilePath);
                    foreach (var line in lines.Skip(Math.Max(0, lines.Length - 60))) builder.AppendLine(line);
                }
                catch (Exception logError) { builder.AppendLine("  读取日志失败：" + logError.Message); }

                var path = Path.Combine(StudioSettings.DataRoot, "diagnostics.txt");
                File.WriteAllText(path, builder.ToString(), new System.Text.UTF8Encoding(true));
                Process.Start(new ProcessStartInfo("notepad.exe", "\"" + path + "\"") { UseShellExecute = true });
                shell.Toast("诊断报告已生成", "success");
            }
            catch (Exception error)
            {
                shell.Toast("生成诊断报告失败：" + error.Message, "error");
            }
        }

        /// <summary>Writes and deletes a probe file, so the report answers "is this folder usable?".</summary>
        private static string ProbeWritable(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) return "未设置";
            try
            {
                Directory.CreateDirectory(directory);
                var probe = Path.Combine(directory, ".pswu-write-test");
                File.WriteAllText(probe, "test");
                File.Delete(probe);
                return "是";
            }
            catch (Exception e)
            {
                return "否 · " + e.GetType().Name + " " + e.Message;
            }
        }

        private static bool IsElevated()
        {
            try
            {
                using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
                var principal = new System.Security.Principal.WindowsPrincipal(identity);
                return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        private async void OnClearStaging(object sender, RoutedEventArgs e)
        {
            var root = StagingBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                shell.Toast("暂存目录不存在", "warn");
                return;
            }
            if (!await shell.ConfirmAsync("清理暂存目录？",
                    "将删除这个目录下的所有暂存副本：\n" + root +
                    "\n\n只会删除本工具生成的 GUID 子目录，不会碰 Mod 源文件。", "清理", danger: true)) return;
            var removed = 0;
            foreach (var directory in Directory.GetDirectories(root))
            {
                var name = Path.GetFileName(directory);
                if (name.Length != 32 || !name.All(Uri.IsHexDigit)) continue;
                try { Directory.Delete(directory, true); removed++; }
                catch (Exception ex) { StudioLog.Warn("删除暂存失败：" + ex.Message); }
            }
            shell.Toast("已清理 " + removed + " 个暂存目录", "ok");
        }
    }
}
