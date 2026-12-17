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
            var limit = Math.Max(1, workspace.HistoryLimit);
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

            async Task<string> PickBackup(bool markdown, string slot, string name)
            {
                var files = store.TextHistory(mod, note, slot, markdown);
                if (files.Count == 0)
                {
                    await shell.ShowMessageAsync("还没有文案备份", "可以从这个菜单立即备份。");
                    return null;
                }
                var path = await shell.PickHistoryAsync(files, name + "备份", "恢复前会先保留当前文案。");
                return path == null ? null : File.ReadAllText(path);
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
                Add(group.Items, "备份 Markdown", async () =>
                {
                    if (!File.Exists(path))
                    {
                        await shell.ShowMessageAsync("找不到 Markdown 原稿", path);
                        return;
                    }
                    store.Snapshot(mod, note, slot, true, Read(), limit, path);
                    shell.Toast("已保留 Markdown 备份", "ok");
                });
                Add(group.Items, "恢复 Markdown 备份…", async () =>
                {
                    var current = Read();
                    var result = await PickBackup(true, slot, name);
                    if (result == null) return;
                    Save(current, result);
                    shell.Toast("已恢复 Markdown", "ok");
                });
                menu.Items.Add(group);
            }

            if (note) AddMarkdown(null, "Markdown · 更新说明");
            else
            {
                AddMarkdown(language, "Markdown · " + workspace.ActiveLanguageName);
                AddMarkdown(null, "Markdown · STS2 默认文案");
            }

            menu.Items.Add(new Separator());
            Add(menu.Items, "备份当前 BBCode", () =>
            {
                store.Snapshot(mod, note, language, false, BbCode(), limit);
                shell.Toast("已保留 BBCode 备份", "ok");
                return Task.CompletedTask;
            });
            Add(menu.Items, "恢复 BBCode 备份…", async () =>
            {
                var result = await PickBackup(false, language, "BBCode · " + label);
                if (result != null) await SetBbCode(result);
            });
            menu.IsOpen = true;
        }
    }
}
