using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using ProbablyStolenWorkshopUploader.Core;
using CoreText = ProbablyStolenWorkshopUploader.Core.Text;

namespace ProbablyStolenWorkshopUploader.Desktop
{
    internal sealed class MainForm : Form
    {
        private readonly ProjectStore store = new ProjectStore();
        private AppSettings settings = AppSettings.Load();
        private List<LocalMod> mods = new List<LocalMod>();
        private LocalMod current;
        private UploadMetadata metadata;
        private BindingState binding;
        private UploadPlan plan;
        private bool loading;
        private bool dirty;
        private bool filteringId;
        private bool updatingSelection;
        private UploadMetadata unrecordedDescriptionBaseline;
        private readonly Dictionary<UploadFields, CheckBox> fieldBoxes = new();
        private readonly Dictionary<string, bool> descriptionOverrides = new(StringComparer.Ordinal);
        private readonly HashSet<string> excludedFiles = new(StringComparer.OrdinalIgnoreCase);
        private static readonly (UploadFields Field, string Label)[] UploadChoices =
        {
            (UploadFields.Content, "Mod 文件"), (UploadFields.Title, "标题"),
            (UploadFields.Description, "描述"), (UploadFields.Tags, "标签"),
            (UploadFields.Visibility, "可见性"), (UploadFields.Cover, "封面"),
            (UploadFields.ChangeNote, "更新说明")
        };

        private Label pathLabel;
        private ListBox modList;
        private ComboBox languageBox;
        private ComboBox visibilityBox;
        private TextBox titleBox;
        private TextBox tagsBox;
        private TextBox previewBox;
        private TextBox changeNoteBox;
        private TextBox descriptionBox;
        private TextBox itemIdBox;
        private ListView filesView;
        private TextBox logBox;
        private ToolStripStatusLabel statusLabel;
        private Button previewButton;
        private Button uploadButton;
        private Button openButton;
        private Button syncButton;
        private DirectSteamBackend directBackend;
        private UploadSession directSession;
        private readonly System.Windows.Forms.Timer directTimer =
            new System.Windows.Forms.Timer { Interval = 100 };
        private bool directUploadInProgress;
        private UploadPlan directSubmission;
        private bool legalShown;
        private bool writeWarningShown;

        internal MainForm()
        {
            CoreText.Chinese = true;
            AppLog.Startup();
            BuildUi();
            ApplySettings();
            directTimer.Tick += (_, __) =>
            {
                DirectSteam.Pump();
                directBackend?.Tick();
                if (directSession != null && directSession.Busy) statusLabel.Text = directSession.Status;
            };
            if (settings.UseDirectSteam) TryInitDirect();
            ScanMods();
        }

        private void BuildUi()
        {
            Text = "Probably Stolen 创意工坊上传器（本地版）";
            Font = new Font("Microsoft YaHei UI", 9F);
            ClientSize = new Size(1120, 900);
            MinimumSize = new Size(920, 700);
            StartPosition = FormStartPosition.CenterScreen;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var menu = new MenuStrip();
            var file = new ToolStripMenuItem("文件(&F)");
            file.DropDownItems.Add("设置(&S)…", null, (_, __) => OpenSettings());
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add("退出(&X)", null, (_, __) => Close());
            menu.Items.Add(file);
            var help = new ToolStripMenuItem("帮助(&H)");
            help.DropDownItems.Add("关于", null, (_, __) => MessageBox.Show(this,
                "Probably Stolen 创意工坊上传器（本地版）\n\n" +
                "通过 Valve 的 SteamCMD 上传，不修改游戏，也不注入任何进程。\n" +
                "源码：AGPL-3.0", "关于", MessageBoxButtons.OK, MessageBoxIcon.Information));
            menu.Items.Add(help);
            MainMenuStrip = menu;
            root.Controls.Add(menu, 0, 0);

            var outer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterWidth = 6
            };
            root.Controls.Add(outer, 0, 1);

            var top = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterWidth = 6
            };
            outer.Panel1.Controls.Add(top);

