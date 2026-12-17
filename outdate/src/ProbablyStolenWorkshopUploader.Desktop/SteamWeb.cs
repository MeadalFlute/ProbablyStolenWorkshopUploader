using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace ProbablyStolenWorkshopUploader.Desktop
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
        internal int Visibility;
    }

    /// <summary>
    /// Reads public Workshop item details through Valve's Web API. Private items are not visible to
    /// this endpoint; callers should treat a missing result as "cannot verify" rather than "missing".
    /// </summary>
    internal static class SteamWeb
    {
        private const string Endpoint =
            "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/";

        internal static RemoteItemInfo Fetch(ulong id, string proxy)
        {
            var info = new RemoteItemInfo { Id = id };
            try
            {
                var handler = new HttpClientHandler { UseProxy = true };
                if (!string.IsNullOrWhiteSpace(proxy))
                    handler.Proxy = new WebProxy(proxy);

                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
                client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                    "ProbablyStolenWorkshopUploader/0.1 (+https://github.com/MeadalFlute/ProbablyStolenWorkshopUploader)");

                using var content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["itemcount"] = "1",
                    ["publishedfileids[0]"] = id.ToString()
                });
                using var response = client.PostAsync(Endpoint, content).GetAwaiter().GetResult();
                if (!response.IsSuccessStatusCode)
                {
                    info.Error = "HTTP " + (int)response.StatusCode;
                    return info;
                }

                var json = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                using var document = JsonDocument.Parse(json);
                if (!document.RootElement.TryGetProperty("response", out var payload) ||
                    !payload.TryGetProperty("publishedfiledetails", out var details) ||
                    details.ValueKind != JsonValueKind.Array || details.GetArrayLength() == 0)
                {
                    info.Error = "Steam 响应中没有条目详情";
                    return info;
                }

                var item = details[0];
                var result = item.TryGetProperty("result", out var resultElement) ? resultElement.GetInt32() : 0;
                if (result != 1)
                {
                    info.Error = result == 9
                        ? "条目不存在、不可见或无权访问"
                        : "Steam 返回结果 " + result;
                    return info;
                }

                info.Title = item.TryGetProperty("title", out var title) ? title.GetString() ?? "" : "";
                info.Description = item.TryGetProperty("description", out var description)
                    ? description.GetString() ?? ""
                    : "";
                info.ConsumerAppId = item.TryGetProperty("consumer_app_id", out var app)
                    ? app.GetUInt32()
                    : 0;
                info.Creator = item.TryGetProperty("creator", out var creator) ? creator.GetUInt64() : 0;
                info.Visibility = item.TryGetProperty("visibility", out var visibility)
                    ? visibility.GetInt32()
                    : 0;
                info.Ok = true;
            }
            catch (Exception e)
            {
                info.Error = e.Message;
            }
            return info;
        }
    }
}
