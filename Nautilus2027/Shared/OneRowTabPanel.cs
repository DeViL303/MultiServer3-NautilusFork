#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Nautilus2027
{
    /// <summary>
    /// Holds the main window's tabs in exactly one row, however many there are. The TabItem style gives each tab only a sliver of
    /// padding; this panel shares the free width out evenly as extra padding (up to MaxExtra a side). When even the bare tabs are
    /// too wide, all of them are scaled down together until they fit. It never starts a second row.
    /// </summary>
    public sealed class OneRowTabPanel : Panel
    {
        /// <summary>Most extra space on each side of a tab's text, so a few tabs don't get stretched across the window.</summary>
        private const double MaxExtra = 6;

        private double _extra;

        private List<UIElement> Shown() => InternalChildren.OfType<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToList();

        protected override Size MeasureOverride(Size available)
        {
            _extra = 0;
            foreach (UIElement c in InternalChildren) c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var tabs = Shown();
            if (tabs.Count == 0) return new Size(0, 0);

            double width = tabs.Sum(t => t.DesiredSize.Width), room = available.Width;
            if (double.IsInfinity(room)) return new Size(width, tabs.Max(t => t.DesiredSize.Height));

            // each tab by its own scale: one that was hidden (in Settings) still has the scale of when it was last shown
            double natural = tabs.Sum(t => t.DesiredSize.Width / ScaleOf(t)), wanted = natural <= room ? 1 : Math.Floor(room / natural * 1000) / 1000;
            if (tabs.Any(t => Math.Abs(wanted - ScaleOf(t)) > 0.0005))
            {
                foreach (UIElement t in tabs)
                {
                    ((FrameworkElement)t).LayoutTransform = wanted >= 1 ? Transform.Identity : new ScaleTransform(wanted, wanted);
                    t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                }
                width = tabs.Sum(t => t.DesiredSize.Width);
            }
            _extra = Math.Max(0, Math.Min(MaxExtra, (room - width) / (2 * tabs.Count)));
            return new Size(Math.Min(room, width + 2 * _extra * tabs.Count), tabs.Max(t => t.DesiredSize.Height));
        }

        private static double ScaleOf(UIElement tab) => (tab as FrameworkElement)?.LayoutTransform is ScaleTransform s && s.ScaleX > 0 ? s.ScaleX : 1;

        protected override Size ArrangeOverride(Size final)
        {
            double x = 0;
            foreach (UIElement c in InternalChildren)
            {
                double w = c.Visibility == Visibility.Collapsed ? 0 : c.DesiredSize.Width + 2 * _extra;
                c.Arrange(new Rect(x, 0, w, final.Height));
                x += w;
            }
            return final;
        }
    }
}
