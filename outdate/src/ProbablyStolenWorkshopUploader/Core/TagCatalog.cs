using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace ProbablyStolenWorkshopUploader.Core
{
    internal sealed class WorkshopTag
    {
        internal string Name, Label, Group;
        internal int Uses;
    }

    internal static class TagCatalog
    {
        internal static List<WorkshopTag> Parse(string html)
        {
            if (string.IsNullOrEmpty(html) || html.Length > 8 * 1024 * 1024)
                throw new InvalidOperationException("Invalid Workshop response size.");
            var match = Regex.Match(html, @"<script\b[^>]*\bid\s*=\s*[""']valve-ssr-data[""'][^>]*>([\s\S]*?)</script>",
                RegexOptions.IgnoreCase);
            if (!match.Success) throw new InvalidOperationException(Text.T("Steam 标签页面结构已变化。", "Steam tag page format has changed."));
            var data = JObject.Parse(match.Groups[1].Value);
            foreach (var loader in data["loaderData"] as JArray ?? new JArray())
            {
                var obj = loader.Type == JTokenType.String ? JToken.Parse((string)loader) : loader;
                if (obj["declaredTags"] == null) continue;
                if ((uint?)obj["workshopConfig"]?["appid"] != UploadSession.AppId)
                    throw new InvalidOperationException("Workshop tag response belongs to a different game.");
                var groups = obj["declaredTags"]?["readytouse_tags"] as JArray
                    ?? obj["declaredTags"]?["declared_tags"] as JArray;
                if (groups == null) throw new InvalidOperationException("Steam did not return declared Workshop tags.");
                return groups.SelectMany(group => (group["tags"] as JArray ?? new JArray())
                    .Where(tag => (bool?)tag["admin_only"] != true)
                    .Select(tag => new WorkshopTag
                    {
                        Name = (string)tag["name"], Label = (string)tag["display_name"] ?? (string)tag["name"],
                        Group = (string)group["name"] ?? ""
                    }))
                    .Where(tag => !string.IsNullOrWhiteSpace(tag.Name))
                    .GroupBy(tag => tag.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            }
            throw new InvalidOperationException(Text.T("Steam 未返回可选标签配置。", "Steam did not return Workshop tag configuration."));
        }
    }
}
