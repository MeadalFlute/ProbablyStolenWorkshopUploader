using System;
using System.Diagnostics;
using ProbablyStolenWorkshopUploader.Core;
using Steamworks;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    /// <summary>Steamworks UGC backend. All calls must run on the UI thread that pumps callbacks.</summary>
    internal sealed class SteamBackend : IWorkshopBackend, IDisposable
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

        public ulong CurrentUser
        {
            get
            {
                try { return SteamUser.GetSteamID().m_SteamID; }
                catch { return 0; }
            }
        }

        public string Progress
        {
            get
            {
                if (!Available) return "Steam 连接不可用，等待回调…";
                if (updateHandle == UGCUpdateHandle_t.Invalid) return "";
                var phase = SteamUGC.GetItemUpdateProgress(updateHandle, out var processed, out var total);
                string label = phase switch
                {
                    EItemUpdateStatus.k_EItemUpdateStatusPreparingConfig => "准备发布信息",
                    EItemUpdateStatus.k_EItemUpdateStatusPreparingContent => "准备文件",
                    EItemUpdateStatus.k_EItemUpdateStatusUploadingContent => "上传文件",
                    EItemUpdateStatus.k_EItemUpdateStatusUploadingPreviewFile => "上传封面",
                    EItemUpdateStatus.k_EItemUpdateStatusCommittingChanges => "提交更改",
                    _ => "等待 Steam"
                };
                var bytes = total == 0 ? "" : $"  {processed / 1048576d:0.00} / {total / 1048576d:0.00} MiB";
                return label + bytes + (mutationTimer.Elapsed.TotalMinutes < 5 ? "" : " · 仍在等待 Steam，请勿重复提交");
            }
        }

        public void Query(ulong id, Action<RemoteItem, string> done, string language = null)
        {
            if (queryDone != null || mutating) throw new InvalidOperationException("Steam 请求正忙。");
            queryHandle = SteamUGC.CreateQueryUGCDetailsRequest(new[] { new PublishedFileId_t(id) }, 1);
            if (queryHandle == UGCQueryHandle_t.Invalid) throw new InvalidOperationException("Steam 拒绝了详情查询。");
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
                            error = "找不到工坊条目。";
                        else if (details.m_eResult != EResult.k_EResultOK) error = Error("Item details", details.m_eResult, false);
                        else item = new RemoteItem
                        {
                            Id = details.m_nPublishedFileId.m_PublishedFileId, Owner = details.m_ulSteamIDOwner,
                            ConsumerApp = details.m_nConsumerAppID.m_AppId,
                            Visibility = (int)details.m_eVisibility,
                            Title = language == null ? null : details.m_rgchTitle,
                            Description = language == null ? null : details.m_rgchDescription,
                            Banned = details.m_bBanned,
                            AcceptedForUse = details.m_bAcceptedForUse
                        };
                    }
                    catch (Exception e) { error = e.Message; }
                    CompleteQuery(item, error);
                });
                var call = SteamUGC.SendQueryUGCRequest(queryHandle);
                if (call == SteamAPICall_t.Invalid) throw new InvalidOperationException("Steam 拒绝了 SendQueryUGCRequest。");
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
            if (mutating) throw new InvalidOperationException("Steam 请求正忙。");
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
                if (call == SteamAPICall_t.Invalid)
                    throw new InvalidOperationException("Steam 拒绝了 CreateItem；请先检查工坊页面再重试。");
                createCall.Set(call);
            }
            catch { mutating = false; pendingDone = null; throw; }
        }

        public void Submit(ulong id, UploadPlan plan, Action<SteamReply> done)
        {
            if (mutating) throw new InvalidOperationException("Steam 请求正忙。");
            updateHandle = SteamUGC.StartItemUpdate(new AppId_t(UploadSession.AppId), new PublishedFileId_t(id));
            if (updateHandle == UGCUpdateHandle_t.Invalid) throw new InvalidOperationException("Steam 拒绝了 StartItemUpdate。");
            try
            {
                var m = plan.Metadata;
                var sendDescription = plan.SelectedFields.HasValue
                    ? plan.Includes(UploadFields.Description)
                    : !plan.DescriptionUnchanged;
                if (plan.Includes(UploadFields.Title) || sendDescription)
                    Require(SteamUGC.SetItemUpdateLanguage(updateHandle, m.Language), "language");
                if (plan.Includes(UploadFields.Title)) Require(SteamUGC.SetItemTitle(updateHandle, m.Title), "title");
                if (sendDescription)
                    Require(SteamUGC.SetItemDescription(updateHandle, m.Description), "description");
                if (plan.Includes(UploadFields.Tags)) Require(SteamUGC.SetItemTags(updateHandle, m.TagList), "tags");
                if (plan.Includes(UploadFields.Visibility))
                    Require(SteamUGC.SetItemVisibility(updateHandle,
                        (ERemoteStoragePublishedFileVisibility)(int)m.Visibility), "visibility");
                if (m.IncludeContent) Require(SteamUGC.SetItemContent(updateHandle, plan.ContentPath), "content");
                if (plan.PreviewPath != null) Require(SteamUGC.SetItemPreview(updateHandle, plan.PreviewPath), "preview");
                submitCall?.Dispose();
                submitCall = CallResult<SubmitItemUpdateResult_t>.Create((result, ioFailure) =>
                {
                    pendingDone = null;
                    mutating = false;
                    mutationTimer.Stop();
                    updateHandle = UGCUpdateHandle_t.Invalid;
                    var ok = !ioFailure && result.m_eResult == EResult.k_EResultOK;
                    if (ok && !result.m_bUserNeedsToAcceptWorkshopLegalAgreement && sendDescription)
                    {
                        try { plan.RememberPublishedDescription(); }
                        catch (Exception e) { StudioLog.Warn("记录描述基准失败：" + e.Message); }
                    }
                    done(new SteamReply
                    {
                        Ok = ok, ItemId = id,
                        LegalRequired = result.m_bUserNeedsToAcceptWorkshopLegalAgreement,
                        Uncertain = ioFailure || result.m_eResult == EResult.k_EResultTimeout,
                        Error = ok ? "" : Error("SubmitItemUpdate", result.m_eResult, ioFailure)
                    });
                });
                mutating = true;
                pendingDone = done;
                pendingId = id;
                mutationTimer.Restart();
                var call = SteamUGC.SubmitItemUpdate(updateHandle, plan.SubmitNote ?? "");
                if (call == SteamAPICall_t.Invalid) throw new InvalidOperationException("Steam 拒绝了 SubmitItemUpdate。");
                submitCall.Set(call);
            }
            catch
            {
                mutating = false;
                pendingDone = null;
                updateHandle = UGCUpdateHandle_t.Invalid;
                throw;
            }
        }

        internal void Tick()
        {
            if (queryDone != null && queryTimer.Elapsed.TotalSeconds > 90)
                CompleteQuery(null, "读取条目超时，请检查 Steam 连接。");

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
                    Ok = false, ItemId = id, Uncertain = true,
                    Error = "Steam 上传超过 150 秒没有返回结果，结果不确定；请到工坊页面确认，不要立即连续重试。"
                });
            }
        }

        private static void Require(bool accepted, string field)
        {
            if (!accepted) throw new InvalidOperationException("Steam 拒绝设置：" + field);
        }

        private static string Error(string operation, EResult result, bool io)
        {
            var error = operation + ": " + (io ? "I/O failure" : result.ToString());
            if (result == EResult.k_EResultTimeout || io)
                error += "。结果尚不确定，请查看工坊页面。";
            else if (result == EResult.k_EResultAccessDenied)
                error += "。Steam 拒绝访问：常见原因是短时间内重复更新触发冷却，或条目不属于当前账号/游戏。请等待 5–10 分钟再试。";
            else if (result == EResult.k_EResultLimitExceeded)
                error += "。已超过 Steam 的频率限制，请等待一段时间再试。";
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
