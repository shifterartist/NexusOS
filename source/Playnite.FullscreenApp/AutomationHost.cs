using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Playnite.FullscreenApp
{
    /// <summary>
    /// Development-only test hook (enabled with the NEXUS_AUTOMATION environment variable, never in a normal run).
    /// Lets a developer drive and screenshot the app without touching the user's desktop: the main window is
    /// minimized, commands are read from C:\pbuild\auto\cmd.txt and the result is written to out.txt.
    ///   shot &lt;file.png&gt;       render the top window to a PNG (works while minimized)
    ///   key NAME [count]      send a key (arrows move focus, F1-F6, Return, Escape, Back ...)
    ///   click X Y             click the button at X,Y (device pixels, 1920x1080)
    ///   wait MS               just wait
    /// </summary>
    public static class AutomationHost
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private const string Dir = @"C:\pbuild\auto";
        private static Window main;
        private static DispatcherTimer timer;

        public static void Start(Window mainWindow)
        {
            main = mainWindow;
            Directory.CreateDirectory(Dir);
            if (Environment.GetEnvironmentVariable("NEXUS_AUTOMATION") == "1")
            {
                main.WindowState = WindowState.Minimized;
            }

            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            timer.Tick += (_, __) => Poll();
            timer.Start();
            File.WriteAllText(Path.Combine(Dir, "ready.txt"), DateTime.Now.ToString("s"));
            logger.Info("Automation host started.");
        }

        private static void Poll()
        {
            var cmdFile = Path.Combine(Dir, "cmd.txt");
            if (!File.Exists(cmdFile)) return;
            string[] lines;
            try
            {
                lines = File.ReadAllLines(cmdFile);
                File.Delete(cmdFile);
            }
            catch
            {
                return;
            }

            var result = new List<string>();
            foreach (var line in lines.Where(l => !string.IsNullOrWhiteSpace(l)))
            {
                try
                {
                    result.Add(Run(line.Trim()));
                }
                catch (Exception e)
                {
                    result.Add("ERROR " + e.Message);
                }
            }

            File.WriteAllLines(Path.Combine(Dir, "out.txt"), result);
        }

        private static Window TopWindow()
        {
            var windows = Application.Current.Windows.Cast<Window>().Where(w => w.IsVisible && w.ActualWidth > 100 && w != main && w.Title != "Nexus OS" || w == main).ToList();
            return windows.LastOrDefault(w => w != main) ?? main;
        }

        private static string Run(string line)
        {
            var p = line.Split(new[] { ' ' }, 2);
            var arg = p.Length > 1 ? p[1] : string.Empty;
            switch (p[0].ToLowerInvariant())
            {
                case "shot": return Shot(arg);
                case "key":
                    var parts = arg.Split(' ');
                    var count = parts.Length > 1 ? int.Parse(parts[1]) : 1;
                    for (int i = 0; i < count; i++) SendKey(parts[0]);
                    return "ok key " + parts[0];
                case "click":
                    var xy = arg.Split(' ');
                    return Click(double.Parse(xy[0]), double.Parse(xy[1]));
                case "scroll":
                    {
                        var win = TopWindow();
                        var target = Descendants<ScrollViewer>(win).Where(sv => sv.ScrollableHeight > 100).OrderByDescending(sv => sv.ScrollableHeight).FirstOrDefault();
                        if (target == null) return "no scrollable area";
                        target.ScrollToVerticalOffset(double.Parse(arg));
                        return "ok scroll " + target.VerticalOffset + "/" + target.ScrollableHeight;
                    }
                case "wait":
                    System.Threading.Thread.Sleep(Math.Min(int.Parse(arg), 5000));
                    return "ok";
                default:
                    return "unknown " + p[0];
            }
        }

        private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T t) yield return t;
                foreach (var d in Descendants<T>(child)) yield return d;
            }
        }

        private static string Shot(string file)
        {
            var win = TopWindow();
            var visual = (win.Content as Visual) ?? win;
            var dpi = VisualTreeHelper.GetDpi(visual);
            var element = visual as FrameworkElement;
            double w = element?.ActualWidth > 0 ? element.ActualWidth : 1536;
            double h = element?.ActualHeight > 0 ? element.ActualHeight : 864;
            var bmp = new RenderTargetBitmap((int)Math.Round(w * dpi.DpiScaleX), (int)Math.Round(h * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
            bmp.Render(visual);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(file)) enc.Save(fs);
            return $"ok shot {bmp.PixelWidth}x{bmp.PixelHeight} window={win.GetType().Name}";
        }

        private static Key ParseKey(string name)
        {
            switch (name.ToUpperInvariant())
            {
                case "ESC": return Key.Escape;
                case "ENTER": return Key.Return;
                case "BACK": return Key.Back;
                default: return (Key)Enum.Parse(typeof(Key), name, true);
            }
        }

        private static void SendKey(string name)
        {
            var win = TopWindow();
            var key = ParseKey(name);
            var target = (FocusManager.GetFocusedElement(win) as IInputElement) ?? win;
            var source = PresentationSource.FromVisual(win);
            var preview = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            target.RaiseEvent(preview);
            if (!preview.Handled)
            {
                var down = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.KeyDownEvent };
                target.RaiseEvent(down);
                if (!down.Handled && target is UIElement el)
                {
                    FocusNavigationDirection? dir = key == Key.Left ? FocusNavigationDirection.Left : key == Key.Right ? FocusNavigationDirection.Right : key == Key.Up ? FocusNavigationDirection.Up : key == Key.Down ? FocusNavigationDirection.Down : (FocusNavigationDirection?)null;
                    if (dir != null) el.MoveFocus(new TraversalRequest(dir.Value));
                }
            }

            System.Threading.Thread.Sleep(60);
            Application.Current.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }

        private static string Click(double x, double y)
        {
            var win = TopWindow();
            var visual = (win.Content as Visual) ?? win;
            var dpi = VisualTreeHelper.GetDpi(visual);
            var pt = new Point(x / dpi.DpiScaleX, y / dpi.DpiScaleY);
            var hit = VisualTreeHelper.HitTest(visual, pt);
            DependencyObject d = hit?.VisualHit;
            while (d != null && !(d is ButtonBase) && !(d is ListBoxItem)) d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            if (d is ButtonBase b)
            {
                b.Focus();
                b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                return "ok click " + (b.Content?.GetType().Name ?? "button");
            }

            if (d is ListBoxItem li)
            {
                li.IsSelected = true;
                li.Focus();
                return "ok select";
            }

            return "nothing clickable at " + x + "," + y;
        }
    }
}
