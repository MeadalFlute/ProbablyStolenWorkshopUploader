using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ProbablyStolenWorkshopUploader.Core;
using ProbablyStolenWorkshopUploader.Studio.ViewModels;

namespace ProbablyStolenWorkshopUploader.Studio.Views
{
    public partial class PublishView : UserControl, IPage
    {
        private sealed class CheckItem
        {
            public string Text { get; set; }
            public Brush Brush { get; set; }
        }

        private readonly ShellWindow shell;
        private readonly Workspace workspace;
        private bool publishing;

        public PublishView(ShellWindow shell, Workspace workspace)
        {
            InitializeComponent();
            this.shell = shell;
            this.workspace = workspace;
            DataContext = workspace;
            // Pages are cached and re-hosted every time the author switches tabs; subscribe on
            // every Loaded so an async refresh or a restore from another page still updates this view.
            Loaded += (_, __) => workspace.Refreshed += OnRefreshed;
            Unloaded += (_, __) => workspace.Refreshed -= OnRefreshed;
            Refresh();
        }

        public void Refresh()
        {
            RemoteWarning.Visibility = workspace.RemoteNewer ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            TargetHint.Visibility = workspace.IsBound ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
            RebuildChecks();
        }

        private void OnRefreshed() => Dispatcher.BeginInvoke(new Action(Refresh));

        private void RebuildChecks()
        {
            var checks = new List<CheckItem>();
            var ok = (Brush)FindResource("App.Success");
            var warn = (Brush)FindResource("App.Warn");
            var muted = (Brush)FindResource("App.TextTertiary");

            checks.Add(new CheckItem
            {
                Text = string.IsNullOrWhiteSpace(workspace.Title) ? "标题为空" : "标题已填写（" + workspace.ActiveLanguageName + "）",
                Brush = string.IsNullOrWhiteSpace(workspace.Title) ? warn : ok
            });
            var descriptionBytes = Encoding.UTF8.GetByteCount(workspace.Description ?? "");
            checks.Add(new CheckItem
            {
                Text = descriptionBytes == 0 ? "描述为空"
                    : descriptionBytes >= 8000 ? "描述超过 8,000 字节，Steam 会拒绝"
                    : "描述 " + descriptionBytes.ToString("N0") + " / 8,000 字节",
                Brush = descriptionBytes == 0 || descriptionBytes >= 8000 ? warn : ok
            });
            checks.Add(new CheckItem
            {
                Text = workspace.HasPlan
                    ? "文件包已扫描：" + workspace.Plan.Files.Count + " 个文件"
                    : "文件包尚未扫描完成",
                Brush = workspace.HasPlan ? ok : warn
            });
            if (workspace.IsBound)
            {
                checks.Add(new CheckItem
                {
                    Text = workspace.RemoteNewer ? "远端描述有更新，发布前需要确认覆盖"
                        : workspace.RemoteVerified ? "已核对远端，与本地记录一致"
                        : "尚未核对远端（发布时会再尝试）",
                    Brush = workspace.RemoteNewer ? warn : workspace.RemoteVerified ? ok : muted
                });
            }
            else
            {
                checks.Add(new CheckItem { Text = "新条目默认私密，发布后可在工坊页调整", Brush = muted });
            }
            if (workspace.Changes.FirstOrDefault(c => c.Key == FieldKey.Content)?.IsSelected == true)
                checks.Add(new CheckItem { Text = "会替换工坊上的整个文件包", Brush = muted });

            var pending = workspace.Changes.Where(c => c.Tone == "unknown" && c.IsEnabled).Select(c => c.Label).ToList();
            if (pending.Count > 0)
                checks.Add(new CheckItem { Text = string.Join("、", pending) + " 待确认，不会提交", Brush = muted });

            var selected = workspace.Changes.Count(c => c.IsSelected);
            if (selected == 0)
                checks.Add(new CheckItem { Text = "没有勾选任何字段，无法发布", Brush = warn });

            Checks.ItemsSource = checks;
            if (!publishing) PublishButton.IsEnabled = workspace.Changes.Any(c => c.IsSelected);
        }

