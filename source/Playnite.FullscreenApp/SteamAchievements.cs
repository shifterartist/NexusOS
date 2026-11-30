using Microsoft.Win32;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Playnite.FullscreenApp
{
    /// <summary>
    /// PS5 "Trophies" card data from Steam: achievements of the signed-in Steam account for one game.
    /// Source: the public community stats page (works when the profile's game details are public; no API key).
    /// </summary>
    public static class SteamAchievements
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly Dictionary<string, Tuple<DateTime, Info>> cache = new Dictionary<string, Tuple<DateTime, Info>>();
        private static string steamId;

        public class Info
        {
            public int Total;
            public int Unlocked;
            public string LatestName;
            public string LatestDescription;
            public List<string> LatestIcons = new List<string>();
            public bool Available;
            public int Percent => Total == 0 ? 0 : (int)Math.Round(100.0 * Unlocked / Total);
        }

        public static string GetSteamId()
        {
            if (steamId != null)
            {
                return steamId;
            }

            try
            {
                var active = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", 0);
                if (active is int id && id != 0)
                {
                    steamId = (76561197960265728L + (uint)id).ToString();
                }
            }
            catch (Exception e)
            {
                logger.Warn(e, "Failed to read the active Steam user.");
            }

            return steamId ?? string.Empty;
        }

        public static Task<Info> GetAsync(string appId)
        {
            return Task.Run(() =>
            {
                var info = new Info();
                lock (cache)
                {
                    if (cache.TryGetValue(appId, out var hit) && DateTime.Now - hit.Item1 < TimeSpan.FromMinutes(10))
                    {
                        return hit.Item2;
                    }
                }

                try
                {
                    var id = GetSteamId();
                    if (id.Length == 0)
                    {
                        return info;
                    }

                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    string xml;
                    using (var client = new WebClient { Encoding = System.Text.Encoding.UTF8 })
                    {
                        client.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0";
                        xml = client.DownloadString($"https://steamcommunity.com/profiles/{id}/stats/{appId}/?xml=1");
                    }

                    var doc = XDocument.Parse(xml);
                    var items = doc.Descendants("achievement").ToList();
                    info.Total = items.Count;
                    var unlocked = items.Where(a => (string)a.Attribute("closed") == "1").ToList();
                    info.Unlocked = unlocked.Count;
                    info.Available = info.Total > 0;
                    var latest = unlocked
                        .OrderByDescending(a => long.TryParse((string)a.Element("unlockTimestamp"), out var t) ? t : 0)
                        .ToList();
                    if (latest.Count > 0)
                    {
                        info.LatestName = (string)latest[0].Element("name");
                        info.LatestDescription = (string)latest[0].Element("description");
                        info.LatestIcons = latest.Take(4).Select(a => (string)a.Element("iconClosed")).Where(u => !string.IsNullOrEmpty(u)).ToList();
                    }
                }
                catch (Exception e)
                {
                    logger.Warn(e, $"Failed to load Steam achievements for {appId}.");
                    return info;
                }

                lock (cache)
                {
                    cache[appId] = Tuple.Create(DateTime.Now, info);
                }

                return info;
            });
        }
    }
}
