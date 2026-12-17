using System;
using System.Diagnostics;
using ProbablyStolenWorkshopUploader.Core;
using Steamworks;

namespace ProbablyStolenWorkshopUploader.Desktop
{
    // Steamworks backend for the desktop build. DirectSteam initialises SteamAPI with the game AppID.
    internal sealed class DirectSteamBackend : IWorkshopBackend, IDisposable
    {
        private CallResult<SteamUGCQueryCompleted_t> queryCall;
        private CallResult<CreateItemResult_t> createCall;
        private CallResult<SubmitItemUpdateResult_t> submitCall;
        private Action<SteamReply> pendingDone;
        private ulong pendingId;
        private UGCQueryHandle_t queryHandle = UGCQueryHandle_t.Invalid;
        private UGCUpdateHandle_t updateHandle = UGCUpdateHandle_t.Invalid;
        private Action<RemoteItem, string> queryDone;
        private readonly Stopwatch queryTimer = new Stopwatch();
        private readonly Stopwatch mutationTimer = new Stopwatch();
        private bool mutating;

        public bool Available => DirectSteam.Initialized && SteamUtils.GetAppID().m_AppId == UploadSession.AppId
            && SteamUser.BLoggedOn();
        public ulong CurrentUser => SteamUser.GetSteamID().m_SteamID;
        public string Progress
        {
            get
            {
                if (!Available) return Text.T("Steam 连接不可用，等待回调…", "Steam connection unavailable; waiting for callback…");
                if (updateHandle == UGCUpdateHandle_t.Invalid) return "";
                var phase = SteamUGC.GetItemUpdateProgress(updateHandle, out var processed, out var total);
                string label = phase switch
                {
                    EItemUpdateStatus.k_EItemUpdateStatusPreparingConfig => Text.T("准备发布信息", "Preparing metadata"),
                    EItemUpdateStatus.k_EItemUpdateStatusPreparingContent => Text.T("准备文件", "Preparing content"),
                    EItemUpdateStatus.k_EItemUpdateStatusUploadingContent => Text.T("上传文件", "Uploading content"),
                    EItemUpdateStatus.k_EItemUpdateStatusUploadingPreviewFile => Text.T("上传封面", "Uploading preview"),
                    EItemUpdateStatus.k_EItemUpdateStatusCommittingChanges => Text.T("提交更改", "Committing changes"),
                    _ => Text.T("等待 Steam", "Waiting for Steam")
                };
                var bytes = total == 0 ? "" : $"  {processed / 1048576d:0.00} / {total / 1048576d:0.00} MiB";
                return label + bytes + (mutationTimer.Elapsed.TotalMinutes < 5 ? "" :
                    Text.T(" · 仍在等待 Steam，请勿重复提交", " · Still waiting for Steam; do not resubmit"));
            }
        }

        public void Query(ulong id, Action<RemoteItem, string> done, string language = null)
        {
            if (queryDone != null || mutating) throw new InvalidOperationException("Steam request is busy.");
            queryHandle = SteamUGC.CreateQueryUGCDetailsRequest(new[] { new PublishedFileId_t(id) }, 1);
            if (queryHandle == UGCQueryHandle_t.Invalid) throw new InvalidOperationException("Steam rejected the details query.");
            queryDone = done;
            queryTimer.Restart();
            try
            {
                if (language != null)
                {
                    Require(SteamUGC.SetLanguage(queryHandle, language), "query language");
                    Require(SteamUGC.SetReturnLongDescription(queryHandle, true), "full description");
                    Require(SteamUGC.SetAllowCachedResponse(queryHandle, 0), "fresh description");
                }
                queryCall = CallResult<SteamUGCQueryCompleted_t>.Create((result, ioFailure) =>
                {
                    RemoteItem item = null;
                    string error = null;
                    try
                    {
                        if (ioFailure || result.m_eResult != EResult.k_EResultOK)
                            error = Error("QueryUGC", result.m_eResult, ioFailure);
                        else if (result.m_unNumResultsReturned != 1 || !SteamUGC.GetQueryUGCResult(queryHandle, 0, out var details))
                            error = Text.T("找不到工坊条目。", "Workshop item was not found.");
                        else if (details.m_eResult != EResult.k_EResultOK) error = Error("Item details", details.m_eResult, false);
                        else item = new RemoteItem
                        {
                            Id = details.m_nPublishedFileId.m_PublishedFileId, Owner = details.m_ulSteamIDOwner,
                            ConsumerApp = details.m_nConsumerAppID.m_AppId,
                            Title = language == null ? null : details.m_rgchTitle,
                            Description = language == null ? null : details.m_rgchDescription
                        };
                    }
                    catch (Exception e) { error = e.Message; }
                    CompleteQuery(item, error);
                });
                var call = SteamUGC.SendQueryUGCRequest(queryHandle);
                if (call == SteamAPICall_t.Invalid) throw new InvalidOperationException("Steam rejected SendQueryUGCRequest.");
                queryCall.Set(call);
            }
            catch
            {
                ReleaseQuery();
                queryDone = null;
                throw;
            }
        }

