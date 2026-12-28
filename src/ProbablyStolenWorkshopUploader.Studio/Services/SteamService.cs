using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using ProbablyStolenWorkshopUploader.Core;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    internal sealed class SteamUploadResult
    {
        internal bool Success;
        internal bool LegalRequired;
        internal bool Uncertain;
        internal ulong ItemId;
        internal string Message = "";
    }

    /// <summary>
    /// Owns the Steamworks lifetime, the callback pump and the single in-flight request. All Steam
    /// calls happen on the UI thread because the callback pump is a DispatcherTimer.
    /// </summary>
    internal sealed class SteamService : IDisposable
    {
        private readonly StudioSettings settings;
        private readonly DispatcherTimer timer;
        private readonly SemaphoreSlim queryGate = new SemaphoreSlim(1, 1);
        private SteamBackend backend;
        private UploadSession session;
        private uint initializedAppId;
        private bool disposed;

        internal SteamService(StudioSettings settings)
        {
            this.settings = settings;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += OnTick;
        }

        internal event Action StateChanged;
        internal event Action Tick;

        /// <summary>
        /// Drops the current Steamworks session. Needed when the active game changes, because the
        /// AppID is fixed for the lifetime of an initialised Steamworks context.
        /// </summary>
        internal void Reset()
        {
            try { timer.Stop(); } catch { }
            backend?.Dispose();
            backend = null;
            session = null;
            initializedAppId = 0;
            DirectSteam.Shutdown();
            StateChanged?.Invoke();
        }

        internal bool DirectReady => !disposed && DirectSteam.Initialized && backend != null && backend.Available;
        internal bool Initialized => DirectSteam.Initialized;
        internal ulong UserId => backend?.CurrentUser ?? 0;
        internal string LastError { get; private set; } = "";

        internal string StatusText
        {
            get
            {
                if (!settings.UseDirectSteam) return "SteamCMD 模式";
                if (!DirectSteam.Initialized) return "Steam 未连接";
                if (backend == null || !backend.Available) return "Steam 已初始化，等待登录";
                return "Steam 已连接";
            }
        }

        internal bool TryInitialize()
        {
            if (disposed) return false;
            if (DirectReady) return true;
            if (!settings.UseDirectSteam)
            {
                LastError = "已关闭直接 Steam 模式";
                return false;
            }

            var appId = UploadSession.AppId;
            if (appId == 0)
            {
                LastError = "请先在设置中填写游戏的 Steam AppID。";
                return false;
            }
            if (!DirectSteam.Init(appId, StagingRoot.Resolve(settings)))
            {
                LastError = DirectSteam.Error;
                StudioLog.Warn("直接 Steam 初始化失败：" + LastError);
                return false;
            }
            initializedAppId = appId;
            backend ??= new SteamBackend();
            if (!timer.IsEnabled) timer.Start();
            LastError = backend.Available ? "" : "Steam 尚未登录或已离线，请连接后重试。";
            StudioLog.Info("直接 Steam 已初始化（AppID " + appId + "），SteamID " + UserId);
            StateChanged?.Invoke();
            return backend.Available;
        }

        /// <summary>
        /// Connects on demand, for the active game only. Nothing Steam-related happens at startup,
        /// so switching games costs nothing until you actually read or upload something.
        /// </summary>
        internal bool EnsureReady()
        {
            if (disposed) return false;
            if (!settings.UseDirectSteam) { LastError = "已关闭直接 Steam 模式"; return false; }
            if (DirectSteam.Initialized && initializedAppId != UploadSession.AppId)
            {
                StudioLog.Info("AppID 变化（" + initializedAppId + " → " + UploadSession.AppId + "），重建 Steam 会话。");
                Reset();
            }
            return DirectReady || TryInitialize();
        }

        /// <summary>
        /// Connects on demand for a read or an upload. Never throws: callers fall back to the
        /// public Web API when this returns false.
        /// </summary>
        internal bool TryEnsureReady()
        {
            try { return EnsureReady(); }
            catch (Exception e)
            {
                LastError = e.Message;
                StudioLog.Warn("Steam 连接失败：" + e.Message);
                return false;
            }
        }

        private void OnTick(object sender, EventArgs e)
        {
            DirectSteam.Pump();
            backend?.Tick();
            Tick?.Invoke();
        }

        internal async Task<RemoteItemInfo> QueryAsync(ulong id, string language, CancellationToken token)
        {
            if (!EnsureReady()) throw new InvalidOperationException("Steam 未连接：" + (LastError ?? ""));
            await queryGate.WaitAsync(token).ConfigureAwait(true);
            try
            {
                var completion = new TaskCompletionSource<(RemoteItem Item, string Error)>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                var activeBackend = backend;
                activeBackend.Query(id, (item, error) => completion.TrySetResult((item, error)), language);
                var timeout = Task.Delay(TimeSpan.FromSeconds(40), token);
                var finished = await Task.WhenAny(completion.Task, timeout).ConfigureAwait(true);
                if (finished != completion.Task)
                {
                    activeBackend.CancelQuery();
                    token.ThrowIfCancellationRequested();
                    throw new TimeoutException("读取远端超时，请检查 Steam 连接。");
                }
                var (item, error) = await completion.Task.ConfigureAwait(true);
                if (error != null) throw new InvalidOperationException(error);
                if (item == null) throw new InvalidOperationException("找不到工坊条目。");
                return new RemoteItemInfo
                {
                    Ok = true, Id = item.Id, Title = item.Title ?? "", Description = item.Description ?? "",
                    ConsumerAppId = item.ConsumerApp, Creator = item.Owner, Source = "steam",
                    Visibility = item.Visibility, Banned = item.Banned, AcceptedForUse = item.AcceptedForUse
                };
            }
            finally
            {
                queryGate.Release();
            }
        }

        internal async Task<SteamUploadResult> UploadAsync(UploadPlan plan, IBindingStore bindingStore, IProgress<string> progress,
            CancellationToken token)
        {
            if (!EnsureReady()) throw new InvalidOperationException("Steam 未连接：" + (LastError ?? ""));
            if (session?.Busy == true) throw new InvalidOperationException("Steam 仍在处理上一次上传。");
            await queryGate.WaitAsync(token).ConfigureAwait(true);
            try
            {
                return await RunUploadAsync(plan, bindingStore, progress, token).ConfigureAwait(true);
            }
            finally { queryGate.Release(); }
        }

        private async Task<SteamUploadResult> RunUploadAsync(UploadPlan plan, IBindingStore bindingStore,
            IProgress<string> progress, CancellationToken token)
        {
            if (session?.Busy == true) throw new InvalidOperationException("Steam 仍在处理上一次上传。");
            var active = session = new UploadSession(backend, bindingStore);
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            active.Changed = () =>
            {
                if (!active.Busy) completion.TrySetResult(true);
            };

            try
            {
                active.Start(plan);
            }
            catch (Exception e)
            {
                return new SteamUploadResult { Success = false, Message = e.Message };
            }

            var started = DateTime.UtcNow;
            while (!completion.Task.IsCompleted)
            {
                string detail = "";
                try { detail = backend.Progress; } catch { }
                progress?.Report(string.IsNullOrEmpty(detail) ? active.Status : active.Status + " · " + detail);
                if (token.IsCancellationRequested)
                    return new SteamUploadResult
                    {
                        Success = false, Uncertain = true,
                        Message = "已停止等待。Steam 可能仍在处理，请到工坊页面确认后再操作。"
                    };
                if ((DateTime.UtcNow - started).TotalMinutes > 10)
                    return new SteamUploadResult
                    {
                        Success = false, Uncertain = true,
                        Message = "等待 Steam 超过 10 分钟，结果不确定；请到工坊页面确认。"
                    };
                await Task.Delay(200, CancellationToken.None).ConfigureAwait(true);
            }

            return new SteamUploadResult
            {
                Success = active.CompletedItemId != 0,
                ItemId = active.LastItemId,
                LegalRequired = active.LegalRequired,
                Uncertain = active.Uncertain,
                Message = active.Status
            };
        }

        internal Task<SteamCmdOutcome> UploadViaSteamCmdAsync(UploadPlan plan, Action<string> log)
        {
            return Task.Run(() => SteamCmdUploader.Upload(settings, plan, log));
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            timer.Stop();
            try { backend?.Dispose(); } catch { }
            backend = null;
            session = null;
            DirectSteam.Shutdown();
        }
    }
}
