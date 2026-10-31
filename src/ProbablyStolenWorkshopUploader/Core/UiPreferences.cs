using System;
using System.IO;
using System.Xml.Linq;

namespace ProbablyStolenWorkshopUploader.Core
{
    internal sealed class UiPreferences
    {
        internal bool Fullscreen, ShadeFixed, TopNavigation;
        internal UiPreferences Copy() => (UiPreferences)MemberwiseClone();
        internal static UiPreferences Load(string directory)
        {
            var path = Path.Combine(directory, "ui.xml");
            if (!File.Exists(path))
            {
                if (File.Exists(path + ".bak")) throw new IOException("UI preferences missing; restore ui.xml from its backup.");
                return new UiPreferences();
            }
            var root = ProjectStore.ReadXml(path).Root;
            if (root?.Name != "UploaderUI" || (int?)root.Attribute("version") != 1)
                throw new IOException("Invalid ui.xml.");
            return new UiPreferences
            {
                Fullscreen = (bool?)root.Element("Fullscreen") ?? false,
                ShadeFixed = (bool?)root.Element("ShadeFixed") ?? false,
                TopNavigation = (bool?)root.Element("TopNavigation") ?? false
            };
        }
        internal void Save(string directory)
        {
            ProjectStore.AtomicWrite(Path.Combine(directory, "ui.xml"), new XDocument(
                new XElement("UploaderUI", new XAttribute("version", 1),
                    new XElement("Fullscreen", Fullscreen), new XElement("ShadeFixed", ShadeFixed),
                    new XElement("TopNavigation", TopNavigation))));
        }
    }
}