        internal void CancelQuery()
        {
            if (queryDone != null) CompleteQuery(null, "查询已取消");
        }

        private void CompleteQuery(RemoteItem item, string error)
        {
            var done = queryDone;
            queryDone = null;
            ReleaseQuery();
            done?.Invoke(item, error);
        }

        private void ReleaseQuery()
        {
            queryCall?.Dispose();
            queryCall = null;
            queryTimer.Stop();
            if (queryHandle != UGCQueryHandle_t.Invalid && DirectSteam.Initialized)
                SteamUGC.ReleaseQueryUGCRequest(queryHandle);
            queryHandle = UGCQueryHandle_t.Invalid;
        }

        public void Create(Action<SteamReply> done)
        {
            if (mutating) throw new InvalidOperationException("Steam mutation is busy.");
            createCall?.Dispose();
            createCall = CallResult<CreateItemResult_t>.Create((result, ioFailure) =>
            {
                pendingDone = null;
                mutating = false;
                mutationTimer.Stop();
                done(new SteamReply
                {
                    Ok = !ioFailure && result.m_eResult == EResult.k_EResultOK,
                    Uncertain = ioFailure || result.m_eResult == EResult.k_EResultTimeout,
                    ItemId = result.m_nPublishedFileId.m_PublishedFileId,
                    LegalRequired = result.m_bUserNeedsToAcceptWorkshopLegalAgreement,
                    Error = Error("CreateItem", result.m_eResult, ioFailure)
                });
            });
            mutating = true;
            pendingDone = done;
            pendingId = 0;
            mutationTimer.Restart();
            try
            {
                var call = SteamUGC.CreateItem(new AppId_t(UploadSession.AppId), EWorkshopFileType.k_EWorkshopFileTypeCommunity);
                if (call == SteamAPICall_t.Invalid) throw new InvalidOperationException("Steam rejected CreateItem; check your Workshop page before retrying.");
                createCall.Set(call);
            }
            catch { mutating = false; pendingDone = null; throw; }
        }

