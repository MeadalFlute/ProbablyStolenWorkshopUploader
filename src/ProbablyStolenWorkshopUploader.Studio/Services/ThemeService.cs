using System;
using System.Windows;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    internal static class ThemeService
    {
        internal static string Current { get; private set; } = "dark";
        internal static event Action Changed;

        internal static void Apply(string theme)
        {
            theme = theme == "light" ? "light" : "dark";
            var app = Application.Current;
            if (app == null) return;
            var dictionaries = app.Resources.MergedDictionaries;
            var source = new Uri(theme == "light" ? "Theme/Light.xaml" : "Theme/Dark.xaml", UriKind.Relative);
            var replacement = new ResourceDictionary { Source = source };
            if (dictionaries.Count == 0) dictionaries.Add(replacement);
            else dictionaries[0] = replacement;
            Current = theme;
            Changed?.Invoke();
        }
    }
}
