using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolenWorkshopUploader.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static ProbablyStolenWorkshopUploader.Core.Text;

namespace ProbablyStolenWorkshopUploader
{
    internal sealed partial class UploaderUi
    {
        private void OpenTags() => Run(() =>
        {
            if (selected == null || host.Session.Busy) return;
            var draft = metadata;
            var chosen = new HashSet<string>(draft.TagList, StringComparer.OrdinalIgnoreCase);
            var locale = host.English ? "english" : "schinese";
            host.Tags.LoadCache(locale);
            host.CommunityTags.LoadCache(locale);
            var b = Dialog("_tags", T("Steam 标签", "Steam tags"), 940, 700);
            Action rebuild = null;
            int page = 0;
            var view = TagView.All;
            string search = "";
            b.BeginColumn(6);
            ShadeFixedRegion(b.CurrentContainer);
            b.BeginRow(8);
            AddTextField(b, "", value => { search = value; page = 0; rebuild?.Invoke(); }, 36);
            if (b.Last.input?.placeholder is TMP_Text placeholder) placeholder.text = T("搜索标签", "Search tags");
            b.AddDropdown(new[] { T("全部标签", "All tags"), T("官方标签", "Official tags"),
                T("玩家标签", "Community tags"), T("已选标签", "Selected tags") }, 0,
                value => { view = (TagView)value; page = 0; rebuild?.Invoke(); });
            Size(b.Last, 180, 36);
            b.End();
            b.BeginRow(8);
            b.AddButton(T("从 Steam 刷新", "Refresh from Steam"), () =>
            {
                if (!host.Tags.Loading) host.StartCoroutine(host.Tags.Refresh(locale));
                host.CommunityTags.LoadMore(locale, true);
            });
            Size(b.Last, 190, 36);
            b.AddButton(T("继续获取玩家标签", "Load more community tags"),
                () => host.CommunityTags.LoadMore(locale));
            var more = b.Last;
            Size(more, 240, 36);
            b.AddFlexibleSpace();
            b.AddLabel("");
            var selectedCount = b.Last;
            Size(selectedCount, 170, 36);
            b.End();
            b.AddLabel("");
            var state = b.Last;
            Size(state, -1, 62);
            if (state.text != null)
            {
                state.text.richText = false;
                state.text.alignment = TextAlignmentOptions.TopLeft;
            }
            b.End();
            b.BeginScrollFlexible(90);
            var list = b.CurrentContainer;
            var scroll = list.GetComponentInParent<ScrollRect>();
            b.End();
            b.BeginColumn(6);
            ShadeFixedRegion(b.CurrentContainer);
            b.BeginRow(8);
            Tool(b, "previous", T("上一页", "Previous page"), () => { page--; rebuild?.Invoke(); });
            var previous = b.Last;
            b.AddLabel("");
            var pageLabel = b.Last;
            Size(pageLabel, 200, 36);
            Tool(b, "next", T("下一页", "Next page"), () => { page++; rebuild?.Invoke(); });
            var next = b.Last;
            b.AddFlexibleSpace();
            b.AddButton(T("清空选择", "Clear selection"), () => { chosen.Clear(); rebuild?.Invoke(); });
            Size(b.Last, 150, 36);
            b.End();
            b.BeginRow(10);
            b.AddButton(T("应用", "Apply"), () => Run(() =>
            {
                if (host.Session.Busy) return;
                if (chosen.Count > 100) throw new InvalidOperationException(T("最多选择 100 个标签。", "Select at most 100 tags."));
                draft.Tags = string.Join(", ", chosen.OrderBy(t => t, StringComparer.OrdinalIgnoreCase));
                if (metadata == draft)
                {
                    Dirty();
                    if (tagSummary != null && tagSummary.IsAlive) tagSummary.SetString(draft.Tags);
                    SaveDraftChecked();
                }
                manager.CloseWindow(WindowId + "_tags");
            }));
            Size(b.Last, 150, 38);
            b.AddButton(T("取消", "Cancel"), () => manager.CloseWindow(WindowId + "_tags"));
            Size(b.Last, 150, 38);
            b.End();
            b.End();

            rebuild = () =>
            {
                if (list == null || !b.Handle.IsAlive) return;
                var values = TagChoices.Filter(host.Tags.Tags, host.CommunityTags.Tags, chosen, view, search);
                var visible = TagChoices.Page(values, ref page);
                CustomUIBuilder.ClearContainer(list);
                var rows = new CustomUIBuilder(manager, b.Handle, list);
                if (visible.Count == 0)
                {
                    var empty = search.Length != 0 ? T("没有匹配的标签", "No matching tags") :
                        view == TagView.Selected ? T("尚未选择标签", "No tags selected") :
                        view == TagView.Community ? T("暂无玩家标签", "No community tags available") :
                        T("暂无标签", "No tags available");
                    Plain(rows, empty, 44);
                }
                else
                {
                    float width = Mathf.Max(160, b.Handle.Rect.rect.width - 64);
                    int columns = Mathf.Clamp(Mathf.FloorToInt((width + 8) / 190), 1, 4);
                    // Only this page is instantiated; rows stay at the top when the catalog is small.
                    for (int start = 0; start < visible.Count; start += columns)
                    {
                        rows.BeginRow(8);
                        for (int column = 0; column < columns; column++)
                        {
                            int index = start + column;
                            if (index >= visible.Count)
                            {
                                rows.BeginColumn(0);
                                Layout(rows.CurrentContainer, -1, 54, 1, 0);
                                rows.End();
                                continue;
                            }
                            var tag = visible[index];
                            bool on = chosen.Contains(tag.Name);
                            rows.AddButton(tag.Label, () =>
                            {
                                if (!chosen.Remove(tag.Name))
                                {
                                    if (chosen.Count >= 100)
                                    { host.Session.Message(T("最多选择 100 个标签。", "Select at most 100 tags.")); return; }
                                    chosen.Add(tag.Name);
                                }
                                rebuild();
                            });
                            var cell = rows.Last;
                            Size(cell, -1, 54);
                            FitTagButton(cell, on);
                            var source = tag.Official ? T("官方标签", "Official tag") :
                                tag.Community ? T("玩家标签", "Community tag") : T("自定义标签", "Custom tag");
                            cell.SetTooltip(tag.Name + "\n" + source +
                                (tag.Uses > 0 ? "\n" + T("已读取的条目中使用次数：", "Uses in scanned items: ") + tag.Uses : ""));
                        }
                        rows.End();
                    }
                }
                state.SetText(host.Tags.Status + "\n" + host.CommunityTags.Status);
                selectedCount.SetText(T("已选 ", "Selected ") + chosen.Count + " / 100");
                pageLabel.SetText((page + 1) + " / " + TagChoices.PageCount(values.Count) +
                    "  ·  " + values.Count + T(" 个标签", " tags"));
                previous.SetInteractable(page > 0);
                next.SetInteractable(page + 1 < TagChoices.PageCount(values.Count));
                more.SetInteractable(!host.CommunityTags.Loading && host.CommunityTags.CanLoadMore);
                ApplyFont(b.Handle.root);
                CustomUIBuilder.RebuildLayout(b.Handle.Rect);
                if (scroll != null) scroll.verticalNormalizedPosition = 1;
            };
            host.Tags.Changed = rebuild;
            host.CommunityTags.Changed = rebuild;
            b.OnClose(() => { host.Tags.Changed = null; host.CommunityTags.Changed = null; });
            b.Show();
            rebuild();
            if (!host.Tags.Loading) host.StartCoroutine(host.Tags.Refresh(locale));
            if (!host.CommunityTags.Loading) host.CommunityTags.LoadMore(locale);
        });

        private void FitTagButton(CustomUIElement cell, bool selected)
        {
            if (cell.text != null)
            {
                var rect = cell.text.rectTransform;
                // The game's button prefab leaves large insets intended for full-width commands.
                rect.SetParent(cell.button != null ? cell.button.transform : cell.root.transform, false);
                var layout = rect.GetComponent<LayoutElement>() ?? rect.gameObject.AddComponent<LayoutElement>();
                layout.ignoreLayout = true;
                var fitter = rect.GetComponent<ContentSizeFitter>();
                if (fitter != null) fitter.enabled = false;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = new Vector2(30, 4);
                rect.offsetMax = new Vector2(-6, -4);
                cell.text.margin = Vector4.zero;
                cell.text.richText = false;
                cell.text.alignment = TextAlignmentOptions.MidlineLeft;
                cell.text.fontSizeMax = 18;
                cell.text.fontSizeMin = 13;
            }
            if (selected)
            {
                var check = AddButtonImage(cell, icons.Get("check"));
                var rect = (RectTransform)check.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(0, .5f);
                rect.anchoredPosition = new Vector2(15, 0);
                rect.sizeDelta = new Vector2(18, 18);
                check.color = new Color(.25f, .75f, .5f, 1);
            }
        }
    }
}