        public void Submit(ulong id, UploadPlan plan, Action<SteamReply> done)
        {
            if (mutating) throw new InvalidOperationException("Steam mutation is busy.");
            updateHandle = SteamUGC.StartItemUpdate(new AppId_t(UploadSession.AppId), new PublishedFileId_t(id));
            if (updateHandle == UGCUpdateHandle_t.Invalid) throw new InvalidOperationException("Steam rejected StartItemUpdate.");
            try
            {
                var m = plan.Metadata;
                bool sendDescription = plan.SelectedFields.HasValue ? plan.Includes(UploadFields.Description) : !plan.DescriptionUnchanged;
                if (plan.Includes(UploadFields.Title) || sendDescription)
                    Require(SteamUGC.SetItemUpdateLanguage(updateHandle, m.Language), "language");
                if (plan.Includes(UploadFields.Title)) Require(SteamUGC.SetItemTitle(updateHandle, m.Title), "title");
                if (sendDescription)
                    Require(SteamUGC.SetItemDescription(updateHandle, m.Description), "description");
                if (plan.Includes(UploadFields.Tags)) Require(SteamUGC.SetItemTags(updateHandle, m.TagList), "tags");
                if (plan.Includes(UploadFields.Visibility))
                    Require(SteamUGC.SetItemVisibility(updateHandle, (ERemoteStoragePublishedFileVisibility)(int)m.Visibility), "visibility");
                if (m.IncludeContent) Require(SteamUGC.SetItemContent(updateHandle, plan.ContentPath), "content");
                if (plan.PreviewPath != null) Require(SteamUGC.SetItemPreview(updateHandle, plan.PreviewPath), "preview");
                submitCall?.Dispose();
                submitCall = CallResult<SubmitItemUpdateResult_t>.Create((result, ioFailure) =>
                {
                    pendingDone = null;
                    mutating = false;
                    mutationTimer.Stop();
                    updateHandle = UGCUpdateHandle_t.Invalid;
                    bool ok = !ioFailure && result.m_eResult == EResult.k_EResultOK;
                    if (ok && !result.m_bUserNeedsToAcceptWorkshopLegalAgreement && sendDescription)
                    {
                        try { plan.RememberPublishedDescription(); }
                        catch (Exception e) { System.Diagnostics.Debug.WriteLine("[Uploader] remember description: " + e.Message); }
                    }
                    done(new SteamReply
                    {
                        Ok = ok,
                        ItemId = id, LegalRequired = result.m_bUserNeedsToAcceptWorkshopLegalAgreement,
                        Uncertain = ioFailure || result.m_eResult == EResult.k_EResultTimeout,
                        Error = ok ? "" : Error("SubmitItemUpdate", result.m_eResult, ioFailure)
                    });
                });
                mutating = true;
                pendingDone = done;
                pendingId = id;
                mutationTimer.Restart();
                var call = SteamUGC.SubmitItemUpdate(updateHandle, plan.SubmitNote ?? "");
                if (call == SteamAPICall_t.Invalid) throw new InvalidOperationException("Steam rejected SubmitItemUpdate.");
                submitCall.Set(call);
            }
            catch { mutating = false; pendingDone = null; updateHandle = UGCUpdateHandle_t.Invalid; throw; }
        }

        internal void Tick()
        {
            if (queryDone != null && queryTimer.Elapsed.TotalSeconds > 90)
                CompleteQuery(null, Text.T("读取条目超时，请检查 Steam 连接。", "Item query timed out; check the Steam connection."));

            if (mutating && mutationTimer.Elapsed.TotalSeconds > 150)
            {
                var done = pendingDone;
                var id = pendingId;
                pendingDone = null;
                pendingId = 0;
                mutating = false;
                mutationTimer.Stop();
                updateHandle = UGCUpdateHandle_t.Invalid;
                createCall?.Dispose();
                createCall = null;
                submitCall?.Dispose();
                submitCall = null;
                done?.Invoke(new SteamReply
                {
                    Ok = false,
                    ItemId = id,
                    Uncertain = true,
                    Error = Text.T("Steam 上传超过 150 秒没有返回结果，结果不确定；请到工坊页面确认，不要立即连续重试。",
                        "Steam did not answer within 150 s; the result is uncertain. Check the Workshop page and do not retry immediately.")
                });
            }
        }

        private static void Require(bool accepted, string field)
        { if (!accepted) throw new InvalidOperationException(Text.T("Steam 拒绝设置：", "Steam rejected: ") + field); }

        private static string Error(string operation, EResult result, bool io)
        {
            var error = operation + ": " + (io ? "I/O failure" : result.ToString());
            if (result == EResult.k_EResultTimeout || io)
                error += Text.T("。结果尚不确定，请查看工坊页面。", ". Outcome is uncertain; check your Workshop page.");
            else if (result == EResult.k_EResultAccessDenied)
                error += Text.T("。Steam 拒绝访问：最常见的原因是短时间内重复更新触发了冷却，或条目不属于当前账号/游戏。请等待 5–10 分钟再试，不要连续点上传。",
                    ". Access denied: usually an update cooldown after repeated submissions, or the item belongs to another account/app. Wait 5-10 minutes and do not retry repeatedly.");
            else if (result == EResult.k_EResultLimitExceeded)
                error += Text.T("。已超过 Steam 的频率限制，请等待一段时间再试。",
                    ". Steam rate limit exceeded; wait before retrying.");
            return error;
        }

        public void Dispose()
        {
            queryDone = null;
            ReleaseQuery();
            createCall?.Dispose();
            submitCall?.Dispose();
        }
    }
}
