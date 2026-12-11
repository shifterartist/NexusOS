using Playnite.Input;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Events;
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
        public Func<System.Threading.Tasks.Task> Connect;
    }

    /// <summary>
    /// Nexus OS store and game library laid out like the PS5 PlayStation Store / Game Library
    /// (header icon box + title + tabs, square art tiles, captions above rows, no prices on cards).
    /// Store: only big-budget (AAA) games from Steam. Library: games from every connected launcher,
    /// installed or just owned. Downloads and updates run inside the app (SteamInstaller).
    /// </summary>
    internal static class ScrollAnim
    {
        // Critically damped spring per axis: retargeting while a key is held keeps the velocity, so there is no restart jerk.
        private class Axis { public double Pos, Vel, Target; public bool Active; }
        private class State { public Axis V = new Axis(), H = new Axis(); public bool Hooked; }
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer, State> states = new System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer, State>();
        private static readonly List<WeakReference> running = new List<WeakReference>();
        private static bool hooked;
        private static DateTime last;
        private const double Smooth = 0.17;   // seconds; ~300 ms to settle

        public static double CurrentV(ScrollViewer sv) { var st = states.GetOrCreateValue(sv); return st.V.Active ? st.V.Pos : sv.VerticalOffset; }
        public static double CurrentH(ScrollViewer sv) { var st = states.GetOrCreateValue(sv); return st.H.Active ? st.H.Pos : sv.HorizontalOffset; }

        public static void Vertical(ScrollViewer sv, double to) => Go(sv, true, to);
        public static void Horizontal(ScrollViewer sv, double to) => Go(sv, false, to);

        public static void Top(ScrollViewer sv)
        {
            var st = states.GetOrCreateValue(sv);
            st.V.Active = false; st.H.Active = false;
            sv.ScrollToTop();
        }

        private static void Go(ScrollViewer sv, bool vertical, double to)
        {
            var st = states.GetOrCreateValue(sv);
            var ax = vertical ? st.V : st.H;
            if (!ax.Active)
            {
                ax.Pos = vertical ? sv.VerticalOffset : sv.HorizontalOffset;
                ax.Vel = 0;
            }

            ax.Target = to;
            ax.Active = true;
            if (!st.Hooked)
            {
                st.Hooked = true;
                running.Add(new WeakReference(sv));
            }

            if (!hooked)
            {
                hooked = true;
                last = DateTime.UtcNow;
                System.Windows.Media.CompositionTarget.Rendering += Tick;
            }
        }

        private static void Step(Axis ax, double dt)
        {
            var omega = 2.0 / Smooth;
            var x = omega * dt;
            var exp = 1.0 / (1.0 + x + 0.48 * x * x + 0.235 * x * x * x);
            var change = ax.Pos - ax.Target;
            var temp = (ax.Vel + omega * change) * dt;
            ax.Vel = (ax.Vel - omega * temp) * exp;
            ax.Pos = ax.Target + (change + temp) * exp;
            if (Math.Abs(ax.Pos - ax.Target) < 0.4 && Math.Abs(ax.Vel) < 8) { ax.Pos = ax.Target; ax.Vel = 0; ax.Active = false; }
        }

        private static void Tick(object sender, EventArgs e)
        {
            var now = DateTime.UtcNow;
            var dt = Math.Min(0.05, Math.Max(0.001, (now - last).TotalSeconds));
            last = now;
            for (int i = running.Count - 1; i >= 0; i--)
            {
                var sv = running[i].Target as ScrollViewer;
                State st;
                if (sv == null || !states.TryGetValue(sv, out st)) { running.RemoveAt(i); continue; }
                if (st.V.Active) { Step(st.V, dt); sv.ScrollToVerticalOffset(st.V.Pos); }
                if (st.H.Active) { Step(st.H, dt); sv.ScrollToHorizontalOffset(st.H.Pos); }
                if (!st.V.Active && !st.H.Active) { st.Hooked = false; running.RemoveAt(i); }
            }

            if (running.Count == 0) { System.Windows.Media.CompositionTarget.Rendering -= Tick; hooked = false; }
        }
    }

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
        private static FontFamily Icons => Font("FontMaterial");
        private const double Left = 172;

        private readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        private readonly StackPanel content = new StackPanel();
        private readonly Grid header = new Grid { VerticalAlignment = VerticalAlignment.Top, Height = 220 };
        private readonly TextBlock title;
        private readonly TextBlock iconGlyph;
        private readonly StackPanel tabRow = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly TextBox search;
        private readonly List<Button> tabs = new List<Button>();
        private readonly Grid tabHost = new Grid();
        private readonly Border tabIndicator = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(24), Height = 48, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Width = 0, IsHitTestVisible = false };
        private readonly DispatcherTimer tabTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        private int pendingTab = -1;
        private bool suppressFocus;
        private TextBlock libraryLabel;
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
  <Grid x:Name='Root'>
    <ContentPresenter/>
    <Border x:Name='Ring' CornerRadius='{Binding Tag, RelativeSource={RelativeSource TemplatedParent}}' BorderThickness='2' BorderBrush='#B3FFFFFF' Opacity='0' Margin='-6' IsHitTestVisible='False' RenderTransformOrigin='0.5,0.5'>
      <Border.RenderTransform><ScaleTransform ScaleX='0.96' ScaleY='0.96'/></Border.RenderTransform>
    </Border>
  </Grid>
  <ControlTemplate.Triggers>
    <Trigger Property='IsFocused' Value='True'>
      <Trigger.EnterActions>
        <BeginStoryboard><Storyboard>
          <DoubleAnimation Storyboard.TargetName='Ring' Storyboard.TargetProperty='Opacity' To='1' Duration='0:0:0.16'/>
          <DoubleAnimation Storyboard.TargetName='Ring' Storyboard.TargetProperty='(UIElement.RenderTransform).(ScaleTransform.ScaleX)' To='1' Duration='0:0:0.22'><DoubleAnimation.EasingFunction><ExponentialEase Exponent='5' EasingMode='EaseOut'/></DoubleAnimation.EasingFunction></DoubleAnimation>
          <DoubleAnimation Storyboard.TargetName='Ring' Storyboard.TargetProperty='(UIElement.RenderTransform).(ScaleTransform.ScaleY)' To='1' Duration='0:0:0.22'><DoubleAnimation.EasingFunction><ExponentialEase Exponent='5' EasingMode='EaseOut'/></DoubleAnimation.EasingFunction></DoubleAnimation>
        </Storyboard></BeginStoryboard>
      </Trigger.EnterActions>
      <Trigger.ExitActions>
        <BeginStoryboard><Storyboard>
          <DoubleAnimation Storyboard.TargetName='Ring' Storyboard.TargetProperty='Opacity' To='0' Duration='0:0:0.1'/>
          <DoubleAnimation Storyboard.TargetName='Ring' Storyboard.TargetProperty='(UIElement.RenderTransform).(ScaleTransform.ScaleX)' To='0.96' Duration='0:0:0.1'/>
          <DoubleAnimation Storyboard.TargetName='Ring' Storyboard.TargetProperty='(UIElement.RenderTransform).(ScaleTransform.ScaleY)' To='0.96' Duration='0:0:0.1'/>
        </Storyboard></BeginStoryboard>
      </Trigger.ExitActions>
    </Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>";

        private static ControlTemplate focusTemplate;

        private static Button Focusable(UIElement content, double ringRadius)
        {
            focusTemplate = focusTemplate ?? (ControlTemplate)XamlReader.Parse(FocusTemplate);
            var btn = new Button { Content = content, Template = focusTemplate, Tag = new CornerRadius(ringRadius + 6), Background = Brushes.Transparent, BorderThickness = new Thickness(0), FocusVisualStyle = null, Padding = new Thickness(0) };
            // own animated scrolling instead of the framework's instant jump
            btn.RequestBringIntoView += (_, e) => { e.Handled = true; SmoothReveal(btn); };
            btn.GotKeyboardFocus += (_, e) =>
            {
                if (e.OldFocus is Button) Playnite.FullscreenApp.FullscreenApplication.PlayNavigateSound();
                SmoothReveal(btn);
            };
            btn.MouseEnter += (_, __) => { if (!(Keyboard.FocusedElement is TextBox) && btn.IsVisible) btn.Focus(); };
            return btn;
        }

        private static string Art(string id, string file) => $"https://cdn.cloudflare.steamstatic.com/steam/apps/{id}/{file}";
        private static string HeaderArt(string id) => Art(id, "header.jpg");

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Image, System.Runtime.CompilerServices.StrongBox<double>> baseOpacity = new System.Runtime.CompilerServices.ConditionalWeakTable<Image, System.Runtime.CompilerServices.StrongBox<double>>();

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Image, object> loadToken = new System.Runtime.CompilerServices.ConditionalWeakTable<Image, object>();

        /// <summary>
        /// Picture into an Image: from the disk cache when present (no network), otherwise downloaded in the background;
        /// decoded off the UI thread at the tile's size, then faded in. A newer Load on the same Image wins.
        /// </summary>
        private static void Load(Image img, string url, string fallback, int decode = 0, Action failed = null)
        {
            if (string.IsNullOrEmpty(url))
            {
                if (fallback != null) Load(img, fallback, null, decode, failed);
                else failed?.Invoke();
                return;
            }

            var token = new object();
            loadToken.Remove(img);
            loadToken.Add(img, token);
            img.BeginAnimation(OpacityProperty, null);
            var cur = img.Opacity;
            System.Runtime.CompilerServices.StrongBox<double> box;
            if (cur >= 0.5) { baseOpacity.Remove(img); baseOpacity.Add(img, new System.Runtime.CompilerServices.StrongBox<double>(cur)); }
            var target = baseOpacity.TryGetValue(img, out box) ? box.Value : cur;
            if (decode <= 0 && !double.IsNaN(img.Width) && img.Width > 0) decode = (int)Math.Ceiling(img.Width * 1.5);
            var cached = ImgCache.IsCached(url);
            if (target >= 0.5 && !cached) img.Opacity = 0;
            var width = decode;
            Task.Run(async () =>
            {
                var path = await ImgCache.GetAsync(url);
                return path == null ? null : ImgCache.Decode(path, width);
            }).ContinueWith(t => img.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!loadToken.TryGetValue(img, out var now) || !ReferenceEquals(now, token)) return;
                var bmp = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
                if (bmp == null)
                {
                    if (target >= 0.5) img.Opacity = target;
                    if (fallback != null) Load(img, fallback, null, decode, failed);
                    else failed?.Invoke();
                    return;
                }

                img.Source = bmp;
                if (target >= 0.5)
                {
                    img.Opacity = target;
                    img.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(cached ? Math.Min(img.Opacity, 0.6) : 0, target, TimeSpan.FromMilliseconds(cached ? 160 : 420)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
                }
            }), System.Windows.Threading.DispatcherPriority.Background));
        }

        private static readonly string[][] GenreList =
        {
            new[] { Nx.T("Экшен", "Action"), "19" }, new[] { "RPG", "122" }, new[] { Nx.T("Шутер", "Shooter"), "1774" }, new[] { Nx.T("Хоррор", "Horror"), "1667" },
            new[] { Nx.T("Гонки", "Racing"), "699" }, new[] { Nx.T("Спорт", "Sports"), "701" }, new[] { Nx.T("Симулятор", "Simulation"), "599" }, new[] { Nx.T("Платформер", "Platformer"), "1625" },
            new[] { Nx.T("Файтинг", "Fighting"), "1743" }, new[] { Nx.T("Приключения", "Adventure"), "21" }, new[] { Nx.T("Стратегия", "Strategy"), "9" }, new[] { Nx.T("Открытый мир", "Open World"), "1695" }
        };

        private class Collection
        {
            public string Name, ArtId;
            public string[] Ids;
        }

        private static readonly Collection[] Collections =
        {
            new Collection { Name = Nx.T("От Rockstar Games", "From Rockstar Games"), ArtId = "1174180", Ids = new[] { "1174180", "271590" } },
            new Collection { Name = Nx.T("Легенды PlayStation", "PlayStation Legends"), ArtId = "1593500", Ids = new[] { "1593500", "2322010", "1817070", "1817190", "2651280", "1151640", "2420110", "2215430", "1888930", "1259420", "1659420", "1649240" } },
            new Collection { Name = "Assassin's Creed", ArtId = "2208920", Ids = new[] { "2208920", "812140", "582160", "3159330" } },
            new Collection { Name = Nx.T("Души и сложные боссы", "Soulslikes & Tough Bosses"), ArtId = "1245620", Ids = new[] { "1245620", "814380", "374320", "1627720", "1888160", "2358720" } },
            new Collection { Name = Nx.T("Ужасы и выживание", "Horror & Survival"), ArtId = "2050650", Ids = new[] { "2050650", "883710", "1196590", "1693980", "239140", "534380" } },
            new Collection { Name = Nx.T("Лучшие RPG", "Best RPGs"), ArtId = "1086940", Ids = new[] { "1086940", "292030", "1091500", "1716740", "1328670", "489830", "377160" } }
        };

        private static readonly string[][] Features =
        {
            new[] { Nx.T("Одиночная игра", "Single-player"), "2" }, new[] { Nx.T("Мультиплеер", "Multiplayer"), "1" }, new[] { Nx.T("Кооператив", "Co-op"), "9" }, new[] { Nx.T("Поддержка геймпада", "Controller Support"), "28" }
        };

        private string catFeature;        // Steam category id, null = any
        private string catGenre;          // Steam tag id, null = all
        private int catCollection = -1;   // index into Collections, -1 = none

        private static void SmoothReveal(FrameworkElement el)
        {
            for (DependencyObject p = VisualTreeHelper.GetParent(el); p != null; p = VisualTreeHelper.GetParent(p))
            {
                var sv = p as ScrollViewer;
                var content = sv?.Content as FrameworkElement;
                if (content == null) continue;
                Rect r;
                try { r = el.TransformToAncestor(content).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight)); }
                catch { continue; }
                var pad = sv.Tag is Thickness t ? t : new Thickness(40, 24, 90, 24);
                if (sv.ScrollableHeight > 0)
                {
                    var off = ScrollAnim.CurrentV(sv);
                    var vh = sv.ViewportHeight;
                    var target = off;
                    if (r.Top < off + pad.Top) target = r.Top - pad.Top;
                    else if (r.Bottom > off + vh - pad.Bottom) target = r.Bottom - vh + pad.Bottom;
                    if (r.Bottom < vh - pad.Bottom) target = 0;   // fits on the first screen: show the page from its top
                    target = Math.Max(0, Math.Min(sv.ScrollableHeight, target));
                    if (Math.Abs(target - off) > 1) ScrollAnim.Vertical(sv, target);
                }

                if (sv.ScrollableWidth > 0)
                {
                    var off = ScrollAnim.CurrentH(sv);
                    var vw = sv.ViewportWidth;
                    var target = off;
                    if (r.Left < off + pad.Left) target = r.Left - pad.Left;
                    else if (r.Right > off + vw - pad.Right) target = r.Right - vw + pad.Right;
                    target = Math.Max(0, Math.Min(sv.ScrollableWidth, target));
                    if (Math.Abs(target - off) > 1) ScrollAnim.Horizontal(sv, target);
                }
            }
        }

        private static string[] StoreTabs = { Nx.T("Новое", "Latest"), Nx.T("Скидки", "Deals"), Nx.T("Каталог", "Browse") };
        private static string[] LibraryTabs = { Nx.T("Установлено", "Installed"), Nx.T("Ваша коллекция", "Your Collection"), Nx.T("Лаунчеры", "Launchers") };

        // ---------- constructor ----------
        public NexusStore()
        {
            Background = PageBg;
            KeyboardNavigation.SetDirectionalNavigation(content, KeyboardNavigationMode.Contained);
            scroll.Content = content;
            scroll.Tag = new Thickness(40, 250, 90, 150);
            Children.Add(scroll);

            // header (fixed): icon box, title, tabs, right icons - like the PlayStation Store header
            var bandBrush = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromRgb(0x0C, 0x0D, 0x12), 0), new GradientStop(Color.FromRgb(0x0C, 0x0D, 0x12), 0.78), new GradientStop(Color.FromArgb(0, 0x0C, 0x0D, 0x12), 1) }, new Point(0.5, 0), new Point(0.5, 1));
            header.Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0xB0, 0, 0, 0), 0), new GradientStop(Color.FromArgb(0x70, 0, 0, 0), 0.4), new GradientStop(Color.FromArgb(0x2A, 0, 0, 0), 0.75), new GradientStop(Color.FromArgb(0, 0, 0, 0), 1) }, new Point(0.5, 0), new Point(0.5, 1));
            var band = new Border { Background = bandBrush, Opacity = 0, IsHitTestVisible = false };
            header.Children.Add(band);
            scroll.ScrollChanged += (_, e) =>
            {
                var want = scroll.VerticalOffset > 30 ? 1.0 : 0.0;
                if (band.Opacity != want) band.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(want, TimeSpan.FromMilliseconds(220)));
            };
            var box = new Border { Width = 80, Height = 80, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromRgb(0x15, 0x17, 0x1D)), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(48, 48, 0, 0) };
            iconGlyph = new TextBlock { Text = "\uEA12", FontFamily = Icons, FontSize = 38, Foreground = new SolidColorBrush(Color.FromRgb(0x4D, 0x9B, 0xFF)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            box.Child = iconGlyph;
            title = T(Nx.T("Магазин Nexus", "Nexus Store"), 32, "FontNotoLight");
            title.HorizontalAlignment = HorizontalAlignment.Left;
            title.VerticalAlignment = VerticalAlignment.Top;
            title.Margin = new Thickness(Left, 64, 0, 0);
            // modern segmented tab bar: pill with a sliding highlight, LB / RB hints for the gamepad
            tabHost.Children.Add(tabIndicator);
            tabHost.Children.Add(tabRow);
            var barRow = new StackPanel { Orientation = Orientation.Horizontal };
            barRow.Children.Add(ShoulderHint("LB"));
            barRow.Children.Add(tabHost);
            barRow.Children.Add(ShoulderHint("RB"));
            header.Children.Add(new Border { CornerRadius = new CornerRadius(30), Background = new SolidColorBrush(Color.FromArgb(0x99, 0x16, 0x18, 0x1E)), Padding = new Thickness(8, 6, 8, 6), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Left, 106, 0, 0), Child = barRow });
            tabTimer.Tick += (_, __) =>
            {
                tabTimer.Stop();
                if (pendingTab >= 0 && pendingTab != tab && pendingTab < tabs.Count && tabs[pendingTab].IsKeyboardFocused) ShowTab(pendingTab, true);
            };

            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 109, Left, 0) };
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
            right.Children.Add(NavPill("\uE8B6", Nx.T("Поиск", "Search"), ToggleSearch, out _));
            right.Children.Add(NavPill("\uE02F", Nx.T("Библиотека", "Library"), () => SetMode(mode == Mode.Store ? Mode.Library : Mode.Store), out libraryLabel));
            header.Children.Add(right);
            Children.Add(header);

            // downloads strip
            stripText = T("", 21, "FontNoto");
            stripBar = new Border { Height = 4, Width = 0, CornerRadius = new CornerRadius(2), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
            var barHost = new Border { Width = 340, Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), Child = stripBar, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(22, 0, 0, 0) };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = "\uF090", FontFamily = Icons, FontSize = 24, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) });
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
            InputBindings.Add(new GameControllerInputBinding(new RelayCommand(() => StepTab(-1)), ControllerInput.LeftShoulder));
            InputBindings.Add(new GameControllerInputBinding(new RelayCommand(() => StepTab(1)), ControllerInput.RightShoulder));
            PreviewKeyDown += (_, e) =>
            {
                if (page.Visibility != Visibility.Visible && Keyboard.FocusedElement is Button fb)
                {
                    if (e.Key == Key.Up && IsInside(fb, content))
                    {
                        if (!fb.MoveFocus(new TraversalRequest(FocusNavigationDirection.Up)) && tabs.Count > tab) tabs[tab].Focus();
                        e.Handled = true;
                        return;
                    }

                    if (e.Key == Key.Down && tabs.Contains(fb))
                    {
                        tabTimer.Stop();
                        suppressFocus = false;
                        FocusFirst();
                        e.Handled = true;
                        return;
                    }
                }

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

        private static FrameworkElement ShoulderHint(string text)
        {
            return new Border { BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255)), BorderThickness = new Thickness(1.2), CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(6, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Child = T(text, 13, "FontNotoSemiBold", Dim) };
        }

        private Button NavPill(string glyph, string text, Action click, out TextBlock label)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 26, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            label = T(text, 20, "FontNotoSemiBold");
            label.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(label);
            var b = Focusable(new Border { Height = 54, CornerRadius = new CornerRadius(27), Padding = new Thickness(20, 0, 24, 0), Background = new SolidColorBrush(Color.FromArgb(0x99, 0x16, 0x18, 0x1E)), Child = row }, 27);
            b.Margin = new Thickness(16, 0, 0, 0);
            b.Click += (_, __) => click();
            return b;
        }

        private void RebuildTabs()
        {
            tabRow.Children.Clear();
            tabs.Clear();
            var names = mode == Mode.Store ? StoreTabs : LibraryTabs;
            for (int i = 0; i < names.Length; i++)
            {
                var idx = i;
                var label = T(names[i], 22, "FontNotoSemiBold", i == 0 ? Brushes.Black : TabIdle);
                var holder = new Border { Padding = new Thickness(26, 10, 26, 12), Child = label };
                var b = Focusable(holder, 24);
                b.Click += (_, __) => { suppressFocus = false; ShowTab(idx); };
                // moving the focus over a tab opens it after a short pause (hover with the mouse does not)
                b.GotKeyboardFocus += (_, __) =>
                {
                    if (b.IsMouseOver || idx == tab) return;
                    pendingTab = idx;
                    tabTimer.Stop();
                    tabTimer.Start();
                };
                tabs.Add(b);
                tabRow.Children.Add(b);
            }

            MoveIndicator(0, false);
        }

        private static readonly Brush TabIdle = new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255));

        private void SetActiveTab(int index)
        {
            tab = index;
            for (int i = 0; i < tabs.Count; i++)
            {
                var tb = (TextBlock)((Border)tabs[i].Content).Child;
                tb.Foreground = i == index ? Brushes.Black : TabIdle;
            }

            MoveIndicator(index, true);
        }

        private void MoveIndicator(int idx, bool animate)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (idx < 0 || idx >= tabs.Count) return;
                tabHost.UpdateLayout();
                var b = tabs[idx];
                if (b.ActualWidth <= 0) return;
                var x = b.TranslatePoint(new Point(0, 0), tabHost).X;
                var w = b.ActualWidth;
                var move = tabIndicator.RenderTransform as TranslateTransform;
                if (move == null || move.IsFrozen) { move = new TranslateTransform(); tabIndicator.RenderTransform = move; }
                if (!animate || tabIndicator.Width <= 0)
                {
                    move.BeginAnimation(TranslateTransform.XProperty, null);
                    tabIndicator.BeginAnimation(WidthProperty, null);
                    move.X = x;
                    tabIndicator.Width = w;
                    return;
                }

                // position moves on the render transform (no layout pass); only the pill width changes layout
                var ease = new System.Windows.Media.Animation.QuinticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
                move.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(x, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });
                tabIndicator.BeginAnimation(WidthProperty, new System.Windows.Media.Animation.DoubleAnimation(w, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });
            }), DispatcherPriority.Loaded);
        }

        private void StepTab(int delta)
        {
            if (page.Visibility == Visibility.Visible || !IsVisible || tabs.Count == 0) return;
            suppressFocus = false;
            ShowTab((tab + delta + tabs.Count) % tabs.Count);
        }

        private void SetMode(Mode m)
        {
            mode = m;
            title.Text = m == Mode.Store ? Nx.T("Магазин Nexus", "Nexus Store") : Nx.T("Игровая библиотека", "Game Library");
            if (libraryLabel != null) libraryLabel.Text = m == Mode.Store ? Nx.T("Библиотека", "Library") : Nx.T("Магазин", "Store");
            iconGlyph.Text = m == Mode.Store ? "\uEA12" : "\uE02F";
            iconGlyph.Foreground = m == Mode.Store ? new SolidColorBrush(Color.FromRgb(0x4D, 0x9B, 0xFF)) : Brushes.White;
            RebuildTabs();
            ShowTab(0);
        }

        private bool welcome;

        /// <summary>First start: Game Library → Launchers with a welcome text, so all stores get connected right away.</summary>
        public void OpenWelcome()
        {
            Open(true);
            welcome = true;
            ShowTab(2);
        }

        // ---------- open / close / back ----------
        public void Open(bool library = false)
        {
            var wasHidden = Visibility != Visibility.Visible;
            Visibility = Visibility.Visible;
            skipGhost = wasHidden;
            if (library != (mode == Mode.Library) || content.Children.Count == 0)
            {
                SetMode(library ? Mode.Library : Mode.Store);
            }
            else
            {
                FocusFirst();
            }

            if (wasHidden && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NEXUS_AUTOMATION")))
            {
                // same feel as switching tabs: fade in with a short slide
                var slide = new TranslateTransform(0, 28);
                RenderTransform = slide;
                BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(340)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
                slide.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(28, 0, TimeSpan.FromMilliseconds(400)) { EasingFunction = new System.Windows.Media.Animation.QuinticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
            }
        }

        public void Close(Action done = null)
        {
            pageToken++;
            page.BeginAnimation(OpacityProperty, null);
            page.Visibility = Visibility.Collapsed;
            DropGhost();
            var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn } };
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
                var tok = ++pageToken;
                var pf = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } };
                pf.Completed += (_, __) =>
                {
                    if (tok != pageToken) return;
                    page.BeginAnimation(OpacityProperty, null);
                    page.Visibility = Visibility.Collapsed;
                };
                page.IsHitTestVisible = false;
                page.BeginAnimation(OpacityProperty, pf);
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

        private static bool IsInside(DependencyObject el, DependencyObject root)
        {
            for (var p = el; p != null; p = VisualTreeHelper.GetParent(p)) if (p == root) return true;
            return false;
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
                if (suppressFocus) return;
                var first = heroButton != null && heroButton.IsVisible ? heroButton : Descendants<Button>(content).FirstOrDefault(b => b.DataContext != null);
                first?.Focus();
            }), DispatcherPriority.Background);
        }

        private int pageToken;
        private bool skipGhost;
        private Image tabGhost;

        private void DropGhost()
        {
            if (tabGhost == null) return;
            tabGhost.BeginAnimation(OpacityProperty, null);
            Children.Remove(tabGhost);
            tabGhost = null;
        }

        // old tab content is frozen into a picture and fades out above the new one: a real cross-fade, never an empty background
        private void BeginGhost()
        {
            try
            {
                if (skipGhost) { skipGhost = false; DropGhost(); return; }
                if (tabGhost == null)
                {
                    if (!IsVisible || scroll.ActualWidth < 10 || scroll.ActualHeight < 10 || content.Children.Count < 2 || scroll.Opacity < 0.95) return;
                    var dpi = VisualTreeHelper.GetDpi(scroll);
                    var rtb = new RenderTargetBitmap((int)(scroll.ActualWidth * dpi.DpiScaleX), (int)(scroll.ActualHeight * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
                    rtb.Render(scroll);
                    rtb.Freeze();
                    tabGhost = new Image { Source = rtb, Stretch = Stretch.Fill, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Width = scroll.ActualWidth, Height = scroll.ActualHeight };
                    Children.Insert(1, tabGhost);
                }

                var g = tabGhost;
                var fade = new System.Windows.Media.Animation.DoubleAnimation(g.Opacity, 0, TimeSpan.FromMilliseconds(300)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } };
                fade.Completed += (_, __) => { if (tabGhost == g) DropGhost(); };
                g.BeginAnimation(OpacityProperty, fade);
            }
            catch (Exception e)
            {
                logger.Warn(e, "Tab cross-fade snapshot failed.");
                DropGhost();
            }
        }

        private void PlayTabIn()
        {
            if (tabGhost == null) return;
            var slide = new TranslateTransform(0, 24);
            content.RenderTransform = slide;
            scroll.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(340)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
            slide.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(24, 0, TimeSpan.FromMilliseconds(400)) { EasingFunction = new System.Windows.Media.Animation.QuinticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
        }

        private async void ShowTab(int index, bool fromTabFocus = false)
        {
            if (index != 2 || mode != Mode.Library) welcome = false;
            suppressFocus = fromTabFocus;
            SetActiveTab(index);
            subBlocks.Clear();
            var my = ++loadVersion;
            BeginGhost();
            content.Children.Clear();
            heroButton = null;
            ScrollAnim.Top(scroll);
            PlayTabIn();
            content.Children.Add(Spacer(250));
            var loading = T(Nx.T("Загрузка…", "Loading…"), 26, "FontNotoLight", Secondary);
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

        // ---------- tiles (PS Store style: cover + title + publisher + store chip) ----------
        private const double Gap = 28;
        private const double ContentW = 1576;
        private readonly List<Tuple<string, TextBlock>> subBlocks = new List<Tuple<string, TextBlock>>();

        private static Border Card(UIElement child, double w, double h, double r)
        {
            return new Border { Width = w, Height = h, CornerRadius = new CornerRadius(r), Background = TileBg, Child = child, Clip = new RectangleGeometry(new Rect(0, 0, w, h), r, r) };
        }

        private static string SubtitleOf(StoreItem it)
        {
            if (!string.IsNullOrEmpty(it.Sub)) return it.Sub;
            var p = AaaCatalog.PublisherOf(it.Id);
            if (string.IsNullOrEmpty(p)) p = Recommender.PublisherOf(it.Id);
            return p ?? string.Empty;
        }

        private Grid WithBadges(UIElement img, StoreItem it)
        {
            var g = new Grid();
            g.Children.Add(img);
            if (it.Discount > 0)
            {
                // discount only as a small tag (no prices on cards)
                g.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xC4, 0x00)), CornerRadius = new CornerRadius(3), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Child = T("-" + it.Discount + "%", 16, "FontNotoSemiBold", Brushes.Black) });
            }

            var state = SteamInstaller.GetState(it.Id);
            if (state.Kind != InstallKind.NotInstalled)
            {
                var text = state.Kind == InstallKind.Installed ? Nx.T("В библиотеке", "In Library") : state.Kind == InstallKind.UpdateAvailable ? Nx.T("Обновление", "Update") : Nx.T("Загрузка", "Downloading");
                g.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x10, 0x12, 0x18)), CornerRadius = new CornerRadius(4), Padding = new Thickness(9, 3, 9, 4), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = T(text, 15, "FontNotoSemiBold") });
            }

            return g;
        }

        private FrameworkElement CaptionTile(StoreItem it, double w)
        {
            var h = Math.Round(w * 1.5);
            var img = new Image { Width = w, Height = h, Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var backdrop = new Image { Width = w, Height = h, Stretch = Stretch.UniformToFill, Opacity = 0.6, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 26 }, Visibility = Visibility.Collapsed };
            var stack = new Grid();
            stack.Children.Add(backdrop);
            stack.Children.Add(img);
            Action wide = () =>
            {
                img.Stretch = Stretch.Uniform;
                backdrop.Visibility = Visibility.Visible;
                Load(backdrop, it.Header, null);
                Load(img, it.Header, null);
            };
            // no plain portrait file: ask Steam's asset API for the hashed vertical cover, wide art on a blurred backdrop only as the last resort
            Load(img, Art(it.Id, "library_600x900.jpg"), null, 0, async () =>
            {
                var url = await SteamArt.PortraitAsync(it.Id);
                if (!string.IsNullOrEmpty(url)) Load(img, url, null, 0, wide);
                else wide();
            });
            var btn = Focusable(Card(WithBadges(stack, it), w, h, 14), 14);
            btn.DataContext = it;
            btn.Click += (_, __) => OpenPage(it);
            var col = new StackPanel { Width = w, Margin = new Thickness(0, 0, Gap, 40) };
            col.Children.Add(btn);
            var title = T(it.Name, 20, "FontNotoSemiBold");
            title.Margin = new Thickness(2, 20, 2, 0);
            col.Children.Add(title);
            var sub = T(SubtitleOf(it), 16, "FontNotoLight", Secondary);
            sub.Margin = new Thickness(2, 3, 2, 0);
            col.Children.Add(sub);
            subBlocks.Add(Tuple.Create(it.Id, sub));
            col.Children.Add(new Border { BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 255, 255, 255)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Padding = new Thickness(8, 0, 8, 1), Margin = new Thickness(2, 9, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Child = T("Steam", 14, "FontNotoLight", Secondary) });
            col.MouseLeftButtonUp += (_, e) => { if (!btn.IsMouseOver) OpenPage(it); };
            return col;
        }

        private FrameworkElement MakeWide(StoreItem it)
        {
            var img = new Image { Width = 504, Height = 284, Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            Load(img, Art(it.Id, "capsule_616x353.jpg"), it.Header);
            var g = WithBadges(img, it);
            g.Children.Insert(1, new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.5), new GradientStop(Color.FromArgb(0xD0, 0, 0, 0), 1) }, new Point(0.5, 0), new Point(0.5, 1)), IsHitTestVisible = false });
            var name = T(it.Name, 26, "FontNotoSemiBold");
            name.VerticalAlignment = VerticalAlignment.Bottom;
            name.Margin = new Thickness(24, 0, 24, 20);
            if (it.Discount > 0) name.Margin = new Thickness(90, 0, 24, 20);
            g.Children.Add(name);
            var btn = Focusable(Card(g, 504, 284, 14), 14);
            btn.DataContext = it;
            btn.Margin = new Thickness(0, 0, Gap, 0);
            btn.Click += (_, __) => OpenPage(it);
            return btn;
        }

        private FrameworkElement Section(string caption, UIElement body, Action all = null)
        {
            var box = new StackPanel { Margin = new Thickness(Left, 0, 0, 24) };
            if (!string.IsNullOrEmpty(caption))
            {
                var head = new Grid { Margin = new Thickness(0, 0, Left, 20) };
                var t = T(caption, 30, "FontNotoSemiBold");
                t.VerticalAlignment = VerticalAlignment.Center;
                head.Children.Add(t);
                if (all != null)
                {
                    var b = Pill(Nx.T("Все", "All"), 110, 46, new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), Brushes.White, all);
                    b.HorizontalAlignment = HorizontalAlignment.Right;
                    head.Children.Add(b);
                }

                box.Children.Add(head);
            }

            box.Children.Add(body);
            return box;
        }

        /// <summary>Eased (many-stop) fade from the art into the page colour: no visible band where it starts or ends.</summary>
        /// <summary>Mask for big key art: the picture itself dissolves towards its own bottom edge (no visible seam, whatever its height).</summary>
        private static Brush ArtMask()
        {
            var c = new GradientStopCollection();
            double[][] k = { new[] { 0.45, 1 }, new[] { 0.58, 0.93 }, new[] { 0.70, 0.75 }, new[] { 0.80, 0.5 }, new[] { 0.89, 0.24 }, new[] { 0.96, 0.06 }, new[] { 1.0, 0 } };
            foreach (var x in k) c.Add(new GradientStop(Color.FromArgb((byte)(x[1] * 255), 0, 0, 0), x[0]));
            var b = new LinearGradientBrush(c, new Point(0.5, 0), new Point(0.5, 1));
            b.Freeze();
            return b;
        }

        private static Brush SoftFade()
        {
            var c = new GradientStopCollection();
            double[][] k = { new[] { 0.26, 0 }, new[] { 0.36, 0.05 }, new[] { 0.46, 0.16 }, new[] { 0.56, 0.34 }, new[] { 0.66, 0.58 }, new[] { 0.76, 0.8 }, new[] { 0.86, 0.94 }, new[] { 0.94, 1 } };
            foreach (var x in k) c.Add(new GradientStop(Color.FromArgb((byte)(x[1] * 255), 0x0C, 0x0D, 0x12), x[0]));
            var b = new LinearGradientBrush(c, new Point(0.5, 0), new Point(0.5, 1));
            b.Freeze();
            return b;
        }

        private static readonly Color PageCol = Color.FromRgb(0x0C, 0x0D, 0x12);

        /// <summary>Wraps a horizontal scroller: tiles cut off at an edge dissolve into the page instead of ending abruptly.</summary>
        private static FrameworkElement FadeEdges(ScrollViewer sv, double leftW, double rightW)
        {
            var g = new Grid();
            g.Children.Add(sv);
            Border Mk(bool left, double w)
            {
                var a = Color.FromArgb(0xFF, PageCol.R, PageCol.G, PageCol.B);
                var z = Color.FromArgb(0, PageCol.R, PageCol.G, PageCol.B);
                return new Border
                {
                    Width = w, IsHitTestVisible = false, Opacity = 0,
                    HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                    Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(left ? a : z, 0), new GradientStop(left ? z : a, 1) }, new Point(0, 0.5), new Point(1, 0.5))
                };
            }

            var l = Mk(true, leftW);
            var r = Mk(false, rightW);
            g.Children.Add(l);
            g.Children.Add(r);
            sv.ScrollChanged += (_, __) =>
            {
                var lo = sv.HorizontalOffset > 2 ? 1.0 : 0.0;
                var ro = sv.HorizontalOffset < sv.ScrollableWidth - 2 ? 1.0 : 0.0;
                if (l.Opacity != lo) l.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(lo, TimeSpan.FromMilliseconds(180)));
                if (r.Opacity != ro) r.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(ro, TimeSpan.FromMilliseconds(180)));
            };
            return g;
        }

        private FrameworkElement Row(string caption, IEnumerable<StoreItem> items, Shape shape)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var it in items) row.Children.Add(MakeWide(it));
            // padding keeps the focus ring from being clipped by the scroll area
            var sv = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = row, Focusable = false, Margin = new Thickness(-16, -16, 0, 0) };
            row.Margin = new Thickness(16, 16, 16, 24);
            return Section(caption, FadeEdges(sv, 70, 190));
        }

        private FrameworkElement CaptionGrid(string caption, IEnumerable<StoreItem> items, double w, int cols, int max, Action all = null)
        {
            var list = items.Take(max).ToList();
            var wrap = new WrapPanel { Width = cols * (w + Gap), HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var it in list) wrap.Children.Add(CaptionTile(it, w));
            FillSubtitles(list);
            return Section(caption, wrap, all);
        }

        private FrameworkElement GridOf(IEnumerable<StoreItem> items, string caption)
        {
            return CaptionGrid(caption, items, 201, 7, 70);
        }

        private void FillSubtitles(IEnumerable<StoreItem> items)
        {
            AaaCatalog.EnsurePublishers(items.Select(i => i.Id), (id, pub) => Dispatcher.BeginInvoke(new Action(() =>
            {
                foreach (var s in subBlocks.Where(x => x.Item1 == id)) s.Item2.Text = pub;
            })));
        }

        // ---------- store pages (AAA only) ----------
        private async Task<List<StoreItem>> Aaa(string kind, int take, int poolSize = 100)
        {
            var pool = await SteamStore.GetPoolAsync(kind, poolSize);
            return await AaaCatalog.FilterAsync(pool, take);
        }

        private async Task BuildLatestAsync(int my)
        {
            var newsTask = Aaa("new", 14, 80);
            var soonTask = Aaa("soon", 7, 40);
            var dealsTask = Aaa("deals", 7, 60);
            var freeTask = Aaa("free", 7, 60);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var topPool = await SteamStore.GetPoolAsync("top", 100);
            logger.Info($"Store: top pool {topPool?.Count} in {sw.ElapsedMilliseconds} ms");
            var top = await AaaCatalog.FilterAsync(topPool, 40);
            logger.Info($"Store: top AAA {top.Count} in {sw.ElapsedMilliseconds} ms");
            if (my != loadVersion) return;
            content.Children.Clear();
            subBlocks.Clear();
            if (top.Count == 0)
            {
                content.Children.Add(Spacer(250));
                content.Children.Add(Message(Nx.T("Каталог недоступен. Проверь подключение к интернету.", "The store is unavailable. Check your internet connection.")));
                return;
            }

            // same order as the PlayStation Store concept: hero, trending, new releases, coming soon, sales, free, collections, genres
            content.Children.Add(Hero(top[0]));
            content.Children.Add(Row(Nx.T("Хиты", "Top Sellers"), top.Skip(1).Take(6), Shape.Hot));
            FocusFirst();

            var owned = (LibraryProvider?.Invoke() ?? new List<LibraryEntry>()).Select(e => e.SteamId).Where(i => !string.IsNullOrEmpty(i)).ToList();
            var recTask = Recommender.RecommendAsync(owned, top, 10);

            var newsList = await newsTask;
            if (my != loadVersion) return;
            if (newsList.Count > 0) content.Children.Add(CaptionGrid(Nx.T("Новые релизы", "New Releases"), newsList, 201, 7, 14, () => ShowTab(2)));
            var recs = await recTask;
            if (my != loadVersion) return;
            if (recs.Count >= 4)
            {
                // the best pick for this user becomes the hero, the rest go to the "recommended" row
                content.Children.RemoveAt(0);
                content.Children.Insert(0, Hero(recs[0]));
                content.Children.Insert(1, Row(Nx.T("Рекомендуем тебе", "Recommended for You"), recs.Skip(1), Shape.Hot));
                FocusFirst();
            }

            var soonList = await soonTask;
            if (my != loadVersion) return;
            if (soonList.Count >= 2) content.Children.Add(CaptionGrid(Nx.T("Скоро выйдут", "Coming Soon"), soonList, 201, 7, 7, () => ShowTab(2)));
            var dealsList = await dealsTask;
            if (my != loadVersion) return;
            if (dealsList.Count >= 2) content.Children.Add(CaptionGrid(Nx.T("Скидки и акции", "Deals & Offers"), dealsList, 201, 7, 7, () => ShowTab(1)));
            var freeList = await freeTask;
            if (my != loadVersion) return;
            if (freeList.Count >= 2) content.Children.Add(CaptionGrid(Nx.T("Бесплатно", "Free"), freeList, 201, 7, 7, () => ShowTab(2)));
            content.Children.Add(CollectionsRow());
            content.Children.Add(GenresRow());
        }

        private FrameworkElement Hero(StoreItem item)
        {
            var host = new Grid { Height = 760 };
            var art = new Image { Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top };
            art.Stretch = Stretch.Uniform;
            art.HorizontalAlignment = HorizontalAlignment.Stretch;
            RenderOptions.SetBitmapScalingMode(art, BitmapScalingMode.HighQuality);
            art.OpacityMask = ArtMask();
            Load(art, Art(item.Id, "library_hero.jpg"), item.Header);
            host.Children.Add(art);
            host.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0xB8, 0x0C, 0x0D, 0x12), 0), new GradientStop(Color.FromArgb(0x30, 0x0C, 0x0D, 0x12), 0.45), new GradientStop(Color.FromArgb(0, 0x0C, 0x0D, 0x12), 0.8) }, new Point(0, 0.5), new Point(1, 0.5)) });
            host.Children.Add(new Border { Background = SoftFade() });
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(Left, 0, 0, 60), Width = 760 };
            var logo = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 520, MaxHeight = 170 };
            Load(logo, Art(item.Id, "logo.png"), null);
            info.Children.Add(logo);
            var name = T(item.Name, 28, "FontNotoLight");
            name.Margin = new Thickness(2, 14, 0, 0);
            info.Children.Add(name);
            var label = new TextBlock { Text = Nx.T("Подробнее", "Learn More"), FontSize = 24, FontFamily = Font("FontNotoSemiBold"), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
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
            subBlocks.Clear();
            content.Children.Add(Spacer(230));
            if (deals.Count == 0)
            {
                content.Children.Add(Message(Nx.T("Сейчас скидок на крупные игры нет.", "No deals on major games right now.")));
                return;
            }

            content.Children.Add(Row(Nx.T("Игры недели", "Games of the Week"), deals.Take(3), Shape.Hot));
            content.Children.Add(GridOf(deals.Skip(3), Nx.T("Все скидки", "All Deals")));
            FocusFirst();
        }

        private FrameworkElement CollectionsRow()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < Collections.Length; i++)
            {
                var idx = i;
                var c = Collections[i];
                var img = new Image { Width = 504, Height = 284, Stretch = Stretch.UniformToFill };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                Load(img, Art(c.ArtId, "capsule_616x353.jpg"), Art(c.ArtId, "header.jpg"));
                var cell = new Grid();
                cell.Children.Add(img);
                cell.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.45), new GradientStop(Color.FromArgb(0xCC, 0, 0, 0), 1) }, new Point(0.5, 0), new Point(0.5, 1)) });
                var name = T(c.Name, 30, "FontNotoSemiBold");
                name.VerticalAlignment = VerticalAlignment.Bottom;
                name.Margin = new Thickness(24, 0, 24, 22);
                cell.Children.Add(name);
                var tile = Focusable(Card(cell, 504, 284, 14), 14);
                tile.Margin = new Thickness(0, 0, Gap, 0);
                tile.Click += (_, __) => { catCollection = idx; catGenre = null; catFeature = null; ShowTab(2); };
                row.Children.Add(tile);
            }

            var sv = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = row, Focusable = false, Margin = new Thickness(-16, -16, 0, 0) };
            row.Margin = new Thickness(16, 16, 16, 24);
            return Section(Nx.T("Коллекции", "Collections"), sv);
        }

        private FrameworkElement GenresRow()
        {
            var tw = Math.Floor((ContentW - 5 * Gap) / 6);
            var wrap = new WrapPanel { Width = 6 * (tw + Gap), HorizontalAlignment = HorizontalAlignment.Left };
            var hues = new[] { Color.FromRgb(0x2B, 0x3A, 0x67), Color.FromRgb(0x4A, 0x2B, 0x67), Color.FromRgb(0x67, 0x2B, 0x3A), Color.FromRgb(0x2B, 0x5A, 0x67) };
            for (int i = 0; i < GenreList.Length; i++)
            {
                var g = GenreList[i];
                var cell = new Grid { Background = new LinearGradientBrush(hues[i % hues.Length], Color.FromRgb(0x14, 0x15, 0x1B), 45) };
                var name = T(g[0].ToUpperInvariant(), 24, "FontNotoSemiBold");
                name.HorizontalAlignment = HorizontalAlignment.Center;
                name.VerticalAlignment = VerticalAlignment.Center;
                cell.Children.Add(name);
                var tile = Focusable(Card(cell, tw, 120, 14), 14);
                tile.Margin = new Thickness(0, 0, Gap, Gap);
                var tag = g[1];
                tile.Click += (_, __) => { catGenre = tag; catCollection = -1; catFeature = null; ShowTab(2); };
                wrap.Children.Add(tile);
            }

            return Section(Nx.T("Жанры", "Genres"), wrap);
        }

        private Button FilterItem(string text, bool on, Action click)
        {
            var label = T(text, 21, on ? "FontNotoSemiBold" : "FontNotoLight", on ? Brushes.White : Secondary);
            var b = Focusable(new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(16, 8, 16, 10), Background = on ? new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)) : Brushes.Transparent, Child = label }, 9);
            b.Click += (_, __) => click();
            return b;
        }

        // Explore page of the concept: title + sort on the left, filter column (genre, features) on the right.
        private async Task BuildBrowseAsync(int my)
        {
            content.Children.Clear();
            subBlocks.Clear();
            content.Children.Add(Spacer(200));
            var root = new Grid { Margin = new Thickness(Left, 0, Left, 80) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) });

            var title = catCollection >= 0 ? Collections[catCollection].Name : catGenre != null ? GenreList.First(x => x[1] == catGenre)[0] : Nx.T("Все игры", "All Games");
            var left = new StackPanel();
            var head = new Grid { Margin = new Thickness(0, 0, 40, 26) };
            head.Children.Add(T(title, 34, "FontNotoSemiBold"));
            var sort = T(Nx.T("Сортировка: хиты продаж", "Sort: Top Sellers"), 20, "FontNotoLight", Secondary);
            sort.HorizontalAlignment = HorizontalAlignment.Right;
            sort.VerticalAlignment = VerticalAlignment.Bottom;
            head.Children.Add(sort);
            left.Children.Add(head);
            var loading = Message(Nx.T("Подбираем игры…", "Finding games…"));
            loading.Margin = new Thickness(0, 10, 0, 0);
            left.Children.Add(loading);
            root.Children.Add(left);

            var panel = new StackPanel();
            panel.Children.Add(T(Nx.T("Фильтры", "Filters"), 30, "FontNotoSemiBold"));
            Button active = null;
            void Group(string name, IEnumerable<string[]> items, string current, Action<string> pick)
            {
                var lbl = T(name.ToUpperInvariant(), 14, "FontNotoSemiBold", Dim);
                lbl.Margin = new Thickness(16, 30, 0, 8);
                panel.Children.Add(lbl);
                var all = FilterItem(Nx.T("Все", "All"), current == null, () => pick(null));
                if (current == null && active == null) active = all;
                panel.Children.Add(all);
                foreach (var it in items)
                {
                    var id = it[1];
                    var b = FilterItem(it[0], current == id, () => pick(id));
                    if (current == id) active = b;
                    panel.Children.Add(b);
                }
            }

            Group(Nx.T("Жанр", "Genre"), GenreList, catGenre, id => { catGenre = id; catCollection = -1; ShowTab(2); });
            Group(Nx.T("Особенности", "Features"), Features, catFeature, id => { catFeature = id; catCollection = -1; ShowTab(2); });
            Grid.SetColumn(panel, 1);
            root.Children.Add(panel);
            content.Children.Add(root);
            heroButton = active;
            FocusFirst();

            List<StoreItem> list;
            if (catCollection >= 0) list = await Recommender.ItemsAsync(Collections[catCollection].Ids);
            else if (catGenre == null && catFeature == null) list = await Aaa("top", 60, 80);
            else list = await Aaa("f:" + (catGenre != null ? "tag=" + catGenre : "") + ";" + (catFeature != null ? "cat=" + catFeature : ""), 60, 80);
            if (my != loadVersion) return;
            left.Children.Remove(loading);
            if (list.Count == 0)
            {
                var none = Message(Nx.T("Пока ничего не нашлось.", "Nothing here yet."));
                none.Margin = new Thickness(0, 10, 0, 0);
                left.Children.Add(none);
                return;
            }

            const double w = 218;
            var wrap = new WrapPanel { Width = 5 * (w + Gap), HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var it in list) wrap.Children.Add(CaptionTile(it, w));
            FillSubtitles(list);
            left.Children.Add(wrap);
        }

        private async Task ShowSearchAsync(string term)
        {
            var my = ++loadVersion;
            if (mode != Mode.Store) { mode = Mode.Store; title.Text = Nx.T("Магазин Nexus", "Nexus Store"); iconGlyph.Text = ""; RebuildTabs(); }
            SetActiveTab(2);
            content.Children.Clear();
            heroButton = null;
            ScrollAnim.Top(scroll);
            content.Children.Add(Spacer(250));
            content.Children.Add(SortBar(Nx.T("Результаты поиска: ", "Search results: ") + term, string.Empty));
            var items = await SteamStore.SearchAsync(term);
            if (my != loadVersion) return;
            items = items.Where(i => !string.IsNullOrEmpty(i.Id)).ToList();
            content.Children.Add(items.Count == 0 ? (UIElement)Message(Nx.T("Ничего не найдено.", "No results.")) : GridOf(items, string.Empty));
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
            bar.Children.Add(T(installedOnly ? Nx.T("Установлено: ", "Installed: ") + items.Count : Nx.T("Игр в коллекции: ", "Games in collection: ") + items.Count, 24, "FontNotoLight", Secondary));
            var sort = T(Nx.T("Сортировка: по названию", "Sort: Name"), 24, "FontNotoLight", Secondary);
            sort.HorizontalAlignment = HorizontalAlignment.Right;
            bar.Children.Add(sort);
            content.Children.Add(bar);
            if (items.Count == 0)
            {
                content.Children.Add(Message(installedOnly ? Nx.T("Установленных игр пока нет.", "No installed games yet.") : Nx.T("Коллекция пуста. Подключи лаунчеры на вкладке «Лаунчеры».", "Your collection is empty. Connect launchers on the Launchers tab.")));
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
            var status = e.Installed ? string.Empty : (sub != null && sub.Kind == InstallKind.Downloading) ? Nx.T("Загружается ", "Downloading ") + (int)(sub.Progress * 100) + "%" : e.Installing ? Nx.T("Устанавливается", "Installing") : Nx.T("Не установлена", "Not installed");
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 0, 14, 12) };
            info.Children.Add(T(e.Source ?? string.Empty, 15, "FontNotoSemiBold", Secondary));
            info.Children.Add(T(e.Name, 19, "FontNoto"));
            if (status.Length > 0) info.Children.Add(T(status, 15, "FontNotoLight", new SolidColorBrush(Color.FromRgb(0xFF, 0xC4, 0x00))));
            cell.Children.Add(info);
            if (sub != null && sub.Kind == InstallKind.UpdateAvailable)
            {
                cell.Children.Add(new TextBlock { Text = "\uE876", FontFamily = Icons, FontSize = 24, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 12, 0) });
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
        private static string RuGames(int n)
        {
            var m10 = n % 10;
            var m100 = n % 100;
            if (m10 == 1 && m100 != 11) return "игра";
            if (m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14)) return "игры";
            return "игр";
        }

        private void BuildLaunchers()
        {
            content.Children.Clear();
            content.Children.Add(Spacer(250));
            if (welcome)
            {
                var hi = T(Nx.T("Добро пожаловать в Nexus OS", "Welcome to Nexus OS"), 46, "FontNotoSemiBold");
                hi.Margin = new Thickness(Left, 0, 0, 10);
                content.Children.Add(hi);
                var sub = T(Nx.T("Подключи свои магазины — все игры из Steam, Epic, GOG, Xbox и других будут здесь, в одном месте.",
                    "Connect your stores — every game from Steam, Epic, GOG, Xbox and more, right here in one place."), 24, "FontNotoLight", Secondary);
                sub.Margin = new Thickness(Left, 0, Left, 40);
                sub.TextWrapping = TextWrapping.Wrap;
                content.Children.Add(sub);
            }

            var cap = T(Nx.T("Подключённые лаунчеры", "Connected launchers"), 24, "FontNotoLight", Secondary);
            cap.Margin = new Thickness(Left, 0, 0, 18);
            content.Children.Add(cap);
            var list = LaunchersProvider?.Invoke() ?? new List<LauncherInfo>();
            var wrap = new WrapPanel { Margin = new Thickness(Left, 0, Left, 60) };
            foreach (var l in list)
            {
                var connected = l.Games > 0;
                var st = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
                st.Children.Add(T(l.Name, 28, "FontNotoSemiBold"));
                st.Children.Add(new TextBlock { Text = connected ? Nx.T($"Подключён · {l.Games} {RuGames(l.Games)}, установлено {l.Installed}", $"Connected · {l.Games} {(l.Games == 1 ? "game" : "games")}, {l.Installed} installed") : Nx.T("Не подключён", "Not connected"), FontSize = 19, FontFamily = Font("FontNotoLight"), Foreground = connected ? new SolidColorBrush(Color.FromRgb(0x6C, 0xE0, 0x8A)) : Secondary, Margin = new Thickness(0, 8, 0, 14), TextWrapping = TextWrapping.Wrap });
                // Opens the launcher's account sign-in right inside Nexus OS; saving re-imports its games.
                // Launchers without account settings just refresh.
                var hasAccount = l.Connect != null;
                var action = T(!hasAccount ? (connected ? Nx.T("Обновить библиотеку", "Refresh library") : Nx.T("Найти установленные игры", "Find installed games"))
                    : connected ? Nx.T("Аккаунт и обновление", "Account & refresh") : Nx.T("Подключить аккаунт", "Connect account"), 20, "FontNotoSemiBold");
                action.HorizontalAlignment = HorizontalAlignment.Left;
                st.Children.Add(action);
                var card = Focusable(new Border { Width = 504, Height = 170, CornerRadius = new CornerRadius(10), Background = TileBg, Child = st }, 12);
                card.Margin = new Thickness(0, 0, 32, 32);
                var info = l;
                card.Click += async (_, __) =>
                {
                    if (hasAccount)
                    {
                        await info.Connect();
                        if (mode == Mode.Library) BuildLaunchers();
                    }
                    else
                    {
                        info.Refresh?.Invoke();
                    }
                };
                card.DataContext = info;
                wrap.Children.Add(card);
            }

            content.Children.Add(wrap);
            if (list.Count == 0) content.Children.Add(Message(Nx.T("Лаунчеры не найдены.", "No launchers found.")));
            FocusFirst();
        }

        // ---------- game page (modelled on the PlayStation Store game screen) ----------
        private readonly Image pageCover = new Image { Width = 200, Height = 300, Stretch = Stretch.UniformToFill };
        private readonly TextBlock pageMeta = new TextBlock { FontSize = 22, Foreground = Secondary, Margin = new Thickness(0, 10, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock priceText = new TextBlock { FontSize = 46, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock priceOld = new TextBlock { FontSize = 22, Foreground = Secondary, TextDecorations = TextDecorations.Strikethrough, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        private readonly Border priceBadge = new Border { Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xC4, 0x00)), CornerRadius = new CornerRadius(4), Padding = new Thickness(9, 2, 9, 3), Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        private readonly TextBlock priceBadgeText = new TextBlock { FontSize = 20, Foreground = Brushes.Black, FontWeight = FontWeights.SemiBold };
        private readonly StackPanel priceRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 22) };
        private readonly StackPanel pageStack = new StackPanel();
        private readonly ScrollViewer pageScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        private Button pageAlt;
        private Border topShade;
        private bool pageOwned, pageFree;
        private HashSet<string> ownedIds = new HashSet<string>();

        private static string Clean(string html, int max)
        {
            if (string.IsNullOrEmpty(html)) return string.Empty;
            var t = System.Text.RegularExpressions.Regex.Replace(html, @"<br\s*/?>|</p>|</li>|</h\d>", "\n");
            t = System.Text.RegularExpressions.Regex.Replace(t, "<.*?>", string.Empty);
            t = System.Net.WebUtility.HtmlDecode(t);
            t = System.Text.RegularExpressions.Regex.Replace(t, @"[ \t]+", " ");
            t = System.Text.RegularExpressions.Regex.Replace(t, @"\s*\n\s*(\n\s*)+", "\n\n").Trim();
            if (t.Length > max) t = t.Substring(0, max).TrimEnd() + "…";
            return t;
        }

        private static TextBlock SectionTitle(string text)
        {
            var t = T(text, 32, "FontNotoSemiBold");
            t.Margin = new Thickness(0, 54, 0, 22);
            return t;
        }

        private static FrameworkElement InfoField(string label, string value)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
            sp.Children.Add(T(label.ToUpperInvariant(), 14, "FontNotoSemiBold", Dim));
            var v = T(value, 21, "FontNotoLight");
            v.TextWrapping = TextWrapping.Wrap;
            v.TextTrimming = TextTrimming.None;
            v.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(v);
            return sp;
        }

        private static void OpenUrl(string url)
        {
            try { System.Diagnostics.Process.Start(url); } catch { }
        }

        private Button Pill(string text, double width, double height, Brush bg, Brush fg, Action click, bool outline = false)
        {
            var label = T(text, 22, "FontNotoSemiBold", fg);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            var b = Focusable(new Border { Width = width, Height = height, CornerRadius = new CornerRadius(height / 2), Background = bg, BorderBrush = outline ? new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)) : null, BorderThickness = new Thickness(outline ? 1.5 : 0), Child = label }, height / 2 + 4);
            b.Click += (_, __) => click();
            return b;
        }

        private void BuildPage()
        {
            page.Background = PageBg;
            RenderOptions.SetBitmapScalingMode(pageHero, BitmapScalingMode.HighQuality);
            pageHero.Stretch = Stretch.Uniform;
            pageHero.OpacityMask = ArtMask();
            pageHero.HorizontalAlignment = HorizontalAlignment.Stretch;
            var block = new Grid { Height = 800 };
            block.Children.Add(pageHero);
            block.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0xA0, 0x0C, 0x0D, 0x12), 0), new GradientStop(Color.FromArgb(0, 0x0C, 0x0D, 0x12), 0.6) }, new Point(0, 0.5), new Point(1, 0.5)) });
            block.Children.Add(new Border { Background = SoftFade() });

            var info = new Grid { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(Left, 0, Left, 56) };
            info.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            info.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            RenderOptions.SetBitmapScalingMode(pageCover, BitmapScalingMode.HighQuality);
            var cover = Card(pageCover, 200, 300, 12);
            cover.VerticalAlignment = VerticalAlignment.Bottom;
            info.Children.Add(cover);

            pageName.FontSize = 48;
            pageName.TextWrapping = TextWrapping.Wrap;
            pageName.TextTrimming = TextTrimming.None;
            pageName.FontFamily = Font("FontNotoSemiBold");
            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(40, 0, 30, 0) };
            mid.Children.Add(pageLogo);
            mid.Children.Add(pageName);
            mid.Children.Add(pageMeta);
            mid.Children.Add(pageTags);
            Grid.SetColumn(mid, 1);
            info.Children.Add(mid);

            priceBadge.Child = priceBadgeText;
            priceRow.Children.Add(priceBadge);
            priceRow.Children.Add(priceOld);
            priceRow.Children.Add(priceText);

            pageMainText = T("", 24, "FontNotoSemiBold", new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)));
            pageMainText.HorizontalAlignment = HorizontalAlignment.Center;
            pageMainText.VerticalAlignment = VerticalAlignment.Center;
            pageMain = Focusable(new Border { Width = 340, Height = 68, CornerRadius = new CornerRadius(34), Background = Brushes.White, Child = pageMainText }, 38);
            pageMain.Click += (_, __) => OnMainClicked();
            var moreGlyph = new TextBlock { Text = "\uE5D3", FontFamily = Icons, FontSize = 26, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            pageMore = Focusable(new Border { Width = 68, Height = 68, CornerRadius = new CornerRadius(34), Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), Child = moreGlyph }, 38);
            pageMore.Margin = new Thickness(14, 0, 0, 0);
            pageMore.Click += (_, __) => { if (current != null) OpenUrl("https://store.steampowered.com/app/" + current.Id); };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(pageMain);
            buttons.Children.Add(pageMore);

            pageAlt = Pill(Nx.T("Уже куплено — установить", "Already own it — install"), 422, 56, Brushes.Transparent, Brushes.White, () => StartInstall(), true);
            pageAlt.Margin = new Thickness(0, 16, 0, 0);
            pageAlt.HorizontalAlignment = HorizontalAlignment.Right;
            var barHost = new Border { Height = 5, Width = 422, CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), Child = pageBar, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
            pageProgressText.Margin = new Thickness(0, 10, 0, 0);
            pageProgressText.HorizontalAlignment = HorizontalAlignment.Right;
            pageHint.MaxWidth = 422;
            pageHint.Margin = new Thickness(0, 8, 0, 0);
            pageHint.HorizontalAlignment = HorizontalAlignment.Right;
            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right, Width = 422 };
            right.Children.Add(priceRow);
            right.Children.Add(buttons);
            right.Children.Add(pageAlt);
            right.Children.Add(barHost);
            right.Children.Add(pageProgressText);
            right.Children.Add(pageHint);
            Grid.SetColumn(right, 2);
            info.Children.Add(right);
            block.Children.Add(info);

            pageStack.Children.Add(block);
            topShade = new Border { Height = 150, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Visibility = Visibility.Collapsed, Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromArgb(0xEE, 0x0C, 0x0D, 0x12), 0), new GradientStop(Color.FromArgb(0, 0x0C, 0x0D, 0x12), 1) }, new Point(0.5, 0), new Point(0.5, 1)) };
            pageScroll.Content = pageStack;
            pageScroll.Tag = new Thickness(40, 140, 90, 110);
            pageScroll.ScrollChanged += (_, e) => { if (topShade != null) topShade.Visibility = pageScroll.VerticalOffset > 40 ? Visibility.Visible : Visibility.Collapsed; };
            page.Children.Add(pageScroll);
            page.Children.Add(topShade);
            Children.Add(page);
        }

        private async void OpenPage(StoreItem item)
        {
            current = item;
            requestedAt = DateTime.MinValue;
            pageName.Text = item.Name;
            pageMeta.Text = string.Empty;
            pageHint.Text = string.Empty;
            pageProgressText.Text = string.Empty;
            pageBar.Width = 0;
            pageTags.Children.Clear();
            pageLogo.Source = null;
            pageName.Visibility = Visibility.Collapsed;
            priceText.Text = string.Empty;
            priceOld.Text = string.Empty;
            priceBadge.Visibility = Visibility.Collapsed;
            pageFree = false;
            ownedIds = new HashSet<string>((LibraryProvider?.Invoke() ?? new List<LibraryEntry>()).Where(e => !string.IsNullOrEmpty(e.SteamId)).Select(e => e.SteamId));
            pageOwned = ownedIds.Contains(item.Id);
            while (pageStack.Children.Count > 1) pageStack.Children.RemoveAt(1);
            ScrollAnim.Top(pageScroll);
            Load(pageHero, Art(item.Id, "library_hero.jpg"), item.Header);
            Load(pageCover, Art(item.Id, "library_600x900.jpg"), null, 0, async () =>
            {
                var url = await SteamArt.PortraitAsync(item.Id);
                Load(pageCover, string.IsNullOrEmpty(url) ? item.Header : url, item.Header);
            });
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

            pageToken++;
            page.IsHitTestVisible = true;
            page.Visibility = Visibility.Visible;
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NEXUS_AUTOMATION")))
            {
                var slideT = new TranslateTransform(0, 26);
                pageScroll.RenderTransform = slideT;
                page.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(340)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
                slideT.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(26, 0, TimeSpan.FromMilliseconds(420)) { EasingFunction = new System.Windows.Media.Animation.QuinticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
            }
            else page.BeginAnimation(OpacityProperty, null);
            RefreshPageState();
            Dispatcher.BeginInvoke(new Action(() => pageMain.Focus()), DispatcherPriority.Input);

            var d = await SteamStore.GetFullAsync(item.Id);
            if (current?.Id != item.Id) return;
            if (d == null)
            {
                pageMeta.Text = Nx.T("Описание недоступно", "No description available");
                return;
            }

            pageFree = (bool?)d["is_free"] ?? false;
            var po = d["price_overview"];
            if (pageFree) priceText.Text = Nx.T("Бесплатно", "Free");
            else if (po == null)
            {
                // Some games (Legacy/Enhanced splits, bundles) have no app price, only package prices:
                // show the first package price, or nothing. "Not for sale" next to "Buy on Steam" read as a bug.
                var firstSub = ((d["package_groups"] as JArray) ?? new JArray()).SelectMany(g => (g["subs"] as JArray) ?? new JArray()).FirstOrDefault();
                var opt = Clean((string)firstSub?["option_text"], 200);
                var dash = opt.LastIndexOf(" - ", StringComparison.Ordinal);
                priceText.Text = dash > 0 ? opt.Substring(dash + 3).Trim() : string.Empty;
                priceText.FontSize = 46;
            }
            else
            {
                priceText.FontSize = 46;
                priceText.Text = (string)po["final_formatted"];
                var disc = (int?)po["discount_percent"] ?? 0;
                if (disc > 0)
                {
                    priceOld.Text = (string)po["initial_formatted"];
                    priceBadgeText.Text = "-" + disc + "%";
                    priceBadge.Visibility = Visibility.Visible;
                }
            }

            var publisher = string.Join(", ", (d["publishers"] ?? new JArray()).Select(x => (string)x));
            var date = (string)d["release_date"]?["date"];
            pageMeta.Text = string.Join("  •  ", new[] { publisher, date }.Where(x => !string.IsNullOrWhiteSpace(x)));
            foreach (var g in (d["genres"] ?? new JArray()).Select(x => (string)x["description"]).Take(4))
            {
                pageTags.Children.Add(new Border { BorderBrush = Brushes.White, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(3), Padding = new Thickness(10, 2, 10, 3), Margin = new Thickness(0, 12, 12, 0), Child = T(g, 17, "FontNotoSemiBold") });
            }

            RefreshPageState();
            BuildPageSections(d, item);
        }

        private void BuildPageSections(JToken d, StoreItem item)
        {
            // screenshots: pick one to put it into the big background
            var shots = (d["screenshots"] ?? new JArray()).Select(x => new[] { (string)x["path_thumbnail"], (string)x["path_full"] }).Where(x => x[0] != null && x[1] != null).Take(10).ToList();
            if (shots.Count > 0)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var s in shots)
                {
                    var img = new Image { Width = 504, Height = 284, Stretch = Stretch.UniformToFill };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    Load(img, s[0], null);
                    var shot = Focusable(Card(img, 504, 284, 14), 14);
                    shot.Margin = new Thickness(0, 0, 28, 0);
                    var full = s[1];
                    shot.Click += (_, __) => { Load(pageHero, full, null); ScrollAnim.Top(pageScroll); pageMain.Focus(); };
                    row.Children.Add(shot);
                }

                pageStack.Children.Add(FadeEdges(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = row, Focusable = false, Padding = new Thickness(Left, 12, Left, 12) }, Left, Left));
            }

            var cols = new Grid { Margin = new Thickness(Left, 0, Left, 120) };
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1040) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(468) });
            var left = new StackPanel();

            // description card
            var about = Clean((string)d["about_the_game"], 700);
            if (string.IsNullOrWhiteSpace(about)) about = Clean((string)d["short_description"], 600);
            var desc = T(about, 22, "FontNotoLight", new SolidColorBrush(Color.FromRgb(0xE4, 0xE7, 0xF0)));
            desc.TextWrapping = TextWrapping.Wrap;
            desc.TextTrimming = TextTrimming.None;
            desc.LineHeight = 33;
            left.Children.Add(new Border { Background = TileBg, CornerRadius = new CornerRadius(14), Padding = new Thickness(40, 34, 40, 38), Margin = new Thickness(0, 48, 0, 0), Child = desc });

            // features
            var map = new Dictionary<string, string> { { "2", Nx.T("Одиночная игра", "Single-player") }, { "1", Nx.T("Мультиплеер", "Multiplayer") }, { "9", Nx.T("Кооператив", "Co-op") }, { "38", Nx.T("Онлайн-кооператив", "Online Co-op") }, { "22", Nx.T("Достижения Steam", "Steam Achievements") }, { "23", Nx.T("Облачные сохранения", "Cloud Saves") }, { "28", Nx.T("Полная поддержка геймпада", "Full Controller Support") }, { "18", Nx.T("Частичная поддержка геймпада", "Partial Controller Support") }, { "36", Nx.T("PvP онлайн", "Online PvP") } };
            var feats = (d["categories"] ?? new JArray()).Select(x => (string)x["id"]).Where(map.ContainsKey).Select(x => map[x]).Distinct().ToList();
            if (feats.Count > 0)
            {
                left.Children.Add(SectionTitle(Nx.T("Особенности", "Features")));
                var wrap = new WrapPanel();
                foreach (var f in feats) wrap.Children.Add(new Border { Background = TileBg, CornerRadius = new CornerRadius(22), Padding = new Thickness(22, 9, 22, 11), Margin = new Thickness(0, 0, 14, 14), Child = T(f, 20, "FontNotoLight") });
                left.Children.Add(wrap);
            }

            // editions
            var subs = ((d["package_groups"] as JArray) ?? new JArray()).SelectMany(g => (g["subs"] as JArray) ?? new JArray()).ToList();
            if (subs.Count >= 2)
            {
                left.Children.Add(SectionTitle(Nx.T("Издания", "Editions")));
                foreach (var sub in subs.Take(4))
                {
                    var raw = Clean((string)sub["option_text"], 200);
                    var cut = raw.LastIndexOf(" - ", StringComparison.Ordinal);
                    var name = cut > 0 ? raw.Substring(0, cut) : raw;
                    var cents = (int?)sub["price_in_cents_with_discount"] ?? 0;
                    var priceStr = cents > 0 ? (cents / 100.0).ToString("N0") + " " + SteamStore.CurrencySymbol(SteamStore.DefaultCurrency) : (cut > 0 ? raw.Substring(cut + 3) : string.Empty);
                    var pid = (string)sub["packageid"];
                    var grid = new Grid { Width = 1060, Height = 128 };
                    var nameBlock = T(name, 26, "FontNotoSemiBold");
                    nameBlock.VerticalAlignment = VerticalAlignment.Top;
                    nameBlock.Margin = new Thickness(36, 28, 360, 0);
                    grid.Children.Add(nameBlock);
                    var sub2 = T(Nx.T("Открыть в Steam", "Open in Steam"), 19, "FontNotoLight", Secondary);
                    sub2.VerticalAlignment = VerticalAlignment.Bottom;
                    sub2.Margin = new Thickness(36, 0, 0, 26);
                    grid.Children.Add(sub2);
                    var pr = T(priceStr, 30, "FontNotoSemiBold");
                    pr.HorizontalAlignment = HorizontalAlignment.Right;
                    pr.VerticalAlignment = VerticalAlignment.Center;
                    pr.Margin = new Thickness(0, 0, 36, 0);
                    grid.Children.Add(pr);
                    var card = Focusable(new Border { Background = TileBg, CornerRadius = new CornerRadius(14), Child = grid }, 18);
                    card.Margin = new Thickness(0, 0, 0, 18);
                    card.Click += (_, __) => OpenUrl("https://store.steampowered.com/sub/" + pid);
                    left.Children.Add(card);
                }
            }

            // add-ons
            var dlc = ((d["dlc"] as JArray) ?? new JArray()).Select(x => (string)x).Take(6).ToList();
            if (dlc.Count > 0)
            {
                left.Children.Add(SectionTitle(Nx.T("Дополнения", "Add-ons")));
                var addRow = new WrapPanel();
                left.Children.Add(addRow);
                FillAddons(addRow, dlc, item.Id);
            }

            Grid.SetColumn(left, 0);
            cols.Children.Add(left);

            // facts column
            var facts = new StackPanel { Margin = new Thickness(0, 56, 0, 0) };
            void Fact(string label, string value) { if (!string.IsNullOrWhiteSpace(value)) facts.Children.Add(InfoField(label, value)); }
            Fact(Nx.T("Разработчик", "Developer"), string.Join(", ", (d["developers"] ?? new JArray()).Select(x => (string)x)));
            Fact(Nx.T("Издатель", "Publisher"), string.Join(", ", (d["publishers"] ?? new JArray()).Select(x => (string)x)));
            Fact(Nx.T("Дата выхода", "Release Date"), (string)d["release_date"]?["date"]);
            Fact(Nx.T("Жанры", "Genres"), string.Join(", ", (d["genres"] ?? new JArray()).Select(x => (string)x["description"])));
            var meta = (int?)d["metacritic"]?["score"] ?? 0;
            Fact(Nx.T("Оценка Metacritic", "Metacritic"), meta > 0 ? meta + " / 100" : null);
            var recs = (int?)d["recommendations"]?["total"] ?? 0;
            Fact(Nx.T("Отзывы в Steam", "Steam Reviews"), recs > 0 ? recs.ToString("N0") + Nx.T(" рекомендаций", " recommendations") : null);
            var req = Clean((string)d["pc_requirements"]?["minimum"], 2000);
            var st = System.Text.RegularExpressions.Regex.Match(req, @"(?:Место на диске|Storage|Жесткий диск|Disk)[^\d]{0,12}(\d+\s*(?:ГБ|GB|МБ|MB))", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            Fact(Nx.T("Размер на диске", "Size on Disk"), st.Success ? st.Groups[1].Value : null);
            var langs = Clean((string)d["supported_languages"], 400).Replace("*", string.Empty).Replace("языки с озвучиванием", string.Empty).Replace("languages with full audio support", string.Empty).Trim();
            var langList = langs.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0 && !x.Contains("—") && !x.Contains("(")).Distinct().ToList();
            Fact(Nx.T("Языки", "Languages"), langList.Count > 8 ? string.Join(", ", langList.Take(8)) + Nx.T(" и ещё ", " +") + (langList.Count - 8) : string.Join(", ", langList));
            Grid.SetColumn(facts, 2);
            cols.Children.Add(facts);
            pageStack.Children.Add(cols);
        }

        private async void FillAddons(WrapPanel host, List<string> ids, string forId)
        {
            foreach (var id in ids)
            {
                var data = await SteamStore.GetFullAsync(id);
                if (current?.Id != forId) return;
                if (data == null) continue;
                var name = (string)data["name"] ?? id;
                var img = new Image { Width = 296, Height = 139, Stretch = Stretch.UniformToFill };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                Load(img, (string)data["header_image"] ?? Art(id, "header.jpg"), null);
                var po = data["price_overview"];
                var price = (bool?)data["is_free"] == true ? Nx.T("Бесплатно", "Free") : (string)po?["final_formatted"] ?? string.Empty;
                var col = new StackPanel { Width = 296 };
                col.Children.Add(Card(img, 296, 139, 10));
                var n = T(name, 20, "FontNotoSemiBold");
                n.Margin = new Thickness(2, 12, 2, 0);
                col.Children.Add(n);
                var p = T(price, 19, "FontNotoLight", Secondary);
                p.Margin = new Thickness(2, 2, 2, 0);
                col.Children.Add(p);
                var tile = Focusable(col, 14);
                tile.Margin = new Thickness(0, 0, 38, 30);
                var item = new StoreItem { Id = id, Name = name, Image = (string)data["header_image"] };
                tile.Click += (_, __) => OpenPage(item);
                host.Children.Add(tile);
            }
        }

        private void RefreshPageState()
        {
            if (current == null) return;
            var state = SteamInstaller.GetState(current.Id);
            var owned = pageOwned || pageFree || state.Kind != InstallKind.NotInstalled;
            pageAlt.Visibility = owned ? Visibility.Collapsed : Visibility.Visible;
            priceRow.Visibility = owned && !pageFree ? Visibility.Collapsed : Visibility.Visible;
            switch (state.Kind)
            {
                case InstallKind.Installed:
                    pageMainText.Text = Nx.T("Играть", "Play");
                    pageProgressText.Text = string.Empty;
                    pageBar.Width = 0;
                    break;
                case InstallKind.UpdateAvailable:
                    pageMainText.Text = Nx.T("Обновить", "Update");
                    pageProgressText.Text = Nx.T("Доступно обновление", "Update available");
                    break;
                case InstallKind.Downloading:
                    pageMainText.Text = Nx.T("Загрузка ", "Downloading ") + (int)(state.Progress * 100) + "%";
                    pageBar.Width = 422 * state.Progress;
                    pageProgressText.Text = state.Total > 0 ? Nx.T($"{state.Done / 1048576} из {state.Total / 1048576} МБ", $"{state.Done / 1048576} of {state.Total / 1048576} MB") : Nx.T("Подготовка…", "Preparing…");
                    break;
                default:
                    pageMainText.Text = !owned ? Nx.T("Купить в Steam", "Buy on Steam") : requestedAt == DateTime.MinValue ? Nx.T("Установить", "Install") : Nx.T("Подготовка…", "Preparing…");
                    pageBar.Width = 0;
                    if (requestedAt != DateTime.MinValue && DateTime.Now - requestedAt > TimeSpan.FromSeconds(40))
                    {
                        pageHint.Text = Nx.T("Загрузка не началась: игры нет в аккаунте Steam. Купить её можно по кнопке «Купить в Steam».", "The download didn't start: this game isn't in your Steam account. You can buy it with \"Buy on Steam\".");
                        pageOwned = false;
                        requestedAt = DateTime.MinValue;
                    }

                    break;
            }
        }

        private void StartInstall()
        {
            if (current == null) return;
            requestedAt = DateTime.Now;
            pageHint.Text = string.Empty;
            tracked[current.Id] = current.Name;
            var id = current.Id;
            pageOwned = true;
            Task.Run(() => SteamInstaller.Install(id));
            RefreshPageState();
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
            if (!(pageOwned || pageFree || state.Kind != InstallKind.NotInstalled))
            {
                // not in the library yet: buy it in the launcher's store (like GeForce NOW does), then install here
                OpenUrl("https://store.steampowered.com/app/" + current.Id);
                pageHint.Text = Nx.T("Страница игры открыта в Steam. После покупки нажмите «Уже куплено — установить».", "The game page is open in Steam. After buying, press \"Already own it — install\".");
                return;
            }

            StartInstall();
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
                    line = pair.Value + Nx.T(" установлена", " installed");
                }
                else if (state.Kind == InstallKind.Downloading)
                {
                    line = Nx.T("Загрузка: ", "Downloading: ") + pair.Value + "  " + (int)(state.Progress * 100) + "%";
                    progress = state.Progress;
                }
            }

            strip.Visibility = line == null ? Visibility.Collapsed : Visibility.Visible;
            stripText.Text = line ?? string.Empty;
            stripBar.Width = 340 * progress;
        }
    }
}