        private void StartProgress()
        {
            publishing = true;
            PublishButton.IsEnabled = false;
            ProgressPanel.Visibility = System.Windows.Visibility.Visible;
            ProgressText.Text = "正在准备…";
            ResultCard.Visibility = System.Windows.Visibility.Collapsed;
            var animation = new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(650))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever
            };
            ProgressPulse.BeginAnimation(OpacityProperty, animation);
        }

        private void StopProgress()
        {
            publishing = false;
            ProgressPanel.Visibility = System.Windows.Visibility.Collapsed;
            ProgressPulse.BeginAnimation(OpacityProperty, null);
            ProgressPulse.Opacity = 1;
            RebuildChecks();
        }

        private async void OnPublishClick(object sender, RoutedEventArgs e)
        {
            if (publishing) return;
            PublishRequest request;
            try
            {
                ActionHint.Text = "正在保存草稿并准备内容包…";
                request = await workspace.PreparePublishAsync();
            }
            catch (Exception ex)
            {
                ActionHint.Text = "发布前会再次核对远端，并保存一份草稿快照。";
                await shell.ShowMessageAsync("无法准备发布", ex.Message);
                return;
            }

            try
            {
                var message = request.Summary;
                if (request.Warnings.Count > 0)
                    message += "\n\n注意：\n· " + string.Join("\n· ", request.Warnings);
                if (request.NeedsRemoteAck)
                    message += "\n\n⚠ " + request.RemoteAckMessage;
                message += "\n\n提交后 Steam 会立即更新这个条目。";

                var confirmed = await shell.ConfirmAsync(
                    request.Plan.IsNew ? "创建并发布新条目？" : "更新工坊条目 " + request.Plan.Binding.ItemId + "？",
                    message,
                    request.Plan.IsNew ? "创建并发布" : "确认发布",
                    danger: request.NeedsRemoteAck,
                    requireAck: request.NeedsRemoteAck,
                    ackText: "我确认用本地版本覆盖远端较新的内容");
                if (!confirmed)
                {
                    request.Plan?.Dispose();
                    ActionHint.Text = "已取消发布，草稿仍然保留。";
                    return;
                }

                StartProgress();
                var progress = new Progress<string>(text =>
                {
                    ProgressText.Text = text;
                    ActionHint.Text = text;
                });
                var result = await workspace.ExecutePublishAsync(request, progress, CancellationToken.None);
                if (result.Success)
                {
                    ResultCard.Visibility = System.Windows.Visibility.Visible;
                    ResultText.Text = "条目 " + result.ItemId + " 已更新 · " + DateTime.Now.ToString("HH:mm:ss") +
                                      "\nSteam 可能需要几分钟刷新页面。";
                    shell.Toast("发布成功 · 条目 " + result.ItemId, "ok");
                    ActionHint.Text = "发布完成。";
                }
                else
                {
                    ActionHint.Text = "发布未完成。";
                    var text = result.Message;
                    if (result.LegalRequired)
                        text += "\n\n请先在 Steam 工坊页面接受法律协议，然后重试。";
                    if (result.Uncertain)
                        text += "\n\n结果不确定：请打开工坊页面确认，不要连续重试。";
                    await shell.ShowMessageAsync(result.Uncertain ? "结果不确定" : "发布失败", text);
                }
            }
            finally
            {
                StopProgress();
                RebuildChecks();
            }
        }

        private async void OnDiffRemote(object sender, RoutedEventArgs e)
        {
            if (!workspace.HasRemoteText)
            {
                await shell.ShowMessageAsync("还没有远端文本", "请先同步远端。");
                return;
            }
            await shell.ShowDiffAsync("本地与远端描述",
                "本地 · " + workspace.ActiveLanguageName, workspace.Description,
                "远端 · " + workspace.ActiveLanguageName, workspace.RemoteDescriptionText);
        }

        private async void OnLoadRemote(object sender, RoutedEventArgs e)
        {
            if (!await shell.ConfirmAsync("同步远端所有文本",
                    "将用远端所有语言的标题与描述替换本地草稿；替换前会先备份本地文案。",
                    "同步远端文本")) return;
            await workspace.LoadRemoteIntoDraftAsync();
            Refresh();
        }

        private async void OnSyncRemote(object sender, RoutedEventArgs e)
        {
            await workspace.RefreshRemoteAsync(false);
            Refresh();
        }

        private void OnOpenWorkshop(object sender, RoutedEventArgs e) => workspace.OpenWorkshop();
        private async void OnCheckReview(object sender, RoutedEventArgs e)
        {
            shell.ShowPage("overview");
            await workspace.CheckReviewAsync();
        }
    }
}
