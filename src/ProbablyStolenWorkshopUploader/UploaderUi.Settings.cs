using System;
using System.IO;
using System.Linq;
using ProbablyStolenWorkshopUploader.Core;
using UnityEngine;
using static ProbablyStolenWorkshopUploader.Core.Text;

namespace ProbablyStolenWorkshopUploader
{
    internal sealed partial class UploaderUi
    {
        private CanvasGroup settingsContent;
        private CustomUIElement settingsStatus;
        private bool SettingsChildOpen => manager != null && editingWindows.Any(s =>
            s != "_settings" && WindowVisible(WindowId + s));

        internal CustomUIWindow OpenSettings()
        {
            if (manager != null)
                foreach (var suffix in editingWindows.Where(s => s != "_settings"))
                    if (WindowVisible(WindowId + suffix)) return manager.GetWindow(WindowId + suffix);
            var b = Dialog("_settings", T("创意工坊上传器 · 设置", "Workshop Uploader · Settings"), 820, 700);
            b.BeginScrollFlexible(100);
            settingsContent = b.CurrentContainer.gameObject.AddComponent<CanvasGroup>();
            b.AddHeader(T("窗口与导航", "Window and navigation"));
            Size(b.Last, -1, 32);
            b.AddToggle(T("全屏工作区", "Fullscreen workspace"), host.Preferences.Fullscreen,
                value => SetAppearance(p => p.Fullscreen = value));
            Size(b.Last, -1, 36);
            b.AddToggle(T("调暗顶部与底部固定区域", "Shade fixed header and footer"), host.Preferences.ShadeFixed,
                value => SetAppearance(p => p.ShadeFixed = value));
            Size(b.Last, -1, 36);
            b.AddToggle(T("显示顶部导航栏", "Show top navigation"), host.Preferences.TopNavigation,
                value => SetAppearance(p => p.TopNavigation = value));
            Size(b.Last, -1, 36);
            if (host.PreferencesError != null) Plain(b, host.PreferencesError, 62);
            b.AddSeparator();
            b.AddHeader(T("模板与本地记录", "Templates and local data"));
            Size(b.Last, -1, 32);
            b.BeginRow(10);
            SettingButton(b, T("发布信息模板", "Description templates"), () => OpenTemplates(TemplateKind.Publishing));
            SettingButton(b, T("更新说明模板", "Change note templates"), () => OpenTemplates(TemplateKind.ChangeNote));
            b.End();
            b.BeginRow(10);
            SettingButton(b, T("打开配置目录", "Open data folder"), () => Run(() =>
            {
                System.IO.Directory.CreateDirectory(host.DataRoot);
                OpenUrl(new Uri(host.DataRoot).AbsoluteUri);
            }));
            SettingButton(b, T("使用说明", "User guide"), OpenGuide);
            b.End();
            b.AddSeparator();
            b.AddHeader(T("目录导入", "Import folder"));
            Size(b.Last, -1, 32);
            Field(b, T("其他 Mod 目录", "Other mod folder"), pathInput, value => pathInput = value);
            b.BeginRow(10);
            SettingButton(b, T("载入目录", "Load folder"), () => Run(() =>
            {
                if (host.Session.Busy) return;
                var mod = ProjectStore.ReadMod(pathInput.Trim().Trim('"'));
                if (!mods.Any(m => m.Directory.Equals(mod.Directory, StringComparison.OrdinalIgnoreCase))) mods.Add(mod);
                SelectChecked(mod);
                manager.CloseWindow(WindowId + "_settings");
                Reopen();
            }));
            b.End();
            b.AddSeparator();
            b.AddHeader(T("当前 Mod · 高级上传", "Current mod · Advanced upload"));
            Size(b.Last, -1, 32);
            Plain(b, selected?.Name ?? T("未选择 Mod", "No mod selected"), 32);
            if (selected != null && metadata != null && binding != null)
            {
                b.AddToggle(T("上传 Mod 文件", "Upload mod files"),
                    metadata.IncludeContent, value => { metadata.IncludeContent = value; Dirty(); SaveDraft(); });
                Size(b.Last, -1, 36);
                b.BeginRow(10);
                Label(b, T("额外排除规则", "Additional excludes"));
                b.AddFlexibleSpace();
                SettingButton(b, T("管理条目", "Manage rules"), OpenExcludes);
                rulesButton = b.Last;
                UpdateRulesCount();
                b.End();
                Field(b, T("工坊 ID", "Workshop ID"), idInput, value => idInput = value);
                b.BeginRow(10);
                SettingButton(b, T("核验并绑定", "Verify and bind"), () => Run(() =>
                {
                    if (host.Session.Busy) return;
                    if (!ulong.TryParse(idInput.Trim(), out var id) || id == 0)
                        throw new InvalidOperationException(T("请输入有效工坊 ID。", "Enter a valid Workshop ID."));
                    SaveDraftChecked();
                    DropPlan();
                    host.Session.Bind(selected, id);
                }));
                SettingButton(b, binding.CreationPending ? T("处理待确认", "Resolve pending") : T("解除绑定", "Unbind"), ConfirmUnbind);
                b.Last.SetInteractable(binding.ItemId != 0 || binding.CreationPending);
                b.End();
            }
            b.AddSeparator();
            b.AddHeader(T("Steam 创意工坊", "Steam Workshop"));
            Size(b.Last, -1, 32);
            b.BeginRow(10);
            SettingButton(b, T("我的创意工坊", "My Workshop"),
                () => OpenUrl("https://steamcommunity.com/my/myworkshopfiles/?appid=4348910"));
            SettingButton(b, T("工坊协议", "Workshop agreement"),
                () => OpenUrl("https://steamcommunity.com/sharedfiles/workshoplegalagreement"));
            b.End();
            b.End();
            b.BeginColumn(0);
            ShadeFixedRegion(b.CurrentContainer);
            b.AddLabel(host.Session.Status);
            settingsStatus = b.Last;
            Size(settingsStatus, -1, 62);
            if (settingsStatus.text != null) settingsStatus.text.richText = false;
            b.End();
            b.OnClose(() =>
            {
                SaveDraft();
                settingsContent = null;
                settingsStatus = null;
                if (Open) BuildBody();
            });
            ApplyFont(b.Handle.root);
            return b.Show();
        }
        private static void SettingButton(CustomUIBuilder b, string label, Action action)
        {
            b.AddButton(label, action);
            Size(b.Last, 220, 38);
        }
        private void OpenGuide() => Run(() =>
        {
            var assemblyDirectory = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
            if (string.IsNullOrEmpty(assemblyDirectory))
                assemblyDirectory = ProjectStore.Scan(host.ModsRoot, new System.Collections.Generic.List<string>())
                    .FirstOrDefault(m => m.Id == Plugin.Id)?.Directory;
            if (string.IsNullOrEmpty(assemblyDirectory))
                throw new IOException(T("未找到本 Mod 的本地目录。", "The local uploader directory was not found."));
            var path = Path.Combine(assemblyDirectory, "docs", "WORKSHOP-GUIDE.zh-CN.md");
            if (!File.Exists(path)) path = Path.Combine(assemblyDirectory, "README.md");
            if (!File.Exists(path)) throw new IOException(T("未找到随包说明文档。", "The bundled guide was not found."));
            OpenUrl(new Uri(path).AbsoluteUri);
        });
        private void TickAuxiliaryWindows()
        {
            if (manager == null) return;
            if (settingsContent != null) settingsContent.interactable = !host.Session.Busy;
            if (settingsStatus != null && settingsStatus.IsAlive) settingsStatus.SetText(host.Session.Status);
            SetWindowInteraction("_settings", !SettingsChildOpen && !pickingCover);
            SetWindowInteraction("_text", !WindowVisible(WindowId + "_insert") &&
                !WindowVisible(WindowId + "_templates") && !WindowVisible(WindowId + "_replace"));
            SetWindowInteraction("_templates", !WindowVisible(WindowId + "_replace") &&
                !WindowVisible(WindowId + "_template_delete"));
        }
    }
}
