#if TEST_DESKTOP
using ProbablyStolenWorkshopUploader.Desktop;
#endif
using ProbablyStolenWorkshopUploader.Core;
using System.Xml.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Newtonsoft.Json.Linq;
using System.Runtime.InteropServices;

if (args.Length > 0 && args[0] == "--compat")
{
    Compatibility(args[1], args[2], args[3]);
    return 0;
}
if (args.Length > 0 && args[0] == "--tags")
{
    var tags = TagCatalog.Parse(File.ReadAllText(args[1]));
    foreach (var tag in tags) Console.WriteLine(tag.Name + " => " + tag.Label);
    Console.WriteLine("PASS current Steam Workshop tag configuration: " + tags.Count);
    return 0;
}
if (args.Length > 0 && args[0] == "--export-templates")
{
    var directory = Path.GetFullPath(args[1]);
    Directory.CreateDirectory(directory);
    foreach (var template in TemplateStore.BuiltIns())
    {
        File.WriteAllText(Path.Combine(directory, template.Id + ".bbcode"), template.Body, new System.Text.UTF8Encoding(false));
        if (template.Kind == TemplateKind.Publishing)
            File.WriteAllText(Path.Combine(directory, template.Id + ".title.txt"), template.Title, new System.Text.UTF8Encoding(false));
    }
    Console.WriteLine("Exported 4 bilingual presets to " + directory);
    return 0;
}

var tests = new List<(string, Action)>
{
#if TEST_DESKTOP
    ("desktop GIF and file selection stage only chosen payload and VDF fields", () =>
    {
        using var f = new Fixture();
        var gif = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");
        var cover = Path.Combine(f.Root, "cover.GIF");
        File.WriteAllBytes(cover, gif);
        f.Write("optional.txt", "skip");
        var md = f.Metadata;
        md.Preview = cover; md.Description = "must not leak"; md.ChangeNote = "must not leak";
        md.Tags = "must not leak"; md.Title = "";
        var b = f.State; b.ItemId = 42;
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "manifest.xml", "Test.dll" };
        using var plan = PackageBuilder.Build(f.Mod, md, b, f.Stage, UploadFields.Content | UploadFields.Cover, files);
        plan.ValidateStaging();
        Check(plan.Files.Count == 2 && !File.Exists(Path.Combine(plan.ContentPath, "optional.txt")), "Unselected file was staged");
        Check(Path.GetExtension(plan.PreviewPath) == ".gif" && File.ReadAllBytes(plan.PreviewPath).SequenceEqual(gif), "GIF changed during staging");
        var vdf = Path.Combine(f.Root, "test.vdf");
        var text = File.ReadAllText(SteamCmdRunner.WriteVdf(vdf, plan));
        Check(text.Contains("\"contentfolder\"") && text.Contains("preview.gif") && !text.Contains("must not leak") &&
            !new[] { "title", "visibility", "description", "tags", "language", "changenote" }.Any(k => text.Contains("\"" + k + "\"")),
            "VDF included an unchecked field");
        using var coverOnly = PackageBuilder.Build(f.Mod, md, b, f.Stage, UploadFields.Cover);
        coverOnly.ValidateStaging();
        Check(coverOnly.Files.Count == 0 && coverOnly.ContentPath == null, "Cover-only staged a content package");
        files.Remove("Test.dll");
        Throws(() => PackageBuilder.Build(f.Mod, md, b, f.Stage, UploadFields.Content, files));
        Throws(() => PackageBuilder.Build(f.Mod, md, f.State, f.Stage, UploadFields.Content));
        Throws(() => PackageBuilder.Build(f.Mod, md, f.State, f.Stage, UploadFields.Cover));
    }),
