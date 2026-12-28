using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ProbablyStolenWorkshopUploader.Core;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    internal sealed record ReviewDisplay(string Status, string Detail);
    internal sealed record Sts2ReviewTarget(string Key, ReviewDisplay Cached = null);

    internal static class WorkshopReview
    {
        internal const uint Sts2AppId = 2868840;
        internal const string Sts2PolicyUrl = "https://megacrit.com/sts2-mod-rules/";
        private const string Endpoint = "https://modstatus.megacrit.com";
        private const int MaxAnswerBytes = 4096;

        internal static bool IsContentKey(string value) =>
            value?.Length == 64 && value.All(Uri.IsHexDigit);

        // Mega Crit's protocol: UTF-8 paths in byte order, each followed by the size and raw SHA-256.
        // Work from the upload receipt so local edits cannot change which revision we ask about.
        internal static string ContentKey(IEnumerable<PackageFile> files)
        {
            if (files == null) return null;
            var entries = new List<(byte[] Path, PackageFile File)>();
            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in files)
            {
                var name = file.Path?.Replace('\\', '/');
                if (string.IsNullOrEmpty(name) || name.StartsWith('/') || name.Contains(':') || name.Contains('\0') ||
                    name.Split('/').Any(part => part is "" or "." or "..") || !paths.Add(name) ||
                    file.Size < 0 || !IsContentKey(file.Hash)) return null;
                entries.Add((Encoding.UTF8.GetBytes(name), file));
            }
            if (entries.Count == 0) return null;
            entries.Sort((left, right) => left.Path.AsSpan().SequenceCompareTo(right.Path));
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Span<byte> size = stackalloc byte[8];
            foreach (var entry in entries)
            {
                BinaryPrimitives.WriteUInt64BigEndian(size, (ulong)entry.Path.Length);
                hash.AppendData(size);
                hash.AppendData(entry.Path);
                BinaryPrimitives.WriteUInt64BigEndian(size, (ulong)entry.File.Size);
                hash.AppendData(size);
                hash.AppendData(Convert.FromHexString(entry.File.Hash));
            }
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }

        internal static async Task<ReviewDisplay> QuerySts2Async(ulong id, Sts2ReviewTarget target, string proxy,
            CancellationToken token, HttpMessageHandler transport = null)
        {
            if (target == null)
                return new("没有可查询的上传版本",
                    "Mega Crit 按文件版本审核。此条目没有内容上传回执，请在原上传项目中查询，或在下次上传文件后重试。");
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                using var client = new HttpClient(transport ?? new HttpClientHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false,
                    Proxy = string.IsNullOrWhiteSpace(proxy) ? null : new WebProxy(proxy)
                });
                var uri = $"{Endpoint}/v1/{id.ToString(CultureInfo.InvariantCulture)}-{target.Key}.json";
                using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                    .ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound) return Sts2Status("not_seen");
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                var body = new byte[MaxAnswerBytes + 1];
                var read = await stream.ReadAtLeastAsync(body, body.Length, throwOnEndOfStream: false, timeout.Token)
                    .ConfigureAwait(false);
                if (read > MaxAnswerBytes) return Sts2Failure("审核响应超出长度限制。", target);
                using var document = JsonDocument.Parse(body.AsMemory(0, read));
                return ParseSts2Status(id, document.RootElement);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException or
                ArgumentException or UriFormatException or IOException)
            {
                token.ThrowIfCancellationRequested();
                return Sts2Failure(e is OperationCanceledException ? "请求超时" : e.Message, target);
            }
        }

        internal static ReviewDisplay Sts2Failure(string error, Sts2ReviewTarget target)
        {
            var detail = "Mega Crit · " + error;
            if (target?.Cached != null)
                detail += "\n本地上次记录（同一上传版本）：" + target.Cached.Status + "。" + target.Cached.Detail;
            return new("审核查询失败", detail);
        }

        internal static ReviewDisplay ParseSts2Status(ulong itemId, JsonElement value)
        {
            if (value.ValueKind != JsonValueKind.Object ||
                !value.TryGetProperty("item", out var item) || item.ValueKind != JsonValueKind.String ||
                item.GetString() != itemId.ToString(CultureInfo.InvariantCulture))
                return new("审核状态未知", "Mega Crit 返回的信息无法核对到此工坊条目。");

            var status = value.TryGetProperty("state", out var state) && state.ValueKind == JsonValueKind.String
                ? state.GetString() : "";
            return Sts2Status(status is "waiting" or "approved" or "not-approved" ? status : null, Rules(value, "rules"));
        }

        internal static string Rules(JsonElement item, string name)
        {
            if (!item.TryGetProperty(name, out var rules) || rules.ValueKind != JsonValueKind.Array) return "";
            return string.Join("、", rules.EnumerateArray().Where(rule =>
                    rule.ValueKind == JsonValueKind.Number && rule.TryGetInt32(out var id) && id is > 0 and <= 99)
                .Select(rule => rule.GetInt32()).Distinct().OrderBy(id => id));
        }

        internal static ReviewDisplay Sts2Status(string state, string rules = "")
        {
            var prefix = "Mega Crit · 上次上传的文件版本。";
            return state?.ToLowerInvariant() switch
            {
                "waiting" => new("审核中", prefix),
                "approved" => new("审核通过", prefix),
                "not-approved" or "notapproved" => new("审核未通过", prefix +
                    (rules.Length == 0 ? "" : "涉及规则：" + rules + "。")),
                "notseen" or "not_seen" => new("尚未收到审核结果", prefix + "审核服务尚未识别该版本，刚上传时可稍后再查。"),
                _ => new("审核状态未知", prefix + "审核服务没有返回可识别的状态。")
            };
        }

        internal static ReviewDisplay SteamStatus(RemoteItemInfo info) => SteamStatus(info, null);

        /// <summary>
        /// Steam does not expose a moderation queue to third-party tools. What it does expose is the
        /// owner's view (Steamworks: visibility, banned, accepted) and the anonymous Web API view
        /// (whether the item is actually visible to the public). Comparing the two tells a public
        /// item that is still hidden — i.e. awaiting review — apart from one that is already live.
        /// <paramref name="publiclyVisible"/> is null when the anonymous check could not be made.
        /// </summary>
        internal static ReviewDisplay SteamStatus(RemoteItemInfo info, bool? publiclyVisible)
        {
            if (info == null)
                return new("审核状态未知", "Steam 未返回该条目的信息。");
            if (info.Banned == true)
                return new("Steam 已标记封禁", "Steam 工坊" +
                    (string.IsNullOrWhiteSpace(info.BanReason) ? " · 未提供封禁说明。" : " · " + info.BanReason));
            if (info.AcceptedForUse == true)
                return new("Steam 已标记用于游戏", "Steam 工坊 · 开发者采纳标记。");
            switch (info.Visibility)
            {
                case 2:
                    return new("未公开（私密）", "Steam 工坊 · 条目设为私密，仅自己可见；不会进入公开审核队列。");
                case 1:
                    return new("未公开（仅好友）", "Steam 工坊 · 条目仅好友可见；如需公开审核，请在工坊页改为公开。");
                case 3:
                    return new("未列出", "Steam 工坊 · 条目未公开列出，仅持有链接可访问。");
                case 0:
                    if (publiclyVisible == false)
                        return new("审核中", "Steam 工坊 · 条目已设为公开，但 Steam 尚未对外显示，可能仍在审核中。通常数小时内完成，可稍后再查。");
                    if (publiclyVisible == true)
                        return new("已公开", "Steam 工坊 · 条目已对外可见，未收到封禁标记。");
                    return new("已设为公开", "Steam 工坊 · 条目已设为公开；当前无法连接 Steam 公开接口，未能核对是否已对外显示。");
                default:
                    return new("审核状态未知", "Steam 未提供此条目的审核进度。可打开工坊页查看是否有审核提示。");
            }
        }
    }
}
