// Minimal surfaces exercise the shipped input adapter, not TMP layout or glyph rendering.
namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class)]
    public class HarmonyPatch : Attribute
    {
        public HarmonyPatch(Type type, string method, Type[] arguments = null) { }
    }
    public class HarmonyPrefix : Attribute { }
}
namespace UnityEngine
{
    public class GameObject
    {
        private readonly Dictionary<Type, object> components = new();
        public void Attach<T>(T value) => components[typeof(T)] = value;
        public T GetComponent<T>() where T : class => components.GetValueOrDefault(typeof(T)) as T;
    }
    public class MonoBehaviour { }
    public enum KeyCode { None, Z, Y, UpArrow, DownArrow, V, A, Backspace }
    public class Event
    {
        public bool control, alt, shift;
        public KeyCode keyCode;
        public char character;
    }
    public static class Input { public static string compositionString = ""; }
}
namespace UnityEngine.UI
{
    public enum CanvasUpdate { LatePreRender }
}
namespace UnityEngine.EventSystems
{
    public class EventSystem
    {
        public static EventSystem current = new();
        public UnityEngine.GameObject Selected;
        public void SetSelectedGameObject(UnityEngine.GameObject value) => Selected = value;
    }
}
namespace TMPro
{
    public class TMP_Text
    {
        public int MeshUpdates;
        public void ForceMeshUpdate() => MeshUpdates++;
    }
    public class StringEvent
    {
        private readonly List<Action<string>> handlers = new();
        public int ListenerCount => handlers.Count;
        public void AddListener(Action<string> handler) => handlers.Add(handler);
        public void RemoveListener(Action<string> handler) => handlers.Remove(handler);
        public void Invoke(string value) { foreach (var handler in handlers.ToArray()) handler(value); }
    }
    public class TMP_InputField
    {
        public readonly UnityEngine.GameObject gameObject = new();
        public readonly StringEvent onValueChanged = new();
        public readonly TMP_Text textComponent = new();
        private string value = "";
        public string text
        {
            get => value;
            set
            {
                if (this.value == value) return;
                this.value = value;
                onValueChanged.Invoke(value);
            }
        }
        public int selectionStringAnchorPosition, selectionStringFocusPosition;
        public bool isFocused = true, Interactable = true, readOnly;
        public int LabelUpdates, CaretUpdates, Activations;
        public T GetComponent<T>() where T : class => gameObject.GetComponent<T>();
        public bool IsInteractable() => Interactable;
        public void SetTextWithoutNotify(string text) => value = text;
        public void ForceLabelUpdate() => LabelUpdates++;
        public void Rebuild(UnityEngine.UI.CanvasUpdate _) => CaretUpdates++;
        public void ActivateInputField() { isFocused = true; Activations++; }
    }
}
namespace ProbablyStolenWorkshopUploader.Core
{
    internal static class Text
    {
        internal static string T(string chinese, string english) => english;
    }
}
