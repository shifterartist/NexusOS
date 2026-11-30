using Playnite.Database;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Playnite.FullscreenApp
{
    /// <summary>
    /// Nexus OS shows games only. Steam lists tools and apps (Wallpaper Engine, Lossless Scaling, ...) as "games",
    /// so every Steam entry is classified once by its store genres and non-games are marked Hidden.
    /// The verdict is cached in %LOCALAPPDATA%\NexusOS\steam_kinds.txt and applied only once per app,
    /// so a game the user unhides by hand stays visible.
    /// </summary>
    public static class GamesOnlyFilter
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly Guid SteamPluginId = Guid.Parse("CB91DFC9-B977-43BF-8E70-55F46E410FAB");
        private static readonly string CacheFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusOS", "steam_kinds.txt");

        // Genres that mean "this is software, not a game".
        private static readonly string[] SoftwareGenres =
        {
            "Utilities", "Animation & Modeling", "Design & Illustration", "Photo Editing", "Audio Production",
            "Video Production", "Web Publishing", "Software Training", "Game Development", "Education", "Accounting"
        };

        public static void Start(GameDatabase database)
        {
            Task.Run(() =>
            {
                try
                {
                    Run(database);
                }
                catch (Exception e)
                {
                    logger.Error(e, "Games-only filter failed.");
                }
            });
        }

        private static void Run(GameDatabase database)
        {
            var known = Load();
            var pending = database.Games
                .Where(g => g.PluginId == SteamPluginId && !known.ContainsKey(g.GameId))
                .Select(g => new { g.Id, g.GameId })
                .ToList();

            foreach (var item in pending)
            {
                if (!ulong.TryParse(item.GameId, out _))
                {
                    continue;
                }

                var isGame = Classify(item.GameId);
                if (isGame == null)
                {
                    continue;    // network error: try again next start
                }

                known[item.GameId] = isGame.Value;
                Save(known);
                if (isGame.Value)
                {
                    continue;
                }

                Application.Current?.Dispatcher.Invoke(() =>
                {
                    var game = database.Games.Get(item.Id);
                    if (game != null && !game.Hidden)
                    {
                        game.Hidden = true;
                        database.Games.Update(game);
                        logger.Info($"Hidden non-game: {game.Name}");
                    }
                });
                Thread.Sleep(1200);    // be gentle with the store API
            }
        }

        // true = game, false = software, null = unknown (offline / blocked)
        private static bool? Classify(string appId)
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var client = new WebClient { Encoding = System.Text.Encoding.UTF8 })
                {
                    var json = client.DownloadString($"https://store.steampowered.com/api/appdetails?appids={appId}&l=english");
                    if (json.Contains("\"success\":false"))
                    {
                        return true;    // delisted or unknown app: keep it, do not guess
                    }

                    var genres = Regex.Match(json, "\"genres\":\\[(.*?)\\]", RegexOptions.Singleline);
                    if (!genres.Success)
                    {
                        return true;
                    }

                    var names = Regex.Matches(genres.Groups[1].Value, "\"description\":\"([^\"]+)\"")
                        .Cast<Match>().Select(m => m.Groups[1].Value).ToList();
                    return !names.Any(n => SoftwareGenres.Contains(n, StringComparer.OrdinalIgnoreCase));
                }
            }
            catch
            {
                return null;
            }
        }

        private static Dictionary<string, bool> Load()
        {
            var result = new Dictionary<string, bool>();
            try
            {
                if (File.Exists(CacheFile))
                {
                    foreach (var line in File.ReadAllLines(CacheFile))
                    {
                        var parts = line.Split('=');
                        if (parts.Length == 2)
                        {
                            result[parts[0]] = parts[1] == "1";
                        }
                    }
                }
            }
            catch
            {
            }

            return result;
        }

        private static void Save(Dictionary<string, bool> known)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CacheFile));
                File.WriteAllLines(CacheFile, known.Select(k => $"{k.Key}={(k.Value ? 1 : 0)}"));
            }
            catch
            {
            }
        }
    }
}
