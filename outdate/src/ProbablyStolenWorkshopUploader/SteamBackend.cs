using System;
using System.Diagnostics;
using ProbablyStolenWorkshopUploader.Core;
using Steamworks;

namespace ProbablyStolenWorkshopUploader
{
    // Uses the game's Steam initialization and callback pump, always on the Unity thread.
    internal sealed class SteamBackend : IWorkshopBackend, IDisposable
    {
        private CallResult<SteamUGCQueryCompleted_t> queryCall;
        private CallResult<CreateItemResult_t> createCall;
        private CallResult<SubmitItemUpdateResult_t> submitCall;
        private UGCQueryHandle_t queryHandle = UGCQueryHandle_t.Invalid;
        private UGCUpdateHandle_t updateHandle = UGCUpdateHandle_t.Invalid;
        private Action<RemoteItem, string> queryDone;
        private readonly Stopwatch queryTimer = new Stopwatch();
        private readonly Stopwatch mutationTimer = new Stopwatch();
        private bool mutating;

        public bool Available => SteamManager.Initialized && SteamUtils.GetAppID().m_AppId == UploadSession.AppId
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
            if (queryHandle != UGCQueryHandle_t.Invalid && SteamManager.Initialized)
                SteamUGC.ReleaseQueryUGCRequest(queryHandle);
            queryHandle = UGCQueryHandle_t.Invalid;
        }

        public void Create(Action<SteamReply> done)
        {
            if (mutating) throw new InvalidOperationException("Steam mutation is busy.");
            createCall?.Dispose();
            createCall = CallResult<CreateItemResult_t>.Create((result, ioFailure) =>
            {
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
            mutationTimer.Restart();
            try
            {
                var call = SteamUGC.CreateItem(new AppId_t(UploadSession.AppId), EWorkshopFileType.k_EWorkshopFileTypeCommunity);
                if (call == SteamAPICall_t.Invalid) throw new InvalidOperationException("Steam rejected CreateItem; check your Workshop page before retrying.");
                createCall.Set(call);
            }
            catch { mutating = false; throw; }
        }

        public void Submit(ulong id, UploadPlan plan, Action<SteamReply> done)
        {
            if (mutating) throw new InvalidOperationException("Steam mutation is busy.");
            updateHandle = SteamUGC.StartItemUpdate(new AppId_t(UploadSession.AppId), new PublishedFileId_t(id));
            if (updateHandle == UGCUpdateHandle_t.Invalid) throw new InvalidOperationException("Steam rejected StartItemUpdate.");
            try
            {
                var m = plan.Metadata;
                Require(SteamUGC.SetItemUpdateLanguage(updateHandle, m.Language), "language");
                Require(SteamUGC.SetItemTitle(updateHandle, m.Title), "title");
                // 描述没变化就不提交描述字段：Steam 会保留远端原文，避免无意义的整段重传。
                bool descriptionUnchanged = plan.DescriptionUnchanged;
                if (!descriptionUnchanged)
                    Require(SteamUGC.SetItemDescription(updateHandle, m.Description), "description");
                Require(SteamUGC.SetItemTags(updateHandle, m.TagList), "tags");
                Require(SteamUGC.SetItemVisibility(updateHandle, (ERemoteStoragePublishedFileVisibility)(int)m.Visibility), "visibility");
                if (m.IncludeContent) Require(SteamUGC.SetItemContent(updateHandle, plan.ContentPath), "content");
                if (plan.PreviewPath != null) Require(SteamUGC.SetItemPreview(updateHandle, plan.PreviewPath), "preview");
                submitCall?.Dispose();
                submitCall = CallResult<SubmitItemUpdateResult_t>.Create((result, ioFailure) =>
                {
                    mutating = false;
                    mutationTimer.Stop();
                    updateHandle = UGCUpdateHandle_t.Invalid;
                    bool ok = !ioFailure && result.m_eResult == EResult.k_EResultOK;
                    if (ok)
                    {
                        try { plan.RememberPublishedDescription(); }
                        catch (Exception e) { UnityEngine.Debug.LogWarning("[Uploader] remember description: " + e.Message); }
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
                mutationTimer.Restart();
                var call = SteamUGC.SubmitItemUpdate(updateHandle, m.ChangeNote);
                if (call == SteamAPICall_t.Invalid) throw new InvalidOperationException("Steam rejected SubmitItemUpdate.");
                submitCall.Set(call);
            }
            catch { mutating = false; updateHandle = UGCUpdateHandle_t.Invalid; throw; }
        }

        internal void Tick()
        {
            if (queryDone != null && queryTimer.Elapsed.TotalSeconds > 90)
                CompleteQuery(null, Text.T("读取条目超时，请检查 Steam 连接。", "Item query timed out; check the Steam connection."));
        }

        private static void Require(bool accepted, string field)
        { if (!accepted) throw new InvalidOperationException(Text.T("Steam 拒绝设置：", "Steam rejected: ") + field); }

        private static string Error(string operation, EResult result, bool io)
        {
            var error = operation + ": " + (io ? "I/O failure" : result.ToString());
            if (result == EResult.k_EResultTimeout || io)
                error += Text.T("。结果尚不确定，请查看工坊页面。", ". Outcome is uncertain; check your Workshop page.");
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
