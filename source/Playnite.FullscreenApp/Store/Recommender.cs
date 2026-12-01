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
    /// "Recommended for you": only the best big-budget games.
    ///   score = quality (Metacritic + log of Steam reviews) + canon bonus (hand-picked legends, 3 tiers)
    ///           + taste match (genres of what the user already owns) - nothing already owned,
    ///   then diversified so one franchise does not fill the whole row.
    /// Per-game facts are fetched once from the Steam store page API and cached in %LOCALAPPDATA%\NexusOS\store_rec.txt.
    /// </summary>
    public static class Recommender
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly string CacheFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusOS", "store_rec.txt");
        private static readonly Dictionary<string, Info> infos = Load();
        private static readonly object gate = new object();

        private class Info
        {
            public string Id, Name, Header, Pub;
            public int Meta, Recs;
            public string[] Genres = new string[0];
        }

        // Hand-picked legends of the AAA world: Steam app id -> tier (1 = all-time greats, 3 = very strong).
        private static readonly Dictionary<string, int> Canon = new Dictionary<string, int>
        {
            // tier 1
            { "1174180", 1 },  // Red Dead Redemption 2
            { "1593500", 1 },  // God of War
            { "2322010", 1 },  // God of War Ragnarök
            { "1817070", 1 },  // Marvel's Spider-Man Remastered
            { "1817190", 1 },  // Marvel's Spider-Man: Miles Morales
            { "239140", 1 },   // Dying Light
            { "292030", 1 },   // The Witcher 3
            { "1245620", 1 },  // Elden Ring
            { "1086940", 1 },  // Baldur's Gate 3
            { "271590", 1 },   // Grand Theft Auto V
            { "1091500", 1 },  // Cyberpunk 2077
            { "1888930", 1 },  // The Last of Us Part I
            { "2215430", 1 },  // Ghost of Tsushima
            { "2050650", 1 },  // Resident Evil 4
            { "814380", 1 },   // Sekiro
            { "2358720", 1 },  // Black Myth: Wukong
            { "1151640", 1 },  // Horizon Zero Dawn
            // tier 2
            { "534380", 2 },   // Dying Light 2
            { "2208920", 2 },  // Assassin's Creed Valhalla
            { "812140", 2 },   // Assassin's Creed Odyssey
            { "582160", 2 },   // Assassin's Creed Origins
            { "3159330", 2 },  // Assassin's Creed Shadows
            { "2651280", 2 },  // Marvel's Spider-Man 2
            { "2420110", 2 },  // Horizon Forbidden West
            { "990080", 2 },   // Hogwarts Legacy
            { "374320", 2 },   // Dark Souls III
            { "1888160", 2 },  // Armored Core VI
            { "1627720", 2 },  // Lies of P
            { "1196590", 2 },  // Resident Evil Village
            { "883710", 2 },   // Resident Evil 2
            { "782330", 2 },   // DOOM Eternal
            { "379720", 2 },   // DOOM
            { "489830", 2 },   // Skyrim Special Edition
            { "377160", 2 },   // Fallout 4
            { "1190460", 2 },  // Death Stranding
            { "870780", 2 },   // Control
            { "1328670", 2 },  // Mass Effect Legendary Edition
            { "1693980", 2 },  // Dead Space
            { "1259420", 2 },  // Days Gone
            { "1659420", 2 },  // Uncharted: Legacy of Thieves
            { "1774580", 2 },  // Star Wars Jedi: Survivor
            // tier 3
            { "1172380", 3 },  // Star Wars Jedi: Fallen Order
            { "208650", 3 },   // Batman: Arkham Knight
            { "750920", 3 },   // Shadow of the Tomb Raider
            { "203160", 3 },   // Tomb Raider (2013)
            { "412020", 3 },   // Metro Exodus
            { "1030840", 3 },  // Mafia: Definitive Edition
            { "379430", 3 },   // Kingdom Come: Deliverance
            { "1649240", 3 },  // Returnal
            { "601150", 3 },   // Devil May Cry 5
            { "582010", 3 },   // Monster Hunter: World
            { "1659040", 3 },  // HITMAN World of Assassination
            { "552520", 3 },   // Far Cry 5
            { "524220", 3 },   // NieR:Automata
            { "1716740", 3 },  // Starfield
            { "1364780", 3 },  // Street Fighter 6
            { "1778820", 3 },  // TEKKEN 8
            { "1971870", 3 },  // Mortal Kombat 1
        };

        private class TimeoutClient : WebClient
        {
            protected override WebRequest GetWebRequest(Uri address)
            {
                var r = base.GetWebRequest(address);
                r.Timeout = 7000;
                return r;
            }
        }

        private static Dictionary<string, Info> Load()
        {
            var d = new Dictionary<string, Info>();
            try
            {
                if (File.Exists(CacheFile))
                {
                    foreach (var l in File.ReadAllLines(CacheFile))
                    {
                        var p = l.Split('\t');
                        if (p.Length >= 6)
                        {
                            d[p[0]] = new Info { Id = p[0], Name = p[1], Meta = int.TryParse(p[2], out var m) ? m : 0, Recs = int.TryParse(p[3], out var r) ? r : 0, Genres = p[4].Split(';'), Header = p[5], Pub = p.Length >= 7 && p[6] != "?" ? p[6] : null };
                        }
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
                lock (gate)
                {
                    File.WriteAllLines(CacheFile, infos.Values.Select(i => string.Join("\t", i.Id, i.Name, i.Meta, i.Recs, string.Join(";", i.Genres), i.Header, i.Pub ?? "?")));
                }
            }
            catch { }
        }

        private static Info Fetch(string id)
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var c = new TimeoutClient { Encoding = System.Text.Encoding.UTF8 })
                {
                    c.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0";
                    var root = JObject.Parse(c.DownloadString("https://store.steampowered.com/api/appdetails?appids=" + id + "&l=english&cc=" + SteamStore.Cc));
                    var data = root[id]?["data"];
                    if (data == null) return new Info { Id = id, Name = string.Empty, Pub = string.Empty };
                    return new Info
                    {
                        Id = id,
                        Name = ((string)data["name"] ?? string.Empty).Replace('\t', ' '),
                        Meta = (int?)data["metacritic"]?["score"] ?? 0,
                        Recs = (int?)data["recommendations"]?["total"] ?? 0,
                        Genres = (data["genres"] ?? new JArray()).Select(g => (string)g["description"]).Where(g => g != null).ToArray(),
                        Header = ((string)data["header_image"] ?? string.Empty).Replace('\t', ' '),
                        Pub = (((data["publishers"] as JArray)?.FirstOrDefault())?.ToString() ?? string.Empty).Replace('\t', ' ')
                    };
                }
            }
            catch
            {
                return null;
            }
        }

        private static async Task Ensure(IEnumerable<string> ids, int waitMs)
        {
            var gate2 = new SemaphoreSlim(2);
            var tasks = ids.Distinct().Where(id => { lock (gate) return !infos.TryGetValue(id, out var ex) || ex.Pub == null; }).Select(async id =>
            {
                await gate2.WaitAsync();
                try
                {
                    var info = await Task.Run(() => { var r = Fetch(id); Thread.Sleep(300); return r; });
                    if (info != null) lock (gate) infos[id] = info;
                }
                finally { gate2.Release(); }
            }).ToList();
            if (tasks.Count == 0) return;
            var all = Task.WhenAll(tasks);
            _ = all.ContinueWith(_ => Save());   // whatever is still loading after the deadline is saved when done
            await Task.WhenAny(all, Task.Delay(waitMs));
        }

        private static string Franchise(string name)
        {
            var n = name.ToLowerInvariant();
            var cut = n.IndexOfAny(new[] { ':', '-', '–', '™', '®' });
            if (cut > 3) n = n.Substring(0, cut);
            var w = n.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Join(" ", w.Take(2)).Trim();
        }

        public static string PublisherOf(string id)
        {
            lock (gate)
            {
                return infos.TryGetValue(id, out var i) ? i.Pub ?? string.Empty : string.Empty;
            }
        }

        /// <summary>Names/art for a hand-picked list of games (used by collections).</summary>
        public static async Task<List<StoreItem>> ItemsAsync(IEnumerable<string> ids)
        {
            var list = ids.ToList();
            await Ensure(list, 15000);
            lock (gate)
            {
                return list.Where(id => infos.TryGetValue(id, out var i) && !string.IsNullOrEmpty(i.Name))
                    .Select(id => new StoreItem { Id = id, Name = infos[id].Name, Image = infos[id].Header, Sub = infos[id].Pub }).ToList();
            }
        }

        /// <param name="ownedSteamIds">games the user already has (excluded, and used to learn taste)</param>
        /// <param name="extra">AAA games from the live store charts (new/top) as additional candidates</param>
        public static async Task<List<StoreItem>> RecommendAsync(IEnumerable<string> ownedSteamIds, IEnumerable<StoreItem> extra, int take)
        {
            var owned = new HashSet<string>(ownedSteamIds.Where(i => !string.IsNullOrEmpty(i)));
            var extraList = (extra ?? new List<StoreItem>()).ToList();
            var candidates = Canon.Keys.Concat(extraList.Select(e => e.Id)).Distinct().Where(id => !owned.Contains(id)).ToList();

            // facts for the candidates and for (up to 20 of) the owned games to learn taste
            await Ensure(owned.Take(20).Concat(candidates), 12000);

            // taste profile: genre -> share of owned games
            var profile = new Dictionary<string, double>();
            int counted = 0;
            lock (gate)
            {
                foreach (var id in owned.Take(20))
                {
                    if (!infos.TryGetValue(id, out var o)) continue;
                    counted++;
                    foreach (var g in o.Genres) profile[g] = profile.TryGetValue(g, out var v) ? v + 1 : 1;
                }
            }

            var scored = new List<Tuple<double, Info>>();
            lock (gate)
            {
                foreach (var id in candidates)
                {
                    if (!infos.TryGetValue(id, out var i) || string.IsNullOrEmpty(i.Name)) continue;
                    Canon.TryGetValue(id, out var tier);
                    // non-canon games must be genuinely acclaimed to qualify
                    if (tier == 0 && i.Meta < 78) continue;
                    var meta = i.Meta > 0 ? i.Meta : 80;
                    var quality = Math.Max(0, Math.Min(1, (meta - 60) / 40.0));
                    var pop = Math.Max(0, Math.Min(1, Math.Log10(i.Recs + 1) / 6.0));
                    var canon = tier == 1 ? 0.5 : tier == 2 ? 0.3 : tier == 3 ? 0.15 : 0;
                    double taste = 0;
                    if (counted > 0 && i.Genres.Length > 0)
                    {
                        taste = i.Genres.Sum(g => profile.TryGetValue(g, out var v) ? v / counted : 0) / i.Genres.Length;
                    }

                    scored.Add(Tuple.Create(0.5 * quality + 0.2 * pop + canon + 0.35 * taste, i));
                }
            }

            var result = new List<StoreItem>();
            var perFranchise = new Dictionary<string, int>();
            foreach (var s in scored.OrderByDescending(s => s.Item1))
            {
                var f = Franchise(s.Item2.Name);
                perFranchise.TryGetValue(f, out var n);
                if (n >= 2) continue;
                perFranchise[f] = n + 1;
                var fromChart = extraList.FirstOrDefault(e => e.Id == s.Item2.Id);
                result.Add(new StoreItem { Id = s.Item2.Id, Name = s.Item2.Name, Image = s.Item2.Header, Sub = s.Item2.Pub, Discount = fromChart?.Discount ?? 0 });
                if (result.Count >= take) break;
            }

            logger.Info("Recommender: " + result.Count + " picks from " + scored.Count + " scored candidates, taste from " + counted + " owned games.");
            return result;
        }
    }
}
