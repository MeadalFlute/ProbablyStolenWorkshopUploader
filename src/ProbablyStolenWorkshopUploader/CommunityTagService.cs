using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using ProbablyStolenWorkshopUploader.Core;
using Steamworks;

namespace ProbablyStolenWorkshopUploader
{
    // Read-only discovery over public ready-to-use Workshop items, five pages per user request.
    internal sealed class CommunityTagService : IDisposable
    {
        internal List<WorkshopTag> Tags { get; private set; } = new List<WorkshopTag>();
        internal bool Loading { get; private set; }
        internal bool CanLoadMore { get; private set; } = true;
        internal string Status { get; private set; } = "";
        internal Action Changed;
        private CommunityTagCatalog catalog = new CommunityTagCatalog();
        private CallResult<SteamUGCQueryCompleted_t> call;
        private UGCQueryHandle_t handle = UGCQueryHandle_t.Invalid;
        private readonly Stopwatch timer = new Stopwatch();
        private readonly string directory;
        private string language = "";
        private uint nextPage = 1, total;
        private int batchPages;
        private bool cached;
        internal CommunityTagService(string directory) { this.directory = directory; }

        internal void LoadCache(string locale)
        {
            if (language == locale) return;
            Release();
            Loading = false;
            language = locale;
            Tags.Clear();
            catalog = new CommunityTagCatalog();
            nextPage = 1;
            total = 0;
            CanLoadMore = true;
            cached = false;
            Status = "";
            try
            {
                var path = CachePath;
                if (!File.Exists(path)) return;
                var root = ProjectStore.ReadXml(path).Root;
                if ((uint?)root.Attribute("appId") != UploadSession.AppId) return;
                Tags = root.Elements("Tag").Select(e => new WorkshopTag
                {
                    Name = (string)e.Attribute("name"), Label = (string)e.Attribute("label"),
                    Group = "", Uses = Math.Max(0, (int?)e.Attribute("uses") ?? 0)
                }).Where(t => !string.IsNullOrWhiteSpace(t.Name)).ToList();
                cached = true;
                Status = Text.T("玩家标签：已载入缓存", "Community tags: cached");
            }
            catch (Exception e) { Status = Text.T("玩家标签缓存：", "Community tag cache: ") + e.Message; }
        }
        private string CachePath => Path.Combine(directory, "community-tags-" + language + ".xml");
        internal void LoadMore(string locale, bool reset = false)
        {
            if (Loading) return;
            LoadCache(locale);
            if (!SteamManager.Initialized || !SteamUser.BLoggedOn() ||
                SteamUtils.GetAppID().m_AppId != UploadSession.AppId)
            {
                Status = Text.T("玩家标签：Steam 连接不可用，保留已有标签", "Community tags: Steam unavailable; existing tags retained");
                Changed?.Invoke();
                return;
            }
            if (!reset && !CanLoadMore && !cached) return;
            if (reset || cached)
            {
                catalog = new CommunityTagCatalog();
                nextPage = 1;
                total = 0;
                CanLoadMore = true;
            }
            batchPages = 0;
            Loading = true;
            Status = Text.T("正在读取公开条目的玩家标签…", "Reading tags from public Workshop items…");
            Changed?.Invoke();
            RequestPage();
        }
        private void RequestPage()
        {
            try
            {
                handle = SteamUGC.CreateQueryAllUGCRequest(EUGCQuery.k_EUGCQuery_RankedByPublicationDate,
                    EUGCMatchingUGCType.k_EUGCMatchingUGCType_Items_ReadyToUse,
                    new AppId_t(0), new AppId_t(UploadSession.AppId), nextPage);
                if (handle == UGCQueryHandle_t.Invalid) throw new IOException("Steam rejected the tag query.");
                SteamUGC.SetLanguage(handle, language);
                call = CallResult<SteamUGCQueryCompleted_t>.Create(OnPage);
                var api = SteamUGC.SendQueryUGCRequest(handle);
                if (api == SteamAPICall_t.Invalid) throw new IOException("Steam rejected the tag request.");
                timer.Restart();
                call.Set(api);
            }
            catch (Exception e) { Fail(e.Message); }
        }
        private void OnPage(SteamUGCQueryCompleted_t result, bool ioFailure)
        {
            try
            {
                if (ioFailure || result.m_eResult != EResult.k_EResultOK)
                    throw new IOException(ioFailure ? "Steam I/O failure" : result.m_eResult.ToString());
                if (result.m_handle != handle) throw new IOException("Steam returned a different query handle.");
                for (uint index = 0; index < result.m_unNumResultsReturned; index++)
                {
                    if (!SteamUGC.GetQueryUGCResult(handle, index, out var item) ||
                        item.m_eResult != EResult.k_EResultOK || item.m_nConsumerAppID.m_AppId != UploadSession.AppId) continue;
                    var tags = new List<WorkshopTag>();
                    uint count = SteamUGC.GetQueryUGCNumTags(handle, index);
                    for (uint tag = 0; tag < count; tag++)
                    {
                        if (!SteamUGC.GetQueryUGCTag(handle, index, tag, out var name, 1024)) continue;
                        SteamUGC.GetQueryUGCTagDisplayName(handle, index, tag, out var label, 1024);
                        tags.Add(new WorkshopTag { Name = name, Label = string.IsNullOrEmpty(label) ? name : label });
                    }
                    catalog.Add(item.m_nPublishedFileId.m_PublishedFileId, tags);
                }
                total = result.m_unTotalMatchingResults;
                // The SDK returns at most 50 items per numbered page.
                CanLoadMore = result.m_unNumResultsReturned != 0 && (ulong)nextPage * 50 < total;
                nextPage++;
                batchPages++;
                Tags = catalog.Snapshot();
                cached = false;
                Release();
                if (CanLoadMore && batchPages < 5) { RequestPage(); return; }
                Loading = false;
                Status = Text.T("玩家标签：已读取 ", "Community tags: read ") + catalog.ItemCount + " / " + total +
                    Text.T(" 个公开条目", " public items");
                try
                {
                    System.IO.Directory.CreateDirectory(directory);
                    ProjectStore.AtomicWrite(CachePath, new XDocument(new XElement("CommunityTags",
                        new XAttribute("appId", UploadSession.AppId), new XAttribute("scanned", catalog.ItemCount),
                        new XAttribute("total", total), Tags.Select(t => new XElement("Tag",
                            new XAttribute("name", t.Name), new XAttribute("label", t.Label),
                            new XAttribute("uses", t.Uses))))));
                }
                catch (Exception e) { Status += Text.T(" · 缓存未保存：", " · Cache not saved: ") + e.Message; }
                Changed?.Invoke();
            }
            catch (Exception e) { Fail(e.Message); }
        }
        private void Fail(string error)
        {
            Release();
            Loading = false;
            Status = Text.T("玩家标签获取失败，保留已有标签：", "Community tag fetch failed; existing tags retained: ") + error;
            Changed?.Invoke();
        }
        internal void Tick()
        {
            if (Loading && timer.Elapsed.TotalSeconds > 30) Fail("Steam query timeout");
        }
        private void Release()
        {
            call?.Dispose();
            call = null;
            timer.Stop();
            if (handle != UGCQueryHandle_t.Invalid && SteamManager.Initialized) SteamUGC.ReleaseQueryUGCRequest(handle);
            handle = UGCQueryHandle_t.Invalid;
        }
        public void Dispose() { Changed = null; Release(); Loading = false; }
    }
}
