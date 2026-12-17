using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace ProbablyStolenWorkshopUploader.Studio.BbCode
{
    /// <summary>
    /// Downloads remote images referenced by [img] so the preview can show them instead of a
    /// URL chip. Results are cached in memory; failures are remembered so a broken link is only
    /// requested once per session.
    ///
    /// A URL may be requested by more than one element (the preview re-renders its whole document
    /// on every edit, and each render builds fresh elements). Every caller therefore gets its own
    /// callback: the download runs once, and when it completes it notifies all waiting elements,
    /// so no placeholder can be left stuck on "正在载入图片…".
    /// </summary>
    internal static class BbCodeImageLoader
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, BitmapSource> Cache =
            new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, List<Action<BitmapSource>>> Waiting =
            new Dictionary<string, List<Action<BitmapSource>>>(StringComparer.OrdinalIgnoreCase);
        private static readonly HttpClient Client = CreateClient();

        /// <summary>Number of URLs still downloading. Used by the screenshot harness to wait.</summary>
        internal static int Pending
        {
            get { lock (Gate) return Waiting.Count; }
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) ProbablyStolenWorkshopUploader/1.0");
            return client;
        }

        internal static bool IsRemote(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

        internal static BitmapSource Cached(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            lock (Gate) return Cache.TryGetValue(url, out var value) ? value : null;
        }

        internal static bool HasFailed(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            lock (Gate) return Failed.Contains(url);
        }

        /// <summary>
        /// Starts a load if needed and registers <paramref name="done"/> for the result. The
        /// callback runs on a worker thread and receives null when the image cannot be decoded.
        /// </summary>
        internal static void Begin(string url, Action<BitmapSource> done)
        {
            if (string.IsNullOrWhiteSpace(url)) return;

            bool start;
            lock (Gate)
            {
                if (Cache.TryGetValue(url, out var cached))
                {
                    done?.Invoke(cached);
                    return;
                }
                if (Failed.Contains(url))
                {
                    done?.Invoke(null);
                    return;
                }
                if (!Waiting.TryGetValue(url, out var callbacks))
                {
                    callbacks = new List<Action<BitmapSource>>();
                    Waiting[url] = callbacks;
                    start = true;
                }
                else
                {
                    start = false;
                }
                if (done != null) callbacks.Add(done);
            }

            if (!start) return;

            _ = Task.Run(async () =>
            {
                BitmapSource result = null;
                try
                {
                    byte[] bytes;
                    if (IsRemote(url))
                    {
                        bytes = await Client.GetByteArrayAsync(url).ConfigureAwait(false);
                    }
                    else if (File.Exists(url))
                    {
                        bytes = await File.ReadAllBytesAsync(url).ConfigureAwait(false);
                    }
                    else
                    {
                        throw new FileNotFoundException(url);
                    }
                    if (bytes.Length > 8 * 1024 * 1024) throw new InvalidOperationException("图片过大");

                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
                    bitmap.StreamSource = new MemoryStream(bytes);
                    bitmap.EndInit();
                    bitmap.Freeze();
                    result = bitmap;
                }
                catch
                {
                    result = null;
                }

                List<Action<BitmapSource>> waiters;
                lock (Gate)
                {
                    Waiting.TryGetValue(url, out waiters);
                    Waiting.Remove(url);
                    if (result != null) Cache[url] = result;
                    else Failed.Add(url);
                }

                if (waiters == null) return;
                foreach (var waiter in waiters)
                {
                    try { waiter(result); } catch { }
                }
            });
        }
    }
}
