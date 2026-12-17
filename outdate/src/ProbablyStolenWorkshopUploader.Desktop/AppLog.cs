using System;
using System.Collections;
using System.IO;
using System.Security.Principal;
using System.Windows.Forms;

namespace ProbablyStolenWorkshopUploader.Desktop
{
    internal static class AppLog
    {
        internal static string PathName => Path.Combine(AppSettings.DataRoot, "app.log");

        internal static void Write(string message)
        {
            try
            {
                Directory.CreateDirectory(AppSettings.DataRoot);
                File.AppendAllText(PathName,
                    "[" + DateTime.Now.ToString("O") + "] " + message + Environment.NewLine);
            }
            catch
            {
                // Logging must never break the UI.
            }
        }

        internal static void Startup()
        {
            var identity = "?";
            var admin = false;
            try
            {
                identity = WindowsIdentity.GetCurrent()?.Name ?? "?";
                admin = new WindowsPrincipal(WindowsIdentity.GetCurrent())
                    .IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
            }
            Write("start user=" + Environment.UserName + " identity=" + identity +
                  " elevated=" + admin + " exe=" + Application.ExecutablePath +
                  " mods=" + AppSettings.Load().ModsRoot);

            try
            {
                var names = new System.Text.StringBuilder();
                foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
                {
                    var key = entry.Key as string ?? "";
                    if (key.StartsWith("DSH", StringComparison.OrdinalIgnoreCase))
                        names.Append(key).Append(' ');
                }
                if (names.Length > 0) Write("DSH env: " + names);
            }
            catch
            {
            }
        }
    }
}
