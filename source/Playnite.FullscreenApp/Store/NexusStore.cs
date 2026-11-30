using Playnite.Input;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Playnite.FullscreenApp.Store
{
    /// <summary>
    /// Nexus OS store (PS5 Store style): categories from Steam, search, a "In library" shelf, a game page with
    /// download / update / play, and a downloads strip. Everything happens inside the app; Steam stays hidden.
    /// </summary>
    public class NexusStore : Grid
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        // wiring from the main view
        public Func<List<StoreItem>> LibraryProvider;
        public Action<string> PlayRequested;
        public Action LibraryRefreshRequested;
        public Action CloseRequested;

        private readonly WrapPanel tiles = new WrapPanel { Margin = new Thickness(94, 8, 94, 60) };
        private readonly ScrollViewer scroll;
        private readonly TextBlock status;
        private readonly TextBox search;
        private readonly List<Button> chips = new List<Button>();
        private readonly StackPanel strip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(94, 0, 94, 26), Visibility = Visibility.Collapsed };
        private readonly TextBlock stripText;
        private readonly Border stripBar;

        // game page
        private readonly Grid page = new Grid { Visibility = Visibility.Collapsed };
        private readonly Image pageArt = new Image { Stretch = Stretch.UniformToFill };
        private readonly TextBlock pageName, pageMeta, pageDesc, pagePrice, pageHint, pageProgressText;
        private readonly Button pageMain, pageBuy;
        private readonly TextBlock pageMainText;
        private readonly Border pageBar;
        private StoreItem current;
        private DateTime requestedAt = DateTime.MinValue;
        private readonly Dictionary<string, string> tracked = new Dictionary<string, string>();
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private int loadVersion;
        private int selectedChip;

        private static FontFamily Font(string key) => Application.Current.TryFindResource(key) as FontFamily ?? new FontFamily("Segoe UI");
        private static readonly Brush Secondary = new SolidColorBrush(Color.FromRgb(0xA2, 0xA6, 0xB2));

        private static TextBlock T(string text, double size, string font, Brush fg = null)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                FontFamily = Font(font),
                Foreground = fg ?? Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
        }

        private const string FocusTemplate = @"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
  <Grid x:Name='Root' RenderTransformOrigin='0.5,0.5'>
    <ContentPresenter/>
    <Border x:Name='Ring' CornerRadius='{Binding Tag, RelativeSource={RelativeSource TemplatedParent}}' BorderThickness='2.5' BorderBrush='#E6FFFFFF' Opacity='0' Margin='-5' IsHitTestVisible='False'/>
  </Grid>
  <ControlTemplate.Triggers>
    <Trigger Property='IsFocused' Value='True'>
      <Setter TargetName='Ring' Property='Opacity' Value='1'/>
      <Setter TargetName='Root' Property='RenderTransform'><Setter.Value><ScaleTransform ScaleX='1.03' ScaleY='1.03'/></Setter.Value></Setter>
    </Trigger>
    <Trigger Property='IsMouseOver' Value='True'>
      <Setter TargetName='Ring' Property='Opacity' Value='0.6'/>
    </Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>";

        private static ControlTemplate focusTemplate;

        private static Button Focusable(UIElement content, CornerRadius ring)
        {
            focusTemplate = focusTemplate ?? (ControlTemplate)XamlReader.Parse(FocusTemplate);
            var b = new Button
            {
                Content = content,
                Template = focusTemplate,
                Tag = ring,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FocusVisualStyle = null,
                Padding = new Thickness(0),
                Margin = new Thickness(0)
            };
            return b;
        }

        public NexusStore()
        {
            Background = new SolidColorBrush(Color.FromRgb(0x09, 0x0B, 0x12));
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(118) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(84) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---- header ----
            var header = new Grid { Margin = new Thickness(94, 0, 94, 0) };
            var tabs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var gamesTab = Focusable(T("Игры", 35, "FontNotoLight", Secondary), new CornerRadius(8));
            gamesTab.Click += (_, __) => CloseRequested?.Invoke();
            gamesTab.Margin = new Thickness(0, 0, 68, 0);
            tabs.Children.Add(gamesTab);
            tabs.Children.Add(T("Магазин", 35, "FontNotoSemiBold"));
            header.Children.Add(tabs);

            search = new TextBox
            {
                Width = 440,
                Height = 52,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 22,
                FontFamily = Font("FontNoto"),
                Foreground = Brushes.White,
                CaretBrush = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255)),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(18, 10, 18, 8),
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "Поиск по магазину (Enter)"
            };
            search.Resources.Add(typeof(Border), new Style(typeof(Border)) { Setters = { new Setter(Border.CornerRadiusProperty, new CornerRadius(26)) } });
            search.KeyDown += async (_, e) =>
            {
                if (e.Key == Key.Enter && search.Text.Trim().Length > 1)
                {
                    SelectChip(-1);
                    await ShowItemsAsync(() => SteamStore.SearchAsync(search.Text.Trim()), "Ничего не найдено");
                    e.Handled = true;
                }
            };
            header.Children.Add(search);
            Children.Add(header);

            // ---- chips ----
            var chipRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(94, 0, 94, 0), VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < SteamStore.CategoryNames.Length; i++)
            {
                var idx = i;
                chipRow.Children.Add(MakeChip(SteamStore.CategoryNames[i], async () => { SelectChip(idx); await ShowItemsAsync(() => SteamStore.GetCategoryAsync(SteamStore.CategoryKeys[idx]), "Каталог недоступен"); }));
            }

            chipRow.Children.Add(MakeChip("В библиотеке", async () => { SelectChip(SteamStore.CategoryNames.Length); await ShowLibraryAsync(); }));
            SetRow(chipRow, 1);
            Children.Add(chipRow);

            // ---- grid of tiles ----
            scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = tiles, Focusable = false };
            KeyboardNavigation.SetDirectionalNavigation(tiles, KeyboardNavigationMode.Contained);
            status = T("", 26, "FontNotoLight", Secondary);
            status.HorizontalAlignment = HorizontalAlignment.Center;
            status.VerticalAlignment = VerticalAlignment.Center;
            var body = new Grid();
            body.Children.Add(scroll);
            body.Children.Add(status);
            SetRow(body, 2);
            Children.Add(body);

            // ---- downloads strip ----
            stripText = T("", 22, "FontNoto");
            stripBar = new Border { Height = 4, Width = 0, CornerRadius = new CornerRadius(2), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
            var stripBarHost = new Border { Width = 360, Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), Child = stripBar, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 0, 0) };
            strip.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 26, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) });
            strip.Children.Add(stripText);
            strip.Children.Add(stripBarHost);
            SetRow(strip, 3);
            Children.Add(strip);

            // ---- game page (overlay) ----
            pageName = T("", 46, "FontNotoLight");
            pageMeta = T("", 20, "FontNotoLight", Secondary);
            pageDesc = T("", 22, "FontNotoLight", new SolidColorBrush(Color.FromRgb(0xDD, 0xE3, 0xF0)));
            pageDesc.TextWrapping = TextWrapping.Wrap;
            pageDesc.TextTrimming = TextTrimming.None;
            pageDesc.MaxHeight = 190;
            pagePrice = T("", 30, "FontNotoSemiBold");
            pageHint = T("", 19, "FontNotoLight", Secondary);
            pageHint.TextWrapping = TextWrapping.Wrap;
            pageProgressText = T("", 20, "FontNoto");
            pageBar = new Border { Height = 5, Width = 0, CornerRadius = new CornerRadius(2.5), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };

            pageMainText = T("", 25, "FontNotoSemiBold", new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)));
            pageMainText.HorizontalAlignment = HorizontalAlignment.Center;
            pageMainText.VerticalAlignment = VerticalAlignment.Center;
            pageMain = Focusable(new Border { Width = 320, Height = 68, CornerRadius = new CornerRadius(34), Background = Brushes.White, Child = pageMainText }, new CornerRadius(37));
            pageMain.Click += (_, __) => OnMainClicked();
            var buyText = T("Открыть в магазине", 21, "FontNotoSemiBold");
            buyText.HorizontalAlignment = HorizontalAlignment.Center;
            buyText.VerticalAlignment = VerticalAlignment.Center;
            pageBuy = Focusable(new Border { Width = 300, Height = 68, CornerRadius = new CornerRadius(34), Background = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)), Child = buyText }, new CornerRadius(37));
            pageBuy.Margin = new Thickness(14, 0, 0, 0);
            pageBuy.Click += (_, __) =>
            {
                if (current != null)
                {
                    try { System.Diagnostics.Process.Start("https://store.steampowered.com/app/" + current.Id); } catch { }
                }
            };

            var art = new Border { Width = 760, Height = 356, CornerRadius = new CornerRadius(14), ClipToBounds = true, Child = pageArt, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(94, 140, 0, 0) };
            var info = new StackPanel { Margin = new Thickness(94, 530, 94, 0), MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Left };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0) };
            buttons.Children.Add(pageMain);
            buttons.Children.Add(pageBuy);
            var barHost = new Border { Height = 5, Width = 634, CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), Child = pageBar, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 22, 0, 0) };
            info.Children.Add(pageName);
            info.Children.Add(pageMeta);
            pageDesc.Margin = new Thickness(0, 12, 0, 0);
            info.Children.Add(pageDesc);
            pagePrice.Margin = new Thickness(0, 14, 0, 0);
            info.Children.Add(pagePrice);
            info.Children.Add(buttons);
            info.Children.Add(barHost);
            pageProgressText.Margin = new Thickness(0, 10, 0, 0);
            info.Children.Add(pageProgressText);
            pageHint.Margin = new Thickness(0, 8, 0, 0);
            info.Children.Add(pageHint);
            page.Background = new SolidColorBrush(Color.FromRgb(0x09, 0x0B, 0x12));
            page.Children.Add(art);
            page.Children.Add(info);
            SetRowSpan(page, 4);
            Children.Add(page);

            // ---- input ----
            var back = new RelayCommand(Back);
            InputBindings.Add(new KeyBinding(back, Key.Escape, ModifierKeys.None));
            InputBindings.Add(new KeyBinding(back, Key.Back, ModifierKeys.None));
            InputBindings.Add(new GameControllerInputBinding(back, GameControllerGesture.CancellationBinding));
            PreviewKeyDown += (_, e) =>
            {
                if ((e.Key == Key.Escape || e.Key == Key.Back) && !(Keyboard.FocusedElement is TextBox tb && tb.Text.Length > 0 && e.Key == Key.Back))
                {
                    Back();
                    e.Handled = true;
                }
            };
            timer.Tick += (_, __) => Tick();
            IsVisibleChanged += (_, e) =>
            {
                if (IsVisible) timer.Start(); else timer.Stop();
            };
        }

        private Button MakeChip(string text, Action onClick)
        {
            var bd = new Border { CornerRadius = new CornerRadius(26), Background = new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255)), Padding = new Thickness(28, 10, 28, 10) };
            bd.Child = T(text, 22, "FontNotoSemiBold");
            var chip = Focusable(bd, new CornerRadius(30));
            chip.Margin = new Thickness(0, 0, 16, 0);
            chip.Click += (_, __) => onClick();
            chips.Add(chip);
            return chip;
        }

        private void SelectChip(int index)
        {
            selectedChip = index;
            for (int i = 0; i < chips.Count; i++)
            {
                var bd = (Border)chips[i].Content;
                var on = i == index;
                bd.Background = on ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255));
                ((TextBlock)bd.Child).Foreground = on ? new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)) : Brushes.White;
            }
        }

        public async void Open()
        {
            Visibility = Visibility.Visible;
            if (tiles.Children.Count == 0)
            {
                SelectChip(0);
                await ShowItemsAsync(() => SteamStore.GetCategoryAsync(SteamStore.CategoryKeys[0]), "Каталог недоступен");
            }
            else
            {
                FocusFirstTile();
            }
        }

        public void Close()
        {
            Visibility = Visibility.Collapsed;
            page.Visibility = Visibility.Collapsed;
        }

        private void Back()
        {
            if (page.Visibility == Visibility.Visible)
            {
                page.Visibility = Visibility.Collapsed;
                (tiles.Children.OfType<Button>().FirstOrDefault(t => (t.DataContext as StoreItem)?.Id == current?.Id) ?? tiles.Children.OfType<Button>().FirstOrDefault())?.Focus();
            }
            else
            {
                CloseRequested?.Invoke();
            }
        }

        private void FocusFirstTile()
        {
            Dispatcher.BeginInvoke(new Action(() => (tiles.Children.OfType<Button>().FirstOrDefault() as UIElement)?.Focus()), DispatcherPriority.Input);
        }

        private async Task ShowItemsAsync(Func<Task<List<StoreItem>>> load, string emptyText)
        {
            var my = ++loadVersion;
            tiles.Children.Clear();
            status.Text = "Загрузка…";
            var items = await load();
            if (my != loadVersion)
            {
                return;
            }

            Fill(items, emptyText, false);
        }

        private async Task ShowLibraryAsync()
        {
            var my = ++loadVersion;
            tiles.Children.Clear();
            var items = await Task.Run(() => LibraryProvider?.Invoke() ?? new List<StoreItem>());
            if (my != loadVersion)
            {
                return;
            }

            Fill(items, "В библиотеке пока нет игр Steam", true);
        }

        private void Fill(List<StoreItem> items, string emptyText, bool library)
        {
            tiles.Children.Clear();
            scroll.ScrollToTop();
            if (items == null || items.Count == 0)
            {
                status.Text = emptyText;
                return;
            }

            status.Text = string.Empty;
            foreach (var item in items.Take(48))
            {
                tiles.Children.Add(MakeTile(item, library));
            }

            FocusFirstTile();
        }

        private Button MakeTile(StoreItem item, bool library)
        {
            var img = new Image { Width = 392, Height = 183, Stretch = Stretch.UniformToFill };
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(item.Header);
                bmp.DecodePixelWidth = 392;
                bmp.EndInit();
                img.Source = bmp;
            }
            catch
            {
            }

            var imgHost = new Grid();
            imgHost.Children.Add(new Border { Width = 392, Height = 183, CornerRadius = new CornerRadius(12), ClipToBounds = true, Background = new SolidColorBrush(Color.FromRgb(0x16, 0x19, 0x22)), Child = img });
            var state = SteamInstaller.GetState(item.Id);
            var badgeText = state.Kind == InstallKind.Installed ? "В библиотеке" : state.Kind == InstallKind.UpdateAvailable ? "Есть обновление" : state.Kind == InstallKind.Downloading ? "Загружается" : null;
            if (badgeText != null)
            {
                var badge = new Border { Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x10, 0x12, 0x18)), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 3, 10, 4), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = T(badgeText, 15, "FontNotoSemiBold") };
                imgHost.Children.Add(badge);
            }

            var priceRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 2, 0, 0), Height = 30 };
            if (!library)
            {
                if (item.Discount > 0)
                {
                    priceRow.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(0x4C, 0x6B, 0x22)), CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 1, 8, 2), Margin = new Thickness(0, 0, 10, 0), Child = T("-" + item.Discount + "%", 18, "FontNotoSemiBold", new SolidColorBrush(Color.FromRgb(0xBE, 0xEE, 0x11))) });
                }

                priceRow.Children.Add(T(item.PriceText, 20, "FontNotoSemiBold"));
                if (item.Discount > 0)
                {
                    var old = T(item.OriginalPriceText, 17, "FontNotoLight", Secondary);
                    old.TextDecorations = TextDecorations.Strikethrough;
                    old.Margin = new Thickness(10, 3, 0, 0);
                    priceRow.Children.Add(old);
                }
            }

            var name = T(item.Name, 21, "FontNotoSemiBold");
            name.Margin = new Thickness(2, 10, 0, 0);
            var stack = new StackPanel { Width = 392 };
            stack.Children.Add(imgHost);
            stack.Children.Add(name);
            stack.Children.Add(priceRow);

            var tile = Focusable(stack, new CornerRadius(17));
            tile.Margin = new Thickness(0, 0, 24, 34);
            tile.DataContext = item;
            tile.Click += (_, __) => OpenPage(item);
            tile.GotKeyboardFocus += (_, __) => tile.BringIntoView(new Rect(-20, -20, 440, 300));
            return tile;
        }

        // ---------------- game page ----------------
        private async void OpenPage(StoreItem item)
        {
            current = item;
            requestedAt = DateTime.MinValue;
            pageName.Text = item.Name;
            pageMeta.Text = string.Empty;
            pageDesc.Text = "Загрузка описания…";
            pagePrice.Text = item.Price > 0 ? item.PriceText : string.Empty;
            pageHint.Text = string.Empty;
            pageProgressText.Text = string.Empty;
            pageBar.Width = 0;
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(item.Header);
                bmp.EndInit();
                pageArt.Source = bmp;
            }
            catch
            {
            }

            page.Visibility = Visibility.Visible;
            RefreshPageState();
            Dispatcher.BeginInvoke(new Action(() => pageMain.Focus()), DispatcherPriority.Input);
            var details = await SteamStore.GetDetailsAsync(item.Id);
            if (current?.Id != item.Id)
            {
                return;
            }

            if (details == null)
            {
                pageDesc.Text = "Описание недоступно.";
                return;
            }

            pageDesc.Text = details.Description;
            pageMeta.Text = string.Join("  ·  ", new[] { details.Genres, details.Release, details.Developer }.Where(s => !string.IsNullOrWhiteSpace(s)));
            pagePrice.Text = details.IsFree ? "Бесплатно" : (details.PriceText ?? (item.Price > 0 ? item.PriceText : string.Empty));
        }

        private void RefreshPageState()
        {
            if (current == null)
            {
                return;
            }

            var state = SteamInstaller.GetState(current.Id);
            switch (state.Kind)
            {
                case InstallKind.Installed:
                    pageMainText.Text = "Играть";
                    pageProgressText.Text = string.Empty;
                    pageBar.Width = 0;
                    break;
                case InstallKind.UpdateAvailable:
                    pageMainText.Text = "Обновить";
                    pageProgressText.Text = "Доступно обновление";
                    break;
                case InstallKind.Downloading:
                    pageMainText.Text = "Загрузка " + (int)(state.Progress * 100) + "%";
                    pageBar.Width = 634 * state.Progress;
                    pageProgressText.Text = state.Total > 0 ? $"{state.Done / 1048576} из {state.Total / 1048576} МБ" : "Подготовка…";
                    break;
                default:
                    pageMainText.Text = requestedAt == DateTime.MinValue ? "Установить" : "Подготовка…";
                    pageBar.Width = 0;
                    if (requestedAt != DateTime.MinValue && DateTime.Now - requestedAt > TimeSpan.FromSeconds(40))
                    {
                        pageHint.Text = "Загрузка не началась. Возможно, этой игры нет в аккаунте Steam: купить её можно по кнопке справа.";
                        requestedAt = DateTime.MinValue;
                    }

                    break;
            }
        }

        private void OnMainClicked()
        {
            if (current == null)
            {
                return;
            }

            var state = SteamInstaller.GetState(current.Id);
            if (state.Kind == InstallKind.Installed)
            {
                PlayRequested?.Invoke(current.Id);
                return;
            }

            if (state.Kind == InstallKind.Downloading)
            {
                return;
            }

            requestedAt = DateTime.Now;
            pageHint.Text = string.Empty;
            tracked[current.Id] = current.Name;
            var id = current.Id;
            Task.Run(() => SteamInstaller.Install(id));
            RefreshPageState();
        }

        // ---------------- downloads strip ----------------
        private void Tick()
        {
            if (page.Visibility == Visibility.Visible)
            {
                RefreshPageState();
            }

            if (tracked.Count == 0)
            {
                strip.Visibility = Visibility.Collapsed;
                return;
            }

            string line = null;
            double progress = 0;
            foreach (var pair in tracked.ToList())
            {
                var state = SteamInstaller.GetState(pair.Key);
                if (state.Kind == InstallKind.Installed)
                {
                    tracked.Remove(pair.Key);
                    LibraryRefreshRequested?.Invoke();
                    line = pair.Value + " установлена";
                }
                else if (state.Kind == InstallKind.Downloading)
                {
                    line = "Загрузка: " + pair.Value + "  " + (int)(state.Progress * 100) + "%";
                    progress = state.Progress;
                }
            }

            strip.Visibility = line == null ? Visibility.Collapsed : Visibility.Visible;
            stripText.Text = line ?? string.Empty;
            stripBar.Width = 360 * progress;
        }
    }
}
