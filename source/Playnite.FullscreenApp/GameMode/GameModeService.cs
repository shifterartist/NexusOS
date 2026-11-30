using Playnite.SDK;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Playnite.FullscreenApp.GameMode
{
    /// <summary>
    /// Nexus OS game mode for HP Victus/Omen laptops.
    /// - Game mode: HP BIOS "Performance" thermal mode + a dedicated max-performance power plan.
    /// - Max fan: HP BIOS max fan speed.
    /// HP BIOS calls need admin rights; they run through the scheduled tasks \NexusOS\* created by
    /// %LOCALAPPDATA%\NexusOS\gamemode\register.ps1 (no UAC prompt), or with a UAC prompt if the tasks are missing.
    /// </summary>
    public class GameModeService : INotifyPropertyChanged
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        public static GameModeService Instance { get; } = new GameModeService();

        // Fixed GUID of the Nexus OS power plan, so it is created only once.
        private const string NexusPlanGuid = "4e5f8a9b-6c1d-4e2f-9a3b-7c8d9e0f1a2b";
        private const string UltimatePlanGuid = "e9a42b02-d5df-448d-aa00-03f14749eb61";
        private const string HighPerfPlanGuid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        private const string BalancedPlanGuid = "381b4222-f694-41f0-9685-ff5bb260df2e";

        private readonly string dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusOS", "gamemode");
        private string StateFile => Path.Combine(dataDir, "state.txt");
        private string HelperScript => Path.Combine(dataDir, "hpwmi.ps1");

        public event PropertyChangedEventHandler PropertyChanged;

        private bool isGameMode;
        public bool IsGameMode { get => isGameMode; private set { isGameMode = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsAnyActive)); } }

        private bool isMaxFan;
        public bool IsMaxFan { get => isMaxFan; private set { isMaxFan = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsAnyActive)); } }

        private bool isBusy;
        public bool IsBusy { get => isBusy; private set { isBusy = value; OnPropertyChanged(); } }

        public bool IsAnyActive => IsGameMode || IsMaxFan;

        private string previousPlan;

        private GameModeService()
        {
            DeployScripts();
            LoadState();
        }

        // The helper scripts ship in <app>\GameMode and are copied to %LOCALAPPDATA%\NexusOS\gamemode,
        // which is where the scheduled tasks point to.
        private void DeployScripts()
        {
            try
            {
                var appDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "GameMode");
                if (!Directory.Exists(appDir))
                {
                    return;
                }

                Directory.CreateDirectory(dataDir);
                foreach (var file in Directory.GetFiles(appDir, "*.ps1"))
                {
                    var target = Path.Combine(dataDir, Path.GetFileName(file));
                    if (!File.Exists(target) || File.GetLastWriteTimeUtc(file) > File.GetLastWriteTimeUtc(target))
                    {
                        File.Copy(file, target, true);
                    }
                }
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to deploy game mode scripts.");
            }
        }

        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        public async Task SetGameModeAsync(bool enable)
        {
            if (IsBusy || enable == IsGameMode)
            {
                return;
            }

            IsBusy = true;
            try
            {
                await Task.Run(() =>
                {
                    if (enable)
                    {
                        var current = GetActivePlan();
                        if (current != null && !current.Equals(NexusPlanGuid, StringComparison.OrdinalIgnoreCase))
                        {
                            previousPlan = current;
                        }

                        EnsureNexusPlan();
                        RunProcess("powercfg.exe", $"/setactive {NexusPlanGuid}");
                        RunHelper("perf-on");
                    }
                    else
                    {
                        RunHelper("perf-off");
                        RunProcess("powercfg.exe", $"/setactive {previousPlan ?? BalancedPlanGuid}");
                    }
                });
                IsGameMode = enable;
                SaveState();
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to switch game mode.");
            }
            finally
            {
                IsBusy = false;
            }
        }

        public async Task SetMaxFanAsync(bool enable)
        {
            if (IsBusy || enable == IsMaxFan)
            {
                return;
            }

            IsBusy = true;
            try
            {
                await Task.Run(() => RunHelper(enable ? "maxfan-on" : "maxfan-off"));
                IsMaxFan = enable;
                SaveState();
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to switch max fan.");
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void EnsureNexusPlan()
        {
            var list = RunProcess("powercfg.exe", "/list");
            if (list.IndexOf(NexusPlanGuid, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return;
            }

            foreach (var source in new[] { UltimatePlanGuid, HighPerfPlanGuid, BalancedPlanGuid })
            {
                RunProcess("powercfg.exe", $"/duplicatescheme {source} {NexusPlanGuid}");
                if (RunProcess("powercfg.exe", "/list").IndexOf(NexusPlanGuid, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    break;
                }
            }

            RunProcess("powercfg.exe", $"/changename {NexusPlanGuid} \"Nexus OS - Игровой режим\" \"Максимальная производительность для игр\"");
            // CPU: min 100%, max 100%, aggressive boost, no core parking on AC and DC.
            foreach (var mode in new[] { "/setacvalueindex", "/setdcvalueindex" })
            {
                RunProcess("powercfg.exe", $"{mode} {NexusPlanGuid} SUB_PROCESSOR PROCTHROTTLEMIN 100");
                RunProcess("powercfg.exe", $"{mode} {NexusPlanGuid} SUB_PROCESSOR PROCTHROTTLEMAX 100");
                RunProcess("powercfg.exe", $"{mode} {NexusPlanGuid} SUB_PROCESSOR PERFBOOSTMODE 2");
                RunProcess("powercfg.exe", $"{mode} {NexusPlanGuid} SUB_PROCESSOR CPMINCORES 100");
            }
        }

        private static string GetActivePlan()
        {
            var output = RunProcess("powercfg.exe", "/getactivescheme");
            var match = Regex.Match(output, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
            return match.Success ? match.Value : null;
        }

        private void RunHelper(string action)
        {
            // Preferred: scheduled task with highest privileges (no UAC prompt).
            var query = RunProcess("schtasks.exe", $"/query /tn \"\\NexusOS\\{action}\"", out var queryCode);
            if (queryCode == 0)
            {
                RunProcess("schtasks.exe", $"/run /tn \"\\NexusOS\\{action}\"");
                return;
            }

            // Fallback: run the helper elevated, Windows shows a UAC prompt.
            if (!File.Exists(HelperScript))
            {
                logger.Warn($"Game mode helper not found: {HelperScript}");
                return;
            }

            var info = new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{HelperScript}\" -Action {action}")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            try
            {
                using (var proc = Process.Start(info))
                {
                    proc?.WaitForExit(60000);
                }
            }
            catch (Win32Exception e)
            {
                // UAC prompt was declined.
                logger.Warn(e, "Game mode helper elevation declined.");
                throw;
            }
        }

        private static string RunProcess(string file, string args)
        {
            return RunProcess(file, args, out _);
        }

        private static string RunProcess(string file, string args, out int exitCode)
        {
            var info = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using (var proc = Process.Start(info))
            {
                var output = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(30000);
                exitCode = proc.ExitCode;
                return output;
            }
        }

        private void LoadState()
        {
            try
            {
                if (!File.Exists(StateFile))
                {
                    return;
                }

                foreach (var line in File.ReadAllLines(StateFile))
                {
                    var parts = line.Split(new[] { '=' }, 2);
                    if (parts.Length != 2)
                    {
                        continue;
                    }

                    switch (parts[0])
                    {
                        case "gameMode": isGameMode = parts[1] == "1"; break;
                        case "maxFan": isMaxFan = parts[1] == "1"; break;
                        case "previousPlan": previousPlan = string.IsNullOrWhiteSpace(parts[1]) ? null : parts[1]; break;
                    }
                }
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to load game mode state.");
            }
        }

        private void SaveState()
        {
            try
            {
                Directory.CreateDirectory(dataDir);
                File.WriteAllLines(StateFile, new[]
                {
                    "gameMode=" + (IsGameMode ? "1" : "0"),
                    "maxFan=" + (IsMaxFan ? "1" : "0"),
                    "previousPlan=" + (previousPlan ?? string.Empty)
                });
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to save game mode state.");
            }
        }
    }
}
