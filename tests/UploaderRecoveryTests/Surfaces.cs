using System.Reflection;

// These doubles exercise the actual recovery/hotkey sources without running Unity or Steam.
namespace UnityEngine
{
    public class Object
    {
        public bool Destroyed;
        public static void Destroy(Object item) { if (item != null) item.Destroyed = true; }
    }
    public class MonoBehaviour { }
    public sealed class DefaultExecutionOrder(int value) : Attribute { public int Value = value; }
    public enum KeyCode { F9, LeftShift, RightShift }
    public static class Input
    {
        public static readonly HashSet<KeyCode> Keys = new();
        public static bool GetKeyDown(KeyCode key) => Keys.Contains(key);
        public static bool GetKey(KeyCode key) => Keys.Contains(key);
    }
    public class Transform
    {
        public GameObject gameObject;
        public Transform parent;
        public bool IsChildOf(Transform other) => this == other || parent?.IsChildOf(other) == true;
    }
    public class RectTransform : Transform
    {
        public T GetComponent<T>() where T : class => gameObject.GetComponent<T>();
    }
    public class GameObject : Object
    {
        public readonly RectTransform transform;
        public bool activeSelf = true;
        public bool activeInHierarchy => activeSelf && (transform.parent?.gameObject.activeInHierarchy ?? true);
        private readonly Dictionary<Type, object> components = new();
        public GameObject() { transform = new RectTransform { gameObject = this }; }
        public void SetActive(bool value) => activeSelf = value;
        public T GetComponent<T>() where T : class => components.GetValueOrDefault(typeof(T)) as T;
        public T AddComponent<T>() where T : new()
        {
            var component = new T();
            components[typeof(T)] = component;
            return component;
        }
    }
    public class CanvasGroup { public bool interactable = true; }
    public static class Debug
    {
        public static readonly List<string> Logs = new();
        public static void Log(object text) => Logs.Add(text.ToString());
        public static void LogWarning(object text) => Log(text);
        public static void LogError(object text) => Log(text);
    }
}
namespace UnityEngine.EventSystems
{
    public class EventSystem
    {
        public static EventSystem current;
        public UnityEngine.GameObject currentSelectedGameObject;
        public void SetSelectedGameObject(UnityEngine.GameObject value) => currentSelectedGameObject = value;
    }
}
public sealed class CustomUIWindow
{
    public string id;
    public UnityEngine.GameObject root = new(), content = new();
    public Action onClose;
    public CustomUIManager Owner;
    public bool FailClose;
    public bool IsAlive => root != null && !root.Destroyed;
    public UnityEngine.RectTransform ContentRoot => content.transform;
    public void Close()
    {
        if (FailClose) throw new IOException("Window close failed");
        Owner?.Remove(id);
        onClose?.Invoke();
        UnityEngine.Object.Destroy(root);
        root = null;
    }
}
public sealed class CustomUIManager
{
    public readonly Dictionary<string, CustomUIWindow> Windows = new();
    public CustomUIWindow GetWindow(string id) => Windows.GetValueOrDefault(id);
    public void Remove(string id) => Windows.Remove(id);
    public CustomUIWindow Add(string id)
    {
        var window = new CustomUIWindow { id = id, Owner = this };
        window.content.transform.parent = window.root.transform;
        Windows.Add(id, window);
        return window;
    }
}
namespace ProbablyStolenWorkshopUploader.Core
{
    internal static class Text
    {
        internal static string T(string chinese, string english) => english;
    }
}
namespace ProbablyStolenWorkshopUploader
{
    public static class Plugin { internal static UploaderHost Host; }
    internal class SessionDouble
    {
        internal bool Busy;
        internal string Status;
        internal void Message(string value) => Status = value;
    }
    internal class TagDouble { internal Action Changed; }
    internal class UploaderHost
    {
        internal UploaderUi Ui;
        internal readonly SessionDouble Session = new();
        internal readonly TagDouble Tags = new(), CommunityTags = new();
    }
    internal sealed partial class UploaderUi
    {
        internal const string WindowId = "ps_workshop_uploader";
        internal readonly UploaderHost host;
        internal readonly CustomUIManager manager = new();
        internal CustomUIWindow window;
        internal readonly string[] editingWindows = { "_text", "_rules", "_tags", "_insert", "_settings", "_unbind",
            "_templates", "_replace", "_template_delete", "_sync" };
        internal bool pickingCover, review, confirmed = true, needsStatus;
        private object textInput, textWindow, editHistory, settingsContent, settingsStatus,
            status, progress, bindingLabel, submitButton, completedButton, tagSummary, rulesButton,
            detailsButton, previewButton, body, editor, toolbar, descriptionEdit, textLanguage, topNavigation, navigationGroup;
        private readonly Dictionary<string, object> workspaceLayouts = new(), sectionAnchors = new();
        private Action<bool> setTextPreview;
        internal bool FailSave, FailReopen;
        internal int Drops, Saves, Reopens, CoverClears;
        internal int Generation => recoveryGeneration;
        internal bool Faulted => uiFaulted;
        private bool Open => window != null && window.IsAlive && window.root.activeInHierarchy;
        private bool AuxiliaryOpen => editingWindows.Any(s => WindowVisible(WindowId + s));
        internal UploaderUi()
        {
            host = new UploaderHost { Ui = this };
            Plugin.Host = host;
        }
        internal CustomUIWindow AddMain() => window = manager.Add(WindowId);
        internal CustomUIWindow AddChild(string suffix) => manager.Add(WindowId + suffix);
        internal bool Visible(string suffix) => WindowVisible(WindowId + suffix);
        internal void Lock(string suffix, bool enabled) => SetWindowInteraction(suffix, enabled);
        private void DestroyCover() => CoverClears++;
        private void DropPlan() => Drops++;
        private void SaveDraft()
        {
            if (FailSave) throw new IOException("Draft save failed");
            if (!host.Session.Busy) Saves++;
        }
        private void Reopen()
        {
            if (FailReopen) throw new InvalidOperationException("UI creation failed");
            Reopens++;
            AddMain();
        }
        internal static void PressF9(bool shift = false)
        {
            UnityEngine.Input.Keys.Clear();
            UnityEngine.Input.Keys.Add(UnityEngine.KeyCode.F9);
            if (shift) UnityEngine.Input.Keys.Add(UnityEngine.KeyCode.LeftShift);
            var update = typeof(UploaderHotkeys).GetMethod("Update", BindingFlags.NonPublic | BindingFlags.Instance);
            try { update.Invoke(new UploaderHotkeys(), null); }
            catch (TargetInvocationException e) { throw e.InnerException; }
        }
    }
}
