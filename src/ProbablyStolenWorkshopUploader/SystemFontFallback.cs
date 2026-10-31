using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ProbablyStolenWorkshopUploader
{
    /// <summary>
    /// 游戏自带的 TMP 字体（NotoSansSC）不含韩文字形，语言下拉里的「한국어」会显示成方块。
    /// 这里用系统字体（Malgun Gothic 等）建一个动态字体资源，挂到回退表上。
    /// 如果系统字体也无法通过 TMP 光栅化，界面会退回到「韩语 / Korean」，至少不出现方块。
    /// </summary>
    internal static class SystemFontFallback
    {
        private static bool _done;
        private static TMP_FontAsset _asset;

        /// <summary>系统字体是否真的能渲染韩文；供语言名称显示使用。</summary>
        internal static bool CanRenderHangul { get; private set; }

        internal static void Ensure()
        {
            if (_done) return;
            _done = true;
            try
            {
                var font = CreateFont();
                if (font == null)
                {
                    Debug.LogWarning("[PS Workshop Uploader] no Korean-capable system font found; using translated language labels.");
                    return;
                }

                _asset = TMP_FontAsset.CreateFontAsset(font);
                if (_asset == null)
                {
                    Debug.LogWarning("[PS Workshop Uploader] could not build a TMP font asset from " + font.name);
                    return;
                }
                _asset.name = "PSUploader_SystemFontFallback";

                // 动态资源预先灌入字形，同时确认 TMP 真的能光栅化系统字体
                try
                {
                    bool ok = _asset.TryAddCharacters("한국어", out string missing, true);
                    CanRenderHangul = ok || string.IsNullOrEmpty(missing) || _asset.HasCharacters("한국어");
                    Debug.Log($"[PS Workshop Uploader] system font '{font.name}' hangul={CanRenderHangul}" +
                              (string.IsNullOrEmpty(missing) ? "" : $", missing='{missing}'"));
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[PS Workshop Uploader] hangul glyph probe failed: " + e.Message);
                }

                AttachToLoaded();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PS Workshop Uploader] font fallback failed: " + e);
            }
        }

        /// <summary>挂到所有已加载的 TMP 字体资源；UI 字体可能晚于启动加载，可重复调用。</summary>
        internal static void AttachToLoaded()
        {
            if (_asset == null) return;
            int added = 0;
            try { added += Attach(TMP_Settings.fallbackFontAssets); } catch { }
            try
            {
                var def = TMP_Settings.defaultFontAsset;
                if (def != null) added += Attach(def.fallbackFontAssetTable);
            }
            catch { }
            try
            {
                foreach (var candidate in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                {
                    if (candidate == null || ReferenceEquals(candidate, _asset)) continue;
                    added += Attach(candidate.fallbackFontAssetTable);
                }
            }
            catch { }
            if (added > 0) Debug.Log($"[PS Workshop Uploader] fallback attached to {added} font list(s).");
        }

        private static int Attach(List<TMP_FontAsset> list)
        {
            if (list == null) return 0;
            if (list.Contains(_asset)) return 0;
            list.Add(_asset);
            return 1;
        }

        private static Font CreateFont()
        {
            var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var name in Font.GetOSInstalledFontNames() ?? new string[0])
                    if (!string.IsNullOrEmpty(name)) installed.Add(name);
            }
            catch { }

            foreach (var name in new[] { "Malgun Gothic", "Gulim", "Dotum", "Batang", "MS Gothic", "Arial Unicode MS" })
            {
                if (installed.Count > 0 && !installed.Contains(name)) continue;
                var font = TryCreate(name);
                if (font != null) return font;
            }

            foreach (var name in installed)
            {
                if (name.IndexOf("malgun", StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf("gulim", StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf("batang", StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf("dotum", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var font = TryCreate(name);
                if (font != null) return font;
            }
            return null;
        }

        private static Font TryCreate(string name)
        {
            try
            {
                var font = Font.CreateDynamicFontFromOSFont(name, 32);
                return font != null ? font : null;
            }
            catch { return null; }
        }
    }
}
