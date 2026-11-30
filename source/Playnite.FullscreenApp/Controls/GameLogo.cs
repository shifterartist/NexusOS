using Playnite.SDK;
using System;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Playnite.FullscreenApp.Controls
{
    /// <summary>
    /// PS5 style game logo over the key art. Shows the official logo image when one is available
    /// (Steam: library logo.png, cached in %LOCALAPPDATA%\NexusOS\logos), otherwise the game name as text.
    /// The logo slides down and fades in on every game change.
    /// </summary>
    public class GameLogo : Grid
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly Guid SteamPluginId = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        private static readonly string CacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusOS", "logos");

        public static readonly DependencyProperty GameProperty = DependencyProperty.Register(
            nameof(Game), typeof(GamesCollectionViewEntry), typeof(GameLogo),
            new PropertyMetadata(null, (d, e) => ((GameLogo)d).OnGameChanged()));

        public GamesCollectionViewEntry Game
        {
            get => (GamesCollectionViewEntry)GetValue(GameProperty);
            set => SetValue(GameProperty, value);
        }

        public static readonly DependencyProperty TextStyleProperty = DependencyProperty.Register(
            nameof(TextStyle), typeof(Style), typeof(GameLogo),
            new PropertyMetadata(null, (d, e) => ((GameLogo)d).text.Style = (Style)e.NewValue));

        public Style TextStyle
        {
            get => (Style)GetValue(TextStyleProperty);
            set => SetValue(TextStyleProperty, value);
        }

        private readonly Image image;
        private readonly TextBlock text;
        private readonly TranslateTransform slide = new TranslateTransform();
        private int version;

        public GameLogo()
        {
            image = new Image
            {
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.Both,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Visibility = Visibility.Collapsed
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            text = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            Children.Add(image);
            Children.Add(text);
            RenderTransform = slide;
        }

        private async void OnGameChanged()
        {
            var game = Game;
            var current = ++version;
            text.Text = game?.DisplayName ?? string.Empty;
            image.Source = null;
            image.Visibility = Visibility.Collapsed;
            text.Visibility = Visibility.Visible;
            PlayIntro();
            if (game == null)
            {
                return;
            }

            var source = await LoadLogoAsync(game);
            if (current != version || source == null)
            {
                return;
            }

            image.Source = source;
            image.Visibility = Visibility.Visible;
            text.Visibility = Visibility.Collapsed;
            PlayIntro();
        }

        private void PlayIntro()
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-14, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });
        }

        private static async Task<BitmapSource> LoadLogoAsync(GamesCollectionViewEntry game)
        {
            try
            {
                if (game.PluginId != SteamPluginId || string.IsNullOrEmpty(game.GameId) || !ulong.TryParse(game.GameId, out _))
                {
                    return null;
                }

                var file = Path.Combine(CacheDir, $"steam_{game.GameId}.png");
                var missingMarker = file + ".missing";
                if (!File.Exists(file))
                {
                    if (File.Exists(missingMarker))
                    {
                        return null;
                    }

                    Directory.CreateDirectory(CacheDir);
                    var ok = await Task.Run(() => Download(
                        $"https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/{game.GameId}/logo.png", file)
                        || Download($"https://cdn.cloudflare.steamstatic.com/steam/apps/{game.GameId}/logo.png", file));
                    if (!ok)
                    {
                        File.WriteAllText(missingMarker, string.Empty);
                        return null;
                    }
                }

                return await Task.Run(() =>
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.UriSource = new Uri(file);
                    bmp.EndInit();
                    bmp.Freeze();
                    return LightenIfDark(bmp);
                });
            }
            catch (Exception e)
            {
                logger.Warn(e, $"Failed to load logo for {game.Name}");
                return null;
            }
        }

        // Some logos are plain black on transparent and vanish over dark key art: recolor those to white.
        private static BitmapSource LightenIfDark(BitmapSource source)
        {
            var src = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int w = src.PixelWidth, h = src.PixelHeight, stride = w * 4;
            var px = new byte[stride * h];
            src.CopyPixels(px, stride, 0);
            double lum = 0, weight = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                var a = px[i + 3] / 255.0;
                if (a < 0.3)
                {
                    continue;
                }

                lum += a * (0.0722 * px[i] + 0.7152 * px[i + 1] + 0.2126 * px[i + 2]) / 255.0;
                weight += a;
            }

            if (weight == 0 || lum / weight > 0.28)
            {
                return source;
            }

            for (int i = 0; i < px.Length; i += 4)
            {
                px[i] = px[i + 1] = px[i + 2] = 255;
            }

            var result = BitmapSource.Create(w, h, source.DpiX, source.DpiY, PixelFormats.Bgra32, null, px, stride);
            result.Freeze();
            return result;
        }

        private static bool Download(string url, string file)
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var client = new WebClient())
                {
                    var tmp = file + ".tmp";
                    client.DownloadFile(url, tmp);
                    if (new FileInfo(tmp).Length < 200)
                    {
                        File.Delete(tmp);
                        return false;
                    }

                    File.Copy(tmp, file, true);
                    File.Delete(tmp);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
