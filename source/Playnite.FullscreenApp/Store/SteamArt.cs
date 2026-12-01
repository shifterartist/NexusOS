using Newtonsoft.Json.Linq;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.FullscreenApp.Store
{
    /// <summary>
    /// Newer and unreleased Steam games have no plain /library_600x900.jpg: their vertical cover lives under a hashed path
    /// that only Steam's store-assets API knows. This finds it (no key needed) and remembers it on disk.
    /// </summary>
    public static class SteamArt
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly string CacheFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusOS", "store_art.txt");
        private static readonly Dictionary<string, string> cache = Load();
        private static readonly object gate = new object();
        private static readonly SemaphoreSlim limiter = new SemaphoreSlim(2);

        private static Dictionary<string, string> Load()
        {
            var d = new Dictionary<string, string>();
            try
            {
                if (File.Exists(CacheFile))
                {
                    foreach (var l in File.ReadAllLines(CacheFile))
                    {
                        var p = l.Split('\t');
                        if (p.Length >= 2) d[p[0]] = p[1];
                    }
                }
            }
            catch { }

            return d;
        }

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CacheFile));
                lock (gate) File.WriteAllLines(CacheFile, cache.Select(k => k.Key + "\t" + k.Value));
            }
            catch { }
        }

        private static readonly Dictionary<string, TaskCompletionSource<string>> pending = new Dictionary<string, TaskCompletionSource<string>>();
        private static bool flushScheduled;

        /// <summary>URL of the vertical cover (600x900), or null when Steam has none. Requests arriving together go out as one batch.</summary>
        public static Task<string> PortraitAsync(string id)
        {
            lock (gate)
            {
                if (cache.TryGetValue(id, out var hit)) return Task.FromResult(string.IsNullOrEmpty(hit) ? null : hit);
                if (pending.TryGetValue(id, out var waiting)) return waiting.Task;
                var tcs = new TaskCompletionSource<string>();
                pending[id] = tcs;
                if (!flushScheduled)
                {
                    flushScheduled = true;
                    Task.Delay(60).ContinueWith(_ => Flush());
                }

                return tcs.Task;
            }
        }

        private static async Task Flush()
        {
            List<KeyValuePair<string, TaskCompletionSource<string>>> batch;
            lock (gate)
            {
                flushScheduled = false;
                batch = pending.Take(40).ToList();
                foreach (var b in batch) pending.Remove(b.Key);
                if (pending.Count > 0)
                {
                    flushScheduled = true;
                    Task.Delay(60).ContinueWith(_ => Flush());
                }
            }

            if (batch.Count == 0) return;
            await limiter.WaitAsync();
            var found = new Dictionary<string, string>();
            try
            {
                await Task.Run(() =>
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    var ids = string.Join(",", batch.Select(b => "{\"appid\":" + b.Key + "}"));
                    var input = "{\"ids\":[" + ids + "],\"context\":{\"language\":\"english\",\"country_code\":\"" + SteamStore.Cc.ToUpperInvariant() + "\"},\"data_request\":{\"include_assets\":true}}";
                    using (var c = new WebClient { Encoding = System.Text.Encoding.UTF8 })
                    {
                        c.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0";
                        var json = JObject.Parse(c.DownloadString("https://api.steampowered.com/IStoreBrowseService/GetItems/v1?input_json=" + Uri.EscapeDataString(input)));
                        foreach (var item in (json["response"]?["store_items"] as JArray) ?? new JArray())
                        {
                            var id = (string)item["appid"] ?? (string)item["id"];
                            var assets = item["assets"];
                            var fmt = (string)assets?["asset_url_format"];
                            // the 1x capsule (600x900) is plenty for a ~200 px tile and half the download of the 2x one
                            var file = (string)assets?["library_capsule"] ?? (string)assets?["library_capsule_2x"];
                            if (id != null && !string.IsNullOrEmpty(fmt) && !string.IsNullOrEmpty(file))
                            {
                                found[id] = "https://shared.akamai.steamstatic.com/store_item_assets/" + fmt.Replace("${FILENAME}", file);
                            }
                        }
                    }
                });

                lock (gate)
                {
                    foreach (var b in batch) cache[b.Key] = found.TryGetValue(b.Key, out var u) ? u : string.Empty;
                }

                Save();
            }
            catch (Exception e)
            {
                logger.Warn(e, "Portrait batch lookup failed (" + batch.Count + " games)");
            }
            finally
            {
                limiter.Release();
            }

            foreach (var b in batch) b.Value.TrySetResult(found.TryGetValue(b.Key, out var u) ? u : null);
        }
    }
}
