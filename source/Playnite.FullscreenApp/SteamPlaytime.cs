using Playnite.Database;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;

namespace Playnite.FullscreenApp
{
    /// <summary>
    /// Playtime and last-played date come from Steam itself (userdata\&lt;id&gt;\config\localconfig.vdf: exact minutes
    /// and a unix timestamp per app), not from Playnite's own session tracking. Synced into the library at start
    /// and whenever Steam's file changes, so lists, sorting and cards all show the Steam numbers.
    /// </summary>
    public static class SteamPlaytime
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly Guid SteamPluginId = Guid.Parse("CB91DFC9-B977-43BF-8E70-55F46E410FAB");
        private static DateTime parsedAt = DateTime.MinValue;

        private static string ConfigFile()
        {
            var id = SteamAchievements.GetSteamId();
            if (!ulong.TryParse(id, out var id64))
            {
                return null;
            }

            var steamPath = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                ?? @"C:\Program Files (x86)\Steam";
            var account = id64 - 76561197960265728UL;
            return Path.Combine(steamPath.Replace('/', '\\'), "userdata", account.ToString(), "config", "localconfig.vdf");
        }

        private static string fileText;

        private static string ReadText()
        {
            var file = ConfigFile();
            if (file == null || !File.Exists(file))
            {
                return fileText;
            }

            var written = File.GetLastWriteTimeUtc(file);
            if (written == parsedAt)
            {
                return fileText;
            }

            try
            {
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(fs))
                {
                    fileText = reader.ReadToEnd();
                }

                parsedAt = written;
            }
            catch (Exception e)
            {
                logger.Warn(e, "Failed to read Steam playtime.");
            }

            return fileText;
        }

        // minutes played and the unix time of the last launch for one app: find its block, count braces to its end
        private static bool TryGet(string appId, out Tuple<ulong, long> value)
        {
            value = null;
            var text = ReadText();
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            foreach (Match m in Regex.Matches(text, "\"" + appId + @"""\s*\{"))
            {
                int depth = 1, i = m.Index + m.Length;
                while (i < text.Length && depth > 0)
                {
                    if (text[i] == '{') depth++;
                    else if (text[i] == '}') depth--;
                    i++;
                }

                var body = text.Substring(m.Index + m.Length, Math.Max(0, i - m.Index - m.Length));
                var play = Regex.Match(body, @"""Playtime""\s*""(\d+)""");
                var last = Regex.Match(body, @"""LastPlayed""\s*""(\d+)""");
                if (play.Success || last.Success)
                {
                    value = Tuple.Create(
                        play.Success ? ulong.Parse(play.Groups[1].Value) : 0UL,
                        last.Success ? long.Parse(last.Groups[1].Value) : 0L);
                    return true;
                }
            }

            return false;
        }

        /// <summary>Copies Steam's numbers into the game. Returns true when the game was changed.</summary>
        public static bool Apply(IGameDatabaseMain database, Game game)
        {
            if (game == null || game.PluginId != SteamPluginId || string.IsNullOrEmpty(game.GameId))
            {
                return false;
            }

            if (!TryGet(game.GameId, out var steam))
            {
                return false;
            }

            var seconds = steam.Item1 * 60UL;
            logger.Info($"Steam playtime for {game.Name}: steam {seconds}s, game {game.Playtime}s");
            DateTime? last = steam.Item2 > 0 ? DateTimeOffset.FromUnixTimeSeconds(steam.Item2).LocalDateTime : (DateTime?)null;
            var changed = false;
            if (game.Playtime != seconds)
            {
                game.Playtime = seconds;
                changed = true;
            }

            if (last != null && (game.LastActivity == null || Math.Abs((game.LastActivity.Value - last.Value).TotalMinutes) > 1))
            {
                game.LastActivity = last;
                changed = true;
            }

            if (changed)
            {
                database.Games.Update(game);
            }

            return changed;
        }

        public static void SyncAll(IGameDatabaseMain database)
        {
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    foreach (var game in database.Games.Where(g => g.PluginId == SteamPluginId).ToList())
                    {
                        Apply(database, game);
                    }
                }
                catch (Exception e)
                {
                    logger.Error(e, "Steam playtime sync failed.");
                }
            }));
        }
    }
}
