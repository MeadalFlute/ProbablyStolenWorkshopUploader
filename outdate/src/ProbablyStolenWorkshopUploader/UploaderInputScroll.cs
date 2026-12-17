using HarmonyLib;
using ProbablyStolenWorkshopUploader.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ProbablyStolenWorkshopUploader
{
    public sealed class UploaderInputScroll : MonoBehaviour
    {
        internal static bool Forward(TMP_InputField input, PointerEventData data)
        {
            if (input.lineType == TMP_InputField.LineType.SingleLine || input.textComponent == null ||
                input.textViewport == null) return false;
            var page = input.transform.parent?.GetComponentInParent<ScrollRect>();
            if (page == null || !page.isActiveAndEnabled) return false;
            float height = input.textComponent.preferredHeight;
            float viewport = input.textViewport.rect.height;
            var info = input.textComponent.textInfo;
            float position = 0;
            if (height > viewport + 0.5f && info != null && info.lineCount > 0)
                position = Mathf.Clamp01((info.lineInfo[0].ascender - input.textViewport.rect.yMax +
                    input.textComponent.rectTransform.anchoredPosition.y) / (height - viewport));
            if (!InputScrollPolicy.ForwardToPage(true, input.isFocused && info != null && info.lineCount > 0,
                height, viewport, position, data.scrollDelta.y))
                return false;
            page.OnScroll(data);
            return true;
        }
    }

    [HarmonyPatch(typeof(TMP_InputField), nameof(TMP_InputField.OnScroll))]
    internal static class UploaderInputScrollPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(TMP_InputField __instance, PointerEventData eventData) =>
            __instance.GetComponent<UploaderInputScroll>() == null || !UploaderInputScroll.Forward(__instance, eventData);
    }
}
