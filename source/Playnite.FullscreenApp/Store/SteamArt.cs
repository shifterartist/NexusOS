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

        /// <summary>URL of the vertical cover (600x900 or 2x), or null when Steam has none.</summary>
        public static async Task<string> PortraitAsync(string id)
        {
            lock (gate)
            {
                if (cache.TryGetValue(id, out var hit)) return string.IsNullOrEmpty(hit) ? null : hit;
            }

            await limiter.WaitAsync();
            try
            {
                return await Task.Run(() =>
                {
                    try
                    {
                        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                        var input = "{\"ids\":[{\"appid\":" + id + "}],\"context\":{\"language\":\"english\",\"country_code\":\"" + SteamStore.Cc.ToUpperInvariant() + "\"},\"data_request\":{\"include_assets\":true}}";
                        using (var c = new WebClient { Encoding = System.Text.Encoding.UTF8 })
                        {
                            c.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0";
                            var json = JObject.Parse(c.DownloadString("https://api.steampowered.com/IStoreBrowseService/GetItems/v1?input_json=" + Uri.EscapeDataString(input)));
                            var assets = json["response"]?["store_items"]?[0]?["assets"];
                            var fmt = (string)assets?["asset_url_format"];
                            var file = (string)assets?["library_capsule_2x"] ?? (string)assets?["library_capsule"];
                            string url = null;
                            if (!string.IsNullOrEmpty(fmt) && !string.IsNullOrEmpty(file))
                            {
                                url = "https://shared.akamai.steamstatic.com/store_item_assets/" + fmt.Replace("${FILENAME}", file);
                            }

                            lock (gate) cache[id] = url ?? string.Empty;
                            Save();
                            Thread.Sleep(250);
                            return url;
                        }
                    }
                    catch (Exception e)
                    {
                        logger.Warn(e, "Portrait lookup failed for " + id);
                        return null;
                    }
                });
            }
            finally
            {
                limiter.Release();
            }
        }
    }
}
