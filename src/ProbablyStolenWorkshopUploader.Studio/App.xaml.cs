using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ProbablyStolenWorkshopUploader.Core;
using ProbablyStolenWorkshopUploader.Studio.Services;
using ProbablyStolenWorkshopUploader.Studio.ViewModels;

namespace ProbablyStolenWorkshopUploader.Studio
{
    public partial class App : Application
    {
        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            // Command-line diagnostics print Chinese; a redirected stdout defaults to the OEM code page.
            try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
            StudioLog.Startup();
            DispatcherUnhandledException += (_, args) =>
            {
                WriteCrash(args.Exception);
                args.Handled = false;
            };
            AppDomain.CurrentDomain.UnhandledException += (_, args) => WriteCrash(args.ExceptionObject as Exception);

            if (e.Args.Contains("--self-test"))
            {
                Shutdown(SelfTest.Run(e.Args));
                return;
            }

            var reviewCheck = Array.IndexOf(e.Args, "--review");
            if (reviewCheck >= 0)
            {
                Shutdown(reviewCheck + 1 < e.Args.Length ? await ProbeReview(e.Args[reviewCheck + 1]) : 1);
                return;
            }

            var steamCheck = Array.IndexOf(e.Args, "--steam-check");
            if (steamCheck >= 0)
            {
                Shutdown(await ProbeSteam(steamCheck + 1 < e.Args.Length ? e.Args[steamCheck + 1] : null));
                return;
            }

            // Diagnostics: read one Workshop item through the public Web API (no Steamworks needed).
            var remoteIndex = Array.IndexOf(e.Args, "--remote");
            if (remoteIndex >= 0 && remoteIndex + 1 < e.Args.Length)
            {
                Shutdown(await ProbeRemote(e.Args[remoteIndex + 1]));
                return;
            }

            // Diagnostics: run the real scan for one mod folder and print what happened, so a
            // failure can be read without opening the UI and hunting through the log.
            var scanIndex = Array.IndexOf(e.Args, "--scan");
            if (scanIndex >= 0)
            {
                var target = scanIndex + 1 < e.Args.Length && !e.Args[scanIndex + 1].StartsWith("--")
                    ? e.Args[scanIndex + 1]
                    : null;
                Shutdown(RunScan(target));
                return;
            }

            var shotIndex = Array.IndexOf(e.Args, "--ui-shot");
            if (shotIndex >= 0)
            {
                var path = shotIndex + 1 < e.Args.Length ? e.Args[shotIndex + 1] : "ui.png";
                var theme = Option(e.Args, "--theme") ?? "dark";
                var page = Option(e.Args, "--page") ?? "overview";
                var wait = 0;
                if (int.TryParse(Option(e.Args, "--wait"), out var parsed) && parsed > 0) wait = parsed;
                var scroll = 0.0;
                if (double.TryParse(Option(e.Args, "--scroll"), out var scrolled) && scrolled > 0) scroll = scrolled;
                var dialog = Option(e.Args, "--dialog");
                try
                {
                    await RunScreenshot(path, theme, page, wait, scroll, dialog);
                }
                catch (Exception ex)
                {
                    WriteCrash(ex);
                    Shutdown(2);
                    return;
                }
                Shutdown();
                return;
            }

            ThemeService.Apply(StudioSettings.Load().Theme);

            // Two copies of the tool share one settings.json, one staging folder and one set of
            // records. The loser of that race reports "文件被占用" on every scan, so only one
            // normal window may run; the second launch just brings the first one forward.
            if (!SingleInstance.TryAcquire())
            {
                SingleInstance.ActivateExisting();
                Shutdown(0);
                return;
            }

            var window = new ShellWindow();
            MainWindow = window;
            window.Show();
        }

