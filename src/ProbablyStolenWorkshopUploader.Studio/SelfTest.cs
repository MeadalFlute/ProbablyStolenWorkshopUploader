using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Documents;
using ProbablyStolenWorkshopUploader.Core;
using ProbablyStolenWorkshopUploader.Studio.BbCode;
using ProbablyStolenWorkshopUploader.Studio.Services;

namespace ProbablyStolenWorkshopUploader.Studio
{
    /// <summary>Offline checks for the parts that are easy to regress: parser, renderer, diff, markdown.</summary>
    internal static class SelfTest
    {
        private static int failures;
        private static readonly StringBuilder Output = new StringBuilder();

        internal static int Run(string[] args)
        {
            var modPath = args.SkipWhile(a => a != "--mod").Skip(1).FirstOrDefault();

            Check("empty document", () =>
            {
                var doc = BbCodeParser.Parse("");
                Assert(doc.Issues.Count == 0, "no issues");
                var flow = BbCodeRenderer.Build(doc);
                Assert(flow.Blocks.Count >= 1, "at least one block");
            });

            Check("simple list has two items", () =>
            {
                var doc = BbCodeParser.Parse("[list]\n[*]one\n[*]two\n[/list]");
                Assert(doc.Issues.Count == 0, "issues: " + Describe(doc));
                var flow = BbCodeRenderer.Build(doc);
                var list = flow.Blocks.OfType<List>().FirstOrDefault();
                Assert(list != null, "list block");
                Assert(list.ListItems.Count == 2, "item count " + list.ListItems.Count);
                var first = TextOf(list.ListItems.First());
                Assert(first.Contains("one"), "first item text: [" + first + "]");
            });

            Check("headings and inline styles", () =>
            {
                var doc = BbCodeParser.Parse("[h1]Title[/h1]\n[b]bold[/b] [i]it[/i] [u]u[/u]");
                Assert(doc.Issues.Count == 0, "issues: " + Describe(doc));
                var flow = BbCodeRenderer.Build(doc);
                Assert(flow.Blocks.Count == 2, "blocks " + flow.Blocks.Count);
            });

            Check("unknown tag is literal and reported", () =>
            {
                var doc = BbCodeParser.Parse("[wat]x[/wat]");
                Assert(doc.Issues.Any(i => i.Kind == BbIssueKind.UnknownTag), "unknown tag issue");
                Assert(doc.Issues.Count == 1, "one issue, got " + doc.Issues.Count);
            });

            Check("unclosed tag reported once", () =>
            {
                var doc = BbCodeParser.Parse("[b]x");
                Assert(doc.Issues.Count == 1 && doc.Issues[0].Kind == BbIssueKind.UnclosedTag, Describe(doc));
            });

            Check("hr pair", () =>
            {
                var doc = BbCodeParser.Parse("a\n[hr][/hr]\nb");
                Assert(doc.Issues.Count == 0, Describe(doc));
            });

            Check("code block is raw", () =>
            {
                var doc = BbCodeParser.Parse("[code][b]not bold[/b][/code]");
                Assert(doc.Issues.Count == 0, Describe(doc));
                var flow = BbCodeRenderer.Build(doc);
                Assert(flow.Blocks.OfType<Paragraph>().Any(p => p.FontFamily.Source.Contains("Cascadia") ||
                                                                 p.FontFamily.Source.Contains("Consolas")),
                    "monospace code paragraph");
            });

            Check("diff summary", () =>
            {
                var lines = DiffEngine.Compute("a\nb\nc", "a\nB\nc");
                Assert(lines.Count(l => l.Kind == DiffKind.Added) == 1, "one added");
                Assert(lines.Count(l => l.Kind == DiffKind.Removed) == 1, "one removed");
            });

            Check("markdown conversion", () =>
            {
                var bb = MarkdownConverter.ToBbCode("# Title\n\n- one\n- two\n\n**bold** [link](https://example.com)");
                Assert(bb.Contains("[h1]Title[/h1]"), bb);
                Assert(bb.Contains("[list]") && bb.Contains("[*] one"), bb);
                Assert(bb.Contains("[b]bold[/b]"), bb);
                Assert(bb.Contains("[url=https://example.com]link[/url]"), bb);
            });

            Check("nested list renders", () =>
            {
                var doc = BbCodeParser.Parse("[list]\n[*]a\n[list]\n[*]b\n[/list]\n[*]c\n[/list]");
                Assert(doc.Issues.Count == 0, Describe(doc));
                var flow = BbCodeRenderer.Build(doc);
                var list = flow.Blocks.OfType<List>().FirstOrDefault();
                Assert(list != null && list.ListItems.Count == 2, "outer items " + (list?.ListItems.Count ?? -1));
            });

            Check("image renders as a block, not an inline overlay", () =>
            {
                var doc = BbCodeParser.Parse("[img]https://example.com/a.png[/img]\n下一段文字");
                var flow = BbCodeRenderer.Build(doc);
                var images = CountImageBlocks(flow.Blocks);
                Assert(images == 1, "image blocks " + images);
                Assert(flow.Blocks.OfType<Paragraph>().Any(p => p.Inlines.OfType<Run>().Any()),
                    "following paragraph survives");
            });

            Check("every change row navigates to a real page", () =>
            {
                var pages = new[] { "overview", "description", "changenote", "files", "tags", "publish" };
                foreach (ViewModels.FieldKey key in Enum.GetValues(typeof(ViewModels.FieldKey)))
                {
                    var page = ViewModels.Workspace.PageForField(key);
                    Assert(page != null, "no page for " + key);
                    Assert(pages.Contains(page), key + " → unknown page " + page);
                }
            });

            Check("change row command is wired", () =>
            {
                var item = new ViewModels.FieldChange();
                string visited = null;
                item.OpenCommand = new ViewModels.RelayCommand(() => visited = "tags");
                Assert(item.OpenCommand.CanExecute(null), "can execute");
                item.OpenCommand.Execute(null);
                Assert(visited == "tags", "command did not run");
            });

            RunSts2Checks();
            RunReviewChecks();
            RunScanChecks();

            if (!string.IsNullOrWhiteSpace(modPath) && Directory.Exists(modPath))
            {
                Check("real draft parses cleanly", () =>
                {
                    var mod = ProjectStore.ReadMod(modPath);
                    var metadata = new ProjectStore().LoadMetadata(mod);
                    var doc = BbCodeParser.Parse(metadata.Description);
                    Output.AppendLine("    language=" + metadata.Language +
                                       " bytes=" + Encoding.UTF8.GetByteCount(metadata.Description));
                    foreach (var issue in doc.Issues.Take(30))
                        Output.AppendLine("    issue: " + issue.Kind + " " + issue.Tag + " @" + issue.Position +
                                          " — " + issue.Message);
                    Assert(doc.Issues.Count == 0, doc.Issues.Count + " issues");
                    var flow = BbCodeRenderer.Build(doc);
                    var lists = flow.Blocks.OfType<List>().ToList();
                    Assert(lists.Count > 0, "at least one list");
                    foreach (var list in lists)
                    {
                        Assert(list.ListItems.Count > 0, "list with items");
                        foreach (var item in list.ListItems)
                        {
                            var text = TextOf(item).Replace("\u2022", "").Replace("\t", "").Trim();
                            Assert(text.Length > 0, "empty list item");
                        }
                    }
                });

                Check("real mod stages a package", () =>
                {
                    var mod = ProjectStore.ReadMod(modPath);
                    var store = new ProjectStore();
                    var metadata = store.LoadMetadata(mod);
                    var binding = store.LoadBinding(mod);
                    var settings = StudioSettings.Load();
                    var plan = PackageBuilder.Build(mod, metadata, binding,
                        settings.EffectiveStagingRoot, UploadFields.Content | UploadFields.Cover);
                    Output.AppendLine("    files=" + plan.Files.Count + " bytes=" + plan.TotalBytes +
                                       " staging=" + settings.EffectiveStagingRoot);
                    Assert(plan.Files.Count > 0, "no files staged");
                    plan.Dispose();
                });

                Check("real draft images are block level", () =>
                {
                    var mod = ProjectStore.ReadMod(modPath);
                    var metadata = new ProjectStore().LoadMetadata(mod);
                    var doc = BbCodeParser.Parse(metadata.Description);
                    var flow = BbCodeRenderer.Build(doc);
                    Output.AppendLine("    image blocks=" + CountImageBlocks(flow.Blocks));
                });
            }

            Output.AppendLine();
            Output.AppendLine(failures == 0 ? "ALL PASS" : failures + " FAILED");
            var path = Path.Combine(AppContext.BaseDirectory, "self-test.txt");
            File.WriteAllText(path, Output.ToString(), new UTF8Encoding(false));
            Console.WriteLine(Output.ToString());
            return failures == 0 ? 0 : 1;
        }

