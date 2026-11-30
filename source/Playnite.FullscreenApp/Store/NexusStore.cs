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
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Playnite.FullscreenApp.Store
{
    /// <summary>
    /// Nexus OS store laid out like the PS5 PlayStation Store: header with store icon and tabs, a full-bleed hero with
    /// the game logo and a pill button, shelves with small captions above them, art tiles with a discount tag and price
    /// inside the tile, a dark "View all" tile at the end of a shelf, quick links, deals / browse / library pages and
    /// a full-bleed product page. Data from Steam; install and update run inside the app (see SteamInstaller).
    /// </summary>
    public class NexusStore : Grid
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        public Func<List<StoreItem>> LibraryProvider;
        public Action<string> PlayRequested;
        public Action LibraryRefreshRequested;
        public Action CloseRequested;

        private enum Kind { Portrait, Wide, Big }

        private static readonly Brush PageBg = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1C));
        private static readonly Brush Dim = new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255));
        private static readonly Brush Secondary = new SolidColorBrush(Color.FromRgb(0xA9, 0xAD, 0xB8));
        private static readonly Brush Tag = new SolidColorBrush(Color.FromRgb(0xFF, 0xC4, 0x00));
        private static FontFamily Font(string key) => Application.Current.TryFindResource(key) as FontFamily ?? new FontFamily("Segoe UI");
        private static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        // ---- structure ----
        private readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        private readonly StackPanel content = new StackPanel();
        private readonly List<Button> tabs = new List<Button>();
        private readonly TextBox search;
        private int tab;
        private int loadVersion;
        private Button heroButton;

        // downloads strip
        private readonly Border strip;
        private readonly TextBlock stripText;
        private readonly Border stripBar;
        private readonly Dictionary<string, string> tracked = new Dictionary<string, string>();
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };

        // product page
        private readonly Grid page = new Grid { Visibility = Visibility.Collapsed };
        private readonly Image pageHero = new Image { Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top };
        private readonly Image pageLogo = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 560, MaxHeight = 190 };
        private readonly Image pageCover = new Image { Stretch = Stretch.UniformToFill };
        private Grid coverBox;
        private readonly TextBlock pageName, pageDesc, pagePrice, pageHint, pageProgressText, pageCoverPrice;
        private TextBlock pageMainText;
        private readonly WrapPanel pageTags = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        private readonly Border pageBar;
        private Button pageMain, pageMore;
        private StoreItem current;
        private DateTime requestedAt = DateTime.MinValue;

        // ---------- helpers ----------
        private static TextBlock T(string text, double size, string font, Brush fg = null)
        {
            return new TextBlock { Text = text, FontSize = size, FontFamily = Font(font), Foreground = fg ?? Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis };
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
      <Setter TargetName='Root' Property='RenderTransform'><Setter.Value><ScaleTransform ScaleX='1.04' ScaleY='1.04'/></Setter.Value></Setter>
    </Trigger>
    <Trigger Property='IsMouseOver' Value='True'>
      <Setter TargetName='Ring' Property='Opacity' Value='0.6'/>
    </Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>";

        private static ControlTemplate focusTemplate;

        private static Button Focusable(UIElement content, double ringRadius)
        {
            focusTemplate = focusTemplate ?? (ControlTemplate)XamlReader.Parse(FocusTemplate);
            return new Button
            {
                Content = content,
                Template = focusTemplate,
                Tag = new CornerRadius(ringRadius),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FocusVisualStyle = null,
                Padding = new Thickness(0)
            };
        }

        private static string Art(string id, string file) => $"https://cdn.cloudflare.steamstatic.com/steam/apps/{id}/{file}";

        // image with a fallback url when the first one does not exist
        private static Image Pic(string url, string fallback, double w, double h)
        {
            var img = new Image { Width = w, Height = h, Stretch = Stretch.UniformToFill };
            Load(img, url, fallback, (int)w);
            return img;
        }

        private static void Load(Image img, string url, string fallback, int decode = 0, Action failed = null)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(url);
                if (decode > 0) bmp.DecodePixelWidth = decode;
                bmp.EndInit();
                bmp.DownloadFailed += (_, __) =>
                {
                    if (fallback != null) Load(img, fallback, null, decode, failed);
                    else failed?.Invoke();
                };

                img.Source = bmp;
            }
            catch
            {
                if (fallback != null) Load(img, fallback, null, decode);
            }
        }

        // ---------- constructor ----------
        public NexusStore()
        {
            Background = PageBg;
            KeyboardNavigation.SetDirectionalNavigation(content, KeyboardNavigationMode.Contained);
            scroll.Content = content;
            Children.Add(scroll);

            // header over the content (gradient so the hero shows through)
            var header = new Grid { Height = 128, VerticalAlignment = VerticalAlignment.Top };
            header.Background = new LinearGradientBrush(Color.FromArgb(0xE6, 0x10, 0x10, 0x12), Color.FromArgb(0, 0x10, 0x10, 0x12), 90);
            var left = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(94, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            var icon = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 34, 18, 0), Background = new LinearGradientBrush(Color.FromRgb(0x2D, 0x6C, 0xFF), Color.FromRgb(0x0A, 0x3C, 0xC8), 90) };
            icon.Child = new TextBlock { Text = "", FontFamily = Icons, FontSize = 24, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(icon);
            var names = new[] { "Главная", "Скидки", "Каталог", "Библиотека" };
            var gamesTab = Focusable(T("Игры", 27, "FontNotoLight", Dim), 8);
            gamesTab.Margin = new Thickness(0, 38, 46, 0);
            gamesTab.Click += (_, __) => CloseRequested?.Invoke();
            left.Children.Add(gamesTab);
            for (int i = 0; i < names.Length; i++)
            {
                var idx = i;
                var b = Focusable(T(names[i], 27, i == 0 ? "FontNotoSemiBold" : "FontNotoLight", i == 0 ? Brushes.White : Dim), 8);
                b.Margin = new Thickness(0, 38, 46, 0);
                b.Click += (_, __) => ShowTab(idx);
                tabs.Add(b);
                left.Children.Add(b);
            }

            header.Children.Add(left);

            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 30, 94, 0), VerticalAlignment = VerticalAlignment.Top };
            search = new TextBox
            {
                Width = 0, Height = 52, FontSize = 22, FontFamily = Font("FontNoto"), Foreground = Brushes.White, CaretBrush = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), BorderThickness = new Thickness(0),
                Padding = new Thickness(18, 10, 18, 8), VerticalContentAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed
            };
            search.Resources.Add(typeof(Border), new Style(typeof(Border)) { Setters = { new Setter(Border.CornerRadiusProperty, new CornerRadius(26)) } });
            search.KeyDown += async (_, e) =>
            {
                if (e.Key == Key.Enter && search.Text.Trim().Length > 1)
                {
                    e.Handled = true;
                    await ShowBrowseAsync(search.Text.Trim());
                }
            };
            right.Children.Add(new Border { Child = search, Margin = new Thickness(0, 0, 16, 0), CornerRadius = new CornerRadius(26) });
            right.Children.Add(HeaderIcon("", ToggleSearch));
            right.Children.Add(HeaderIcon("", () => ShowTab(3)));
            header.Children.Add(right);
            Children.Add(header);

            // downloads strip (bottom)
            stripText = T("", 21, "FontNoto");
            stripBar = new Border { Height = 4, Width = 0, CornerRadius = new CornerRadius(2), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
            var barHost = new Border { Width = 340, Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), Child = stripBar, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(22, 0, 0, 0) };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = "", FontFamily = Icons, FontSize = 24, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) });
            sp.Children.Add(stripText);
            sp.Children.Add(barHost);
            strip = new Border { Child = sp, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(94, 0, 0, 30), Padding = new Thickness(22, 14, 26, 14), CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x24, 0x26, 0x2C)) };
            Children.Add(strip);

            // product page
            pageName = T("", 44, "FontNotoLight");
            pageName.Visibility = Visibility.Collapsed;
            pageDesc = T("", 22, "FontNotoLight", new SolidColorBrush(Color.FromRgb(0xE4, 0xE7, 0xF0)));
            pageDesc.TextWrapping = TextWrapping.Wrap;
            pageDesc.TextTrimming = TextTrimming.None;
            pageDesc.MaxHeight = 140;
            pagePrice = T("", 30, "FontNotoSemiBold");
            pageHint = T("", 19, "FontNotoLight", Secondary);
            pageHint.TextWrapping = TextWrapping.Wrap;
            pageProgressText = T("", 20, "FontNoto");
            pageBar = new Border { Height = 5, Width = 0, CornerRadius = new CornerRadius(2.5), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
            pageCoverPrice = T("", 22, "FontNotoSemiBold");
            BuildPage();

            var back = new RelayCommand(Back);
            InputBindings.Add(new KeyBinding(back, Key.Escape, ModifierKeys.None));
            InputBindings.Add(new KeyBinding(back, Key.Back, ModifierKeys.None));
            InputBindings.Add(new GameControllerInputBinding(back, GameControllerGesture.CancellationBinding));
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape || (e.Key == Key.Back && !(Keyboard.FocusedElement is TextBox)))
                {
                    Back();
                    e.Handled = true;
                }
            };
            timer.Tick += (_, __) => Tick();
            IsVisibleChanged += (_, __) => { if (IsVisible) timer.Start(); else timer.Stop(); };
        }

        private Button HeaderIcon(string glyph, Action click)
        {
            var b = Focusable(new Border { Width = 52, Height = 52, Background = Brushes.Transparent, Child = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 26, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }, 26);
            b.Margin = new Thickness(10, 0, 0, 0);
            b.Click += (_, __) => click();
            return b;
        }

        private void ToggleSearch()
        {
            if (search.Visibility == Visibility.Visible)
            {
                search.Visibility = Visibility.Collapsed;
                search.Width = 0;
                return;
            }

            search.Visibility = Visibility.Visible;
            search.Width = 440;
            Dispatcher.BeginInvoke(new Action(() => search.Focus()), DispatcherPriority.Input);
        }

        private void SetActiveTab(int index)
        {
            tab = index;
            for (int i = 0; i < tabs.Count; i++)
            {
                var tb = (TextBlock)tabs[i].Content;
                tb.Foreground = i == index ? Brushes.White : Dim;
                tb.FontFamily = Font(i == index ? "FontNotoSemiBold" : "FontNotoLight");
            }
        }

        // ---------- open / close / back ----------
        public void Open()
        {
            Visibility = Visibility.Visible;
            if (content.Children.Count == 0)
            {
                ShowTab(0);
            }
            else
            {
                FocusFirst();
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
                var focused = Descendants<Button>(content).FirstOrDefault(b => (b.DataContext as StoreItem)?.Id == current?.Id);
                (focused ?? Descendants<Button>(content).FirstOrDefault())?.Focus();
            }
            else if (search.Visibility == Visibility.Visible && search.IsKeyboardFocused)
            {
                ToggleSearch();
                FocusFirst();
            }
            else
            {
                CloseRequested?.Invoke();
            }
        }

        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null) yield break;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T t) yield return t;
                foreach (var d in Descendants<T>(child)) yield return d;
            }
        }

        private void FocusFirst()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var first = heroButton != null && heroButton.IsVisible ? heroButton : Descendants<Button>(content).FirstOrDefault(b => b.DataContext is StoreItem);
                first?.Focus();
            }), DispatcherPriority.Background);
        }

        private async void ShowTab(int index)
        {
            SetActiveTab(index);
            var my = ++loadVersion;
            content.Children.Clear();
            heroButton = null;
            scroll.ScrollToTop();
            var loading = T("Загрузка…", 26, "FontNotoLight", Secondary);
            loading.Margin = new Thickness(94, 300, 0, 0);
            content.Children.Add(loading);
            switch (index)
            {
                case 0: await BuildHomeAsync(my); break;
                case 1: await BuildDealsAsync(my); break;
                case 2: await ShowBrowseAsync(null); break;
                default: BuildLibrary(); break;
            }
        }

        // ---------- tiles and shelves ----------
        private Button MakeTile(StoreItem it, Kind kind, bool showState = false)
        {
            double w = kind == Kind.Portrait ? 200 : kind == Kind.Wide ? 400 : 560;
            double h = kind == Kind.Portrait ? 300 : kind == Kind.Wide ? 225 : 315;
            string url = kind == Kind.Portrait ? Art(it.Id, "library_600x900.jpg") : (!string.IsNullOrEmpty(it.Image) ? it.Image : it.Header);
            var img = Pic(url, it.Header, w, h);
            var cell = new Grid { Width = w, Height = h, Background = new SolidColorBrush(Color.FromRgb(0x24, 0x25, 0x2A)) };
            cell.Children.Add(img);

            // price inside the tile (bottom-left, over a gradient), discount as a small yellow tag
            var price = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 10, 9) };
            if (it.Discount > 0)
            {
                price.Children.Add(new Border { Background = Tag, CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 0, 6, 1), Margin = new Thickness(0, 0, 8, 0), Child = T("-" + it.Discount + "%", 15, "FontNotoSemiBold", Brushes.Black) });
            }

            if (it.Price > 0 || it.Discount > 0)
            {
                price.Children.Add(T(it.PriceText, 17, "FontNotoSemiBold"));
                if (it.Discount > 0)
                {
                    var old = T(it.OriginalPriceText, 14, "FontNotoLight", Secondary);
                    old.TextDecorations = TextDecorations.Strikethrough;
                    old.Margin = new Thickness(8, 2, 0, 0);
                    price.Children.Add(old);
                }
            }

            if (showState)
            {
                var st = SteamInstaller.GetState(it.Id);
                var text = st.Kind == InstallKind.Installed ? "Установлена" : st.Kind == InstallKind.UpdateAvailable ? "Есть обновление" : st.Kind == InstallKind.Downloading ? "Загружается " + (int)(st.Progress * 100) + "%" : "Не установлена";
                price.Children.Clear();
                price.Children.Add(T(text, 16, "FontNotoSemiBold", st.Kind == InstallKind.UpdateAvailable ? Tag : Brushes.White));
            }

            if (price.Children.Count > 0)
            {
                cell.Children.Add(new Border { VerticalAlignment = VerticalAlignment.Bottom, Height = 56, Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xE0, 0, 0, 0), 90), IsHitTestVisible = false });
                cell.Children.Add(price);
            }

            // the title shows under the tile only when it is focused
            var name = T(it.Name, 18, "FontNoto");
            name.Margin = new Thickness(2, 10, 0, 0);
            name.Opacity = 0;
            var stack = new StackPanel { Width = w };
            stack.Children.Add(cell);
            stack.Children.Add(name);
            var tile = Focusable(stack, 6);
            tile.DataContext = it;
            tile.Margin = new Thickness(0, 0, 14, 0);
            tile.GotKeyboardFocus += (_, __) => { name.Opacity = 1; tile.BringIntoView(new Rect(-30, -30, w + 60, h + 90)); };
            tile.LostKeyboardFocus += (_, __) => name.Opacity = 0;
            tile.Click += (_, __) => OpenPage(it);
            return tile;
        }

        private FrameworkElement Shelf(string label, IEnumerable<StoreItem> items, Kind kind, Action viewAll = null, bool state = false)
        {
            var box = new StackPanel { Margin = new Thickness(94, 0, 0, 0) };
            var cap = T(label, 21, "FontNotoLight", Secondary);
            cap.Margin = new Thickness(2, 0, 0, 12);
            box.Children.Add(cap);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 36) };
            foreach (var it in items.Take(14))
            {
                row.Children.Add(MakeTile(it, kind, state));
            }

            if (viewAll != null)
            {
                double w = kind == Kind.Portrait ? 200 : 400, h = kind == Kind.Portrait ? 300 : 225;
                var text = T("Смотреть все", 20, "FontNotoLight", Dim);
                text.HorizontalAlignment = HorizontalAlignment.Center;
                text.VerticalAlignment = VerticalAlignment.Center;
                var all = Focusable(new Border { Width = w, Height = h, Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x0F, 0x14)), Child = text }, 6);
                all.VerticalAlignment = VerticalAlignment.Top;
                all.Click += (_, __) => viewAll();
                row.Children.Add(all);
            }

            box.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = row, Focusable = false });
            return box;
        }

        private FrameworkElement QuickLinks()
        {
            var box = new StackPanel { Margin = new Thickness(94, 0, 0, 80) };
            var cap = T("Быстрые ссылки", 21, "FontNotoLight", Secondary);
            cap.Margin = new Thickness(2, 0, 0, 12);
            box.Children.Add(cap);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            var links = new[] { Tuple.Create("", "Каталог", 2), Tuple.Create("", "Скидки", 1), Tuple.Create("", "Библиотека", 3) };
            foreach (var l in links)
            {
                var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                st.Children.Add(new TextBlock { Text = l.Item1, FontFamily = Icons, FontSize = 44, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
                var label = T(l.Item2, 19, "FontNotoLight", Dim);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                label.Margin = new Thickness(0, 14, 0, 0);
                st.Children.Add(label);
                var b = Focusable(new Border { Width = 200, Height = 200, Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x0F, 0x14)), Child = st }, 6);
                b.Margin = new Thickness(0, 0, 14, 0);
                var target = l.Item3;
                b.Click += (_, __) => ShowTab(target);
                row.Children.Add(b);
            }

            box.Children.Add(row);
            return box;
        }

        // ---------- pages ----------
        private async Task BuildHomeAsync(int my)
        {
            var results = await Task.WhenAll(SteamStore.CategoryKeys.Select(k => SteamStore.GetCategoryAsync(k)));
            if (my != loadVersion) return;
            content.Children.Clear();
            var top = results[0] ?? new List<StoreItem>();
            var news = results[1] ?? new List<StoreItem>();
            var deals = results[2] ?? new List<StoreItem>();
            var soon = results[3] ?? new List<StoreItem>();
            if (top.Count + news.Count + deals.Count == 0)
            {
                content.Children.Add(Message("Каталог недоступен. Проверь подключение к интернету."));
                return;
            }

            var heroItem = deals.FirstOrDefault() ?? top.FirstOrDefault() ?? news.First();
            content.Children.Add(Hero(heroItem));
            content.Children.Add(Shelf("Хиты продаж", top, Kind.Portrait, () => ShowTab(2)));
            content.Children.Add(Shelf("Скидки", deals, Kind.Portrait, () => ShowTab(1)));
            content.Children.Add(Shelf("Новые игры", news, Kind.Wide));
            content.Children.Add(Shelf("Скоро выйдут", soon, Kind.Portrait));
            content.Children.Add(QuickLinks());
            FocusFirst();
        }

        private FrameworkElement Hero(StoreItem item)
        {
            var host = new Grid { Height = 600 };
            var art = new Image { Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top };
            Load(art, Art(item.Id, "library_hero.jpg"), item.Header);
            host.Children.Add(art);
            host.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0xE8, 0x10, 0x10, 0x12), 0), new GradientStop(Color.FromArgb(0x55, 0x10, 0x10, 0x12), 0.55), new GradientStop(Color.FromArgb(0, 0x10, 0x10, 0x12), 1) }, new Point(0, 0.5), new Point(1, 0.5)) });
            host.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0, 0x1A, 0x1A, 0x1C), 0.55), new GradientStop(Color.FromRgb(0x1A, 0x1A, 0x1C), 1) }, new Point(0.5, 0), new Point(0.5, 1)) });

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(94, 0, 0, 56), Width = 760 };
            var logo = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 520, MaxHeight = 170 };
            Load(logo, Art(item.Id, "logo.png"), null);
            info.Children.Add(logo);
            var tag = T(item.Discount > 0 ? "Скидка " + item.Discount + "%" : "Сейчас в магазине", 20, "FontNotoLight", Secondary);
            tag.Margin = new Thickness(2, 16, 0, 0);
            info.Children.Add(tag);
            var desc = T(item.Name, 26, "FontNotoLight");
            desc.Margin = new Thickness(2, 4, 0, 0);
            info.Children.Add(desc);
            var label = new TextBlock { Text = "Подробнее", FontSize = 23, FontFamily = Font("FontNotoSemiBold"), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var pill = Focusable(new Border { Width = 232, Height = 62, CornerRadius = new CornerRadius(31), Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), BorderBrush = new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255)), BorderThickness = new Thickness(1.5), Child = label }, 34);
            pill.Margin = new Thickness(0, 22, 0, 0);
            pill.HorizontalAlignment = HorizontalAlignment.Left;
            pill.DataContext = item;
            pill.Click += (_, __) => OpenPage(item);
            heroButton = pill;
            info.Children.Add(pill);
            host.Children.Add(info);
            return host;
        }

        private async Task BuildDealsAsync(int my)
        {
            var deals = await SteamStore.GetCategoryAsync("specials");
            if (my != loadVersion) return;
            content.Children.Clear();
            content.Children.Add(new Border { Height = 118 });
            if (deals == null || deals.Count == 0)
            {
                content.Children.Add(Message("Скидок сейчас нет или каталог недоступен."));
                return;
            }

            var cap = T("Игры недели", 21, "FontNotoLight", Secondary);
            cap.Margin = new Thickness(96, 0, 0, 12);
            content.Children.Add(cap);
            var big = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(94, 4, 0, 44) };
            foreach (var it in deals.Take(2))
            {
                big.Children.Add(MakeTile(it, Kind.Big));
            }

            content.Children.Add(big);
            content.Children.Add(Shelf("Лучшие скидки", deals.Skip(2), Kind.Portrait));
            FocusFirst();
        }

        private async Task ShowBrowseAsync(string term)
        {
            var my = ++loadVersion;
            SetActiveTab(2);
            content.Children.Clear();
            heroButton = null;
            scroll.ScrollToTop();
            content.Children.Add(new Border { Height = 118 });
            var bar = new Grid { Margin = new Thickness(94, 0, 94, 22) };
            var sort = T(term == null ? "Сортировка: хиты продаж" : "Результаты поиска: " + term, 21, "FontNotoLight", Secondary);
            sort.HorizontalAlignment = HorizontalAlignment.Right;
            bar.Children.Add(new TextBlock { Text = "", FontFamily = Icons, FontSize = 26, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left });
            bar.Children.Add(sort);
            content.Children.Add(bar);
            var load = T("Загрузка…", 26, "FontNotoLight", Secondary);
            load.Margin = new Thickness(94, 120, 0, 0);
            content.Children.Add(load);
            List<StoreItem> items;
            if (term != null)
            {
                items = await SteamStore.SearchAsync(term);
            }
            else
            {
                var lists = await Task.WhenAll(SteamStore.CategoryKeys.Select(k => SteamStore.GetCategoryAsync(k)));
                items = lists.Where(l => l != null).SelectMany(l => l).GroupBy(i => i.Id).Select(g => g.First()).ToList();
            }

            if (my != loadVersion) return;
            content.Children.Remove(load);
            if (items == null || items.Count == 0)
            {
                content.Children.Add(Message("Ничего не найдено."));
                return;
            }

            var grid = new WrapPanel { Margin = new Thickness(94, 4, 60, 80) };
            foreach (var it in items.Take(60))
            {
                var t = MakeTile(it, Kind.Portrait);
                t.Margin = new Thickness(0, 0, 18, 40);
                grid.Children.Add(t);
            }

            content.Children.Add(grid);
            FocusFirst();
        }

        private void BuildLibrary()
        {
            content.Children.Clear();
            content.Children.Add(new Border { Height = 118 });
            var items = LibraryProvider?.Invoke() ?? new List<StoreItem>();
            if (items.Count == 0)
            {
                content.Children.Add(Message("В библиотеке пока нет игр Steam."));
                return;
            }

            var cap = T("Моя библиотека", 21, "FontNotoLight", Secondary);
            cap.Margin = new Thickness(96, 0, 0, 12);
            content.Children.Add(cap);
            var grid = new WrapPanel { Margin = new Thickness(94, 4, 60, 80) };
            foreach (var it in items)
            {
                var t = MakeTile(it, Kind.Portrait, true);
                t.Margin = new Thickness(0, 0, 18, 40);
                grid.Children.Add(t);
            }

            content.Children.Add(grid);
            FocusFirst();
        }

        private TextBlock Message(string text)
        {
            var m = T(text, 26, "FontNotoLight", Secondary);
            m.Margin = new Thickness(94, 260, 0, 0);
            return m;
        }

        // ---------- product page ----------
        private void BuildPage()
        {
            page.Background = PageBg;
            page.Children.Add(pageHero);
            page.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0xF0, 0x10, 0x10, 0x12), 0), new GradientStop(Color.FromArgb(0x66, 0x10, 0x10, 0x12), 0.6), new GradientStop(Color.FromArgb(0x00, 0x10, 0x10, 0x12), 1) }, new Point(0, 0.5), new Point(1, 0.5)) });
            page.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0, 0x1A, 0x1A, 0x1C), 0.5), new GradientStop(Color.FromRgb(0x1A, 0x1A, 0x1C), 1) }, new Point(0.5, 0), new Point(0.5, 1)) });

            pageMainText = T("", 24, "FontNotoSemiBold", new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)));
            pageMainText.HorizontalAlignment = HorizontalAlignment.Center;
            pageMainText.VerticalAlignment = VerticalAlignment.Center;
            pageMain = Focusable(new Border { Width = 300, Height = 66, CornerRadius = new CornerRadius(33), Background = Brushes.White, Child = pageMainText }, 36);
            pageMain.Click += (_, __) => OnMainClicked();
            var moreGlyph = new TextBlock { Text = "", FontFamily = Icons, FontSize = 26, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            pageMore = Focusable(new Border { Width = 66, Height = 66, CornerRadius = new CornerRadius(33), Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), Child = moreGlyph }, 36);
            pageMore.Margin = new Thickness(14, 0, 0, 0);
            pageMore.ToolTip = "Открыть в магазине Steam (браузер)";
            pageMore.Click += (_, __) =>
            {
                if (current != null)
                {
                    try { System.Diagnostics.Process.Start("https://store.steampowered.com/app/" + current.Id); } catch { }
                }
            };

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 24, 0, 0) };
            buttons.Children.Add(pageMain);
            buttons.Children.Add(pageMore);
            var barHost = new Border { Height = 5, Width = 380, CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), Child = pageBar, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 20, 0, 0) };

            var info = new StackPanel { Margin = new Thickness(94, 0, 0, 70), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Width = 860 };
            info.Children.Add(pageLogo);
            info.Children.Add(pageName);
            info.Children.Add(pageTags);
            pageDesc.Margin = new Thickness(0, 16, 0, 0);
            info.Children.Add(pageDesc);
            pagePrice.Margin = new Thickness(0, 18, 0, 0);
            info.Children.Add(pagePrice);
            info.Children.Add(buttons);
            info.Children.Add(barHost);
            pageProgressText.Margin = new Thickness(0, 10, 0, 0);
            info.Children.Add(pageProgressText);
            pageHint.Margin = new Thickness(0, 8, 0, 0);
            info.Children.Add(pageHint);
            page.Children.Add(info);

            coverBox = new Grid { Width = 270, Height = 405, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 60, 130, 0), Background = new SolidColorBrush(Color.FromRgb(0x24, 0x25, 0x2A)) };
            coverBox.Children.Add(pageCover);
            coverBox.Children.Add(new Border { VerticalAlignment = VerticalAlignment.Bottom, Height = 90, Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xE6, 0, 0, 0), 90) });
            pageCoverPrice.VerticalAlignment = VerticalAlignment.Bottom;
            pageCoverPrice.Margin = new Thickness(16, 0, 16, 14);
            coverBox.Children.Add(pageCoverPrice);
            page.Children.Add(coverBox);
            Children.Add(page);
        }

        private async void OpenPage(StoreItem item)
        {
            current = item;
            requestedAt = DateTime.MinValue;
            pageName.Text = item.Name;
            pageDesc.Text = "Загрузка описания…";
            pagePrice.Text = item.Price > 0 ? item.PriceText : string.Empty;
            pageCoverPrice.Text = item.Discount > 0 ? "-" + item.Discount + "%   " + item.PriceText : (item.Price > 0 ? item.PriceText : string.Empty);
            pageHint.Text = string.Empty;
            pageProgressText.Text = string.Empty;
            pageBar.Width = 0;
            pageTags.Children.Clear();
            pageLogo.Source = null;
            pageName.Visibility = Visibility.Collapsed;
            Load(pageHero, Art(item.Id, "library_hero.jpg"), item.Header);
            coverBox.Visibility = Visibility.Visible;
            Load(pageCover, Art(item.Id, "library_600x900.jpg"), item.Header, 540, () => Dispatcher.BeginInvoke(new Action(() => coverBox.Visibility = Visibility.Collapsed)));
            try
            {
                var logoBmp = new BitmapImage();
                logoBmp.BeginInit();
                logoBmp.UriSource = new Uri(Art(item.Id, "logo.png"));
                logoBmp.EndInit();
                logoBmp.DownloadFailed += (_, __) => Dispatcher.BeginInvoke(new Action(() => { pageLogo.Source = null; pageName.Visibility = Visibility.Visible; }));
                pageLogo.Source = logoBmp;
            }
            catch
            {
                pageName.Visibility = Visibility.Visible;
            }

            page.Visibility = Visibility.Visible;
            RefreshPageState();
            Dispatcher.BeginInvoke(new Action(() => pageMain.Focus()), DispatcherPriority.Input);
            var details = await SteamStore.GetDetailsAsync(item.Id);
            if (current?.Id != item.Id) return;
            if (details == null)
            {
                pageDesc.Text = "Описание недоступно.";
                return;
            }

            pageDesc.Text = details.Description;
            pagePrice.Text = details.IsFree ? "Бесплатно" : (details.PriceText ?? (item.Price > 0 ? item.PriceText : string.Empty));
            foreach (var g in (details.Genres ?? string.Empty).Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries).Take(4).Concat(new[] { details.Release }.Where(s => !string.IsNullOrWhiteSpace(s))))
            {
                pageTags.Children.Add(new Border { BorderBrush = Brushes.White, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(3), Padding = new Thickness(10, 2, 10, 3), Margin = new Thickness(0, 0, 12, 8), Child = T(g, 17, "FontNotoSemiBold") });
            }
        }

        private void RefreshPageState()
        {
            if (current == null) return;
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
                    pageBar.Width = 380 * state.Progress;
                    pageProgressText.Text = state.Total > 0 ? $"{state.Done / 1048576} из {state.Total / 1048576} МБ" : "Подготовка…";
                    break;
                default:
                    pageMainText.Text = requestedAt == DateTime.MinValue ? "Установить" : "Подготовка…";
                    pageBar.Width = 0;
                    if (requestedAt != DateTime.MinValue && DateTime.Now - requestedAt > TimeSpan.FromSeconds(40))
                    {
                        pageHint.Text = "Загрузка не началась. Возможно, этой игры нет в аккаунте Steam: купить её можно по кнопке «…» справа.";
                        requestedAt = DateTime.MinValue;
                    }

                    break;
            }
        }

        private void OnMainClicked()
        {
            if (current == null) return;
            var state = SteamInstaller.GetState(current.Id);
            if (state.Kind == InstallKind.Installed)
            {
                PlayRequested?.Invoke(current.Id);
                return;
            }

            if (state.Kind == InstallKind.Downloading) return;
            requestedAt = DateTime.Now;
            pageHint.Text = string.Empty;
            tracked[current.Id] = current.Name;
            var id = current.Id;
            Task.Run(() => SteamInstaller.Install(id));
            RefreshPageState();
        }

        private void Tick()
        {
            if (page.Visibility == Visibility.Visible) RefreshPageState();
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
            stripBar.Width = 340 * progress;
        }
    }
}
