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
    public class LibraryEntry
    {
        public string Key;            // Playnite game id
        public string Name;
        public string Source;         // launcher name
        public string SteamId;        // for Steam games
        public string CoverPath;
        public bool Installed;
        public bool Installing;
    }

    public class LauncherInfo
    {
        public string Name;
        public int Games;
        public int Installed;
        public Action Refresh;
    }

    /// <summary>
    /// Nexus OS store and game library laid out like the PS5 PlayStation Store / Game Library
    /// (header icon box + title + tabs, square art tiles, captions above rows, no prices on cards).
    /// Store: only big-budget (AAA) games from Steam. Library: games from every connected launcher,
    /// installed or just owned. Downloads and updates run inside the app (SteamInstaller).
    /// </summary>
    public class NexusStore : Grid
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        public Func<List<LibraryEntry>> LibraryProvider;
        public Func<List<LauncherInfo>> LaunchersProvider;
        public Action<string> PlayRequested;          // steam app id (store page)
        public Action<string> PlayLibraryRequested;   // playnite game id
        public Action<string> InstallLibraryRequested;
        public Action LibraryRefreshRequested;
        public Action CloseRequested;

        private enum Mode { Store, Library }
        private enum Shape { Must, Hot, Big, Grid }

        private static readonly Brush PageBg = new SolidColorBrush(Color.FromRgb(0x0C, 0x0D, 0x12));
        private static readonly Brush Dim = new SolidColorBrush(Color.FromArgb(0x80, 255, 255, 255));
        private static readonly Brush Secondary = new SolidColorBrush(Color.FromRgb(0xB4, 0xB8, 0xC2));
        private static readonly Brush TileBg = new SolidColorBrush(Color.FromRgb(0x1B, 0x1D, 0x25));
        private static FontFamily Font(string key) => Application.Current.TryFindResource(key) as FontFamily ?? new FontFamily("Segoe UI");
        private static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        private const double Left = 172;

        private readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        private readonly StackPanel content = new StackPanel();
        private readonly Grid header = new Grid { VerticalAlignment = VerticalAlignment.Top, Height = 200 };
        private readonly TextBlock title;
        private readonly TextBlock iconGlyph;
        private readonly StackPanel tabRow = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly TextBox search;
        private readonly List<Button> tabs = new List<Button>();
        private Mode mode = Mode.Store;
        private int tab;
        private int loadVersion;
        private Button heroButton;

        private readonly Border strip;
        private readonly TextBlock stripText;
        private readonly Border stripBar;
        private readonly Dictionary<string, string> tracked = new Dictionary<string, string>();
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };

        private readonly Grid page = new Grid { Visibility = Visibility.Collapsed };
        private readonly Image pageHero = new Image { Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top };
        private readonly Image pageLogo = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 560, MaxHeight = 190 };
        private readonly TextBlock pageName, pageDesc, pageHint, pageProgressText;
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
      <Setter TargetName='Root' Property='RenderTransform'><Setter.Value><ScaleTransform ScaleX='1.03' ScaleY='1.03'/></Setter.Value></Setter>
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
            return new Button { Content = content, Template = focusTemplate, Tag = new CornerRadius(ringRadius), Background = Brushes.Transparent, BorderThickness = new Thickness(0), FocusVisualStyle = null, Padding = new Thickness(0) };
        }

        private static string Art(string id, string file) => $"https://cdn.cloudflare.steamstatic.com/steam/apps/{id}/{file}";
        private static string HeaderArt(string id) => Art(id, "header.jpg");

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
                if (fallback != null) Load(img, fallback, null, decode, failed);
                else failed?.Invoke();
            }
        }

        private static string[] StoreTabs = { "Новое", "Скидки", "Каталог" };
        private static string[] LibraryTabs = { "Установлено", "Ваша коллекция", "Лаунчеры" };

        // ---------- constructor ----------
        public NexusStore()
        {
            Background = PageBg;
            KeyboardNavigation.SetDirectionalNavigation(content, KeyboardNavigationMode.Contained);
            scroll.Content = content;
            Children.Add(scroll);

            // header (fixed): icon box, title, tabs, right icons - like the PlayStation Store header
            header.Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromRgb(0x0C, 0x0D, 0x12), 0), new GradientStop(Color.FromArgb(0xE6, 0x0C, 0x0D, 0x12), 0.7), new GradientStop(Color.FromArgb(0, 0x0C, 0x0D, 0x12), 1) }, 90);
            var box = new Border { Width = 80, Height = 80, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromRgb(0x15, 0x17, 0x1D)), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(48, 48, 0, 0) };
            iconGlyph = new TextBlock { Text = "", FontFamily = Icons, FontSize = 38, Foreground = new SolidColorBrush(Color.FromRgb(0x4D, 0x9B, 0xFF)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            box.Child = iconGlyph;
            title = T("Магазин Nexus", 32, "FontNotoLight");
            title.HorizontalAlignment = HorizontalAlignment.Left;
            title.VerticalAlignment = VerticalAlignment.Top;
            title.Margin = new Thickness(Left, 64, 0, 0);
            tabRow.HorizontalAlignment = HorizontalAlignment.Left;
            tabRow.VerticalAlignment = VerticalAlignment.Top;
            tabRow.Margin = new Thickness(Left - 22, 112, 0, 0);
            header.Children.Add(tabRow);

            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 108, Left - 20, 0) };
            search = new TextBox
            {
                Width = 0, Height = 56, FontSize = 22, FontFamily = Font("FontNoto"), Foreground = Brushes.White, CaretBrush = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), BorderThickness = new Thickness(0),
                Padding = new Thickness(18, 12, 18, 8), VerticalContentAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed
            };
            search.Resources.Add(typeof(Border), new Style(typeof(Border)) { Setters = { new Setter(Border.CornerRadiusProperty, new CornerRadius(28)) } });
            search.KeyDown += async (_, e) =>
            {
                if (e.Key == Key.Enter && search.Text.Trim().Length > 1)
                {
                    e.Handled = true;
                    await ShowSearchAsync(search.Text.Trim());
                }
            };
            right.Children.Add(new Border { Child = search, Margin = new Thickness(0, 0, 18, 0) });
            right.Children.Add(HeaderIcon("", ToggleSearch));
            right.Children.Add(HeaderIcon("", () => SetMode(mode == Mode.Store ? Mode.Library : Mode.Store)));
            header.Children.Add(right);
            Children.Add(header);

            // downloads strip
            stripText = T("", 21, "FontNoto");
            stripBar = new Border { Height = 4, Width = 0, CornerRadius = new CornerRadius(2), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
            var barHost = new Border { Width = 340, Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), Child = stripBar, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(22, 0, 0, 0) };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = "", FontFamily = Icons, FontSize = 24, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) });
            sp.Children.Add(stripText);
            sp.Children.Add(barHost);
            strip = new Border { Child = sp, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(Left, 0, 0, 30), Padding = new Thickness(22, 14, 26, 14), CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x24, 0x26, 0x2C)) };
            Children.Add(strip);

            // product page
            pageName = T("", 44, "FontNotoLight");
            pageName.Visibility = Visibility.Collapsed;
            pageDesc = T("", 22, "FontNotoLight", new SolidColorBrush(Color.FromRgb(0xE4, 0xE7, 0xF0)));
            pageDesc.TextWrapping = TextWrapping.Wrap;
            pageDesc.TextTrimming = TextTrimming.None;
            pageDesc.MaxHeight = 140;
            pageHint = T("", 19, "FontNotoLight", Secondary);
            pageHint.TextWrapping = TextWrapping.Wrap;
            pageProgressText = T("", 20, "FontNoto");
            pageBar = new Border { Height = 5, Width = 0, CornerRadius = new CornerRadius(2.5), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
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
            RebuildTabs();
        }

        private Button HeaderIcon(string glyph, Action click)
        {
            var b = Focusable(new Border { Width = 56, Height = 56, Background = Brushes.Transparent, Child = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 30, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }, 28);
            b.Margin = new Thickness(26, 0, 0, 0);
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
            search.Width = 460;
            Dispatcher.BeginInvoke(new Action(() => search.Focus()), DispatcherPriority.Input);
        }

        private void RebuildTabs()
        {
            tabRow.Children.Clear();
            tabs.Clear();
            var names = mode == Mode.Store ? StoreTabs : LibraryTabs;
            for (int i = 0; i < names.Length; i++)
            {
                var idx = i;
                var label = T(names[i], 30, "FontNotoLight", i == 0 ? Brushes.White : Dim);
                var holder = new Border { Padding = new Thickness(22, 9, 22, 11), Child = label };
                var b = Focusable(holder, 6);
                b.Click += (_, __) => ShowTab(idx);
                tabs.Add(b);
                tabRow.Children.Add(b);
            }
        }

        private void SetActiveTab(int index)
        {
            tab = index;
            for (int i = 0; i < tabs.Count; i++)
            {
                var tb = (TextBlock)((Border)tabs[i].Content).Child;
                tb.Foreground = i == index ? Brushes.White : Dim;
            }
        }

        private void SetMode(Mode m)
        {
            mode = m;
            title.Text = m == Mode.Store ? "Магазин Nexus" : "Игровая библиотека";
            iconGlyph.Text = m == Mode.Store ? "" : "";
            iconGlyph.Foreground = m == Mode.Store ? new SolidColorBrush(Color.FromRgb(0x4D, 0x9B, 0xFF)) : Brushes.White;
            RebuildTabs();
            ShowTab(0);
        }

        // ---------- open / close / back ----------
        public void Open(bool library = false)
        {
            var wasHidden = Visibility != Visibility.Visible;
            Visibility = Visibility.Visible;
            if (library != (mode == Mode.Library) || content.Children.Count == 0)
            {
                SetMode(library ? Mode.Library : Mode.Store);
            }
            else
            {
                FocusFirst();
            }

            if (wasHidden)
            {
                // same feel as switching tabs: fade in with a short slide
                var slide = new TranslateTransform(0, 28);
                RenderTransform = slide;
                BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
                slide.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(28, 0, TimeSpan.FromMilliseconds(360)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
            }
        }

        public void Close(Action done = null)
        {
            page.Visibility = Visibility.Collapsed;
            var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(160));
            fade.Completed += (_, __) =>
            {
                BeginAnimation(OpacityProperty, null);
                Visibility = Visibility.Collapsed;
                done?.Invoke();
            };
            BeginAnimation(OpacityProperty, fade);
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
                var first = heroButton != null && heroButton.IsVisible ? heroButton : Descendants<Button>(content).FirstOrDefault(b => b.DataContext != null);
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
            content.Children.Add(Spacer(250));
            var loading = T("Загрузка…", 26, "FontNotoLight", Secondary);
            loading.Margin = new Thickness(Left, 40, 0, 0);
            content.Children.Add(loading);
            if (mode == Mode.Store)
            {
                switch (index)
                {
                    case 0: await BuildLatestAsync(my); break;
                    case 1: await BuildDealsAsync(my); break;
                    default: await BuildBrowseAsync(my); break;
                }
            }
            else
            {
                switch (index)
                {
                    case 0: BuildLibrary(true); break;
                    case 1: BuildLibrary(false); break;
                    default: BuildLaunchers(); break;
                }
            }
        }

        private static FrameworkElement Spacer(double h) => new Border { Height = h };

        private TextBlock Message(string text)
        {
            var m = T(text, 26, "FontNotoLight", Secondary);
            m.Margin = new Thickness(Left, 40, 0, 0);
            return m;
        }

        // ---------- tiles ----------
        private static Size TileSize(Shape s)
        {
            switch (s)
            {
                case Shape.Must: return new Size(236, 133);
                case Shape.Hot: return new Size(504, 284);
                case Shape.Big: return new Size(504, 504);
                default: return new Size(296, 296);
            }
        }

        private Button MakeTile(StoreItem it, Shape shape)
        {
            var size = TileSize(shape);
            bool square = shape == Shape.Big || shape == Shape.Grid;
            var img = new Image { Width = size.Width, Height = size.Height, Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            // portrait art for squares, 616x353 capsule for wide tiles (the 460px header was upscaled and looked soft)
            Load(img, square ? Art(it.Id, "library_600x900.jpg") : Art(it.Id, "capsule_616x353.jpg"), it.Header);
            if (square) { img.Tag = null; }
            var cell = new Grid { Width = size.Width, Height = size.Height, Background = TileBg, ClipToBounds = true };
            cell.Children.Add(img);

            if (it.Discount > 0)
            {
                // discount only as a small tag (no prices on cards)
                cell.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xC4, 0x00)), CornerRadius = new CornerRadius(3), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Child = T("-" + it.Discount + "%", 16, "FontNotoSemiBold", Brushes.Black) });
            }

            var state = SteamInstaller.GetState(it.Id);
            if (state.Kind != InstallKind.NotInstalled)
            {
                var text = state.Kind == InstallKind.Installed ? "В библиотеке" : state.Kind == InstallKind.UpdateAvailable ? "Обновление" : "Загрузка";
                cell.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x10, 0x12, 0x18)), CornerRadius = new CornerRadius(4), Padding = new Thickness(9, 3, 9, 4), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = T(text, 15, "FontNotoSemiBold") });
            }

            var tile = Focusable(cell, 4);
            tile.DataContext = it;
            tile.Margin = new Thickness(0, 0, shape == Shape.Grid ? 24 : 32, shape == Shape.Grid ? 24 : 0);
            tile.GotKeyboardFocus += (_, __) => tile.BringIntoView(new Rect(-30, -30, size.Width + 60, size.Height + 60));
            tile.Click += (_, __) => OpenPage(it);
            return tile;
        }

        private FrameworkElement Row(string caption, IEnumerable<StoreItem> items, Shape shape)
        {
            var list = items.ToList();
            var box = new StackPanel { Margin = new Thickness(Left, 0, 0, 56) };
            var cap = T(caption, 24, "FontNotoLight", Secondary);
            cap.Margin = new Thickness(0, 0, 0, 18);
            box.Children.Add(cap);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var it in list) row.Children.Add(MakeTile(it, shape));
            box.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = row, Focusable = false, Padding = new Thickness(0, 8, 0, 8) });
            return box;
        }

        private FrameworkElement GridOf(IEnumerable<StoreItem> items, string caption)
        {
            var box = new StackPanel { Margin = new Thickness(Left, 0, Left, 80) };
            var cap = T(caption, 24, "FontNotoLight", Secondary);
            cap.Margin = new Thickness(0, 0, 0, 18);
            box.Children.Add(cap);
            var wrap = new WrapPanel();
            foreach (var it in items) wrap.Children.Add(MakeTile(it, Shape.Grid));
            box.Children.Add(wrap);
            return box;
        }

        // ---------- store pages (AAA only) ----------
        private async Task<List<StoreItem>> Aaa(string kind, int take, int poolSize = 100)
        {
            var pool = await SteamStore.GetPoolAsync(kind, poolSize);
            return await AaaCatalog.FilterAsync(pool, take);
        }

        private async Task BuildLatestAsync(int my)
        {
            var newsTask = Aaa("new", 12, 40);
            var soonTask = Aaa("soon", 8, 40);
            var top = await Aaa("top", 40);
            if (my != loadVersion) return;
            content.Children.Clear();
            if (top.Count == 0)
            {
                content.Children.Add(Spacer(250));
                content.Children.Add(Message("Каталог недоступен. Проверь подключение к интернету."));
                return;
            }

            // show what is ready right away, add the other rows as they arrive
            content.Children.Add(Hero(top[0]));
            content.Children.Add(Row("Главное", top.Skip(1).Take(7), Shape.Must));
            content.Children.Add(Row("Что сейчас в тренде", top.Skip(8).Take(8), Shape.Hot));
            FocusFirst();

            var owned = (LibraryProvider?.Invoke() ?? new List<LibraryEntry>()).Select(e => e.SteamId).Where(i => !string.IsNullOrEmpty(i)).ToList();
            var recTask = Recommender.RecommendAsync(owned, top, 10);

            var newsList = await newsTask;
            if (my != loadVersion) return;
            if (newsList.Count > 0) content.Children.Add(Row("Новые релизы", newsList, Shape.Hot));
            var recs = await recTask;
            if (my != loadVersion) return;
            if (recs.Count >= 4)
            {
                // the best pick for this user becomes the hero, the rest go to the "recommended" row
                content.Children.RemoveAt(0);
                content.Children.Insert(0, Hero(recs[0]));
                content.Children.Insert(1, Row("Рекомендуем тебе", recs.Skip(1), Shape.Hot));
                FocusFirst();
            }
            var soonList = await soonTask;
            if (my != loadVersion) return;
            var comingSoon = soonList.Count >= 2 ? soonList : top.Skip(16).Take(8).ToList();
            if (comingSoon.Count > 0) content.Children.Add(Row(soonList.Count >= 2 ? "Скоро выйдут" : "Ещё в каталоге", comingSoon, Shape.Big));
        }

        private FrameworkElement Hero(StoreItem item)
        {
            var host = new Grid { Height = 760 };
            var art = new Image { Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top };
            art.Stretch = Stretch.Uniform;
            art.HorizontalAlignment = HorizontalAlignment.Stretch;
            RenderOptions.SetBitmapScalingMode(art, BitmapScalingMode.HighQuality);
            Load(art, Art(item.Id, "library_hero.jpg"), item.Header);
            host.Children.Add(art);
            host.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0xB8, 0x0C, 0x0D, 0x12), 0), new GradientStop(Color.FromArgb(0x30, 0x0C, 0x0D, 0x12), 0.45), new GradientStop(Color.FromArgb(0, 0x0C, 0x0D, 0x12), 0.8) }, new Point(0, 0.5), new Point(1, 0.5)) });
            host.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0, 0x0C, 0x0D, 0x12), 0.38), new GradientStop(Color.FromRgb(0x0C, 0x0D, 0x12), 0.78) }, new Point(0.5, 0), new Point(0.5, 1)) });
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(Left, 0, 0, 60), Width = 760 };
            var logo = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 520, MaxHeight = 170 };
            Load(logo, Art(item.Id, "logo.png"), null);
            info.Children.Add(logo);
            var name = T(item.Name, 28, "FontNotoLight");
            name.Margin = new Thickness(2, 14, 0, 0);
            info.Children.Add(name);
            var label = new TextBlock { Text = "Подробнее", FontSize = 24, FontFamily = Font("FontNotoSemiBold"), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var pill = Focusable(new Border { Width = 236, Height = 64, CornerRadius = new CornerRadius(32), Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), BorderBrush = new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255)), BorderThickness = new Thickness(1.5), Child = label }, 36);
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
            var deals = await Aaa("deals", 40);
            if (my != loadVersion) return;
            content.Children.Clear();
            content.Children.Add(Spacer(250));
            if (deals.Count == 0)
            {
                content.Children.Add(Message("Сейчас скидок на крупные игры нет."));
                return;
            }

            content.Children.Add(Row("Игры недели", deals.Take(3), Shape.Hot));
            content.Children.Add(GridOf(deals.Skip(3), "Все скидки"));
            FocusFirst();
        }

        private async Task BuildBrowseAsync(int my)
        {
            var top = await Aaa("top", 60);
            if (my != loadVersion) return;
            content.Children.Clear();
            content.Children.Add(Spacer(250));
            content.Children.Add(SortBar("Все игры", "Сортировка: хиты продаж"));
            content.Children.Add(top.Count == 0 ? (UIElement)Message("Каталог недоступен.") : GridOf(top, string.Empty));
            FocusFirst();
        }

        private async Task ShowSearchAsync(string term)
        {
            var my = ++loadVersion;
            if (mode != Mode.Store) { mode = Mode.Store; title.Text = "Магазин Nexus"; iconGlyph.Text = ""; RebuildTabs(); }
            SetActiveTab(2);
            content.Children.Clear();
            heroButton = null;
            scroll.ScrollToTop();
            content.Children.Add(Spacer(250));
            content.Children.Add(SortBar("Результаты поиска: " + term, string.Empty));
            var items = await SteamStore.SearchAsync(term);
            if (my != loadVersion) return;
            items = items.Where(i => !string.IsNullOrEmpty(i.Id)).ToList();
            content.Children.Add(items.Count == 0 ? (UIElement)Message("Ничего не найдено.") : GridOf(items, string.Empty));
            FocusFirst();
        }

        private FrameworkElement SortBar(string left, string right)
        {
            var g = new Grid { Margin = new Thickness(Left, 0, Left, 18) };
            g.Children.Add(T(left, 24, "FontNotoLight", Secondary));
            var r = T(right, 24, "FontNotoLight", Secondary);
            r.HorizontalAlignment = HorizontalAlignment.Right;
            g.Children.Add(r);
            return g;
        }

        // ---------- library (like the PS5 Game Library) ----------
        private void BuildLibrary(bool installedOnly)
        {
            content.Children.Clear();
            content.Children.Add(Spacer(250));
            var all = LibraryProvider?.Invoke() ?? new List<LibraryEntry>();
            var items = (installedOnly ? all.Where(a => a.Installed || a.Installing) : all).OrderBy(a => a.Name).ToList();
            var bar = new Grid { Margin = new Thickness(Left, 0, Left, 18) };
            bar.Children.Add(T(installedOnly ? $"Установлено: {items.Count}" : $"Игр в коллекции: {items.Count}", 24, "FontNotoLight", Secondary));
            var sort = T("Сортировка: по названию", 24, "FontNotoLight", Secondary);
            sort.HorizontalAlignment = HorizontalAlignment.Right;
            bar.Children.Add(sort);
            content.Children.Add(bar);
            if (items.Count == 0)
            {
                content.Children.Add(Message(installedOnly ? "Установленных игр пока нет." : "Коллекция пуста. Подключи лаунчеры на вкладке «Лаунчеры»."));
                return;
            }

            var wrap = new WrapPanel { Margin = new Thickness(Left, 0, Left, 80) };
            foreach (var e in items) wrap.Children.Add(LibraryTile(e));
            content.Children.Add(wrap);
            FocusFirst();
        }

        private Button LibraryTile(LibraryEntry e)
        {
            var img = new Image { Width = 296, Height = 296, Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var steam = !string.IsNullOrEmpty(e.SteamId);
            if (!string.IsNullOrEmpty(e.CoverPath) && System.IO.File.Exists(e.CoverPath)) Load(img, new Uri(e.CoverPath).AbsoluteUri, steam ? Art(e.SteamId, "library_600x900.jpg") : null);
            else if (steam) Load(img, Art(e.SteamId, "library_600x900.jpg"), HeaderArt(e.SteamId));
            var cell = new Grid { Width = 296, Height = 296, Background = TileBg, ClipToBounds = true };
            cell.Children.Add(img);
            cell.Children.Add(new Border { VerticalAlignment = VerticalAlignment.Bottom, Height = 90, Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xEE, 0, 0, 0), 90), IsHitTestVisible = false });
            var sub = steam ? SteamInstaller.GetState(e.SteamId) : null;
            var status = e.Installed ? string.Empty : (sub != null && sub.Kind == InstallKind.Downloading) ? "Загружается " + (int)(sub.Progress * 100) + "%" : e.Installing ? "Устанавливается" : "Не установлена";
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 0, 14, 12) };
            info.Children.Add(T(e.Source ?? string.Empty, 15, "FontNotoSemiBold", Secondary));
            info.Children.Add(T(e.Name, 19, "FontNoto"));
            if (status.Length > 0) info.Children.Add(T(status, 15, "FontNotoLight", new SolidColorBrush(Color.FromRgb(0xFF, 0xC4, 0x00))));
            cell.Children.Add(info);
            if (sub != null && sub.Kind == InstallKind.UpdateAvailable)
            {
                cell.Children.Add(new TextBlock { Text = "", FontFamily = Icons, FontSize = 24, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 12, 0) });
            }

            var tile = Focusable(cell, 4);
            tile.DataContext = e;
            tile.Margin = new Thickness(0, 0, 24, 24);
            tile.GotKeyboardFocus += (_, __) => tile.BringIntoView(new Rect(-30, -30, 356, 356));
            tile.Click += (_, __) =>
            {
                if (e.Installed) PlayLibraryRequested?.Invoke(e.Key);
                else if (steam) { tracked[e.SteamId] = e.Name; Task.Run(() => SteamInstaller.Install(e.SteamId)); }
                else InstallLibraryRequested?.Invoke(e.Key);
            };
            return tile;
        }

        // ---------- launchers (GeForce NOW-like "connected accounts") ----------
        private void BuildLaunchers()
        {
            content.Children.Clear();
            content.Children.Add(Spacer(250));
            var cap = T("Подключённые лаунчеры", 24, "FontNotoLight", Secondary);
            cap.Margin = new Thickness(Left, 0, 0, 18);
            content.Children.Add(cap);
            var list = LaunchersProvider?.Invoke() ?? new List<LauncherInfo>();
            var wrap = new WrapPanel { Margin = new Thickness(Left, 0, Left, 60) };
            foreach (var l in list)
            {
                var connected = l.Games > 0;
                var st = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
                st.Children.Add(T(l.Name, 28, "FontNotoSemiBold"));
                st.Children.Add(new TextBlock { Text = connected ? $"Подключён · {l.Games} игр, установлено {l.Installed}" : "Не подключён: игр не найдено", FontSize = 19, FontFamily = Font("FontNotoLight"), Foreground = connected ? new SolidColorBrush(Color.FromRgb(0x6C, 0xE0, 0x8A)) : Secondary, Margin = new Thickness(0, 8, 0, 14), TextWrapping = TextWrapping.Wrap });
                var refresh = T("Обновить библиотеку", 20, "FontNotoSemiBold");
                refresh.HorizontalAlignment = HorizontalAlignment.Left;
                st.Children.Add(refresh);
                var card = Focusable(new Border { Width = 504, Height = 170, CornerRadius = new CornerRadius(10), Background = TileBg, Child = st }, 12);
                card.Margin = new Thickness(0, 0, 32, 32);
                var info = l;
                card.Click += (_, __) => info.Refresh?.Invoke();
                card.DataContext = info;
                wrap.Children.Add(card);
            }

            content.Children.Add(wrap);
            if (list.Count == 0) content.Children.Add(Message("Лаунчеры не найдены."));
            FocusFirst();
        }

        // ---------- product page ----------
        private void BuildPage()
        {
            page.Background = PageBg;
            page.Children.Add(pageHero);
            page.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0xF0, 0x0C, 0x0D, 0x12), 0), new GradientStop(Color.FromArgb(0x66, 0x0C, 0x0D, 0x12), 0.6), new GradientStop(Color.FromArgb(0, 0x0C, 0x0D, 0x12), 1) }, new Point(0, 0.5), new Point(1, 0.5)) });
            page.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0, 0x0C, 0x0D, 0x12), 0.5), new GradientStop(Color.FromRgb(0x0C, 0x0D, 0x12), 1) }, new Point(0.5, 0), new Point(0.5, 1)) });

            pageMainText = T("", 24, "FontNotoSemiBold", new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)));
            pageMainText.HorizontalAlignment = HorizontalAlignment.Center;
            pageMainText.VerticalAlignment = VerticalAlignment.Center;
            pageMain = Focusable(new Border { Width = 320, Height = 68, CornerRadius = new CornerRadius(34), Background = Brushes.White, Child = pageMainText }, 38);
            pageMain.Click += (_, __) => OnMainClicked();
            var moreGlyph = new TextBlock { Text = "", FontFamily = Icons, FontSize = 26, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            pageMore = Focusable(new Border { Width = 68, Height = 68, CornerRadius = new CornerRadius(34), Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), Child = moreGlyph }, 38);
            pageMore.Margin = new Thickness(14, 0, 0, 0);
            pageMore.ToolTip = "Открыть в магазине Steam (браузер)";
            pageMore.Click += (_, __) =>
            {
                if (current != null)
                {
                    try { System.Diagnostics.Process.Start("https://store.steampowered.com/app/" + current.Id); } catch { }
                }
            };

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 26, 0, 0) };
            buttons.Children.Add(pageMain);
            buttons.Children.Add(pageMore);
            var barHost = new Border { Height = 5, Width = 400, CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), Child = pageBar, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 20, 0, 0) };
            var info = new StackPanel { Margin = new Thickness(Left, 0, 0, 80), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Width = 900 };
            info.Children.Add(pageLogo);
            info.Children.Add(pageName);
            info.Children.Add(pageTags);
            pageDesc.Margin = new Thickness(0, 16, 0, 0);
            info.Children.Add(pageDesc);
            info.Children.Add(buttons);
            info.Children.Add(barHost);
            pageProgressText.Margin = new Thickness(0, 10, 0, 0);
            info.Children.Add(pageProgressText);
            pageHint.Margin = new Thickness(0, 8, 0, 0);
            info.Children.Add(pageHint);
            page.Children.Add(info);
            Children.Add(page);
        }

        private async void OpenPage(StoreItem item)
        {
            current = item;
            requestedAt = DateTime.MinValue;
            pageName.Text = item.Name;
            pageDesc.Text = "Загрузка описания…";
            pageHint.Text = string.Empty;
            pageProgressText.Text = string.Empty;
            pageBar.Width = 0;
            pageTags.Children.Clear();
            pageLogo.Source = null;
            pageName.Visibility = Visibility.Collapsed;
            Load(pageHero, Art(item.Id, "library_hero.jpg"), item.Header);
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
                    pageBar.Width = 400 * state.Progress;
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
