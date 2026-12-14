#nullable disable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Nautilus2027
{
    /// <summary>
    /// Sizes a tool's logging box so its bottom edge sits as far above the bottom of the tab area as the two-box tabs' boxes
    /// sit from its sides (see <see cref="BottomGap"/>), whatever is stacked above it, so the log boxes of every tab end at
    /// the same place:
    ///
    ///     &lt;TextBox local:LogBoxLayout.FillToBottom="True" ... /&gt;
    ///
    /// FileListTextBoxStyle sets it for every box that uses that style. The height is recomputed when the layout changes
    /// (tab shown, window or interface size changed, rows above shown or hidden); the box's own height never moves its top.
    /// Everything is measured inside the tab area, which Interface size scales as a whole, so the gap scales with the rest.
    /// </summary>
    public static class LogBoxLayout
    {
        /// <summary>Width of a log box on the two-box tabs (FileListTextBoxStyle).</summary>
        public const double TwoBoxWidth = 650;

        /// <summary>Smallest space left below a log box.</summary>
        public const double MinBottomGap = 12;

        /// <summary>
        /// Space left between the bottom of a log box and the bottom of the tab area: the same as the space at the sides of a
        /// two-box tab (each half of the tab area holds a <see cref="TwoBoxWidth"/> box, centred), about 44 at full size.
        /// </summary>
        public static double BottomGap(FrameworkElement host) => Math.Max(MinBottomGap, Math.Round((host.ActualWidth / 2 - TwoBoxWidth) / 2));

        /// <summary>Smallest height a log box is given, if the tab is too short.</summary>
        public const double MinHeight = 80;

        public static readonly DependencyProperty FillToBottomProperty = DependencyProperty.RegisterAttached(
            "FillToBottom", typeof(bool), typeof(LogBoxLayout), new PropertyMetadata(false, OnFillToBottomChanged));

        public static bool GetFillToBottom(DependencyObject element) => (bool)element.GetValue(FillToBottomProperty);

        public static void SetFillToBottom(DependencyObject element, bool value) => element.SetValue(FillToBottomProperty, value);

        private static void OnFillToBottomChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not FrameworkElement el) return;
            if ((bool)e.NewValue)
            {
                el.Loaded += OnLoaded;
                el.Unloaded += OnUnloaded;
                if (el.IsLoaded) OnLoaded(el, null);
            }
            else
            {
                el.Loaded -= OnLoaded;
                el.Unloaded -= OnUnloaded;
                el.LayoutUpdated -= Handler(el);
            }
        }

        // one LayoutUpdated handler per element (LayoutUpdated's sender is not the element), kept so it can be removed
        private static readonly DependencyProperty HandlerProperty = DependencyProperty.RegisterAttached(
            "Handler", typeof(EventHandler), typeof(LogBoxLayout), new PropertyMetadata(null));

        private static EventHandler Handler(FrameworkElement el)
        {
            if (el.GetValue(HandlerProperty) is EventHandler h) return h;
            h = (s, a) => Fit(el);
            el.SetValue(HandlerProperty, h);
            return h;
        }

        private static void OnLoaded(object sender, RoutedEventArgs e)
        {
            var el = (FrameworkElement)sender;
            el.LayoutUpdated -= Handler(el);
            el.LayoutUpdated += Handler(el);
            Fit(el);
        }

        private static void OnUnloaded(object sender, RoutedEventArgs e)
        {
            var el = (FrameworkElement)sender;
            el.LayoutUpdated -= Handler(el);
        }

        private static void Fit(FrameworkElement el)
        {
            if (!el.IsVisible) return;
            var host = Host(el);
            if (host == null || host.ActualHeight <= 0) return;
            double top;
            try { top = el.TranslatePoint(new Point(0, 0), host).Y; }
            catch (InvalidOperationException) { return; }   // not connected to the host yet
            double h = Math.Max(MinHeight, Math.Floor(host.ActualHeight - BottomGap(host) - top));
            if (double.IsNaN(el.Height) || Math.Abs(el.Height - h) > 0.5) el.Height = h;
        }

        /// <summary>The tab control the box is shown in (or the window, outside one).</summary>
        private static FrameworkElement Host(DependencyObject d)
        {
            FrameworkElement window = null;
            for (var p = Parent(d); p != null; p = Parent(p))
            {
                if (p is TabControl tc) return tc;
                if (p is Window w) window = w;
            }
            return window is Window win && win.Content is FrameworkElement content ? content : null;
        }

        private static DependencyObject Parent(DependencyObject d) =>
            d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
    }
}