#endif
    ("desktop description baseline survives draft saves and advances only for the submitted language", () =>
    {
        using var f = new Fixture();
        var b = f.State; b.ItemId = 42;
        var original = f.Metadata; original.Description = "[b]Initial[/b]\r\nNext";
        original.SetLocalizedText("schinese", "测试", "中文原文");
        Check(b.SeedLocalDescriptions(original), "Existing item was not seeded");
        f.Store.SaveBinding(f.Mod, b);
        var draft = original.Copy();
        draft.Description = "[b]Initial[/b]\nNext";
        Check(f.Store.LoadBinding(f.Mod).IsLocalDescriptionUnchanged(draft), "CRLF caused a false change");
        draft.Description = "Pending edit";
        f.Store.SaveMetadata(f.Mod, draft);
        var disk = new ProjectStore();
        var saved = disk.LoadMetadata(f.Mod);
        b = disk.LoadBinding(f.Mod);
        Check(!b.SeedLocalDescriptions(saved) && !b.IsLocalDescriptionUnchanged(saved), "Pending edit was lost after reopening");
        using var excluded = PackageBuilder.Build(f.Mod, saved, b, f.Stage, UploadFields.Visibility);
        excluded.RememberPublishedDescription();
        Check(!excluded.Binding.IsLocalDescriptionUnchanged(saved), "Skipping description advanced the baseline");
        using var included = PackageBuilder.Build(f.Mod, saved, b, f.Stage, UploadFields.Description);
        included.RememberPublishedDescription();
        disk.SaveBinding(f.Mod, included.Binding);
        b = disk.LoadBinding(f.Mod);
        Check(b.IsLocalDescriptionUnchanged(saved), "Successful submission failed to advance the baseline");
        saved.SwitchLanguage("schinese");
        Check(b.IsLocalDescriptionUnchanged(saved), "English submission changed Chinese baseline");
        saved.SwitchLanguage("japanese");
        Check(b.IsLocalDescriptionUnchanged(saved), "Untouched blank language would be sent");
    }),
    ("remote description fetch requests the selected language and never mutates Steam or drafts", () =>
    {
        using var f = new Fixture();
        var store = new FakeStore(f.Mod.Id); store.Value.ItemId = 123;
        var steam = new FakeSteam(); var session = new UploadSession(steam, store);
        const string source = "[b]远端[/b]\n\n[url=https://example.com]Link[/url]";
        string received = null;
        session.FetchDescription(f.Mod, "schinese", value => received = value);
        Check(session.Busy && steam.QueryLanguage == "schinese" && received == null, "Fetch scope mismatch");
        Throws(() => session.FetchDescription(f.Mod, "english", _ => { }));
        steam.QueryDone(new RemoteItem { Id = 123, Owner = 42, ConsumerApp = UploadSession.AppId, Description = source }, null);
        Check(!session.Busy && received == source && steam.CreateCount == 0 && steam.SubmitCount == 0 &&
            store.Value.ItemId == 123 && store.Value.LastUploadedUtc == "", "Read performed a mutation or changed BBCode");
    }),
    ("description fetch rejects bad identity, query failure, missing data and changed bindings", () =>
    {
        using var f = new Fixture();
        for (var failure = 0; failure < 7; failure++)
        {
            var store = new FakeStore(f.Mod.Id); store.Value.ItemId = 123;
            var steam = new FakeSteam(); var session = new UploadSession(steam, store);
            var called = false;
            session.FetchDescription(f.Mod, "english", _ => called = true);
            if (failure == 5) store.Value.ItemId = 124;
            if (failure == 6) store.Value.CreationPending = true;
            steam.QueryDone(new RemoteItem
            {
                Id = failure == 0 ? 124ul : 123ul, Owner = failure == 1 ? 43ul : 42ul,
                ConsumerApp = failure == 2 ? 1u : UploadSession.AppId, Description = failure == 3 ? null : "Remote"
            }, failure == 4 ? "Read timeout" : null);
            Check(!session.Busy && !called && steam.CreateCount == 0 && steam.SubmitCount == 0,
                "Invalid fetch accepted: " + failure);
        }
        var empty = new FakeStore(f.Mod.Id); var backend = new FakeSteam();
        var s = new UploadSession(backend, empty);
        Throws(() => s.FetchDescription(f.Mod, "english", _ => { }));
        empty.Value.ItemId = 123; empty.Value.CreationPending = true;
        Throws(() => s.FetchDescription(f.Mod, "english", _ => { }));
        empty.Value.CreationPending = false;
        Throws(() => s.FetchDescription(f.Mod, "invalid", _ => { }));
        backend.Available = false;
        Throws(() => s.FetchDescription(f.Mod, "english", _ => { }));
        Check(!s.Busy && backend.QueryDone == null, "Rejected fetch started a request");
    }),
    ("description import changes only its language body after an atomic successful save", () =>
    {
        using var f = new Fixture();
        var draft = f.Metadata; draft.Description = "English";
        draft.SwitchLanguage("schinese"); draft.Title = "标题"; draft.Description = "原文";
        draft.Tags = "tag"; draft.ChangeNote = "Keep"; draft.Exclude = "*.txt";
        f.Store.SaveMetadata(f.Mod, draft);
        var import = new DescriptionImport(draft, "[b]同步[/b]\n\n正文");
        Check(draft.Description == "原文", "Reading or cancelling changed the draft");
        var result = import.Apply(draft, next => f.Store.SaveMetadata(f.Mod, next));
        Check(draft.Description == "原文" && result.Title == "标题" && result.Description == import.Value &&
            result.Tags == "tag" && result.ChangeNote == "Keep" && result.Exclude == "*.txt", "Import replaced unrelated fields");
        var disk = f.Store.LoadMetadata(f.Mod);
        Check(disk.Description == import.Value, "Imported body not persisted");
        disk.SwitchLanguage("english");
        Check(disk.Title == "Test" && disk.Description == "English", "Another language was overwritten");
        var backup = XDocument.Load(Path.Combine(f.Mod.Directory, ProjectStore.RecordFolder, "upload.xml.bak"));
        Check(backup.Root.Element("Description").Value == "原文", "Original draft backup missing");
    }),
    ("description import preserves the original on write failure and rejects stale drafts or invalid text", () =>
    {
        var draft = new UploadMetadata { Title = "Keep", Description = "Original" };
        var import = new DescriptionImport(draft, "Remote");
        Throws(() => import.Apply(draft, _ => throw new IOException("Disk full")));
        Check(draft.Description == "Original", "Failed save changed the live draft");
        var saved = false;
        Throws(() => import.Apply(draft.Copy(), _ => saved = true));
        draft.Description = "Typed since request";
        Throws(() => import.Apply(draft, _ => saved = true));
        draft.Description = "Original"; draft.SwitchLanguage("schinese");
        Throws(() => import.Apply(draft, _ => saved = true));
        Check(!saved, "Stale import wrote a draft");
        Throws(() => new DescriptionImport(draft, null));
        Throws(() => new DescriptionImport(draft, new string('中', 2667)));
        var blank = new DescriptionImport(draft, "");
        Check(blank.Apply(draft, _ => { }).Description == "", "Explicit empty remote body rejected");
    }),
    ("successful content upload persists a deep per-file baseline and compares changed added and removed files", () =>
    {
        using var f = new Fixture();
        f.Write("removed.dat", "old"); f.Write("keep.dat", "keep");
        using var initial = f.Build();
        Check(initial.FileComparisonKnown && initial.Files.All(p => p.Changed), "New item files not marked");
        var steam = new FakeSteam(); var session = new UploadSession(steam, f.Store);
        session.Start(initial); steam.CompleteCreate(123); steam.CompleteSubmit();
        var receipt = f.Store.LoadBinding(f.Mod);
        Check(receipt.UploadedFiles.Count == initial.Files.Count && receipt.ContentHash == initial.ContentHash,
            "Successful receipt missing");
        using var unchanged = f.Build();
        Check(unchanged.FileComparisonKnown && unchanged.Files.All(p => !p.Changed) && unchanged.RemovedFiles == 0,
            "Unchanged files marked");
        f.Write("Test.dll", "changed"); f.Write("added.dat", "new");
        File.Delete(Path.Combine(f.Mod.Directory, "removed.dat"));
        using var changed = f.Build(state: receipt);
        Check(changed.Files.Where(p => p.Changed).Select(p => p.Path).Order().SequenceEqual(new[] { "Test.dll", "added.dat" }.Order()) &&
            changed.RemovedFiles == 1 && changed.Files.Where(p => p.Path == "keep.dat" || p.Path == "manifest.xml").All(p => !p.Changed),
            "File delta mismatch");
        receipt.UploadedFiles[0].Hash = "Changed outside preview";
        Check(changed.Binding.UploadedFiles[0].Hash != receipt.UploadedFiles[0].Hash, "Preview baseline shares mutable records");
        initial.Files[0].Hash = "Changed after receipt";
        Check(f.Store.LoadBinding(f.Mod).UploadedFiles[0].Hash != initial.Files[0].Hash, "Receipt shares staging records");
    }),
    ("legacy aggregate-only receipts mark uncertain changes without marking identical content", () =>
    {
        using var f = new Fixture();
        using var original = f.Build();
        var state = f.State; state.ItemId = 123; state.ContentHash = original.ContentHash;
        using var same = f.Build(state: state);
        Check(same.FileComparisonKnown && same.Files.All(p => !p.Changed), "Legacy equal aggregate marked changed");
        f.Write("Test.dll", "changed");
        using var changed = f.Build(state: state);
        Check(!changed.FileComparisonKnown && changed.Files.All(p => p.Changed), "Legacy differences claimed to be exact");
    }),
    ("file receipts survive metadata-only uploads and failed uncertain or legal-required content submissions", () =>
    {
        using var f = new Fixture();
        var steam = new FakeSteam(); var session = new UploadSession(steam, f.Store);
        using var first = f.Build();
        session.Start(first); steam.CompleteCreate(123); steam.CompleteSubmit();
        var baseline = f.Store.LoadBinding(f.Mod);
        f.Write("Test.dll", "changed");
        foreach (var outcome in new[] { "failed", "uncertain", "legal", "metadata" })
        {
            var metadata = f.Metadata; metadata.IncludeContent = outcome != "metadata";
            using var plan = f.Build(metadata);
            session.Start(plan); steam.CompleteQuery(123);
            steam.SubmitDone(new SteamReply { Ok = outcome == "legal" || outcome == "metadata",
                LegalRequired = outcome == "legal", Uncertain = outcome == "uncertain", Error = "Failure" });
            var retained = f.Store.LoadBinding(f.Mod);
            Check(retained.ContentHash == baseline.ContentHash &&
                PackageBuilder.Fingerprint(retained.UploadedFiles) == baseline.ContentHash, "Baseline advanced: " + outcome);
        }
        session.Bind(f.Mod, 456); steam.CompleteQuery(456);
        var rebound = f.Store.LoadBinding(f.Mod);
        Check(rebound.UploadedFiles == null && rebound.ContentHash == "", "Rebind retained another item's file baseline");
    }),
    ("invalid per-file receipt XML is rejected without rewriting the record or its backup", () =>
    {
        using var f = new Fixture();
        var steam = new FakeSteam(); var session = new UploadSession(steam, f.Store);
        using var plan = f.Build();
        session.Start(plan); steam.CompleteCreate(123); steam.CompleteSubmit();
        var path = Path.Combine(f.Mod.Directory, ProjectStore.RecordFolder, "state.xml");
        var valid = XDocument.Load(path);
        var backup = File.ReadAllBytes(path + ".bak");
        foreach (var mutation in new Action<XElement>[]
        {
            x => x.Add(new XElement(x.Element("File"))),
            x => x.Element("File").SetAttributeValue("path", "../outside.dll"),
            x => x.Element("File").SetAttributeValue("sha256", "broken"),
            x => x.Element("File").SetAttributeValue("size", -1),
            x => x.Element("File").SetAttributeValue("size", 9999)
        })
        {
            var doc = new XDocument(valid);
            mutation(doc.Root.Element("UploadedFiles")); doc.Save(path);
            var bytes = File.ReadAllBytes(path);
            Throws(() => f.Store.LoadBinding(f.Mod));
            Check(bytes.SequenceEqual(File.ReadAllBytes(path)) && backup.SequenceEqual(File.ReadAllBytes(path + ".bak")),
                "Corrupt file receipt was overwritten");
        }
        valid.Root.Element("UploadedFiles").Remove(); valid.Save(path);
        var legacyBytes = File.ReadAllBytes(path);
        Check(f.Store.LoadBinding(f.Mod).UploadedFiles == null && legacyBytes.SequenceEqual(File.ReadAllBytes(path)),
            "Legacy receipt was migrated by writing");
    }),
    ("multilingual editor undo restores exact caret positions around empty lines and surrogate pairs", () =>
    {
        const string source = "[b]Title[/b]\n\n中文😀\n\nEnd";
        var draft = new UploadMetadata { Description = source };
        var editor = new DescriptionEditorDraft(draft);
        int cursor = source.IndexOf("\n\n", StringComparison.Ordinal) + 1;
        editor.TrackSelection(cursor, cursor);
        editor.Record(source.Insert(cursor, "A"), anchor: cursor + 1, focus: cursor + 1);
        editor.SwitchLanguage("schinese");
        editor.Record("简中\n\n😀");
        editor.Undo();
        Check(editor.Language == "schinese" && editor.Value == "", "Undo did not restore the empty new-language draft");
        editor.Undo();
        Check(editor.Language == "english" && editor.Value == source.Insert(cursor, "A") &&
            editor.Anchor == cursor + 1 && editor.Focus == cursor + 1, "Language undo lost source coordinates");
        editor.Undo();
        Check(editor.Value == source && editor.Anchor == cursor && editor.Focus == cursor, "Text undo consumed an empty line");
        editor.Redo();
        Check(editor.Value == source.Insert(cursor, "A") && editor.Anchor == cursor + 1, "Redo caret mismatch");
    }),
    ("description newline normalization keeps actual blank lines without interpreting source escapes", () =>
    {
        const string source = "[b]Title[/b]\r\n\r\nC:\\new\\test\rEnd";
        var draft = new UploadMetadata { Description = source };
        var editor = new DescriptionEditorDraft(draft);
        Check(editor.Value == "[b]Title[/b]\n\nC:\\new\\test\nEnd" && draft.Description == source,
            "Normalization removed blank lines, interpreted escapes or edited the original draft");
        editor.ApplyTo(draft);
        Check(draft.Description == editor.Value, "Normalized source not committed on Apply");
    }),
    ("language switches preserve independent drafts and shared upload fields", () =>
    {
        var draft = new UploadMetadata { Title = "English title", Description = "English body", Tags = "tools",
            Preview = "cover.png", ChangeNote = "Shared note", Exclude = "*.md", IncludeContent = false };
        draft.SwitchLanguage("schinese");
        Check(draft.Title == "English title" && draft.Description == "", "New language did not start independently");
        draft.Title = "中文标题"; draft.Description = "中文说明";
        draft.SwitchLanguage("english");
        Check(draft.Title == "English title" && draft.Description == "English body", "English draft overwritten");
        draft.Title = "Edited English";
        draft.SwitchLanguage("schinese");
        Check(draft.Title == "中文标题" && draft.Description == "中文说明", "Chinese draft overwritten");
        Check(draft.Tags == "tools" && draft.Preview == "cover.png" && draft.ChangeNote == "Shared note" &&
            draft.Exclude == "*.md" && !draft.IncludeContent, "Shared fields changed with locale");
        Throws(() => draft.SwitchLanguage("invalid"));
        Check(draft.Language == "schinese" && draft.Description == "中文说明", "Rejected language changed active draft");
    }),
    ("legacy upload drafts migrate in memory and localized drafts survive restarting", () =>
    {
        using var f = new Fixture();
        var path = Path.Combine(f.Mod.Directory, ProjectStore.RecordFolder, "upload.xml");
        f.Write(ProjectStore.RecordFolder + "/upload.xml", "<WorkshopUpload><Title>原标题</Title><Description>原说明</Description>" +
            "<Language>schinese</Language><Tags>tools</Tags><ChangeNote>Shared</ChangeNote></WorkshopUpload>");
        var bytes = File.ReadAllBytes(path);
        var draft = f.Store.LoadMetadata(f.Mod);
        Check(bytes.SequenceEqual(File.ReadAllBytes(path)), "Loading rewrote a legacy draft");
        draft.SwitchLanguage("english"); draft.Title = "Title"; draft.Description = "Body";
        f.Store.SaveMetadata(f.Mod, draft);
        Check(bytes.SequenceEqual(File.ReadAllBytes(path + ".bak")), "Legacy backup lost");
        var restored = f.Store.LoadMetadata(f.Mod);
        Check(restored.Language == "english" && restored.Title == "Title" && restored.Description == "Body",
            "Active locale lost on restart");
        restored.SwitchLanguage("schinese");
        Check(restored.Title == "原标题" && restored.Description == "原说明" && restored.Tags == "tools" &&
            restored.ChangeNote == "Shared", "Inactive locale or shared fields lost on restart");
    }),
    ("malformed or missing multilingual draft records are preserved for recovery", () =>
    {
        using var f = new Fixture();
        var path = Path.Combine(f.Mod.Directory, ProjectStore.RecordFolder, "upload.xml");
        f.Store.SaveMetadata(f.Mod, f.Metadata);
        f.Store.SaveMetadata(f.Mod, f.Metadata);
        File.Delete(path);
        Throws(() => f.Store.LoadMetadata(f.Mod));
        Check(!File.Exists(path) && File.Exists(path + ".bak"), "Missing draft silently replaced");
        foreach (var language in new[] { "english", "invalid" })
        {
            var xml = new XDocument(new XElement("WorkshopUpload",
                new XElement("LocalizedTexts",
                    new XElement("Text", new XAttribute("language", "english")),
                    new XElement("Text", new XAttribute("language", language)))));
            xml.Save(path);
            var before = File.ReadAllBytes(path);
            Throws(() => f.Store.LoadMetadata(f.Mod));
            Check(before.SequenceEqual(File.ReadAllBytes(path)), "Corrupt language record rewritten");
        }
    }),
    ("description editor keeps all language work private until Apply and preserves shared fields", () =>
    {
        var draft = new UploadMetadata { Title = "Title", Description = "Original" };
        var editor = new DescriptionEditorDraft(draft);
        editor.Record("English edit");
        editor.SwitchLanguage("schinese");
        editor.Record("中文修改", title: "中文标题");
        editor.SwitchLanguage("english");
        Check(editor.Value == "English edit" && draft.Description == "Original" &&
            draft.LocalizedTexts.Count == 0, "Unsaved editor work escaped to the main draft");
        draft.Tags = "Changed outside editor"; draft.ChangeNote = "Note";
        editor.ApplyTo(draft);
        Check(draft.Language == "english" && draft.Description == "English edit" &&
            draft.Tags == "Changed outside editor" && draft.ChangeNote == "Note", "Apply changed shared fields");
        draft.SwitchLanguage("schinese");
        Check(draft.Title == "中文标题" && draft.Description == "中文修改", "Apply dropped another edited language");
        editor.Record(new string('x', 8000));
        Throws(() => editor.ApplyTo(draft));
        Check(draft.Description == "中文修改", "Rejected Apply partially changed the draft");
    }),
    ("cross-language template undo restores every language buffer and supports branching", () =>
    {
        var draft = new UploadMetadata { Title = "English title", Description = "English original" };
        draft.SwitchLanguage("schinese"); draft.Title = "原中文标题"; draft.Description = "原中文";
        draft.SwitchLanguage("english");
        var editor = new DescriptionEditorDraft(draft);
        editor.Record("Chinese template", "schinese", "Template title");
        Check(editor.Language == "schinese" && editor.Value == "Chinese template", "Template locale mismatch");
        Check(editor.Undo() == "English original" && editor.Language == "english", "Undo did not restore original locale");
        var undone = draft.Copy();
        editor.ApplyTo(undone); undone.SwitchLanguage("schinese");
        Check(undone.Title == "原中文标题" && undone.Description == "原中文", "Undo left the destination locale overwritten");
        Check(editor.Redo() == "Chinese template" && editor.Language == "schinese", "Redo lost the template");
        editor.Undo(); editor.Record("New English branch");
        Check(!editor.CanRedo && editor.Language == "english", "Abandoned template survived branching");
        Check(editor.WouldReplace(new TemplateText { Language = "schinese", Body = "New" }),
            "Cross-language overwrite would not be confirmed");
    }),
    ("localized template application updates only its target language", () =>
    {
        var draft = new UploadMetadata { Title = "English", Description = "Keep English" };
        draft.SwitchLanguage("schinese"); draft.Title = "中文"; draft.Description = "Old Chinese";
        draft.SwitchLanguage("english");
        TemplateStore.Apply(draft, TemplateKind.Publishing, new TemplateText { Body = "New Chinese", Language = "schinese" });
        Check(draft.Title == "中文" && draft.Description == "New Chinese", "Template replaced existing target title");
        draft.SwitchLanguage("english");
        Check(draft.Title == "English" && draft.Description == "Keep English", "Template destroyed another locale");
    }),
    ("upload preview deeply isolates all reviewed language drafts", () =>
    {
        using var f = new Fixture();
        var draft = f.Metadata;
        draft.SwitchLanguage("schinese"); draft.Title = "已预览"; draft.Description = "已预览中文";
        draft.SwitchLanguage("english");
        using var plan = f.Build(draft);
        draft.SetLocalizedText("schinese", "Later", "Later body");
        plan.Metadata.SwitchLanguage("schinese");
        Check(plan.Metadata.Title == "已预览" && plan.Metadata.Description == "已预览中文", "Reviewed language slot mutated");
        plan.Metadata.SetLocalizedText("schinese", "Plan only", "Plan only");
        draft.SwitchLanguage("schinese");
        Check(draft.Title == "Later" && draft.Description == "Later body", "Plan edits changed the live draft");
    }),
    ("optional exclusion presets deduplicate txt rules and preserve required content and extensionless license", () =>
    {
        using var f = new Fixture();
        f.Write("README.md", "Docs"); f.Write("docs/example.bbcode", "Template");
        f.Write("LICENSE", "License"); f.Write("licenses/dependency.txt", "Attribution");
        f.Write("textures/needed.png", "Image"); f.Write("old.zip", "Archive"); f.Write("Thumbs.db", "Cache");
        f.Write("Notes.TXT", "Notes");
        var rules = new List<string> { "*.MD", "*.TXT", "custom/*.dat" };
        var merged = ExcludePresets.Add(ExcludePresets.Add(ExcludePresets.Add(rules, 0), 0), 1);
        merged = ExcludePresets.Add(merged, 2);
        Check(rules.Count == 3 && merged.Count(r => r.Equals("*.md", StringComparison.OrdinalIgnoreCase)) == 1 &&
            merged.Count(r => r.Equals("*.txt", StringComparison.OrdinalIgnoreCase)) == 1,
            "Preset changed its input or duplicated rules");
        var draft = f.Metadata; draft.Exclude = string.Join("\n", merged);
        using var plan = f.Build(draft);
        Check(plan.Files.Count == 4 && plan.Files.Any(p => p.Path == "Test.dll") &&
            plan.Files.Any(p => p.Path == "manifest.xml") && plan.Files.Any(p => p.Path == "LICENSE") &&
            !plan.Files.Any(p => p.Path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) &&
            plan.Files.Any(p => p.Path == "textures/needed.png"),
            "Preset lost runtime content or retained selected unrelated files");
    }),
    ("appearance preferences default without writes and persist independent options atomically", () =>
    {
        using var f = new Fixture();
        var directory = Path.Combine(f.Root, "ui");
        var value = UiPreferences.Load(directory);
        Check(!value.Fullscreen && !value.ShadeFixed && !value.TopNavigation && !Directory.Exists(directory),
            "Defaults changed the UI or wrote a file");
        value.Fullscreen = true; value.TopNavigation = true; value.Save(directory);
        var next = UiPreferences.Load(directory);
        Check(next.Fullscreen && !next.ShadeFixed && next.TopNavigation, "Preferences lost on restart");
        next.Fullscreen = false; next.ShadeFixed = true; next.Save(directory);
        var restored = UiPreferences.Load(directory);
        Check(!restored.Fullscreen && restored.ShadeFixed && restored.TopNavigation &&
            File.Exists(Path.Combine(directory, "ui.xml.bak")), "Preferences do not update independently");
    }),
    ("corrupt appearance preferences and orphaned backups never silently reset", () =>
    {
        using var f = new Fixture();
        var directory = Path.Combine(f.Root, "ui"); Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "ui.xml");
        File.WriteAllText(path, "<UploaderUI version=\"1\"><Fullscreen>broken</Fullscreen></UploaderUI>");
        var before = File.ReadAllBytes(path);
        Throws(() => UiPreferences.Load(directory));
        Check(before.SequenceEqual(File.ReadAllBytes(path)), "Invalid preferences rewritten");
        File.Move(path, path + ".bak");
        Throws(() => UiPreferences.Load(directory));
        Check(!File.Exists(path) && before.SequenceEqual(File.ReadAllBytes(path + ".bak")), "Backup ignored");
    }),
    ("template defaults do not overwrite existing drafts or create a user file", () =>
    {
        using var f = new Fixture();
        var store = new TemplateStore(Path.Combine(f.Root, "templates"));
        var templates = store.Load();
        Check(templates.Count == 4 && templates.All(t => t.BuiltIn), "Missing bilingual presets");
        Check(templates.Count(t => t.Kind == TemplateKind.Publishing) == 2, "Description templates missing");
        Check(templates.Count(t => t.Kind == TemplateKind.ChangeNote) == 2, "Change note templates missing");
        templates[0].Body = "changed only in memory";
        Check(store.Load()[0].Body != templates[0].Body, "Shared built-in state");
        Check(!Directory.Exists(Path.Combine(f.Root, "templates")), "Load wrote a template file");
    }),
    ("player-facing presets omit repeated metadata and installation boilerplate", () =>
    {
        var presets = TemplateStore.BuiltIns();
        Check(presets.All(t => t.Title == "" && !t.Body.Contains("{ModName}") &&
            !t.Body.Contains("{Date}") && !t.Body.Contains("{Author}") && !t.Body.Contains("{Version}")),
            "Presets repeat Workshop metadata");
        Check(presets.All(t => !t.Body.Contains("安装") && !t.Body.Contains("Installation") &&
            !t.Body.Contains("Subscribe")), "Generic installation boilerplate remains");
        Check(presets.Select(t => (t.Kind, t.Language)).Distinct().Count() == 4, "Missing typed bilingual presets");
    }),
    ("template languages persist and old language-less custom templates remain usable", () =>
    {
        using var f = new Fixture();
        var path = Path.Combine(f.Root, "template-store");
        var store = new TemplateStore(path);
        var template = new TextTemplate { Id = Guid.NewGuid().ToString("N"),
            Name = "English note", Kind = TemplateKind.ChangeNote, Body = "Fixed", Language = "english" };
        store.Save(new[] { template });
        Check(store.Load().Last().Language == "english", "Template language lost");
        var xmlPath = Path.Combine(path, "text-templates.xml");
        var xml = XDocument.Load(xmlPath);
        xml.Root.Element("Template").Attribute("language").Remove();
        xml.Save(xmlPath);
        var legacy = store.Load().Last();
        Check(legacy.Language == "" && legacy.Body == "Fixed", "Legacy template not preserved");
        template.Language = "not-a-language";
        Throws(() => store.Save(new[] { template }));
        Check(store.Load().Last().Language == "", "Invalid save overwrote legacy data");
    }),
    ("template defaults follow publication language independently of interface language", () =>
    {
        var templates = TemplateStore.BuiltIns();
        Check(TemplateStore.Preferred(templates, TemplateKind.Publishing, "english", false).Language == "english",
            "Chinese UI selected a Chinese template for English metadata");
        Check(TemplateStore.Preferred(templates, TemplateKind.Publishing, "schinese", true).Language == "schinese",
            "English UI selected an English template for Chinese metadata");
        Check(TemplateStore.Preferred(templates, TemplateKind.ChangeNote, "japanese", true).Language == "english",
            "Unsupported template language did not fall back to UI locale");
    }),
    ("applying localized templates changes only the relevant draft fields", () =>
    {
        var draft = new UploadMetadata { Title = "Keep this title", Description = "Old",
            ChangeNote = "Old note", Language = "english", Tags = "tools", Preview = "cover.png",
            Visibility = Visibility.Private, Exclude = "*.pdb", IncludeContent = false };
        var publishing = TemplateStore.BuiltIns().First(t => t.Kind == TemplateKind.Publishing && t.Language == "schinese");
        TemplateStore.Apply(draft, TemplateKind.Publishing, TemplateStore.Render(publishing, null, DateTime.Today));
        Check(draft.Language == "schinese" && draft.Title == "Keep this title" && draft.Description == publishing.Body,
            "Localized description not applied or title unexpectedly overwritten");
        var changes = TemplateStore.BuiltIns().First(t => t.Kind == TemplateKind.ChangeNote && t.Language == "english");
        TemplateStore.Apply(draft, TemplateKind.ChangeNote, TemplateStore.Render(changes, null, DateTime.Today));
        Check(draft.Language == "schinese" && draft.Description == publishing.Body && draft.ChangeNote == changes.Body,
            "Change note changed title/description language");
        Check(draft.Tags == "tools" && draft.Preview == "cover.png" && draft.Exclude == "*.pdb" &&
            !draft.IncludeContent && draft.Visibility == Visibility.Private, "Template changed unrelated upload fields");
    }),
    ("undo redo and branching retain the text's publication language", () =>
    {
        var history = new EditHistory("原说明", "schinese");
        history.Record("English template", "english");
        history.Record("English edited");
        Check(history.Undo() == "English template" && history.Language == "english", "Text edit changed locale");
        Check(history.Undo() == "原说明" && history.Language == "schinese", "Undo left a mismatched language");
        Check(history.Redo() == "English template" && history.Language == "english", "Redo lost language");
        history.Undo();
        history.Record("原说明修改");
        Check(!history.CanRedo && history.Language == "schinese", "Branch inherited the abandoned template language");
        history.Record("原说明修改", "english");
        Check(history.CanUndo && history.Undo() == "原说明修改" && history.Language == "schinese",
            "Language-only changes cannot be undone");
    }),
    ("nested input scrolling forwards unused wheel events and retains actual text scrolling", () =>
    {
        Check(InputScrollPolicy.ForwardToPage(true, false, 1000, 200, .5f, -1), "Unfocused input swallowed page scroll");
        Check(InputScrollPolicy.ForwardToPage(true, true, 100, 200, 0, -1), "Short text swallowed scroll");
        Check(!InputScrollPolicy.ForwardToPage(true, true, 1000, 200, .5f, -1), "Long focused text lost its scroll");
        Check(InputScrollPolicy.ForwardToPage(true, true, 1000, 200, 0, 1) &&
            InputScrollPolicy.ForwardToPage(true, true, 1000, 200, 1, -1), "Text boundaries swallowed page scroll");
        Check(!InputScrollPolicy.ForwardToPage(true, true, 1000, 200, 0, -1) &&
            !InputScrollPolicy.ForwardToPage(true, true, 1000, 200, 1, 1), "Inward text scroll forwarded twice");
        Check(!InputScrollPolicy.ForwardToPage(false, false, 100, 200, 0, -1) &&
            !InputScrollPolicy.ForwardToPage(true, false, 100, 200, 0, 0), "Standalone or zero-delta input was hijacked");
    }),
    ("custom templates round trip edit delete and preserve built-ins", () =>
    {
        using var f = new Fixture();
        var store = new TemplateStore(Path.Combine(f.Root, "templates"));
        var templates = store.Load();
        var preset = templates.First(t => t.Kind == TemplateKind.ChangeNote).Copy();
        preset.BuiltIn = false; preset.Id = Guid.NewGuid().ToString("N"); preset.Name = "我的 <模板> & XML";
        preset.Body = "[b]{Version}[/b]\n更新内容";
        templates.Add(preset);
        store.Save(templates);
        var loaded = store.Load();
        Check(loaded.Count == 5 && loaded.Last().Name == preset.Name && loaded.Last().Body == preset.Body, "Template XML roundtrip");
        loaded.Last().Body = "edited";
        store.Save(loaded);
        Check(store.Load().Last().Body == "edited", "Template edit not saved");
        store.Save(store.Load().Where(t => t.Id != preset.Id));
        Check(store.Load().Count == 4 && store.Load().All(t => t.BuiltIn), "Delete changed built-ins");
    }),
    ("template expansion is single pass and keeps mod names from injecting BBCode", () =>
    {
        var template = new TextTemplate { Title = "{ModName}", Body = "[b]{ModName}[/b] {Version} {Author} {ModId} {Date} {Unknown}" };
        var mod = new LocalMod { Name = "A[b]{Version}", Version = "1.2.3", Author = "测试", Id = "test.mod" };
        var fill = TemplateStore.Render(template, mod, new DateTime(2026, 10, 29));
        Check(fill.Title == mod.Name && fill.Body.StartsWith("[b]A［b］{Version}[/b]"), "Expansion reprocessed values or injected BBCode");
        Check(fill.Body.Contains("1.2.3 测试 test.mod 2026-10-29 {Unknown}"), "Incorrect template variables");
    }),
    ("corrupt or missing user templates with backups are not silently replaced", () =>
    {
        using var f = new Fixture();
        var directory = Path.Combine(f.Root, "templates");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "text-templates.xml");
        var store = new TemplateStore(directory);
        File.WriteAllText(path, "<wrong />");
        Throws(() => store.Load());
        Check(File.ReadAllText(path) == "<wrong />", "Corrupt templates were overwritten");
        File.Move(path, path + ".bak");
        Throws(() => store.Load());
        var invalid = new TextTemplate { Id = Guid.NewGuid().ToString("N"), Name = "", Body = "x" };
        Throws(() => store.Save(new[] { invalid }));
        Check(!File.Exists(path), "Invalid template wrote a user file");
    }),
    ("Steam catalog extracts actual values, localized names and filters admin tags", () =>
    {
        var body = new JObject
        {
            ["workshopConfig"] = new JObject { ["appid"] = UploadSession.AppId },
            ["declaredTags"] = new JObject
            {
                ["readytouse_tags"] = new JArray(new JObject
                {
                    ["name"] = "Type", ["tags"] = new JArray(
                        new JObject { ["name"] = "tools", ["display_name"] = "工具", ["admin_only"] = false },
                        new JObject { ["name"] = "Official", ["display_name"] = "官方", ["admin_only"] = true },
                        new JObject { ["name"] = "tools", ["display_name"] = "duplicate" })
                })
            }
        };
        string Page() => "<html><script type='application/json' id='valve-ssr-data'>" +
            new JObject { ["loaderData"] = new JArray("{}", body.ToString()) } + "</script></html>";
        var result = TagCatalog.Parse(Page());
        Check(result.Count == 1 && result[0].Name == "tools" && result[0].Label == "工具", "Incorrect tag catalog");
        body["workshopConfig"]["appid"] = 1;
        Throws(() => TagCatalog.Parse(Page()));
        Throws(() => TagCatalog.Parse("<html>login required</html>"));
    }),
    ("rule entries retain old delimiter format", () =>
    {
        Check(UploadMetadata.Rules(" private;*.pdb\r\n temp/* \n").SequenceEqual(new[] { "private", "*.pdb", "temp/*" }), "Rules migration");
        Check(UploadMetadata.LanguageName("schinese").Contains("简体"), "Simplified Chinese label");
        Check(UploadMetadata.LanguageName("tchinese").Contains("繁體"), "Traditional Chinese label");
    }),
    ("community tag counts deduplicate item IDs and repeated tag spellings", () =>
    {
        var catalog = new CommunityTagCatalog();
        catalog.Add(11, new[]
        {
            new WorkshopTag { Name = "UI", Label = "界面" },
            new WorkshopTag { Name = "ui", Label = "duplicate" },
            new WorkshopTag { Name = "Gameplay" }, new WorkshopTag { Name = "" }
        });
        catalog.Add(11, new[] { new WorkshopTag { Name = "UI" }, new WorkshopTag { Name = "unexpected" } });
        catalog.Add(12, new[] { new WorkshopTag { Name = "ui" } });
        catalog.Add(0, new[] { new WorkshopTag { Name = "invalid" } });
        var tags = catalog.Snapshot();
        Check(catalog.ItemCount == 2 && tags.Count == 2, "Duplicate items changed the catalog");
        Check(tags[0].Name == "UI" && tags[0].Label == "界面" && tags[0].Uses == 2 && tags[1].Uses == 1, "Incorrect usage totals");
    }),
    ("tag choices merge official and community values while retaining unlisted selections", () =>
    {
        var official = new[] { new WorkshopTag { Name = "tools", Label = "工具" } };
        var community = new[] { new WorkshopTag { Name = "Tools", Uses = 9 }, new WorkshopTag { Name = "UI", Uses = 3 } };
        var chosen = new HashSet<string>(new[] { "TOOLS", "本地标签" }, StringComparer.OrdinalIgnoreCase);
        var all = TagChoices.Filter(official, community, chosen, TagView.All, "");
        Check(all.Count == 3 && all[0].Label == "工具" && all[0].Official && all[0].Community && all[0].Uses == 9,
            "Official name/localization did not merge");
        Check(TagChoices.Filter(official, community, chosen, TagView.Community, "").Single().Name == "UI", "Community view duplicates official tags");
        Check(TagChoices.Filter(official, community, chosen, TagView.Selected, "").Count == 2, "Unlisted selections lost");
        Check(TagChoices.Filter(official, community, chosen, TagView.All, "工具").Single().Official, "Localized search");
        Check(TagChoices.Filter(official, community, chosen, TagView.All, "ui").Single().Name == "UI", "Canonical search");
        Check(TagChoices.Filter(official, community, chosen, TagView.All, "nothing").Count == 0, "Search empty state");
    }),
    ("large tag catalogs page without dropping selections or creating empty extra pages", () =>
    {
        var tags = Enumerable.Range(0, 10000).Select(i => new WorkshopTag { Name = "tag-" + i, Uses = 10000 - i });
        var chosen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tag-9999" };
        var all = TagChoices.Filter(Array.Empty<WorkshopTag>(), tags, chosen, TagView.All, "");
        Check(TagChoices.PageCount(all.Count) == 250, "Page count");
        int page = 249;
        var last = TagChoices.Page(all, ref page);
        Check(last.Count == 40 && last.Last().Name == "tag-9999" && chosen.Contains("tag-9999"), "Last page/selection lost");
        var filtered = TagChoices.Filter(Array.Empty<WorkshopTag>(), tags, chosen, TagView.Selected, "");
        Check(TagChoices.Page(filtered, ref page).Count == 1 && page == 0, "Page not clamped after filtering");
        page = -1;
        Check(TagChoices.Page(new List<TagChoice>(), ref page).Count == 0 && page == 0, "Empty catalog page");
    }),
    ("formatting respects reverse selections and insertion caret", () =>
    {
        var edit = TextEdit.Wrap("a中文z", 3, 1, "[b]", "[/b]");
        Check(edit.Value == "a[b]中文[/b]z" && edit.Start == 4 && edit.End == 6, "Reverse selection");
        edit = TextEdit.Wrap("abc", 1, 1, "[i]", "[/i]");
        Check(edit.Value == "a[i][/i]bc" && edit.Start == 4 && edit.End == 4, "Caret wrap");
    }),
    ("editor undo redo and branching retain exact text", () =>
    {
        var history = new EditHistory("initial");
        history.Record("one"); history.Record("two");
        Check(history.Undo() == "one" && history.Redo() == "two", "Undo redo");
        history.Undo(); history.Record("branch");
        Check(!history.CanRedo && history.Undo() == "one", "Edit branch");
        for (int i = 0; i < 120; i++) history.Record(i.ToString());
        Check(history.Undo() == "118", "History cap");
    }),
    ("BBCode preview uses parser and escapes TMP input without changing source", () =>
    {
        var source = "[b]中文 [i]test[/i][/b] <size=999>literal</size>";
        var result = BbCodePreview.Render(source);
        Check(result.Contains("<b>中文") && result.Contains("<i>test</i>") && !result.Contains("<size=999>"), result);
        Check(source.Contains("[b]"), "Preview altered source");
        result = BbCodePreview.Render("[url=https://example.com]link[/url][img]https://example.com/a.png[/img]");
        Check(result.Contains("link") && result.Contains("图片") && !result.Contains("<link="), result);
    }),
    ("code stays literal and lists remain readable in preview", () =>
    {
        var result = BbCodePreview.Render("[code]arr[i] <b>[/code]\n[list][*]One[*]Two[/list]");
        Check(result.Contains("arr[i]") && result.Contains("＜b＞") && result.Contains("One") && result.Contains("Two"), result);
        result = BbCodePreview.Render(new string('[', 600));
        Check(result.Length == 600, "Preview complexity guard");
    }),
    ("manifest and XML metadata round trip", () =>
    {
        using var f = new Fixture();
        var m = f.Store.LoadMetadata(f.Mod);
        m.Title = "中文 & <测试>";
        m.Description = "first\n[b]second[/b] <tag>";
        m.Tags = "utility,utility;UI，中文";
        m.Visibility = Visibility.Unlisted;
        m.IncludeContent = false;
        f.Store.SaveMetadata(f.Mod, m);
        f.Store.SaveMetadata(f.Mod, m);
        var r = f.Store.LoadMetadata(f.Mod);
        Check(r.Title == m.Title && r.Description == m.Description && r.TagList.Length == 3 &&
              r.Visibility == Visibility.Unlisted && !r.IncludeContent, "Metadata round trip");
        Check(File.Exists(Path.Combine(f.Mod.Directory, ProjectStore.RecordFolder, "upload.xml.bak")), "Atomic backup");
    }),
    ("UTF8 title and description limits", () =>
    {
        var m = new UploadMetadata { Title = new string('中', 42) };
        m.Validate();
        m.Title += "中";
        Throws(m.Validate);
        m.Title = "ok"; m.Description = new string('a', 8000);
        Throws(m.Validate);
    }),
    ("scan excludes malformed mods without losing valid mods", () =>
    {
        using var f = new Fixture();
        Directory.CreateDirectory(Path.Combine(f.Root, "invalid"));
        File.WriteAllText(Path.Combine(f.Root, "invalid", "manifest.xml"), "<Mod>");
        var errors = new List<string>();
        Check(ProjectStore.Scan(f.Root, errors).Count == 1 && errors.Count == 1, "Scan");
    }),
    ("DTD and escaping manifest paths are rejected", () =>
    {
        using var f = new Fixture();
        Throws(() => ProjectStore.Inside(f.Root, "../escape.dll"));
        File.WriteAllText(Path.Combine(f.Mod.Directory, "manifest.xml"),
            "<!DOCTYPE Mod [<!ENTITY x SYSTEM 'file:///not-read'>]><Mod><ID>&x;</ID></Mod>");
        Throws(() => ProjectStore.ReadMod(f.Mod.Directory));
    }),
    ("package filtering retains nested game assets", () =>
    {
        using var f = new Fixture();
        f.Write("assets/sprites/item.bytes", "sprite");
        f.Write("src/Plugin.cs", "source");
        f.Write("obj/build.dll", "build");
        f.Write(".git/config", "private");
        f.Write("backup_save/slot.es3", "private");
        f.Write("logs/log.txt", "private");
        f.Write(".ps-workshop-uploader/upload.xml", "private");
        f.Write(".env", "private");
        f.Write("private/secret.txt", "private");
        var m = f.Metadata; m.Exclude = "private";
        using var p = f.Build(m);
        Check(p.Files.Count == 3 && p.Files.Any(x => x.Path == "assets/sprites/item.bytes"), "Unexpected package contents");
        p.ValidateStaging();
        Check(p.ContentHash.Length == 64, "Fingerprint");
    }),
    ("excluding a declared assembly aborts packaging and removes partial stage", () =>
    {
        using var f = new Fixture();
        var m = f.Metadata; m.Exclude = "*.dll";
        Throws(() => f.Build(m));
        Check(!Directory.EnumerateDirectories(f.Stage).Any(), "Partial stage leaked");
    }),
    ("staging isolates source edits and detects staged changes", () =>
    {
        using var f = new Fixture();
        using var p = f.Build();
        f.Write("Test.dll", "changed after preview");
        p.ValidateStaging();
        File.WriteAllText(Path.Combine(p.ContentPath, "Test.dll"), "tampered");
        Throws(p.ValidateStaging);
    }),
    ("unreviewed extra files cannot enter staging", () =>
    {
        using var f = new Fixture();
        using var p = f.Build();
        File.WriteAllText(Path.Combine(p.ContentPath, "extra.txt"), "unreviewed");
        Throws(p.ValidateStaging);
    }),
    ("valid cover is staged separately and protected", () =>
    {
        using var f = new Fixture();
        f.WriteBytes("cover.png", Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Wl6GQAAAABJRU5ErkJggg=="));
        var m = f.Metadata; m.Preview = "cover.png";
        using var p = f.Build(m);
        Check(p.PreviewPath != null && !p.PreviewPath.StartsWith(p.ContentPath), "Preview location");
        File.AppendAllText(p.PreviewPath, "changed");
        Throws(p.ValidateStaging);
    }),
    ("missing, oversized and invalid covers are rejected", () =>
    {
        using var f = new Fixture();
        var m = f.Metadata; m.Preview = "missing.png";
        Throws(() => f.Build(m));
        f.Write("wrong.png", "not PNG"); m.Preview = "wrong.png";
        Throws(() => f.Build(m));
        f.WriteBytes("big.png", new byte[1024 * 1024]); m.Preview = "big.png";
        Throws(() => f.Build(m));
    }),
    ("metadata-only requires an existing ID and stages no content", () =>
    {
        using var f = new Fixture();
        var m = f.Metadata; m.IncludeContent = false;
        Throws(() => f.Build(m));
        var state = f.State; state.ItemId = 123;
        using var p = f.Build(m, state);
        Check(p.Files.Count == 0 && p.ContentPath == null, "Metadata-only staging");
    }),
    ("binding identity and corrupt records fail closed", () =>
    {
        using var f = new Fixture();
        var state = f.State; state.ItemId = 123;
        f.Store.SaveBinding(f.Mod, state);
        var path = Path.Combine(f.Mod.Directory, ProjectStore.RecordFolder, "state.xml");
        var doc = XDocument.Load(path);
        doc.Root.SetAttributeValue("appId", 123);
        doc.Save(path);
        Throws(() => f.Store.LoadBinding(f.Mod));
        f.Store.SaveBinding(f.Mod, state);
        doc = XDocument.Load(path); doc.Root.Element("ItemId").Remove(); doc.Save(path);
        Throws(() => f.Store.LoadBinding(f.Mod));
    }),
    ("missing main binding with existing backup is not treated as new", () =>
    {
        using var f = new Fixture();
        f.Store.SaveBinding(f.Mod, f.State);
        f.Store.SaveBinding(f.Mod, f.State);
        File.Delete(Path.Combine(f.Mod.Directory, ProjectStore.RecordFolder, "state.xml"));
        Throws(() => f.Store.LoadBinding(f.Mod));
    }),
    ("new upload saves ID before sending content", () =>
    {
        using var f = new Fixture();
        var store = new FakeStore(f.Mod.Id); var steam = new FakeSteam();
        var s = new UploadSession(steam, store);
        using var p = f.Build();
        s.Start(p);
        Check(s.Busy && store.Value.CreationPending && steam.CreateCount == 1, "Pending intent not persisted");
        steam.CompleteCreate(123);
        Check(store.Value.ItemId == 123 && !store.Value.CreationPending && steam.SubmitCount == 1, "ID not persisted before submit");
        steam.CompleteSubmit();
        Check(!s.Busy && store.Value.LastUploadedUtc.Length > 0 && store.Value.ContentHash == p.ContentHash
            && s.CompletedItemId == 123, "Receipt and completion link not saved");
    }),
    ("legal acceptance retains ID and avoids premature submit", () =>
    {
        using var f = new Fixture();
        var store = new FakeStore(f.Mod.Id); var steam = new FakeSteam();
        var s = new UploadSession(steam, store);
        using var p = f.Build();
        s.Start(p); steam.CompleteCreate(234, legal: true);
        Check(!s.Busy && s.LegalRequired && store.Value.ItemId == 234 && steam.SubmitCount == 0, "Legal branch");
    }),
    ("uncertain create blocks duplicate creation across sessions", () =>
    {
        using var f = new Fixture();
        var steam = new FakeSteam(); var s = new UploadSession(steam, f.Store);
        using var p = f.Build();
        s.Start(p);
        steam.CreateDone(new SteamReply { Error = "timeout", Uncertain = true });
        Check(!s.Busy && f.Store.LoadBinding(f.Mod).CreationPending, "Lost pending intent");
        Throws(() => f.Build());
        Throws(() => new UploadSession(steam, f.Store).Start(p));
        Check(steam.CreateCount == 1, "Duplicate created");
    }),
    ("known create rejection permits a deliberate retry", () =>
    {
        using var f = new Fixture();
        var store = new FakeStore(f.Mod.Id); var steam = new FakeSteam(); var s = new UploadSession(steam, store);
        using var p = f.Build();
        s.Start(p); steam.CreateDone(new SteamReply { Error = "access denied" });
        Check(!s.Busy && !store.Value.CreationPending, "Known failure pending");
        s.Start(p);
        Check(steam.CreateCount == 2, "Retry blocked");
    }),
    ("failed binding persistence stops upload with recoverable ID", () =>
    {
        using var f = new Fixture();
        var store = new FakeStore(f.Mod.Id) { FailBoundSave = true };
        var steam = new FakeSteam(); var s = new UploadSession(steam, store);
        using var p = f.Build();
        s.Start(p); steam.CompleteCreate(456);
        Check(!s.Busy && s.LastItemId == 456 && s.Status.Contains("456") && steam.SubmitCount == 0, "Lost recovery ID");
        Check(store.Value.CreationPending && store.Value.ItemId == 0, "Pending state incorrectly cleared");
        Throws(() => s.Start(p));
    }),
    ("wrong author or app is rejected for bind and update", () =>
    {
        foreach (var wrongApp in new[] { true, false })
        {
            using var f = new Fixture();
            var store = new FakeStore(f.Mod.Id);
            var steam = new FakeSteam(); var s = new UploadSession(steam, store);
            s.Bind(f.Mod, 777);
            steam.QueryDone(new RemoteItem { Id = 777, ConsumerApp = wrongApp ? 1u : UploadSession.AppId, Owner = wrongApp ? 42ul : 43ul }, null);
            Check(!s.Busy && store.Value.ItemId == 0, "Wrong binding accepted");
            store.Value.ItemId = 777;
            using var p = f.Build(state: store.Value.Copy());
            s.Start(p);
            steam.QueryDone(new RemoteItem { Id = 777, ConsumerApp = wrongApp ? 1u : UploadSession.AppId, Owner = wrongApp ? 42ul : 43ul }, null);
            Check(!s.Busy && steam.SubmitCount == 0, "Wrong update submitted");
        }
    }),
    ("failed update retry uses saved ID and never creates another item", () =>
    {
        using var f = new Fixture();
        var store = new FakeStore(f.Mod.Id); store.Value.ItemId = 888;
        var steam = new FakeSteam(); var s = new UploadSession(steam, store);
        using var p = f.Build(state: store.Value.Copy());
        s.Start(p); steam.CompleteQuery(888);
        steam.SubmitDone(new SteamReply { Error = "timeout", Uncertain = true });
        Check(!s.Busy && store.Value.LastUploadedUtc == "" && store.Value.ItemId == 888, "False receipt");
        s.Start(p); steam.CompleteQuery(888); steam.CompleteSubmit();
        Check(steam.CreateCount == 0 && steam.SubmitCount == 2 && store.Value.LastUploadedUtc != "", "Retry");
    }),
    ("pending creation can be recovered by verifying an existing ID", () =>
    {
        using var f = new Fixture();
        var store = new FakeStore(f.Mod.Id); store.Value.CreationPending = true;
        var steam = new FakeSteam(); var s = new UploadSession(steam, store);
        s.Bind(f.Mod, 999); steam.CompleteQuery(999);
        Check(!s.Busy && store.Value.ItemId == 999 && !store.Value.CreationPending, "Recovery bind");
    }),
    ("explicit no-item confirmation resolves only an idle pending creation", () =>
    {
        using var f = new Fixture();
        var store = new FakeStore(f.Mod.Id); store.Value.CreationPending = true;
        var steam = new FakeSteam(); var s = new UploadSession(steam, store);
        s.ResolveUncreated(f.Mod);
        Check(!store.Value.CreationPending, "Explicit confirmation did not clear pending state");
        Throws(() => s.ResolveUncreated(f.Mod));
        using var p = f.Build();
        s.Start(p);
        Throws(() => s.ResolveUncreated(f.Mod));
        Check(store.Value.CreationPending, "Active creation was cleared");
    }),
    ("successful submit requiring legal acceptance saves no success receipt", () =>
    {
        using var f = new Fixture();
        var store = new FakeStore(f.Mod.Id); store.Value.ItemId = 73;
        var steam = new FakeSteam(); var s = new UploadSession(steam, store);
        using var p = f.Build(state: store.Value.Copy());
        s.Start(p); steam.CompleteQuery(73);
        steam.SubmitDone(new SteamReply { Ok = true, ItemId = 73, LegalRequired = true });
        Check(!s.Busy && s.LegalRequired && store.Value.ItemId == 73 && store.Value.LastUploadedUtc == ""
            && s.CompletedItemId == 0, "False legal success");
    }),
    ("upload plan preserves the metadata that was reviewed", () =>
    {
        using var f = new Fixture();
        var m = f.Metadata;
        using var p = f.Build(m);
        m.Title = "Changed after preview"; m.Visibility = Visibility.Public; m.IncludeContent = false;
        Check(p.Metadata.Title == "Test" && p.Metadata.Visibility == Visibility.Private && p.Metadata.IncludeContent, "Mutable reviewed metadata");
    }),
    ("concurrent submit and binding changes after preview are rejected", () =>
    {
        using var f = new Fixture();
        var store = new FakeStore(f.Mod.Id); store.Value.ItemId = 42;
        var steam = new FakeSteam(); var s = new UploadSession(steam, store);
        using var p = f.Build(state: store.Value.Copy());
        store.Value.ItemId = 43; Throws(() => s.Start(p));
        store.Value.ItemId = 42; s.Start(p); Throws(() => s.Start(p)); Throws(() => s.Bind(f.Mod, 43));
    }),
    ("metadata update leaves the successful content fingerprint intact", () =>
    {
        using var f = new Fixture();
        var store = new FakeStore(f.Mod.Id); store.Value.ItemId = 91; store.Value.ContentHash = "old";
        var steam = new FakeSteam(); var s = new UploadSession(steam, store);
        var m = f.Metadata; m.IncludeContent = false;
        using var p = f.Build(m, store.Value.Copy());
        s.Start(p); steam.CompleteQuery(91); steam.CompleteSubmit();
        Check(store.Value.ContentHash == "old", "Metadata overwrote content receipt");
    }),
    ("Steam unavailable never changes binding or creates a remote item", () =>
    {
        using var f = new Fixture();
        var store = new FakeStore(f.Mod.Id); var steam = new FakeSteam { Available = false };
        var s = new UploadSession(steam, store); using var p = f.Build();
        Throws(() => s.Start(p));
        Check(!s.Busy && !store.Value.CreationPending && steam.CreateCount == 0, "Offline mutation");
    }),
    ("manifest root element name is ignored like the game loader", () =>
    {
        using var f = new Fixture();
        f.Write("manifest.xml", "<?xml version=\"1.0\"?><manifest><ID>wrapped.mod</ID><Name>Wrapped</Name>" +
            "<Author>A</Author><ModVersion>1.2</ModVersion><Description>D</Description>" +
            "<Assemblies><Assembly> Test.dll </Assembly></Assemblies></manifest>");
        var mod = ProjectStore.ReadMod(f.Mod.Directory);
        Check(mod.Id == "wrapped.mod" && mod.Name == "Wrapped" && mod.Author == "A" && mod.Version == "1.2" &&
            mod.Description == "D" && mod.Assemblies.SequenceEqual(new[] { "Test.dll" }), "Wrapped manifest misread");
        var errors = new List<string>();
        var found = ProjectStore.Scan(f.Root, errors);
        Check(found.Count == 1 && found[0].Id == "wrapped.mod" && errors.Count == 0, "Wrapped mod missing from scan");
        // Lower-case <mod> was rejected by the old exact-name check too; the game accepts it.
        f.Write("manifest.xml", "<mod><ID>lower.mod</ID><Assemblies><Assembly>Test.dll</Assembly></Assemblies></mod>");
        Check(ProjectStore.ReadMod(f.Mod.Directory).Id == "lower.mod", "Lower-case root rejected");
    }),
    ("scan descends through intermediate wrapper folders to find a nested mod", () =>
    {
        using var f = new Fixture();
        var payload = Path.Combine(f.Root, "DownloadedMod", "ModName-1.2.3", "ModName");
        Directory.CreateDirectory(payload);
        File.WriteAllText(Path.Combine(payload, "manifest.xml"),
            "<Mod><ID>wrapped.nested.mod</ID><Name>Nested</Name><Assemblies><Assembly>Nested.dll</Assembly></Assemblies></Mod>");
        File.WriteAllText(Path.Combine(payload, "Nested.dll"), "dummy");
        // Ignored folders must not produce phantom mods even if they carry a manifest.
        var ignored = Path.Combine(f.Root, "DownloadedMod", "bin", "Fake");
        Directory.CreateDirectory(ignored);
        File.WriteAllText(Path.Combine(ignored, "manifest.xml"),
            "<Mod><ID>ignored.mod</ID><Assemblies><Assembly>X.dll</Assembly></Assemblies></Mod>");
        var errors = new List<string>();
        var found = ProjectStore.Scan(f.Root, errors);
        Check(found.Count == 2 && found.Any(m => m.Id == "wrapped.nested.mod" &&
            Path.GetFullPath(m.Directory) == Path.GetFullPath(payload)), "Nested mod missing: " +
            string.Join(", ", found.Select(m => m.Id)));
        Check(errors.Count == 0, "Unexpected scan errors: " + string.Join("; ", errors));
        // A malformed JSON manifest next to its dll is still reported as a broken mod instead
        // of being skipped without any trace.
        var broken = Path.Combine(f.Root, "DownloadedMod", "BrokenJsonMod");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "broken.json"), "{ not valid json");
        File.WriteAllText(Path.Combine(broken, "Broken.dll"), "dummy");
        var brokenErrors = new List<string>();
        var foundWithBroken = ProjectStore.Scan(f.Root, brokenErrors);
        Check(foundWithBroken.Count == 2 && brokenErrors.Count == 1 &&
              brokenErrors[0].Contains("BrokenJsonMod"), "broken JSON mod silently skipped: " +
              string.Join("; ", brokenErrors));
    }),
    ("manifest IDs are trimmed and limited to 64 characters like the game loader", () =>
    {
        using var f = new Fixture();
        var accepted = new string('a', 64);
        f.Write("manifest.xml", "<manifest><ID>  " + accepted + "  </ID>" +
            "<Assemblies><Assembly>Test.dll</Assembly></Assemblies></manifest>");
        Check(ProjectStore.ReadMod(f.Mod.Directory).Id == accepted, "Trimmed 64-character ID rejected");
        f.Write("manifest.xml", "<Mod><ID>" + new string('b', 65) + "</ID>" +
            "<Assemblies><Assembly>Test.dll</Assembly></Assemblies></Mod>");
        Throws(() => ProjectStore.ReadMod(f.Mod.Directory));
        f.Write("manifest.xml", "<Mod><ID>.hidden</ID><Assemblies><Assembly>Test.dll</Assembly></Assemblies></Mod>");
        Throws(() => ProjectStore.ReadMod(f.Mod.Directory));
    }),
    ("manifest problems the game rejects are warned about without blocking the upload", () =>
    {
        using var f = new Fixture();
        f.Write("manifest.xml", "<manifest><ID>" + f.Mod.Id + "</ID>" +
            "<Assemblies><Assembly>Test.dll</Assembly></Assemblies></manifest>");
        using (var plan = f.Build())
        {
            Check(plan.Warnings.Count == 1 && plan.Warnings[0].Contains("Capabilities"),
                "Missing <Capabilities> not warned: " + string.Join("; ", plan.Warnings));
            Check(plan.Files.Any(x => x.Path == "manifest.xml"), "Warning blocked packaging");
        }
        f.Write("manifest.xml", "<manifest><ID>" + f.Mod.Id + "</ID></manifest>");
        using (var plan = f.Build())
            Check(plan.Warnings.Any(w => w.Contains("Assemblies")), "Missing <Assemblies> not warned");
        f.Write("manifest.xml", "<manifest><ID>" + f.Mod.Id + "</ID><Assemblies></Assemblies></manifest>");
        using (var plan = f.Build())
            Check(plan.Warnings.Any(w => w.Contains("Assemblies")), "Empty <Assemblies> not warned");
        f.Write("manifest.xml", "<Mod><ID>" + f.Mod.Id + "</ID>" +
            "<Assemblies><Assembly>Test.dll</Assembly></Assemblies><Capabilities/></Mod>");
        using (var plan = f.Build())
            Check(plan.Warnings.Count == 0, "Valid manifest produced warnings: " + string.Join("; ", plan.Warnings));
    })
};
var failed = 0;
foreach (var (name, action) in tests)
{
    try { action(); Console.WriteLine("PASS " + name); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e); }
}
Console.WriteLine($"{tests.Count - failed}/{tests.Count} passed");
return failed == 0 ? 0 : 1;

