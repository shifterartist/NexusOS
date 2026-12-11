using Playnite.Behaviors;
using Playnite.Common;
using Playnite.Controls;
using Playnite.Converters;
using Playnite.FullscreenApp.ViewModels;
using Playnite.Input;
using Playnite.SDK;
using Playnite.SDK.Events;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml.Linq;

namespace Playnite.FullscreenApp.Controls.Views
{
    [TemplatePart(Name = "PART_ViewHost", Type = typeof(FrameworkElement))]
    [TemplatePart(Name = "PART_MainHost", Type = typeof(FrameworkElement))]
    [TemplatePart(Name = "PART_ButtonMainMenu", Type = typeof(ButtonBase))]
    [TemplatePart(Name = "PART_ButtonNotifications", Type = typeof(ButtonBase))]
    [TemplatePart(Name = "PART_TextClock", Type = typeof(TextBlock))]
    [TemplatePart(Name = "PART_TextBatteryPercentage", Type = typeof(TextBlock))]
    [TemplatePart(Name = "PART_ElemBatteryStatus", Type = typeof(FrameworkElement))]
    [TemplatePart(Name = "PART_TextProgressTooltip", Type = typeof(TextBlock))]
    [TemplatePart(Name = "PART_ElemProgressIndicator", Type = typeof(FrameworkElement))]
    [TemplatePart(Name = "PART_ElemExtraFilterActive", Type = typeof(FrameworkElement))]
    [TemplatePart(Name = "PART_ElemSearchActive", Type = typeof(FrameworkElement))]
    [TemplatePart(Name = "PART_ListGameItems", Type = typeof(ListBox))]
    [TemplatePart(Name = "PART_ButtonInstall", Type = typeof(ButtonEx))]
    [TemplatePart(Name = "PART_ButtonPlay", Type = typeof(ButtonEx))]
    [TemplatePart(Name = "PART_ButtonSearch", Type = typeof(ButtonEx))]
    [TemplatePart(Name = "PART_ButtonFilter", Type = typeof(ButtonEx))]
    [TemplatePart(Name = "PART_ButtonDetails", Type = typeof(ButtonEx))]
    [TemplatePart(Name = "PART_ButtonGameOptions", Type = typeof(ButtonEx))]
    [TemplatePart(Name = "PART_ElemFilters", Type = typeof(FrameworkElement))]
    [TemplatePart(Name = "PART_ElemFiltersAdditional", Type = typeof(FrameworkElement))]
    [TemplatePart(Name = "PART_ContentFilterItems", Type = typeof(ContentControl))]
    [TemplatePart(Name = "PART_ElemGameDetails", Type = typeof(FrameworkElement))]
    [TemplatePart(Name = "PART_ImageBackground", Type = typeof(NexusBackdrop))]
    [TemplatePart(Name = "PART_FilterPresetSelector", Type = typeof(FilterPresetSelector))]
    [TemplatePart(Name = "PART_ElemGameStatus", Type = typeof(FrameworkElement))]
    [TemplatePart(Name = "PART_ButtonProgramUpdate", Type = typeof(ButtonBase))]
    public class Main : Control
    {
        private FullscreenAppViewModel mainModel;
        private FrameworkElement ViewHost;
        private FrameworkElement MainHost;
        private ButtonBase ButtonMainMenu;
        private ButtonBase ButtonNotifications;
        private ButtonBase ButtonProgramUpdate;
        private TextBlock TextClock;
        private TextBlock TextBatteryPercentage;
        private FrameworkElement ElemBatteryStatus;
        private TextBlock TextProgressTooltip;
        private FrameworkElement ElemProgressIndicator;
        private FrameworkElement ElemExtraFilterActive;
        private FrameworkElement ElemSearchActive;
        private ListBox ListGameItems;
        private ButtonEx ButtonInstall;
        private ButtonEx ButtonPlay;
        private ButtonEx ButtonSearch;
        private ButtonEx ButtonFilter;
        private ButtonEx ButtonDetails;
        private ButtonEx ButtonGameOptions;
        private FrameworkElement ElemFilters;
        private FrameworkElement ElemFiltersAdditional;
        private ContentControl ContentFilterItems;
        private FrameworkElement ElemGameDetails;
        private NexusBackdrop ImageBackground;
        private FrameworkElement ElemGameStatus;