        /// <summary>
        /// <c>--remote &lt;id&gt;</c>: prints what the Workshop reports for one item. Uses the public
        /// Web API, so it works without a Steamworks session and without owning the game.
        /// </summary>
        private static async Task<int> ProbeReview(string path)
        {
            try
            {
                var store = new Sts2ProjectStore();
                var mod = ProjectStore.ReadMod(path);
                var id = store.LoadBinding(mod).ItemId;
                if (id == 0) { Console.WriteLine("未绑定 STS2 工坊条目"); return 1; }
                var target = store.LoadReviewTarget(mod, id);
                var review = await WorkshopReview.QuerySts2Async(id, target, StudioSettings.Load().Proxy, default);
                Console.WriteLine(review.Status + "\n" + review.Detail);
                return target == null || review.Status == "审核查询失败" ? 2 : 0;
            }
            catch (Exception e)
            {
                Console.WriteLine(e.Message);
                return 2;
            }
        }

        private static async Task<int> ProbeSteam(string raw)
        {
            var settings = StudioSettings.Load();
            settings.UseDirectSteam = true;
            UploadSession.AppId = settings.ActiveGame.AppId;
            Console.WriteLine("AppID=" + UploadSession.AppId + " · Windows integrity=" + EnvironmentProbe.IntegrityLevel());
            using var steam = new SteamService(settings);
            if (!steam.TryEnsureReady())
            {
                Console.WriteLine(steam.LastError);
                return 2;
            }
            Console.WriteLine("Steam 已连接");
            if (raw == null) return 0;
            if (!ulong.TryParse(raw, out var id)) return 1;
            try
            {
                var item = await steam.QueryAsync(id, "schinese", default);
                Console.WriteLine($"item={item.Id} app={item.ConsumerAppId} owned={item.Creator == steam.UserId}");
                return item.ConsumerAppId == UploadSession.AppId ? 0 : 2;
            }
            catch (Exception e)
            {
                Console.WriteLine(e.Message);
                return 2;
            }
        }

        private static async Task<int> ProbeRemote(string raw)
        {
            if (!ulong.TryParse(raw, out var id)) { Console.WriteLine("invalid id"); return 1; }
            var info = await SteamWeb.FetchAsync(id, StudioSettings.Load().Proxy, default);
            Console.WriteLine("ok=" + info.Ok + " id=" + info.Id + " app=" + info.ConsumerAppId +
                              " owner=" + info.Creator + " source=" + info.Source);
            Console.WriteLine("title=" + info.Title);
            Console.WriteLine("tags=" + info.Tags);
            Console.WriteLine("preview=" + info.PreviewUrl);
            Console.WriteLine("descriptionBytes=" + System.Text.Encoding.UTF8.GetByteCount(info.Description ?? ""));
            if (!string.IsNullOrWhiteSpace(info.Error)) Console.WriteLine("error=" + info.Error);
            return info.Ok ? 0 : 2;
        }

        /// <summary>
        /// <c>--scan [目录]</c>: runs the exact scan the file page runs, for one mod folder, and
        /// prints the plan or the full exception. Defaults to the first mod under the active game.
        /// </summary>
        private static int RunScan(string target)
        {
            var settings = StudioSettings.Load();
            Console.WriteLine("进程完整性级别：" + EnvironmentProbe.IntegrityLevel() +
                              " · 管理员=" + (EnvironmentProbe.IsElevated() ? "是" : "否"));
            Console.WriteLine("数据目录：" + StudioSettings.DataRoot + " · " + EnvironmentProbe.WriteProbe(StudioSettings.DataRoot));
            Console.WriteLine("Mods 目录：" + settings.ModsRoot);
            var staging = StagingRoot.Resolve(settings);
            Console.WriteLine("暂存目录：" + staging + " · " + EnvironmentProbe.WriteProbe(staging) +
                              (string.IsNullOrEmpty(StagingRoot.FallbackReason) ? "" : "（" + StagingRoot.FallbackReason + "）"));
            Console.WriteLine("日志文件：" + LogLauncher.CurrentFile + " · " + EnvironmentProbe.WriteProbe(Path.GetDirectoryName(LogLauncher.CurrentFile)));
            try
            {
                if (string.IsNullOrWhiteSpace(target))
                {
                    var errors = new List<string>();
                    var found = ProjectStore.Scan(settings.ModsRoot, errors);
                    foreach (var error in errors) Console.WriteLine("跳过：" + error);
                    if (found.Count == 0) { Console.WriteLine("没有找到可扫描的 Mod。"); return 1; }
                    target = found[0].Directory;
                }
                Console.WriteLine("扫描目标：" + target);
                var mod = ProjectStore.ReadMod(target);
                Console.WriteLine("清单：id=" + mod.Id + " name=" + mod.Name + " version=" + mod.Version);
                var metadata = new UploadMetadata
                {
                    Title = string.IsNullOrWhiteSpace(mod.Name) ? mod.Id : mod.Name,
                    Description = "",
                    Language = "schinese",
                    IncludeContent = true
                };
                var binding = new BindingState { ModId = mod.Id, AppId = UploadSession.AppId };
                using var plan = PackageBuilder.Build(mod, metadata, binding, staging, null, null, true);
                Console.WriteLine("成功：" + plan.Files.Count + " 个文件 · " + plan.TotalBytes + " 字节 · 暂存 " + plan.StageRoot);
                foreach (var warning in plan.Warnings) Console.WriteLine("提示：" + warning);
                return 0;
            }
            catch (Exception e)
            {
                Console.WriteLine("失败：" + e.GetType().Name + " · HResult=0x" + e.HResult.ToString("X8"));
                Console.WriteLine("消息：" + e.Message);
                Console.WriteLine(e.StackTrace);
                StudioLog.Error("--scan 失败：" + e);
                return 2;
            }
        }

