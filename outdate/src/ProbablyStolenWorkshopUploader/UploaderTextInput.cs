using System;
using HarmonyLib;
using ProbablyStolenWorkshopUploader.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ProbablyStolenWorkshopUploader
{
    public sealed class UploaderTextInput : MonoBehaviour
    {
        private TMP_InputField field;
        private EditHistory history;
        private bool restoring;
        private Action undo, redo;
        private Action<int, int> trackSelection;

        internal void Initialize(TMP_InputField input)
        {
            field = input;
            history = new EditHistory(input.text);
            field.onValueChanged.AddListener(Changed);
        }
        internal void UseHistory(Action undoAction, Action redoAction, Action<int, int> selection)
        {
            undo = undoAction;
            redo = redoAction;
            trackSelection = selection;
        }
        private void Changed(string value)
        {
            if (!restoring && undo == null)
                history.Record(value, anchor: field.selectionStringAnchorPosition, focus: field.selectionStringFocusPosition);
        }
        internal void BeforeKey(Event evt)
        {
            if (field == null || !field.isFocused || !field.IsInteractable() || field.readOnly ||
                !string.IsNullOrEmpty(Input.compositionString)) return;
            CaptureSelection();
            if (!evt.control || evt.alt || evt.keyCode != KeyCode.Z && evt.keyCode != KeyCode.Y) return;
            bool forward = evt.keyCode == KeyCode.Y || evt.shift;
            if (undo != null) { if (forward) redo?.Invoke(); else undo(); }
            else Restore(forward);
            // Let TMP finish its normal label update without inserting a control character.
            evt.keyCode = KeyCode.None;
            evt.character = '\0';
        }
        private void CaptureSelection()
        {
            int anchor = field.selectionStringAnchorPosition, focus = field.selectionStringFocusPosition;
            if (undo != null) { trackSelection?.Invoke(anchor, focus); return; }
            // Template selectors and file pickers can replace text without raising onValueChanged.
            if (history.Value != field.text) history = new EditHistory(field.text);
            history.TrackSelection(anchor, focus);
        }
        private void Restore(bool forward)
        {
            if (forward ? !history.CanRedo : !history.CanUndo) return;
            var value = forward ? history.Redo() : history.Undo();
            restoring = true;
            try
            {
                SetTextAndSelection(field, value, history.Anchor, history.Focus, false);
                field.onValueChanged.Invoke(field.text);
            }
            finally { restoring = false; }
        }
        internal static void SetTextAndSelection(TMP_InputField input, string value, int anchor, int focus, bool notify)
        {
            if (notify) input.text = value;
            else input.SetTextWithoutNotify(value);
            input.ForceLabelUpdate();
            input.textComponent?.ForceMeshUpdate();
            input.selectionStringAnchorPosition = TextEdit.ClampPosition(input.text, anchor);
            input.selectionStringFocusPosition = TextEdit.ClampPosition(input.text, focus);
            input.Rebuild(CanvasUpdate.LatePreRender);
        }
        internal static void Focus(TMP_InputField input)
        {
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(input.gameObject);
            input.ActivateInputField();
        }
        private void OnDestroy()
        {
            if (field != null) field.onValueChanged.RemoveListener(Changed);
            undo = redo = null;
            trackSelection = null;
        }
    }

    [HarmonyPatch(typeof(TMP_InputField), "KeyPressed")]
    internal static class UploaderTextKeyPatch
    {
        [HarmonyPrefix]
        private static void Prefix(TMP_InputField __instance, Event evt) =>
            __instance.GetComponent<UploaderTextInput>()?.BeforeKey(evt);
    }

    [HarmonyPatch(typeof(TMP_InputField), "Append", new[] { typeof(string) })]
    internal static class UploaderTextPastePatch
    {
        [HarmonyPrefix]
        private static void Prefix(TMP_InputField __instance, ref string input)
        {
            if (__instance.GetComponent<UploaderTextInput>() != null)
                input = TextEdit.NormalizeNewlines(input);
        }
    }
}
