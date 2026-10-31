using ProbablyStolenWorkshopUploader;
using UnityEngine;
using UnityEngine.EventSystems;

var tests = new (string, Action)[]
{
    ("F9 escapes a focused disabled form and every owned modal without touching other mods", () =>
    {
        var ui = new UploaderUi();
        var main = ui.AddMain();
        var child = ui.AddChild("_templates");
        var sync = ui.AddChild("_sync");
        var other = ui.manager.Add("another_mod");
        main.root.AddComponent<CanvasGroup>().interactable = false;
        EventSystem.current = new EventSystem { currentSelectedGameObject = child.content };
        main.onClose = child.onClose = () => throw new Exception("Unsafe close callback ran");
        ui.host.Tags.Changed = ui.host.CommunityTags.Changed = () => throw new Exception("Stale UI callback");
        UploaderUi.PressF9();
        Check(!main.IsAlive && !child.IsAlive && !sync.IsAlive && other.IsAlive, "Wrong windows were closed");
        Check(EventSystem.current.currentSelectedGameObject == null, "Uploader kept text focus");
        Check(ui.host.Tags.Changed == null && ui.host.CommunityTags.Changed == null, "Stale callbacks kept");
        Check(ui.Saves == 1 && ui.Drops == 1 && !ui.confirmed, "Draft or preview not handled");
        UploaderUi.PressF9();
        Check(ui.Reopens == 1 && ui.window.IsAlive, "Second F9 did not reopen");
    }),
    ("a closing child exception cannot prevent remaining windows being released", () =>
    {
        var ui = new UploaderUi();
        var main = ui.AddMain();
        var broken = ui.AddChild("_templates");
        broken.FailClose = true;
        var next = ui.AddChild("_settings");
        UploaderUi.PressF9();
        Check(!main.IsAlive && !broken.IsAlive && !next.IsAlive, "Cleanup stopped at a broken window");
    }),
    ("draft write failure cannot strand a window or prevent reopening", () =>
    {
        var ui = new UploaderUi { FailSave = true };
        var main = ui.AddMain();
        UploaderUi.PressF9();
        Check(!main.IsAlive && ui.Generation == 1, "Draft failure blocked release");
        ui.FailSave = false;
        UploaderUi.PressF9();
        Check(ui.Reopens == 1, "Draft failure stranded the UI");
    }),
    ("recovery preserves an active upload's staging and busy state", () =>
    {
        var ui = new UploaderUi();
        var main = ui.AddMain();
        ui.host.Session.Busy = true;
        UploaderUi.PressF9();
        Check(!main.IsAlive && ui.host.Session.Busy && ui.Drops == 0 && ui.Saves == 0,
            "Recovery changed an in-flight upload or its staging");
    }),
    ("invisible parent layers cannot create a false modal input lock", () =>
    {
        var ui = new UploaderUi();
        var child = ui.AddChild("_settings");
        var parent = new GameObject();
        parent.SetActive(false);
        child.root.transform.parent = parent.transform;
        Check(child.root.activeSelf && !ui.Visible("_settings"), "Hidden hierarchy counted as visible");
        UploaderUi.PressF9();
        Check(ui.Reopens == 1, "Hidden layer blocked opening");
    }),
    ("modal gating leaves the native titlebar and X available", () =>
    {
        var ui = new UploaderUi();
        var child = ui.AddChild("_settings");
        var titleGroup = child.root.AddComponent<CanvasGroup>();
        titleGroup.interactable = false;
        ui.Lock("_settings", false);
        Check(titleGroup.interactable && !child.content.GetComponent<CanvasGroup>().interactable,
            "The native titlebar was disabled with form contents");
        ui.Lock("_settings", true);
        Check(child.content.GetComponent<CanvasGroup>().interactable, "Form did not unlock");
    }),
    ("native main close discards children without reentering main close", () =>
    {
        var ui = new UploaderUi();
        var main = ui.AddMain();
        var child = ui.AddChild("_text");
        main.onClose = () => ui.CloseUploaderWindows(false, true);
        child.onClose = () => throw new Exception("Child close callback reentered");
        main.Close();
        Check(!main.IsAlive && !child.IsAlive && ui.Saves == 1, "Native close did not release the whole UI");
    }),
    ("F9 recovers a suspended UI after an update failure and ignores input focus", () =>
    {
        var ui = new UploaderUi();
        ui.AddMain();
        ui.SuspendAfterFault();
        EventSystem.current = new EventSystem { currentSelectedGameObject = new GameObject() };
        UploaderUi.PressF9();
        Check(!ui.Faulted && ui.Generation == 1, "Suspension prevented recovery");
        Check(EventSystem.current.currentSelectedGameObject != null, "Other UI focus was cleared");
    }),
    ("F9 construction failures clean up without escaping the hotkey component", () =>
    {
        var ui = new UploaderUi { FailReopen = true };
        UploaderUi.PressF9();
        Check(ui.Generation == 1 && !ui.Faulted, "Failed creation did not reset");
        ui.FailReopen = false;
        UploaderUi.PressF9();
        Check(ui.Reopens == 1, "Failed creation poisoned later key presses");
    }),
    ("force recovery works without a visible window and invalidates stale picker completions", () =>
    {
        var ui = new UploaderUi { pickingCover = true };
        var before = ui.Generation;
        UploaderUi.PressF9(true);
        Check(ui.Generation != before && ui.pickingCover, "Picker generation or ownership lost");
        Check(ui.Drops == 1 && ui.Reopens == 0, "Recovery unexpectedly opened a new form");
    })
};
int failed = 0;
foreach (var (name, run) in tests)
{
    Input.Keys.Clear();
    EventSystem.current = null;
    try { run(); Console.WriteLine("PASS " + name); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e); }
}
Console.WriteLine($"{tests.Length - failed}/{tests.Length} recovery scenarios passed (simulated UI surfaces)");
return failed == 0 ? 0 : 1;

static void Check(bool value, string message) { if (!value) throw new Exception(message); }
