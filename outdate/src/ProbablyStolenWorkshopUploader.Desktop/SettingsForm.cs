using System;
using System.Drawing;
using System.Windows.Forms;

namespace ProbablyStolenWorkshopUploader.Desktop
{
    internal sealed class SettingsForm : Form
    {
        private readonly TextBox modsRootBox = new TextBox();
        private readonly TextBox gameDirBox = new TextBox();
        private readonly TextBox steamCmdBox = new TextBox();
        private readonly TextBox accountBox = new TextBox();
        private readonly TextBox proxyBox = new TextBox();
        private readonly TextBox stagingBox = new TextBox();
        private readonly CheckBox useDirectBox = new CheckBox
        {
            Text = "直接 Steam 模式（实验）：用游戏的 AppID 初始化 Steamworks，不再走 SteamCMD 登录",
            Dock = DockStyle.Fill,
            AutoSize = false,
            Margin = new Padding(3, 7, 3, 3)
        };

        internal AppSettings Settings { get; private set; }

        internal SettingsForm(AppSettings settings)
        {
            Settings = settings.Copy();
            Text = "设置";
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(760, 440);

            var table = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 8,
                Padding = new Padding(12)
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));

            AddRow(table, 0, "Mods 目录", modsRootBox, "浏览…", BrowseMods);
            AddRow(table, 1, "游戏目录", gameDirBox, "浏览…", BrowseGameDir);
            AddRow(table, 2, "steamcmd.exe", steamCmdBox, "浏览…", BrowseSteamCmd);
            AddRow(table, 3, "Steam 账号名", accountBox, null, null);
            AddRow(table, 4, "代理（可选）", proxyBox, null, null);
            AddRow(table, 5, "暂存目录", stagingBox, "浏览…", BrowseStaging);
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            table.Controls.Add(useDirectBox, 0, 6);
            table.SetColumnSpan(useDirectBox, 3);
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var hint = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                ForeColor = Color.DimGray,
                Text = "只填写 Steam 账号名；密码与 Steam Guard 在 SteamCMD 控制台里输入，本程序不保存。\n" +
                       "代理会以 HTTP_PROXY / HTTPS_PROXY 传给 SteamCMD，并用于“核验并绑定/同步远端”的 Web 请求；\n" +
                       "例如 http://127.0.0.1:7890。留空则使用系统设置。\n" +
                       "直接 Steam 模式不经过 SteamCMD：它用游戏的 AppID 和 steam_api64.dll 初始化 Steamworks，" +
                       "属于非官方用法；不勾选则仍用 SteamCMD。\n" +
                       "游戏目录用于定位 Probably Stolen_Data\\Plugins\\x86_64\\steam_api64.dll；" +
                       "如果 Mods 目录不是游戏目录下的 Mods，请在这里手动指定。",
                Margin = new Padding(3, 8, 3, 3)
            };
            table.Controls.Add(hint, 0, 7);
            table.SetColumnSpan(hint, 3);

            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                Height = 46,
                Padding = new Padding(0, 8, 12, 0)
            };
            var ok = new Button { Text = "确定", DialogResult = DialogResult.OK, Width = 90, Height = 30 };
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Width = 90, Height = 30 };
            ok.Click += (_, __) => Accept();
            buttons.Controls.Add(ok);
            buttons.Controls.Add(cancel);

            Controls.Add(table);
            Controls.Add(buttons);
            AcceptButton = ok;
            CancelButton = cancel;

            modsRootBox.Text = Settings.ModsRoot;
            gameDirBox.Text = Settings.GameDir;
            steamCmdBox.Text = Settings.SteamCmdPath;
            accountBox.Text = Settings.SteamAccount;
            proxyBox.Text = Settings.Proxy;
            stagingBox.Text = Settings.StagingRoot;
            useDirectBox.Checked = Settings.UseDirectSteam;
        }

        private static void AddRow(TableLayoutPanel table, int row, string label, TextBox box, string buttonText, Action browse)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 9, 3, 3) }, 0, row);
            box.Dock = DockStyle.Fill;
            box.Margin = new Padding(3, 6, 3, 6);
            table.Controls.Add(box, 1, row);
            if (buttonText != null)
            {
                var button = new Button { Text = buttonText, Dock = DockStyle.Fill, Margin = new Padding(3, 5, 3, 5) };
                button.Click += (_, __) => browse();
                table.Controls.Add(button, 2, row);
            }
        }

        private void BrowseMods() => BrowseFolder(modsRootBox, "选择游戏 Mods 目录");
        private void BrowseGameDir() => BrowseFolder(gameDirBox, "选择游戏安装目录（包含 Probably Stolen_Data）");
        private void BrowseStaging() => BrowseFolder(stagingBox, "选择暂存目录");
        private void BrowseSteamCmd()
        {
            using var dialog = new OpenFileDialog
            {
                Title = "选择 steamcmd.exe",
                Filter = "steamcmd.exe|steamcmd.exe|可执行文件|*.exe",
                CheckFileExists = true
            };
            if (dialog.ShowDialog(this) == DialogResult.OK) steamCmdBox.Text = dialog.FileName;
        }

        private void BrowseFolder(TextBox box, string title)
        {
            using var dialog = new FolderBrowserDialog { Description = title, SelectedPath = box.Text };
            if (dialog.ShowDialog(this) == DialogResult.OK) box.Text = dialog.SelectedPath;
        }

        private void Accept()
        {
            Settings.ModsRoot = modsRootBox.Text.Trim();
            Settings.GameDir = gameDirBox.Text.Trim();
            Settings.SteamCmdPath = steamCmdBox.Text.Trim();
            Settings.SteamAccount = accountBox.Text.Trim();
            Settings.Proxy = proxyBox.Text.Trim();
            Settings.StagingRoot = stagingBox.Text.Trim();
            Settings.UseDirectSteam = useDirectBox.Checked;
            Settings.Save();
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
