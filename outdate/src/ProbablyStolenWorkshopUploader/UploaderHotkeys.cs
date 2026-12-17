using System;
using UnityEngine;

namespace ProbablyStolenWorkshopUploader
{
    [DefaultExecutionOrder(-10000)]
    public sealed class UploaderHotkeys : MonoBehaviour
    {
        private void Update()
        {
            if (!Input.GetKeyDown(KeyCode.F9)) return;
            var ui = Plugin.Host?.Ui;
            if (ui == null) return;
            try
            {
                ui.HandleHotkey(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
            }
            catch (Exception e)
            {
                Debug.LogError("[PS Workshop Uploader] F9 failed: " + e);
                ui.CloseUploaderWindows(true);
            }
        }
    }
}
