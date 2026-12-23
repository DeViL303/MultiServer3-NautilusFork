#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nautilus2027.Formats;

namespace Nautilus2027
{
    /// <summary>One thing in the wardrobe: a wearable, or any other object of the catalogue.</summary>
    internal sealed class WardrobeItem
    {
        public string Id, Name, Sub;
        /// <summary>"M", "F" or "M F" on the tile, when clothes for both bodies are listed.</summary>
        public string Body;
        public ClothingItem Wearable;
        public CatalogueEntry Entry => HomeCatalogue.IsLoaded ? HomeCatalogue.Find(Id) : null;
        public string Letter => Wearable?.Place ?? Sub ?? "?";

        public static WardrobeItem Of(ClothingItem i, bool sub) => new WardrobeItem { Id = i.Id, Name = i.Name, Sub = sub ? i.Place : null, Wearable = i };
        public static WardrobeItem Of(CatalogueEntry e)
        {
            var w = AvatarClothing.Find(e.Id);
            return new WardrobeItem { Id = e.Id, Name = e.Name.Length > 0 ? e.Name : e.Id, Sub = e.IsBundle ? "Bundle of " + e.Contains.Length : w?.Place ?? e.Category.Replace("-", ", "), Wearable = w };
        }
    }

    /// <summary>Item pictures ready to show: from disk or psho.me (Formats\HomeItems.cs), cut to what is in them, the latest few hundred kept in memory.</summary>
    internal static class PictureCache
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, (ImageSource Image, long Used)> Kept = new Dictionary<string, (ImageSource, long)>(StringComparer.OrdinalIgnoreCase);
        private static long _clock;

        public static ImageSource Ready(string id) { lock (Gate) { if (!Kept.TryGetValue(id, out var k)) return null; Kept[id] = (k.Image, ++_clock); return k.Image; } }
        public static void Clear() { lock (Gate) Kept.Clear(); }

        /// <summary>The picture, or null when there is none. small: at most 160 pixels high.</summary>
        public static async Task<ImageSource> Get(string id, bool small, Func<bool> wanted = null)
        {
            if (small) { var k = Ready(id); if (k != null) return k; }
            string file = await ItemPictures.Get(id, wanted).ConfigureAwait(false);
            if (file == null || (wanted != null && !wanted())) return null;
            var img = await Task.Run(() => Read(file, small ? 160 : 700)).ConfigureAwait(false);
            if (img != null && small)
                lock (Gate)
                {
                    Kept[id] = (img, ++_clock);
                    if (Kept.Count > 700) foreach (string old in Kept.OrderBy(x => x.Value.Used).Take(200).Select(x => x.Key).ToList()) Kept.Remove(old);
                }
            return img;
        }

