using System;
using System.Drawing.Imaging;              // BitmapLoadProperties
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Playnite.FullscreenApp.Controls
{
    /// <summary>
    /// Фон главного экрана: ждёт, пока выбор успокоится, декодирует картинку в фоне,
    /// проявляет новый слой ПОВЕРХ старого (без провала) и даёт ему «осесть» масштабом.
    /// </summary>
    public class NexusBackdrop : Grid
    {
        public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
            nameof(Source), typeof(object), typeof(NexusBackdrop),
            new PropertyMetadata(null, (d, e) => ((NexusBackdrop)d).OnSourceChanged()));

        public object Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

        /// <summary>Пауза после последней смены выбора, мс.</summary>
        public double SourceUpdateDelay { get; set; } = 220;

        public Brush ImageDarkeningBrush { get => darken.Background; set => darken.Background = value; }

        private bool blurOn; private bool blurHq; private int blurAmount = 10;
        public bool IsBlurEnabled { get => blurOn; set { blurOn = value; UpdateBlur(); } }
        public bool HighQualityBlur { get => blurHq; set { blurHq = value; UpdateBlur(); } }
        public int BlurAmount { get => blurAmount; set { blurAmount = value; UpdateBlur(); } }

        private readonly Grid[] layers = new Grid[2];
        private readonly Image[] images = new Image[2];
        private readonly ScaleTransform[] zooms = new ScaleTransform[2];
        private readonly Border darken = new Border { IsHitTestVisible = false };
        private readonly DispatcherTimer settle = new DispatcherTimer(DispatcherPriority.Background);
        private int front = -1;
        private int version;
        private object shownSource;

        public NexusBackdrop()
        {
            ClipToBounds = true;
            IsHitTestVisible = false;
            for (int i = 0; i < 2; i++)
            {
                images[i] = new Image
                {
                    Stretch = Stretch.UniformToFill,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(images[i], BitmapScalingMode.HighQuality);
                zooms[i] = new ScaleTransform(1, 1);
                layers[i] = new Grid
                {
                    Opacity = 0,
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = zooms[i],
                    // Кэш на САМОМ анимируемом слое: его Opacity/RenderTransform не перестраивают кэш,
                    // кадр анимации стоит одну текстуру. Картинка и блюр рендерятся в кэш один раз.
                    CacheMode = new BitmapCache { RenderAtScale = 1, SnapsToDevicePixels = false, EnableClearType = false }
                };
                layers[i].Children.Add(images[i]);
                Children.Add(layers[i]);
            }

            Children.Add(darken);
            settle.Tick += async (_, __) => { settle.Stop(); await LoadAsync(); };
        }

        private void OnSourceChanged()
        {
            version++;
            settle.Stop();
            settle.Interval = TimeSpan.FromMilliseconds(Math.Max(1, SourceUpdateDelay));
            settle.Start();   // при удержании стрелки таймер всё время сбрасывается, и фон стоит
        }

        private async Task LoadAsync()
        {
            var my = version;
            var src = Source;
            if (Equals(src, shownSource))
            {
                return;
            }

            BitmapSource bmp = null;
            if (src != null)
            {
                bmp = await Task.Run(() =>
                {
                    try
                    {
                        if (src is string s) return ImageSourceManager.GetImage(s, false);
                        if (src is BitmapLoadProperties p) return ImageSourceManager.GetImage(p.Source, false, p);
                    }
                    catch
                    {
                    }

                    return null;
                });
            }

            if (my != version)
            {
                return;      // пока декодировали, пользователь ушёл дальше
            }

            shownSource = src;
            Show(bmp);
        }

        private void Show(BitmapSource bmp)
        {
            var old = front;
            if (bmp == null)
            {
                if (old >= 0)
                {
                    var o = old;
                    var fadeOut = NexusMotion.Anim(0, 400, NexusMotion.Out);
                    fadeOut.Completed += (_, __) => { if (front != o) images[o].Source = null; };
                    layers[o].BeginAnimation(OpacityProperty, fadeOut);
                    front = -1;
                }

                return;
            }

            var next = old == 0 ? 1 : 0;
            images[next].Source = bmp;
            Panel.SetZIndex(layers[next], 1);
            if (old >= 0)
            {
                Panel.SetZIndex(layers[old], 0);   // старый остаётся непрозрачным ПОД новым: нет провала
            }

            front = next;
            var fade = NexusMotion.Anim(0, 1, 450, NexusMotion.Out);
            fade.Completed += (_, __) =>
            {
                if (front != next || old < 0)
                {
                    return;
                }

                layers[old].BeginAnimation(OpacityProperty, null);
                layers[old].Opacity = 0;
                images[old].Source = null;          // без GC.Collect: сборщик сам заберёт
            };
            layers[next].BeginAnimation(OpacityProperty, fade);

            if (!NexusMotion.Reduced)
            {
                var zoom = NexusMotion.Anim(1.05, 1.0, 900, NexusMotion.Glide);
                zooms[next].BeginAnimation(ScaleTransform.ScaleXProperty, zoom);
                zooms[next].BeginAnimation(ScaleTransform.ScaleYProperty, zoom);
            }
        }

        private void UpdateBlur()
        {
            for (int i = 0; i < 2; i++)
            {
                images[i].Effect = blurOn
                    ? new BlurEffect { KernelType = KernelType.Gaussian, Radius = blurAmount, RenderingBias = blurHq ? RenderingBias.Quality : RenderingBias.Performance }
                    : null;   // эффект внутри кэшированного слоя: считается один раз на картинку
            }
        }
    }
}