        /// <summary>
        /// The sts2 record format is a compatibility contract with another tool, so it is checked
        /// against a real project when one is present, plus a synthetic round trip that proves
        /// unknown JSON keys survive a save.
        /// </summary>
        private static void RunSts2Checks()
        {
            var project = Environment.GetEnvironmentVariable("PSWU_STS2_PROJECT");
            if (string.IsNullOrWhiteSpace(project))
                project = @"E:\SteamLibrary\steamapps\common\Slay the Spire 2\mods\Gaoshou";

            if (!string.IsNullOrWhiteSpace(project) && Directory.Exists(Path.Combine(project, ".sts2-workshop-uploader")))
            {
                Check("sts2 project reads metadata", () =>
                {
                    var mod = ProjectStore.ReadMod(project);
                    var store = new Services.Sts2ProjectStore();
                    var metadata = store.LoadMetadata(mod);
                    Output.AppendLine("    id=" + mod.Id + " title=" + metadata.Title +
                                       " lang=" + metadata.Language + " tags=" + metadata.TagList.Length);
                    Assert(metadata.Title.Length > 0, "empty title");
                    Assert(metadata.Description.Length > 0, "empty description");
                    Assert(metadata.TagList.Length > 0, "no tags");
                    Assert(metadata.Language == "english" || metadata.Language == "schinese", "language " + metadata.Language);
                });

                Check("sts2 project reads binding", () =>
                {
                    var mod = ProjectStore.ReadMod(project);
                    var state = new Services.Sts2ProjectStore().LoadBinding(mod);
                    Output.AppendLine("    item=" + state.ItemId + " files=" + (state.UploadedFiles?.Count ?? 0));
                    Assert(state.ItemId != 0, "no workshop item id");
                    Assert(state.UploadedFiles != null && state.UploadedFiles.Count > 0, "no content receipts");
                });


            }
            else
            {
                Output.AppendLine("SKIP  sts2 checks (no project at " + project + ")");
            }
            Check("Steam Web details accept numeric strings without losing SteamID precision", () =>
            {
                var item = SteamWeb.ParseDetails(1, """
                    {"response":{"publishedfiledetails":[{"result":"1","consumer_app_id":2868840,
                    "creator":"76561198000000000","visibility":"2","title":"example"}]}}
                    """);
                Assert(item.Ok && item.ConsumerAppId == 2868840 && item.Creator == 76561198000000000UL &&
                       item.Visibility == 2, "incorrect Workshop details");
                var hidden = SteamWeb.ParseDetails(2, """
                    {"response":{"publishedfiledetails":[{"result":9}]}}
                    """);
                Assert(!hidden.Ok && hidden.Result == 9, "hidden item result code was lost");
            });

            Check("STS2 drafts, manual sync and backups keep both formats independent", () =>
            {
                var temp = Path.Combine(Path.GetTempPath(), "pswu-sts2-" + Guid.NewGuid().ToString("N"));
                var mod = new LocalMod { Directory = temp, Id = "Example", Name = "Example" };
                var store = new Sts2ProjectStore();
                var root = Path.Combine(temp, Sts2ProjectStore.RecordFolder);
                var markdown = Sts2ProjectStore.MarkdownPath(mod, false, null);
                var localized = Sts2ProjectStore.MarkdownPath(mod, false, "schinese");
                var note = Sts2ProjectStore.MarkdownPath(mod, true, null);
                var legacy = Path.Combine(root, "workshop.workshop");
                var title = Path.Combine(root, "title.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(localized));
                try
                {
                    const string original = "# 原稿\r\n\r\n*手写内容*\r\n";
                    const string originalLocalized = "# 本地化原稿\n";
                    const string originalNote = "- 原更新说明\r\n";
                    const string originalJson = """
                        {"description":"[h1]旧 BBCode[/h1]","changeNote":"旧说明",
                         "localized":{"english":{"title":"Base","description":"[b]Old[/b]"}},"update":{"content":false}}
                        """;
                    File.WriteAllText(markdown, original, new UTF8Encoding(true));
                    var originalBytes = File.ReadAllBytes(markdown);
                    File.WriteAllText(markdown + ".bak", "# 旧版备份");
                    File.WriteAllText(localized, originalLocalized);
                    File.WriteAllText(note, originalNote);
                    File.WriteAllText(legacy, originalJson);
                    File.WriteAllText(title, "原始标题");

                    var metadata = store.LoadMetadata(mod);
                    Assert(metadata.Description == "[b]Old[/b]", "legacy BBCode lost");
                    metadata.Title = "Studio 标题";
                    metadata.Description = "[h2]桌面稿[/h2]\n[list][*] 一[*] 二[/list]";
                    metadata.ChangeNote = "[b]Studio 更新说明[/b]";
                    metadata.SetLocalizedText("schinese", "当前", "");
                    store.SaveMetadata(mod, metadata);
                    Assert(File.ReadAllBytes(markdown).SequenceEqual(originalBytes), "Markdown bytes changed by save");
                    Assert(File.ReadAllText(localized) == originalLocalized && File.ReadAllText(note) == originalNote,
                        "localized Markdown or change note was overwritten");
                    Assert(File.ReadAllText(legacy) == originalJson && File.ReadAllText(title) == "原始标题", "shared metadata changed");
                    var saved = store.LoadMetadata(mod);
                    Assert(saved.Title == metadata.Title && saved.ChangeNote == metadata.ChangeNote, "draft fields did not round-trip");
                    saved.SwitchLanguage("schinese");
                    Assert(saved.Description == "", "intentional empty description was replaced");
                    saved.SwitchLanguage("english");
                    Assert(saved.Description == metadata.Description, "language switch lost BBCode draft");
                    var history = store.TextHistory(mod, false, "english", false);
                    Assert(history.Count == 1 && File.ReadAllText(history[0]) == "[b]Old[/b]", "BBCode backup missing");

                    var converted = MarkdownConverter.ToMarkdown(saved.Description);
                    Assert(converted.Contains("## 桌面稿") && converted.Contains("- 一\n- 二"), "unexpected reverse conversion");
                    store.SaveMarkdown(mod, false, null, original, converted, 5);
                    Assert(File.ReadAllText(markdown) == converted, "explicit export did not update Markdown");
                    var backups = store.TextHistory(mod, false, null, true);
                    Assert(backups.Count == 2 && File.ReadAllBytes(backups[0]).SequenceEqual(originalBytes) &&
                        File.ReadAllText(backups[1]) == "# 旧版备份", "source bytes or legacy backup lost");
                    var refused = false;
                    try { store.SaveMarkdown(mod, false, null, original, "stale", 5); }
                    catch (IOException) { refused = true; }
                    Assert(refused && File.ReadAllText(markdown) == converted, "stale editor overwrote a newer original");
                    store.SaveMarkdown(mod, false, null, converted, File.ReadAllText(backups[0]), 5);
                    saved.Description = MarkdownConverter.ToBbCode(File.ReadAllText(markdown));
                    store.SaveMetadata(mod, saved);
                    Assert(store.LoadMetadata(mod).Description.Contains("[h1]原稿[/h1]"), "manual import failed");
                    Assert(File.ReadAllText(markdown) == original, "manual import wrote Markdown");
                    var newLocale = Sts2ProjectStore.MarkdownPath(mod, false, "japanese");
                    store.SaveMarkdown(mod, false, "japanese", "", "# 新しい翻訳", 5);
                    Assert(File.ReadAllText(newLocale) == "# 新しい翻訳", "could not create a new Markdown locale");
                    Assert(!store.LoadMetadata(mod).LocalizedTexts.ContainsKey("japanese"),
                        "new Markdown page was imported without a sync request");

                    var redirected = new Sts2ProjectStore(_ => Path.Combine(temp, "redirected"));
                    Assert(redirected.LoadMetadata(mod).Description == saved.Description, "read-only fallback lost the original draft");
                    saved.Description = "fallback BBCode";
                    redirected.SaveMetadata(mod, saved);
                    Assert(redirected.LoadMetadata(mod).Description == "fallback BBCode" &&
                        store.LoadMetadata(mod).Description != "fallback BBCode" && File.ReadAllText(markdown) == original,
                        "redirected save wrote to original project");
                }
                finally { Directory.Delete(temp, true); }
            });

            Check("bound STS2 update uses the shared binding without creating an item", () =>
            {
                var temp = Path.Combine(Path.GetTempPath(), "pswu-sts2-binding-" + Guid.NewGuid().ToString("N"));
                var mod = new LocalMod { Directory = temp, Id = "Example" };
                var record = Directory.CreateDirectory(Path.Combine(temp, Sts2ProjectStore.RecordFolder));
                var path = Path.Combine(record.FullName, "state.workshop");
                const ulong itemId = 1234567890;
                File.WriteAllText(path, """{"workshopItemId":1234567890,"fingerprints":{"unrelated":"keep"}}""");
                try
                {
                    var store = new Sts2ProjectStore();
                    var backend = new Sts2TestBackend(itemId);
                    var session = new UploadSession(backend, store);
                    var plan = new UploadPlan
                    {
                        Mod = mod, Metadata = new UploadMetadata { Title = "Updated", IncludeContent = false },
                        Binding = store.LoadBinding(mod), SelectedFields = UploadFields.Title
                    };
                    session.Start(plan);
                    Assert(!session.Busy && session.CompletedItemId == itemId && backend.Submitted == itemId &&
                        !backend.Created, session.Status);
                    Assert(store.LoadBinding(mod).LastUploadedUtc != "" && File.ReadAllText(path).Contains("unrelated"),
                        "receipt was lost or changed an unrelated STS2 field");
                    var state = store.LoadBinding(mod);
                    state.ItemId = 0;
                    state.CreationPending = true;
                    store.SaveBinding(mod, state);
                    Assert(store.LoadBinding(mod).CreationPending, "unconfirmed creation can be repeated");
                }
                finally { Directory.Delete(temp, true); }
            });

        }

        /// <summary>
        /// Regression cover for "扫描失败" reports: scanning must never enforce publish-only rules,
        /// and the record folder must follow the game, not the presence of a folder.
        /// </summary>
        private static void RunScanChecks()
        {
            var root = Path.Combine(Path.GetTempPath(), "pswu-scan-" + Guid.NewGuid().ToString("N"));
            var stage = Path.Combine(root, "stage");
            var previousFolder = RecordRedirect.PreferredFolder;
            Directory.CreateDirectory(root);
            try
            {
                // A bare sts2 project: json manifest + one dll, no records at all.
                var fresh = Path.Combine(root, "FreshMod");
                Directory.CreateDirectory(fresh);
                File.WriteAllText(Path.Combine(fresh, "FreshMod.json"),
                    "{ \"id\": \"FreshMod\", \"name\": \"FreshMod\", \"version\": \"1.0.0\" }");
                File.WriteAllBytes(Path.Combine(fresh, "FreshMod.dll"), new byte[64]);

                RecordRedirect.PreferredFolder = Sts2ProjectStore.RecordFolder;

                Check("unbound mod without a title still scans", () =>
                {
                    var mod = ProjectStore.ReadMod(fresh);
                    var store = RecordRedirect.StoreFor(mod);
                    var metadata = store.LoadMetadata(mod);
                    metadata.Title = "";
                    var plan = PackageBuilder.Build(mod, metadata, store.LoadBinding(mod), stage,
                        UploadFields.Content | UploadFields.Cover, null, true);
                    Output.AppendLine("    files=" + plan.Files.Count + " warnings=" + plan.Warnings.Count);
                    Assert(plan.Files.Count == 2, "staged " + plan.Files.Count + " files");
                    plan.Dispose();
                });

                Check("pending creation does not block scanning", () =>
                {
                    var mod = ProjectStore.ReadMod(fresh);
                    var store = RecordRedirect.StoreFor(mod);
                    var metadata = store.LoadMetadata(mod);
                    var binding = new BindingState { ModId = mod.Id, CreationPending = true };
                    var plan = PackageBuilder.Build(mod, metadata, binding, stage,
                        UploadFields.Content | UploadFields.Cover, null, true);
                    Assert(plan.Files.Count > 0, "no files staged");
                    Assert(plan.Warnings.Any(w => w.Contains("绑定")), "no warning about the unconfirmed creation");
                    plan.Dispose();

                    var refused = false;
                    try
                    {
                        PackageBuilder.Build(mod, metadata, binding, stage,
                            UploadFields.Content | UploadFields.Cover | UploadFields.Title);
                    }
                    catch (InvalidOperationException) { refused = true; }
                    Assert(refused, "publishing must still refuse an unconfirmed creation");
                });

                Check("preview scans a read-only environment without staging", () =>
                {
                    // Simulate a Low-integrity / read-only staging root by pointing it at a *file*:
                    // CreateDirectory fails exactly like an access-denied folder does.
                    var blocked = Path.Combine(root, "not-a-folder");
                    File.WriteAllText(blocked, "x");
                    var mod = ProjectStore.ReadMod(fresh);
                    var store = RecordRedirect.StoreFor(mod);
                    var metadata = store.LoadMetadata(mod);
                    var plan = PackageBuilder.Build(mod, metadata, store.LoadBinding(mod), blocked,
                        UploadFields.Content | UploadFields.Cover, null, true);
                    Output.AppendLine("    files=" + plan.Files.Count + " stage=" + (plan.StageRoot ?? "null") +
                                       " warnings=" + plan.Warnings.Count);
                    Assert(plan.Files.Count == 2, "no files listed without staging");
                    Assert(plan.StageRoot == null, "staging folder was created anyway");
                    Assert(plan.Files.All(f => f.Hash.Length == 64), "hashes were not computed from the source");
                    Assert(plan.Warnings.Any(w => w.Contains("暂存")), "no warning about the unwritable staging");
                    plan.Dispose();

                    var refused = false;
                    try
                    {
                        PackageBuilder.Build(mod, metadata, store.LoadBinding(mod), blocked);
                    }
                    catch (Exception) { refused = true; }
                    Assert(refused, "publishing must still fail without a writable staging folder");
                });

                Check("sts2 mod records go to .sts2-workshop-uploader", () =>
                {
                    var mod = ProjectStore.ReadMod(fresh);
                    var directory = RecordRedirect.RecordDirectory(mod);
                    Output.AppendLine("    " + directory);
                    Assert(directory.EndsWith(Sts2ProjectStore.RecordFolder), "wrong folder: " + directory);
                });

                Check("stray .ps-workshop-uploader is merged away", () =>
                {
                    var strayed = Path.Combine(root, "StrayMod");
                    Directory.CreateDirectory(strayed);
                    File.WriteAllText(Path.Combine(strayed, "StrayMod.json"), "{ \"id\": \"StrayMod\", \"name\": \"StrayMod\" }");
                    File.WriteAllBytes(Path.Combine(strayed, "StrayMod.dll"), new byte[16]);
                    var stray = Path.Combine(strayed, ProjectStore.RecordFolder);
                    Directory.CreateDirectory(stray);
                    File.WriteAllText(Path.Combine(stray, "studio.json"), "{\"Version\":1}");

                    var mod = ProjectStore.ReadMod(strayed);
                    var directory = RecordRedirect.RecordDirectory(mod);
                    Assert(!Directory.Exists(stray), "the stray ps folder is still there");
                    Assert(File.Exists(Path.Combine(directory, "studio.json")), "studio.json was not moved");
                });

                Check("ps mod keeps its own record folder", () =>
                {
                    var ps = Path.Combine(root, "PsMod");
                    Directory.CreateDirectory(ps);
                    File.WriteAllText(Path.Combine(ps, "manifest.xml"),
                        "<Mod><ID>PsMod</ID><Name>PsMod</Name><ModVersion>1.0.0</ModVersion></Mod>");
                    File.WriteAllBytes(Path.Combine(ps, "PsMod.dll"), new byte[16]);
                    var mod = ProjectStore.ReadMod(ps);
                    var directory = RecordRedirect.RecordDirectory(mod);
                    Output.AppendLine("    " + directory);
                    Assert(directory.EndsWith(ProjectStore.RecordFolder), "wrong folder: " + directory);
                    Assert(RecordRedirect.StoreFor(mod) is ProjectStore, "wrong store for a manifest.xml mod");
                });
            }
            finally
            {
                RecordRedirect.PreferredFolder = previousFolder;
                try { Directory.Delete(root, true); } catch { }
            }
        }

        private static void RunReviewChecks()
        {
            Check("STS2 review fingerprint matches the protocol and rejects incomplete receipts", () =>
            {
                var files = new[]
                {
                    new PackageFile { Path = "z.txt", Size = 7, Hash = string.Concat(Enumerable.Repeat("12", 32)) },
                    new PackageFile { Path = "中.pck", Size = 0, Hash = new string('0', 64) },
                    new PackageFile { Path = "data\\a.dll", Size = 641, Hash = string.Concat(Enumerable.Repeat("AB", 32)) }
                };
                const string key = "7361a41475d2cec9af8766bbfd1fcc1953c01214d260e1f9127afed184837ce7";
                Assert(WorkshopReview.ContentKey(files) == key && WorkshopReview.ContentKey(files.Reverse()) == key,
                    "wrong fingerprint for mixed separators, casing and UTF-8 names");
                Assert(WorkshopReview.ContentKey(files.Append(files[1])) == null, "duplicate path accepted");
                files[1].Hash = "invalid";
                Assert(WorkshopReview.ContentKey(files) == null, "invalid file hash accepted");
            });

            Check("review lookup distinguishes rejected, missing, unknown and service failures", () =>
            {
                const string key = "7361a41475d2cec9af8766bbfd1fcc1953c01214d260e1f9127afed184837ce7";
                var target = new Sts2ReviewTarget(key, WorkshopReview.Sts2Status("Approved"));
                ReviewDisplay Query(int status, string body)
                {
                    using var handler = new ReviewTestTransport((url) =>
                    {
                        Assert(url.Host == "modstatus.megacrit.com" && url.AbsolutePath == "/v1/123-" + key + ".json",
                            "requested the wrong published item or revision");
                        return new System.Net.Http.HttpResponseMessage((System.Net.HttpStatusCode)status)
                        { Content = new System.Net.Http.StringContent(body) };
                    });
                    return WorkshopReview.QuerySts2Async(123, target, "", default, handler).GetAwaiter().GetResult();
                }
                var rejected = Query(200, """{"item":"123","state":"not-approved","rules":[5,2,5,100,-1]}""");
                Assert(rejected.Status == "审核未通过" && rejected.Detail.Contains("2、5"), "rejection rules missing");
                Assert(Query(200, """{"item":"123","state":"waiting"}""").Status == "审核中", "pending was misclassified");
                Assert(Query(200, """{"item":"123","state":"approved"}""").Status == "审核通过", "approval was misclassified");
                Assert(Query(404, "").Status == "尚未收到审核结果", "HTTP 404 should mean the upload has not been seen");
                Assert(Query(200, """{"item":"123","state":"another_state"}""").Status == "审核状态未知", "unknown state guessed");
                Assert(Query(200, """{"item":"456","state":"approved"}""").Status == "审核状态未知", "reported another item's approval");
                var failure = Query(503, "");
                Assert(failure.Status == "审核查询失败" && failure.Detail.Contains("审核通过"), "stale cache was hidden or treated as live");
                Assert(Query(200, "<html>").Status == "审核查询失败", "invalid API response was treated as a review");
                Assert(Query(200, new string('x', 4097)).Status == "审核查询失败", "oversized response was accepted");
                var steam = SteamWeb.ParseDetails(123, """
                    {"response":{"publishedfiledetails":[{"result":1,"banned":"1","ban_reason":"Example"}]}}
                    """);
                Assert(WorkshopReview.SteamStatus(steam).Detail.Contains("Example"), "Steam ban reason was lost");
                Assert(WorkshopReview.SteamStatus(new RemoteItemInfo { Banned = false }).Status == "审核状态未知",
                    "unbanned was incorrectly interpreted as approval");
                Assert(WorkshopReview.SteamStatus(new RemoteItemInfo { Visibility = 0 }, true).Status == "已公开",
                    "publicly visible item was not reported as live");
                Assert(WorkshopReview.SteamStatus(new RemoteItemInfo { Visibility = 0 }, false).Status == "审核中",
                    "public item hidden from anonymous callers was not treated as under review");
                Assert(WorkshopReview.SteamStatus(new RemoteItemInfo { Visibility = 0 }, null).Status == "已设为公开",
                    "unverified public item claimed a review outcome");
                Assert(WorkshopReview.SteamStatus(new RemoteItemInfo { Visibility = 2 }, false).Status == "未公开（私密）",
                    "private item was confused with a review hold");
                Assert(WorkshopReview.SteamStatus(new RemoteItemInfo { Visibility = 1 }, false).Status == "未公开（仅好友）",
                    "friends-only item was confused with a review hold");
            });

            Check("STS2 review follows uploaded receipts and leaves Markdown untouched", () =>
            {
                var temp = Path.Combine(Path.GetTempPath(), "pswu-review-" + Guid.NewGuid().ToString("N"));
                var mod = new LocalMod { Directory = temp, Id = "Test" };
                var dir = Directory.CreateDirectory(Path.Combine(temp, Sts2ProjectStore.RecordFolder)).FullName;
                var stateFile = Path.Combine(dir, "state.workshop");
                var sidecar = Path.Combine(dir, "uploaded_content.txt");
                var md = Path.Combine(dir, "description.md");
                try
                {
                    File.WriteAllText(md, "# 独立文案");
                    const string initial = "1234567890abcdef1234567890abcdef1234567890abcdef1234567890abcdef";
                    File.WriteAllText(sidecar, initial);
                    var initialRecord = $$"""
                        {"workshopItemId":123,"uploadedContentKey":"{{initial}}",
                         "lastReview":{"itemId":123,"contentKey":"{{initial}}","reviewState":"NotApproved","rules":[3]},
                         "unrelated":"keep"}
                        """;
                    File.WriteAllText(stateFile, initialRecord);
                    var store = new Sts2ProjectStore();
                    var state = store.LoadBinding(mod);
                    Assert(store.LoadReviewTarget(mod, 456) == null && store.LoadReviewTarget(mod, 123).Cached.Status == "审核未通过",
                        "cached status applied to the wrong item or revision");
                    File.WriteAllText(stateFile, """{"workshopItemId":123,"unrelated":"keep"}""");
                    Assert(store.LoadReviewTarget(mod, 123).Key == initial, "upstream sidecar fallback was not read");
                    File.WriteAllText(stateFile, initialRecord);
                    store.SaveBinding(mod, state);
                    Assert(store.LoadReviewTarget(mod, 123).Key == initial, "metadata-only save lost the last content revision");
                    state.UploadedFiles = new List<PackageFile> { new() { Path = "mod.pck", Size = 2, Hash = new string('1', 64) } };
                    state.ContentReceiptUpdated = true;
                    store.SaveBinding(mod, state);
                    var live = store.LoadReviewTarget(mod, 123);
                    Assert(live.Key == WorkshopReview.ContentKey(state.UploadedFiles) && live.Cached == null,
                        "old moderation result survived a changed upload");
                    Assert(File.ReadAllText(md) == "# 独立文案" && File.ReadAllText(stateFile).Contains("unrelated"),
                        "unrelated project records were modified");
                    state.ItemId = 456;
                    state.UploadedFiles = null;
                    store.SaveBinding(mod, state);
                    Assert(store.LoadReviewTarget(mod, 456) == null, "an old sidecar was reused for a rebound item");
                }
                finally { Directory.Delete(temp, true); }
            });

            Check("backups are tagged, deduplicated, promotable and tier-cleaned", () =>
            {
                // Fixed Monday so the ISO-week thinning is deterministic on any test day.
                var now = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
                var samples = new List<(string Path, DateTime TimeUtc)>();
                for (var i = 0; i < 5; i++) samples.Add(("recent-" + i, now.AddHours(-i - 1)));
                for (var i = 0; i < 3; i++) samples.Add(("week-" + i, now.AddDays(-2 - i)));
                for (var i = 0; i < 3; i++) samples.Add(("month-" + i, now.AddDays(-10 - i * 3)));
                for (var i = 0; i < 3; i++) samples.Add(("old-" + i, now.AddDays(-45 - i * 30)));
                var keep = BackupPolicy.KeepAuto(samples, 40, now);
                // 5 from the last 24h + 3 daily + 2 distinct weeks among the 10..16d samples + 3 monthly.
                Assert(keep.Count == 13, "tiered keep count " + keep.Count);
                Assert(keep.Contains("recent-4") && keep.Contains("week-0") && keep.Contains("month-0") &&
                       keep.Contains("old-0"), "one representative per period is required");
                Assert(!keep.Contains("month-1") && keep.Contains("old-2"),
                    "weekly/monthly thinning did not deduplicate within a period");

                var temp = Path.Combine(Path.GetTempPath(), "pswu-backup-" + Guid.NewGuid().ToString("N"));
                var mod = new LocalMod { Directory = temp, Id = "BackupTest" };
                try
                {
                    var xml = "<WorkshopUpload><Title>A</Title></WorkshopUpload>";
                    var first = StudioStore.SnapshotDraft(mod, xml, 40);
                    Assert(first.Created && BackupIndex.Load(StudioStore.HistoryDirectory(mod))
                        [Path.GetFileName(first.Path)].Kind == BackupKind.Auto, "auto backup was not tagged");
                    var same = StudioStore.SnapshotDraft(mod, xml, 40);
                    Assert(same.Duplicate && !same.Created, "identical content was backed up twice");
                    var manual = StudioStore.SnapshotDraft(mod, xml, 40, BackupKind.Manual, "发布前");
                    Assert(manual.Duplicate && manual.Promoted, "named manual backup did not promote the existing snapshot");
                    var meta = BackupIndex.Load(StudioStore.HistoryDirectory(mod))[Path.GetFileName(manual.Path)];
                    Assert(meta.Kind == BackupKind.Manual && meta.Label == "发布前", "manual tag/label was not stored");
                    var second = StudioStore.SnapshotDraft(mod, "<WorkshopUpload><Title>B</Title></WorkshopUpload>", 40);
                    Assert(second.Created, "changed content was not backed up");
                    var entries = StudioStore.HistoryEntries(mod);
                    Assert(entries.Count == 2 && entries.Any(e => e.Label == "发布前"), "backup list lost manual label");
                }
                finally { Directory.Delete(temp, true); }
            });

            Check("STS2 text backups cover all scopes and survive auto cleanup", () =>
            {
                var temp = Path.Combine(Path.GetTempPath(), "pswu-textbackup-" + Guid.NewGuid().ToString("N"));
                var mod = new LocalMod { Directory = temp, Id = "TextBackup" };
                var store = new Sts2ProjectStore();
                try
                {
                    var sync = store.Snapshot(mod, false, "schinese", false, "[b]本地中文[/b]", 40,
                        null, BackupKind.Sync, null, "中文标题");
                    Assert(sync.Created, "sync backup was not created");
                    var duplicate = store.Snapshot(mod, false, "schinese", false, "[b]本地中文[/b]", 40);
                    Assert(duplicate.Duplicate && !duplicate.Created, "duplicate text backup was created");
                    var promoted = store.Snapshot(mod, false, "schinese", false, "[b]本地中文[/b]", 40,
                        null, BackupKind.Manual, "定稿");
                    Assert(promoted.Promoted, "manual text backup did not promote existing snapshot");
                    var english = store.Snapshot(mod, false, "english", false, "English body", 40);
                    var markdown = store.Snapshot(mod, true, null, true, "# 更新说明", 40);
                    Assert(english.Created && markdown.Created, "other scopes were not backed up");
                    var entries = store.AllBackupEntries(mod);
                    Assert(entries.Count == 3, "expected 3 scope backups, got " + entries.Count);
                    var zh = entries.First(e => e.Language == "schinese");
                    Assert(zh.Kind == BackupKind.Manual && zh.Label == "定稿" && zh.Title == "中文标题",
                        "scope metadata was lost");
                    Assert(entries.Any(e => e.Markdown && e.Note && e.Format == "Markdown"), "note Markdown backup missing");
                    Assert(store.CleanupAuto(mod, 40) == 0, "manual backup should never be auto-pruned");
                    Assert(store.AllBackupEntries(mod).Count == 3, "cleanup removed live backups");
                }
                finally { Directory.Delete(temp, true); }
            });

            Check("browser launch helper rejects non-web URLs and parses Edge commands", () =>
            {
                Assert(UrlLauncher.IsWebUrl("https://steamcommunity.com/sharedfiles/filedetails/?id=1"), "https rejected");
                Assert(!UrlLauncher.IsWebUrl("C:\\Windows\\notepad.exe") && !UrlLauncher.IsWebUrl("javascript:alert(1)"),
                    "non-web scheme accepted");
                var edge = UrlLauncher.ParseCommand(
                    "\"C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe\" --single-argument %1",
                    "https://example.com");
                Assert(edge != null && edge.Value.FileName.EndsWith("msedge.exe", StringComparison.OrdinalIgnoreCase) &&
                       edge.Value.Arguments.Contains("\"https://example.com\""), "Edge command misparsed");
                Assert(UrlLauncher.NormalizeWebUrl("https://example.com/a\"b c") == "https://example.com/a%22b%20c",
                    "URL quoting/space characters were not canonicalized before launching");
                Assert(DiffEngine.Compute("same\ntext", "same\ntext").Count == 2, "identical diff should only have equal rows");
            });

            Check("an unreadable backup index skips pruning so manual backups survive", () =>
            {
                var temp = Path.Combine(Path.GetTempPath(), "pswu-badindex-" + Guid.NewGuid().ToString("N"));
                var mod = new LocalMod { Directory = temp, Id = "BadIndex" };
                try
                {
                    var manual = StudioStore.SnapshotDraft(mod, "<WorkshopUpload><Title>manual</Title></WorkshopUpload>", 40,
                        BackupKind.Manual, "重要");
                    var first = StudioStore.SnapshotDraft(mod, "<WorkshopUpload><Title>auto1</Title></WorkshopUpload>", 40);
                    var second = StudioStore.SnapshotDraft(mod, "<WorkshopUpload><Title>auto2</Title></WorkshopUpload>", 40);
                    Assert(manual.Created && first.Created && second.Created, "backup fixtures were not created");
                    var now = DateTime.UtcNow;
                    File.SetLastWriteTimeUtc(manual.Path, now.AddDays(-10));
                    File.SetLastWriteTimeUtc(first.Path, now.AddDays(-8));
                    File.SetLastWriteTimeUtc(second.Path, now.AddDays(-2));
                    var index = Path.Combine(StudioStore.HistoryDirectory(mod), "backups.json");
                    File.WriteAllText(index, "{ this is not json");
                    Assert(!BackupIndex.TryLoad(StudioStore.HistoryDirectory(mod), out _), "broken index reported readable");
                    Assert(StudioStore.CleanupAuto(mod, 1) == 0, "cleanup ran with an unreadable index");
                    Assert(File.Exists(manual.Path) && File.Exists(first.Path) && File.Exists(second.Path),
                        "an unreadable index let cleanup treat the manual backup as automatic");
                    Assert(File.ReadAllText(index) == "{ this is not json", "the unreadable index was overwritten");
                    var blocked = StudioStore.SnapshotDraft(mod, "<WorkshopUpload><Title>new</Title></WorkshopUpload>", 40,
                        BackupKind.Manual, "新名称");
                    Assert(blocked.Failed && !File.Exists(blocked.Path), "a manual backup claimed success with an unreadable index");
                }
                finally { Directory.Delete(temp, true); }

                var temp2 = Path.Combine(Path.GetTempPath(), "pswu-badindex-text-" + Guid.NewGuid().ToString("N"));
                var mod2 = new LocalMod { Directory = temp2, Id = "BadIndexText" };
                var store = new Sts2ProjectStore();
                try
                {
                    var manual = store.Snapshot(mod2, false, "english", false, "manual text", 40,
                        null, BackupKind.Manual, "重要");
                    var first = store.Snapshot(mod2, false, "english", false, "auto one", 40);
                    var second = store.Snapshot(mod2, false, "english", false, "auto two", 40);
                    Assert(manual.Created && first.Created && second.Created, "text backup fixtures were not created");
                    var now = DateTime.UtcNow;
                    File.SetLastWriteTimeUtc(manual.Path, now.AddDays(-10));
                    File.SetLastWriteTimeUtc(first.Path, now.AddDays(-8));
                    File.SetLastWriteTimeUtc(second.Path, now.AddDays(-2));
                    var historyRoot = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(manual.Path)));
                    File.WriteAllText(Path.Combine(historyRoot, "backups.json"), "{ this is not json");
                    Assert(store.CleanupAuto(mod2, 1) == 0, "text cleanup ran with an unreadable index");
                    Assert(File.Exists(manual.Path) && File.Exists(first.Path) && File.Exists(second.Path),
                        "an unreadable text index let cleanup treat the manual backup as automatic");
                    var blocked = store.Snapshot(mod2, false, "english", false, "new manual", 40,
                        null, BackupKind.Manual, "新名称");
                    Assert(blocked.Failed, "a manual text backup claimed success with an unreadable index");
                }
                finally { Directory.Delete(temp2, true); }
            });
        }

