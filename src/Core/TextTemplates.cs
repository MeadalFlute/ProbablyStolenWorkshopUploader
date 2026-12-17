using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ProbablyStolenWorkshopUploader.Core
{
    internal enum TemplateKind { Publishing, ChangeNote }
    internal sealed class TextTemplate
    {
        internal string Id, Name, Title = "", Body, Language = "";
        internal TemplateKind Kind;
        internal bool BuiltIn;
        internal TextTemplate Copy() => (TextTemplate)MemberwiseClone();
    }
    internal sealed class TemplateText
    {
        internal string Title, Body, Language = "";
    }
    internal sealed class TemplateStore
    {
        private readonly string path;
        internal TemplateStore(string directory) { path = Path.Combine(directory, "text-templates.xml"); }
        internal List<TextTemplate> Load()
        {
            var result = BuiltIns();
            if (!File.Exists(path))
            {
                if (File.Exists(path + ".bak")) throw new IOException(Text.T(
                    "模板文件缺失但备份存在，请先恢复 text-templates.xml。", "Template file is missing but a backup exists; restore text-templates.xml first."));
                return result;
            }
            var root = ProjectStore.ReadXml(path).Root;
            if (root?.Name != "UploaderTemplates" || (int?)root.Attribute("version") != 1)
                throw new IOException("Invalid text-templates.xml.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in root.Elements("Template"))
            {
                if (!Enum.TryParse((string)item.Attribute("kind"), out TemplateKind kind) || !Enum.IsDefined(typeof(TemplateKind), kind))
                    throw new IOException("Invalid template kind.");
                var template = new TextTemplate
                {
                    Id = (string)item.Attribute("id"), Kind = kind, Language = (string)item.Attribute("language") ?? "",
                    Name = (string)item.Element("Name"), Title = (string)item.Element("Title") ?? "",
                    Body = (string)item.Element("Body") ?? ""
                };
                Validate(template);
                if (!ids.Add(template.Id)) throw new IOException("Duplicate template ID.");
                result.Add(template);
            }
            return result;
        }
        internal void Save(IEnumerable<TextTemplate> templates)
        {
            var custom = templates.Where(t => !t.BuiltIn).ToList();
            if (custom.Count > 200) throw new InvalidOperationException(Text.T("最多保存 200 个自定义模板。", "At most 200 custom templates."));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var template in custom)
            {
                Validate(template);
                if (!ids.Add(template.Id)) throw new InvalidOperationException("Duplicate template ID.");
            }
            ProjectStore.AtomicWrite(path, new XDocument(new XElement("UploaderTemplates", new XAttribute("version", 1),
                custom.Select(t => new XElement("Template", new XAttribute("id", t.Id), new XAttribute("kind", t.Kind),
                    new XAttribute("language", t.Language ?? ""),
                    new XElement("Name", t.Name), new XElement("Title", t.Title ?? ""), new XElement("Body", t.Body ?? ""))))));
        }
        private static void Validate(TextTemplate template)
        {
            if (template == null || !Guid.TryParseExact(template.Id, "N", out _) ||
                !Enum.IsDefined(typeof(TemplateKind), template.Kind) || string.IsNullOrWhiteSpace(template.Name) ||
                !Languages.Contains(template.Language ?? "") ||
                template.Name.Length > 100 || Encoding.UTF8.GetByteCount(template.Body ?? "") >= 8000 ||
                Encoding.UTF8.GetByteCount(template.Title ?? "") >= 129)
                throw new InvalidOperationException(Text.T("模板名称或文本无效、超长。", "Invalid or oversized template name or text."));
        }
        internal static TemplateText Render(TextTemplate template, LocalMod mod, DateTime date)
        {
            var tokens = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ModName"] = mod?.Name ?? "", ["Version"] = mod?.Version ?? "",
                ["Author"] = mod?.Author ?? "", ["ModId"] = mod?.Id ?? "",
                ["Date"] = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
            };
            string Expand(string text, bool body) => Regex.Replace(text ?? "", @"\{(ModName|Version|Author|ModId|Date)\}",
                match => body ? (tokens[match.Groups[1].Value] ?? "").Replace("[", "［").Replace("]", "］") :
                    tokens[match.Groups[1].Value] ?? "");
            return new TemplateText { Title = Expand(template.Title, false), Body = Expand(template.Body, true),
                Language = template.Language ?? "" };
        }
        internal static readonly string[] Languages = { "", "schinese", "english" };
        internal static TextTemplate Preferred(IEnumerable<TextTemplate> templates, TemplateKind kind,
            string publishingLanguage, bool englishUi)
        {
            var choices = templates.Where(t => t.Kind == kind).ToList();
            return choices.FirstOrDefault(t => t.Language == publishingLanguage && t.BuiltIn)
                ?? choices.FirstOrDefault(t => t.Language == (englishUi ? "english" : "schinese") && t.BuiltIn)
                ?? choices.First();
        }
        internal static void Apply(UploadMetadata draft, TemplateKind kind, TemplateText fill)
        {
            if (kind == TemplateKind.ChangeNote) { draft.ChangeNote = fill.Body; return; }
            if (fill.Language == "english" || fill.Language == "schinese") draft.SwitchLanguage(fill.Language);
            if (!string.IsNullOrEmpty(fill.Title)) draft.Title = fill.Title;
            draft.Description = fill.Body;
            draft.RememberLanguage();
        }
        internal static List<TextTemplate> BuiltIns() => new List<TextTemplate>
        {
            new TextTemplate
            {
                Id = "builtin-publishing-zh", Name = "通用 Mod 说明 · 简中", Kind = TemplateKind.Publishing, BuiltIn = true,
                Language = "schinese",
                Body = "用一句简短的话介绍最值得体验的变化：它让哪件事更方便、更有趣？\n\n[h2]你会得到什么[/h2]\n[list]\n[*][b]核心变化：[/b]写清具体增加或改变了什么，以及它对游玩的帮助。\n[*][b]实际体验：[/b]用一个简短场景，让玩家想象它何时派得上用场。\n[/list]\n\n[h2]需要留意[/h2]\n只保留影响游玩的依赖、限制或兼容问题；没有则删除本节。"
            },
            new TextTemplate
            {
                Id = "builtin-publishing-en", Name = "General mod description · English", Kind = TemplateKind.Publishing, BuiltIn = true,
                Language = "english",
                Body = "Lead with one clear reason to try this mod: what becomes easier or more enjoyable?\n\n[h2]What changes[/h2]\n[list]\n[*][b]The main feature:[/b] Describe what it adds or changes and how that improves play.\n[*][b]In practice:[/b] Give one short example that helps players picture using it.\n[/list]\n\n[h2]Before you play[/h2]\nKeep only dependencies, limitations or conflicts that affect play. Remove this section if none apply."
            },
            new TextTemplate
            {
                Id = "builtin-changes-zh", Name = "通用更新说明 · 简中", Kind = TemplateKind.ChangeNote, BuiltIn = true,
                Language = "schinese",
                Body = "[h2]本次亮点[/h2]\n[list]\n[*]用一句话写出本次更新最值得体验的变化。\n[/list]\n\n[h2]调整与修复[/h2]\n[list]\n[*]说明具体变化或解决了哪个问题，以及它对玩家的影响。\n[/list]\n\n[h2]需要留意[/h2]\n仅填写升级后必须注意的事项；没有则删除本节。"
            },
            new TextTemplate
            {
                Id = "builtin-changes-en", Name = "General change note · English", Kind = TemplateKind.ChangeNote, BuiltIn = true,
                Language = "english",
                Body = "[h2]Highlights[/h2]\n[list]\n[*]Describe the most noticeable improvement in this update.\n[/list]\n\n[h2]Changes and fixes[/h2]\n[list]\n[*]Explain what changed or which problem was fixed, and what that means for players.\n[/list]\n\n[h2]Please note[/h2]\nInclude only information players need after updating. Remove this section if none applies."
            }
        };
    }
}