        private static ImageSource Read(string file, int most)
        {
            try
            {
                BitmapSource b;
                using (var f = File.OpenRead(file)) b = new FormatConvertedBitmap(BitmapFrame.Create(f, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad), PixelFormats.Bgra32, null, 0);
                int w = b.PixelWidth, h = b.PixelHeight;
                if (w > 4096 || h > 4096) return null;
                var px = new byte[w * h * 4];
                b.CopyPixels(px, w * 4, 0);
                int x0 = w, x1 = -1, y0 = h, y1 = -1;
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (px[(y * w + x) * 4 + 3] > 12) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
                if (x1 < 0) return null;
                int pad = Math.Max(2, (y1 - y0) / 24);
                x0 = Math.Max(0, x0 - pad); y0 = Math.Max(0, y0 - pad); x1 = Math.Min(w - 1, x1 + pad); y1 = Math.Min(h - 1, y1 + pad);
                BitmapSource cut = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
                cut = new CroppedBitmap(cut, new Int32Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1));
                double s = Math.Min(1, most / (double)Math.Max(cut.PixelWidth, cut.PixelHeight));
                if (s < 1) cut = new TransformedBitmap(cut, new ScaleTransform(s, s));
                // a plain copy, so the big original isn't kept alive
                int cw = cut.PixelWidth, ch = cut.PixelHeight;
                var small = new byte[cw * ch * 4];
                new FormatConvertedBitmap(cut, PixelFormats.Bgra32, null, 0).CopyPixels(small, cw * 4, 0);
                var done = BitmapSource.Create(cw, ch, 96, 96, PixelFormats.Bgra32, null, small, cw * 4);
                done.Freeze();
                return done;
            }
            catch (Exception ex) when (ex is IOException || ex is NotSupportedException || ex is FileFormatException || ex is ArgumentException || ex is UnauthorizedAccessException || ex is System.Runtime.InteropServices.COMException)
            {
                DebugLog.Error("Avatar items", file, ex);
                try { File.Delete(file); } catch (Exception e2) when (e2 is IOException || e2 is UnauthorizedAccessException) { }       // damaged: fetch it again next time
                return null;
            }
        }
    }

    /// <summary>
    /// A scrolling grid of item pictures. Only the tiles in view exist, so tens of thousands of items are no problem. Click selects,
    /// double-click or Enter opens, dragging starts a drag and drop, Ctrl + wheel changes the size.
    /// </summary>
    internal sealed class ItemTiles : Grid
    {
        public const string DragFormat = "NautilusWardrobeItem";

        private readonly Canvas _canvas = new Canvas { ClipToBounds = true, Background = Brushes.Transparent };
        private readonly ScrollBar _bar = new ScrollBar { Orientation = Orientation.Vertical, SmallChange = 40, Visibility = Visibility.Collapsed };
        private readonly TextBlock _note = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0x90, 0x90, 0x90)), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14), IsHitTestVisible = false };
        private readonly List<Tile> _tiles = new List<Tile>();
        private IReadOnlyList<WardrobeItem> _items = Array.Empty<WardrobeItem>();
        private int _selected = -1;
        private double _size = 86;
        private Point? _press;

        public event Action<WardrobeItem> Opened;
        public event Action SelectionChanged;
        /// <summary>Called for the menu of a tile that is right-clicked.</summary>
        public Func<WardrobeItem, ContextMenu> Menu;
        public Func<string, bool> IsWorn = id => false;

        public ItemTiles()
        {
            Focusable = true;
            FocusVisualStyle = null;
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            SetColumn(_bar, 1);
            Children.Add(_canvas); Children.Add(_note); Children.Add(_bar);
            _bar.ValueChanged += (s, e) => Place();
            _canvas.SizeChanged += (s, e) => { int top = FirstShown; Measure(); ScrollTo(top); Place(); };
            IsVisibleChanged += (s, e) => { if (IsVisible) Place(); };
        }

        public IReadOnlyList<WardrobeItem> Items => _items;
        public WardrobeItem Selected => _selected >= 0 && _selected < _items.Count ? _items[_selected] : null;
        public string Note { get => _note.Text; set => _note.Text = value; }

        public void Show(IReadOnlyList<WardrobeItem> items)
        {
            string keep = Selected?.Id;
            _items = items;
            _selected = -1;
            if (items.Count == 1) _selected = 0;
            else if (keep != null) for (int i = 0; i < items.Count; i++) if (items[i].Id == keep) { _selected = i; break; }
            Measure();
            _bar.Value = 0;
            Place();
            SelectionChanged?.Invoke();
        }

        public void Select(int index)
        {
            if (_items.Count == 0) return;
            _selected = Math.Max(0, Math.Min(_items.Count - 1, index));
            double top = _selected / Columns * RowHeight;
            if (top < _bar.Value) _bar.Value = top;
            else if (top + RowHeight > _bar.Value + _canvas.ActualHeight) _bar.Value = top + RowHeight - _canvas.ActualHeight;
            Place();
            SelectionChanged?.Invoke();
        }

        /// <summary>Redraws the marks (worn, selected), and looks for pictures again.</summary>
        public void Refresh() => Place(true);

        private int Columns => Math.Max(1, (int)((_canvas.ActualWidth + 1) / _size));
        private double Cell => _canvas.ActualWidth / Columns;
        private double RowHeight => _size * 0.78 + 30;
        private int FirstShown => (int)(_bar.Value / RowHeight + 0.5) * Columns;

        private void Measure()
        {
            int rows = (_items.Count + Columns - 1) / Columns;
            double all = rows * RowHeight, view = _canvas.ActualHeight;
            _bar.Maximum = Math.Max(0, all - view);
            _bar.ViewportSize = view; _bar.LargeChange = Math.Max(40, view - RowHeight / 2);
            _bar.Visibility = all > view + 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ScrollTo(int index) => _bar.Value = Math.Min(_bar.Maximum, index / Columns * RowHeight);

        private void Place(bool again = false)
        {
            if (_canvas.ActualWidth < 20 || _canvas.ActualHeight < 10) return;
            int cols = Columns, first = (int)(_bar.Value / RowHeight) * cols, rows = (int)Math.Ceiling(_canvas.ActualHeight / RowHeight) + 1, last = Math.Min(_items.Count, first + rows * cols);
            // tiles keep their item while it stays in view, so pictures don't flicker
            var free = new Stack<Tile>(_tiles.Where(t => t.Index < first || t.Index >= last || t.Index >= _items.Count || !ReferenceEquals(t.Item, _items[t.Index])));
            foreach (var t in free) t.Index = -1;
            var have = _tiles.Where(t => t.Index >= 0).ToDictionary(t => t.Index);
            for (int i = first; i < last; i++)
            {
                if (!have.TryGetValue(i, out var t))
                {
                    if (free.Count > 0) t = free.Pop(); else { t = new Tile(this); _tiles.Add(t); _canvas.Children.Add(t); }
                    t.Set(i, _items[i]);
                }
                else if (again) t.Look();
                t.Width = Cell - 4; t.Height = RowHeight - 4;
                Canvas.SetLeft(t, (i % cols) * Cell + 2);
                Canvas.SetTop(t, i / cols * RowHeight - _bar.Value + 2);
                t.Mark(i == _selected, IsWorn(_items[i].Id));
                t.Visibility = Visibility.Visible;
            }
            foreach (var t in free) { t.Set(-1, null); t.Visibility = Visibility.Collapsed; }
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            e.Handled = true;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                int at = FirstShown;
                _size = Math.Max(58, Math.Min(190, _size * (e.Delta > 0 ? 1.15 : 1 / 1.15)));
                Measure(); ScrollTo(at); Place();
            }
            else _bar.Value = Math.Max(0, Math.Min(_bar.Maximum, _bar.Value - e.Delta * 0.7));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int page = Math.Max(1, (int)(_canvas.ActualHeight / RowHeight)) * Columns;
            int to = e.Key == Key.Left ? _selected - 1 : e.Key == Key.Right ? _selected + 1 : e.Key == Key.Up ? _selected - Columns : e.Key == Key.Down ? _selected + Columns
                : e.Key == Key.PageUp ? _selected - page : e.Key == Key.PageDown ? _selected + page : e.Key == Key.Home ? 0 : e.Key == Key.End ? _items.Count - 1 : int.MinValue;
            if (to != int.MinValue) { Select(to); e.Handled = true; }
            else if (e.Key == Key.Enter && Selected != null) { Opened?.Invoke(Selected); e.Handled = true; }
        }

        private void Down(Tile t, MouseButtonEventArgs e)
        {
            var item = t.Item;
            if (item == null) return;
            Focus();
            if (_selected != t.Index) Select(t.Index);
            if (e.ChangedButton == MouseButton.Left)
            {
                if (e.ClickCount == 2) { _press = null; Opened?.Invoke(item); }
                else { _press = e.GetPosition(this); t.CaptureMouse(); }     // so a quick drag isn't missed
            }
            e.Handled = true;
        }

        private void Move(Tile t, MouseEventArgs e)
        {
            if (_press == null) return;
            if (e.LeftButton != MouseButtonState.Pressed) { _press = null; t.ReleaseMouseCapture(); return; }
            var d = e.GetPosition(this) - _press.Value;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _press = null;
            t.ReleaseMouseCapture();
            var item = t.Item;
            if (item != null) DragDrop.DoDragDrop(t, new DataObject(DragFormat, item.Id), DragDropEffects.Copy | DragDropEffects.Move);
        }

        private sealed class Tile : Border
        {
            private readonly ItemTiles _owner;
            private readonly Image _image = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(3, 3, 3, 1) };
            private readonly TextBlock _name = new TextBlock { FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8)), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Height = 26, LineHeight = 12.5, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Margin = new Thickness(2, 0, 2, 0) };
            private readonly TextBlock _letter = new TextBlock { FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(0x60, 0x60, 0x60)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            private readonly Border _worn = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 4, 0), Visibility = Visibility.Collapsed };
            private readonly TextBlock _body = new TextBlock { FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White };
            private readonly Border _bodyBack = new Border { Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), CornerRadius = new CornerRadius(3), Padding = new Thickness(3, 0, 3, 1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(3, 3, 0, 0), Visibility = Visibility.Collapsed };
            private static readonly Brush Plain = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), Over = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2C));
            private int _turn;
            private bool _selected;
            public int Index = -1;
            public WardrobeItem Item;

            public Tile(ItemTiles owner)
            {
                _owner = owner;
                CornerRadius = new CornerRadius(3);
                BorderThickness = new Thickness(1);
                Background = Plain;
                Cursor = Cursors.Hand;
                RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
                var g = new Grid();
                g.RowDefinitions.Add(new RowDefinition());
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                SetRow(_name, 1);
                g.Children.Add(_letter); g.Children.Add(_image); g.Children.Add(_name); g.Children.Add(_worn); g.Children.Add(_bodyBack);
                _bodyBack.Child = _body;
                Child = g;
                _worn.SetBinding(BackgroundProperty, Theme());
                MouseEnter += (s, e) => Background = Over;
                MouseLeave += (s, e) => Background = Plain;
                MouseDown += (s, e) => _owner.Down(this, e);
                MouseMove += (s, e) => _owner.Move(this, e);
                MouseLeftButtonUp += (s, e) => { _owner._press = null; if (IsMouseCaptured) ReleaseMouseCapture(); };
                MouseRightButtonUp += (s, e) =>
                {
                    var m = Item == null ? null : _owner.Menu?.Invoke(Item);
                    if (m == null) return;
                    m.PlacementTarget = this; m.IsOpen = true; e.Handled = true;
                };
            }

            private static System.Windows.Data.Binding Theme() => new System.Windows.Data.Binding("SelectedThemeColor") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Window), 1) };

            public void Set(int index, WardrobeItem item)
            {
                Index = index; Item = item; _turn++;
                _image.Source = null;
                if (item == null) return;
                _name.Text = item.Name;
                _letter.Text = item.Letter;
                _body.Text = item.Body ?? "";
                _bodyBack.Visibility = string.IsNullOrEmpty(item.Body) ? Visibility.Collapsed : Visibility.Visible;
                string fits = item.Body == "M" ? "\nFor the male body" : item.Body == "F" ? "\nFor the female body" : item.Body != null ? "\nFor both bodies" : "";
                ToolTip = item.Name + (item.Sub != null ? "\n" + item.Sub : "") + fits + "\n" + item.Id;
                Look();
            }

            public async void Look()
            {
                if (_image.Source != null || Item == null) return;
                int turn = _turn;
                var item = Item;
                var img = PictureCache.Ready(item.Id);
                if (img == null)
                {
                    await Task.Delay(60);        // scrolled past already?
                    if (turn != _turn) return;
                    img = await PictureCache.Get(item.Id, true, () => Volatile.Read(ref _turn) == turn);
                }
                await Dispatcher.InvokeAsync(() => { if (turn == _turn && img != null) { _image.Source = img; _letter.Text = ""; } });
            }

            public void Mark(bool selected, bool worn)
            {
                _worn.Visibility = worn ? Visibility.Visible : Visibility.Collapsed;
                if (_selected == selected && BorderBrush != null) return;
                _selected = selected;
                if (selected) SetBinding(BorderBrushProperty, Theme());
                else { System.Windows.Data.BindingOperations.ClearBinding(this, BorderBrushProperty); BorderBrush = Brushes.Black; }
            }
        }
    }
}
