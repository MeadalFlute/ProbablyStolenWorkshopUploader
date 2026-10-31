using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolenWorkshopUploader.Core
{
    internal static class ExcludePresets
    {
        internal static readonly string[][] Rules =
        {
            new[] { "*.md", "*.bbcode", "*.txt" },
            new[] { "*.zip", "*.7z", "*.rar", "*.tar", "*.gz" },
            new[] { "Thumbs.db", "desktop.ini", "*.orig", "*.rej", "*.suo", "*.cache" }
        };
        internal static List<string> Add(IEnumerable<string> current, int preset) =>
            current.SelectMany(UploadMetadata.Rules).Concat(Rules[preset])
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        internal static List<string> Names() => new List<string>
        {
            Text.T("说明文档（*.md / *.bbcode / *.txt）", "Documents (*.md / *.bbcode / *.txt)"),
            Text.T("压缩包（ZIP / 7z / RAR 等）", "Archives (ZIP / 7z / RAR...)"),
            Text.T("系统文件与编辑器缓存", "System files and editor caches")
        };
    }
}