            var bottom = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterWidth = 6
            };
            outer.Panel2.Controls.Add(bottom);

            top.Panel1.Controls.Add(BuildModsPanel());
            top.Panel2.Controls.Add(BuildMetadataPanel());

            filesView = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                CheckBoxes = true,
                HideSelection = false
            };
            filesView.Columns.Add("文件", 420);
            filesView.Columns.Add("大小", 110, HorizontalAlignment.Right);
            filesView.Columns.Add("状态", 140);
            filesView.ItemCheck += OnFileCheck;
            bottom.Panel1.Controls.Add(WrapGroup("上传文件（勾选保留）", filesView));

            logBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 9F),
                BackColor = Color.White,
                WordWrap = false
            };
            bottom.Panel2.Controls.Add(WrapGroup("日志", logBox));

            var status = new StatusStrip { SizingGrip = false };
            statusLabel = new ToolStripStatusLabel("就绪");
            status.Items.Add(statusLabel);
            root.Controls.Add(status, 0, 2);

            Controls.Add(root);

            Shown += (_, __) =>
            {
                try
                {
                    outer.SplitterDistance = Math.Min(680, outer.Height - 110);
                    top.SplitterDistance = 300;
                    bottom.SplitterDistance = 600;
                }
                catch
                {
                    // Splitter distances are cosmetic; ignore clamping errors on small screens.
                }
            };
            FormClosing += OnClosing;
        }

        private static GroupBox WrapGroup(string title, Control content)
        {
            var box = new GroupBox { Text = title, Dock = DockStyle.Fill, Padding = new Padding(8) };
            content.Dock = DockStyle.Fill;
            box.Controls.Add(content);
            return box;
        }

        private Control BuildModsPanel()
        {
            var box = new GroupBox { Text = "本地 Mod", Dock = DockStyle.Fill, Padding = new Padding(8) };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
            var choose = new Button { Text = "选择 Mods 目录…", Width = 140, Height = 28 };
            choose.Click += (_, __) => ChooseModsRoot();
            var refresh = new Button { Text = "刷新", Width = 80, Height = 28 };
            refresh.Click += (_, __) => ScanMods();
            actions.Controls.Add(choose);
            actions.Controls.Add(refresh);

            pathLabel = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, ForeColor = Color.DimGray, Text = "" };
            modList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            modList.SelectedIndexChanged += (_, __) => OnModSelected();

            layout.Controls.Add(actions, 0, 0);
            layout.Controls.Add(pathLabel, 0, 1);
            layout.Controls.Add(modList, 0, 2);
            box.Controls.Add(layout);
            return box;
        }

        private Control BuildMetadataPanel()
        {
            var box = new GroupBox { Text = "发布信息", Dock = DockStyle.Fill, Padding = new Padding(8) };
            var table = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 13
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            languageBox = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(3, 4, 3, 4) };
            foreach (var code in UploadMetadata.Languages)
                languageBox.Items.Add(UploadMetadata.LanguageName(code));
            languageBox.SelectedIndexChanged += (_, __) => OnLanguageChanged();

            titleBox = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(3, 4, 3, 4) };
            titleBox.TextChanged += (_, __) => MarkDirty();

            tagsBox = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(3, 4, 3, 4) };
            tagsBox.TextChanged += (_, __) => MarkDirty();

            visibilityBox = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(3, 4, 3, 4) };
            visibilityBox.Items.AddRange(new object[] { "公开", "仅好友", "私密", "不公开列出" });
            visibilityBox.SelectedIndexChanged += (_, __) => MarkDirty();

            previewBox = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4) };
            previewBox.TextChanged += (_, __) => MarkDirty();
            var browsePreview = new Button { Text = "浏览…", Width = 84, Height = 26, Margin = new Padding(4, 4, 0, 4) };
            browsePreview.Click += (_, __) => BrowsePreview();
            var coverPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
            coverPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            coverPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
            coverPanel.Controls.Add(previewBox, 0, 0);
            coverPanel.Controls.Add(browsePreview, 1, 0);

            changeNoteBox = MultilineBox(148);
            descriptionBox = MultilineBox(200);
            descriptionBox.TextChanged += (_, __) =>
            {
                if (!loading) RefreshDescriptionChoice();
                MarkDirty();
            };
            changeNoteBox.TextChanged += (_, __) => MarkDirty();

            itemIdBox = new TextBox { Width = 150, Margin = new Padding(0, 4, 6, 4) };
            itemIdBox.TextChanged += (_, __) => FilterItemId();
            var bindButton = new Button { Text = "核验并绑定", Width = 110, Height = 26, Margin = new Padding(0, 3, 6, 3) };
            bindButton.Click += async (_, __) => await VerifyAndBindAsync();
            var directBindButton = new Button { Text = "直接绑定", Width = 90, Height = 26, Margin = new Padding(0, 3, 6, 3) };
            directBindButton.Click += (_, __) => DirectBind();
            syncButton = new Button { Text = "同步远端", Width = 90, Height = 26, Margin = new Padding(0, 3, 6, 3), Enabled = false };
            syncButton.Click += async (_, __) => await SyncRemoteAsync();
            openButton = new Button { Text = "打开工坊页", Width = 110, Height = 26, Margin = new Padding(0, 3, 0, 3), Enabled = false };
            openButton.Click += (_, __) => OpenItemPage();
            var idPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
            idPanel.Controls.Add(itemIdBox);
            idPanel.Controls.Add(bindButton);
            idPanel.Controls.Add(directBindButton);
            idPanel.Controls.Add(syncButton);
            idPanel.Controls.Add(openButton);

            var actionPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
            var saveButton = new Button { Text = "保存草稿", Width = 100, Height = 32 };
            saveButton.Click += (_, __) => SaveDraft();
            previewButton = new Button { Text = "构建预览", Width = 100, Height = 32 };
            previewButton.Click += (_, __) => BuildPreview();
            uploadButton = new Button { Text = "上传 / 更新", Width = 120, Height = 32, Enabled = false };
            uploadButton.Click += (_, __) => Upload();
            actionPanel.Controls.Add(saveButton);
            actionPanel.Controls.Add(previewButton);
            actionPanel.Controls.Add(uploadButton);
            var newItemButton = new Button { Text = "新建条目", Width = 100, Height = 32 };
            newItemButton.Click += (_, __) => NewItem();
            actionPanel.Controls.Add(newItemButton);

            AddRow(table, 0, "语言", languageBox, 32);
            AddRow(table, 1, "标题", titleBox, 32);
            AddRow(table, 2, "标签", tagsBox, 32);
            AddRow(table, 3, "可见性", visibilityBox, 32);
            AddRow(table, 4, "封面", coverPanel, 34);
            AddSpanControl(table, 5, EditorBar("更新说明", "展开更新说明…",
                () => ExpandText(changeNoteBox, "编辑更新说明", "此文本随本次上传提交，供玩家查看更新内容。")), 30);
            AddSpanControl(table, 6, changeNoteBox, 148);
            AddSpanControl(table, 7, EditorBar("描述（Steam BBCode，单语言提交）", "展开编辑…",
                () => ExpandText(descriptionBox, "编辑工坊描述", UploadMetadata.LanguageName(metadata.Language) + " · Steam BBCode")), 30);
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            table.Controls.Add(descriptionBox, 0, 8);
            table.SetColumnSpan(descriptionBox, 2);
            AddSpanRow(table, 9, "工坊 ID（更新已有条目时使用）", 22);
            AddSpanControl(table, 10, idPanel, 34);
            var fields = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
            fields.Controls.Add(new Label { Text = "本次上传：", AutoSize = true, Margin = new Padding(0, 5, 3, 0) });
            foreach (var (field, label) in UploadChoices)
            {
                var check = new CheckBox { Text = label, Checked = true, AutoSize = true, Margin = new Padding(0, 3, 6, 0) };
                fieldBoxes.Add(field, check);
                fields.Controls.Add(check);
                check.CheckedChanged += (_, __) =>
                {
                    if (updatingSelection || current == null) return;
                    if (field == UploadFields.Description && metadata != null)
                        descriptionOverrides[metadata.Language] = check.Checked;
                    // Keep the file list available while selecting metadata. Upload builds a fresh snapshot.
                };
            }
            AddSpanControl(table, 11, fields, 30);
            AddSpanControl(table, 12, actionPanel, 44);

            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, AutoScrollMinSize = new Size(0, 596) };
            scroll.Controls.Add(table);
            box.Controls.Add(scroll);
            return box;
        }

        private Control EditorBar(string label, string button, Action expand)
        {
            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
            bar.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 5, 8, 0) });
            var edit = new Button { Text = button, AutoSize = true, Height = 25, Margin = new Padding(0) };
            edit.Click += (_, __) => { if (metadata != null) expand(); };
            bar.Controls.Add(edit);
            return bar;
        }

        private static TextBox MultilineBox(int height)
        {
            return new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                Height = height,
                Margin = new Padding(0, 2, 0, 2)
            };
        }

        private static void AddRow(TableLayoutPanel table, int row, string label, Control control, int height)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 9, 3, 3) }, 0, row);
            table.Controls.Add(control, 1, row);
        }

        private static void AddSpanRow(TableLayoutPanel table, int row, string label, int height)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 2, 3, 2) }, 0, row);
            table.SetColumnSpan(table.GetControlFromPosition(0, row), 2);
        }

        private static void AddSpanControl(TableLayoutPanel table, int row, Control control, int height)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            table.Controls.Add(control, 0, row);
            table.SetColumnSpan(control, 2);
        }

        private void ApplySettings()
        {
            pathLabel.Text = settings.ModsRoot;
        }

        private void ChooseModsRoot()
        {
            try
            {
                using var dialog = new FolderBrowserDialog
                {
                    Description = "选择游戏的 Mods 目录",
                    SelectedPath = Directory.Exists(settings.ModsRoot) ? settings.ModsRoot : ""
                };
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                settings.ModsRoot = dialog.SelectedPath;
                settings.Save();
                ApplySettings();
                ScanMods();
            }
            catch (Exception e)
            {
                CrashReporter.Report(e);
            }
        }

        private void ScanMods()
        {
            try
            {
                ScanModsCore();
            }
            catch (Exception e)
            {
                AppendLog("扫描失败：" + e);
                CrashReporter.Report(e);
            }
        }

        private void ScanModsCore()
        {
            var errors = new List<string>();
            try
            {
                mods = ProjectStore.Scan(settings.ModsRoot, errors);
            }
            catch (Exception e)
            {
                mods = new List<LocalMod>();
                AppendLog("扫描失败：" + e.Message);
            }

            loading = true;
            modList.BeginUpdate();
            modList.Items.Clear();
            foreach (var mod in mods) modList.Items.Add(new ModItem(mod));
            modList.EndUpdate();
            loading = false;

            current = null;
            metadata = null;
            binding = null;
            plan?.Dispose();
            plan = null;
            filesView.Items.Clear();
            titleBox.Clear();
            descriptionBox.Clear();
            tagsBox.Clear();
            previewBox.Clear();
            changeNoteBox.Clear();
            itemIdBox.Clear();
            openButton.Enabled = false;
            uploadButton.Enabled = false;

            foreach (var error in errors) AppendLog("跳过：" + error);
            statusLabel.Text = mods.Count + " 个 Mod · " + settings.ModsRoot;
            AppendLog("扫描到 " + mods.Count + " 个 Mod" + (errors.Count == 0 ? "" : "（" + errors.Count + " 个被跳过）"));
            if (Directory.Exists(settings.ModsRoot))
            {
                try
                {
                    var probe = Path.Combine(settings.ModsRoot, ".pswu-write-test");
                    File.WriteAllText(probe, "test");
                    File.Delete(probe);
                    AppendLog("Mods 目录写入测试：可写");
                }
                catch (Exception e)
                {
                    AppendLog("Mods 目录写入测试失败：" + e.Message);
                    if (!writeWarningShown && !Program.SuppressDialogs)
                    {
                        writeWarningShown = true;
                        MessageBox.Show(this,
                            "无法直接写入 Mods 目录：\n" + settings.ModsRoot + "\n\n" + e.Message +
                            "\n\n保存草稿和绑定会自动改用本地记录目录（" +
                            (string.IsNullOrEmpty(LocalRecords.CurrentFallback)
                                ? "通常是 %LOCALAPPDATA%\\ProbablyStolenWorkshopUploaderDesktop"
                                : LocalRecords.CurrentFallback) +
                            "）；不会写回 Mod 目录，也不会与游戏内旧记录同步。\n" +
                            "如果希望继续与旧上传器共用记录，请关闭程序，" +
                            "在 Windows 资源管理器中直接双击 exe（不要在 DSH/文件预览器里启动）。\n\n日志：\n" + AppLog.PathName,
                            "Mods 目录不可写", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            }
        }

        private void OnModSelected()
        {
            if (loading) return;
            var item = modList.SelectedItem as ModItem;
            if (item == null) return;
            if (item.Mod == current) return;
            if (!ConfirmDiscard())
            {
                RestoreSelection();
                return;
            }

            current = item.Mod;
            plan?.Dispose();
            plan = null;
            filesView.Items.Clear();
            uploadButton.Enabled = false;

            try
            {
                metadata = store.LoadMetadata(current);
            }
            catch (Exception e)
            {
                AppendLog("读取草稿失败：" + e.Message);
                metadata = new UploadMetadata { Title = current.Name, Description = current.Description };
            }
            if (string.IsNullOrWhiteSpace(metadata.Title)) metadata.Title = current.Name;
            metadata.IncludeContent = true;

            try
            {
                binding = store.LoadBinding(current);
            }
            catch (Exception e)
            {
                AppendLog("读取绑定失败：" + e.Message);
                binding = new BindingState { ModId = current.Id };
            }

            unrecordedDescriptionBaseline = metadata.Copy();
            try
            {
                PersistDescriptionBaseline();
            }
            catch (Exception e)
            {
                AppendLog("保存描述基准失败：" + e.Message);
                if (!Program.SuppressDialogs)
                    MessageBox.Show(this, "无法保存本地描述基准，请修复记录目录后重新打开此 Mod。\n" + e.Message,
                        "描述基准", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            excludedFiles.Clear();
            descriptionOverrides.Clear();
            updatingSelection = true;
            foreach (var check in fieldBoxes.Values) check.Checked = true;
            updatingSelection = false;
            Populate();
            statusLabel.Text = current.Name + " · " + current.Id;
            AppendLog("选择 Mod：" + current.Name + " · " + current.Directory);
        }

        private void Populate()
        {
            if (metadata == null) return;
            loading = true;
            try
            {
                var languageIndex = Array.IndexOf(UploadMetadata.Languages, metadata.Language);
                languageBox.SelectedIndex = languageIndex < 0 ? 0 : languageIndex;
                titleBox.Text = metadata.Title ?? "";
                descriptionBox.Text = ToUi(metadata.Description);
                tagsBox.Text = metadata.Tags ?? "";
                previewBox.Text = metadata.Preview ?? "";
                changeNoteBox.Text = ToUi(metadata.ChangeNote);
                visibilityBox.SelectedIndex = Math.Max(0, Math.Min(3, (int)metadata.Visibility));
                itemIdBox.Text = binding != null && binding.ItemId != 0 ? binding.ItemId.ToString() : "";
                openButton.Enabled = binding != null && binding.ItemId != 0;
                if (syncButton != null) syncButton.Enabled = binding != null && binding.ItemId != 0;
            }
            finally
            {
                loading = false;
            }
            UpdateFieldChoices();
            dirty = false;
            UpdateCaption();
        }

        private void UpdateFieldChoices()
        {
            var isNew = binding == null || binding.ItemId == 0;
            updatingSelection = true;
            foreach (var field in new[] { UploadFields.Title, UploadFields.Content })
            {
                var check = fieldBoxes[field];
                if (isNew) check.Checked = true;
                check.Enabled = !isNew;
            }
            updatingSelection = false;
            RefreshDescriptionChoice();
        }

        private void RefreshDescriptionChoice()
        {
            if (metadata == null || binding == null) return;
            var draft = new UploadMetadata { Language = metadata.Language, Description = FromUi(descriptionBox.Text) };
            updatingSelection = true;
            fieldBoxes[UploadFields.Description].Checked = descriptionOverrides.TryGetValue(draft.Language, out var choice)
                ? choice : !binding.IsLocalDescriptionUnchanged(draft);
            updatingSelection = false;
        }

        private UploadFields CheckedFields()
        {
            var fields = fieldBoxes.Where(p => p.Value.Checked).Aggregate((UploadFields)0, (f, p) => f | p.Key);
            if (string.IsNullOrWhiteSpace(previewBox.Text)) fields &= ~UploadFields.Cover;
            if (string.IsNullOrWhiteSpace(changeNoteBox.Text)) fields &= ~UploadFields.ChangeNote;
            if (!settings.UseDirectSteam && string.IsNullOrWhiteSpace(tagsBox.Text)) fields &= ~UploadFields.Tags;
            return fields;
        }

        private void ExpandText(TextBox source, string title, string heading)
        {
            using var dialog = new TextPreviewDialog(title, heading, source.Text, "应用", editable: true);
            if (dialog.ShowDialog(this) == DialogResult.OK) source.Text = dialog.EditedText;
        }

        private void RestoreSelection()
        {
            loading = true;
            try
            {
                for (var i = 0; i < modList.Items.Count; i++)
                {
                    if (modList.Items[i] is ModItem item && item.Mod == current)
                    {
                        modList.SelectedIndex = i;
                        break;
                    }
                }
            }
            finally
            {
                loading = false;
            }
        }

        private void OnLanguageChanged()
        {
            if (loading || metadata == null) return;
            var code = UploadMetadata.Languages[Math.Max(0, languageBox.SelectedIndex)];
            if (code == metadata.Language) return;

            metadata.Title = titleBox.Text;
            metadata.Description = FromUi(descriptionBox.Text);
            metadata.SwitchLanguage(code);
            loading = true;
            try
            {
                titleBox.Text = metadata.Title;
                descriptionBox.Text = ToUi(metadata.Description);
            }
            finally
            {
                loading = false;
            }
            RefreshDescriptionChoice();
            MarkDirty();
        }

        private void Collect()
        {
            if (metadata == null) return;
            metadata.Title = titleBox.Text.Trim();
            metadata.Description = FromUi(descriptionBox.Text);
            metadata.Tags = tagsBox.Text.Trim();
            metadata.Preview = previewBox.Text.Trim();
            metadata.ChangeNote = FromUi(changeNoteBox.Text);
            metadata.Language = UploadMetadata.Languages[Math.Max(0, languageBox.SelectedIndex)];
            metadata.Visibility = (Visibility)Math.Max(0, Math.Min(3, visibilityBox.SelectedIndex));
            metadata.IncludeContent = true;
        }

        private void MarkDirty()
        {
            if (loading || current == null) return;
            dirty = true;
            InvalidatePlan();
            UpdateCaption();
        }

        private void InvalidatePlan()
        {
            if (plan == null) return;
            try { plan.Dispose(); }
            catch { }
            plan = null;
            filesView.Items.Clear();
            uploadButton.Enabled = false;
        }

        private void UpdateCaption()
        {
            Text = "Probably Stolen 创意工坊上传器（本地版）" +
                   (current == null ? "" : " - " + current.Name) +
                   (dirty ? " *" : "");
        }

        private bool ConfirmDiscard()
        {
            if (!dirty) return true;
            var result = MessageBox.Show(this, "当前修改尚未保存，是否保存草稿？", "未保存的修改",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (result == DialogResult.Cancel) return false;
            if (result == DialogResult.Yes) return SaveDraft();
            return true;
        }

        private void PersistDescriptionBaseline()
        {
            if (unrecordedDescriptionBaseline == null) return;
            var latest = store.LoadBinding(current);
            if (latest.ItemId != binding.ItemId)
                throw new InvalidOperationException("绑定已变化，请重新选择 Mod。");
            if (latest.SeedLocalDescriptions(unrecordedDescriptionBaseline)) store.SaveBinding(current, latest);
            binding = latest;
            unrecordedDescriptionBaseline = null;
        }

        private bool SaveDraft()
        {
            if (current == null || metadata == null) return false;
            Collect();
            try
            {
                PersistDescriptionBaseline();
                store.SaveMetadata(current, metadata);
                dirty = false;
                UpdateCaption();
                AppendLog("草稿已保存：" + current.Name);
                return true;
            }
            catch (Exception e)
            {
                AppendLog("保存草稿失败：" + e);
                MessageBox.Show(this, e.ToString(), "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        private void BuildPreview()
        {
            if (current == null) return;
            if (!SaveDraft()) return;
            try
            {
                binding = store.LoadBinding(current);
                InvalidatePlan();
                UseWaitCursor = true;
                var fields = CheckedFields();
                plan = PackageBuilder.Build(current, metadata, binding, settings.StagingRoot, fields);
                FillFiles();
                foreach (var warning in plan.Warnings) AppendLog("提示：" + warning);
                AppendLog("预览已构建：" + plan.Files.Count + " 个文件，共 " + plan.TotalBytes.ToString("N0") + " 字节");
                statusLabel.Text = (plan.IsNew ? "新建条目" : "更新条目 " + plan.Binding.ItemId) +
                                   " · " + plan.Files.Count + " 个文件";
                uploadButton.Enabled = true;
            }
            catch (Exception e)
            {
                AppendLog("构建预览失败：" + e.Message);
                MessageBox.Show(this, e.Message, "构建预览失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                UseWaitCursor = false;
            }
        }

        private void FillFiles()
        {
            filesView.BeginUpdate();
            filesView.Items.Clear();
            if (plan == null)
            {
                filesView.EndUpdate();
                return;
            }
            updatingSelection = true;
            foreach (var file in plan.Files.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
            {
                var status = !plan.FileComparisonKnown ? "基准未知" : file.Changed ? "新增 / 修改" : "";
                var required = file.Path.Equals("manifest.xml", StringComparison.OrdinalIgnoreCase) ||
                    plan.Mod.Assemblies.Any(p => p.Replace('\\', '/').Equals(file.Path, StringComparison.OrdinalIgnoreCase));
                if (required) status = "必需";
                var item = new ListViewItem(new[] { file.Path, file.Size.ToString("N0") + " B", status })
                { Tag = required, Checked = required || !excludedFiles.Contains(file.Path) };
                if (file.Changed) item.ForeColor = Color.FromArgb(200, 105, 15);
                filesView.Items.Add(item);
            }
            updatingSelection = false;
            filesView.EndUpdate();
        }

        private void OnFileCheck(object sender, ItemCheckEventArgs e)
        {
            if (updatingSelection || e.Index >= filesView.Items.Count) return;
            var row = filesView.Items[e.Index];
            if (row.Tag is true) { e.NewValue = CheckState.Checked; return; }
            if (e.NewValue == CheckState.Checked) excludedFiles.Remove(row.Text);
            else excludedFiles.Add(row.Text);
        }

        private void Upload()
        {
            if (current == null || metadata == null) return;
            if (plan == null)
            {
                BuildPreview();
                if (plan == null) return;
            }
            var fields = CheckedFields();
            if (fields == 0)
            {
                MessageBox.Show(this, "请选择至少一项文件或发布信息。", "没有可上传的内容");
                return;
            }
            if (!settings.UseDirectSteam && (fields & UploadFields.Content) == 0)
            {
                MessageBox.Show(this, "当前上传器的 SteamCMD 模式需要包含 Mod 文件。只改封面或描述时，请在设置里启用直接 Steam 模式。", "需要选择 Mod 文件");
                return;
            }
            if ((fields & UploadFields.Content) != 0 && !plan.Includes(UploadFields.Content))
            {
                BuildPreview();
                return; // Let the user see and select files before submitting.
            }
            ISet<string> selectedFiles = (fields & UploadFields.Content) == 0 ? null
                : new HashSet<string>(plan.Files.Where(f => !excludedFiles.Contains(f.Path)).Select(f => f.Path),
                    StringComparer.OrdinalIgnoreCase);
            UploadPlan submission;
            try
            {
                var latest = store.LoadBinding(current);
                if (latest.ItemId != plan.Binding.ItemId) throw new InvalidOperationException("绑定已变化，请重新预览。");
                submission = PackageBuilder.Build(current, metadata, latest, settings.StagingRoot, fields, selectedFiles);
                var previewFiles = plan.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
                if (selectedFiles != null && submission.Files.Any(f =>
                    !previewFiles.TryGetValue(f.Path, out var old) || old.Hash != f.Hash || old.Size != f.Size))
                {
                    submission.Dispose();
                    throw new InvalidOperationException("本地文件已变化，请重新预览。");
                }
            }
            catch (Exception e)
            {
                MessageBox.Show(this, e.Message, "无法准备上传", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            var useDirect = false;
            if (settings.UseDirectSteam)
            {
                if (!TryInitDirect())
                {
                    MessageBox.Show(this,
                        "直接 Steam 模式初始化失败：\n" + (DirectSteam.Error ?? "无法加载 steam_api64.dll") +
                        "\n\n请检查设置里的“游戏目录”是否指向包含 Probably Stolen_Data 的安装目录，" +
                        "并确认 Steam 正在运行、已登录拥有游戏的账号。\n\n" +
                        "程序不会悄悄回退到 SteamCMD（那会再次要求 Steam 账号和 Guard）；" +
                        "如果确实想用 SteamCMD，请在设置里取消“直接 Steam 模式”。",
                        "直接 Steam 模式不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    submission.Dispose();
                    return;
                }
                useDirect = true;
            }
            var target = submission.IsNew ? "新建条目" : "更新条目 " + submission.Binding.ItemId;
            var choices = UploadChoices.Where(p => submission.Includes(p.Field)).Select(p => p.Label);
            var message = target + "\n\n本次提交：" + string.Join("、", choices) +
                          (submission.Includes(UploadFields.Title) ? "\n标题：" + submission.Metadata.Title : "") +
                          (submission.Includes(UploadFields.Title) || submission.Includes(UploadFields.Description)
                              ? "\n语言：" + UploadMetadata.LanguageName(submission.Metadata.Language) : "") +
                          (submission.Includes(UploadFields.Visibility) ? "\n可见性：" + VisibilityName(submission.Metadata.Visibility) : "") +
                          (submission.PreviewPath != null ? "\n封面：" + Path.GetFileName(previewBox.Text) : "") +
                          (selectedFiles == null ? "" : "\n文件：" + submission.Files.Count + " 个（" +
                              submission.TotalBytes.ToString("N0") + " 字节）；将替换工坊上的整个文件包。" +
                              (submission.RemovedFiles > 0 ? "\n上次上传的文件中，有 " + submission.RemovedFiles + " 个不在这次上传包里。" : "")) +
                          (useDirect
                              ? "\n\n将使用直接 Steam 模式：不打开 SteamCMD，等待 Steam 回调完成上传。"
                              : "\n\n点击“是”后会打开 SteamCMD 控制台；请在那里输入密码与 Steam Guard 验证码。");
            if (MessageBox.Show(this, message, "确认上传", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                submission.Dispose();
                return;
            }

            if (useDirect)
            {
                UploadDirect(submission);
                return;
            }

            uploadButton.Enabled = false;
            UseWaitCursor = true;
            try
            {
                var outcome = SteamCmdRunner.Upload(settings, submission, AppendLog);
                if (outcome.ItemId != 0)
                {
                    var recorded = store.LoadBinding(current);
                    if (recorded.ItemId != outcome.ItemId)
                    {
                        recorded.ItemId = outcome.ItemId;
                        recorded.CreationPending = false;
                        recorded.PublishedDescriptions.Clear();
                        recorded.SeedLocalDescriptions(null);
                        store.SaveBinding(current, recorded);
                        binding = recorded;
                        itemIdBox.Text = recorded.ItemId.ToString();
                        openButton.Enabled = true;
                        AppendLog("已记录条目 ID：" + recorded.ItemId);
                    }
                }

                if (outcome.Success && outcome.ItemId != 0)
                {
                    var state = store.LoadBinding(current);
                    state.ItemId = outcome.ItemId;
                    state.CreationPending = false;
                    state.LastUploadedUtc = DateTime.UtcNow.ToString("O");
                    if (submission.Includes(UploadFields.Content))
                    {
                        state.ContentHash = submission.ContentHash;
                        state.UploadedFiles = submission.Files.Select(f => f.Copy()).ToList();
                    }
                    submission.Binding = state;
                    submission.RememberPublishedDescription();
                    store.SaveBinding(current, state);
                    binding = state;
                    dirty = false;
                    UpdateCaption();
                    AppendLog("上传成功，条目 ID：" + state.ItemId);
                    MessageBox.Show(this, "上传成功。条目 ID：" + state.ItemId, "完成",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    AppendLog("上传未成功：" + outcome.Message);
                    MessageBox.Show(this, "上传未成功：\n" + outcome.Message +
                        "\n\n运行目录：\n" + outcome.RunDirectory, "上传失败",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (Exception e)
            {
                AppendLog("上传异常：" + e);
                MessageBox.Show(this, e.Message, "上传异常", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                submission.Dispose();
                if (binding != null)
                {
                    descriptionOverrides.Remove(metadata.Language);
                    UpdateFieldChoices();
                    InvalidatePlan();
                }
                UseWaitCursor = false;
                uploadButton.Enabled = plan != null;
            }
        }

        private string GameDirectory()
        {
            var configured = (settings.GameDir ?? "")
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
                return configured;

            var root = (settings.ModsRoot ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(root)) return "";
            if (Directory.Exists(Path.Combine(root, "Probably Stolen_Data"))) return root;
            if (Path.GetFileName(root).Equals("Mods", StringComparison.OrdinalIgnoreCase))
                return Directory.GetParent(root)?.FullName ?? "";
            return root;
        }

        private bool TryInitDirect()
        {
            if (!settings.UseDirectSteam) return false;
            if (DirectSteam.Initialized && directSession != null) return true;

            var gameDirectory = GameDirectory();
            if (string.IsNullOrWhiteSpace(gameDirectory) || !Directory.Exists(gameDirectory))
            {
                AppendLog("直接 Steam 模式不可用：找不到游戏目录（设置里的“游戏目录”，或 Mods 的上一级）。");
                return false;
            }
            if (!DirectSteam.Init(gameDirectory))
            {
                AppendLog("直接 Steam 模式不可用（游戏目录 " + gameDirectory + "）：" + DirectSteam.Error);
                return false;
            }
            if (directBackend == null)
            {
                directBackend = new DirectSteamBackend();
                directSession = new UploadSession(directBackend, store);
                directSession.Changed = OnDirectChanged;
            }
            if (!directTimer.Enabled) directTimer.Start();
            AppendLog("直接 Steam 模式已初始化，SteamID " + directBackend.CurrentUser);
            return true;
        }

        private RemoteItemInfo FetchDirect(ulong id, string language)
        {
            if (!settings.UseDirectSteam) return null;
            if (!TryInitDirect() || directBackend == null)
                return new RemoteItemInfo
                {
                    Id = id,
                    Error = "直接 Steam 模式不可用：" + (DirectSteam.Error ?? "未初始化")
                };
            try
            {
                RemoteItem item = null;
                string error = null;
                directBackend.Query(id, (value, message) => { item = value; error = message; }, language);
                var deadline = DateTime.UtcNow.AddSeconds(20);
                while (item == null && error == null && DateTime.UtcNow < deadline)
                {
                    DirectSteam.Pump();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(25);
                }
                if (item == null)
                {
                    directBackend.CancelQuery();
                    return new RemoteItemInfo { Id = id, Error = error ?? "查询超时" };
                }
                return new RemoteItemInfo
                {
                    Ok = true,
                    Id = item.Id,
                    Title = item.Title ?? "",
                    Description = item.Description ?? "",
                    ConsumerAppId = item.ConsumerApp,
                    Creator = item.Owner,
                    Visibility = -1
                };
            }
            catch (Exception e)
            {
                return new RemoteItemInfo { Id = id, Error = e.Message };
            }
        }

        private void ShutdownDirect()
        {
            directTimer.Stop();
            try { directBackend?.Dispose(); }
            catch { }
            directBackend = null;
            directSession = null;
            DirectSteam.Shutdown();
        }

        private void OnDirectChanged()
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(OnDirectChanged));
                return;
            }
            if (directSession == null) return;
            statusLabel.Text = directSession.Status;
            if (directSession.LegalRequired && !legalShown)
            {
                legalShown = true;
                MessageBox.Show(this,
                    "Steam 要求先接受创意工坊法律协议。\n\n" +
                    "请在 Steam 客户端或网页的工坊页面接受后重试。",
                    "需要工坊协议", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            if (!directSession.Busy && directUploadInProgress) CompleteDirectUpload();
        }

        private void UploadDirect(UploadPlan plan)
        {
            try
            {
                directUploadInProgress = true;
                directSubmission = plan;
                Controls[0].Enabled = false;
                legalShown = false;
                uploadButton.Enabled = false;
                modList.Enabled = false;
                AppendLog("直接 Steam 模式：提交中，等待 Steam 回调…");
                directSession.Start(plan);
                if (!directSession.Busy) CompleteDirectUpload();
            }
            catch (Exception e)
            {
                directUploadInProgress = false;
                directSubmission?.Dispose();
                directSubmission = null;
                Controls[0].Enabled = true;
                uploadButton.Enabled = true;
                modList.Enabled = true;
                AppendLog("直接 Steam 模式上传失败：" + e.Message);
                MessageBox.Show(this, e.Message, "上传失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void CompleteDirectUpload()
        {
            if (!directUploadInProgress) return;
            directUploadInProgress = false;
            directSubmission?.Dispose();
            directSubmission = null;
            Controls[0].Enabled = true;
            uploadButton.Enabled = true;
            modList.Enabled = true;
            if (current == null) return;

            try
            {
                binding = store.LoadBinding(current);
                itemIdBox.Text = binding.ItemId != 0 ? binding.ItemId.ToString() : "";
                openButton.Enabled = binding.ItemId != 0;
                if (syncButton != null) syncButton.Enabled = binding.ItemId != 0;
            }
            catch (Exception e)
            {
                AppendLog("读取绑定失败：" + e.Message);
            }

            var completed = directSession?.CompletedItemId ?? 0;
            if (completed != 0) descriptionOverrides.Remove(metadata.Language);
            UpdateFieldChoices();
            InvalidatePlan();
            if (completed != 0)
            {
                dirty = false;
                UpdateCaption();
                AppendLog("直接 Steam 模式上传成功，条目 ID：" + completed);
                MessageBox.Show(this, "上传成功。条目 ID：" + completed, "完成",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                var status = directSession?.Status ?? "";
                AppendLog("直接 Steam 模式上传未完成：" + status);
                MessageBox.Show(this, "上传未完成：\n" + status, "上传失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void FilterItemId()
        {
            if (filteringId) return;
            var text = itemIdBox.Text ?? "";
            var digits = new string(text.Where(char.IsDigit).ToArray());
            if (digits == text) return;
            var caret = itemIdBox.SelectionStart;
            var kept = text.Substring(0, Math.Min(caret, text.Length)).Count(char.IsDigit);
            filteringId = true;
            try
            {
                itemIdBox.Text = digits;
                itemIdBox.SelectionStart = Math.Min(digits.Length, kept);
            }
            finally
            {
                filteringId = false;
            }
        }

        private void DirectBind()
        {
            if (current == null) return;
            if (!ulong.TryParse(itemIdBox.Text.Trim(), out var id) || id == 0)
            {
                MessageBox.Show(this, "请输入数字工坊 ID。", "直接绑定", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (MessageBox.Show(this,
                    "不核验条目、直接绑定到 " + id + "？\n\n" +
                    "适合私密条目或离线时使用；绑定后可用“同步远端”再核验。",
                    "直接绑定", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            BindTo(id);
        }

        private async Task VerifyAndBindAsync()
        {
            if (current == null) return;
            var mod = current;
            if (!ulong.TryParse(itemIdBox.Text.Trim(), out var id) || id == 0)
            {
                MessageBox.Show(this, "请输入数字工坊 ID。", "绑定", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            RemoteItemInfo info = null;
            statusLabel.Text = "正在核验工坊条目 " + id + "…";
            AppendLog("核验条目 " + id + "…");
            Cursor = Cursors.WaitCursor;
            try
            {
                if (settings.UseDirectSteam) info = FetchDirect(id, metadata?.Language ?? "english");
                if (info == null) info = await Task.Run(() => SteamWeb.Fetch(id, settings.Proxy));
            }
            catch (Exception e)
            {
                info = new RemoteItemInfo { Id = id, Error = e.Message };
            }
            finally
            {
                Cursor = Cursors.Default;
            }

            if (current != mod) return;
            statusLabel.Text = mod.Name + " · " + mod.Id;

            if (info.Ok)
            {
                if (info.ConsumerAppId != 4348910)
                {
                    MessageBox.Show(this,
                        "条目 " + id + " 属于 AppID " + info.ConsumerAppId + "，不是《深空当铺》。",
                        "核验失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                var text = "工坊条目：" + id +
                           "\n标题：" + info.Title +
                           "\n作者 SteamID：" + info.Creator +
                           "\n可见性：" + RemoteVisibilityText(info.Visibility) +
                           "\n\n绑定到本地 Mod“" + current.Name + "”？" +
                           "\n\n注意：公开接口无法验证作者是否为你本人。";
                if (MessageBox.Show(this, text, "核验并绑定", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
            }
            else
            {
                var text = "无法读取条目 " + id + "：\n" +
                           (string.IsNullOrWhiteSpace(info.Error) ? "未知错误" : info.Error) +
                           "\n\n私密条目无法通过公开接口核验。仍要绑定吗？";
                if (MessageBox.Show(this, text, "无法核验", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    return;
            }

            BindTo(id);
        }

        private void BindTo(ulong id)
        {
            try
            {
                var state = store.LoadBinding(current);
                if (state.ItemId != id)
                {
                    state.ItemId = id;
                    state.LastUploadedUtc = "";
                    state.ContentHash = "";
                    state.UploadedFiles = null;
                    state.PublishedDescriptions.Clear();
                    state.SeedLocalDescriptions(store.LoadMetadata(current));
                    descriptionOverrides.Clear();
                }
                state.CreationPending = false;
                store.SaveBinding(current, state);
                binding = state;
                if (unrecordedDescriptionBaseline != null && state.PublishedDescriptions.Count > 0)
                    unrecordedDescriptionBaseline = null;
                itemIdBox.Text = id.ToString();
                openButton.Enabled = true;
                if (syncButton != null) syncButton.Enabled = true;
                UpdateFieldChoices();
                InvalidatePlan();
                AppendLog("已绑定条目：" + id + "。新绑定使用已保存的本地草稿作为描述基准。");
            }
            catch (Exception e)
            {
                AppendLog("绑定失败：" + e);
                MessageBox.Show(this, e.ToString(), "绑定失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void NewItem()
        {
            if (current == null) return;
            if (binding == null || binding.ItemId == 0)
            {
                MessageBox.Show(this, "当前没有绑定，下一次上传会创建新条目。", "新建条目",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(this,
                    "解除与条目 " + binding.ItemId + " 的本地绑定？\n\n" +
                    "远端条目不会被删除；下次上传会创建新条目。",
                    "新建条目", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            try
            {
                var state = store.LoadBinding(current);
                state.ItemId = 0;
                state.PublishedDescriptions.Clear();
                descriptionOverrides.Clear();
                state.CreationPending = false;
                state.LastUploadedUtc = "";
                state.ContentHash = "";
                state.UploadedFiles = null;
                store.SaveBinding(current, state);
                binding = state;
                unrecordedDescriptionBaseline = null;
                itemIdBox.Clear();
                openButton.Enabled = false;
                if (syncButton != null) syncButton.Enabled = false;
                UpdateFieldChoices();
                InvalidatePlan();
                AppendLog("已解除绑定；下一次上传会创建新条目。");
            }
            catch (Exception e)
            {
                MessageBox.Show(this, e.Message, "解除绑定失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task SyncRemoteAsync()
        {
            if (current == null || binding == null || binding.ItemId == 0)
            {
                MessageBox.Show(this, "请先绑定工坊条目。", "同步远端",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var id = binding.ItemId;
            var mod = current;
            RemoteItemInfo info = null;
            statusLabel.Text = "正在读取远端条目 " + id + "…";
            AppendLog("读取远端条目 " + id + "…");
            Cursor = Cursors.WaitCursor;
            try
            {
                if (settings.UseDirectSteam) info = FetchDirect(id, metadata?.Language ?? "english");
                if (info == null) info = await Task.Run(() => SteamWeb.Fetch(id, settings.Proxy));
            }
            catch (Exception e)
            {
                info = new RemoteItemInfo { Id = id, Error = e.Message };
            }
            finally
            {
                Cursor = Cursors.Default;
            }

            if (current != mod) return;
            if (binding == null || binding.ItemId != id) return;
            statusLabel.Text = mod.Name + " · " + mod.Id;

            if (!info.Ok)
            {
                MessageBox.Show(this,
                    "无法读取条目 " + id + " 的描述：\n" +
                    (string.IsNullOrWhiteSpace(info.Error) ? "未知错误" : info.Error) +
                    "\n\n私密条目无法通过公开接口读取。",
                    "同步失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (info.ConsumerAppId != 4348910)
            {
                MessageBox.Show(this, "条目不属于《深空当铺》。", "同步失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            using var dialog = new TextPreviewDialog(
                "同步远端描述",
                "条目 " + id + "：" + info.Title +
                "\n将用下面的远端描述替换当前语言的描述；标题、其他语言和共享字段不变。" +
                "\nSteam 可能返回默认语言，请核对文本。",
                info.Description,
                "使用远端描述");
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            descriptionBox.Text = ToUi(info.Description);
            dirty = true;
            InvalidatePlan();
            UpdateCaption();
            if (SaveDraft())
                AppendLog("已同步远端描述并保存草稿；请构建预览后再提交。");
        }

        private void OpenItemPage()
        {
            var id = binding?.ItemId ?? 0;
            if (id == 0 && !ulong.TryParse(itemIdBox.Text.Trim(), out id)) return;
            if (id == 0) return;
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://steamcommunity.com/sharedfiles/filedetails/?id=" + id,
                UseShellExecute = true
            });
        }

        private void BrowsePreview()
        {
            using var dialog = new OpenFileDialog
            {
                Title = "选择封面（PNG / JPEG / GIF，小于 1 MiB）",
                Filter = "图片|*.png;*.jpg;*.jpeg;*.gif|所有文件|*.*",
                CheckFileExists = true
            };
            if (dialog.ShowDialog(this) == DialogResult.OK) previewBox.Text = dialog.FileName;
        }

        private void OpenSettings()
        {
            using var dialog = new SettingsForm(settings);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            settings = dialog.Settings;
            ApplySettings();
            ShutdownDirect();
            if (settings.UseDirectSteam) TryInitDirect();
            ScanMods();
        }

        private void AppendLog(string message)
        {
            AppLog.Write(message);
            if (logBox == null || logBox.IsDisposed) return;
            logBox.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message + Environment.NewLine);
        }

        private static string VisibilityName(Visibility visibility) => visibility switch
        {
            Visibility.Public => "公开",
            Visibility.FriendsOnly => "仅好友",
            Visibility.Unlisted => "不公开列出",
            _ => "私密"
        };

        private static string RemoteVisibilityText(int visibility) => visibility switch
        {
            0 => "公开",
            1 => "仅好友",
            2 => "私密",
            3 => "不公开列出",
            _ => "未知"
        };

        // WinForms' native edit control needs CRLF for line breaks; drafts are stored with LF.
        private static string ToUi(string value) =>
            (value ?? "").Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");

        private static string FromUi(string value) =>
            (value ?? "").Replace("\r\n", "\n").Replace("\r", "\n");

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (directUploadInProgress || !ConfirmDiscard())
            {
                e.Cancel = true;
                return;
            }
            try { plan?.Dispose(); }
            catch { }
            ShutdownDirect();
        }

        private sealed class ModItem
        {
            internal readonly LocalMod Mod;
            internal ModItem(LocalMod mod) { Mod = mod; }
            public override string ToString() => Mod.Name + "  ·  " + Mod.Id;
        }

        internal void SelectFirstModForDiagnostics()
        {
            if (modList != null && modList.Items.Count > 0) modList.SelectedIndex = 0;
        }
    }
}
