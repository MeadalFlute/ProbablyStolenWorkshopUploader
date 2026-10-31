using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolenWorkshopUploader.Core;
using UnityEngine;
using UnityEngine.UI;
using static ProbablyStolenWorkshopUploader.Core.Text;

namespace ProbablyStolenWorkshopUploader
{
    internal sealed partial class UploaderUi
    {
        private sealed class WorkspaceLayout
        {
            internal Vector2 WindowedSize, WindowedPosition;
            internal bool Fullscreen;
        }
        private readonly Dictionary<CustomUIWindow, WorkspaceLayout> workspaceLayouts =
            new Dictionary<CustomUIWindow, WorkspaceLayout>();
        private readonly Dictionary<string, RectTransform> sectionAnchors = new Dictionary<string, RectTransform>();
        private RectTransform topNavigation;
        private CanvasGroup navigationGroup;
        private const string FixedShadeName = "ps_uploader_fixed_shade";

        private void ConfigureWorkspace(CustomUIWindow item, float width, float height)
        {
            foreach (var old in workspaceLayouts.Keys.Where(w => !w.IsAlive).ToArray()) workspaceLayouts.Remove(old);
            workspaceLayouts[item] = new WorkspaceLayout { WindowedSize = new Vector2(width, height) };
            ApplyWorkspaceLayout(item, workspaceLayouts[item]);
        }
        private void ApplyWorkspaceLayout(CustomUIWindow item, WorkspaceLayout layout)
        {
            if (!item.IsAlive || !(item.Rect.parent is RectTransform parent) || parent.rect.width <= 0 || parent.rect.height <= 0) return;
            bool fullscreen = host.Preferences.Fullscreen;
            if (!layout.Fullscreen)
            {
                layout.WindowedSize = item.Rect.rect.size;
                layout.WindowedPosition = item.Rect.anchoredPosition;
            }
            var size = fullscreen ? parent.rect.size : new Vector2(
                Mathf.Min(layout.WindowedSize.x, Mathf.Max(1, parent.rect.width - 32)),
                Mathf.Min(layout.WindowedSize.y, Mathf.Max(1, parent.rect.height - 32)));
            item.SetSize(size.x, size.y);
            var limit = (parent.rect.size - size) * .5f;
            item.SetPosition(fullscreen ? Vector2.zero : new Vector2(
                Mathf.Clamp(layout.WindowedPosition.x, -limit.x, limit.x),
                Mathf.Clamp(layout.WindowedPosition.y, -limit.y, limit.y)));
            new CustomUIBuilder(manager, item).SetDraggable(!fullscreen);
            var fallbackDrag = item.root.GetComponent<UIDragHandler>();
            if (fallbackDrag != null) fallbackDrag.enabled = !fullscreen;
            layout.Fullscreen = fullscreen;
        }
        private void RefreshFullscreenBounds()
        {
            foreach (var pair in workspaceLayouts)
                if (pair.Key.IsAlive && pair.Value.Fullscreen && pair.Key.Rect.parent is RectTransform parent &&
                    parent.rect.width > 0 && parent.rect.height > 0 && pair.Key.Rect.rect.size != parent.rect.size)
                    ApplyWorkspaceLayout(pair.Key, pair.Value);
        }
        private void SetAppearance(Action<UiPreferences> change) => Run(() =>
        {
            var next = host.Preferences.Copy();
            change(next);
            host.SavePreferences(next);
            ApplyAppearance();
        });
        private void ApplyAppearance()
        {
            foreach (var pair in workspaceLayouts)
            {
                if (!pair.Key.IsAlive) continue;
                ApplyWorkspaceLayout(pair.Key, pair.Value);
                foreach (var image in pair.Key.root.GetComponentsInChildren<Image>(true))
                    if (image.name == FixedShadeName) image.color = ShadeColor;
                CustomUIBuilder.RebuildLayout(pair.Key.Rect);
            }
            if (topNavigation != null) topNavigation.gameObject.SetActive(host.Preferences.TopNavigation);
            if (Open) CustomUIBuilder.RebuildLayout(window.Rect);
        }
        private Color ShadeColor => new Color(0, 0, 0, host.Preferences.ShadeFixed ? .28f : 0);
        private void ShadeFixedRegion(RectTransform region)
        {
            var root = new GameObject(FixedShadeName, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            root.transform.SetParent(region, false);
            root.transform.SetAsFirstSibling();
            root.GetComponent<LayoutElement>().ignoreLayout = true;
            var rect = (RectTransform)root.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(-5, -3);
            rect.offsetMax = new Vector2(5, 3);
            var image = root.GetComponent<Image>();
            image.raycastTarget = false;
            image.color = ShadeColor;
        }
        private void BuildNavigation(CustomUIBuilder b)
        {
            b.BeginRow(6);
            topNavigation = b.CurrentContainer;
            navigationGroup = topNavigation.gameObject.AddComponent<CanvasGroup>();
            b.AddButton(T("发布信息", "Details"), () => JumpToSection("details"));
            Size(b.Last, 150, 34);
            b.AddButton(T("标签与封面", "Tags & cover"), () => JumpToSection("tags"));
            Size(b.Last, 160, 34);
            b.AddButton(T("更新说明", "Change note"), () => JumpToSection("changes"));
            Size(b.Last, 150, 34);
            b.AddFlexibleSpace();
            b.AddButton(T("上传预览", "Upload preview"), Preview);
            Size(b.Last, 160, 34);
            b.End();
            topNavigation.gameObject.SetActive(host.Preferences.TopNavigation);
        }
        private void JumpToSection(string section) => Run(() =>
        {
            if (host.Session.Busy || metadata == null) return;
            if (review) ShowPage(false);
            if (!sectionAnchors.TryGetValue(section, out var anchor) || anchor == null) return;
            var scroll = body.GetComponentInChildren<ScrollRect>();
            if (scroll == null) return;
            void Jump()
            {
                if (anchor == null || scroll == null || !scroll.isActiveAndEnabled) return;
                CustomUIBuilder.RebuildLayout(window.Rect);
                Canvas.ForceUpdateCanvases();
                var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.content, anchor);
                var viewport = scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;
                float hidden = scroll.content.rect.height - viewport.rect.height;
                scroll.StopMovement();
                scroll.verticalNormalizedPosition = hidden <= 0 ? 1 :
                    1 - Mathf.Clamp01((scroll.content.rect.yMax - bounds.max.y) / hidden);
            }
            Jump();
            host.Dispatch(Jump);
        });
        private void RebuildPreservingScroll()
        {
            var previous = body != null ? body.GetComponentInChildren<ScrollRect>() : null;
            float position = previous != null ? previous.verticalNormalizedPosition : 1;
            BuildBody();
            var scroll = body != null ? body.GetComponentInChildren<ScrollRect>() : null;
            if (scroll == null) return;
            void Restore()
            {
                if (scroll == null || !scroll.isActiveAndEnabled) return;
                CustomUIBuilder.RebuildLayout(window.Rect);
                scroll.StopMovement();
                scroll.verticalNormalizedPosition = position;
            }
            Restore();
            host.Dispatch(Restore);
        }
    }
}
