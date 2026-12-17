using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    internal enum DiffKind { Same, Added, Removed }

    internal sealed class DiffLine
    {
        internal DiffKind Kind;
        internal string Text;
        internal int OldNumber;
        internal int NewNumber;
    }

    /// <summary>Line diff used by the "compare with baseline / remote" views.</summary>
    internal static class DiffEngine
    {
        internal static List<DiffLine> Compute(string oldText, string newText)
        {
            var oldLines = Split(oldText);
            var newLines = Split(newText);
            var result = new List<DiffLine>();

            var prefix = 0;
            while (prefix < oldLines.Count && prefix < newLines.Count &&
                   string.Equals(oldLines[prefix], newLines[prefix], StringComparison.Ordinal)) prefix++;
            var suffix = 0;
            while (suffix < oldLines.Count - prefix && suffix < newLines.Count - prefix &&
                   string.Equals(oldLines[oldLines.Count - 1 - suffix], newLines[newLines.Count - 1 - suffix],
                       StringComparison.Ordinal)) suffix++;

            for (var i = 0; i < prefix; i++)
                result.Add(new DiffLine { Kind = DiffKind.Same, Text = oldLines[i], OldNumber = i + 1, NewNumber = i + 1 });

            var a = oldLines.Skip(prefix).Take(oldLines.Count - prefix - suffix).ToArray();
            var b = newLines.Skip(prefix).Take(newLines.Count - prefix - suffix).ToArray();
            result.AddRange(DiffBlock(a, b, prefix, prefix));

            for (var i = 0; i < suffix; i++)
            {
                var oldIndex = oldLines.Count - suffix + i;
                var newIndex = newLines.Count - suffix + i;
                result.Add(new DiffLine
                {
                    Kind = DiffKind.Same, Text = oldLines[oldIndex], OldNumber = oldIndex + 1, NewNumber = newIndex + 1
                });
            }
            return result;
        }

        private static IEnumerable<DiffLine> DiffBlock(string[] a, string[] b, int oldOffset, int newOffset)
        {
            var n = a.Length;
            var m = b.Length;
            if (n == 0)
            {
                for (var j = 0; j < m; j++)
                    yield return new DiffLine { Kind = DiffKind.Added, Text = b[j], NewNumber = newOffset + j + 1 };
                yield break;
            }
            if (m == 0)
            {
                for (var i = 0; i < n; i++)
                    yield return new DiffLine { Kind = DiffKind.Removed, Text = a[i], OldNumber = oldOffset + i + 1 };
                yield break;
            }
            if ((long)n * m > 4_000_000)
            {
                // Too large for the DP table: report the whole block as replaced.
                for (var i = 0; i < n; i++)
                    yield return new DiffLine { Kind = DiffKind.Removed, Text = a[i], OldNumber = oldOffset + i + 1 };
                for (var j = 0; j < m; j++)
                    yield return new DiffLine { Kind = DiffKind.Added, Text = b[j], NewNumber = newOffset + j + 1 };
                yield break;
            }

            var dp = new int[n + 1, m + 1];
            for (var i = n - 1; i >= 0; i--)
                for (var j = m - 1; j >= 0; j--)
                    dp[i, j] = string.Equals(a[i], b[j], StringComparison.Ordinal)
                        ? dp[i + 1, j + 1] + 1
                        : Math.Max(dp[i + 1, j], dp[i, j + 1]);

            var x = 0;
            var y = 0;
            while (x < n && y < m)
            {
                if (string.Equals(a[x], b[y], StringComparison.Ordinal))
                {
                    yield return new DiffLine
                    {
                        Kind = DiffKind.Same, Text = a[x], OldNumber = oldOffset + x + 1, NewNumber = newOffset + y + 1
                    };
                    x++;
                    y++;
                }
                else if (dp[x + 1, y] >= dp[x, y + 1])
                {
                    yield return new DiffLine { Kind = DiffKind.Removed, Text = a[x], OldNumber = oldOffset + x + 1 };
                    x++;
                }
                else
                {
                    yield return new DiffLine { Kind = DiffKind.Added, Text = b[y], NewNumber = newOffset + y + 1 };
                    y++;
                }
            }
            while (x < n)
            {
                yield return new DiffLine { Kind = DiffKind.Removed, Text = a[x], OldNumber = oldOffset + x + 1 };
                x++;
            }
            while (y < m)
            {
                yield return new DiffLine { Kind = DiffKind.Added, Text = b[y], NewNumber = newOffset + y + 1 };
                y++;
            }
        }

        private static List<string> Split(string text) =>
            (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();

        internal static (int Added, int Removed) Summary(string oldText, string newText)
        {
            var lines = Compute(oldText, newText);
            return (lines.Count(l => l.Kind == DiffKind.Added), lines.Count(l => l.Kind == DiffKind.Removed));
        }
    }
}
