using System;
using System.Linq;

namespace ProbablyStolenWorkshopUploader.Core
{
    internal sealed class UploadSession
    {
        /// <summary>
        /// AppID of the game currently being published. Defaults to Probably Stolen; the studio
        /// sets it from the active game profile so one build can serve several games.
        /// </summary>
        internal static uint AppId = 4348910;
        private readonly IWorkshopBackend steam;
        private readonly IBindingStore store;
        internal bool Busy { get; private set; }
        internal string Status { get; private set; } = "";
        internal bool LegalRequired { get; private set; }
        internal bool Uncertain { get; private set; }
        internal ulong LastItemId { get; private set; }
        internal ulong CompletedItemId { get; private set; }
        internal Action Changed;
        private UploadPlan current;

        internal UploadSession(IWorkshopBackend steam, IBindingStore store)
        { this.steam = steam; this.store = store; }

        internal void Message(string value)
        { Status = value; Changed?.Invoke(); }

        private void Ready()
        {
            if (Busy) throw new InvalidOperationException(Text.T("正在处理上一项请求。", "A request is already running."));
            if (!steam.Available) throw new InvalidOperationException(Text.T("Steam 尚未就绪，请通过 Steam 启动正式版。", "Steam is unavailable; launch the full game through Steam."));
        }

        private bool CheckOwner(RemoteItem item, ulong expected)
        {
            if (item == null || item.Id != expected || item.ConsumerApp != AppId || item.Owner != steam.CurrentUser)
            {
                Finish(Text.T("条目不属于本游戏或当前 Steam 账号，已停止。", "Stopped: the item does not belong to this game and current Steam account."));
                return false;
            }
            return true;
        }

        internal void Bind(LocalMod mod, ulong id)
        {
            Ready();
            if (id == 0) throw new InvalidOperationException("Invalid Workshop ID.");
            Busy = true;
            Message(Text.T("核对条目作者与游戏…", "Checking item owner and game…"));
            try
            {
                steam.Query(id, (item, error) => Guard(() =>
                {
                    if (error != null) { Finish(error); return; }
                    if (!CheckOwner(item, id)) return;
                    var binding = store.LoadBinding(mod);
                    if (binding.ItemId != id) binding.PublishedDescriptions.Clear();
                    binding.ItemId = id;
                    binding.CreationPending = false;
                    binding.LastUploadedUtc = binding.ContentHash = "";
                    binding.UploadedFiles = null;
                    store.SaveBinding(mod, binding);
                    LastItemId = id;
                    Finish(Text.T("已绑定工坊条目：", "Bound Workshop item: ") + id);
                }));
            }
            catch (Exception e) { Finish(e.Message); }
        }

        internal void Unbind(LocalMod mod)
        {
            Ready();
            var existing = store.LoadBinding(mod);
            if (existing.CreationPending)
                throw new InvalidOperationException(Text.T("新建结果未确定，请先查找并绑定现有 ID。", "Creation is unresolved; find and bind the existing item first."));
            store.SaveBinding(mod, new BindingState { ModId = mod.Id });
            LastItemId = 0;
            Message(Text.T("已解除本地绑定，远端条目保留。", "Local binding removed. The remote item is retained."));
        }

        internal void ResolveUncreated(LocalMod mod)
        {
            Ready();
            var state = store.LoadBinding(mod);
            if (!state.CreationPending || state.ItemId != 0)
                throw new InvalidOperationException("Creation state changed.");
            state.CreationPending = false;
            store.SaveBinding(mod, state);
            Message(Text.T("已按确认解除待确认状态。下次提交会新建条目。", "Unresolved state cleared as confirmed. The next submission creates a new item."));
        }

        /// <summary>逐个语言读取远端标题与描述（Steam 查询是单飞的，所以串行排队）。</summary>
        internal void FetchAll(LocalMod mod, Action<System.Collections.Generic.List<RemoteText>> received)
        {
            Ready();
            var binding = store.LoadBinding(mod);
            if (binding.ItemId == 0 || binding.CreationPending)
                throw new InvalidOperationException(Text.T("请先核验并绑定工坊条目。", "Verify and bind a Workshop item first."));
            Busy = true;
            Message(Text.T("正在读取各语言远端文本…", "Reading Workshop text for every language…"));
            var results = new System.Collections.Generic.List<RemoteText>();
            var pending = System.Linq.Enumerable.ToArray(UploadMetadata.Languages);
            var index = 0;
            Action next = null;
            next = () => Guard(() =>
            {
                if (index >= pending.Length)
                {
                    // Steam 对缺失译文会回退到英文；把这种条目标出来，应用时跳过。
                    var english = results.Find(x => x.Language == "english");
                    if (english != null)
                        foreach (var entry in results)
                            if (entry.Language != "english"
                                && entry.Title == english.Title && entry.Description == english.Description)
                                entry.Fallback = true;
                    Finish(Text.T("已读取 ", "Read ") + results.Count + Text.T(" 种语言的远端文本。", " language(s) from the Workshop."));
                    received(results);
                    return;
                }
                var language = pending[index++];
                Message(UploadMetadata.LanguageName(language) + " …");
                steam.Query(binding.ItemId, (item, error) =>
                {
                    if (error != null) { Finish(error); return; }
                    if (!CheckOwner(item, binding.ItemId)) return;
                    if (item.Title != null || item.Description != null)
                        results.Add(new RemoteText
                        {
                            Language = language,
                            Title = item.Title ?? "",
                            Description = item.Description ?? ""
                        });
                    next();
                }, language);
            });
            next();
        }
        internal void FetchDescription(LocalMod mod, string language, Action<string> received)
        {
            Ready();
            if (!UploadMetadata.Languages.Contains(language)) throw new InvalidOperationException("Invalid Steam language.");
            var binding = store.LoadBinding(mod);
            if (binding.ItemId == 0 || binding.CreationPending)
                throw new InvalidOperationException(Text.T("请先核验并绑定工坊条目。", "Verify and bind a Workshop item first."));
            Busy = true;
            Message(Text.T("正在读取远端描述…", "Reading Workshop description…"));
            try
            {
                steam.Query(binding.ItemId, (item, error) => Guard(() =>
                {
                    if (error != null) { Finish(error); return; }
                    if (!CheckOwner(item, binding.ItemId)) return;
                    var latest = store.LoadBinding(mod);
                    if (latest.ItemId != binding.ItemId || latest.CreationPending)
                    { Finish(Text.T("绑定已变化，请重新同步。", "Binding changed; sync again.")); return; }
                    if (item.Description == null)
                    { Finish(Text.T("未取得完整描述，草稿保留。", "Full description unavailable. Draft retained.")); return; }
                    Finish(Text.T("远端描述已读取，本地草稿尚未更改。", "Workshop description received. Local draft is unchanged."));
                    received(item.Description);
                }), language);
            }
            catch (Exception e) { Finish(e.Message); }
        }

