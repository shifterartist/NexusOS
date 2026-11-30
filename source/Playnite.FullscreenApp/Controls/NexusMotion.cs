using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Playnite.FullscreenApp.Controls
{
    /// <summary>Единые кривые и помощники анимаций Nexus OS (PS5-подобное движение).</summary>
    public static class NexusMotion
    {
        public static readonly IEasingFunction Glide  = F(new ExponentialEase { Exponent = 5, EasingMode = EasingMode.EaseOut });
        public static readonly IEasingFunction Out    = F(new CubicEase { EasingMode = EasingMode.EaseOut });
        public static readonly IEasingFunction In     = F(new CubicEase { EasingMode = EasingMode.EaseIn });
        public static readonly IEasingFunction InOut  = F(new CubicEase { EasingMode = EasingMode.EaseInOut });
        public static readonly IEasingFunction Breath = F(new SineEase { EasingMode = EasingMode.EaseInOut });

        /// <summary>Пользователь держит стрелку (ставит ListBoxEx). Анимации в это время короче.</summary>
        public static bool IsFastScrolling { get; set; }

        /// <summary>Слабая графика (software/Tier 0-1): зумы и ступенчатые появления отключаются.</summary>
        public static bool Reduced => (RenderCapability.Tier >> 16) < 2;

        private static IEasingFunction F(EasingFunctionBase e) { e.Freeze(); return e; }

        public static DoubleAnimation Anim(double to, double ms, IEasingFunction ease = null) =>
            new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease ?? Out };

        public static DoubleAnimation Anim(double from, double to, double ms, IEasingFunction ease = null) =>
            new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease ?? Out };

        /// <summary>
        /// Анимация с задержкой, которая держит значение from ДО старта.
        /// Обычный BeginTime этого не делает: до старта показывается старое значение, а потом скачок к From.
        /// Именно это давало мигание подписи.
        /// </summary>
        public static DoubleAnimationUsingKeyFrames Delayed(double from, double to, double delayMs, double ms, IEasingFunction ease = null)
        {
            var a = new DoubleAnimationUsingKeyFrames();
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            if (delayMs > 0)
            {
                a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delayMs))));
            }

            a.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delayMs + ms)), ease ?? Glide));
            return a;
        }

        public static TranslateTransform EnsureTranslate(UIElement el)
        {
            if (el.RenderTransform is TranslateTransform t && !t.IsFrozen)
            {
                return t;
            }

            t = new TranslateTransform();
            el.RenderTransform = t;
            return t;
        }

        public static ScaleTransform EnsureScale(UIElement el)
        {
            if (el.RenderTransform is ScaleTransform s && !s.IsFrozen)
            {
                return s;
            }

            s = new ScaleTransform(1, 1);
            el.RenderTransformOrigin = new Point(0.5, 0.5);
            el.RenderTransform = s;
            return s;
        }

        /// <summary>Появление: fade и сдвиг (по Y или X), с задержкой без скачков.</summary>
        public static void Enter(UIElement el, double delayMs, double ms = 280, double fromY = 16, double fromX = 0)
        {
            if (Reduced)
            {
                el.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, 150));
                return;
            }

            var t = EnsureTranslate(el);
            el.BeginAnimation(UIElement.OpacityProperty, Delayed(0, 1, delayMs, ms * 0.8, Out));
            if (fromY != 0) t.BeginAnimation(TranslateTransform.YProperty, Delayed(fromY, 0, delayMs, ms, Glide));
            if (fromX != 0) t.BeginAnimation(TranslateTransform.XProperty, Delayed(fromX, 0, delayMs, ms, Glide));
        }

        /// <summary>Уход: быстрое затухание (и сдвиг). done вызывается, только если анимацию не перебили.</summary>
        public static void Exit(UIElement el, double ms = 120, double toY = 0, Action done = null)
        {
            var fade = Anim(0, ms, In);
            if (done != null)
            {
                fade.Completed += (_, __) => done();
            }

            el.BeginAnimation(UIElement.OpacityProperty, fade);
            if (toY != 0)
            {
                EnsureTranslate(el).BeginAnimation(TranslateTransform.YProperty, Anim(toY, ms, In));
            }
        }
    }
}
