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
    /// warm dark background, a soft light beam from the top corner, slowly drifting golden bokeh,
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
        private static readonly TimeSpan MinimumDuration = TimeSpan.FromSeconds(4.6);
        private static readonly ManualResetEventSlim ready = new ManualResetEventSlim(false);
        private static int closing;

        private static string ThemeDir => System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Themes", "Fullscreen", "Default");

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

            var screenW = SystemParameters.PrimaryScreenWidth;
            var screenH = SystemParameters.PrimaryScreenHeight;
            var root = new Grid { Background = Brushes.Black, ClipToBounds = true };

            // Warm dark backdrop, fades up from black.
            var backdrop = new Rectangle
            {
                Opacity = 0,
                Fill = new RadialGradientBrush
                {
                    GradientOrigin = new Point(0.3, 0.2),
                    Center = new Point(0.4, 0.35),
                    RadiusX = 0.9,
                    RadiusY = 0.9,
                    GradientStops = new GradientStopCollection
                    {
                        new GradientStop(Color.FromRgb(0x3A, 0x33, 0x2A), 0),
                        new GradientStop(Color.FromRgb(0x1C, 0x19, 0x15), 0.45),
                        new GradientStop(Color.FromRgb(0x08, 0x07, 0x06), 1)
                    }
                }
            };
            root.Children.Add(backdrop);
            backdrop.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.8))
            {
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut }
            });

            // Soft light beam from the top left corner.
            // A long soft ellipse (radial gradient, no hard edges) rotated into a diagonal beam.
            var beam = new Ellipse
            {
                Width = screenW * 0.42,
                Height = screenH * 2.4,
                Opacity = 0,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform(-40),
                Fill = new RadialGradientBrush
                {
                    GradientStops = new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(52, 255, 236, 205), 0),
                        new GradientStop(Color.FromArgb(22, 255, 236, 205), 0.45),
                        new GradientStop(Color.FromArgb(0, 255, 236, 205), 1)
                    }
                }
            };
            // On a Canvas so the oversized ellipse is not clipped to a layout slot (that made a hard edge).
            var beamHost = new Canvas { IsHitTestVisible = false };
            Canvas.SetLeft(beam, screenW * 0.08 - beam.Width / 2);
            Canvas.SetTop(beam, screenH * 0.22 - beam.Height / 2);
            beamHost.Children.Add(beam);
            root.Children.Add(beamHost);
            var beamFade = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromSeconds(0.4) };
            beamFade.KeyFrames.Add(new SplineDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.0))));
            beamFade.KeyFrames.Add(new SplineDoubleKeyFrame(0.7, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.5))));
            beam.BeginAnimation(UIElement.OpacityProperty, beamFade);

            // Golden bokeh drifting slowly with a twinkle.
            var bokeh = new Canvas { IsHitTestVisible = false };
            root.Children.Add(bokeh);
            var rnd = new Random(11);
            for (int i = 0; i < 160; i++)
            {
                var depth = rnd.NextDouble();               // 0 = far, 1 = near
                var size = 2 + depth * depth * 22;
                var warm = (byte)(170 + rnd.Next(70));
                var dot = new Ellipse
                {
                    Width = size,
                    Height = size,
                    Opacity = 0,
                    Fill = new RadialGradientBrush(
                        Color.FromArgb(255, 255, warm, (byte)(110 + rnd.Next(60))),
                        Color.FromArgb(0, 255, warm, 120)),
                    Effect = depth > 0.55 ? new BlurEffect { Radius = 4 + depth * 10 } : null
                };
                Canvas.SetLeft(dot, rnd.NextDouble() * screenW);
                Canvas.SetTop(dot, rnd.NextDouble() * screenH);
                var move = new TranslateTransform();
                dot.RenderTransform = move;
                bokeh.Children.Add(dot);

                var duration = TimeSpan.FromSeconds(7 + rnd.NextDouble() * 7);
                var begin = TimeSpan.FromSeconds(0.3 + rnd.NextDouble() * 1.6);
                var drift = 30 + depth * 140;
                move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, drift * (rnd.NextDouble() < 0.7 ? 1 : -1), duration)
                {
                    BeginTime = begin,
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                });
                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -drift * 0.6, duration)
                {
                    BeginTime = begin,
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                });
                var peak = 0.15 + (1 - depth) * 0.25 + rnd.NextDouble() * 0.35;
                var twinkle = new DoubleAnimationUsingKeyFrames { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever, Duration = TimeSpan.FromSeconds(2.5 + rnd.NextDouble() * 3) };
                twinkle.KeyFrames.Add(new LinearDoubleKeyFrame(peak * 0.35, KeyTime.FromPercent(0)));
                twinkle.KeyFrames.Add(new SplineDoubleKeyFrame(peak, KeyTime.FromPercent(0.5), new KeySpline(0.4, 0, 0.6, 1)));
                twinkle.KeyFrames.Add(new SplineDoubleKeyFrame(peak * 0.35, KeyTime.FromPercent(1), new KeySpline(0.4, 0, 0.6, 1)));
                dot.BeginAnimation(UIElement.OpacityProperty, twinkle);
            }

            // Centre: logo with a soft halo, wordmark below.
            var center = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            root.Children.Add(center);

            var logoHost = new Grid { Width = 190, Height = 190, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };
            var logoScale = new ScaleTransform(0.9, 0.9);
            logoHost.RenderTransform = logoScale;

            var halo = new Ellipse
            {
                Width = 420,
                Height = 420,
                Margin = new Thickness(-115),
                Fill = new RadialGradientBrush(Color.FromArgb(70, 255, 240, 215), Color.FromArgb(0, 255, 240, 215))
            };
            logoHost.Children.Add(halo);

            var logoPath = System.IO.Path.Combine(ThemeDir, "Images", "applogo_clean.png");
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
                logo.Effect = new DropShadowEffect { Color = Color.FromRgb(0xFF, 0xF1, 0xDC), BlurRadius = 40, ShadowDepth = 0, Opacity = 0.75 };
                logoHost.Children.Add(logo);
            }

            center.Children.Add(logoHost);

            var font = new FontFamily(new Uri("pack://application:,,,/Playnite.FullscreenApp;component/"), "./Fonts/#Noto Sans Light, Segoe UI Light");
            var title = new TextBlock
            {
                Text = "Nexus OS",
                FontFamily = font,
                FontSize = 40,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 40, 0, 0),
                Opacity = 0
            };
            center.Children.Add(title);

            // Timeline: logo appears with the motif, then breathes slowly.
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var logoIn = TimeSpan.FromSeconds(0.4);
            logoHost.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.2)) { BeginTime = logoIn, EasingFunction = ease });
            var breathe = new DoubleAnimationUsingKeyFrames { BeginTime = logoIn, RepeatBehavior = RepeatBehavior.Forever };
            breathe.KeyFrames.Add(new SplineDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.4)), new KeySpline(0.2, 0, 0.2, 1)));
            breathe.KeyFrames.Add(new SplineDoubleKeyFrame(1.04, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.65)), new KeySpline(0.4, 0, 0.6, 1)));
            breathe.KeyFrames.Add(new SplineDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.9)), new KeySpline(0.4, 0, 0.6, 1)));
            logoScale.BeginAnimation(ScaleTransform.ScaleXProperty, breathe);
            logoScale.BeginAnimation(ScaleTransform.ScaleYProperty, breathe);
            title.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.0)) { BeginTime = TimeSpan.FromSeconds(1.3), EasingFunction = ease });

            w.Content = root;
            return w;
        }
    }
}
