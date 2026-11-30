using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;

namespace Playnite.FullscreenApp.Controls
{
    /// <summary>
    /// Single horizontal row of tiles. The selected tile is always placed at <see cref="AnchorX"/>,
    /// the rest of the row slides around it (console home screen style).
    /// Tile sizes come from the item templates (they animate their own size on selection).
    /// </summary>
    public class PsRowPanel : Panel
    {
        public static readonly DependencyProperty AnchorXProperty = DependencyProperty.Register(
            nameof(AnchorX), typeof(double), typeof(PsRowPanel),
            new FrameworkPropertyMetadata(168.0, FrameworkPropertyMetadataOptions.AffectsArrange));

        public static readonly DependencyProperty GapProperty = DependencyProperty.Register(
            nameof(Gap), typeof(double), typeof(PsRowPanel),
            new FrameworkPropertyMetadata(8.0, FrameworkPropertyMetadataOptions.AffectsArrange));

        public static readonly DependencyProperty ShiftProperty = DependencyProperty.Register(
            nameof(Shift), typeof(double), typeof(PsRowPanel),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsArrange));

        public double AnchorX { get => (double)GetValue(AnchorXProperty); set => SetValue(AnchorXProperty, value); }
        public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }
        public double Shift { get => (double)GetValue(ShiftProperty); set => SetValue(ShiftProperty, value); }

        private Selector owner;
        private int lastIndex = -1;
        private double[] lastXs = new double[0];
        public static double SlideMs = 240;

        public PsRowPanel()
        {
            Loaded += (_, __) =>
            {
                owner = ItemsControl.GetItemsOwner(this) as Selector;
                if (owner != null)
                {
                    owner.SelectionChanged -= Owner_SelectionChanged;
                    owner.SelectionChanged += Owner_SelectionChanged;
                    lastIndex = owner.SelectedIndex;
                }
            };
            Unloaded += (_, __) =>
            {
                if (owner != null)
                {
                    owner.SelectionChanged -= Owner_SelectionChanged;
                }
            };
        }

        private void Owner_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var newIndex = owner.SelectedIndex;
            if (lastIndex >= 0 && newIndex >= 0 && newIndex != lastIndex && newIndex < lastXs.Length && IsLoaded)
            {
                // Start from where the new tile actually is on screen right now (including a running
                // animation), so the row continues without a jump and glides into the slot.
                var from = lastXs[newIndex] - AnchorX;
                if (Math.Abs(from) > 600)
                {
                    from = Math.Sign(from) * 600;
                }

                var anim = new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(SlideMs))
                {
                    EasingFunction = NexusMotion.Glide
                };
                BeginAnimation(ShiftProperty, anim, HandoffBehavior.SnapshotAndReplace);
            }
            else
            {
                BeginAnimation(ShiftProperty, null);
                Shift = 0;
            }

            lastIndex = newIndex;
            InvalidateArrange();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            double maxH = 0;
            double totalW = 0;
            foreach (UIElement child in InternalChildren)
            {
                child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
                maxH = Math.Max(maxH, child.DesiredSize.Height);
                totalW += child.DesiredSize.Width + Gap;
            }

            var w = double.IsInfinity(availableSize.Width) ? totalW : availableSize.Width;
            var h = double.IsInfinity(availableSize.Height) ? maxH : availableSize.Height;
            return new Size(w, h);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var count = InternalChildren.Count;
            if (count == 0)
            {
                return finalSize;
            }

            var sel = owner?.SelectedIndex ?? 0;
            if (sel < 0 || sel >= count)
            {
                sel = 0;
            }

            // x of the selected item is AnchorX; walk left and right from it.
            var x = AnchorX + Shift;
            var xs = new double[count];
            xs[sel] = x;
            for (int i = sel - 1; i >= 0; i--)
            {
                x -= InternalChildren[i].DesiredSize.Width + Gap;
                xs[i] = x;
            }

            x = xs[sel];
            for (int i = sel + 1; i < count; i++)
            {
                x += InternalChildren[i - 1].DesiredSize.Width + Gap;
                xs[i] = x;
            }

            for (int i = 0; i < count; i++)
            {
                var child = InternalChildren[i];
                var size = child.DesiredSize;
                child.Arrange(new Rect(xs[i], 0, size.Width, size.Height));
            }

            lastXs = xs;

            return finalSize;
        }
    }
}
