using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ProbablyStolenWorkshopUploader.Studio.BbCode;
using ProbablyStolenWorkshopUploader.Studio.Services;
using ProbablyStolenWorkshopUploader.Studio.ViewModels;

namespace ProbablyStolenWorkshopUploader.Studio.Views
{
    internal static class Sts2TextActions
    {
        internal static void Open(Button button, ShellWindow shell, Workspace workspace, bool note, Action refresh)
        {
            var store = workspace.Sts2Store;
            var mod = workspace.Mod;
            if (mod == null || store == null) return;
            var language = workspace.Language;
            var label = note ? "更新说明" : workspace.ActiveLanguageName + "描述";
            var limit = workspace.HistoryLimit;
            var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
            string BbCode() => note ? workspace.ChangeNote : workspace.Description;

            void Add(ItemCollection items, string name, Func<Task> action)
            {
                var item = new MenuItem { Header = name };
                item.Click += async (_, __) =>
                {
                    try { await action(); }
                    catch (Exception e) { await shell.ShowMessageAsync("文案操作失败", e.Message); }
                };
                items.Add(item);
            }

            async Task SetBbCode(string text)
            {
                if (workspace.Mod != mod || (!note && workspace.Language != language))
                    throw new InvalidOperationException("Mod 或语言已切换，请重试。");
                if (BbCode() == text) return;
                if (!await workspace.SaveAsync(true)) return;
                store.Snapshot(mod, note, language, false, BbCode(), limit);
                if (note) workspace.SetChangeNote(text);
                else workspace.SetDescription(text);
                refresh();
                if (await workspace.SaveAsync(true)) shell.Toast("已保存 BBCode", "ok");
            }

            void AddMarkdown(string slot, string name)
            {
                var group = new MenuItem { Header = name };
                var path = Sts2ProjectStore.MarkdownPath(mod, note, slot);
                string Read() => Sts2ProjectStore.ReadMarkdown(mod, note, slot);
                void Save(string original, string text) => store.SaveMarkdown(mod, note, slot, original, text, limit);

                Add(group.Items, "编辑 Markdown…", async () =>
                {
                    var current = Read();
                    var result = await shell.EditMarkdownAsync(name, path, current, "保存 Markdown");
                    if (result == null) return;
                    Save(current, result);
                    shell.Toast("已保存 Markdown", "ok");
                });
                Add(group.Items, "Markdown → 当前 BBCode…", async () =>
                {
                    if (!File.Exists(path))
                    {
                        await shell.ShowMessageAsync("找不到 Markdown 原稿", path);
                        return;
                    }
                    var converted = MarkdownConverter.ToBbCode(Read());
                    if (!await shell.ConfirmAsync("用 Markdown 更新 " + label + "？",
                        "会替换当前 BBCode，并先备份当前版本。", "转换并保存")) return;
                    await SetBbCode(converted);
                });
                Add(group.Items, "当前 BBCode → Markdown…", async () =>
                {
                    var current = Read();
                    var converted = MarkdownConverter.ToMarkdown(BbCode());
                    var result = await shell.EditMarkdownAsync("用 BBCode 更新 " + name,
                        "可在这里检查转换结果。Steam 专用标签可能以原样保留；保存时会先备份原稿。",
                        converted, "替换 Markdown");
                    if (result == null) return;
                    Save(current, result);
                    shell.Toast("已保存 Markdown", "ok");
                });
                group.Items.Add(new Separator());
                Add(group.Items, "新建 Markdown 备份…", () =>
                    shell.ShowBackupManagerAsync(true, openNewBackup: true, note: note, language: slot,
                        scopeFromMenu: true));
                Add(group.Items, "备份管理 · Markdown…", () =>
                    shell.ShowBackupManagerAsync(true));
                menu.Items.Add(group);
            }

            if (note) AddMarkdown(null, "Markdown · 更新说明");
            else
            {
                AddMarkdown(language, "Markdown · " + workspace.ActiveLanguageName);
                AddMarkdown(null, "Markdown · STS2 默认文案");
            }

            menu.Items.Add(new Separator());
            Add(menu.Items, "新建 BBCode 备份…", () =>
                shell.ShowBackupManagerAsync(false, openNewBackup: true, note: note,
                    language: note ? null : language, scopeFromMenu: true));
            Add(menu.Items, "备份管理 · BBCode…", () =>
                shell.ShowBackupManagerAsync(false));
            Add(menu.Items, "备份管理（全部文案）…", () =>
                shell.ShowBackupManagerAsync());
            menu.IsOpen = true;
        }
    }
}
