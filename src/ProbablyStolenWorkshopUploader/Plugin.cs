using System;
using System.IO;
using System.Collections.Generic;
using HarmonyLib;
using ProbablyStolenWorkshopUploader.Core;
using UnityEngine;
using UnityEngine.UI;
using Text = ProbablyStolenWorkshopUploader.Core.Text;

namespace ProbablyStolenWorkshopUploader
{
    public sealed class Plugin : IMod
    {
        internal const string Id = "probablystolen.workshop.uploader";
        internal static UploaderHost Host;
        public void Init(ModManifest manifest) { }
        public void OnEnable()
        {
            if (Host != null) return;
            var root = new GameObject("ProbablyStolenWorkshopUploader");
            UnityEngine.Object.DontDestroyOnLoad(root);
            Host = root.AddComponent<UploaderHost>();
            root.AddComponent<UploaderHotkeys>();
            Debug.Log("[PS Workshop Uploader] " + typeof(Plugin).Assembly.GetName().Version.ToString(3) +
                " enabled; open from the Mods panel or F9. F9 also releases uploader windows.");
        }
        public void OnDisable()
        {
            if (Host != null) UnityEngine.Object.Destroy(Host.gameObject);
            Host = null;
        }
    }

    public sealed class UploaderHost : MonoBehaviour
    {
        internal SteamBackend Steam;
        internal UploadSession Session;
        internal UploaderUi Ui;
        internal SteamTagService Tags;
        internal CommunityTagService CommunityTags;
        internal TemplateStore Templates;
        internal UiPreferences Preferences = new UiPreferences();
        internal string PreferencesError;
        internal string DataRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ProbablyStolenWorkshopUploader");
        internal readonly Queue<Action> MainThreadActions = new Queue<Action>();
        internal readonly ProjectStore Store = new ProjectStore();
        internal string ModsRoot => Path.Combine(Path.GetDirectoryName(Application.dataPath), "Mods");
        internal string StagingRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ProbablyStolenWorkshopUploader", "staging");
        internal bool English;
        private string settingsPath;
        private readonly Dictionary<string, string> updateErrors = new Dictionary<string, string>();
        private void Awake()
        {
            settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ProbablyStolenWorkshopUploader", "language.txt");
            try { English = File.Exists(settingsPath) && File.ReadAllText(settingsPath).Trim() == "en"; }
            catch (Exception e) { Debug.LogWarning("[PS Workshop Uploader] " + e.Message); }
            Text.Chinese = !English;
            SystemFontFallback.Ensure();
            try { Preferences = UiPreferences.Load(DataRoot); }
            catch (Exception e)
            {
                PreferencesError = e.Message;
                Debug.LogWarning("[PS Workshop Uploader] UI preferences: " + e.Message);
            }
            Templates = new TemplateStore(DataRoot);
            Steam = new SteamBackend();
            Session = new UploadSession(Steam, Store);
            Ui = new UploaderUi(this);
            Tags = new SteamTagService(Path.GetDirectoryName(settingsPath));
            Tags.LoadCache(English ? "english" : "schinese");
            CommunityTags = new CommunityTagService(Path.GetDirectoryName(settingsPath));
            CommunityTags.LoadCache(English ? "english" : "schinese");
            ModConfig.For(Plugin.Id).Define("InterfaceEnglish", English, "Workshop Uploader",
                () => Text.T("界面语言", "Interface language"));
        }
        private void Update()
        {
            UpdatePart("Steam", () => Steam.Tick());
            UpdatePart("Community tags", () => CommunityTags.Tick());
            // A callback that enqueues more work cannot monopolize the next input frame.
            int count;
            lock (MainThreadActions) count = Math.Min(32, MainThreadActions.Count);
            for (int i = 0; i < count; i++)
            {
                Action action;
                lock (MainThreadActions)
                {
                    if (MainThreadActions.Count == 0) break;
                    action = MainThreadActions.Dequeue();
                }
                UpdatePart("Dispatch", action);
            }
            UpdatePart("UI", () => Ui.Tick());
        }
        private void UpdatePart(string part, Action action)
        {
            try { action(); }
            catch (Exception e)
            {
                var error = e.ToString();
                if (!updateErrors.TryGetValue(part, out var previous) || previous != error)
                {
                    updateErrors[part] = error;
                    Debug.LogError("[PS Workshop Uploader] " + part + " update failed: " + error);
                }
                if (part == "UI") Ui?.SuspendAfterFault();
            }
        }
        internal void SetLanguage()
        {
            English = !English;
            Text.Chinese = !English;
            try
            {
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
                File.WriteAllText(settingsPath, English ? "en" : "zh");
            }
            catch (Exception e) { Session.Message(e.Message); }
            Tags.LoadCache(English ? "english" : "schinese");
            CommunityTags.LoadCache(English ? "english" : "schinese");
            Ui.Reopen();
        }
        internal void Dispatch(Action action) { lock (MainThreadActions) MainThreadActions.Enqueue(action); }
        internal void SavePreferences(UiPreferences value)
        {
            if (PreferencesError != null)
                throw new InvalidOperationException(Text.T("请先修复配置目录中的 ui.xml：", "Repair ui.xml in the data folder first: ") + PreferencesError);
            value.Save(DataRoot);
            Preferences = value;
        }
        private void OnDestroy()
        {
            Ui?.Dispose();
            Steam?.Dispose();
            Tags?.Dispose();
            CommunityTags?.Dispose();
        }
    }

    [HarmonyPatch(typeof(ModUIManager), nameof(ModUIManager.OpenPanel))]
    internal static class ModsPanelEntry
    {
        [HarmonyPostfix]
        private static void Postfix(ModUIManager __instance)
        {
            if (Plugin.Host == null || CustomUIManager.Instance == null || __instance.content == null) return;
            try
            {
                var content = __instance.content.transform as RectTransform;
                if (content.Find("ps_workshop_uploader_entry") != null) return;
                var builder = CustomUIManager.Instance.BuildInto(content, true, "ps_workshop_uploader_entry");
                builder.AddButton(Text.T("创意工坊上传器", "Workshop Uploader"), () => Plugin.Host?.Ui.Toggle());
                builder.Last.root.name = "ps_workshop_uploader_entry";
                builder.Last.SetPreferredSize(-1, 38).SetFlexible(1, 0);
                if (builder.Last.text != null)
                {
                    builder.Last.text.enableAutoSizing = true;
                    builder.Last.text.fontSizeMin = 14;
                    builder.Last.text.fontSizeMax = 22;
                }
            }
            catch (Exception e) { Debug.LogError("[PS Workshop Uploader] Mod panel entry: " + e); }
        }
    }

    [HarmonyPatch(typeof(ModConfigWindow), nameof(ModConfigWindow.Open))]
    internal static class UploaderSettingsEntry
    {
        [HarmonyPrefix]
        private static bool Prefix(LoadedMod mod, ref CustomUIWindow __result)
        {
            if (mod?.Manifest.ID != Plugin.Id || Plugin.Host == null) return true;
            __result = Plugin.Host.Ui.OpenSettings();
            return false;
        }
    }
}
