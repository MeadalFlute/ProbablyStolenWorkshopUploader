using System.Reflection;
using ProbablyStolenWorkshopUploader;
using ProbablyStolenWorkshopUploader.Core;
using TMPro;
using UnityEngine;

var tests = new (string, Action)[]
{
    ("inline typing undo redo updates the bound draft exactly once", () =>
    {
        var (field, marker) = Create("abc");
        int notifications = 0;
        string draft = field.text;
        field.onValueChanged.AddListener(value => { draft = value; notifications++; });
        Edit(field, marker, 1, 1, "X");
        Check(field.text == "aXbc" && notifications == 1, "Insertion did not reach the draft");
        var undo = Shortcut(marker, KeyCode.Z);
        Check(undo.keyCode == KeyCode.None && undo.character == '\0' && draft == "abc" && notifications == 2,
            "Undo was not consumed or did not update the draft exactly once");
        Check(field.selectionStringAnchorPosition == 1 && field.selectionStringFocusPosition == 1,
            "Undo lost the insertion caret");
        Shortcut(marker, KeyCode.Y);
        Check(draft == "aXbc" && notifications == 3 && field.selectionStringFocusPosition == 2, "Redo failed");
        Shortcut(marker, KeyCode.Z);
        Shortcut(marker, KeyCode.Z, shift: true);
        Check(field.text == "aXbc", "Ctrl+Shift+Z did not redo");
    }),
    ("long BBCode text with blank lines survives moved-caret inserts undo and redo", () =>
    {
        var source = string.Concat(Enumerable.Range(0, 140).Select(i => "[b]条目 " + i + "[/b]\n\n内容 😀\n\n"));
        var (field, marker) = Create(source);
        int point = source.IndexOf("\n\n", source.Length / 2, StringComparison.Ordinal) + 1;
        // Arrow and pointer movement change source positions without creating a text edit.
        field.selectionStringAnchorPosition = field.selectionStringFocusPosition = point - 15;
        marker.BeforeKey(new Event { keyCode = KeyCode.DownArrow });
        Edit(field, marker, point, point, "测试");
        Check(field.text == source.Insert(point, "测试"), "Moved caret replaced a blank line");
        Shortcut(marker, KeyCode.Z);
        Check(field.text == source && field.selectionStringAnchorPosition == point &&
            field.selectionStringFocusPosition == point, "Long-text undo lost text or source caret");
        Shortcut(marker, KeyCode.Y);
        Check(field.text == source.Insert(point, "测试") && field.selectionStringFocusPosition == point + 2, "Long-text redo corrupted text");
        Check(field.LabelUpdates > 0 && field.CaretUpdates > 0 && field.textComponent.MeshUpdates > 0,
            "Restored text did not refresh label, glyphs and caret");
    }),
    ("reverse selection restores source bounds and preserves adjacent empty lines", () =>
    {
        const string source = "[h2]Title[/h2]\n\n第一行\n\nSecond";
        var (field, marker) = Create(source);
        int start = source.IndexOf("第一行", StringComparison.Ordinal), end = start + 3;
        Edit(field, marker, end, start, "替换");
        Shortcut(marker, KeyCode.Z);
        Check(field.text == source && field.selectionStringAnchorPosition == end &&
            field.selectionStringFocusPosition == start, "Reverse selection bounds were not restored");
        Shortcut(marker, KeyCode.Y);
        Check(field.text == source[..start] + "替换" + source[end..], "Selection redo removed surrounding newlines");
    }),
    ("typing after undo abandons redo without affecting other fields", () =>
    {
        var (field, marker) = Create("one");
        var (other, otherMarker) = Create("two");
        Edit(field, marker, 3, 3, "!");
        Edit(other, otherMarker, 3, 3, "?");
        Shortcut(marker, KeyCode.Z);
        Edit(field, marker, 0, 0, "New ");
        Shortcut(marker, KeyCode.Y);
        Check(field.text == "New one" && other.text == "two?", "Redo branch or field isolation failed");
        Shortcut(otherMarker, KeyCode.Z);
        Check(other.text == "two" && field.text == "New one", "Undo crossed input ownership");
    }),
    ("external text replacement starts a fresh inline undo scope", () =>
    {
        var (field, marker) = Create("Old title");
        Edit(field, marker, 0, 0, "Edit ");
        field.SetTextWithoutNotify("New template");
        Edit(field, marker, 12, 12, "!");
        Shortcut(marker, KeyCode.Z);
        Check(field.text == "New template", "Undo restored a different template or locale");
        Shortcut(marker, KeyCode.Z);
        Check(field.text == "New template", "Undo crossed an external replacement");
    }),
    ("expanded editor shortcuts delegate once to their language-aware history", () =>
    {
        var (field, marker) = Create("Description");
        int undo = 0, redo = 0, anchor = -1;
        marker.UseHistory(() => undo++, () => redo++, (a, _) => anchor = a);
        field.selectionStringAnchorPosition = 4;
        Shortcut(marker, KeyCode.Z);
        Shortcut(marker, KeyCode.Z, shift: true);
        Shortcut(marker, KeyCode.Y);
        Check(undo == 1 && redo == 2 && anchor == 4 && field.text == "Description", "Local and external histories both ran");
    }),
    ("IME AltGr read-only and disabled inputs retain native key handling", () =>
    {
        var (field, marker) = Create("原文");
        Edit(field, marker, 2, 2, "新");
        Input.compositionString = "候选";
        var composing = Shortcut(marker, KeyCode.Z);
        Input.compositionString = "";
        Check(composing.keyCode == KeyCode.Z && field.text == "原文新", "Undo interrupted an IME composition");
        var alt = new Event { control = true, alt = true, keyCode = KeyCode.Z };
        marker.BeforeKey(alt);
        field.readOnly = true;
        var readOnly = Shortcut(marker, KeyCode.Z);
        field.readOnly = false; field.Interactable = false;
        var disabled = Shortcut(marker, KeyCode.Z);
        field.Interactable = true; field.isFocused = false;
        var unfocused = Shortcut(marker, KeyCode.Z);
        Check(new[] { alt, readOnly, disabled, unfocused }.All(e => e.keyCode == KeyCode.Z) && field.text == "原文新",
            "Guarded shortcut was intercepted");
    }),
    ("paste normalizes real newlines only and scoped hooks ignore other game inputs", () =>
    {
        const string pasted = "[b]A[/b]\r\n\r\nB\rC\\nD\\tE";
        var (field, marker) = Create("");
        var pastePatch = typeof(UploaderTextPastePatch).GetMethod("Prefix", BindingFlags.NonPublic | BindingFlags.Static);
        object[] owned = { field, pasted };
        pastePatch.Invoke(null, owned);
        Check((string)owned[1] == "[b]A[/b]\n\nB\nC\\nD\\tE", "Paste changed BBCode or literal escapes");
        object[] other = { new TMP_InputField(), pasted };
        pastePatch.Invoke(null, other);
        Check((string)other[1] == pasted, "Paste hook changed another mod's input");
        var evt = new Event { keyCode = KeyCode.Z, control = true, character = (char)26 };
        typeof(UploaderTextKeyPatch).GetMethod("Prefix", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { other[0], evt });
        Check(evt.keyCode == KeyCode.Z && evt.character == 26, "Key hook changed another input");
    }),
    ("history is bounded and cursor-only movement is not an undo step", () =>
    {
        var history = new EditHistory("");
        for (int i = 1; i <= 150; i++) history.Record(new string('x', i));
        history.TrackSelection(7, 2);
        history.TrackSelection(-10, 9999);
        Check(history.Anchor == 0 && history.Focus == 150, "Selection not clamped to the source");
        int count = 0;
        while (history.CanUndo) { history.Undo(); count++; }
        Check(count == 99 && history.Value.Length == 51, "Cursor movement grew history or bound failed");
    }),
    ("destroying an input removes only the adapter listener", () =>
    {
        var (field, marker) = Create("abc");
        field.onValueChanged.AddListener(_ => { });
        typeof(UploaderTextInput).GetMethod("OnDestroy", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(marker, null);
        Check(field.onValueChanged.ListenerCount == 1, "Adapter leaked a listener or removed its owner's callback");
    })
};
int failed = 0;
foreach (var (name, test) in tests)
{
    try { test(); Console.WriteLine("PASS " + name); }
    catch (Exception error) { failed++; Console.WriteLine("FAIL " + name + ": " + error); }
}
Console.WriteLine($"{tests.Length - failed}/{tests.Length} input adapter scenarios passed (simulated TMP surfaces)");
return failed == 0 ? 0 : 1;

static (TMP_InputField, UploaderTextInput) Create(string value)
{
    var field = new TMP_InputField();
    field.SetTextWithoutNotify(value);
    field.selectionStringAnchorPosition = field.selectionStringFocusPosition = value.Length;
    var marker = new UploaderTextInput();
    field.gameObject.Attach(marker);
    marker.Initialize(field);
    return (field, marker);
}
static Event Shortcut(UploaderTextInput marker, KeyCode code, bool shift = false)
{
    var evt = new Event { keyCode = code, control = true, shift = shift, character = (char)26 };
    marker.BeforeKey(evt);
    return evt;
}
static void Edit(TMP_InputField field, UploaderTextInput marker, int anchor, int focus, string insert)
{
    field.selectionStringAnchorPosition = anchor;
    field.selectionStringFocusPosition = focus;
    marker.BeforeKey(new Event { character = insert.FirstOrDefault() });
    int start = Math.Min(anchor, focus), end = Math.Max(anchor, focus);
    var next = field.text[..start] + insert + field.text[end..];
    field.selectionStringAnchorPosition = field.selectionStringFocusPosition = start + insert.Length;
    field.text = next;
}
static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
