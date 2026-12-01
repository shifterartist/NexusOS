using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.FullscreenApp.Store
{
    /// <summary>
    /// Nexus OS store shows big-budget (AAA) games only. The pool comes from Steam search results (top sellers, new,
    /// coming soon, discounts); every game is then checked once against a list of major publishers/studios using its
    /// store page data. Verdicts are cached in %LOCALAPPDATA%\NexusOS\store_aaa.txt.
    /// </summary>
    public class TimeoutClient : WebClient
    {
        protected override WebRequest GetWebRequest(Uri address)
        {
            var r = base.GetWebRequest(address);
            r.Timeout = 7000;
            return r;
        }
    }

    public static class AaaCatalog
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly string CacheFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusOS", "store_aaa2.txt");
        private static readonly Dictionary<string, string[]> verdicts = LoadCache();  // id -> [aaa 1/0, header url]
        private static readonly object gate = new object();

        // major publishers / studios (lower case, substring match on publisher + developer)
        private static readonly string[] Majors =
        {
            "electronic arts", "ea sports", "ubisoft", "rockstar", "take-two", "2k", "cd projekt", "playstation", "sony interactive",
            "capcom", "bandai namco", "square enix", "bethesda", "activision", "blizzard", "xbox game studios", "microsoft",
            "warner bros", "wb games", "konami", "sega", "atlus", "fromsoftware", "from software", "remedy", "valve",
            "deep silver", "thq nordic", "io interactive", "crytek", "focus entertainment", "pearl abyss", "embark studios",
            "bungie", "larian", "kojima", "techland", "warhorse", "gearbox", "id software", "mihoyo", "hoyoverse", "netease",
            "krafton", "cloud imperium", "people can fly", "naughty dog", "insomniac", "santa monica", "bohemia interactive",
            "hello games", "mojang", "paradox interactive", "level-5", "koei tecmo", "tecmo", "platinumgames", "creative assembly",
            "avalanche studios", "supermassive", "arkane", "machinegames", "tango gameworks", "obsidian", "inxile", "playground games",
            "turn 10", "rare ltd", "mediatonic", "build a rocket boy", "s-game", "shift up", "nexon games", "neople"
        };

        private static readonly string[] Excluded = { "nexon america", "devolver", "team17", "kefir", "vrchat" };

        private static Dictionary<string, string[]> LoadCache()
        {
            var d = new Dictionary<string, string[]>();
            try
            {
                if (File.Exists(CacheFile))
                {
                    foreach (var line in File.ReadAllLines(CacheFile))
                    {
                        var p = line.Split('\t');
                        if (p.Length >= 2) d[p[0]] = new[] { p[1], p.Length > 2 ? p[2] : string.Empty, p.Length > 3 ? p[3] : string.Empty };
                    }
                }
            }
            catch
            {
            }

            return d;
        }

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CacheFile));
                lock (gate)
                {
                    File.WriteAllLines(CacheFile, verdicts.Select(k => k.Key + "\t" + k.Value[0] + "\t" + k.Value[1] + "\t" + (k.Value.Length > 2 ? k.Value[2] : string.Empty)));
                }
            }
            catch
            {
            }
        }

        private static string[] Classify(string id)
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var client = new TimeoutClient { Encoding = System.Text.Encoding.UTF8 })
                {
                    client.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0";
                    var json = client.DownloadString($"https://store.steampowered.com/api/appdetails?appids={id}&l=english&cc={SteamStore.Cc}");
                    if (json.Contains("\"success\":false")) return new[] { "0", string.Empty, string.Empty };
                    var hm = Regex.Match(json, "\"header_image\":\"(.*?)\"");
                    var header = hm.Success ? hm.Groups[1].Value.Replace("\\/", "/") : string.Empty;
                    var text = string.Join(" ", Regex.Matches(json, "\"(?:publishers|developers)\":\\[(.*?)\\]", RegexOptions.Singleline)
                        .Cast<Match>().Select(m => m.Groups[1].Value)).ToLowerInvariant();
                    var pm = Regex.Match(json, "\"publishers\":\\[\"(.*?)\"");
                    var pub = pm.Success ? Regex.Unescape(pm.Groups[1].Value) : string.Empty;
                    if (Excluded.Any(e => text.Contains(e))) return new[] { "0", header, pub };
                    return new[] { Majors.Any(m => text.Contains(m)) ? "1" : "0", header, pub };
                }
            }
            catch
            {
                return null;
            }
        }

        public static string PublisherOf(string id)
        {
            lock (gate)
            {
                return verdicts.TryGetValue(id, out var v) && v.Length > 2 ? v[2] : string.Empty;
            }
        }

        /// <summary>Looks up publishers (for the caption under a tile) of already classified games that have none yet.</summary>
        public static void EnsurePublishers(IEnumerable<string> ids, Action<string, string> found)
        {
            List<string> todo;
            lock (gate)
            {
                todo = ids.Distinct().Where(id => verdicts.TryGetValue(id, out var v) && (v.Length < 3 || string.IsNullOrEmpty(v[2]))).Take(40).ToList();
            }

            if (todo.Count == 0) return;
            Task.Run(() =>
            {
                foreach (var id in todo)
                {
                    var r = Classify(id);
                    Thread.Sleep(350);
                    if (r == null) continue;
                    lock (gate) verdicts[id] = r;
                    if (!string.IsNullOrEmpty(r[2])) found(id, r[2]);
                }

                Save();
            });
        }

        /// <summary>Keeps only AAA games from the pool (order preserved) and stops once enough were found.</summary>
        public static async Task<List<StoreItem>> FilterAsync(List<StoreItem> pool, int take, bool background = false)
        {
            if (pool == null) return new List<StoreItem>();
            // enough games already classified: answer at once, classify the rest quietly for next time
            List<StoreItem> knownAaa;
            lock (gate) knownAaa = pool.Where(it => verdicts.TryGetValue(it.Id, out var kv) && kv[0] == "1").ToList();
            var unknown = false;
            lock (gate) unknown = pool.Any(it => !verdicts.ContainsKey(it.Id));
            if (!background && (knownAaa.Count >= take || (!unknown && knownAaa.Count > 0)))
            {
                lock (gate) foreach (var it in knownAaa) { if (verdicts[it.Id].Length > 1 && !string.IsNullOrEmpty(verdicts[it.Id][1])) it.Image = verdicts[it.Id][1]; }
                if (unknown) Task.Run(() => FilterAsync(pool.Where(it => { lock (gate) return !verdicts.ContainsKey(it.Id); }).ToList(), 0, true));
                return knownAaa.Take(take).ToList();
            }

            var gate2 = new SemaphoreSlim(2);
            var tasks = pool.Select(async it =>
            {
                string[] v;
                bool known;
                lock (gate) known = verdicts.TryGetValue(it.Id, out v);
                if (!known)
                {
                    await gate2.WaitAsync();
                    try
                    {
                        v = await Task.Run(() => { var r = Classify(it.Id); Thread.Sleep(350); return r; });
                        if (v == null) return false;
                        lock (gate) verdicts[it.Id] = v;
                    }
                    finally
                    {
                        gate2.Release();
                    }
                }

                if (!string.IsNullOrEmpty(v[1])) it.Image = v[1];
                return v[0] == "1";
            }).ToList();
            // wait at most ~9 s; whatever is not checked yet keeps running and fills the cache for next time
            await Task.WhenAny(Task.WhenAll(tasks), Task.Delay(background ? 600000 : 5000));
            Task.Run(() => Save());
            return pool.Where((it, i) => tasks[i].IsCompleted && tasks[i].Result).Take(take).ToList();
        }
    }
}