        static Main()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(Main), new FrameworkPropertyMetadata(typeof(Main)));
        }

        public Main() : this(FullscreenApplication.Current?.MainModel)
        {
        }

        public Main(FullscreenAppViewModel mainModel) : base()
        {
            if (DesignerProperties.GetIsInDesignMode(this))
            {
                this.mainModel = DesignMainViewModel.DesignIntance;
                DataContext = this.mainModel;
            }
            else if (mainModel != null)
            {
                this.mainModel = mainModel;
            }

            this.mainModel.AppSettings.Fullscreen.PropertyChanged += Fullscreen_PropertyChanged;
            this.mainModel.PropertyChanged += MainModel_PropertyChanged;
        }

        // ===== Nexus OS game mode panel =====
        private FrameworkElement gameModePanel;
        private ButtonBase buttonGameMode;
        private ToggleButton toggleGameMode;
        private ToggleButton toggleMaxFan;
        private TextBlock textGameModeStatus;
        private FrameworkElement gameModeDot;

        private void SetupGameModePanel()
        {
            var service = GameMode.GameModeService.Instance;
            buttonGameMode = Template.FindName("PART_ButtonGameMode", this) as ButtonBase;
            gameModePanel = Template.FindName("PART_GameModePanel", this) as FrameworkElement;
            toggleGameMode = Template.FindName("PART_ToggleGameMode", this) as ToggleButton;
            toggleMaxFan = Template.FindName("PART_ToggleMaxFan", this) as ToggleButton;
            textGameModeStatus = Template.FindName("PART_TextGameModeStatus", this) as TextBlock;
            gameModeDot = Template.FindName("PART_GameModeDot", this) as FrameworkElement;
            if (buttonGameMode == null || gameModePanel == null)
            {
                return;
            }

            buttonGameMode.Click += (_, __) => OpenGameModePanel();
            if (Template.FindName("PART_GameModeShade", this) is UIElement shade)
            {
                shade.MouseLeftButtonDown += (_, __) => CloseGameModePanel();
            }

            gameModePanel.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape || e.Key == Key.Back || e.Key == Key.F1)
                {
                    CloseGameModePanel();
                    e.Handled = true;
                }
            };

            // Control Center: PS / Guide button on the gamepad or F1 on the keyboard toggles it.
            var toggleCc = new RelayCommand(() =>
            {
                if (gameModePanel.Visibility == Visibility.Visible)
                {
                    CloseGameModePanel();
                }
                else
                {
                    OpenGameModePanel();
                }
            });
            InputBindings.Add(new GameControllerInputBinding(toggleCc, ControllerInput.Guide));
            InputBindings.Add(new KeyBinding(toggleCc, Key.F1, ModifierKeys.None));

            var ccLabel = Template.FindName("NexusCcLabel", this) as TextBlock;
            void WireCcButton(string name, Action action)
            {
                if (Template.FindName(name, this) is ButtonBase button)
                {
                    button.Click += (_, __) => action();
                    button.GotKeyboardFocus += (_, __) =>
                    {
                        if (ccLabel != null)
                        {
                            ccLabel.Text = CcLabelFor(name, button.Tag as string);
                        }
                    };
                    button.LostKeyboardFocus += (_, __) =>
                    {
                        if (ccLabel != null)
                        {
                            ccLabel.Text = " ";
                        }
                    };
                }
            }

            WireCcButton("NexusCcHome", () => CloseGameModePanel());
            WireCcButton("NexusCcNotifications", () => { CloseGameModePanel(true); mainModel.OpenNotificationsMenuCommand.Execute(null); });
            WireCcButton("NexusCcGameMode", async () => { await service.SetGameModeAsync(!service.IsGameMode); RefreshGameModeUi(); RefreshCcLabel(); });
            WireCcButton("NexusCcFan", async () => { await service.SetMaxFanAsync(!service.IsMaxFan); RefreshGameModeUi(); RefreshCcLabel(); });
            WireCcButton("NexusCcSearch", () => { CloseGameModePanel(true); mainModel.OpenSearchCommand.Execute(null); });
            WireCcButton("NexusCcSettings", () => { CloseGameModePanel(true); mainModel.OpenMainMenuCommand.Execute(null); });
            WireCcButton("NexusCcPower", () => TogglePowerMenu());

            if (toggleGameMode != null)
            {
                toggleGameMode.Click += async (_, __) =>
                {
                    var target = toggleGameMode.IsChecked == true;
                    textGameModeStatus.Text = target ? Nx.T("Включаю игровой режим…", "Turning game mode on…") : Nx.T("Выключаю игровой режим…", "Turning game mode off…");
                    await service.SetGameModeAsync(target);
                    RefreshGameModeUi();
                };
            }

            if (toggleMaxFan != null)
            {
                toggleMaxFan.Click += async (_, __) =>
                {
                    var target = toggleMaxFan.IsChecked == true;
                    textGameModeStatus.Text = target ? Nx.T("Разгоняю вентиляторы…", "Spinning the fans up…") : Nx.T("Возвращаю обычные обороты…", "Returning fans to normal…");
                    await service.SetMaxFanAsync(target);
                    RefreshGameModeUi();
                };
            }

            service.PropertyChanged += (_, __) => Dispatcher.BeginInvoke(new Action(RefreshGameModeUi));
            RefreshGameModeUi();
        }

        private void RefreshGameModeUi()
        {
            var service = GameMode.GameModeService.Instance;
            if (toggleGameMode != null)
            {
                toggleGameMode.IsChecked = service.IsGameMode;
                toggleGameMode.IsEnabled = !service.IsBusy;
            }

            if (toggleMaxFan != null)
            {
                toggleMaxFan.IsChecked = service.IsMaxFan;
                toggleMaxFan.IsEnabled = !service.IsBusy;
            }

            if (gameModeDot != null)
            {
                gameModeDot.Visibility = service.IsAnyActive ? Visibility.Visible : Visibility.Collapsed;
            }

            if (textGameModeStatus != null && !service.IsBusy)
            {
                textGameModeStatus.Text = service.IsGameMode
                    ? (service.IsMaxFan ? Nx.T("Режим включён, вентиляторы на максимуме.", "Game mode on, fans at max.") : Nx.T("Режим включён.", "Game mode on."))
                    : (service.IsMaxFan ? Nx.T("Вентиляторы на максимуме.", "Fans at max.") : Nx.T("Сейчас обычный режим.", "Normal mode."));
            }
        }

        private static string CcLabelFor(string name, string baseLabel)
        {
            var service = GameMode.GameModeService.Instance;
            switch (name)
            {
                case "NexusCcGameMode": return baseLabel + (service.IsGameMode ? Nx.T(": вкл.", ": on") : Nx.T(": выкл.", ": off"));
                case "NexusCcFan": return baseLabel + (service.IsMaxFan ? Nx.T(": максимум", ": max") : Nx.T(": авто", ": auto"));
                default: return baseLabel;
            }
        }

        private void RefreshCcLabel()
        {
            if (Keyboard.FocusedElement is ButtonBase button && button.Name.StartsWith("NexusCc") &&
                Template?.FindName("NexusCcLabel", this) is TextBlock label)
            {
                label.Text = CcLabelFor(button.Name, button.Tag as string);
            }
        }

        private IInputElement focusBeforeCc;

        // Slides up from the bottom (220 ms), like the PS5 Control Center.
        private void OpenGameModePanel()
        {
            focusBeforeCc = Keyboard.FocusedElement;
            gameModePanel.Visibility = Visibility.Visible;
            RefreshGameModeUi();
            var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            gameModePanel.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
            if (Template?.FindName("NexusControlCenterContent", this) is FrameworkElement content)
            {
                var slide = new TranslateTransform(0, 40);
                content.RenderTransform = slide;
                slide.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(40, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                (Template?.FindName("NexusCcGameMode", this) as UIElement)?.Focus();
            }), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void CloseGameModePanel(bool instant = false)
        {
            if (gameModePanel.Visibility != Visibility.Visible)
            {
                return;
            }

            if (instant)
            {
                gameModePanel.BeginAnimation(OpacityProperty, null);
                gameModePanel.Visibility = Visibility.Collapsed;
                return;
            }

            var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(150));
            fade.Completed += (_, __) =>
            {
                gameModePanel.BeginAnimation(OpacityProperty, null);
                gameModePanel.Visibility = Visibility.Collapsed;
            };
            gameModePanel.BeginAnimation(OpacityProperty, fade);
            if (focusBeforeCc is UIElement previous && previous.IsVisible)
            {
                previous.Focus();
            }
            else if (ListGameItems != null && ListGameItems.SelectedIndex >= 0)
            {
                (ListGameItems.ItemContainerGenerator.ContainerFromIndex(ListGameItems.SelectedIndex) as UIElement)?.Focus();
            }
        }

        // The caption next to the big tile changes at once and fades in softly (no BeginTime: that caused a blink).
        private void PlaySelectionTransition()
        {
            if (Template?.FindName("NexusSelectedTitle", this) is UIElement title)
            {
                var fast = NexusMotion.IsFastScrolling;
                title.BeginAnimation(OpacityProperty, NexusMotion.Anim(fast ? 0.5 : 0.0, 1.0, fast ? 90 : 160));
                NexusMotion.EnsureTranslate(title)
                    .BeginAnimation(TranslateTransform.XProperty, NexusMotion.Anim(8, 0, 220, NexusMotion.Glide));
            }
        }

        private readonly System.Windows.Threading.DispatcherTimer heroSettle =
            new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
            { Interval = TimeSpan.FromMilliseconds(300) };

        // Activity cards come back with a small stagger once the selection has settled.
        private void PlayHeroEnter()
        {
            if (Template?.FindName("NexusActivity", this) is UIElement act)
            {
                act.BeginAnimation(OpacityProperty, NexusMotion.Anim(1, 120));
            }

            if (Template?.FindName("NexusActivityCards", this) is Panel cards)
            {
                for (int i = 0; i < cards.Children.Count; i++)
                {
                    NexusMotion.Enter(cards.Children[i], i * 40, 280, 14);
                }
            }
        }

        /// <summary>
        /// Launcher account sign-in inside Nexus OS. If the plugin's view can't be hosted here,
        /// falls back to Playnite desktop mode (which opens the same sign-in and comes back by itself).
        /// </summary>
        private async System.Threading.Tasks.Task ConnectLauncherAsync(Playnite.SDK.Plugins.LibraryPlugin plugin)
        {
            bool? result;
            try
            {
                result = Store.NexusConnect.Open(Window.GetWindow(this), plugin);
            }
            catch (Exception e)
            {
                LogManager.GetLogger().Error(e, "Nexus OS: in-app sign-in failed for " + plugin.Name + ".");
                var ask = FullscreenApplication.Current.Dialogs.ShowMessage(
                    Nx.T(
                        "Не удалось открыть вход в " + plugin.Name + " внутри Nexus OS.\nОткрыть его в расширенном режиме? Nexus OS вернётся сам после входа.",
                        "Couldn't open the " + plugin.Name + " sign-in inside Nexus OS.\nOpen it in advanced mode? Nexus OS comes back by itself after sign-in."),
                    plugin.Name,
                    MessageBoxButton.YesNo);
                if (ask == MessageBoxResult.Yes)
                {
                    mainModel.SwitchToDesktopMode(plugin.Id);
                }

                return;
            }

            if (result == false)
            {
                return;
            }

            try
            {
                await mainModel.UpdateLibrary(plugin);
            }
            catch (Exception e)
            {
                LogManager.GetLogger().Warn(e, "Launcher refresh failed: " + plugin.Name);
            }
        }

        // ===== PS5-like power menu (opened from the Control Center power icon) =====
        private Border powerMenu;

        private void TogglePowerMenu()
        {
            if (powerMenu != null && powerMenu.Visibility == Visibility.Visible)
            {
                powerMenu.Visibility = Visibility.Collapsed;
                (Template.FindName("NexusCcPower", this) as UIElement)?.Focus();
                return;
            }

            if (powerMenu == null)
            {
                var host = gameModePanel as Grid;
                if (host == null)
                {
                    return;
                }

                var list = new StackPanel();
                var items = new[]
                {
                    Tuple.Create("\uE7E8", Nx.T("Закрыть Nexus OS", "Close Nexus OS"), (Action)(() => mainModel.App.Quit())),
                    Tuple.Create("\uE708", Nx.T("Спящий режим", "Sleep"), (Action)(() => PowerAction(Nx.T("Перейти в спящий режим?", "Put the PC to sleep?"), () => Computer.Sleep()))),
                    Tuple.Create("\uE7E8", Nx.T("Завершение работы", "Shut Down"), (Action)(() => PowerAction(Nx.T("Выключить компьютер?", "Shut down the PC?"), () => mainModel.App.QuitAndExecute(Computer.Shutdown)))),
                    Tuple.Create("\uE777", Nx.T("Перезагрузка", "Restart"), (Action)(() => PowerAction(Nx.T("Перезагрузить компьютер?", "Restart the PC?"), () => mainModel.App.QuitAndExecute(Computer.Restart))))
                };
                foreach (var it in items)
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal };
                    row.Children.Add(new TextBlock { Text = it.Item1, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 26, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) });
                    row.Children.Add(new TextBlock { Text = it.Item2, FontSize = 24, Foreground = Brushes.White, FontFamily = (FontFamily)Application.Current.TryFindResource("FontNoto"), VerticalAlignment = VerticalAlignment.Center });
                    var button = new ButtonEx { Content = row, Margin = new Thickness(0, 2, 0, 2), HorizontalContentAlignment = HorizontalAlignment.Left, MinHeight = 66, Padding = new Thickness(20, 0, 28, 0) };
                    var action = it.Item3;
                    button.Click += (_, __) => { powerMenu.Visibility = Visibility.Collapsed; action(); };
                    list.Children.Add(button);
                }

                powerMenu = new Border
                {
                    Child = list,
                    Width = 410,
                    Padding = new Thickness(10),
                    CornerRadius = new CornerRadius(14),
                    Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x1B, 0x1F, 0x27)),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(1140, 0, 0, 190),
                    Visibility = Visibility.Collapsed,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 0, Opacity = 0.6, Color = Colors.Black }
                };
                powerMenu.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key == Key.Escape || e.Key == Key.Back)
                    {
                        TogglePowerMenu();
                        e.Handled = true;
                    }
                };
                host.Children.Add(powerMenu);
            }

            powerMenu.Visibility = Visibility.Visible;
            Dispatcher.BeginInvoke(new Action(() => (((StackPanel)powerMenu.Child).Children[0] as UIElement)?.Focus()), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void PowerAction(string question, Action act)
        {
            CloseGameModePanel(true);
            if (mainModel.Dialogs.ShowMessage(question, "Nexus OS", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            try
            {
                act();
            }
            catch (Exception e)
            {
                LogManager.GetLogger().Warn(e, "Power action failed.");
            }
        }

        // ===== Nexus OS store and library =====
        private Store.NexusStore nexusStore;

        private void SetupStore()
        {
            var host = Template.FindName("PART_ViewHost", this) as Grid;
            if (host == null)
            {
                return;
            }

            nexusStore = new Store.NexusStore { Visibility = Visibility.Collapsed };
            var steam = Guid.Parse("CB91DFC9-B977-43BF-8E70-55F46E410FAB");

            // First start: welcome on the Launchers page, so the user connects every store before anything else.
            var welcomeMarker = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "nexus_welcome.done");
            if (!System.IO.File.Exists(welcomeMarker) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NEXUS_AUTOMATION")))
            {
                var welcomeTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                welcomeTimer.Tick += (_, __) =>
                {
                    welcomeTimer.Stop();
                    try { System.IO.File.WriteAllText(welcomeMarker, DateTime.Now.ToString("o")); } catch { }
                    OpenStore(true);
                    nexusStore.OpenWelcome();
                };
                welcomeTimer.Start();
            }

            // every game of every connected launcher (installed or just owned)
            nexusStore.LibraryProvider = () => Dispatcher.Invoke(() =>
            {
                var plugins = mainModel.App.Extensions.LibraryPlugins.ToDictionary(p => p.Id, p => p.Name);
                return mainModel.Database.Games.Where(g => !g.Hidden).Select(g =>
                {
                    string cover = null;
                    try { cover = string.IsNullOrEmpty(g.CoverImage) ? null : mainModel.Database.GetFullFilePath(g.CoverImage); } catch { }
                    return new Store.LibraryEntry
                    {
                        Key = g.Id.ToString(),
                        Name = g.Name,
                        Source = plugins.TryGetValue(g.PluginId, out var n) ? n : (g.Source?.Name ?? "Nexus OS"),
                        SteamId = g.PluginId == steam ? g.GameId : null,
                        CoverPath = cover,
                        Installed = g.IsInstalled,
                        Installing = g.IsInstalling
                    };
                }).ToList();
            });

            // "connected accounts" like GeForce NOW: one card per launcher with game counts
            nexusStore.LaunchersProvider = () => Dispatcher.Invoke(() =>
            {
                var games = mainModel.Database.Games.Where(g => !g.Hidden).ToList();
                return mainModel.App.Extensions.LibraryPlugins.Select(pl => new Store.LauncherInfo
                {
                    Name = pl.Name,
                    Games = games.Count(g => g.PluginId == pl.Id),
                    Installed = games.Count(g => g.PluginId == pl.Id && g.IsInstalled),
                    Connect = pl.Properties?.HasSettings == true
                        ? (Func<System.Threading.Tasks.Task>)(() => ConnectLauncherAsync(pl))
                        : null,
                    Refresh = () => Dispatcher.BeginInvoke(new Action(async () =>
                    {
                        try { await mainModel.UpdateLibrary(pl); }
                        catch (Exception e) { LogManager.GetLogger().Warn(e, "Launcher refresh failed: " + pl.Name); }
                    }))
                }).OrderByDescending(l => l.Games).ThenBy(l => l.Name).ToList();
            });

            nexusStore.CloseRequested = CloseStore;
            Action<Func<GamesCollectionViewEntry, bool>> activate = match => Dispatcher.Invoke(() =>
            {
                var entry = ListGameItems?.Items.Cast<object>().OfType<GamesCollectionViewEntry>().FirstOrDefault(match);
                CloseStore();
                if (entry != null)
                {
                    ListGameItems.SelectedItem = entry;
                    mainModel.ActivateSelectedCommand.Execute(null);
                }
            });
            nexusStore.PlayRequested = id => activate(g => g.GameId == id);
            nexusStore.PlayLibraryRequested = key => activate(g => g.Id.ToString() == key);
            nexusStore.InstallLibraryRequested = key => activate(g => g.Id.ToString() == key);
            nexusStore.LibraryRefreshRequested = () => Dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    await mainModel.UpdateLibrary(false, true, false);
                }
                catch (Exception e)
                {
                    LogManager.GetLogger().Warn(e, "Library refresh after install failed.");
                }
            }));
            host.Children.Add(nexusStore);

            if (Template.FindName("NexusTabStore", this) is UIElement tab)
            {
                tab.MouseLeftButtonUp += (_, __) => OpenStore(false);
            }

            if (Template.FindName("NexusCcStore", this) is ButtonBase ccStore)
            {
                ccStore.Click += (_, __) => { CloseGameModePanel(true); OpenStore(false); };
                ccStore.GotKeyboardFocus += (_, __) =>
                {
                    if (Template.FindName("NexusCcLabel", this) is TextBlock l) l.Text = Nx.T("Магазин", "Store");
                };
                ccStore.LostKeyboardFocus += (_, __) =>
                {
                    if (Template.FindName("NexusCcLabel", this) is TextBlock l) l.Text = " ";
                };
            }

            if (Template.FindName("NexusTabGames", this) is UIElement tabGames)
            {
                tabGames.MouseLeftButtonUp += (_, __) => { if (nexusStore.IsVisible) CloseStore(); };
            }

            // L2 / R2 switch the top-bar tabs: left = Games, right = Store
            InputBindings.Add(new GameControllerInputBinding(new RelayCommand(() => { if (nexusStore.IsVisible) CloseStore(); }), ControllerInput.TriggerLeft));
            InputBindings.Add(new GameControllerInputBinding(new RelayCommand(() => { if (!nexusStore.IsVisible) OpenStore(false); }), ControllerInput.TriggerRight));
            InputBindings.Add(new KeyBinding(new RelayCommand(() => OpenStore(false)), Key.F4, ModifierKeys.None));
            InputBindings.Add(new KeyBinding(new RelayCommand(() => OpenStore(true)), Key.F5, ModifierKeys.None));
        }

        // The store is just another tab of the same top bar: the bar stays, only the content below it is swapped.
        private void SetHeaderTabs(bool storeActive)
        {
            var games = Template.FindName("NexusTabGames", this) as TextBlock;
            var store = Template.FindName("NexusTabStore", this) as TextBlock;
            if (games == null || store == null) return;
            var white = Brushes.White;
            var dim = (Brush)FindResource("PsSecondaryText");
            games.Foreground = storeActive ? dim : white;
            games.FontFamily = (FontFamily)FindResource(storeActive ? "FontNotoLight" : "FontNotoSemiBold");
            store.Foreground = storeActive ? white : dim;
            store.FontFamily = (FontFamily)FindResource(storeActive ? "FontNotoSemiBold" : "FontNotoLight");
        }

        private void OpenStore(bool library)
        {
            if (nexusStore == null) return;
            if (Template.FindName("NexusHeader", this) is UIElement hdr) Panel.SetZIndex(hdr, 5);
            SetHeaderTabs(true);
            nexusStore.Open(library);
        }

        private void CloseStore()
        {
            if (nexusStore == null) return;
            SetHeaderTabs(false);
            nexusStore.Close(() =>
            {
                if (Template.FindName("NexusHeader", this) is UIElement hdr) Panel.SetZIndex(hdr, 0);
                if (ListGameItems != null && ListGameItems.SelectedIndex >= 0)
                {
                    (ListGameItems.ItemContainerGenerator.ContainerFromIndex(ListGameItems.SelectedIndex) as UIElement)?.Focus();
                }
            });
        }

        // PS5 "trophies" card from Steam achievements of the signed-in account.
        private string achGame;

        private async void UpdateAchievements()
        {
            // Playtime and last launch come from Steam, not from Playnite's own tracking.
            SteamPlaytime.Apply(mainModel.Database, mainModel.SelectedGame?.Game);
            var title = Template?.FindName("NexusAchTitle", this) as TextBlock;
            var count = Template?.FindName("NexusAchCount", this) as TextBlock;
            var percent = Template?.FindName("NexusAchPercent", this) as TextBlock;
            var bar = Template?.FindName("NexusAchBar", this) as FrameworkElement;
            var icons = Template?.FindName("NexusAchIcons", this) as Panel;
            if (count == null || bar == null)
            {
                return;
            }

            var game = mainModel.SelectedGame;
            var key = game?.Id.ToString();
            achGame = key;
            icons?.Children.Clear();
            percent.Text = string.Empty;
            bar.Width = 0;
            if (game == null || game.PluginId != Guid.Parse("CB91DFC9-B977-43BF-8E70-55F46E410FAB") || string.IsNullOrEmpty(game.GameId))
            {
                title.Text = Nx.T("Достижения", "Achievements");
                count.Text = Nx.T("нет данных", "no data");
                return;
            }

            title.Text = Nx.T("Достижения", "Achievements");
            count.Text = "…";
            var info = await SteamAchievements.GetAsync(game.GameId);
            if (achGame != key)
            {
                return;
            }

            if (!info.Available)
            {
                count.Text = Nx.T("нет достижений", "no achievements");
                return;
            }

            count.Text = info.Unlocked + Nx.T(" из ", " of ") + info.Total;
            percent.Text = info.Percent + "%";
            bar.Width = 332.0 * info.Unlocked / info.Total;
            foreach (var url in info.LatestIcons)
            {
                var img = new Image { Width = 34, Height = 34, Margin = new Thickness(0, 0, 8, 0), Clip = new RectangleGeometry(new Rect(0, 0, 34, 34), 7, 7) };
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(url);
                bmp.DecodePixelWidth = 68;
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.EndInit();
                img.Source = bmp;
                icons?.Children.Add(img);
            }
        }

        private void EnsureGameSelected()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ListGameItems == null || ListGameItems.Items.Count == 0 || ListGameItems.SelectedIndex >= 0)
                {
                    return;
                }

                ListGameItems.SelectedIndex = 0;
                FocusSelectedTile();
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        // Arrow keys only move through the row when the selected tile itself has keyboard focus.
        private void FocusSelectedTile()
        {
            if (ListGameItems == null || ListGameItems.SelectedIndex < 0)
            {
                return;
            }

            var focused = Keyboard.FocusedElement as DependencyObject;
            var focusIsElsewhere = focused != null && focused != ListGameItems &&
                ItemsControl.ContainerFromElement(ListGameItems, focused) == null &&
                !(focused is Window);
            if (focusIsElsewhere)
            {
                return;
            }

            ListGameItems.UpdateLayout();
            (ListGameItems.ItemContainerGenerator.ContainerFromIndex(ListGameItems.SelectedIndex) as UIElement)?.Focus();
        }

        private void MainModel_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(FullscreenAppViewModel.GameDetailsVisible))
            {
                SetDetailsElemBindings();
            }

            if (e.PropertyName == nameof(FullscreenAppViewModel.ActiveFilterPreset))
            {
                var panel = ElementTreeHelper.FindVisualChildren<FullscreenTilePanel>(ListGameItems).FirstOrDefault();
                if (panel == null)
                {
                    return;
                }

                if (panel.UseHorizontalLayout)
                {
                    panel.SetHorizontalOffset(0);
                }
                else
                {
                    panel.SetVerticalOffset(0);
                }
            }
        }

        private void Fullscreen_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(FullscreenSettings.EnableMainBackgroundImage))
            {
                SetBackgroundBinding();
            }
            else if (e.PropertyName == nameof(FullscreenSettings.MainBackgroundImageBlurAmount) ||
                     e.PropertyName == nameof(FullscreenSettings.MainBackgroundImageDarkAmount))
            {
                SetBackgroundEffect();
            }
            else if (e.PropertyName == nameof(FullscreenSettings.SwapStartDetailsAction) ||
                     e.PropertyName == nameof(FullscreenSettings.SwapConfirmCancelButtons))
            {
                SetListCommandBindings();
            }
        }

        private void SetListCommandBindings()
        {
            if (ListGameItems == null)
            {
                return;
            }

            var swapStartInput = mainModel.AppSettings.Fullscreen.SwapStartDetailsAction;
            // was hardcoded to A, which ignored the confirm/cancel swap setting
            var confirmInput = GameControllerGesture.ConfirmationBinding;
            var confirmHint = confirmInput == ControllerInput.B ? "ButtonPromptB" : "ButtonPromptA";
            ListGameItems.InputBindings.Clear();
            ListGameItems.InputBindings.Add(new KeyBinding() { Command = mainModel.OpenGameMenuCommand, Key = swapStartInput ? Key.A : Key.X });
            ListGameItems.InputBindings.Add(new KeyBinding() { Command = mainModel.ToggleGameDetailsCommand, Key = swapStartInput ? Key.X : Key.A });
            ListGameItems.InputBindings.Add(new KeyBinding() { Command = mainModel.ActivateSelectedCommand, Key = Key.Enter });
            ListGameItems.InputBindings.Add(new GameControllerInputBinding(mainModel.OpenGameMenuCommand, ControllerInput.Start));
            ListGameItems.InputBindings.Add(new GameControllerInputBinding(mainModel.ToggleGameDetailsCommand, swapStartInput ? ControllerInput.X : confirmInput));
            ListGameItems.InputBindings.Add(new GameControllerInputBinding(mainModel.ActivateSelectedCommand, swapStartInput ? confirmInput : ControllerInput.X));

            ButtonPlay?.SetResourceReference(ButtonEx.InputHintProperty, swapStartInput ? confirmHint : "ButtonPromptX");
            ButtonInstall?.SetResourceReference(ButtonEx.InputHintProperty, swapStartInput ? confirmHint : "ButtonPromptX");
            ButtonDetails?.SetResourceReference(ButtonEx.InputHintProperty, swapStartInput ? "ButtonPromptX" : confirmHint);
        }

        private void SetBackgroundBinding()
        {
            if (ImageBackground == null)
            {
                return;
            }

            if (mainModel.AppSettings.Fullscreen.EnableMainBackgroundImage)
            {
                ImageBackground.SourceUpdateDelay = 180;
                BindingTools.SetBinding(ImageBackground,
                    NexusBackdrop.SourceProperty,
                    mainModel,
                    $"{nameof(mainModel.SelectedGame)}.{nameof(GamesCollectionViewEntry.DisplayBackgroundImageObject)}");
            }
            else
            {
                ImageBackground.Source = null;
            }
        }

        private void SetBackgroundEffect()
        {
            if (ImageBackground == null)
            {
                return;
            }

            if (mainModel.AppSettings.Fullscreen.MainBackgroundImageDarkAmount > 0)
            {
                ImageBackground.ImageDarkeningBrush = null;
                ImageBackground.ImageDarkeningBrush = new SolidColorBrush(new Color()
                {
                    ScA = mainModel.AppSettings.Fullscreen.MainBackgroundImageDarkAmount / 100,
                    ScR = 0,
                    ScG = 0,
                    ScB = 0
                });
            }
            else
            {
                ImageBackground.ImageDarkeningBrush = null;
            }

            if (mainModel.AppSettings.Fullscreen.MainBackgroundImageBlurAmount > 0)
            {
                ImageBackground.IsBlurEnabled = true;
                ImageBackground.HighQualityBlur = true;
                ImageBackground.BlurAmount = mainModel.AppSettings.Fullscreen.MainBackgroundImageBlurAmount;
            }
            else
            {
                ImageBackground.IsBlurEnabled = false;
            }
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            if (Template != null)
            {
                ViewHost = Template.FindName("PART_ViewHost", this) as FrameworkElement;
                if (ViewHost != null)
                {
                    ViewHost.InputBindings.Add(new KeyBinding() { Command = mainModel.SelectRandomGameCommand, Key = Key.F6 });
                    ViewHost.InputBindings.Add(new KeyBinding() { Command = mainModel.PrevFilterViewCommand, Key = Key.F2 });
                    ViewHost.InputBindings.Add(new KeyBinding() { Command = mainModel.NextFilterViewCommand, Key = Key.F3 });
                    ViewHost.InputBindings.Add(new KeyBinding() { Command = mainModel.OpenSearchCommand, Key = Key.Y });
                    ViewHost.InputBindings.Add(new KeyBinding() { Command = mainModel.ToggleFiltersCommand, Key = Key.F });
                    ViewHost.InputBindings.Add(new KeyBinding() { Command = mainModel.SwitchToDesktopCommand, Key = Key.F11 });
                    ViewHost.InputBindings.Add(new KeyBinding() { Command = mainModel.SelectFilterPresetCommand, Key = Key.R });
                    ViewHost.InputBindings.Add(new KeyBinding() { Command = mainModel.StartInteractivePowerShellCommand, Key = Key.P, Modifiers = ModifierKeys.Control | ModifierKeys.Shift });

                    ViewHost.InputBindings.Add(new GameControllerInputBinding(mainModel.PrevFilterViewCommand, ControllerInput.LeftShoulder));
                    ViewHost.InputBindings.Add(new GameControllerInputBinding(mainModel.NextFilterViewCommand, ControllerInput.RightShoulder));
                    ViewHost.InputBindings.Add(new GameControllerInputBinding(mainModel.OpenSearchCommand, ControllerInput.Y));
                    ViewHost.InputBindings.Add(new GameControllerInputBinding(mainModel.ToggleFiltersCommand, ControllerInput.RightStick));
                    ViewHost.InputBindings.Add(new GameControllerInputBinding(mainModel.OpenMainMenuCommand, ControllerInput.Back));
                    ViewHost.InputBindings.Add(new GameControllerInputBinding(mainModel.SelectFilterPresetCommand, ControllerInput.LeftStick));
                }

                MainHost = Template.FindName("PART_MainHost", this) as FrameworkElement;
                if (MainHost != null)
                {
                    BindingTools.SetBinding(MainHost, FrameworkElement.WidthProperty, mainModel, nameof(FullscreenAppViewModel.ViewportWidth));
                    BindingTools.SetBinding(MainHost, FrameworkElement.HeightProperty, mainModel, nameof(FullscreenAppViewModel.ViewportHeight));
                }

                AssignButtonWithCommand(ref ButtonProgramUpdate, "PART_ButtonProgramUpdate", mainModel.OpenUpdatesCommand);
                AssignButtonWithCommand(ref ButtonMainMenu, "PART_ButtonMainMenu", mainModel.OpenMainMenuCommand);
                AssignButtonWithCommand(ref ButtonNotifications, "PART_ButtonNotifications", mainModel.OpenNotificationsMenuCommand);
                if (ButtonProgramUpdate != null) AutomationProperties.SetName(ButtonProgramUpdate, LOC.UpdateIsAvailableNotificationBody.GetLocalized());
                if (ButtonMainMenu != null) AutomationProperties.SetName(ButtonMainMenu, LOC.ApplicationMenu.GetLocalized());
                if (ButtonNotifications != null) AutomationProperties.SetName(ButtonNotifications, LOC.Notifications.GetLocalized());

                if (ButtonProgramUpdate != null)
                {
                    BindingTools.SetBinding(ButtonProgramUpdate,
                         Button.VisibilityProperty,
                         mainModel,
                         nameof(mainModel.UpdatesAvailable),
                         converter: new Converters.BooleanToVisibilityConverter());
                }

                ImageBackground = Template.FindName("PART_ImageBackground", this) as NexusBackdrop;
                if (ImageBackground != null)
                {
                    ImageBackground.SourceUpdateDelay = 220;
                    SetBackgroundBinding();
                    SetBackgroundEffect();
                }

                TextClock = Template.FindName("PART_TextClock", this) as TextBlock;
                if (TextClock != null)
                {
                    BindingTools.SetBinding(TextClock, TextBlock.TextProperty, mainModel.CurrentTime, nameof(ObservableTime.Time));
                    BindingTools.SetBinding(
                        TextClock,
                        TextBlock.VisibilityProperty,
                        mainModel.AppSettings.Fullscreen,
                        nameof(FullscreenSettings.ShowClock),
                        converter: new Converters.BooleanToVisibilityConverter());
                }

                TextBatteryPercentage = Template.FindName("PART_TextBatteryPercentage", this) as TextBlock;
                if (TextBatteryPercentage != null)
                {
                    BindingTools.SetBinding(TextBatteryPercentage,
                        TextBlock.TextProperty,
                        mainModel.PowerStatus,
                        nameof(ObservablePowerStatus.PercentCharge),
                        stringFormat: "{0}%");
                    BindingTools.SetBinding(TextBatteryPercentage,
                        TextBlock.VisibilityProperty,
                        mainModel.AppSettings.Fullscreen,
                        nameof(FullscreenSettings.ShowBatteryPercentage),
                        converter: new Converters.BooleanToVisibilityConverter());
                }

                ElemBatteryStatus = Template.FindName("PART_ElemBatteryStatus", this) as FrameworkElement;
                if (ElemBatteryStatus != null)
                {
                    BindingTools.SetBinding(
                        ElemBatteryStatus,
                        TextBlock.VisibilityProperty,
                        mainModel.AppSettings.Fullscreen,
                        nameof(FullscreenSettings.ShowBattery),
                        converter: new Converters.BooleanToVisibilityConverter());
                }

                TextProgressTooltip = Template.FindName("PART_TextProgressTooltip", this) as TextBlock;
                if (TextProgressTooltip != null)
                {
                    BindingTools.SetBinding(TextProgressTooltip, TextBlock.TextProperty, mainModel, nameof(FullscreenAppViewModel.ProgressStatus));
                    BindingTools.SetBinding(TextProgressTooltip,
                        TextBlock.VisibilityProperty,
                        mainModel,
                        nameof(FullscreenAppViewModel.ProgressActive),
                        converter: new Converters.BooleanToVisibilityConverter());
                }

                ElemProgressIndicator = Template.FindName("PART_ElemProgressIndicator", this) as FrameworkElement;
                if (ElemProgressIndicator != null)
                {
                    BindingTools.SetBinding(ElemProgressIndicator,
                        ToggleButton.VisibilityProperty,
                        mainModel,
                        nameof(FullscreenAppViewModel.ProgressActive),
                        converter: new Converters.BooleanToVisibilityConverter());
                }

                ElemExtraFilterActive = Template.FindName("PART_ElemExtraFilterActive", this) as FrameworkElement;
                if (ElemExtraFilterActive != null)
                {
                    BindingTools.SetBinding(ElemExtraFilterActive,
                        FrameworkElement.VisibilityProperty,
                        mainModel,
                        nameof(FullscreenAppViewModel.IsExtraFilterActive),
                        converter: new Converters.BooleanToVisibilityConverter());
                }

                ElemSearchActive = Template.FindName("PART_ElemSearchActive", this) as FrameworkElement;
                if (ElemSearchActive != null)
                {
                    BindingTools.SetBinding(ElemSearchActive,
                        FrameworkElement.VisibilityProperty,
                        mainModel,
                        nameof(FullscreenAppViewModel.IsSearchActive),
                        converter: new Converters.BooleanToVisibilityConverter());
                }

                ListGameItems = Template.FindName("PART_ListGameItems", this) as ListBox;
                if (ListGameItems != null)
                {
                    XNamespace pns = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
                    ListGameItems.ItemsPanel = Xaml.FromString<ItemsPanelTemplate>(new XDocument(
                        new XElement(pns + nameof(ItemsPanelTemplate),
                            // PS5 style home row: selected tile pinned at a fixed slot, row slides around it.
                            new XElement(pns + nameof(PsRowPanel),
                                new XAttribute(nameof(PsRowPanel.AnchorX), "170"),
                                new XAttribute(nameof(PsRowPanel.Gap), "10")))
                    ).ToString());

                    ListGameItems.ItemTemplate = Xaml.FromString<DataTemplate>(new XDocument(
                        new XElement(pns + nameof(DataTemplate),
                            new XElement(pns + nameof(GameListItem),
                                new XAttribute(nameof(GameListItem.Style), "{StaticResource ListGameItemTemplate}")))
                    ).ToString());

                    ListGameItems.SetResourceReference(ListBoxEx.ItemContainerStyleProperty, "ListGameItemStyle");

                    BindingTools.SetBinding(ListGameItems,
                        ListBox.VisibilityProperty,
                        mainModel,
                        nameof(FullscreenAppViewModel.GameListVisible),
                        converter: new Converters.BooleanToVisibilityConverter());
                    BindingTools.SetBinding(ListGameItems,
                        ListBox.SelectedItemProperty,
                        mainModel,
                        nameof(FullscreenAppViewModel.SelectedGame),
                        BindingMode.TwoWay);
                    BindingTools.SetBinding(ListGameItems,
                        ListBox.ItemsSourceProperty,
                        mainModel,
                        $"{nameof(FullscreenAppViewModel.GamesView)}.{nameof(FullscreenCollectionView.CollectionView)}");
                    BindingTools.SetBinding(ListGameItems,
                        FocusBahaviors.FocusBindingProperty,
                        mainModel,
                        nameof(mainModel.GameListFocused));

                    // PS5 style: there is always a selected game (first one by default).
                    ((System.Collections.Specialized.INotifyCollectionChanged)ListGameItems.Items).CollectionChanged += (_, __) => EnsureGameSelected();
                    ListGameItems.Loaded += (_, __) => EnsureGameSelected();
                    heroSettle.Tick += (_, __) => { heroSettle.Stop(); PlayHeroEnter(); };
                    ListGameItems.SelectionChanged += (_, __) =>
                    {
                        PlaySelectionTransition();
                        UpdateAchievements();
                    };
                    // Left/Right move along the single row (the custom row panel has no built-in navigation).
                    ListGameItems.PreviewKeyDown += (_, e) =>
                    {
                        if (e.Handled || (e.Key != Key.Left && e.Key != Key.Right))
                        {
                            return;
                        }

                        var count = ListGameItems.Items.Count;
                        if (count == 0)
                        {
                            return;
                        }

                        var index = ListGameItems.SelectedIndex + (e.Key == Key.Right ? 1 : -1);
                        if (index >= 0 && index < count)
                        {
                            ListGameItems.SelectedIndex = index;
                            FocusSelectedTile();
                        }

                        e.Handled = true;
                    };
                    ListGameItems.GotKeyboardFocus += (_, e) =>
                    {
                        if (e.NewFocus == ListGameItems)
                        {
                            Dispatcher.BeginInvoke(new Action(FocusSelectedTile), System.Windows.Threading.DispatcherPriority.Input);
                        }
                    };
                }

                SetupGameModePanel();
                SetupStore();

                AssignButtonWithCommand(ref ButtonInstall, "PART_ButtonInstall", mainModel.ActivateSelectedCommand);
                if (ButtonInstall != null)
                {
                    BindingTools.SetBinding(
                        ButtonInstall,
                        ButtonBase.VisibilityProperty,
                        mainModel,
                        $"{nameof(FullscreenAppViewModel.SelectedGame)}.{nameof(GamesCollectionViewEntry.IsInstalled)}",
                        converter: new InvertedBooleanToVisibilityConverter(),
                        fallBackValue: Visibility.Collapsed);
                }

                AssignButtonWithCommand(ref ButtonPlay, "PART_ButtonPlay", mainModel.ActivateSelectedCommand);
                if (ButtonPlay != null)
                {
                    ButtonPlay.Command = mainModel.ActivateSelectedCommand;
                    BindingTools.SetBinding(
                        ButtonPlay,
                        ButtonBase.VisibilityProperty,
                        mainModel,
                        $"{nameof(FullscreenAppViewModel.SelectedGame)}.{nameof(GamesCollectionViewEntry.IsInstalled)}",
                        converter: new Converters.BooleanToVisibilityConverter(),
                        fallBackValue: Visibility.Collapsed);
                }

                AssignButtonWithCommand(ref ButtonDetails, "PART_ButtonDetails", mainModel.ToggleGameDetailsCommand);
                if (ButtonDetails != null)
                {
                    BindingTools.SetBinding(
                        ButtonDetails,
                        ButtonBase.VisibilityProperty,
                        mainModel,
                        nameof(FullscreenAppViewModel.GameDetailsButtonVisible),
                        converter: new Converters.BooleanToVisibilityConverter());
                }

                AssignButtonWithCommand(ref ButtonGameOptions, "PART_ButtonGameOptions", mainModel.OpenGameMenuCommand);
                if (ButtonGameOptions != null)
                {
                    BindingTools.SetBinding(
                        ButtonGameOptions,
                        ButtonBase.VisibilityProperty,
                        mainModel,
                        nameof(FullscreenAppViewModel.GameDetailsButtonVisible),
                        converter: new Converters.BooleanToVisibilityConverter());
                    ButtonGameOptions.SetResourceReference(ButtonEx.InputHintProperty, "ButtonPromptStart");
                }

                AssignButtonWithCommand(ref ButtonSearch, "PART_ButtonSearch", mainModel.OpenSearchCommand);
                ButtonSearch?.SetResourceReference(ButtonEx.InputHintProperty, "ButtonPromptY");
                AssignButtonWithCommand(ref ButtonFilter, "PART_ButtonFilter", mainModel.ToggleFiltersCommand);
                ButtonFilter?.SetResourceReference(ButtonEx.InputHintProperty, "ButtonPromptRS");

                ElemFilters = Template.FindName("PART_ElemFilters", this) as FrameworkElement;
                if (ElemFilters != null)
                {
                    BindingTools.SetBinding(ElemFilters,
                        FrameworkElement.VisibilityProperty,
                        mainModel,
                        nameof(FullscreenAppViewModel.FilterPanelVisible),
                        converter: new Converters.BooleanToVisibilityConverter());
                }

                ElemFiltersAdditional = Template.FindName("PART_ElemFiltersAdditional", this) as FrameworkElement;
                if (ElemFiltersAdditional != null)
                {
                    BindingTools.SetBinding(ElemFiltersAdditional,
                        FrameworkElement.VisibilityProperty,
                        mainModel,
                        nameof(FullscreenAppViewModel.FilterAdditionalPanelVisible),
                        converter: new Converters.BooleanToVisibilityConverter());
                }

                ContentFilterItems = Template.FindName("PART_ContentFilterItems", this) as ContentControl;
                if (ContentFilterItems != null)
                {
                    BindingTools.SetBinding(ContentFilterItems,
                        ContentControl.VisibilityProperty,
                        mainModel,
                        nameof(FullscreenAppViewModel.SubFilterVisible),
                        converter: new Converters.BooleanToVisibilityConverter());
                    BindingTools.SetBinding(ContentFilterItems,
                        ContentControl.ContentProperty,
                        mainModel,
                        nameof(FullscreenAppViewModel.SubFilterControl));
                }

                ElemGameDetails = Template.FindName("PART_ElemGameDetails", this) as FrameworkElement;
                if (ElemGameDetails != null)
                {
                    BindingTools.SetBinding(ElemGameDetails,
                        FrameworkElement.VisibilityProperty,
                        mainModel,
                        nameof(FullscreenAppViewModel.GameDetailsVisible),
                        converter: new Converters.BooleanToVisibilityConverter());
                    SetDetailsElemBindings();
                }

                ElemGameStatus = Template.FindName("PART_ElemGameStatus", this) as FrameworkElement;
                if (ElemGameStatus != null)
                {
                    BindingTools.SetBinding(ElemGameStatus,
                        FrameworkElement.VisibilityProperty,
                        mainModel,
                        nameof(FullscreenAppViewModel.GameStatusVisible),
                        converter: new Converters.BooleanToVisibilityConverter());
                    BindingTools.SetBinding(ElemGameStatus,
                        FrameworkElement.DataContextProperty,
                        mainModel,
                        nameof(FullscreenAppViewModel.GameStatusView));
                }

                SetListCommandBindings();

                ControlTemplateTools.InitializePluginControls(
                    mainModel.Extensions,
                    Template,
                    this,
                    ApplicationMode.Fullscreen,
                    mainModel,
                    $"{nameof(FullscreenAppViewModel.SelectedGameDetails)}.{nameof(GameDetailsViewModel.Game)}.{nameof(GameDetailsViewModel.Game.Game)}");
            }
        }

        private void SetDetailsElemBindings()
        {
            if (ElemGameDetails == null)
            {
                return;
            }

            if (mainModel.GameDetailsVisible)
            {
                BindingTools.SetBinding(ElemGameDetails,
                    FrameworkElement.DataContextProperty,
                    mainModel,
                    nameof(FullscreenAppViewModel.SelectedGame));
            }
            else
            {
                ElemGameDetails.DataContext = null;
            }
        }

        private void AssignButtonWithCommand(ref ButtonEx button, string partId, ICommand command)
        {
            button = Template.FindName(partId, this) as ButtonEx;
            if (button != null)
            {
                button.Command = command;
            }
        }

        private void AssignButtonWithCommand(ref ButtonBase button, string partId, ICommand command)
        {
            button = Template.FindName(partId, this) as ButtonBase;
            if (button != null)
            {
                button.Command = command;
            }
        }
    }
}
