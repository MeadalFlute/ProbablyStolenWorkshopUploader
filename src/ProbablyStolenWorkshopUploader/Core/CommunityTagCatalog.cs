using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolenWorkshopUploader.Core
{
    internal sealed class CommunityTagCatalog
    {
        private readonly HashSet<ulong> items = new HashSet<ulong>();
        private readonly Dictionary<string, WorkshopTag> tags = new Dictionary<string, WorkshopTag>(StringComparer.OrdinalIgnoreCase);
        internal int ItemCount => items.Count;
        internal void Add(ulong item, IEnumerable<WorkshopTag> values)
        {
            if (item == 0 || !items.Add(item)) return;
            foreach (var value in values.Where(t => !string.IsNullOrWhiteSpace(t.Name))
                .GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()))
            {
                if (!tags.TryGetValue(value.Name, out var tag))
                {
                    tag = new WorkshopTag { Name = value.Name, Label = value.Label ?? value.Name, Group = "" };
                    tags.Add(tag.Name, tag);
                }
                tag.Uses++;
            }
        }
        internal List<WorkshopTag> Snapshot() => tags.Values.OrderByDescending(t => t.Uses)
            .ThenBy(t => t.Label, StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal enum TagView { All, Official, Community, Selected }
    internal sealed class TagChoice
    {
        internal string Name, Label;
        internal bool Official, Community;
        internal int Uses;
    }
    internal static class TagChoices
    {
        internal const int PageSize = 40;
        internal static List<TagChoice> Filter(IEnumerable<WorkshopTag> official, IEnumerable<WorkshopTag> community,
            ISet<string> selected, TagView view, string search)
        {
            var values = new Dictionary<string, TagChoice>(StringComparer.OrdinalIgnoreCase);
            foreach (var tag in community)
                values[tag.Name] = new TagChoice { Name = tag.Name, Label = tag.Label ?? tag.Name, Community = true, Uses = tag.Uses };
            foreach (var tag in official)
            {
                if (!values.TryGetValue(tag.Name, out var value))
                    values[tag.Name] = value = new TagChoice { Name = tag.Name };
                value.Name = tag.Name;
                value.Label = tag.Label ?? tag.Name;
                value.Official = true;
            }
            foreach (var name in selected)
                if (!values.ContainsKey(name)) values[name] = new TagChoice { Name = name, Label = name };
            search = (search ?? "").Trim();
            return values.Values.Where(tag =>
                    (view == TagView.All || view == TagView.Official && tag.Official ||
                        view == TagView.Community && tag.Community && !tag.Official ||
                        view == TagView.Selected && selected.Contains(tag.Name)) &&
                    (search.Length == 0 || tag.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tag.Label.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderByDescending(t => t.Official).ThenByDescending(t => t.Uses)
                .ThenBy(t => t.Label, StringComparer.OrdinalIgnoreCase).ToList();
        }
        internal static int PageCount(int count) => Math.Max(1, (count + PageSize - 1) / PageSize);
        internal static List<TagChoice> Page(List<TagChoice> values, ref int page)
        {
            page = Math.Max(0, Math.Min(PageCount(values.Count) - 1, page));
            return values.Skip(page * PageSize).Take(PageSize).ToList();
        }
    }
}
