using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ProbablyStolenWorkshopUploader.Studio.Services
{
    internal sealed class RemoteItemInfo
    {
        internal bool Ok;
        internal string Error = "";
        internal ulong Id;
        internal string Title = "";
        internal string Description = "";
        internal uint ConsumerAppId;
        internal ulong Creator;
        internal int Visibility = -1;
        internal string Tags = "";
        internal string PreviewUrl = "";
        internal string Source = "web";
        internal int Result;
        internal bool? Banned, AcceptedForUse;
        internal string BanReason = "";
    }

    /// <summary>Reads public Workshop item details through Valve's Web API.</summary>
    internal static class SteamWeb
    {
        private const string Endpoint =
            "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/";

        internal static async Task<RemoteItemInfo> FetchAsync(ulong id, string proxy, CancellationToken token)
        {
            var info = new RemoteItemInfo { Id = id };
            try
            {
                var handler = new HttpClientHandler { UseProxy = true };
                if (!string.IsNullOrWhiteSpace(proxy)) handler.Proxy = new WebProxy(proxy);
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
                client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                    "ProbablyStolenWorkshopUploader/1.0 (+https://github.com/MeadalFlute/ProbablyStolenWorkshopUploader)");
                using HttpContent content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["itemcount"] = "1",
                    ["publishedfileids[0]"] = id.ToString()
                });
                using var response = await client.PostAsync(Endpoint, content, token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    info.Error = "HTTP " + (int)response.StatusCode;
                    return info;
                }
                var json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                return ParseDetails(id, json);
            }
            catch (OperationCanceledException)
            {
                info.Error = "已取消";
            }
            catch (Exception e)
            {
                info.Error = e.Message;
            }
            return info;
        }

        internal static RemoteItemInfo ParseDetails(ulong id, string json)
        {
            var info = new RemoteItemInfo { Id = id };
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("response", out var payload) ||
                !payload.TryGetProperty("publishedfiledetails", out var details) ||
                details.ValueKind != JsonValueKind.Array || details.GetArrayLength() == 0)
            {
                info.Error = "Steam 响应中没有条目详情";
                return info;
            }
            var item = details[0];
            var result = Number(item, "result");
            info.Result = (int)result;
            if (result != 1)
            {
                info.Error = result == 9 ? "条目不存在、不可见或无权访问" : "Steam 返回结果 " + result;
                return info;
            }
            info.Title = item.TryGetProperty("title", out var title) ? title.GetString() ?? "" : "";
            info.Description = item.TryGetProperty("description", out var description)
                ? description.GetString() ?? "" : "";
            info.ConsumerAppId = (uint)Number(item, "consumer_app_id");
            info.Creator = Number(item, "creator");
            info.Banned = Flag(item, "banned");
            info.AcceptedForUse = Flag(item, "accepted_for_use");
            if (item.TryGetProperty("ban_reason", out var banReason) && banReason.ValueKind == JsonValueKind.String)
                info.BanReason = banReason.GetString() ?? "";
            info.Visibility = item.TryGetProperty("visibility", out _) ? (int)Number(item, "visibility") : -1;
            info.PreviewUrl = item.TryGetProperty("preview_url", out var preview) ? preview.GetString() ?? "" : "";
            if (item.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array)
            {
                var names = new List<string>();
                foreach (var tag in tags.EnumerateArray())
                {
                    if (tag.TryGetProperty("tag", out var name) && name.ValueKind == JsonValueKind.String)
                    {
                        var value = name.GetString();
                        if (!string.IsNullOrWhiteSpace(value)) names.Add(value.Trim());
                    }
                }
                info.Tags = string.Join(", ", names);
            }
            info.Ok = true;
            return info;
        }

        private static ulong Number(JsonElement item, string property)
        {
            if (!item.TryGetProperty(property, out var value)) return 0;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetUInt64(out var numeric)) return numeric;
            return value.ValueKind == JsonValueKind.String && ulong.TryParse(value.GetString(), NumberStyles.None,
                CultureInfo.InvariantCulture, out numeric) ? numeric : 0;
        }

        private static bool? Flag(JsonElement item, string property)
        {
            if (!item.TryGetProperty(property, out var value)) return null;
            return value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number when value.TryGetInt32(out var number) && number is 0 or 1 => number == 1,
                JsonValueKind.String when bool.TryParse(value.GetString(), out var flag) => flag,
                JsonValueKind.String when value.GetString() is "0" or "1" => value.GetString() == "1",
                _ => null
            };
        }
    }
}
