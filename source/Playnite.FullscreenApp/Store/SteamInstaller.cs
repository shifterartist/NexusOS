using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Playnite.FullscreenApp.Store
{
    public enum InstallKind { NotInstalled, Downloading, Installed, UpdateAvailable }

    public class InstallState
    {
        public InstallKind Kind;
        public double Progress;          // 0..1 while downloading
        public long Done, Total;
        public bool HasManifest;
    }

    /// <summary>
    /// Installs and updates Steam games without showing Steam: Steam is started in silent mode (tray only),
    /// the install is requested through steam://install, and every Steam window that appears is hidden while
    /// the request is in flight. Progress is read from the appmanifest files Steam writes.
    /// </summary>
    public static class SteamInstaller
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        private static string SteamPath()
        {
            var path = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            return (path ?? @"C:\Program Files (x86)\Steam").Replace('/', '\\');
        }

        private static IEnumerable<string> Libraries()
        {
            var steam = SteamPath();
            yield return Path.Combine(steam, "steamapps");
            var file = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(file))
            {
                foreach (Match m in Regex.Matches(File.ReadAllText(file), "\"path\"\\s*\"([^\"]+)\""))
                {
                    var lib = Path.Combine(m.Groups[1].Value.Replace("\\\\", "\\"), "steamapps");
                    if (!lib.Equals(Path.Combine(steam, "steamapps"), StringComparison.OrdinalIgnoreCase))
                    {
                        yield return lib;
                    }
                }
            }
        }

        public static InstallState GetState(string appId)
        {
            foreach (var lib in Libraries())
            {
                var file = Path.Combine(lib, $"appmanifest_{appId}.acf");
                if (!File.Exists(file))
                {
                    continue;
                }

                try
                {
                    string text;
                    using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(fs))
                    {
                        text = reader.ReadToEnd();
                    }

                    long Num(string key)
                    {
                        var m = Regex.Match(text, "\"" + key + "\"\\s*\"(\\d+)\"");
                        return m.Success ? long.Parse(m.Groups[1].Value) : 0;
                    }

                    var flags = Num("StateFlags");
                    var state = new InstallState { HasManifest = true, Done = Num("BytesDownloaded"), Total = Num("BytesToDownload") };
                    if ((flags & 4) != 0 && (flags & 2) == 0 && (flags & 256) == 0 && (flags & 1024) == 0)
                    {
                        state.Kind = InstallKind.Installed;
                    }
                    else if ((flags & 4) != 0 && (flags & 256) == 0 && (flags & 1024) == 0)
                    {
                        state.Kind = InstallKind.UpdateAvailable;
                    }
                    else
                    {
                        state.Kind = InstallKind.Downloading;
                        state.Progress = state.Total > 0 ? Math.Min(1.0, (double)state.Done / state.Total) : 0;
                    }

                    return state;
                }
                catch (Exception e)
                {
                    logger.Warn(e, "Failed to read manifest for " + appId);
                }
            }

            return new InstallState { Kind = InstallKind.NotInstalled };
        }

        public static bool IsSteamRunning() => Process.GetProcessesByName("steam").Length > 0;

        /// <summary>Starts or updates the game. Returns immediately; progress is polled with GetState.</summary>
        public static void Install(string appId)
        {
            try
            {
                if (!IsSteamRunning())
                {
                    Process.Start(new ProcessStartInfo(Path.Combine(SteamPath(), "steam.exe"), "-silent") { UseShellExecute = true });
                    Thread.Sleep(6000);
                }

                StartHider(TimeSpan.FromSeconds(90));
                Process.Start(new ProcessStartInfo("steam://install/" + appId) { UseShellExecute = true });
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to start Steam install " + appId);
            }
        }

        // ---- hide any Steam window that shows up while a request is in flight ----
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
        private delegate bool EnumWindowsProc(IntPtr h, IntPtr l);

        private static int hiderRunning;

        private static void StartHider(TimeSpan duration)
        {
            if (Interlocked.Exchange(ref hiderRunning, 1) == 1)
            {
                return;
            }

            var thread = new Thread(() =>
            {
                try
                {
                    var end = DateTime.Now + duration;
                    var self = Process.GetCurrentProcess().Id;
                    while (DateTime.Now < end)
                    {
                        var steamPids = new HashSet<int>(Process.GetProcesses()
                            .Where(p => p.ProcessName.Equals("steam", StringComparison.OrdinalIgnoreCase) ||
                                        p.ProcessName.Equals("steamwebhelper", StringComparison.OrdinalIgnoreCase))
                            .Select(p => p.Id));
                        EnumWindows((h, l) =>
                        {
                            if (IsWindowVisible(h))
                            {
                                GetWindowThreadProcessId(h, out var pid);
                                if (pid != self && steamPids.Contains(pid))
                                {
                                    var sb = new StringBuilder(256);
                                    GetWindowText(h, sb, 256);
                                    if (sb.Length > 0)
                                    {
                                        ShowWindow(h, 0);   // SW_HIDE
                                    }
                                }
                            }

                            return true;
                        }, IntPtr.Zero);
                        Thread.Sleep(250);
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref hiderRunning, 0);
                }
            })
            { IsBackground = true, Name = "NexusSteamHider" };
            thread.Start();
        }
    }
}