        private static void WriteCrash(Exception exception)        {
            try
            {
                var path = Path.Combine(StudioSettings.DataRoot, "crash.log");
                Directory.CreateDirectory(StudioSettings.DataRoot);
                File.AppendAllText(path, "[" + DateTime.Now.ToString("O") + "] " +
                    (exception?.ToString() ?? "unknown") + Environment.NewLine);
            }
            catch { }
        }

        private static string Option(string[] args, string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        private static async Task RunScreenshot(string path, string theme, string page, int extraWait,
            double scroll = 0, string dialog = null)
        {
            ShellWindow.ScreenshotMode = true;
            ShellWindow.LiveSteam = Environment.GetCommandLineArgs().Contains("--steam");
            ThemeService.Apply(theme);
            var window = new ShellWindow
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -6000,
                Top = -6000,
                Width = 1440,
                Height = 920
            };
            window.Show();
            await window.WaitReadyAsync();
            window.Navigate(page);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(ShellWindow.LiveSteam ? 4500 : 900);
            if (dialog == "backup" || dialog == "newbackup")
                _ = window.ShowBackupManagerAsync(openNewBackup: dialog == "newbackup").ContinueWith(t =>
                {
                    if (t.Exception != null) Console.WriteLine("backup dialog failed: " + t.Exception);
                }, TaskScheduler.Default);
            else if (dialog == "identical")
                _ = window.ShowDiffAsync("本地与远端描述", "本地 · 简体中文", "两侧相同的描述",
                    "远端 · 简体中文", "两侧相同的描述");
            else if (dialog == "saved") window.Toast("已保存", "ok");
            if (dialog != null) await Task.Delay(500);
            if (scroll > 0)
            {
                window.ScrollPage(scroll);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            }
            await WaitForImagesAsync(window.Dispatcher);
            if (extraWait > 0) await Task.Delay(extraWait);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

            var root = (FrameworkElement)window.Content;
            var dpi = VisualTreeHelper.GetDpi(root);
            var width = Math.Max(1, (int)Math.Round(root.ActualWidth * dpi.DpiScaleX));
            var height = Math.Max(1, (int)Math.Round(root.ActualHeight * dpi.DpiScaleY));
            var bitmap = new RenderTargetBitmap(width, height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY,
                PixelFormats.Pbgra32);
            bitmap.Render(root);

            var directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(path);
            encoder.Save(stream);
            window.Close();
        }

        /// <summary>
        /// Waits until every [img] in the preview has finished downloading, so the screenshot
        /// shows the real bitmap instead of the "正在载入图片…" placeholder. Bounded so a dead
        /// link can never hang the harness.
        /// </summary>
        private static async Task WaitForImagesAsync(Dispatcher dispatcher)
        {
            for (var elapsed = 0; elapsed < 15000; elapsed += 100)
            {
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
                if (BbCode.BbCodeImageLoader.Pending == 0) return;
                await Task.Delay(100);
            }
        }
    }
}
