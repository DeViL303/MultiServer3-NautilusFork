#nullable disable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Nautilus2027
{
    /// <summary>
    /// Gives a setting's text label the same hover tooltip as the setting itself (radio button, toggle, drop-down, text
    /// box, slider), so hovering "Timestamp:" shows what hovering its box shows. A label is a TextBlock (or Label) that
    /// sits just before the setting in the same panel; labels that already have their own tooltip keep it.
    /// Hooked once for every tab and window when it loads (see App.OnStartup).
    /// </summary>
    internal static class LabelToolTips
    {
        public static void Register()
        {
            EventManager.RegisterClassHandler(typeof(UserControl), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded));
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded));
        }

        private static void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is DependencyObject d)
                try { Apply(d); }
                catch (Exception) { }   // only a convenience: never let it break a tab
        }

        /// <summary>Copies tooltips from settings to their labels under <paramref name="root"/>.</summary>
        public static void Apply(DependencyObject root)
        {
            if (root is Panel panel)
            {
                var kids = panel.Children;
                for (int i = 0; i < kids.Count; i++)
                {
                    if (!IsLabel(kids[i], out var label)) continue;
                    // the next element that isn't a spacer is the setting this label names
                    for (int j = i + 1; j < kids.Count; j++)
                    {
                        if (kids[j] is FrameworkElement next && next.Visibility == Visibility.Collapsed) continue;
                        if (IsSetting(kids[j]) is object tip) label.ToolTip = tip;
                        break;
                    }
                }
            }
            int n = VisualTreeHelper.GetChildrenCount(root);
            if (n > 0)
                for (int i = 0; i < n; i++) Apply(VisualTreeHelper.GetChild(root, i));
            else if (root is Panel p2)   // not laid out yet: walk the panel's children directly
                foreach (var c in p2.Children) if (c is DependencyObject cd) Apply(cd);
        }

        private static bool IsLabel(object o, out FrameworkElement label)
        {
            label = o as FrameworkElement;
            if (label == null || label.ToolTip != null) return false;
            if (o is TextBlock tb) return !string.IsNullOrWhiteSpace(tb.Text);
            return o is Label;
        }

        /// <summary>The setting's tooltip, as text a label can show, or null if <paramref name="o"/> isn't a setting with one.</summary>
        private static object IsSetting(object o)
        {
            if (!(o is ToggleButton || o is ComboBox || o is TextBox || o is RangeBase || o is PasswordBox)) return null;
            var tip = ((FrameworkElement)o).ToolTip;
            return tip is ToolTip t ? t.Content as string : tip as string;
        }
    }
}