        internal void Start(UploadPlan plan)
        {
            Ready();
            var latest = store.LoadBinding(plan.Mod);
            if (latest.ItemId != plan.Binding.ItemId || latest.CreationPending)
                throw new InvalidOperationException(Text.T("绑定已变化，请重新预览。", "Binding changed; rebuild the preview."));
            plan.Metadata.Validate(plan.SelectedFields ?? UploadFields.All);
            plan.ValidateStaging();
            current = plan;
            Busy = true;
            LegalRequired = false;
            Uncertain = false;
            CompletedItemId = 0;
            LastItemId = latest.ItemId;
            try
            {
                if (latest.ItemId != 0)
                {
                    Message(Text.T("核对条目作者与游戏…", "Checking item owner and game…"));
                    steam.Query(latest.ItemId, (item, error) => Guard(() =>
                    {
                        if (error != null) { Finish(error); return; }
                        if (CheckOwner(item, latest.ItemId)) Submit();
                    }));
                    return;
                }
                // Persist the intent BEFORE asking Steam to create a remote item.
                plan.Binding.CreationPending = true;
                store.SaveBinding(plan.Mod, plan.Binding);
                Message(Text.T("正在新建工坊条目…", "Creating Workshop item…"));
                steam.Create(reply => Guard(() =>
                {
                    Uncertain = reply.Uncertain;
                    if (reply.ItemId != 0)
                    {
                        LastItemId = plan.Binding.ItemId = reply.ItemId;
                        plan.Binding.CreationPending = false;
                        if (plan.SelectedFields.HasValue) plan.Binding.SeedLocalDescriptions(null);
                        try { store.SaveBinding(plan.Mod, plan.Binding); }
                        catch (Exception e)
                        {
                            Finish(Text.T("已创建条目，但绑定写入失败。请记录并手动绑定 ID：", "Item created, but saving the binding failed. Record and bind this ID: ")
                                + reply.ItemId + "\n" + e.Message);
                            return;
                        }
                    }
                    else if (!reply.Uncertain)
                    {
                        plan.Binding.CreationPending = false;
                        store.SaveBinding(plan.Mod, plan.Binding);
                    }
                    if (!reply.Ok || reply.ItemId == 0) { Finish(reply.Error); return; }
                    if (reply.LegalRequired) { NeedLegal(); return; }
                    Submit();
                }));
            }
            catch (Exception e) { Finish(e.Message); }
        }

        private void Submit()
        {
            Message(Text.T("正在上传…", "Uploading…"));
            steam.Submit(current.Binding.ItemId, current, reply => Guard(() =>
            {
                Uncertain = reply.Uncertain;
                if (!reply.Ok) { Finish(reply.Error); return; }
                if (reply.LegalRequired) { NeedLegal(); return; }
                CompletedItemId = current.Binding.ItemId;
                current.Binding.LastUploadedUtc = DateTime.UtcNow.ToString("O");
                if (current.Metadata.IncludeContent)
                {
                    current.Binding.ContentHash = current.ContentHash;
                    current.Binding.UploadedFiles = current.Files.Select(f => f.Copy()).ToList();
                    current.Binding.ContentReceiptUpdated = true;
                }
                try { store.SaveBinding(current.Mod, current.Binding); }
                catch (Exception e)
                {
                    Finish(Text.T("Steam 已完成上传，但本地记录写入失败：", "Steam upload completed, but saving the local receipt failed: ") + e.Message);
                    return;
                }
                Finish(Text.T("上传完成。工坊 ID：", "Upload complete. Workshop ID: ") + current.Binding.ItemId);
            }));
        }

        private void NeedLegal()
        {
            LegalRequired = true;
            Finish(Text.T("条目 ID 已保留。请打开工坊页面接受协议，再重新预览并提交。", "Item ID retained. Open its Workshop page, accept the legal agreement, then preview and submit again."));
        }

        private void Guard(Action action)
        {
            try { action(); }
            catch (Exception e) { Finish(e.Message); }
        }

        private void Finish(string message)
        {
            Busy = false;
            current = null;
            Message(string.IsNullOrEmpty(message) ? Text.T("Steam 请求失败。", "Steam request failed.") : message);
        }
    }
}