        private sealed class ReviewTestTransport(Func<Uri, System.Net.Http.HttpResponseMessage> reply) : System.Net.Http.HttpMessageHandler
        {
            protected override System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage> SendAsync(
                System.Net.Http.HttpRequestMessage request, System.Threading.CancellationToken cancellationToken) =>
                System.Threading.Tasks.Task.FromResult(reply(request.RequestUri));
        }

        private sealed class Sts2TestBackend(ulong itemId) : IWorkshopBackend
        {
            public bool Available => true;
            public ulong CurrentUser => 123;
            public string Progress => "";
            internal ulong Submitted;
            internal bool Created;
            public void Query(ulong id, Action<RemoteItem, string> done, string language = null) =>
                done(new RemoteItem { Id = itemId, ConsumerApp = UploadSession.AppId, Owner = CurrentUser }, null);
            public void Create(Action<SteamReply> done) => Created = true;
            public void Submit(ulong id, UploadPlan plan, Action<SteamReply> done)
            {
                Submitted = id;
                done(new SteamReply { Ok = true, ItemId = id });
            }
        }

        private static int CountImageBlocks(IEnumerable<Block> blocks)
        {
            var total = 0;
            foreach (var block in blocks)
            {
                if (block is BlockUIContainer) total++;
                else if (block is List list)
                    foreach (var item in list.ListItems) total += CountImageBlocks(item.Blocks);
                else if (block is Section section) total += CountImageBlocks(section.Blocks);
                else if (block is Table table)
                    foreach (var group in table.RowGroups)
                        foreach (var row in group.Rows)
                            foreach (var cell in row.Cells)
                                total += CountImageBlocks(cell.Blocks);
            }
            return total;
        }

        private static string Describe(BbCodeDocument doc) =>
            string.Join("; ", doc.Issues.Select(i => i.Kind + ":" + i.Tag + "@" + i.Position));

        private static string TextOf(ListItem item)
        {
            var range = new TextRange(item.ContentStart, item.ContentEnd);
            return range.Text;
        }

        private static void Check(string name, Action action)
        {
            try
            {
                action();
                Output.AppendLine("PASS  " + name);
            }
            catch (Exception e)
            {
                failures++;
                Output.AppendLine("FAIL  " + name + " — " + e.Message);
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
