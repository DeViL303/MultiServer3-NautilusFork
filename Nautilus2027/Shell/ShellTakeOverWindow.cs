#nullable disable
using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Nautilus2027
{
    /// <summary>
    /// Asked when Nautilus opens and the "Nautilus Tools" right-click menu was set up by another copy (usually a previous
    /// version in another folder) that still exists: should the menu run this copy instead?
    /// </summary>
    internal sealed class ShellTakeOverWindow : ThemedWindow
    {
        /// <summary>True when the user chose to switch the menu to this copy.</summary>
        public bool UseThisCopy { get; private set; }

        /// <summary>False when the window was just closed (X): ask again next time.</summary>
        public bool Decided { get; private set; }

        public ShellTakeOverWindow(string otherExe)
        {
            string thisExe = Environment.ProcessPath ?? "";
            Version otherVersion = VersionOf(otherExe), thisVersion = VersionOf(thisExe);
            int compare = otherVersion != null && thisVersion != null ? otherVersion.CompareTo(thisVersion) : 0;
            string kind = compare < 0 ? "a previous version" : compare > 0 ? "a newer version" : "another copy";

            Title = "Explorer Right-Click Menu";
            Width = 600;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var root = new StackPanel { Margin = new Thickness(16, 10, 16, 14) };

            var heading = new TextBlock
            {
                Text = "The right-click menu was set up by " + kind + " of Nautilus",
                FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap,
            };
            ThemeText(heading);
            root.Children.Add(heading);

            root.Children.Add(new TextBlock
            {
                Text = "You added the \"Nautilus Tools\" menu to Explorer's right-click menu from " + kind + " of Nautilus installed in " +
                       "another folder, so right-clicking a file still runs that one, not this one.",
                Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap,
            });

            var info = new Grid { Margin = new Thickness(0, 10, 0, 10) };
            info.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            AddRow(info, 0, "Menu runs:", otherVersion, otherExe);
            AddRow(info, 1, "This copy:", thisVersion, thisExe);
            root.Children.Add(new Border { Background = PanelBack, Padding = new Thickness(10, 8, 10, 8), Child = info, Margin = new Thickness(0, 10, 0, 10) });

            root.Children.Add(new TextBlock
            {
                Text = "Switch the menu to this copy? The same file types keep the menu.",
                Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap,
            });
            root.Children.Add(new TextBlock
            {
                Text = "Keep the Other: this copy won't ask again. You can switch any time with Settings > Explorer Right-Click Menu > Set Up.",
                Foreground = DimText, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
            });

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var keep = AppButton("Keep the Other", (s, e) => { Decided = true; UseThisCopy = false; DialogResult = false; });
            var use = AppButton("Use This Copy", (s, e) => { Decided = true; UseThisCopy = true; DialogResult = true; });
            keep.MinWidth = 130;
            use.MinWidth = 130;
            use.Margin = new Thickness(8, 0, 0, 0);
            use.IsDefault = true;
            buttons.Children.Add(keep);
            buttons.Children.Add(use);
            root.Children.Add(buttons);

            Body = root;
        }

        private void AddRow(Grid grid, int row, string label, Version version, string path)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = new TextBlock { Text = label, Foreground = DimText, Margin = new Thickness(0, row == 0 ? 0 : 6, 12, 0) };
            Grid.SetRow(l, row);
            grid.Children.Add(l);
            var v = new StackPanel { Margin = new Thickness(0, row == 0 ? 0 : 6, 0, 0) };
            v.Children.Add(new TextBlock { Text = version != null ? "Nautilus v" + version.ToString(3) : "Nautilus (version unknown)", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold });
            v.Children.Add(new TextBlock { Text = path, Foreground = DimText, FontSize = 11, TextWrapping = TextWrapping.Wrap });
            Grid.SetRow(v, row);
            Grid.SetColumn(v, 1);
            grid.Children.Add(v);
        }

        private static Version VersionOf(string exe)
        {
            try
            {
                if (string.IsNullOrEmpty(exe) || !System.IO.File.Exists(exe)) return null;
                var info = FileVersionInfo.GetVersionInfo(exe);
                return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, Math.Max(0, info.FilePrivatePart));
            }
            catch (Exception) { return null; }
        }
    }
}
