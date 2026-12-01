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
    /// Nexus OS boot screen, in the spirit of the PS5 power-on sequence:
    /// pure black, the logo with its wordmark and a spinning ring,
    /// the logo fading in and then gently "breathing", the wordmark, a dreamy boot sound,
    /// then a fade out into the home screen. Runs on its own UI thread so it stays smooth while the app loads.
    /// </summary>
    public static class BootScreen
    {
        private static Thread thread;
        private static Window window;
        private static Dispatcher dispatcher;
        private static DateTime shownAt;
        private static MediaPlayer player;
        private static readonly TimeSpan MinimumDuration = TimeSpan.FromSeconds(3.6);
        private static readonly ManualResetEventSlim ready = new ManualResetEventSlim(false);
        private static int closing;
        /// <summary>True while the boot screen covers the app: controller input is ignored then.</summary>
        public static volatile bool Active;

        private static string ThemeDir => System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Themes", "Fullscreen", "Default");

        public static void Show()
        {
            if (thread != null)
            {
                return;
            }

            Active = true;
            thread = new Thread(Run) { IsBackground = true, Name = "NexusBootScreen" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait(3000);
        }

        /// <summary>Fades the boot screen out (waits for the minimum intro length first).</summary>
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
                    var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(700))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
                    };
                    fade.Completed += (___, ____) =>
                    {
                        Active = false;
                        window.Close();
                        // Let the boot sound finish (it is longer than the intro), then end the thread.
                        if (player == null)
                        {
                            dispatcher.InvokeShutdown();
                            return;
                        }

                        var stop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
                        void Finish()
                        {
                            stop.Stop();
                            player.Close();
                            dispatcher.InvokeShutdown();
                        }

                        player.MediaEnded += (_____, ______) => Finish();
                        stop.Tick += (_____, ______) => Finish();
                        stop.Start();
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
                PlayBootSound();
            }
            catch
            {
                // Never block startup because of the intro.
                Active = false;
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

        private static void PlayBootSound()
        {
            try
            {
                foreach (var ext in new[] { "mp3", "wav", "ogg" })
                {
                    var file = System.IO.Path.Combine(ThemeDir, "Audio", "boot." + ext);
                    if (File.Exists(file))
                    {
                        // MediaPlayer handles mp3/wav; it lives on this boot thread and keeps playing
                        // into the home screen until the clip ends.
                        player = new MediaPlayer { Volume = 0.8 };
                        player.Open(new Uri(file));
                        player.Play();
                        break;
                    }
                }
            }
            catch
            {
            }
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

            // Pure black, the logo (with its own wordmark), a small loading ring underneath.
            var root = new Grid { Background = Brushes.Black };
            var center = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            root.Children.Add(center);

            var logoHost = new Grid { Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };
            var logoScale = new ScaleTransform(0.94, 0.94);
            logoHost.RenderTransform = logoScale;
            var logoPath = System.IO.Path.Combine(ThemeDir, "Images", "applogo_full.png");
            if (File.Exists(logoPath))
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(logoPath);
                bmp.EndInit();
                bmp.Freeze();
                var logo = new Image { Source = bmp, Stretch = Stretch.Uniform, Height = 150 };
                RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
                logoHost.Children.Add(logo);
            }

            center.Children.Add(logoHost);

            // loading ring: an arc that spins
            var ring = new Grid { Width = 44, Height = 44, Margin = new Thickness(0, 56, 0, 0), Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };
            var rot = new RotateTransform(0);
            ring.RenderTransform = rot;
            ring.Children.Add(new Ellipse { Stroke = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), StrokeThickness = 3 });
            var arc = new System.Windows.Shapes.Path
            {
                Stroke = Brushes.White,
                StrokeThickness = 3,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Data = Geometry.Parse("M 22,1.5 A 20.5,20.5 0 0 1 42.5,22")
            };
            ring.Children.Add(arc);
            center.Children.Add(ring);

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            logoHost.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.0)) { BeginTime = TimeSpan.FromSeconds(0.3), EasingFunction = ease });
            logoScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1, TimeSpan.FromSeconds(2.2)) { BeginTime = TimeSpan.FromSeconds(0.3), EasingFunction = ease });
            logoScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1, TimeSpan.FromSeconds(2.2)) { BeginTime = TimeSpan.FromSeconds(0.3), EasingFunction = ease });
            ring.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.7)) { BeginTime = TimeSpan.FromSeconds(1.1), EasingFunction = ease });
            rot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.15)) { RepeatBehavior = RepeatBehavior.Forever });

            w.Content = root;
            return w;
        }
    }
}
