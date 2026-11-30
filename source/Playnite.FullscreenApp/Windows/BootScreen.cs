using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Playnite.FullscreenApp.Boot
{
    /// <summary>
    /// Nexus OS boot screen: full screen, runs on its own UI thread so the animation stays smooth
    /// while the app loads the library and extensions on the main thread.
    /// Sequence: dark screen, rising glowing particles, logo fades/scales in with a glow,
    /// wordmark and a thin shimmering progress line, then a fade out into the home screen.
    /// </summary>
    public static class BootScreen
    {
        private static Thread thread;
        private static Window window;
        private static Dispatcher dispatcher;
        private static DateTime shownAt;
        private static readonly TimeSpan MinimumDuration = TimeSpan.FromSeconds(3.2);
        private static readonly ManualResetEventSlim ready = new ManualResetEventSlim(false);

        public static void Show()
        {
            if (thread != null)
            {
                return;
            }

            thread = new Thread(Run) { IsBackground = true, Name = "NexusBootScreen" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait(3000);
        }

        /// <summary>Fades the boot screen out (waits for the minimum intro length first).</summary>
        private static int closing;

        public static void Close()
        {
            if (dispatcher == null || Interlocked.Exchange(ref closing, 1) == 1)
            {
                return;
            }

            var wait = MinimumDuration - (DateTime.Now - shownAt);
            var delay = wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
            dispatcher.BeginInvoke(new Action(() =>
            {
                var timer = new DispatcherTimer { Interval = delay };
                timer.Tick += (_, __) =>
                {
                    timer.Stop();
                    var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(650))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
                    };
                    fade.Completed += (___, ____) =>
                    {
                        window.Close();
                        dispatcher.InvokeShutdown();
                    };
                    window.BeginAnimation(UIElement.OpacityProperty, fade);
                };
                timer.Start();
            }));
        }

        private static void Run()
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            try
            {
                window = BuildWindow();
                window.Show();
                shownAt = DateTime.Now;
            }
            catch
            {
                // Never block startup because of the intro.
                ready.Set();
                return;
            }

            // Safety net: if startup fails or shows a dialog, never keep covering the screen.
            var safety = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            safety.Tick += (_, __) =>
            {
                safety.Stop();
                Close();
            };
            safety.Start();

            ready.Set();
            Dispatcher.Run();
        }

        private static Window BuildWindow()
        {
            var w = new Window
            {
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                WindowState = WindowState.Maximized,
                Topmost = true,
                ShowInTaskbar = false,
                Background = Brushes.Black,
                Title = "Nexus OS",
                Cursor = System.Windows.Input.Cursors.None
            };

            var root = new Grid { Background = Brushes.Black };

            // Deep blue glow in the middle.
            var glow = new Ellipse
            {
                Width = 1400,
                Height = 900,
                Opacity = 0,
                Fill = new RadialGradientBrush(
                    Color.FromArgb(0x55, 0x1E, 0x4D, 0xFF),
                    Color.FromArgb(0x00, 0x00, 0x00, 0x00))
            };
            root.Children.Add(glow);
            glow.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.6))
            {
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut }
            });

            // Floating particles.
            var particles = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
            root.Children.Add(particles);
            var rnd = new Random(7);
            var screenW = SystemParameters.PrimaryScreenWidth;
            var screenH = SystemParameters.PrimaryScreenHeight;
            for (int i = 0; i < 46; i++)
            {
                var size = 3 + rnd.NextDouble() * 10;
                var near = size > 9;
                var dot = new Ellipse
                {
                    Width = size,
                    Height = size,
                    Fill = new SolidColorBrush(Color.FromRgb((byte)(120 + rnd.Next(60)), (byte)(170 + rnd.Next(50)), 255)),
                    Opacity = 0,
                    Effect = near ? new BlurEffect { Radius = 6 } : null
                };
                var x = rnd.NextDouble() * screenW;
                var y = screenH * (0.35 + rnd.NextDouble() * 0.75);
                Canvas.SetLeft(dot, x);
                Canvas.SetTop(dot, y);
                var move = new TranslateTransform();
                dot.RenderTransform = move;
                particles.Children.Add(dot);

                var duration = TimeSpan.FromSeconds(5 + rnd.NextDouble() * 5);
                var begin = TimeSpan.FromSeconds(rnd.NextDouble() * 1.2);
                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -(260 + rnd.NextDouble() * 420), duration)
                {
                    BeginTime = begin,
                    RepeatBehavior = RepeatBehavior.Forever
                });
                move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, rnd.NextDouble() * 80 - 40, duration)
                {
                    BeginTime = begin,
                    RepeatBehavior = RepeatBehavior.Forever,
                    AutoReverse = true
                });
                var fade = new DoubleAnimationUsingKeyFrames { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever, Duration = duration };
                var peak = 0.25 + rnd.NextDouble() * 0.55;
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)));
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(peak, KeyTime.FromPercent(0.3)));
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(peak * 0.8, KeyTime.FromPercent(0.7)));
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
                dot.BeginAnimation(UIElement.OpacityProperty, fade);
            }

            // Logo + wordmark + progress line.
            var center = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            root.Children.Add(center);

            var logoHost = new Grid { Width = 170, Height = 170, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };
            var logoScale = new ScaleTransform(0.88, 0.88);
            logoHost.RenderTransform = logoScale;
            var logoPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Themes", "Fullscreen", "Default", "Images", "applogo_clean.png");
            if (File.Exists(logoPath))
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(logoPath);
                bmp.EndInit();
                bmp.Freeze();
                var logo = new Image { Source = bmp, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
                logo.Effect = new DropShadowEffect { Color = Color.FromRgb(0x5A, 0x8C, 0xFF), BlurRadius = 60, ShadowDepth = 0, Opacity = 0.9 };
                logoHost.Children.Add(logo);
            }

            center.Children.Add(logoHost);

            var font = new FontFamily(new Uri("pack://application:,,,/Playnite.FullscreenApp;component/"), "./Fonts/#Noto Sans Light, Segoe UI Light");
            var title = new TextBlock
            {
                Text = "Nexus OS",
                FontFamily = font,
                FontSize = 46,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 34, 0, 0),
                Opacity = 0
            };
            center.Children.Add(title);

            var lineHost = new Grid { Width = 220, Height = 2, Margin = new Thickness(0, 36, 0, 0), Opacity = 0, ClipToBounds = true };
            lineHost.Children.Add(new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)) });
            var shimmer = new Rectangle
            {
                Width = 90,
                HorizontalAlignment = HorizontalAlignment.Left,
                Fill = new LinearGradientBrush(
                    new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(0, 255, 255, 255), 0),
                        new GradientStop(Color.FromArgb(230, 255, 255, 255), 0.5),
                        new GradientStop(Color.FromArgb(0, 255, 255, 255), 1)
                    }, new Point(0, 0.5), new Point(1, 0.5))
            };
            var shimmerMove = new TranslateTransform(-90, 0);
            shimmer.RenderTransform = shimmerMove;
            lineHost.Children.Add(shimmer);
            center.Children.Add(lineHost);
            shimmerMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-90, 220, TimeSpan.FromSeconds(1.4))
            {
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });

            // Intro timeline.
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            logoHost.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.1)) { BeginTime = TimeSpan.FromSeconds(0.5), EasingFunction = ease });
            logoScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.88, 1, TimeSpan.FromSeconds(1.6)) { BeginTime = TimeSpan.FromSeconds(0.5), EasingFunction = ease });
            logoScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.88, 1, TimeSpan.FromSeconds(1.6)) { BeginTime = TimeSpan.FromSeconds(0.5), EasingFunction = ease });
            title.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.9)) { BeginTime = TimeSpan.FromSeconds(1.3), EasingFunction = ease });
            lineHost.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.6)) { BeginTime = TimeSpan.FromSeconds(2.0) });

            w.Content = root;
            return w;
        }
    }
}
