using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using ProbablyStolenWorkshopUploader.Core;
using UnityEngine.Networking;

namespace ProbablyStolenWorkshopUploader
{
    internal sealed class SteamTagService : IDisposable
    {
        internal List<WorkshopTag> Tags { get; private set; } = new List<WorkshopTag>();
        internal bool Loading { get; private set; }
        internal string Status { get; private set; } = "";
        internal Action Changed;
        private UnityWebRequest request;
        private string language = "";
        private readonly string cacheDirectory;
        internal SteamTagService(string directory) { cacheDirectory = directory; }
        internal void LoadCache(string locale)
        {
            if (language == locale) return;
            Tags.Clear();
            language = locale;
            Status = "";
            try
            {
                var path = Path.Combine(cacheDirectory, "tags-" + locale + ".xml");
                if (!File.Exists(path)) return;
                Tags = ProjectStore.ReadXml(path).Root.Elements("Tag").Select(e => new WorkshopTag
                { Name = (string)e.Attribute("name"), Label = (string)e.Attribute("label"), Group = (string)e.Attribute("group") ?? "" })
                    .Where(t => !string.IsNullOrWhiteSpace(t.Name)).ToList();
                Status = Core.Text.T("已载入 Steam 标签缓存", "Loaded cached Steam tags");
            }
            catch (Exception e) { Status = e.Message; }
        }
        internal IEnumerator Refresh(string locale)
        {
            if (Loading) yield break;
            LoadCache(locale);
            Loading = true;
            Status = Core.Text.T("正在从 Steam 获取标签…", "Fetching Steam tags…");
            Changed?.Invoke();
            request = UnityWebRequest.Get("https://steamcommunity.com/workshop/browse/?appid=4348910&l=" + locale);
            request.timeout = 25;
            request.SetRequestHeader("Accept", "text/html");
            yield return request.SendWebRequest();
            try
            {
                if (request.result != UnityWebRequest.Result.Success) throw new IOException(request.error);
                var tags = TagCatalog.Parse(request.downloadHandler.text);
                if (language == locale) Tags = tags;
                System.IO.Directory.CreateDirectory(cacheDirectory);
                ProjectStore.AtomicWrite(Path.Combine(cacheDirectory, "tags-" + locale + ".xml"),
                    new XDocument(new XElement("WorkshopTags", new XAttribute("appId", UploadSession.AppId),
                        tags.Select(t => new XElement("Tag", new XAttribute("name", t.Name),
                            new XAttribute("label", t.Label), new XAttribute("group", t.Group))))));
                if (language == locale)
                    Status = Core.Text.T("Steam 可选标签：", "Available Steam tags: ") + tags.Count;
            }
            catch (Exception e)
            {
                if (language == locale)
                    Status = Core.Text.T("获取标签失败，保留缓存：", "Tag fetch failed; cache retained: ") + e.Message;
            }
            finally
            {
                request?.Dispose();
                request = null;
                Loading = false;
            }
            Changed?.Invoke();
            if (language != locale && Changed != null) yield return Refresh(language);
        }
        public void Dispose() { request?.Abort(); request?.Dispose(); request = null; Changed = null; }
    }
}
