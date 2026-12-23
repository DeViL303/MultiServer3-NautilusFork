#nullable disable
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Nautilus2027.Formats;

namespace Nautilus2027
{
    /// <summary>Everything the catalogue knows about an item, with its picture, its files and, for a bundle, what is in it.</summary>
    internal sealed class ItemDetailsWindow : ThemedWindow
    {
        private static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(0xA0, 0xA0, 0xA0)), Text = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8));

        /// <param name="wear">Puts an item on (null when it can't be worn).</param>
        /// <param name="save">Saves an item's SDAT.</param>
        public ItemDetailsWindow(WardrobeItem item, Action<WardrobeItem> wear, Action<WardrobeItem> save, Func<WardrobeItem, ContextMenu> menu, Func<string, bool> worn)
        {
            var e = item.Entry;
            Title = item.Name;
            Width = 620; Height = e != null && e.Contains.Length > 0 ? 640 : 480; MinWidth = 440; MinHeight = 340;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var root = new DockPanel { Margin = new Thickness(12, 4, 12, 12) };
            var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            void Add(string text, string tip, Action click)
            {
                var b = new Button { Content = "  " + text + "  ", ToolTip = tip, Height = 24, FontSize = 11.5, Margin = new Thickness(0, 0, 6, 0) };
                b.SetResourceReference(StyleProperty, "DarkModeButtonSmallStyle");
                b.Click += (s, a) => click();
                buttons.Children.Add(b);
            }
            bool bundle = e != null && e.Contains.Length > 0;
            if (item.Wearable != null || bundle) Add(bundle ? "Wear All" : "Wear", bundle ? "Put on everything in the bundle that fits" : "Put it on", () => wear(item));
            Add("Copy UUID", item.Id, () => { try { Clipboard.SetText(item.Id); } catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException) { } });
            if (e != null && e.Category != "NoSDAT") Add("Save SDAT", "Download the item's SDAT from the PSHome Cache Depot and save it", () => save(item));

            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            top.ColumnDefinitions.Add(new ColumnDefinition());
            var picture = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(8) };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            var none = new TextBlock { Text = "No picture", Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            var frame = new Border { Background = PanelBack, CornerRadius = new CornerRadius(3), MinHeight = 210, MaxHeight = 330, VerticalAlignment = VerticalAlignment.Top, Child = new Grid { Children = { none, picture } } };
            top.Children.Add(frame);
            var facts = new StackPanel { Margin = new Thickness(14, 0, 0, 0) };
            facts.Children.Add(new TextBlock { Text = item.Name, FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            if (!string.IsNullOrEmpty(e?.Description)) facts.Children.Add(new TextBlock { Text = e.Description, Foreground = Text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            void Fact(string name, string value)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                var line = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                line.Children.Add(new TextBlock { Text = name, Width = 84, Foreground = Dim, FontSize = 11.5 });
                var box = new TextBox { Text = value, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = Text, FontSize = 11.5, Padding = new Thickness(0), TextWrapping = TextWrapping.Wrap };
                line.Children.Add(box);
                facts.Children.Add(line);
            }
            Fact("Place", item.Wearable?.Place ?? item.Sub);
            if (item.Wearable != null) Fact("Made for", item.Wearable.Female ? "Female avatars" : "Male avatars");
            Fact("UUID", item.Id);
            if (e != null)
            {
                Fact("Category", e.Category);
                Fact("Maker", e.Maker);
                Fact("Author", e.Author);
                Fact("First seen", e.FirstSeen);
                Fact("How to get", e.Source);
                Fact("Version", e.Version);
                Fact("HDK", e.Hdk);
                if (e.Size > 0) Fact("SDAT size", e.Size >= 1048576 ? $"{e.Size / 1048576.0:0.0} MB" : $"{e.Size / 1024.0:0} KB");
            }
            string folder = HomeItems.Folder(item.Id);
            if (folder != null)
            {
                Add("Open Folder", "The item's unpacked files in the temp folder", () => { try { Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true }); } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException) { } });
                var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                Fact("Files", string.Join("\n", files.Select(Path.GetFileName)));
            }
            else if (HomeItems.Problem(item.Id) is string why) Fact("Not here", why);
            var scroll = new ScrollViewer { Content = facts, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetColumn(scroll, 1);
            top.Children.Add(scroll);

            if (bundle)
            {
                var tiles = new ItemTiles { Height = 236, Menu = menu, IsWorn = worn };
                tiles.Show(e.Contains.Select(id => HomeCatalogue.Find(id) is CatalogueEntry x ? WardrobeItem.Of(x) : new WardrobeItem { Id = id, Name = id, Sub = "Unknown", Wearable = AvatarClothing.Find(id) }).ToList());
                tiles.Opened += i => { if (i.Wearable != null) { wear(i); tiles.Refresh(); } };
                var box = new Border { Background = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)), CornerRadius = new CornerRadius(3), Child = tiles, Margin = new Thickness(0, 10, 0, 0) };
                DockPanel.SetDock(box, Dock.Bottom);
                root.Children.Add(box);
            }
            root.Children.Add(top);
            Body = root;
            Loaded += async (s, a) =>
            {
                var img = await PictureCache.Get(item.Id, false);
                Dispatcher.Invoke(() => { picture.Source = img; none.Visibility = img == null ? Visibility.Visible : Visibility.Collapsed; });
            };
            PreviewKeyDown += (s, a) => { if (a.Key == System.Windows.Input.Key.Escape) Close(); };
        }
    }
}
