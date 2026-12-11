using System;
using System.Windows;

namespace Playnite.FullscreenApp
{
    /// <summary>
    /// Nexus OS UI text in two languages. Russian when the app language (Settings → Language) is Russian,
    /// English for everything else. Playnite's own menus use its regular localization files.
    /// </summary>
    public static class Nx
    {
        private static bool? ru;

        public static bool Ru
        {
            get
            {
                if (ru == null)
                {
                    var lang = PlayniteApplication.Current?.AppSettings?.Language ?? string.Empty;
                    ru = lang.StartsWith("ru", StringComparison.OrdinalIgnoreCase);
                }

                return ru.Value;
            }
        }

        public static string T(string russian, string english) => Ru ? russian : english;

        /// <summary>
        /// First start on a new PC: copy the store catalog shipped in the "Seed" folder (AAA verdicts, cover URLs, shelves)
        /// into %LOCALAPPDATA%\NexusOS, so the store opens at once instead of classifying hundreds of games online.
        /// Existing files are never overwritten.
        /// </summary>
        public static void SeedStoreCache()
        {
            try
            {
                var seed = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Seed");
                if (!System.IO.Directory.Exists(seed))
                {
                    return;
                }

                var target = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusOS");
                System.IO.Directory.CreateDirectory(target);
                foreach (var file in System.IO.Directory.GetFiles(seed))
                {
                    var dest = System.IO.Path.Combine(target, System.IO.Path.GetFileName(file));
                    if (!System.IO.File.Exists(dest))
                    {
                        System.IO.File.Copy(file, dest);
                    }
                }
            }
            catch
            {
            }
        }

        /// <summary>Steam store API language for descriptions and names.</summary>
        public static string SteamLang => Ru ? "russian" : "english";

        /// <summary>Strings used from XAML as {DynamicResource Nx...}. Call once before the main view opens.</summary>
        public static void RegisterResources()
        {
            var r = Application.Current?.Resources;
            if (r == null)
            {
                return;
            }

            r["NxGames"] = T("Игры", "Games");
            r["NxStore"] = T("Магазин", "Store");
            r["NxActivity"] = T("Активность", "Activity");
            r["NxAchievements"] = T("Достижения", "Achievements");
            r["NxGameMode"] = T("Игровой режим", "Game Mode");
            r["NxGameModeHint"] = T("Режим HP «Производительность» и максимальная схема питания. Лучше на зарядке.",
                "HP Performance mode and the maximum power plan. Best when plugged in.");
            r["NxPerformance"] = T("Производительность", "Performance");
            r["NxMaxFans"] = T("Вентиляторы на максимум", "Max fan speed");
            r["NxSelectedNow"] = T("Сейчас выбрано", "Currently selected");
            r["NxHome"] = T("Главная", "Home");
            r["NxNotifications"] = T("Уведомления", "Notifications");
            r["NxFans"] = T("Вентиляторы", "Fans");
            r["NxSearch"] = T("Поиск", "Search");
            r["NxSettings"] = T("Настройки", "Settings");
            r["NxPower"] = T("Питание", "Power");
            r["NxPlayTime"] = T("Времени в игре", "Time played");
            r["NxLastPlayed"] = T("Последний запуск", "Last played");
        }
    }
}