static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
static void Throws(Action action)
{
    try { action(); }
    catch { return; }
    throw new Exception("Expected rejection");
}

static void Compatibility(string gameDir, string dll, string manifestPath)
{
    var managed = Path.Combine(gameDir, "Probably Stolen_Data", "Managed");
    AssemblyLoadContext.Default.Resolving += (_, name) =>
    {
        var path = Path.Combine(managed, name.Name + ".dll");
        return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
    };
    var game = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(managed, "Assembly-CSharp.dll"));
    var mod = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(dll));
    var types = mod.GetTypes();
    var iconNames = new[] { "undo", "redo", "bold", "italic", "underline", "strike", "list", "ordered", "quote", "code",
        "check", "previous", "next" };
    foreach (var icon in iconNames)
    {
        using var stream = mod.GetManifestResourceStream("ProbablyStolenWorkshopUploader.Assets." + icon + ".png");
        Check(stream != null, "Missing embedded icon: " + icon);
        var header = new byte[24];
        Check(stream.Read(header, 0, header.Length) == 24 && header.Take(8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}) &&
            header[19] == 72 && header[23] == 72, "Invalid embedded PNG: " + icon);
    }
    Console.WriteLine("PASS all 13 embedded raster toolbar icons");
    Check(types.Count(t => t.GetInterfaces().Any(i => i.Name == "IMod")) == 1, "IMod entry");
    Check(types.Single(t => t.Name == "ModsPanelEntry").GetCustomAttributesData()
        .Any(a => a.AttributeType.Name == "HarmonyPatch" && a.ConstructorArguments.Count == 2
            && a.ConstructorArguments[0].Value is Type t && t == game.GetType("ModUIManager")
            && (string)a.ConstructorArguments[1].Value == "OpenPanel"), "Native entry hook");
    Check(game.GetType("ModUIManager").GetMethod("OpenPanel") != null, "Hook target");
    var inputType = mod.GetType("ProbablyStolenWorkshopUploader.UploaderTextInput")
        .GetMethod("Initialize", BindingFlags.NonPublic | BindingFlags.Instance).GetParameters()[0].ParameterType;
    Check(inputType.GetMethod("KeyPressed", BindingFlags.NonPublic | BindingFlags.Instance)?.GetParameters()
        .Single().ParameterType.FullName == "UnityEngine.Event", "Text key hook target");
    Check(inputType.GetMethod("Append", BindingFlags.NonPublic | BindingFlags.Instance, null,
        new[] { typeof(string) }, null) != null, "Text paste hook target");
    Console.WriteLine("PASS shipped TMP source-index key and paste hook signatures");
    game.GetType("ModLoader").GetField("gameAssemblyNames", BindingFlags.Static | BindingFlags.NonPublic)
        .SetValue(null, Directory.GetFiles(managed, "*.dll").Select(Path.GetFileNameWithoutExtension)
            .ToHashSet(StringComparer.OrdinalIgnoreCase));
    Check(game.GetType("ModConfigWindow").GetMethod("Open").ReturnType.Name == "CustomUIWindow", "Settings hook target");
    var dialog = mod.GetType("ProbablyStolenWorkshopUploader.WindowsFilePicker+OpenFileName");
    Check(Marshal.SizeOf(dialog) == 152, "x64 OPENFILENAME size");
    var manifest = XDocument.Load(manifestPath).Root;
    var assemblies = manifest.Element("Assemblies").Elements("Assembly")
        .Select(e => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dll)), e.Value)).ToArray();
    Check(assemblies.All(File.Exists), "Missing packaged dependency");
    // Scan a staged folder holding only the declared assemblies: the installed mod folder has no
    // satellite resource DLLs, and scanning bin/ would report them as unlisted payload files.
    var scanRoot = Path.Combine(AppContext.BaseDirectory, "compat-scan-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(scanRoot);
    var stagedAssemblies = assemblies.Select(a =>
    {
        var copy = Path.Combine(scanRoot, Path.GetFileName(a));
        File.Copy(a, copy, true);
        return copy;
    }).ToArray();
    try
    {
        var scanMethod = game.GetType("ModScanner").GetMethod("Scan");
        var scanArgs = scanMethod.GetParameters().Length == 4
            ? new object[] { stagedAssemblies, null, scanRoot, true }
            : new object[] { stagedAssemblies, null };
        var result = scanMethod.Invoke(null, scanArgs);
        var rt = result.GetType();
        foreach (var field in rt.GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            var value = field.GetValue(result);
            Console.WriteLine("SCAN " + field.Name + ": " + (value is System.Collections.IEnumerable sequence && value is not string
                ? string.Join(", ", sequence.Cast<object>()) : value));
        }
        var hardFlags = (System.Collections.IEnumerable)rt.GetField("HardFlags").GetValue(result);
        foreach (var flag in hardFlags)
        {
            var flagType = flag.GetType();
            Console.WriteLine("HARDFLAG " + string.Join(" | ", flagType.GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Select(f => f.Name + "=" + f.GetValue(flag))));
        }
        Check(!(bool)rt.GetProperty("Refused").GetValue(result), "Official scanner refused mod");
        Check(string.IsNullOrEmpty((string)rt.GetField("Error").GetValue(result)), "Scanner error");
        var declared = manifest.Element("Capabilities").Elements("Capability")
            .Select(x => x.Value).ToHashSet();
        var detected = ((System.Collections.IEnumerable)rt.GetField("Capabilities").GetValue(result)).Cast<string>().ToHashSet();
        Check(detected.SetEquals(declared), "Manifest capabilities differ: " + string.Join(",", detected));
        Console.WriteLine("PASS IMod / native entry / official scanner / exact capabilities");
    }
    finally { Directory.Delete(scanRoot, true); }

    var probe = Path.Combine(AppContext.BaseDirectory, "compat-manifest-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(probe);
    try
    {
        File.WriteAllText(Path.Combine(probe, "manifest.xml"),
            "<?xml version=\"1.0\"?><manifest><ID>probe.mod</ID>" +
            "<Assemblies><Assembly>Probe.dll</Assembly></Assemblies><Capabilities/></manifest>");
        File.WriteAllBytes(Path.Combine(probe, "Probe.dll"), new byte[] { 0 });
        var parseArgs = new object[] { probe, null };
        Check(game.GetType("ModLoader").GetMethod("ParseManifestForTools").Invoke(null, parseArgs) != null &&
            string.IsNullOrEmpty((string)parseArgs[1]), "Official loader rejected a <manifest> root: " + parseArgs[1]);
        Console.WriteLine("PASS official ModLoader accepts a non-<Mod> manifest root");
    }
    finally { Directory.Delete(probe, true); }

    var actualMod = ProjectStore.ReadMod(Path.Combine(gameDir, "Mods", "ProbablyStolenTools"));
    var oldHash = PackageBuilder.HashFile(Path.Combine(actualMod.Directory, "ProbablyStolenTools.dll"));
    var stageBase = Path.Combine(AppContext.BaseDirectory, "compat-staging");
    using (var package = PackageBuilder.Build(actualMod,
        new UploadMetadata { Title = actualMod.Name, Description = actualMod.Description },
        new BindingState { ModId = actualMod.Id }, stageBase))
    {
        package.ValidateStaging();
        Check(package.Files.Any(f => f.Path == "manifest.xml") && package.Files.Any(f => f.Path == "ProbablyStolenTools.dll"), "Real mod packaging");
        Console.WriteLine($"PASS read-only package of installed Tools: {package.Files.Count} files, {package.TotalBytes} bytes");
    }
    Check(oldHash == PackageBuilder.HashFile(Path.Combine(actualMod.Directory, "ProbablyStolenTools.dll")), "Installed Tools changed");
}

sealed class Fixture : IDisposable
{
    public readonly string Root = Path.Combine(AppContext.BaseDirectory, "PSWorkshopTests-" + Guid.NewGuid().ToString("N"));
    public readonly ProjectStore Store = new();
    public string Stage => Path.Combine(Root, "stage");
    public LocalMod Mod;
    public UploadMetadata Metadata => new() { Title = "Test" };
    public BindingState State => new() { ModId = Mod.Id };
    public Fixture()
    {
        Directory.CreateDirectory(Path.Combine(Root, "Test"));
        Mod = new LocalMod { Directory = Path.Combine(Root, "Test") };
        Write("manifest.xml", "<Mod><ID>test.mod</ID><Name>测试</Name><ModVersion>1.0</ModVersion><Assemblies><Assembly>Test.dll</Assembly></Assemblies></Mod>");
        Write("Test.dll", "dummy managed assembly");
        Mod = ProjectStore.ReadMod(Mod.Directory);
    }
    public void Write(string relative, string text)
    { var path = Path.Combine(Mod.Directory, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, text); }
    public void WriteBytes(string relative, byte[] data) => File.WriteAllBytes(Path.Combine(Mod.Directory, relative), data);
    public UploadPlan Build(UploadMetadata m = null, BindingState state = null) =>
        PackageBuilder.Build(Mod, m ?? Metadata, state ?? Store.LoadBinding(Mod), Stage);
    public void Dispose()
    {
        var resolved = Path.GetFullPath(Root);
        if (!resolved.StartsWith(Path.GetFullPath(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileName(resolved).StartsWith("PSWorkshopTests-")) throw new Exception("Invalid test cleanup path");
        Directory.Delete(resolved, true);
    }
}
sealed class FakeStore(string modId) : IBindingStore
{
    public BindingState Value = new() { ModId = modId };
    public bool FailBoundSave;
    public BindingState LoadBinding(LocalMod mod) => Value.Copy();
    public void SaveBinding(LocalMod mod, BindingState value)
    {
        if (FailBoundSave && value.ItemId != 0) throw new IOException("Simulated disk failure");
        Value = value.Copy();
    }
}
sealed class FakeSteam : IWorkshopBackend
{
    public bool Available { get; set; } = true;
    public ulong CurrentUser => 42;
    public string Progress => "test";
    public int CreateCount, SubmitCount;
    public Action<RemoteItem, string> QueryDone;
    public string QueryLanguage;
    public Action<SteamReply> CreateDone, SubmitDone;
    public void Query(ulong id, Action<RemoteItem, string> done, string language = null)
    { QueryDone = done; QueryLanguage = language; }
    public void Create(Action<SteamReply> done) { CreateCount++; CreateDone = done; }
    public void Submit(ulong id, UploadPlan p, Action<SteamReply> done) { SubmitCount++; SubmitDone = done; }
    public void CompleteQuery(ulong id) => QueryDone(new RemoteItem { Id = id, Owner = 42, ConsumerApp = UploadSession.AppId }, null);
    public void CompleteCreate(ulong id, bool legal = false) => CreateDone(new SteamReply { Ok = true, ItemId = id, LegalRequired = legal });
    public void CompleteSubmit() => SubmitDone(new SteamReply { Ok = true });
}
