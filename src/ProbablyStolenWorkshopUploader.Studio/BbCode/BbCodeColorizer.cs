using System;
using System.Text.RegularExpressions;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace ProbablyStolenWorkshopUploader.Studio.BbCode
{
    /// <summary>Colors BBCode tags without hiding the underlying plain text.</summary>
    internal sealed class BbCodeColorizer : DocumentColorizingTransformer
    {
        private static readonly Regex TagPattern = new Regex(
            @"\[(/?)([A-Za-z*][A-Za-z0-9*#]*)(=[^\]\r\n]*)?\]",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private readonly Brush bracket;
        private readonly Brush name;
        private readonly Brush value;
        private readonly Brush unknown;
        private readonly Brush comment;

        internal BbCodeColorizer(Brush bracket, Brush name, Brush value, Brush unknown, Brush comment)
        {
            this.bracket = bracket;
            this.name = name;
            this.value = value;
            this.unknown = unknown;
            this.comment = comment;
        }

        protected override void ColorizeLine(DocumentLine line)
        {
            var text = CurrentContext.Document.GetText(line);
            if (text.IndexOf('[') < 0) return;

            foreach (Match match in TagPattern.Matches(text))
            {
                var tagName = match.Groups[2].Value;
                var isKnown = BbCodeParser.IsKnownTag(tagName);
                var nameBrush = isKnown ? name : unknown;
                var start = line.Offset + match.Index;

                ChangeLinePart(start, start + 1, e => e.TextRunProperties.SetForegroundBrush(bracket));
                ChangeLinePart(start + 1 + match.Groups[1].Length,
                    start + 1 + match.Groups[1].Length + tagName.Length,
                    e => e.TextRunProperties.SetForegroundBrush(nameBrush));
                if (match.Groups[3].Success)
                {
                    var valueStart = start + 1 + match.Groups[1].Length + tagName.Length;
                    ChangeLinePart(valueStart, valueStart + match.Groups[3].Length,
                        e => e.TextRunProperties.SetForegroundBrush(value));
                }
                var end = start + match.Length - 1;
                ChangeLinePart(end, end + 1, e => e.TextRunProperties.SetForegroundBrush(bracket));
            }
        }
    }
}
