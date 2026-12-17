using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using ProbablyStolenWorkshopUploader.Core;

namespace ProbablyStolenWorkshopUploader.Desktop
{
    /// <summary>
    /// Headless check used during development: scans the configured Mods folder, builds a staging
    /// package for the first mod and writes a VDF, then records the result next to settings.json.
    /// Run with: ProbablyStolenWorkshopUploader.Desktop.exe --smoke
    /// </summary>
    internal static class SmokeTest
    {
        internal static int Run()
        {
            var report = new StringBuilder();
            try
            {
                var settings = AppSettings.Load();
                report.AppendLine("mods root: " + settings.ModsRoot);
                var errors = new List<string>();
                var mods = ProjectStore.Scan(settings.ModsRoot, errors);
                report.AppendLine("mods=" + mods.Count + " scanErrors=" + errors.Count);
                foreach (var error in errors) report.AppendLine("  skipped: " + error);

                var mod = mods.FirstOrDefault(m => m.Assemblies.Length > 0) ?? mods.FirstOrDefault();
                if (mod == null)
                {
                    Write(report);
                    return 2;
                }

                var store = new ProjectStore();
                var metadata = store.LoadMetadata(mod);
                metadata.IncludeContent = true;
                if (string.IsNullOrWhiteSpace(metadata.Title)) metadata.Title = mod.Name;
                var binding = store.LoadBinding(mod);

                using var plan = PackageBuilder.Build(mod, metadata, binding, settings.StagingRoot);
                report.AppendLine("mod=" + mod.Id + " name=" + mod.Name);
                report.AppendLine("files=" + plan.Files.Count + " bytes=" + plan.TotalBytes +
                                  " new=" + plan.IsNew + " warnings=" + plan.Warnings.Count);
                foreach (var warning in plan.Warnings) report.AppendLine("  warning: " + warning);

                var vdf = Path.Combine(Path.GetDirectoryName(ReportPath) ?? Path.GetTempPath(), "smoke-workshop.vdf");
                SteamCmdRunner.WriteVdf(vdf, plan);
                report.AppendLine("vdf: " + vdf);
                report.AppendLine(File.ReadAllText(vdf));
                Write(report);
                return 0;
            }
            catch (Exception e)
            {
                report.AppendLine("FAIL: " + e);
                Write(report);
                return 1;
            }
        }

        private static string ReportPath => Path.Combine(AppSettings.DataRoot, "smoke.txt");

        private static void Write(StringBuilder report)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? ".");
                File.WriteAllText(ReportPath, report.ToString(), new UTF8Encoding(false));
            }
            catch
            {
                // The smoke test is a development aid; nothing else to do if it cannot write.
            }
        }
    }

    /// <summary>Creates the form without a message loop to catch layout/initialisation exceptions.</summary>
    internal static class UiSmokeTest
    {        internal static int Run()
        {
            try
            {
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using var form = new MainForm();
                form.CreateControl();

                var settings = AppSettings.Load();
                string review = "";
                if (!settings.UseDirectSteam &&
                    ProjectStore.Scan(settings.ModsRoot, new List<string>()).FirstOrDefault()?.Id == "example.smoke")
                {
                    // The isolated fixture starts with a bound, unchanged draft.
                    form.SelectFirstModForDiagnostics();
                    var checks = Children(form).OfType<CheckBox>().ToDictionary(c => c.Text);
                    if (checks.Count != 7 || checks["描述"].Checked || !checks.Where(p => p.Key != "描述").All(p => p.Value.Checked))
                        throw new InvalidOperationException("Unexpected default field selection");
                    var body = Children(form).OfType<TextBox>().Single(c => c.Text == "[b]Example[/b]");
                    body.Text += " changed";
                    if (!checks["描述"].Checked) throw new InvalidOperationException("Editing did not select description");
                    body.Text = "[b]Example[/b]";
                    if (checks["描述"].Checked) throw new InvalidOperationException("Reverting did not skip description");
                    checks["描述"].Checked = true;
                    if (!checks["描述"].Checked) throw new InvalidOperationException("Cannot opt in to resend");
                    var editNote = Children(form).OfType<Button>().Single(b => b.Text == "展开更新说明…");
                    var noteRow = (TableLayoutPanel)editNote.Parent.Parent;
                    var note = (TextBox)noteRow.GetControlFromPosition(0, 6);
                    if (!note.Multiline || noteRow.RowStyles[6].Height < 140 ||
                        noteRow.Parent is not Panel { AutoScroll: true })
                        throw new InvalidOperationException("The changelog lacks the taller, scrollable editor");
                    note.Text = "First change\r\nSecond change";
                    using var editor = new TextPreviewDialog("Test", "Changelog", note.Text, "Apply", editable: true);
                    var input = Children(editor).OfType<TextBox>().Single();
                    input.Text += " expanded";
                    if (input.ReadOnly || !editor.EditedText.EndsWith(" expanded"))
                        throw new InvalidOperationException("Expanded editor does not return editable text");
                    review = "PASS field defaults, description editing/revert/override, taller changelog, expanded editor\n";
                }

                using var probe = new TextBox { Multiline = true };
                probe.Text = "a\nb";
                probe.CreateControl();
                using var probe2 = new TextBox { Multiline = true };
                probe2.Text = "a\r\nb";
                probe2.CreateControl();
                var report = review + "pre-handle LF lines=" + probe.Lines.Length +
                             " text=" + probe.Text.Replace("\r", "<CR>").Replace("\n", "<LF>") +
                             " | pre-handle CRLF lines=" + probe2.Lines.Length;
                Directory.CreateDirectory(AppSettings.DataRoot);
                File.WriteAllText(Path.Combine(AppSettings.DataRoot, "ui-smoke.txt"), report,
                    new UTF8Encoding(false));
                return 0;
            }
            catch (Exception e)
            {
                try
                {
                    Directory.CreateDirectory(AppSettings.DataRoot);
                    File.WriteAllText(Path.Combine(AppSettings.DataRoot, "ui-smoke.txt"), e.ToString(),
                        new UTF8Encoding(false));
                }
                catch
                {
                }
                return 1;
            }
        }
        private static IEnumerable<Control> Children(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                yield return child;
                foreach (var nested in Children(child)) yield return nested;
            }
        }
    }

    /// <summary>Renders the form off-screen to a PNG so the layout can be inspected without a desktop.</summary>
    internal static class UiShotTest
    {
        internal static int Run()
        {
            var path = Path.Combine(AppSettings.DataRoot, "ui.png");
            try
            {
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using var form = new MainForm
                {
                    StartPosition = FormStartPosition.Manual,
                    Location = new Point(-4000, -4000)
                };
                form.Show();
                Application.DoEvents();
                form.SelectFirstModForDiagnostics();
                Application.DoEvents();

                Directory.CreateDirectory(AppSettings.DataRoot);
                using var bitmap = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height));
                bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                form.Close();
                return 0;
            }
            catch (Exception e)
            {
                try
                {
                    Directory.CreateDirectory(AppSettings.DataRoot);
                    File.WriteAllText(Path.Combine(AppSettings.DataRoot, "ui-shot.txt"), e.ToString(),
                        new UTF8Encoding(false));
                }
                catch
                {
                }
                return 1;
            }
        }
    }
}
