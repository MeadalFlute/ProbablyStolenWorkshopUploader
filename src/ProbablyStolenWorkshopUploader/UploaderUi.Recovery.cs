using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using static ProbablyStolenWorkshopUploader.Core.Text;

namespace ProbablyStolenWorkshopUploader
{
    internal sealed partial class UploaderUi
    {
        private bool closingWindows, uiFaulted;
        private int recoveryGeneration;

        private bool WindowVisible(string id)
        {
            var item = manager?.GetWindow(id);
            return item != null && item.IsAlive && item.root.activeInHierarchy;
        }

        private void SetWindowInteraction(string suffix, bool interactable)
        {
            var item = manager.GetWindow(WindowId + suffix);
            if (item == null || !item.IsAlive) return;
            var rootGroup = item.root.GetComponent<CanvasGroup>();
            if (rootGroup != null) rootGroup.interactable = true;
            var content = item.ContentRoot;
            var group = content.GetComponent<CanvasGroup>() ?? content.gameObject.AddComponent<CanvasGroup>();
            group.interactable = interactable;
        }

        internal void HandleHotkey(bool forceRecovery)
        {
            if (forceRecovery || uiFaulted || Open || AuxiliaryOpen || pickingCover)
                CloseUploaderWindows(true);
            else Reopen();
        }

        internal void SuspendAfterFault()
        {
            if (uiFaulted) return;
            uiFaulted = true;
            confirmed = false;
            Debug.LogWarning("[PS Workshop Uploader] UI updates suspended; press F9 to release uploader windows.");
        }

        private void LogUiState(string reason)
        {
            var visible = manager == null ? "" : string.Join(",", editingWindows.Where(s => WindowVisible(WindowId + s)));
            Debug.Log("[PS Workshop Uploader] " + reason + "; busy=" + host.Session.Busy +
                "; picker=" + pickingCover + "; auxiliary=[" + visible + "]; uiFault=" + uiFaulted);
        }

        internal void CloseUploaderWindows(bool emergency, bool mainAlreadyClosing = false)
        {
            if (closingWindows) return;
            closingWindows = true;
            recoveryGeneration++;
            try
            {
                if (emergency)
                    Attempt(() => LogUiState("F9 UI recovery"));
                var owned = new List<CustomUIWindow>();
                if (!mainAlreadyClosing && window != null) owned.Add(window);
                if (manager != null)
                    foreach (var id in editingWindows.Select(s => WindowId + s).Concat(new[] { WindowId }))
                        Attempt(() =>
                        {
                            if (mainAlreadyClosing && id == WindowId) return;
                            var item = manager.GetWindow(id);
                            if (item != null && !owned.Contains(item)) owned.Add(item);
                        });

                // Detach every callback before closing any window: settings close can rebuild the form.
                foreach (var item in owned) item.onClose = null;
                foreach (var item in owned)
                {
                    var root = item.root;
                    Attempt(() =>
                    {
                        var events = EventSystem.current;
                        var focus = events?.currentSelectedGameObject;
                        if (root != null && focus != null && focus.transform.IsChildOf(root.transform))
                            events.SetSelectedGameObject(null);
                    });
                    Attempt(() => { if (root != null) root.SetActive(false); });
                    Attempt(item.Close);
                    if (item.IsAlive)
                        Attempt(() => { UnityEngine.Object.Destroy(item.root); item.root = null; });
                }

                if (host.Tags != null) host.Tags.Changed = null;
                if (host.CommunityTags != null) host.CommunityTags.Changed = null;
                textInput = null;
                textWindow = null;
                editHistory = null;
                descriptionEdit = null;
                textLanguage = null;
                setTextPreview = null;
                settingsContent = null;
                settingsStatus = null;
                status = progress = bindingLabel = null;
                submitButton = completedButton = tagSummary = rulesButton = detailsButton = previewButton = null;
                body = null;
                editor = toolbar = null;
                window = null;
                workspaceLayouts.Clear();
                sectionAnchors.Clear();
                topNavigation = null;
                navigationGroup = null;
                review = confirmed = false;
                needsStatus = true;
                uiFaulted = false;
                Attempt(DestroyCover);
                // A live Steam upload owns this staging plan until its real callback completes.
                if (!host.Session.Busy) Attempt(DropPlan);
                Attempt(SaveDraft);
                if (emergency)
                    Attempt(() => host.Session.Message(T("上传器窗口已重置，按 F9 重新打开。", "Uploader windows reset. Press F9 to reopen.")));
            }
            finally { closingWindows = false; }
        }

        private static void Attempt(Action action)
        {
            try { action(); }
            catch (Exception e) { Debug.LogWarning("[PS Workshop Uploader] Window cleanup: " + e); }
        }
    }
}
