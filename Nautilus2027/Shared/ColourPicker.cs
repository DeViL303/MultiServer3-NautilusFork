#nullable disable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Nautilus2027
{
    /// <summary>A small pop-up colour chooser: a hue bar and a field for how strong and how bright the colour is. Changes are reported live.</summary>
    internal sealed class ColourPicker
    {
        private const double W = 210, H = 150, Bar = 16;
        private readonly Popup _popup;
        private readonly Rectangle _hueFill;
        private readonly Ellipse _spot;
        private readonly Border _mark;
        private double _h, _s, _v;
        private Action<Color> _changed;

        public ColourPicker()
        {
            var field = new Canvas { Width = W, Height = H, Cursor = Cursors.Cross, ClipToBounds = true, Background = Brushes.Transparent };
            _hueFill = new Rectangle { Width = W, Height = H };
            var white = new Rectangle { Width = W, Height = H, Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) };
            var black = new Rectangle { Width = W, Height = H, Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) };
            _spot = new Ellipse { Width = 12, Height = 12, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };
            field.Children.Add(_hueFill); field.Children.Add(white); field.Children.Add(black); field.Children.Add(_spot);
            Track(field, p => { _s = p.X / W; _v = 1 - p.Y / H; }, W, H);

            var stops = new GradientStopCollection();
            for (int i = 0; i <= 6; i++) stops.Add(new GradientStop(FromHsv(i * 60, 1, 1), i / 6.0));
            var bar = new Canvas { Width = W, Height = Bar, Margin = new Thickness(0, 8, 0, 0), Cursor = Cursors.SizeWE, Background = new LinearGradientBrush(stops, 0) };
            _mark = new Border { Width = 4, Height = Bar + 4, Background = Brushes.White, BorderBrush = Brushes.Black, BorderThickness = new Thickness(0.5), IsHitTestVisible = false };
            Canvas.SetTop(_mark, -2);
            bar.Children.Add(_mark);
            Track(bar, p => _h = Math.Min(359.9, p.X / W * 360), W, Bar);

            var panel = new StackPanel { Margin = new Thickness(10) };
            panel.Children.Add(field);
            panel.Children.Add(bar);
            _popup = new Popup
            {
                StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, VerticalOffset = 4,
                Child = new Border { Background = new SolidColorBrush(Color.FromRgb(0x24, 0x24, 0x24)), BorderBrush = Brushes.Black, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = panel },
            };
        }

        public void Open(UIElement target, Color start, Action<Color> changed)
        {
            _changed = null;
            ToHsv(start, out _h, out _s, out _v);
            Place();
            _popup.PlacementTarget = target;
            _changed = changed;
            _popup.IsOpen = true;
        }

        private void Track(Canvas c, Action<Point> set, double w, double h)
        {
            void Take(MouseEventArgs e)
            {
                var p = e.GetPosition(c);
                set(new Point(Math.Max(0, Math.Min(w, p.X)), Math.Max(0, Math.Min(h, p.Y))));
                Place();
                _changed?.Invoke(FromHsv(_h, _s, _v));
            }
            c.MouseLeftButtonDown += (s, e) => { c.CaptureMouse(); Take(e); e.Handled = true; };
            c.MouseMove += (s, e) => { if (c.IsMouseCaptured) Take(e); };
            c.MouseLeftButtonUp += (s, e) => c.ReleaseMouseCapture();
        }

        private void Place()
        {
            _hueFill.Fill = new SolidColorBrush(FromHsv(_h, 1, 1));
            Canvas.SetLeft(_spot, _s * W - 6);
            Canvas.SetTop(_spot, (1 - _v) * H - 6);
            Canvas.SetLeft(_mark, _h / 360 * W - 2);
        }

        public static Color FromHsv(double h, double s, double v)
        {
            h = (h % 360 + 360) % 360 / 60;
            double F(double n) { double k = (n + h) % 6; return v - v * s * Math.Max(0, Math.Min(1, Math.Min(k, 4 - k))); }
            return Color.FromRgb((byte)Math.Round(F(5) * 255), (byte)Math.Round(F(3) * 255), (byte)Math.Round(F(1) * 255));
        }

        public static void ToHsv(Color c, out double h, out double s, out double v)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
            v = max;
            s = max <= 0 ? 0 : d / max;
            h = d <= 0 ? 0 : max == r ? 60 * ((g - b) / d) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }
    }
}
