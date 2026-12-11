using Newtonsoft.Json.Linq;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace Playnite.FullscreenApp.Store
{
    public class StoreItem
    {
        public string Id;
        public string Name;
        public int Price;            // minor units (kopecks), 0 = free / unknown
        public int OriginalPrice;
        public int Discount;         // percent
        public string Currency = SteamStore.DefaultCurrency;
        public string Image;         // capsule from the store API when present
        public string Sub;           // publisher / studio line under the title
        public string Header => !string.IsNullOrEmpty(Image) ? Image : $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{Id}/header.jpg";
        public string PriceText => Price <= 0 ? Nx.T("Бесплатно", "Free") : $"{Price / 100.0:N0} {SteamStore.CurrencySymbol(Currency)}";
        public string OriginalPriceText => $"{OriginalPrice / 100.0:N0} {SteamStore.CurrencySymbol(Currency)}";
    }

    public class StoreDetails
    {
        public string Description;
        public string Genres;
        public string Release;
        public string Developer;
        public bool IsFree;
        public string PriceText;
    }

    /// <summary>Steam storefront data (public web API, no login). Cached for 10 minutes.</summary>
    public static class SteamStore
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly Dictionary<string, Tuple<DateTime, object>> cache = new Dictionary<string, Tuple<DateTime, object>>();

        // Store region = the Windows "home location" (not the UI language), e.g. UA for Ukraine.
        public static readonly string Cc = DetectRegion();
        public static readonly string DefaultCurrency = CurrencyFor(Cc);

        private static string DetectRegion()
        {
            try
            {
                var geo = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\International\Geo", "Name", null) as string;
                if (!string.IsNullOrEmpty(geo) && geo.Length == 2)
                {
                    return geo.ToLowerInvariant();
                }
            }
            catch
            {
            }

            return System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName.ToLowerInvariant();
        }

        private static string CurrencyFor(string cc)
        {
            try
            {
                return new System.Globalization.RegionInfo(cc.ToUpperInvariant()).ISOCurrencySymbol;
            }
            catch
            {
                return "USD";
            }
        }

        public static string CurrencySymbol(string code)
        {
            switch (code)
            {
                case "UAH": return "₴";
                case "RUB": return "₽";
                case "USD": return "$";
                case "EUR": return "€";
                case "GBP": return "£";
                case "KZT": return "₸";
                case "PLN": return "zł";
                case "TRY": return "₺";
                default: return code;
            }
        }

        public static readonly string[] CategoryKeys = { "top_sellers", "new_releases", "specials", "coming_soon" };
        public static readonly string[] CategoryNames = { Nx.T("Хиты продаж", "Top Sellers"), Nx.T("Новинки", "New Releases"), Nx.T("Скидки", "Deals"), Nx.T("Скоро выйдут", "Coming Soon") };

        private static string Download(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var client = new WebClient { Encoding = System.Text.Encoding.UTF8 })
            {
                client.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0";
                return client.DownloadString(url);
            }
        }

        private static T Cached<T>(string key, Func<T> load) where T : class
        {
            lock (cache)
            {
                if (cache.TryGetValue(key, out var hit) && DateTime.Now - hit.Item1 < TimeSpan.FromMinutes(10))
                {
                    return (T)hit.Item2;
                }
            }

            var value = load();
            if (value != null)
            {
                lock (cache)
                {
                    cache[key] = Tuple.Create(DateTime.Now, (object)value);
                }
            }

            return value;
        }

        // Steam search results (HTML) -> items. kind: top, new, soon, deals
        // Steam search results (HTML) -> items. kind: top, new, soon, deals.
        // Cached on disk (3 h) and the last good copy is used if Steam refuses (403/429), so restarts never hammer the store.
        public static Task<List<StoreItem>> GetPoolAsync(string kind, int count = 100)
        {
            return Task.Run(() => Cached("pool_" + kind + count, () =>
            {
                var file = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusOS", "store_pool_" + kind.Replace(":", "_").Replace(";", "_").Replace("=", "") + ".tsv");
                List<StoreItem> ReadFile()
                {
                    try
                    {
                        return System.IO.File.ReadAllLines(file).Select(l => l.Split('	')).Where(p => p.Length >= 3)
                            .Select(p => new StoreItem { Id = p[0], Name = p[1], Discount = int.TryParse(p[2], out var d) ? d : 0 }).ToList();
                    }
                    catch { return null; }
                }

                List<StoreItem> Fetch()
                {
                    try
                    {
                        var filter = kind.StartsWith("f:") ? string.Concat(kind.Substring(2).Split(';').Where(x => x.Contains("=")).Select(x => { var kv = x.Split('='); return (kv[0] == "tag" ? "&tags=" : "&category3=") + kv[1]; })) + "&filter=topsellers" : kind.StartsWith("tag:") ? "&tags=" + kind.Substring(4) + "&filter=topsellers" : kind == "free" ? "&maxprice=free&filter=topsellers" : kind == "new" ? "&filter=popularnew" : kind == "soon" ? "&filter=popularcomingsoon" : kind == "deals" ? "&specials=1&filter=topsellers" : "&filter=topsellers";
                        var json = JObject.Parse(Download("https://store.steampowered.com/search/results/?query&start=0&count=" + count + "&category1=998" + filter + "&infinite=1&cc=" + Cc + "&l=" + Nx.SteamLang + ""));
                        var html = (string)json["results_html"] ?? string.Empty;
                        var list = new List<StoreItem>();
                        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html, @"data-ds-appid=""(\d+)""(.*?)<span class=""title"">(.*?)</span>(.*?)</a>", System.Text.RegularExpressions.RegexOptions.Singleline))
                        {
                            var disc = System.Text.RegularExpressions.Regex.Match(m.Groups[4].Value, @"data-discount=""(\d+)""");
                            list.Add(new StoreItem
                            {
                                Id = m.Groups[1].Value,
                                Name = System.Net.WebUtility.HtmlDecode(m.Groups[3].Value).Trim().Replace('	', ' '),
                                Discount = disc.Success ? int.Parse(disc.Groups[1].Value) : 0
                            });
                        }

                        list = list.GroupBy(i => i.Id).Select(g => g.First()).ToList();
                        try
                        {
                            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
                            System.IO.File.WriteAllLines(file, list.Select(i => i.Id + "	" + i.Name + "	" + i.Discount));
                        }
                        catch { }

                        return list;
                    }
                    catch (Exception e)
                    {
                        logger.Warn(e, "Failed to load store pool " + kind + " (using the last saved copy if any)");
                        return ReadFile();
                    }
                }

                // show the saved copy at once (any age); an old one is refreshed in the background for next time
                if (System.IO.File.Exists(file))
                {
                    var saved = ReadFile();
                    if (saved != null && saved.Count > 0)
                    {
                        if (DateTime.Now - System.IO.File.GetLastWriteTime(file) > TimeSpan.FromHours(3)) Task.Run(() => Fetch());
                        return saved;
                    }
                }

                return Fetch();
            }));
        }

        public static Task<List<StoreItem>> GetCategoryAsync(string key)
        {
            return Task.Run(() => Cached("cat_" + key, () =>
            {
                try
                {
                    var json = JObject.Parse(Download("https://store.steampowered.com/api/featuredcategories?l=" + Nx.SteamLang + "&cc=" + Cc));
                    var list = new List<StoreItem>();
                    foreach (var it in json[key]?["items"] ?? new JArray())
                    {
                        var title = (string)it["name"] ?? string.Empty;
                        if ((string)it["id"] == null || ((int?)it["type"] ?? 0) != 0 || System.Text.RegularExpressions.Regex.IsMatch(title, "^Steam (Deck|Machine|Frame|Controller|Link)"))
                        {
                            continue;    // Valve hardware, not games
                        }

                        list.Add(new StoreItem
                        {
                            Id = (string)it["id"],
                            Name = (string)it["name"],
                            Image = (string)it["large_capsule_image"],
                            Currency = (string)it["currency"] ?? DefaultCurrency,
                            Price = (int?)it["final_price"] ?? 0,
                            OriginalPrice = (int?)it["original_price"] ?? 0,
                            Discount = (int?)it["discount_percent"] ?? 0
                        });
                    }

                    return list.GroupBy(i => i.Id).Select(g => g.First()).ToList();
                }
                catch (Exception e)
                {
                    logger.Warn(e, "Failed to load store category " + key);
                    return null;
                }
            }));
        }

        public static Task<List<StoreItem>> SearchAsync(string term)
        {
            return Task.Run(() =>
            {
                try
                {
                    var json = JObject.Parse(Download("https://store.steampowered.com/api/storesearch/?term=" + Uri.EscapeDataString(term) + "&l=" + Nx.SteamLang + "&cc=" + Cc));
                    return (json["items"] ?? new JArray()).Select(it => new StoreItem
                    {
                        Id = (string)it["id"],
                        Name = (string)it["name"],
                        Price = (int?)it["price"]?["final"] ?? 0,
                        OriginalPrice = (int?)it["price"]?["initial"] ?? 0,
                        Discount = (int?)it["price"]?["discount_percent"] ?? 0
                    }).ToList();
                }
                catch (Exception e)
                {
                    logger.Warn(e, "Store search failed.");
                    return new List<StoreItem>();
                }
            });
        }

        /// <summary>Whole appdetails "data" object (Russian text, store region prices). Cached for 10 minutes.</summary>
        public static Task<Newtonsoft.Json.Linq.JToken> GetFullAsync(string id)
        {
            return Task.Run(() => Cached("full_" + id, () =>
            {
                try
                {
                    var root = JObject.Parse(Download("https://store.steampowered.com/api/appdetails?appids=" + id + "&l=" + Nx.SteamLang + "&cc=" + Cc));
                    return root[id]?["data"];
                }
                catch (Exception e)
                {
                    logger.Warn(e, "Failed to load full store details " + id);
                    return null;
                }
            }));
        }

        public static Task<StoreDetails> GetDetailsAsync(string id)
        {
            return Task.Run(() => Cached("det_" + id, () =>
            {
                try
                {
                    var root = JObject.Parse(Download("https://store.steampowered.com/api/appdetails?appids=" + id + "&l=" + Nx.SteamLang + "&cc=" + Cc));
                    var data = root[id]?["data"];
                    if (data == null)
                    {
                        return null;
                    }

                    return new StoreDetails
                    {
                        Description = System.Net.WebUtility.HtmlDecode((string)data["short_description"] ?? string.Empty),
                        Genres = string.Join(", ", (data["genres"] ?? new JArray()).Select(g => (string)g["description"])),
                        Release = (string)data["release_date"]?["date"],
                        Developer = string.Join(", ", (data["developers"] ?? new JArray()).Select(d => (string)d)),
                        IsFree = (bool?)data["is_free"] ?? false,
                        PriceText = (string)data["price_overview"]?["final_formatted"]
                    };
                }
                catch (Exception e)
                {
                    logger.Warn(e, "Failed to load store details " + id);
                    return null;
                }
            }));
        }
    }
}
