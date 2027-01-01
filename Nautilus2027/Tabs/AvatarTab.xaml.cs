#nullable disable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Nautilus2027.Formats;
using Path = System.IO.Path;

namespace Nautilus2027
{
    // "Avatar" tab: opens, edits and saves PlayStation Home avatars (.AVTR): every appearance setting and colour, the clothing and
    // the collections (Formats/AvatarFile.cs, Formats/AvatarClothing.cs). The rows of sliders are built in code from
    // AvatarControls when the tab is first shown, so starting Nautilus isn't slowed down.
    public partial class AvatarTab : UserControl
    {
        private static MainWindow Main => MainWindow.Instance;
        private static string PresetFolder => Path.Combine(AvatarClothing.DataFolder, "presets");
        public static readonly string[] AvatarExtensions = { ".avtr", ".json" };

        // the avatar being edited
        private AvatarFile _doc = new AvatarFile();
        private AvatarFile _opened = new AvatarFile();   // as opened / made: what Reset goes back to
        private AvatarFile _saved;                       // as last saved or opened, to know about unsaved changes
        private string _path;
        private AvatarPart _filePart = AvatarPart.Everything;

        private readonly List<AvatarFile> _undo = new List<AvatarFile>(), _redo = new List<AvatarFile>();
        private string _lastEdit;
        private DateTime _lastEditAt;

        private bool _built, _loading, _namesReady;
        private readonly CheckBox _keepHeritage, _pastLimits;
        private readonly ColourPicker _picker = new ColourPicker();
        private string _wornShown;

        public AvatarTab()
        {
            InitializeComponent();
            _keepHeritage = new CheckBox
            {
                Content = "Keep at 100%", IsChecked = true, FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "The heritage values are shares of a mix and should add up to 100. With this on, moving one takes from or gives to the others, as in the game.",
            };
            _keepHeritage.SetResourceReference(StyleProperty, "DarkCheckBoxStyle");
            RegisterName("KeepHeritage", _keepHeritage);   // so it's remembered (Shared\UiStateStore.cs)
            _keepHeritage.Checked += (s, e) => ShowHeritageTotal();
            _keepHeritage.Unchecked += (s, e) => ShowHeritageTotal();
            _pastLimits = new CheckBox { Content = "Past the limits", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, ToolTip = "Lets Build, the bust, the rear and the face shape go to 127 instead of 100, the most the file can hold. This is saved in the avatar. The game's menus stop at 100, but its code (1.82) doesn't limit what it reads from the file; not tried in Home yet. Height stays at 100, because the game does limit that." };
            _pastLimits.SetResourceReference(StyleProperty, "DarkCheckBoxStyle");
            RegisterName("PastLimits", _pastLimits);
            _pastLimits.Checked += (s, e) => SetLimits();
            _pastLimits.Unchecked += (s, e) => SetLimits();
            IsVisibleChanged += (s, e) => { if (IsVisible) { BuildSoftly(); WatchKeys(); } };
        }

        // ------------------------------------------------------------------ building the rows

        private sealed class SettingRow
        {
            public AvatarControl Control;
            public FrameworkElement View;
            public Slider Slider;
            public TextBox Number;
            public TextBlock Label, Badge;
            public Button Reset;
            public ToggleButton Lock;
        }

        private sealed class ColourCard
        {
            public AvatarColour Colour;
            public FrameworkElement View;
            public Border Swatch;
            public TextBox Hex;
            public TextBlock Label, Badge;
            public readonly Slider[] Rgb = new Slider[3];
            public readonly TextBox[] Numbers = new TextBox[3];
            public Button Reset, Off;
            public TextBlock State;
            public ToggleButton Lock;
        }

        private sealed class Group
        {
            public string Name;
            public StackPanel View;
            public List<SettingRow> Rows = new List<SettingRow>();
            public ColourCard Card;
            public double Size => Card != null ? 128 : 34 + 22 * Rows.Count(r => r.View.Visibility == Visibility.Visible);
        }

        private readonly Dictionary<int, SettingRow> _rows = new Dictionary<int, SettingRow>();
        private readonly List<ColourCard> _cards = new List<ColourCard>();
        private readonly List<Group> _groups = new List<Group>();
        private readonly List<(int Id, TextBox Box)> _raw = new List<(int, TextBox)>();
        private TextBlock _heritageTotal;
        private string _section = "All";
        private const string RevampedSection = "Revamped";      // only there after holding R (AvatarTabRevamped.cs)

        private static readonly (string Name, string Tip, string[] Groups)[] Sections =
        {
            ("All", "Every setting", null),
            ("Body", "Skin, build, height, skin details and heritage", new[] { AvatarControls.GBody, AvatarControls.GSkin, AvatarControls.GHeritage, AvatarControls.GBust, AvatarControls.GRear, AvatarControls.GSize, AvatarControls.GFeet }),
            ("Head", "Head, brow, cheeks and ears", new[] { AvatarControls.GHead, AvatarControls.GBrow, AvatarControls.GCheeks, AvatarControls.GEars, AvatarControls.GSizes }),
            ("Eyes", "Eyes and brow", new[] { AvatarControls.GEyes, AvatarControls.GBrow }),
            ("Nose / Mouth", "Nose, mouth, chin and neck", new[] { AvatarControls.GNose, AvatarControls.GMouth, AvatarControls.GChin }),
            ("Colours", "Hair and make-up colours and strengths", new[] { "colours", AvatarControls.GMakeUp }),
            ("Asymmetry", "Move parts of the face off centre", new[] { AvatarControls.GAsym }),
            (RevampedSection, "Everything that needs the Revamped EBOOT for this body", null),
            ("Raw", "All 107 numbers in the file, including the three the game doesn't use", new string[0]),
        };

        private Style S(string key) => (Style)FindResource(key);
        private static Brush Solid(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
        private static readonly Brush Plain = Solid(0xC0, 0xBF, 0xBF), Dim = Solid(0xA0, 0xA0, 0xA0);

        private IEnumerator<int> _steps;

        /// <summary>Makes everything in one go (for a file that is to be opened now).</summary>
        private void Build()
        {
            if (_built) return;
            if (_steps == null) _steps = BuildSteps();
            while (_steps.MoveNext()) { }
        }

        /// <summary>Makes the tab a piece at a time, so it opens at once and the window never stops.</summary>
        private void BuildSoftly()
        {
            if (_built || _steps != null) return;
            _steps = BuildSteps();
            void Next() { if (!_built && _steps.MoveNext()) Dispatcher.BeginInvoke(new Action(Next), DispatcherPriority.Background); }
            Dispatcher.BeginInvoke(new Action(Next), DispatcherPriority.Background);     // after the tab has been drawn
        }

        private IEnumerator<int> BuildSteps()
        {
            AvatarRoot.IsHitTestVisible = false;
            var names = Task.Run(() => AvatarClothing.Items.Count + HomeCatalogue.Entries.Count);
            AvatarModel.ObjectsFolder = Main?._settings?.AvatarObjectsFolder;
            HomeItems.Online = OnlineItems.IsChecked == true;
            bool fresh = _path == null && _saved == null;
            if (fresh) { _doc = DefaultAvatar(false); _opened = _doc.Clone(); }      // so that the sliders start in the right place
            FileRow.Visibility = Visibility.Visible;
            yield return 0;

            LeftColumn.Visibility = Visibility.Visible;
            ViewBar.Children.Add(MakeViewBar(View3D));
            View3D.Drawn += ShowStandIns;
            if (fresh && ShellHost.AvatarToEdit == null) View3D.Show(_doc, false, false, false, false);      // the model can load meanwhile
            yield return 0;

            foreach (var (name, tip, _) in Sections)
            {
                var b = new RadioButton { Content = name, ToolTip = tip, GroupName = "AvatarSection", Style = S("AvatarChoiceStyle"), IsChecked = name == _section };
                if (name == RevampedSection) { _revampedButton = b; b.Visibility = AvatarExtras.Shown ? Visibility.Visible : Visibility.Collapsed; }
                b.Checked += (s, e) => { _section = name; if (FindBox.Text.Length > 0) FindBox.Text = ""; else ShowSection(); };
                SectionPanel.Children.Add(b);
            }
            MiddleColumn.Visibility = Visibility.Visible;
            LoadingText.Visibility = Visibility.Collapsed;
            yield return 0;

            Tiles.Menu = ItemMenu;
            Tiles.IsWorn = id => _doc.Clothing.Contains(id, StringComparer.OrdinalIgnoreCase);
            Tiles.Opened += OpenItem;
            Tiles.Note = "Loading the catalogue...";
            Tiles.DragOver += (s, e) => DragItem(e, false, true);
            Tiles.Drop += (s, e) => DragItem(e, true, true);
            SlotBox.Items.Add(new ComboBoxItem { Content = "Everything", Tag = null });
            foreach (string slot in AvatarClothing.Slots) SlotBox.Items.Add(new ComboBoxItem { Content = ClothingItem.PlaceName(slot), Tag = slot });
            foreach (var (name, tag) in new[] { ("Bundles", Bundles), ("Furniture", "group:Furniture"), ("Portables", "group:Portable"), ("Whole catalogue", Whole) }) SlotBox.Items.Add(new ComboBoxItem { Content = name, Tag = tag });
            SlotBox.SelectedIndex = 0;      // SlotBox_SelectionChanged waits for _built
            RightColumn.Visibility = Visibility.Visible;
            yield return 0;

            var makers = new[]
            {
                AvatarControls.GBody, AvatarControls.GSkin, AvatarControls.GHeritage, AvatarControls.GHead, AvatarControls.GBrow, AvatarControls.GEyes, AvatarControls.GEars,
                AvatarControls.GCheeks, AvatarControls.GNose, AvatarControls.GMouth, AvatarControls.GChin,
            }.Select(n => new Func<Group>(() => MakeGroup(n)))
                .Concat(AvatarControls.Colours.Select(c => new Func<Group>(() => MakeCard(c))))
                .Concat(new[] { AvatarControls.GMakeUp, AvatarControls.GAsym }.Concat(AvatarControls.RevampedGroups).Select(n => new Func<Group>(() => MakeGroup(n))));
            foreach (var make in makers)
            {
                _loading = true;
                try
                {
                    var g = make();
                    foreach (var r in g.Rows) RefreshRow(r);
                    if (g.Card != null) RefreshCard(g.Card);
                    _groups.Add(g);
                    foreach (var r in g.Rows) r.View.Visibility = Offered(r.Control.Id) ? Visibility.Visible : Visibility.Collapsed;
                    g.View.Visibility = OfferedGroup(g) ? Visibility.Visible : Visibility.Collapsed;
                    Place(g);       // also a hidden one: the theme colour only gets to what has been in the window
                }
                finally { _loading = false; }
                yield return 0;
            }
            foreach (int step in BuildPresets()) yield return step;

            HookSteps();
            HomeItems.Changed += id => Dispatcher.BeginInvoke(new Action(() => { View3D.Ask(); _big?.Ask(); }));
            _built = true;
            if (fresh) StartNew(false);
            else RefreshAll();
            AvatarRoot.IsHitTestVisible = true;
            _ = Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => { if (RawPanel.Visibility != Visibility.Visible) ShowSection(); }));      // without the hidden ones

            if (Main != null) Main.Closing += Main_Closing;
            names.ContinueWith(t =>
            {
                _namesReady = true;
                _wornShown = null;
                RefreshAll();
                Search();
                if (AvatarClothing.Problem != null) Status(AvatarClothing.Problem);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private static readonly Geometry LockShape = Geometry.Parse("M2,6 L10,6 L10,12 L2,12 Z M3.5,6 L3.5,3.5 A2.5,2.5 0 0 1 8.5,3.5 L8.5,6 L7.3,6 L7.3,3.6 A1.3,1.3 0 0 0 4.7,3.6 L4.7,6 Z");
        private static readonly Geometry ResetShape = Geometry.Parse("M6,1.5 A4.5,4.5 0 1 1 1.5,6 L3,6 A3,3 0 1 0 6,3 L6,5 L2.5,2.3 L6,0 Z");

        private ToggleButton MakeLock(string what)
        {
            var icon = new System.Windows.Shapes.Path { Data = LockShape, Width = 12, Height = 13, Fill = Dim, Opacity = 0.25 };
            var t = new ToggleButton { Width = 16, Height = 18, Cursor = Cursors.Hand, Focusable = false, Content = icon, ToolTip = $"Lock: Randomise and Mix With leave {what} alone", Template = FlatTemplate(typeof(ToggleButton)) };
            t.Checked += (s, e) => { icon.Opacity = 1; icon.SetBinding(Shape.FillProperty, ThemeBinding()); };
            t.Unchecked += (s, e) => { icon.Opacity = 0.25; icon.Fill = Dim; };
            return t;
        }

        private Button MakeReset(RoutedEventHandler click)
        {
            var b = new Button
            {
                Width = 16, Height = 18, Cursor = Cursors.Hand, Focusable = false, ToolTip = "Back to how it was when the avatar was opened", Template = FlatTemplate(typeof(Button)),
                Content = new System.Windows.Shapes.Path { Data = ResetShape, Width = 11, Height = 11, Fill = Dim }, Visibility = Visibility.Hidden,
            };
            b.Click += click;
            return b;
        }

        private static ControlTemplate FlatTemplate(Type type)
        {
            var t = new ControlTemplate(type);
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            t.VisualTree = bd;
            return t;
        }

        private static Binding ThemeBinding() => new Binding("SelectedThemeColor") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Window), 1) };

        private Group MakeGroup(string name)
        {
            var g = new Group { Name = name, View = new StackPanel { Margin = new Thickness(0, 8, 0, 2) } };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4), LastChildFill = false };
            head.Children.Add(new TextBlock { Text = name, Style = S("AvatarHeadingStyle") });
            if (name == AvatarControls.GHeritage)
            {
                _heritageTotal = new TextBlock { Foreground = Dim, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                head.Children.Add(_heritageTotal);
                DockPanel.SetDock(_keepHeritage, Dock.Right);
                head.Children.Add(_keepHeritage);
            }
            g.View.Children.Add(head);
            if (name == AvatarControls.GSize) head.Children.Add(MakeBabyButton());
            if (name == AvatarControls.GBody)
            {
                DockPanel.SetDock(_pastLimits, Dock.Right);
                head.Children.Add(_pastLimits);
            }
            foreach (var c in AvatarControls.InGroup(name))
            {
                var row = MakeRow(c);
                g.Rows.Add(row);
                _rows[c.Id] = row;
                g.View.Children.Add(row.View);
            }
            return g;
        }

        private bool CanPass(AvatarControl c) => AvatarExtras.Shown && _pastLimits.IsChecked == true && !AvatarExtras.IsExtra(c.Id) && c.Min == -100 && c.Max == 100 && c.Id != 10;     // the game holds Height to 100 itself
        private int Low(AvatarControl c) => CanPass(c) ? -127 : c.Min;
        private int High(AvatarControl c) => CanPass(c) ? 127 : c.Max;

        private void SetLimits()
        {
            if (!_built) return;
            _loading = true;
            foreach (var r in _rows.Values) { r.Slider.Minimum = Low(r.Control); r.Slider.Maximum = High(r.Control); }
            _loading = false;
            RefreshAll();
        }

        private SettingRow MakeRow(AvatarControl c)
        {
            var r = new SettingRow { Control = c };
            var grid = new Grid { Height = 22, Background = Brushes.Transparent };
            foreach (double w in new double[] { 118, 0, 40, 17, 17 })
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });

            r.Label = new TextBlock { Text = c.Name, Foreground = Plain, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Background = Brushes.Transparent };
            string range = $"{c.Min} to {c.Max}";
            bool extra = AvatarExtras.IsExtra(c.Id);
            double unit = extra ? 100.0 / AvatarExtras.Steps(c.Id) : 1;      // these are kept in steps
            r.Label.ToolTip = extra ? $"{c.Name}: {range}, in {AvatarExtras.Steps(c.Id)} steps each way." + (c.Low != null ? $"\nBelow 0: {c.Low}. Above 0: {c.High}." : "") + "\nDouble-click the name for 0."
                : $"{c.Name}: {range}. Setting {c.Id}, called {c.GameName} in the game." + (c.Id == 106 ? "\nHome knows it since 1.40, but its menu only has the other eight." : "") + (c.Min < 0 ? "\nDouble-click the name for 0." : "");
            r.Label.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) SetValue(c.Id, 0, null); };

            r.Slider = new Slider
            {
                Minimum = Low(c), Maximum = High(c), SmallChange = unit, LargeChange = extra ? Math.Ceiling(10 / unit) * unit : c.Max > 20 ? 10 : 1, TickFrequency = unit, IsSnapToTickEnabled = true,
                Style = S("AvatarSliderStyle"), Tag = c.Min == -c.Max ? "centre" : null, VerticalAlignment = VerticalAlignment.Center,
            };
            if (c.Id == 0) r.Slider.Background = SkinBrush();
            r.Slider.ValueChanged += (s, e) => { if (!_loading) SetValue(c.Id, (int)Math.Round(e.NewValue), "slider" + c.Id); };

            r.Number = new TextBox { Style = S("AvatarNumberStyle"), VerticalAlignment = VerticalAlignment.Center, ToolTip = range + ". Up / Down keys change it by 1." };
            HookNumber(r.Number, () => Low(c), () => High(c), () => _doc.Get(c.Id), v => SetValue(c.Id, v, "number" + c.Id), () => (int)Math.Ceiling(unit));
            r.Reset = MakeReset((s, e) => PutBack(c.Id));
            r.Lock = MakeLock(c.Name.ToLowerInvariant());
            r.Badge = MakeBadge("REV");
            r.Badge.HorizontalAlignment = HorizontalAlignment.Right;
            r.Badge.Margin = new Thickness(0, 0, 7, 0);

            var parts = new FrameworkElement[] { r.Label, r.Slider, r.Number, r.Reset, r.Lock };
            for (int i = 0; i < parts.Length; i++) { Grid.SetColumn(parts[i], i); grid.Children.Add(parts[i]); }
            grid.Children.Add(r.Badge);
            r.View = grid;
            return r;
        }

        private static readonly Brush Amber = Solid(0xE0, 0xA0, 0x40);
        private static TextBlock MakeBadge(string text) => new TextBlock { Text = text, Foreground = Amber, FontSize = 9, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Visibility = Visibility.Collapsed };

        private void ShowBadge(TextBlock badge, int id)
        {
            string why = AvatarExtras.Shown ? AvatarControls.Revamped(id, _doc.IsFemale) : null;
            badge.Visibility = why != null ? Visibility.Visible : Visibility.Collapsed;
            badge.ToolTip = why == null ? null : "Needs the Revamped EBOOT. " + why;
        }

        private static Brush SkinBrush()
        {
            var stops = new GradientStopCollection();
            for (int i = 0; i < 12; i++) stops.Add(new GradientStop(AvatarSketch.SkinTones[i], i / 11.0));
            var b = new LinearGradientBrush(stops, 0);
            b.Freeze();
            return b;
        }

        /// <summary>A number box: Enter or leaving it takes the number, Esc puts the old one back, the arrow keys step.</summary>
        private void HookNumber(TextBox box, int min, int max, Func<int> get, Action<int> set) => HookNumber(box, () => min, () => max, get, set);

        private void HookNumber(TextBox box, Func<int> min, Func<int> max, Func<int> get, Action<int> set, Func<int> unit = null)
        {
            void Take()
            {
                if (_loading) return;
                if (int.TryParse(box.Text.Trim(), out int v)) { v = Math.Max(min(), Math.Min(max(), v)); if (v != get()) { set(v); return; } }
                box.Text = get().ToString();
            }
            box.LostFocus += (s, e) => Take();
            box.GotKeyboardFocus += (s, e) => box.SelectAll();
            box.PreviewKeyDown += (s, e) =>
            {
                int step = (e.Key == Key.Up ? 1 : e.Key == Key.Down ? -1 : 0) * (unit?.Invoke() ?? 1);
                if (step != 0 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0) step *= 10;
                if (step != 0) { Take(); set(Math.Max(min(), Math.Min(max(), get() + step))); e.Handled = true; }
                else if (e.Key == Key.Enter) { Take(); box.SelectAll(); e.Handled = true; }
                else if (e.Key == Key.Escape) { box.Text = get().ToString(); box.SelectAll(); e.Handled = true; }
            };
        }

        private Group MakeCard(AvatarColour c)
        {
            var k = new ColourCard { Colour = c };
            var g = new Group { Name = c.Name, Card = k, View = new StackPanel { Margin = new Thickness(0, 8, 0, 6) } };

            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4), LastChildFill = false };
            k.Label = new TextBlock { Text = c.Name + " colour", Style = S("AvatarHeadingStyle") };
            head.Children.Add(k.Label);
            k.Badge = MakeBadge("REVAMPED");
            k.Badge.Margin = new Thickness(8, 1, 0, 0);
            head.Children.Add(k.Badge);
            k.Lock = MakeLock(c.Name.ToLowerInvariant() + " colour");
            k.Reset = MakeReset((s, e) => { PutBack(c.Id); });
            DockPanel.SetDock(k.Lock, Dock.Right); DockPanel.SetDock(k.Reset, Dock.Right);
            head.Children.Add(k.Lock); head.Children.Add(k.Reset);
            if (c.Id == 94 || c.Id == 91)
            {
                var match = new Button { Content = "  Match Hair  ", Style = S("AvatarButtonStyle"), Height = 18, FontSize = 10.5, Margin = new Thickness(10, 0, 0, 0), ToolTip = "Use the hair colour" };
                match.Click += (s, e) => { var (r, gr, b) = _doc.GetColour(82); SetColour(c.Id, Color.FromRgb(r, gr, b), null); };
                head.Children.Add(match);
            }
            if (AvatarExtras.IsOwnColour(c.Id)) AddOwnColourParts(k, head);
            g.View.Children.Add(head);

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var left = new StackPanel { Margin = new Thickness(0, 1, 10, 0) };
            k.Swatch = new Border { Height = 36, CornerRadius = new CornerRadius(3), BorderBrush = Brushes.Black, BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = "Click to choose a colour" };
            k.Swatch.MouseLeftButtonUp += (s, e) => { var (r, gr, b) = _doc.GetColour(c.Id); _picker.Open(k.Swatch, Color.FromRgb(r, gr, b), v => SetColour(c.Id, v, "pick" + c.Id)); };
            k.Hex = new TextBox { Style = S("AvatarNumberStyle"), Width = double.NaN, Margin = new Thickness(0, 4, 0, 0), ToolTip = "The colour as RRGGBB" };
            void TakeHex()
            {
                string t = k.Hex.Text.Trim().TrimStart('#');
                var (r, gr, b) = _doc.GetColour(c.Id);
                if (t.Length == 6 && int.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out int v) && v != ((r << 16) | (gr << 8) | b))
                    SetColour(c.Id, Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v), null);
                else k.Hex.Text = $"{r:X2}{gr:X2}{b:X2}";
            }
            k.Hex.LostFocus += (s, e) => TakeHex();
            k.Hex.KeyDown += (s, e) => { if (e.Key == Key.Enter) { TakeHex(); k.Hex.SelectAll(); e.Handled = true; } };
            left.Children.Add(k.Swatch); left.Children.Add(k.Hex);
            body.Children.Add(left);

            var right = new StackPanel();
            Grid.SetColumn(right, 1);
            Color[] tint = { Color.FromRgb(0xD8, 0x4A, 0x4A), Color.FromRgb(0x4F, 0xB0, 0x5A), Color.FromRgb(0x4F, 0x86, 0xE0) };
            for (int i = 0; i < 3; i++)
            {
                int ch = i;
                var line = new Grid { Height = 20 };
                foreach (double w in new double[] { 14, 0, 40 }) line.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
                line.Children.Add(new TextBlock { Text = "RGB"[i].ToString(), Foreground = Dim, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
                var sl = k.Rgb[i] = new Slider { Maximum = 255, SmallChange = 1, LargeChange = 16, TickFrequency = 1, IsSnapToTickEnabled = true, Style = S("AvatarSliderStyle"), Foreground = new SolidColorBrush(tint[i]), VerticalAlignment = VerticalAlignment.Center };
                sl.ValueChanged += (s, e) => { if (!_loading) SetChannel(c.Id, ch, (int)Math.Round(e.NewValue), "rgb" + c.Id + ch); };
                Grid.SetColumn(sl, 1); line.Children.Add(sl);
                var nb = k.Numbers[i] = new TextBox { Style = S("AvatarNumberStyle"), VerticalAlignment = VerticalAlignment.Center };
                HookNumber(nb, () => 0, () => 255, () => Channel(_doc, c.Id, ch), v => SetChannel(c.Id, ch, v, "rgbn" + c.Id + ch), () => ColourUnit(c.Id));
                Grid.SetColumn(nb, 2); line.Children.Add(nb);
                right.Children.Add(line);
            }
            body.Children.Add(right);
            g.View.Children.Add(body);

            var chips = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
            foreach (int rgb in c.Palette.Where(p => p != 0xFF00FF))
            {
                var col = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                var chip = new Border { Width = 17, Height = 14, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 3, 0), Background = new SolidColorBrush(col), BorderBrush = Brushes.Black, BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = AvatarExtras.IsOwnColour(c.Id) ? "One of Home's ready-made ones, instead of an own colour" : $"{rgb:X6}: one of the game's own colours before 1.40" };
                chip.MouseLeftButtonUp += (s, e) =>
                {
                    if (AvatarExtras.IsOwnColour(c.Id)) { UseReadyMade(c.Id, Array.IndexOf(c.Palette, rgb)); return; }
                    SetColour(c.Id, col, null);
                    if (c.Opacity >= 0 && _doc.Get(c.Opacity) == 0) Status($"{c.Name} strength is 0, so the colour doesn't show yet: raise it under Make-up strength.");
                };
                chips.Children.Add(chip);
            }
            g.View.Children.Add(chips);
            k.View = g.View;
            _cards.Add(k);
            return g;
        }

        private IEnumerable<int> BuildPresets()
        {
            if (!Directory.Exists(PresetFolder)) { PresetPanel.Children.Add(new TextBlock { Text = "No presets found.", Foreground = Dim, Margin = new Thickness(4) }); yield break; }
            int Order(string f)
            {
                string n = Path.GetFileNameWithoutExtension(f).ToUpperInvariant(), digits = new string(n.Where(char.IsDigit).ToArray());
                return (n.StartsWith("DEFAULTM") ? 0 : n.StartsWith("DEFAULTF") ? 100 : n.StartsWith("PRESET") ? 200 : 900) + (int.TryParse(digits, out int d) ? Math.Min(d, 90) : 0);
            }
            int made = 0;
            foreach (string file in Directory.GetFiles(PresetFolder).Where(f => f.EndsWith(".avtr", StringComparison.OrdinalIgnoreCase)).OrderBy(Order).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                AvatarFile a;
                try { a = AvatarFile.Load(file); }
                catch (Exception ex) { Main?.LogDebugInfo($"Avatar: preset {name} can't be read: {ex.Message}"); continue; }
                FrameworkElement picture = null;
                string image = new[] { ".png", ".jpg" }.Select(x => Path.ChangeExtension(file, x)).FirstOrDefault(File.Exists);
                FrameworkElement Words() => new TextBlock { Text = name, Foreground = Dim, FontSize = 10, Width = 66, Height = 66, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(0, 26, 0, 0) };
                if (image != null)
                {
                    picture = new Image { Width = 66, Height = 66, Stretch = Stretch.UniformToFill };
                    RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                }
                else picture = Words();
                var tile = new Button { Content = picture, Template = FlatTemplate(typeof(Button)), Margin = new Thickness(0, 0, 4, 4), Cursor = Cursors.Hand, Focusable = false, ToolTip = $"{name} ({(a.IsFemale ? "female" : "male")})" };
                tile.Click += (s, e) => UsePreset(name, a);
                PresetPanel.Children.Add(tile);
                // the pictures are read in the background
                if (picture is Image shown)
                    _ = Task.Run(() =>
                    {
                        var b = new BitmapImage();
                        b.BeginInit();
                        b.CacheOption = BitmapCacheOption.OnLoad;
                        b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                        b.UriSource = new Uri(image);
                        b.EndInit();
                        b.Freeze();
                        return b;
                    }).ContinueWith(t => { if (t.Exception == null) shown.Source = t.Result; else tile.Content = Words(); }, TaskScheduler.FromCurrentSynchronizationContext());
                if (++made % 8 == 0) yield return 0;
            }
        }

        private void UsePreset(string name, AvatarFile a)
        {
            var part = PresetFace.IsChecked == true ? AvatarPart.FaceOnly : PresetOutfit.IsChecked == true ? AvatarPart.OutfitOnly : AvatarPart.Everything;
            Edit(null, () => Take(a, part));
            Status(part == AvatarPart.Everything ? $"Using {name}." : $"Using the {(part == AvatarPart.FaceOnly ? "face" : "outfit")} of {name}.");
        }

        /// <summary>Copies a part of another avatar into this one.</summary>
        private void Take(AvatarFile from, AvatarPart part)
        {
            if (part != AvatarPart.OutfitOnly) _doc.Controls = (byte[])from.Controls.Clone();
            if (part != AvatarPart.FaceOnly)
            {
                _doc.Rig = from.Rig;
                _doc.Clothing = new List<string>(from.Clothing);
                foreach (var t in from.JsonTypes) _doc.JsonTypes[t.Key] = t.Value;
            }
            if (part == AvatarPart.Everything) _doc.Collections = new List<string>(from.Collections);
        }

        // ------------------------------------------------------------------ which settings are shown

        private void FindBox_TextChanged(object sender, TextChangedEventArgs e) { if (_built) ShowSection(); }

        private void ShowSection()
        {
            string find = FindBox.Text.Trim();
            var section = Sections.First(x => x.Name == _section);
            bool raw = section.Name == "Raw" && find.Length == 0;
            RawPanel.Visibility = raw ? Visibility.Visible : Visibility.Collapsed;
            SettingsLeft.Children.Clear();
            SettingsRight.Children.Clear();
            _leftSize = _rightSize = 0;
            _shownFemale = _doc.IsFemale;
            if (raw) { BuildRaw(); RefreshAll(); SettingsScroll.ScrollToTop(); return; }

            bool Has(string text) => text.IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0;
            foreach (var g in _groups)
            {
                bool show;
                if (find.Length > 0)
                {
                    foreach (var r in g.Rows) r.View.Visibility = Offered(r.Control.Id) && (Has(r.Control.Name) || Has(g.Name) || r.Control.Id.ToString() == find) ? Visibility.Visible : Visibility.Collapsed;
                    show = g.Card != null ? Offered(g.Card.Colour.Id) && Has(g.Name + " colour") : g.Rows.Any(r => r.View.Visibility == Visibility.Visible);
                }
                else if (section.Name == RevampedSection)
                {
                    foreach (var r in g.Rows) r.View.Visibility = AvatarControls.Revamped(r.Control.Id, _doc.IsFemale) != null ? Visibility.Visible : Visibility.Collapsed;
                    show = g.Card != null ? AvatarControls.Revamped(g.Card.Colour.Id, _doc.IsFemale) != null : g.Rows.Any(r => r.View.Visibility == Visibility.Visible);
                }
                else
                {
                    foreach (var r in g.Rows) r.View.Visibility = Offered(r.Control.Id) ? Visibility.Visible : Visibility.Collapsed;
                    show = OfferedGroup(g) && (section.Groups == null || section.Groups.Contains(g.Card != null ? "colours" : g.Name));
                }
                if (!show) continue;
                g.View.Visibility = Visibility.Visible;
                Place(g);
            }
            SettingsScroll.ScrollToTop();
        }

        private double _leftSize, _rightSize;
        private bool _shownFemale;

        /// <summary>Puts a group in the shorter of the two columns.</summary>
        private void Place(Group g)
        {
            if (_leftSize <= _rightSize) { SettingsLeft.Children.Add(g.View); _leftSize += g.Size; }
            else { SettingsRight.Children.Add(g.View); _rightSize += g.Size; }
        }

        private bool IsShown(FrameworkElement view) => SettingsLeft.IsAncestorOf(view) || SettingsRight.IsAncestorOf(view);

        private static string RawName(int id)
        {
            var c = AvatarControls.Find(id);
            bool shape = id >= AvatarBust.SizeId && id <= AvatarBust.RearId;
            if (shape && !AvatarExtras.Shown) return "Reserved";
            if (c != null) return shape ? c.Group.Split(' ')[0] + " " + c.Name.ToLowerInvariant() : c.Name;
            foreach (var k in AvatarControls.Colours) if (id >= k.Id && id < k.Id + 3) return k.Name + " " + "RGB"[id - k.Id];
            return "Reserved";
        }

        private void BuildRaw()
        {
            if (_raw.Count > 0) return;
            for (int i = 0; i < AvatarFile.ControlCount; i++)
            {
                int id = i;
                bool colour = id >= 82 && id <= 105 && !(id >= 85 && id <= 87);
                var cell = new DockPanel { Width = 162, Height = 22, Margin = new Thickness(4, 1, 6, 0) };
                var number = new TextBox { Style = S("AvatarNumberStyle") };
                HookNumber(number, colour ? 0 : -128, colour ? 255 : 127, () => colour ? _doc.Controls[id] : _doc.Get(id), v => Edit("raw" + id, () => { if (colour) _doc.SetChannel(id, v); else _doc.Set(id, v); }));
                DockPanel.SetDock(number, Dock.Right);
                cell.Children.Add(number);
                cell.Children.Add(new TextBlock { Text = id.ToString(), Foreground = Dim, FontSize = 10.5, Width = 23, VerticalAlignment = VerticalAlignment.Center });
                cell.Children.Add(new TextBlock { Text = RawName(id), Foreground = Plain, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                RawPanel.Children.Add(cell);
                _raw.Add((id, number));
            }
        }

        // ------------------------------------------------------------------ editing and undo

        /// <summary>Makes one change that Undo takes back. Changes with the same key soon after each other (dragging a slider) count as one.</summary>
        private void Edit(string key, Action change)
        {
            var before = _doc.Clone();
            change();
            if (_doc.SameContent(before)) { RefreshAll(); return; }
            bool same = key != null && key == _lastEdit && (DateTime.UtcNow - _lastEditAt).TotalSeconds < 1.2 && _undo.Count > 0;
            if (!same)
            {
                _undo.Add(before);
                if (_undo.Count > 200) _undo.RemoveAt(0);
            }
            _redo.Clear();
            _lastEdit = key;
            _lastEditAt = DateTime.UtcNow;
            RefreshAll();
        }

        private void SetValue(int id, int value, string key, bool balance = true) => Edit(key, () =>
        {
            // files from before 1.40 have bright magenta for "no make-up": turning it up uses the game's first real colour instead
            var paint = AvatarControls.Colours.FirstOrDefault(c => c.Opacity == id);
            if (paint != null && _doc.Get(id) == 0 && value > 0 && _doc.GetColour(paint.Id) == (0xFF, 0x00, 0xFF))
            {
                int rgb = paint.Palette[1];
                _doc.SetColour(paint.Id, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            }
            _doc.Set(id, value);
            if (balance && _keepHeritage.IsChecked == true && AvatarControls.Heritage.Any(h => h.Id == id)) AvatarControls.BalanceHeritage(_doc, id);
        });

        private void SetColour(int id, Color c, string key) => Edit(key, () => _doc.SetColour(id, c.R, c.G, c.B));
        private void SetChannel(int id, int channel, int value, string key) => Edit(key, () =>
        {
            if (!AvatarExtras.IsOwnColour(id)) { _doc.SetChannel(id + channel, value); return; }
            var (r, g, b) = _doc.GetColour(id);
            _doc.SetColour(id, channel == 0 ? (byte)value : r, channel == 1 ? (byte)value : g, channel == 2 ? (byte)value : b);
        });

        private void Step(List<AvatarFile> from, List<AvatarFile> to)
        {
            if (from.Count == 0) return;
            to.Add(_doc);
            _doc = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            _lastEdit = null;
            RefreshAll();
        }

        private void UndoButton_Click(object sender, RoutedEventArgs e) => Step(_undo, _redo);
        private void RedoButton_Click(object sender, RoutedEventArgs e) => Step(_redo, _undo);

        private bool Dirty => _saved != null && !_doc.SameContent(_saved);

        private void RefreshRow(SettingRow r)
        {
            int v = _doc.Get(r.Control.Id);
            int shown = Math.Max(Low(r.Control), Math.Min(High(r.Control), v));
            if ((int)Math.Round(r.Slider.Value) != shown) r.Slider.Value = shown;
            if (r.Number.Text != v.ToString()) r.Number.Text = v.ToString();
            Mark(r.Label, r.Reset, Changed(r.Control.Id), Plain);
            ShowBadge(r.Badge, r.Control.Id);
        }

        private void RefreshCard(ColourCard k)
        {
            var (r, g, b) = _doc.GetColour(k.Colour.Id);
            byte[] v = { r, g, b };
            k.Swatch.Background = new SolidColorBrush(Color.FromRgb(r, g, b));
            k.Hex.Text = $"{r:X2}{g:X2}{b:X2}";
            for (int i = 0; i < 3; i++)
            {
                k.Rgb[i].SmallChange = ColourUnit(k.Colour.Id);
                if ((int)k.Rgb[i].Value != v[i]) k.Rgb[i].Value = v[i];
                k.Numbers[i].Text = v[i].ToString();
            }
            Mark(k.Label, k.Reset, Changed(k.Colour.Id), Brushes.White);
            if (AvatarExtras.IsOwnColour(k.Colour.Id)) RefreshOwnColour(k);
            ShowBadge(k.Badge, k.Colour.Id);
        }

        private void RefreshAll()
        {
            if (!_built) return;
            _loading = true;
            try
            {
                foreach (var r in _rows.Values) RefreshRow(r);
                foreach (var k in _cards) RefreshCard(k);
                if (_shownFemale != _doc.IsFemale && RawPanel.Visibility != Visibility.Visible) ShowSection();     // not every setting is there for both bodies
                foreach (var (id, box) in _raw) box.Text = (id >= 82 && id <= 105 && !(id >= 85 && id <= 87) ? _doc.Controls[id] : _doc.Get(id)).ToString();
                ShowHeritageTotal();
                BodyMale.IsChecked = _doc.IsMale;
                BodyFemale.IsChecked = _doc.IsFemale;
                RigText.Text = _doc.IsMale || _doc.IsFemale ? "" : "other: " + _doc.Rig;
                RigText.ToolTip = RigText.Text.Length > 0 ? _doc.Rig : null;
                if (!CollectionsBox.IsKeyboardFocused) CollectionsBox.Text = string.Join(" ", _doc.Collections);
                UndoButton.IsEnabled = _undo.Count > 0;
                RedoButton.IsEnabled = _redo.Count > 0;
                RefreshWorn();
                // another body, whichever way it got here (preset, Undo, a file ...): list its clothes
                if (_listedFor != null && _listedFor != (PickedFemale ?? _doc.IsFemale)) Search();
                Tiles.Refresh();
                var items = _namesReady ? _doc.Clothing.Select(AvatarClothing.Find).Where(i => i != null).ToList() : null;
                bool hair = items == null || items.Any(i => i.Slot == "Hair" && !i.Name.StartsWith("Shaved", StringComparison.OrdinalIgnoreCase) && i.Name.IndexOf("Bald", StringComparison.OrdinalIgnoreCase) < 0);
                View3D.Show(_doc, _namesReady, items != null && items.Any(i => i.Slot == "FacialHair"), !hair, items != null && items.Any(i => i.Slot == "Hat"));
                _big?.Show(_doc, _namesReady, false, false, false);
                if (_big != null && _movesFor != _doc.IsFemale) ListMoves();
                NameChoice(66, AvatarSkin.EyeNames);
                NameChoice(65, _doc.IsFemale ? AvatarSkin.FemaleBrows : AvatarSkin.MaleBrows);
                string part = _filePart == AvatarPart.FaceOnly ? " (face only)" : _filePart == AvatarPart.OutfitOnly ? " (outfit only)" : "";
                FileText.Text = (_path == null ? "Not saved yet" : Path.GetFileName(_path) + part) + (Dirty ? "  - changed" : "");
                FileText.ToolTip = _path;
            }
            finally { _loading = false; }
        }

        /// <summary>A slider that picks one of a few things: say which in its tooltip.</summary>
        private void NameChoice(int id, string[] names)
        {
            if (_rows.TryGetValue(id, out var r)) r.Slider.ToolTip = string.Join("\n", names.Select((n, i) => $"{i}: {n}" + (i == _doc.Get(id) ? "  <" : "")));
        }

        private static void Mark(TextBlock label, Button reset, bool changed, Brush plain)
        {
            label.FontStyle = changed ? FontStyles.Italic : FontStyles.Normal;
            label.Foreground = changed ? Brushes.White : plain;
            reset.Visibility = changed ? Visibility.Visible : Visibility.Hidden;
        }

        private void ShowHeritageTotal()
        {
            if (_heritageTotal == null) return;
            int total = AvatarControls.Heritage.Sum(h => _doc.Get(h.Id));
            _heritageTotal.Text = $"total {total}%";
            _heritageTotal.Foreground = total == 100 ? Dim : Brushes.Orange;
        }

        // ------------------------------------------------------------------ 3D view

        private AvatarView _big;

        private void View_Checked(object sender, RoutedEventArgs e)
        {
            if (View3D == null) return;     // still loading the page
            View3D.WholeBody = sender == ViewBody;
            if (_big != null) _big.WholeBody = View3D.WholeBody;
        }

        private void ShowStandIns(string[] names, string[] coming)
        {
            bool online = HomeItems.Online;
            StandInText.Text = coming.Length > 0 ? $"Getting {coming.Length} item{(coming.Length == 1 ? "" : "s")}..." : names.Length == 0 ? "" : $"{names.Length} not found";
            string Why(string name) { string p = _doc.Clothing.Where(id => (AvatarClothing.Find(id)?.Name ?? id) == name).Select(HomeItems.Problem).FirstOrDefault(x => x != null); return p == null ? name : $"{name}: {p}"; }
            StandInText.ToolTip = coming.Length > 0 ? "On the way:\n" + string.Join("\n", coming) : names.Length == 0 ? null
                : "The preview shows a default item, or nothing, in place of:\n" + string.Join("\n", names.Select(Why)) + (online ? "" : "\n\nTurn on Online to download them, or choose a folder with your own unpacked objects.");
            RetryButton.Visibility = online && coming.Length == 0 && names.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RetryButton_Click(object sender, RoutedEventArgs e) { HomeItems.Retry(); LookAgain(); }

        private void LookAgain()
        {
            AvatarModel.LookAgain();
            View3D.Ask();
            _big?.Ask();
            Tiles.Refresh();
            _wornShown = null;
            if (_built) RefreshAll();
        }

        private void OnlineItems_Changed(object sender, RoutedEventArgs e)
        {
            HomeItems.Online = OnlineItems.IsChecked == true;
            if (_built) LookAgain();
        }

        private async void OnlineItems_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            long size = await Task.Run(HomeItems.CacheSize);
            var m = new ContextMenu { Style = S("AvatarMenuStyle"), PlacementTarget = OnlineItems };
            AddTo(m, $"Delete Downloaded Items and Pictures ({size / 1048576.0:0.0} MB)", async () =>
            {
                await Task.Run(HomeItems.ClearCache);
                PictureCache.Clear();
                Status("The downloaded items and pictures were deleted.");
                LookAgain();
            }, size > 0);
            m.IsOpen = true;
        }

        /// <summary>Front, side, back and reset for a preview. The buttons don't take the keyboard, so the camera keys keep working.</summary>
        private StackPanel MakeViewBar(AvatarView view)
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            void Add(string text, string tip, Action click)
            {
                var b = new Button { Content = " " + text + " ", ToolTip = tip, Style = S("AvatarButtonStyle"), Margin = new Thickness(0, 0, 6, 0), Focusable = false };
                b.Click += (s, e) => click();
                bar.Children.Add(b);
            }
            Add("Front", "From the front (1)", view.Front);
            Add("Side", "From the side; click again for the other side (2)", view.Side);
            Add("Back", "From behind (3)", view.Back);
            Add("Reset", "Put the camera back (Home)", view.ResetView);
            Add("?", "Drag to turn, wheel to zoom to the mouse, right-drag to move, double-click to reset.\n\nWith the mouse over the picture:\nArrow keys or WASD: move the camera\nQ / E: turn\nR / F: tilt\n+ / -: zoom\n1 / 2 / 3: front, side, back\nHome: reset\nSpace: stop or start animations and moving textures\nHold Shift to go faster.", () => { });
            ToolTipService.SetInitialShowDelay(bar.Children[bar.Children.Count - 1], 0);
            ToolTipService.SetShowDuration(bar.Children[bar.Children.Count - 1], 60000);
            return bar;
        }

        private void BiggerButton_Click(object sender, RoutedEventArgs e)
        {
            if (_big != null) { Window.GetWindow(_big)?.Activate(); return; }
            _big = new AvatarView { WholeBody = View3D.WholeBody, AllowDrop = true };
            _big.DragOver += (s, a) => DragItem(a, false, false);
            _big.Drop += (s, a) => DragItem(a, true, false);
            var w = new ThemedWindow { Title = "Avatar Preview", Width = 640, Height = 760, MinWidth = 260, MinHeight = 300, Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var top = MakeViewBar(_big);
            top.HorizontalAlignment = HorizontalAlignment.Right; top.VerticalAlignment = VerticalAlignment.Top; top.Margin = new Thickness(8, 8, 2, 8);
            var views = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8) };
            foreach (var r in new[] { ViewFace, ViewBody })
            {
                var b = new Button { Content = " " + r.Content + " ", Style = S("AvatarButtonStyle"), Margin = new Thickness(0, 0, 6, 0), Focusable = false };
                b.Click += (s, a) => { r.IsChecked = true; _big?.ResetView(); };
                views.Children.Add(b);
            }
            var moves = MakeMoveBar();
            w.Body = new Grid { Children = { _big, views, top, moves } };
            w.Closed += (s, a) => { _big = null; _movesFor = null; };
            _big.Show(_doc, _namesReady, false, false, false);
            ListMoves();
            w.Show();
        }

        // ------------------------------------------------------------------ animations in the big preview

        private ComboBox _bodyMoves, _faceMoves;
        private bool? _movesFor;                        // the body the lists are for: true = female
        private string _bodyMove = "", _faceMove = Match;      // what is chosen, kept while the program runs
        private const string Match = "match";
        private bool _listing;

        private FrameworkElement MakeMoveBar()
        {
            var bar = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 8, 8, 6) };
            ComboBox Add(string label, string tip)
            {
                var box = new ComboBox { Style = S("DarkModeComboBoxStyle"), Width = 200, MaxDropDownHeight = 420, ToolTip = tip, IsTextSearchEnabled = true };
                TextSearch.SetTextPath(box, "Content");
                box.SelectionChanged += (s, e) => { e.Handled = true; if (!_listing) PlayMoves(); };
                // the camera keys work again once something has been chosen
                box.DropDownClosed += (s, e) => Dispatcher.BeginInvoke(new Action(() => _big?.Focus()), DispatcherPriority.Input);
                var pair = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 6, 4), Background = Solid(0x18, 0x18, 0x18) };
                pair.Children.Add(new TextBlock { Text = label, Foreground = Brushes.White, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) });
                pair.Children.Add(box);
                bar.Children.Add(pair);
                return box;
            }
            _bodyMoves = Add("Body", "What the avatar does: the game's own animations. With the list open, type a name to find it. Space over the picture stops and starts them.");
            _faceMoves = Add("Face", "What the face does. \"Same as the body\" plays the face the game puts with the body's animation.");
            return bar;
        }

        /// <summary>Fills both lists for the avatar's body and goes on with what was chosen, if this body has it too.</summary>
        private void ListMoves()
        {
            _movesFor = _doc.IsFemale;
            var all = AvatarAnimations.For(_doc.IsFemale);
            _listing = true;
            try
            {
                void Fill(ComboBox box, List<AvatarMove> moves, string chosen, params (string Name, string Tag)[] first)
                {
                    var items = first.Select(f => new ComboBoxItem { Content = f.Name, Tag = f.Tag }).ToList();
                    string group = null;
                    foreach (var m in moves)
                    {
                        if (m.Group != group) items.Add(new ComboBoxItem { Content = group = m.Group, IsEnabled = false, Focusable = false, FontWeight = FontWeights.Bold, Foreground = Dim, Padding = new Thickness(4, 9, 4, 3) });
                        items.Add(new ComboBoxItem { Content = m.Name, Tag = m, ToolTip = string.Join(", ", m.Intro.Concat(m.Clips).Concat(new[] { m.FaceClip }).Where(c => c != null).Distinct()) + ".ANI" });
                    }
                    box.ItemsSource = items;
                    box.SelectedItem = items.FirstOrDefault(i => ((i.Tag as AvatarMove)?.Key ?? i.Tag as string) == chosen) ?? items[0];
                }
                Fill(_bodyMoves, all.Body, _bodyMove, ("None", ""));
                Fill(_faceMoves, all.Face, _faceMove, ("Same as the body", Match), ("None", ""));
            }
            finally { _listing = false; }
            PlayMoves();
        }

        private void PlayMoves()
        {
            if (_big == null || _bodyMoves == null) return;
            object body = (_bodyMoves.SelectedItem as ComboBoxItem)?.Tag, face = (_faceMoves.SelectedItem as ComboBoxItem)?.Tag;
            _bodyMove = (body as AvatarMove)?.Key ?? ""; _faceMove = (face as AvatarMove)?.Key ?? face as string ?? "";
            _big.Motion = new AvatarMotion(AvatarAnimations.For(_doc.IsFemale), body as AvatarMove, face as AvatarMove, face as string == Match);
        }

        private void ObjectsFolderButton_Click(object sender, RoutedEventArgs e)
        {
            string folder = FileListTools.PickFolder(AvatarModel.ObjectsFolder, "Folder with your unpacked objects");
            if (folder != null) UseObjectsFolder(folder);
        }

        private async void UseObjectsFolder(string folder)
        {
            AvatarModel.ObjectsFolder = folder;
            if (Main?._settings != null)
            {
                Main._settings.AvatarObjectsFolder = folder;
                SettingsManager.SaveSettings(Main._settings);
            }
            Status("Looking for objects in " + folder);
            int n = await Task.Run(() => AvatarModel.ObjectIndex().Count);
            Status(n == 0 ? $"No objects found in {folder}: it should hold folders or zips named with the item's UUID" : $"{n} object{(n == 1 ? "" : "s")} found in {folder}");
            View3D.Ask();
            _big?.Ask();
        }

        private async void ExportGlbButton_Click(object sender, RoutedEventArgs e)
        {
            var d = new SaveFileDialog { Title = "Export the 3D model", Filter = "glTF binary (*.glb)|*.glb", FileName = (_path != null ? Stem(_path) : "NEW_AVATAR") + ".glb", OverwritePrompt = true };
            StartIn(d);
            if (d.ShowDialog() == true) await ExportGlb(d.FileName);
        }

        private async Task ExportGlb(string path)
        {
            var a = _doc.Clone();
            bool names = _namesReady;
            try
            {
                Status("Making " + Path.GetFileName(path) + "...");
                if (HomeItems.Online) await Task.WhenAll(a.Clothing.Where(id => HomeItems.Want(id)).Select(async id => { try { await HomeItems.Get(id); } catch (InvalidOperationException) { } }));     // with the real clothes
                await Task.Run(() => File.WriteAllBytes(path, AvatarView.Glb(a, Path.GetFileNameWithoutExtension(path), names)));
                Status($"Saved {path}");
                Main?.LogDebugInfo($"Avatar: saved {path}");
            }
            catch (Exception ex)
            {
                Status($"Couldn't make the GLB: {ex.Message}");
                Main?.LogDebugInfo($"Avatar: {path}: {ex}");
            }
        }

        private async void ExportMdlButton_Click(object sender, RoutedEventArgs e)
        {
            var d = new SaveFileDialog { Title = "Export the model with its textures", Filter = "Zip with MDL and textures (*.zip)|*.zip", FileName = (_path != null ? Stem(_path) : "NEW_AVATAR") + ".zip", OverwritePrompt = true };
            StartIn(d);
            if (d.ShowDialog() == true) await ExportMdl(d.FileName);
        }

        /// <summary>The model and its textures in a zip (Formats\AvatarSuit.cs).</summary>
        private async Task ExportMdl(string path)
        {
            var a = _doc.Clone();
            try
            {
                Status("Making " + Path.GetFileName(path) + "...");
                if (HomeItems.Online) await Task.WhenAll(a.Clothing.Where(id => HomeItems.Want(id)).Select(async id => { try { await HomeItems.Get(id); } catch (InvalidOperationException) { } }));
                var notes = await Task.Run(() => AvatarModel.PlainMdl(a, path));
                Status($"Saved {path}" + (notes.Count > 0 ? ". " + string.Join(". ", notes) : ""));
                Main?.LogDebugInfo($"Avatar: saved {path}. {string.Join(" ", notes)}");
            }
            catch (Exception ex)
            {
                Status($"Couldn't make the MDL: {ex.Message}");
                Main?.LogDebugInfo($"Avatar: {path}: {ex}");
            }
        }

        /// <summary>The avatar as a full body suit object (Shared\SuitWindow.cs).</summary>
        private void ExportSuitButton_Click(object sender, RoutedEventArgs e)
        {
            string folder = _path != null ? Path.GetDirectoryName(_path) : Main?._settings?.AvatarToolDirectory;
            new SuitWindow(_doc.Clone(), _path != null ? Stem(_path) : "", folder, Resources) { Owner = Window.GetWindow(this) }.ShowDialog();
        }

        private void StartIn(SaveFileDialog d)
        {
            string folder = _path != null ? Path.GetDirectoryName(_path) : Main?._settings?.AvatarToolDirectory;
            if (string.IsNullOrEmpty(folder)) return;
            try { Directory.CreateDirectory(folder); d.InitialDirectory = folder; } catch (Exception) { }
        }

        // ------------------------------------------------------------------ new, open, save

        private static AvatarFile DefaultAvatar(bool female)
        {
            try { return AvatarFile.Load(Path.Combine(PresetFolder, female ? "DEFAULTF-01.AVTR" : "DEFAULTM-01.AVTR")); }
            catch (Exception)
            {
                // the presets are missing: a plain avatar in the base body only
                var a = new AvatarFile { Rig = female ? AvatarFile.FemaleRig : AvatarFile.MaleRig };
                a.Clothing.Add(female ? "00000000-00000000-00000000-01090000" : "00000000-00000000-00000000-00090000");
                a.Set(0, 6); a.Set(1, 100);
                a.SetColour(82, 0x4C, 0x26, 0x19); a.SetColour(91, 0x4C, 0x26, 0x19); a.SetColour(94, 0x4C, 0x26, 0x19);
                return a;
            }
        }

        private void Begin(AvatarFile a, string path, AvatarPart part)
        {
            _doc = a;
            _opened = a.Clone();
            _saved = a.Clone();
            _path = path;
            _filePart = part;
            _undo.Clear();
            _redo.Clear();
            _lastEdit = null;
            RefreshAll();
        }

        private void StartNew(bool female)
        {
            Begin(DefaultAvatar(female), null, AvatarPart.Everything);
            Status($"New {(female ? "female" : "male")} avatar.");
        }

        private void NewMaleButton_Click(object sender, RoutedEventArgs e) { if (AskToSave()) StartNew(false); }
        private void NewFemaleButton_Click(object sender, RoutedEventArgs e) { if (AskToSave()) StartNew(true); }

        private void OpenButton_Click(object sender, RoutedEventArgs e) => Browse();
        private void DragArea_Click(object sender, MouseButtonEventArgs e) => Browse();

        private void Browse()
        {
            var d = new OpenFileDialog { Title = "Open an avatar", Filter = "Avatars (*.avtr, *.json)|*.avtr;*.json|All files|*.*" };
            string folder = _path != null ? Path.GetDirectoryName(_path) : Main?._settings?.AvatarToolDirectory;
            if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder)) d.InitialDirectory = folder;
            if (d.ShowDialog() == true) OpenFile(d.FileName);
        }

        /// <summary>Opens an avatar for editing (also used by the right-click menu's "Edit in Nautilus").</summary>
        internal void OpenFile(string path)
        {
            Build();
            AvatarFile a;
            try { a = AvatarFile.Load(path); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                Status($"Can't open {Path.GetFileName(path)}: {ex.Message}");
                TemporaryMessageHelper.ShowTemporaryMessage(AvatarDragAreaText, "Can't open this file (see below)", 3000);
                Main?.LogDebugInfo($"Avatar: could not open {path}: {ex}");
                return;
            }
            if (!AskToSave()) return;

            var part = a.HasFace && a.HasOutfit ? AvatarPart.Everything : a.HasFace ? AvatarPart.FaceOnly : AvatarPart.OutfitOnly;
            string extra = "", layout = a.Layout, notes = string.Join(" ", a.Notes);
            if (part != AvatarPart.Everything)
            {
                // like the game: the other half stays as it is
                Take(a, part);
                a = _doc;
                extra = part == AvatarPart.FaceOnly ? " It only holds a face: the current outfit was kept." : " It only holds an outfit: the current face was kept.";
            }
            Begin(a, path, part);
            Status($"Opened {Path.GetFileName(path)}, {layout}.{extra} {notes}".Trim());
            Main?.LogDebugInfo($"Avatar: opened {path}: {layout}; {a.Clothing.Count} item(s), {a.Collections.Count} collection(s). {notes}");
        }

        private void AvatarRoot_DragOver(object sender, DragEventArgs e)
        {
            if (DragItem(e, false, false)) return;
            e.Effects = DropData.HasFiles(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void AvatarRoot_Drop(object sender, DragEventArgs e)
        {
            if (DragItem(e, true, false)) return;
            e.Handled = true;
            if (!DropData.HasFiles(e.Data)) return;
            var files = DropData.GetFiles(e.Data).SelectMany(f => Directory.Exists(f) ? Directory.EnumerateFiles(f, "*.avtr", SearchOption.TopDirectoryOnly) : new[] { f })
                .Where(f => AvatarExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).ToList();
            if (files.Count == 0) { TemporaryMessageHelper.ShowTemporaryMessage(AvatarDragAreaText, "No AVTR or JSON file there", 2500); return; }
            OpenFile(files[0]);
            if (files.Count > 1) Status(_said + $" (the first of {files.Count} files; one avatar is edited at a time)");
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e) => Save();
        private void SaveAsButton_Click(object sender, RoutedEventArgs e) => SaveAs(AvatarPart.Everything, false);
        private void ExportFaceButton_Click(object sender, RoutedEventArgs e) => SaveAs(AvatarPart.FaceOnly, false);
        private void ExportOutfitButton_Click(object sender, RoutedEventArgs e) => SaveAs(AvatarPart.OutfitOnly, false);
        private void ExportJsonButton_Click(object sender, RoutedEventArgs e) => SaveAs(AvatarPart.Everything, true);

        private bool Save()
        {
            if (_path == null) return SaveAs(AvatarPart.Everything, false);
            if (!Write(_path, _filePart)) return false;
            _saved = _doc.Clone();
            RefreshAll();
            return true;
        }

        private bool SaveAs(AvatarPart part, bool json)
        {
            string stem = _path != null ? Stem(_path) : "NEW_AVATAR";
            string suffix = json ? ".avtr.json" : part == AvatarPart.FaceOnly ? "_FACE.AVTR" : part == AvatarPart.OutfitOnly ? "_OUTFIT.AVTR" : ".AVTR";
            var d = new SaveFileDialog
            {
                Title = json ? "Export the avatar as JSON" : part == AvatarPart.FaceOnly ? "Export the face" : part == AvatarPart.OutfitOnly ? "Export the outfit" : "Save the avatar",
                Filter = json ? "Game JSON (*.json)|*.json" : "Avatar (*.avtr)|*.avtr", FileName = stem + suffix, OverwritePrompt = true,
            };
            StartIn(d);
            if (d.ShowDialog() != true || !Write(d.FileName, part)) return false;
            if (part == AvatarPart.Everything && !json)
            {
                _path = d.FileName;
                _filePart = part;
                _saved = _doc.Clone();
                RefreshAll();
            }
            return true;
        }

        private static string Stem(string path)
        {
            string s = Path.GetFileNameWithoutExtension(path);
            return s.EndsWith(".avtr", StringComparison.OrdinalIgnoreCase) ? s.Substring(0, s.Length - 5) : s;
        }

        private bool Write(string path, AvatarPart part)
        {
            try
            {
                _doc.Save(path, part, AvatarClothing.TypeOf);
                Status($"Saved {path}");
                Main?.LogDebugInfo($"Avatar: saved {path} ({part}, {_doc.Clothing.Count} item(s))");
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                Status($"Not saved: {ex.Message}");
                Main?.LogDebugInfo($"Avatar: could not save {path}: {ex}");
                return false;
            }
        }

        /// <summary>With unsaved changes, asks what to do with them. False = stay here.</summary>
        private bool AskToSave()
        {
            if (!Dirty) return true;
            bool? answer = null;
            var w = new ThemedWindow { Title = "Avatar Editor", Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = Window.GetWindow(this) };
            var root = new StackPanel { Margin = new Thickness(16, 10, 16, 14) };
            root.Children.Add(new TextBlock { Text = $"Save the changes to {(_path == null ? "the new avatar" : Path.GetFileName(_path))}?", Foreground = Brushes.White, FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 14) });
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var save = w.AppButton("  Save  ", (s, e) => { answer = true; w.DialogResult = true; });
            save.IsDefault = true;
            var no = w.AppButton("  Don't Save  ", (s, e) => { answer = false; w.DialogResult = true; });
            var cancel = w.AppButton("  Cancel  ", (s, e) => w.DialogResult = false);
            cancel.IsCancel = true;
            foreach (var b in new[] { save, no, cancel }) row.Children.Add(b);
            root.Children.Add(row);
            w.Body = root;
            w.ShowDialog();
            return answer == true ? Save() : answer == false;
        }

        private void Main_Closing(object sender, CancelEventArgs e) { if (!e.Cancel && !AskToSave()) e.Cancel = true; }

        private void AvatarRoot_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            bool typing = Keyboard.FocusedElement == SearchBox || Keyboard.FocusedElement == FindBox || Keyboard.FocusedElement == CollectionsBox;
            switch (e.Key)
            {
                case Key.O: Browse(); break;
                case Key.S:
                    (Keyboard.FocusedElement as TextBox)?.RaiseEvent(new RoutedEventArgs(LostFocusEvent));   // take a number still being typed
                    Save();
                    break;
                case Key.Z when !typing: Step(_undo, _redo); break;
                case Key.Y when !typing: Step(_redo, _undo); break;
                default: return;
            }
            e.Handled = true;
        }

        // ------------------------------------------------------------------ random, mix, reset

        private void RandomiseButton_Click(object sender, RoutedEventArgs e)
        {
            bool body = RandomBody.IsChecked == true, face = RandomFace.IsChecked == true, colours = RandomColours.IsChecked == true;
            if (!body && !face && !colours) { Status("Tick Body, Face or Colours to randomise."); return; }
            Edit(null, () => AvatarControls.Randomise(_doc, new Random(), (int)RandomStrength.Value, body, face, colours, id => IsLocked(id) || id == 0 && IsLocked(AvatarExtras.SkinColour) || id == 66 && IsLocked(AvatarExtras.EyeColour)));
            Status("Randomised. Click again for another, or Undo.");
        }

        private bool IsLocked(int id)
        {
            if (_rows.TryGetValue(id, out var r)) return r.Lock.IsChecked == true;
            var k = _cards.FirstOrDefault(c => id >= c.Colour.Id && id < c.Colour.Id + 3);
            return k != null && k.Lock.IsChecked == true;
        }

        private void ResetAllButton_Click(object sender, RoutedEventArgs e)
        {
            Edit(null, () => { var o = _opened.Clone(); _doc.Rig = o.Rig; _doc.Controls = o.Controls; _doc.Clothing = o.Clothing; _doc.Collections = o.Collections; });
            Status("Everything is back to how it was opened.");
        }

        private void ResetShownButton_Click(object sender, RoutedEventArgs e) => Edit(null, () =>
        {
            if (RawPanel.Visibility == Visibility.Visible) { _doc.Controls = (byte[])_opened.Controls.Clone(); return; }
            foreach (var r in _rows.Values.Where(r => r.View.Visibility == Visibility.Visible && IsShown(r.View))) Restore(r.Control.Id);
            foreach (var k in _cards.Where(k => IsShown(k.View))) Restore(k.Colour.Id);
        });

        private void ZeroFaceButton_Click(object sender, RoutedEventArgs e)
        {
            Edit(null, () => { foreach (var c in AvatarControls.All.Where(c => AvatarControls.IsFaceShape(c.Id) && !IsLocked(c.Id))) _doc.Set(c.Id, 0); });
            Status("Face shape and asymmetry are at 0.");
        }

        private void MixButton_Click(object sender, RoutedEventArgs e)
        {
            var d = new OpenFileDialog { Title = "Mix with which avatar?", Filter = "Avatars (*.avtr, *.json)|*.avtr;*.json" };
            if (Directory.Exists(PresetFolder)) d.InitialDirectory = PresetFolder;
            if (d.ShowDialog() != true) return;
            AvatarFile other;
            try { other = AvatarFile.Load(d.FileName); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { Status($"Can't open {Path.GetFileName(d.FileName)}: {ex.Message}"); return; }
            if (!other.HasFace) { Status($"{Path.GetFileName(d.FileName)} has no face in it."); return; }

            var before = _doc.Clone();
            byte[] Mixed(int percent)
            {
                var r = AvatarControls.Blend(before.Controls, other.Controls, percent);
                var a = new AvatarFile { Controls = r };
                foreach (int id in _rows.Keys.Where(IsLocked)) a.Set(id, before.Get(id));
                foreach (int id in _cards.Select(k => k.Colour.Id).Where(IsLocked)) Copy(before, a, id);
                return a.Controls;
            }
            void Preview(int percent)
            {
                _doc.Controls = Mixed(percent);
                if (_keepHeritage.IsChecked == true) AvatarControls.BalanceHeritage(_doc, -1);
                RefreshAll();
            }

            var w = new ThemedWindow { Title = "Mix With " + Path.GetFileName(d.FileName), Width = 460, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = Window.GetWindow(this) };
            var root = new StackPanel { Margin = new Thickness(16, 10, 16, 14) };
            var label = new TextBlock { Foreground = Brushes.White, FontSize = 13, Margin = new Thickness(0, 4, 0, 8) };
            root.Children.Add(label);
            var slider = new Slider { Maximum = 100, SmallChange = 1, LargeChange = 10, TickFrequency = 1, IsSnapToTickEnabled = true, Style = S("AvatarSliderStyle") };
            slider.ValueChanged += (s, a) => { label.Text = $"{slider.Value:0}% {Path.GetFileNameWithoutExtension(d.FileName)}, {100 - slider.Value:0}% this avatar"; Preview((int)slider.Value); };
            root.Children.Add(slider);
            root.Children.Add(new TextBlock { Text = "Face, body, colours and heritage are mixed. Skin tone, eyebrow style and eye colour change over at 50%. Locked settings and the outfit stay.", Foreground = Dim, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 12) });
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = w.AppButton("  Use This Mix  ", (s, a) => w.DialogResult = true);
            ok.IsDefault = true;
            var no = w.AppButton("  Cancel  ", (s, a) => w.DialogResult = false);
            no.IsCancel = true;
            row.Children.Add(ok); row.Children.Add(no);
            root.Children.Add(row);
            w.Body = root;
            slider.Value = 50;
            bool use = w.ShowDialog() == true;
            byte[] result = _doc.Controls;
            _doc.Controls = before.Controls;
            Edit(null, () => { if (use) _doc.Controls = result; });
        }

        // ------------------------------------------------------------------ body

        private void Body_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading || !_built) return;
            bool female = sender == BodyFemale;
            if (female ? _doc.IsFemale : _doc.IsMale) return;
            int swapped = 0, standIn = 0, dropped = 0;
            Edit(null, () =>
            {
                var basis = DefaultAvatar(female);
                _doc.Rig = female ? AvatarFile.FemaleRig : AvatarFile.MaleRig;
                if (!_namesReady || AvatarClothing.Problem != null) { _doc.Clothing = new List<string>(basis.Clothing); return; }
                var list = new List<string>();
                var worn = new HashSet<string>();
                foreach (string id in _doc.Clothing)
                {
                    var item = AvatarClothing.Find(id);
                    string use = id;
                    if (item != null && item.Female != female)
                    {
                        var same = AvatarClothing.Counterpart(id);
                        var basic = basis.Clothing.FirstOrDefault(x => AvatarClothing.Find(x)?.Slot == item.Slot);
                        if (same != null) { use = same.Id; swapped++; }
                        else if (basic != null) { use = basic; if (item.Slot != "Race") standIn++; }
                        else { dropped++; continue; }
                    }
                    if (item != null) worn.Add(item.Slot);
                    if (!list.Contains(use)) list.Add(use);
                }
                // never leave the new body without its base, top, trousers or shoes
                foreach (string id in basis.Clothing)
                {
                    string slot = AvatarClothing.Find(id)?.Slot;
                    if (slot == null || worn.Contains(slot) || !(slot == "Race" || slot == "Torso" || slot == "Legs" || slot == "Feet" || slot == "Hair")) continue;
                    if ((slot == "Torso" || slot == "Legs") && worn.Contains("Outfit")) continue;
                    if (list.Count < AvatarFile.MaxItems) list.Add(id);
                }
                _doc.Clothing = list;
            });
            Status($"Switched to the {(female ? "female" : "male")} body. Same item found for {swapped}, default item used for {standIn}" + (dropped > 0 ? $", {dropped} taken off" : "") + ".");
        }

        // ------------------------------------------------------------------ clothing

        private void RefreshWorn()
        {
            string now = _doc.Rig + "|" + string.Join("|", _doc.Clothing);
            WornHeading.Text = $"Wearing ({_doc.Clothing.Count} of {AvatarFile.MaxItems})";
            if (now != _wornShown)
            {
                _wornShown = now;
                int at = WornList.SelectedIndex;
                WornList.Items.Clear();
                foreach (string id in _doc.Clothing)
                {
                    var item = _namesReady ? AvatarClothing.Find(id) : null;
                    bool wrong = item != null && item.Female != _doc.IsFemale;
                    var line = new DockPanel { Height = 24, Background = Brushes.Transparent, ToolTip = (item?.Name ?? "Not in Nautilus' list of names") + "\n" + id + (wrong ? $"\nMade for {(item.Female ? "female" : "male")} avatars. The preview fits it to this one. {OtherBody}" : ""), Tag = id };
                    line.Children.Add(SmallPicture(id));
                    line.Children.Add(new TextBlock { Text = item?.Place ?? "Unknown", Width = 72, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center });
                    if (wrong)
                    {
                        var t = new TextBlock { Text = item.Female ? "female" : "male", Foreground = Brushes.Orange, FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
                        DockPanel.SetDock(t, Dock.Right);
                        line.Children.Add(t);
                    }
                    line.Children.Add(new TextBlock { Text = item?.Name ?? id, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                    WornList.Items.Add(line);
                }
                if (at >= 0 && WornList.Items.Count > 0) WornList.SelectedIndex = Math.Min(at, WornList.Items.Count - 1);
            }
            ShowWornButtons();
        }

        private Image SmallPicture(string id)
        {
            var image = new Image { Width = 30, Height = 23, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 6, 0) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            async void Fill() { var p = PictureCache.Ready(id) ?? await PictureCache.Get(id, true); await Dispatcher.InvokeAsync(() => image.Source = p); }
            Fill();
            return image;
        }

        private string SelectedWorn => (WornList.SelectedItem as FrameworkElement)?.Tag as string;

        private void ShowWornButtons()
        {
            int i = WornList.SelectedIndex;
            TakeOffButton.IsEnabled = CopyIdButton.IsEnabled = i >= 0;
            ItemUpButton.IsEnabled = i > 0;
            ItemDownButton.IsEnabled = i >= 0 && i < WornList.Items.Count - 1;
        }

        private void WornList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowWornButtons();
        private void WornList_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Delete) { TakeOff(); e.Handled = true; } }

        private void WornList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var item = _namesReady ? AvatarClothing.Find(SelectedWorn) : null;
            if (item == null) return;
            SearchBox.Text = "";
            SlotBox.SelectedItem = SlotBox.Items.OfType<ComboBoxItem>().FirstOrDefault(x => (string)x.Tag == item.Slot);
        }

        private void TakeOffButton_Click(object sender, RoutedEventArgs e) => TakeOff();

        private void TakeOff()
        {
            int i = WornList.SelectedIndex;
            if (i < 0 || i >= _doc.Clothing.Count) return;
            var item = AvatarClothing.Find(_doc.Clothing[i]);
            Edit(null, () => _doc.Clothing.RemoveAt(i));
            Status(item?.Slot == "Race" ? "The base body was taken off. The game needs it: Undo puts it back." : $"Took off {item?.Name ?? "the item"}.");
        }

        private void MoveItem(int by)
        {
            int i = WornList.SelectedIndex, to = i + by;
            if (i < 0 || to < 0 || to >= _doc.Clothing.Count) return;
            Edit(null, () => { string id = _doc.Clothing[i]; _doc.Clothing.RemoveAt(i); _doc.Clothing.Insert(to, id); });
            WornList.SelectedIndex = to;
        }

        private void ItemUpButton_Click(object sender, RoutedEventArgs e) => MoveItem(-1);
        private void ItemDownButton_Click(object sender, RoutedEventArgs e) => MoveItem(1);

        private void CopyIdButton_Click(object sender, RoutedEventArgs e) { if (SelectedWorn != null) Copy(SelectedWorn, "the UUID"); }

        private void CopyAllIdsButton_Click(object sender, RoutedEventArgs e)
        {
            var sb = new StringBuilder();
            foreach (string id in _doc.Clothing) { var i = AvatarClothing.Find(id); sb.AppendLine(i == null ? id : $"{id}\t{i.Place}\t{i.Name}"); }
            Copy(sb.ToString(), $"{_doc.Clothing.Count} items");
        }

        private void Copy(string text, string what)
        {
            try { Clipboard.SetText(text); Status($"Copied {what}."); }
            catch (Exception ex) { Status("Could not copy: " + ex.Message); }   // another program is holding the clipboard
        }

        private DispatcherTimer _searchTimer;

        private void SlotBox_SelectionChanged(object sender, SelectionChangedEventArgs e) { e.Handled = true; if (!_loading) Search(); }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_searchTimer == null)
            {
                _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
                _searchTimer.Tick += (s, a) => Search();
            }
            _searchTimer.Stop();
            _searchTimer.Start();
        }

        private const string AllWearables = "", Bundles = "group:Bundles", Whole = "group:";

        /// <summary>Which body the wardrobe lists clothes for: true = female, null = both, or nothing listed yet.</summary>
        private bool? _listedFor;

        private void BodyBox_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_loading) Search(); }

        /// <summary>The gender picked in the wardrobe, or null when it goes by the avatar or lists both.</summary>
        private bool? PickedFemale => !AvatarExtras.Shown ? null : BodyBox.SelectedIndex == 1 ? false : BodyBox.SelectedIndex == 2 ? true : (bool?)null;

        private void Search()
        {
            _searchTimer?.Stop();
            if (!_namesReady || !_built) return;
            string tag = (SlotBox.SelectedItem as ComboBoxItem)?.Tag as string, text = SearchBox.Text, note = "";
            bool female = PickedFemale ?? _doc.IsFemale, both = AvatarExtras.Shown && BodyBox.SelectedIndex == 3;
            bool? body = both ? (bool?)null : female;
            _listedFor = body;
            int others = 0;     // found, but only for the other body
            List<WardrobeItem> found;
            if (tag != null && tag.StartsWith("group:", StringComparison.Ordinal))
            {
                string group = tag.Substring(6);
                found = HomeCatalogue.Search(group.Length == 0 ? null : group, body, text).Select(WardrobeItem.Of).ToList();
                if (found.Count == 0 && !both) others = HomeCatalogue.Search(group.Length == 0 ? null : group, !female, text).Count;
                note = $"{found.Count:N0} found";
            }
            else
            {
                found = AvatarClothing.Search(body, string.IsNullOrEmpty(tag) ? null : tag, text).Select(i => WardrobeItem.Of(i, string.IsNullOrEmpty(tag))).ToList();
                note = both ? $"{found.Count:N0} for both genders" : $"{found.Count:N0} for {(female ? "female" : "male")} avatars";
                if (found.Count == 0 && !both) others = AvatarClothing.Search(!female, string.IsNullOrEmpty(tag) ? null : tag, text).Count;
                string id = AvatarFile.NormalizeId(text);
                if (found.Count == 0 && id != null)
                {
                    // a pasted UUID that isn't clothing for this body: show what it is; an unknown one can still be worn
                    var known = AvatarClothing.Find(id);
                    var entry = HomeCatalogue.Find(id);
                    found.Add(known == null && entry != null ? WardrobeItem.Of(entry) : WardrobeItem.Of(known ?? new ClothingItem { Id = id, Name = id, Slot = "Unknown", Female = female }, true));
                    note = known != null ? "made for the other gender" : entry != null ? "can't be worn" : "not in the list, can still be worn";
                }
            }
            if (both)
                foreach (var i in found)
                {
                    if (i.Wearable != null) { if (i.Wearable.Slot != "Unknown") i.Body = i.Wearable.Female ? "F" : "M"; continue; }
                    var entry = i.Entry;
                    if (entry == null || !entry.IsBundle || !entry.Contains.Any(x => AvatarClothing.Find(x) != null)) continue;
                    var b = HomeCatalogue.Bodies(entry);
                    i.Body = b.Male && b.Female ? "M F" : b.Female ? "F" : "M";
                }
            if (SortBox.SelectedIndex > 0)
            {
                string Date(WardrobeItem i) { string d = HomeCatalogue.Find(i.Id)?.FirstSeen; return string.IsNullOrEmpty(d) ? null : d; }
                var dated = found.Select(i => (I: i, D: Date(i))).Where(x => x.D != null);
                var rest = found.Where(i => Date(i) == null);
                found = (SortBox.SelectedIndex == 1 ? dated.OrderByDescending(x => x.D, StringComparer.Ordinal) : dated.OrderBy(x => x.D, StringComparer.Ordinal)).Select(x => x.I).Concat(rest).ToList();
            }
            Tiles.Note = found.Count == 0 && others > 0 ? $"Nothing for {(female ? "female" : "male")} avatars, but {others:N0} for {(female ? "male" : "female")} ones." + (AvatarExtras.Shown ? $" Pick \"{(female ? "Male" : "Female")}\" above to see them." : "") : found.Count == 0 ? "Nothing found. Try fewer words, or \"Whole catalogue\"." : "";
            Tiles.Show(found);
            FoundText.Text = note;
        }

        private void SearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Down) { Tiles.Focus(); Tiles.Select(0); e.Handled = true; return; }
            if (e.Key != Key.Enter) return;
            Search();
            if (Tiles.Items.Count == 1) OpenItem(Tiles.Items[0]);
            e.Handled = true;
        }

        private void WearButton_Click(object sender, RoutedEventArgs e) => WearSelected(false);
        private void AddExtraButton_Click(object sender, RoutedEventArgs e) => WearSelected(true);
        private void DetailsButton_Click(object sender, RoutedEventArgs e) { if (Tiles.Selected == null) Status("Select an item in the wardrobe first."); else ShowDetails(Tiles.Selected); }

        private void WearSelected(bool extra)
        {
            if (Tiles.Selected == null) { Status("Select an item in the wardrobe first."); return; }
            Wear(Tiles.Selected, extra);
        }

        /// <summary>Double-click or Enter: wear it, or show what it is when it can't be worn.</summary>
        private void OpenItem(WardrobeItem item)
        {
            if (item.Wearable != null || item.Entry?.IsBundle == true) Wear(item, false);
            else ShowDetails(item);
        }

        private static WardrobeItem ById(string id)
        {
            var w = AvatarClothing.Find(id);
            if (w != null) return WardrobeItem.Of(w, true);
            var e = HomeCatalogue.Find(id);
            return e != null ? WardrobeItem.Of(e) : new WardrobeItem { Id = id, Name = id, Sub = "Unknown", Wearable = new ClothingItem { Id = id, Name = id, Slot = "Unknown" } };
        }

        private static string OtherBody => AvatarExtras.Shown ? "Home needs the Revamped EBOOT to show clothes of the other gender." : "Home doesn't show clothes of the other gender properly.";

        private void Wear(WardrobeItem item, bool extra)
        {
            var entry = item.Entry;
            var parts = new List<ClothingItem>();
            int others = 0;
            bool want = PickedFemale ?? _doc.IsFemale;      // a picked gender goes on as made
            if (item.Wearable != null) parts.Add(item.Wearable);
            else if (entry != null && entry.Contains.Length > 0)
            {
                foreach (var w in entry.Contains.Select(AvatarClothing.Find)) if (w == null || w.Female != want) others++; else parts.Add(w);
                if (parts.Count == 0) { Status($"Nothing in {item.Name} is made for {(want ? "female" : "male")} avatars."); return; }
            }
            else { Status($"{item.Name} can't be worn. Details shows what it is."); return; }

            var off = new List<string>();
            var on = new List<ClothingItem>();
            var trial = _doc.Clone();
            foreach (var p in parts)
            {
                var part = p;
                if (part.Slot != "Unknown" && part.Female != _doc.IsFemale && part.Female != want)
                {
                    var twin = AvatarClothing.Counterpart(part.Id);
                    if (twin == null) { Status($"{part.Name} is made for the {(part.Female ? "female" : "male")} body."); return; }
                    part = twin;
                }
                if (trial.Clothing.Contains(part.Id, StringComparer.OrdinalIgnoreCase)) continue;
                if (extra || part.Slot == "Unknown") trial.Clothing.Add(part.Id);
                else off.AddRange(AvatarClothing.Wear(trial, part));
                on.Add(part);
            }
            if (on.Count == 0) { Status($"{item.Name} is already worn."); return; }
            if (trial.Clothing.Count > AvatarFile.MaxItems) { Status($"An avatar can wear {AvatarFile.MaxItems} items at most. Take something off first."); return; }
            Edit(null, () => _doc.Clothing = trial.Clothing);
            off.RemoveAll(x => on.Any(o => o.Id == x));
            string names = string.Join(", ", off.Select(x => AvatarClothing.Find(x)?.Name ?? x));
            string gap = "";
            var worn = _doc.Clothing.Select(AvatarClothing.Find).Where(i => i != null).Select(i => i.Slot).ToList();
            if (off.Any(x => AvatarClothing.Find(x)?.Slot == "Outfit"))
                gap = !worn.Contains("Legs") ? " There are no trousers now." : !worn.Contains("Torso") ? " There is no top now." : "";
            Status($"Put on {(on.Count == 1 ? on[0].Name : on.Count + " items from " + item.Name)}." + (off.Count > 0 ? $" Took off {names}." : "") + gap + (others > 0 ? $" {others} other item(s) in the bundle are for the other gender or can't be worn." : "")
                + (on.Any(o => o.Slot != "Unknown" && o.Female != _doc.IsFemale) ? " " + OtherBody : ""));
        }

        private void RemoveWorn(string id)
        {
            int i = _doc.Clothing.FindIndex(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
            if (i < 0) return;
            WornList.SelectedIndex = i;
            TakeOff();
        }

        private static readonly string[] RandomSlots = { "Torso", "Legs", "Feet", "Hair" }, MaybeSlots = { "Glasses", "Jewellery", "Hands", "HeadPhones", "FacialHair" };

        private void RandomOutfitButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_namesReady) return;
            var rnd = new Random();
            var by = AvatarClothing.Items.Values.Where(i => i.Female == _doc.IsFemale && i.Name.Length > 0).ToLookup(i => i.Slot);
            ClothingItem Pick(string slot) { var l = by[slot].ToList(); return l.Count == 0 ? null : l[rnd.Next(l.Count)]; }
            var slots = new List<string>(rnd.Next(5) == 0 ? new[] { "Outfit", "Feet", "Hair" } : RandomSlots);
            if (rnd.Next(4) == 0) slots[slots.IndexOf("Hair")] = "Hat";
            slots.AddRange(MaybeSlots.Where(x => rnd.Next(5) == 0));
            var trial = _doc.Clone();
            foreach (var item in slots.Select(Pick).Where(x => x != null)) AvatarClothing.Wear(trial, item);
            if (trial.Clothing.Count > AvatarFile.MaxItems) trial.Clothing.RemoveRange(AvatarFile.MaxItems, trial.Clothing.Count - AvatarFile.MaxItems);
            Edit(null, () => _doc.Clothing = trial.Clothing);
            Status("A random outfit. Click again for another, or Undo.");
        }

        // ------------------------------------------------------------------ menus, details, drag and drop

        private void AddTo(ContextMenu m, string text, Action click, bool enabled = true)
        {
            var i = new MenuItem { Header = text, Style = S("AvatarMenuItemStyle"), IsEnabled = enabled };
            i.Click += (s, e) => click();
            m.Items.Add(i);
        }

        private static void Line(ContextMenu m) => m.Items.Add(new Separator { Template = LineTemplate(), Focusable = false });

        private static ControlTemplate LineTemplate()
        {
            var b = new FrameworkElementFactory(typeof(Border));
            b.SetValue(HeightProperty, 1.0);
            b.SetValue(Border.BackgroundProperty, Solid(0x40, 0x40, 0x40));
            b.SetValue(MarginProperty, new Thickness(8, 4, 8, 4));
            return new ControlTemplate(typeof(Separator)) { VisualTree = b };
        }

        private ContextMenu ItemMenu(WardrobeItem item)
        {
            var m = new ContextMenu { Style = S("AvatarMenuStyle") };
            var entry = item.Entry;
            bool worn = _doc.Clothing.Contains(item.Id, StringComparer.OrdinalIgnoreCase), bundle = entry?.IsBundle == true;
            if (worn) AddTo(m, "Take Off", () => RemoveWorn(item.Id));
            else if (bundle) AddTo(m, "Wear All", () => Wear(item, false));
            else if (item.Wearable != null) { AddTo(m, "Wear", () => Wear(item, false)); AddTo(m, "Add as Extra", () => Wear(item, true)); }
            AddTo(m, "View Details", () => ShowDetails(item));
            Line(m);
            if (item.Wearable != null && item.Wearable.Slot != "Unknown") AddTo(m, "More " + item.Wearable.Place, () => Look(item.Wearable.Slot, ""));
            if (!string.IsNullOrEmpty(entry?.Maker)) AddTo(m, "More by " + entry.Maker, () => Look(Whole, entry.Maker));
            AddTo(m, "Copy UUID", () => Copy(item.Id, "the UUID"));
            AddTo(m, "Copy Name", () => Copy(item.Name, "the name"));
            if (entry != null && entry.Category != "NoSDAT") { Line(m); AddTo(m, "Save SDAT...", () => SaveSdat(item)); }
            string folder = HomeItems.Folder(item.Id);
            if (folder != null) AddTo(m, "Open Unpacked Folder", () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true }); } catch (Exception ex) { Status("Could not open the folder: " + ex.Message); } });
            return m;
        }

        /// <summary>Sets the wardrobe's place and search text.</summary>
        private void Look(string tag, string text)
        {
            _loading = true;
            SlotBox.SelectedItem = SlotBox.Items.OfType<ComboBoxItem>().FirstOrDefault(x => (x.Tag as string ?? "") == tag) ?? SlotBox.Items[0];
            SearchBox.Text = text;
            _loading = false;
            Search();
        }

        private void ShowDetails(WardrobeItem item)
        {
            var w = new ItemDetailsWindow(item, i => { Wear(i, false); Tiles.Refresh(); }, SaveSdat, ItemMenu, id => _doc.Clothing.Contains(id, StringComparer.OrdinalIgnoreCase)) { Owner = Window.GetWindow(this) };
            w.Show();
        }

        private async void SaveSdat(WardrobeItem item)
        {
            string version = HomeCatalogue.Find(item.Id)?.Version;
            var d = new SaveFileDialog { Title = "Save the item's SDAT", Filter = "SDAT (*.sdat)|*.sdat", FileName = item.Id + (string.IsNullOrEmpty(version) ? "" : "_" + version) + ".sdat", OverwritePrompt = true };
            StartIn(d);
            if (d.ShowDialog() != true) return;
            try
            {
                string from = await HomeItems.Sdat(item.Id);
                await Task.Run(() => File.Copy(from, d.FileName, true));
                ItemSteps.Say(item.Id, "saved as " + d.FileName, ItemStep.Is.Unpacked);
            }
            catch (Exception ex) { ItemSteps.Say(item.Id, "couldn't be saved: " + (ex is System.Net.Http.HttpRequestException h && h.StatusCode == System.Net.HttpStatusCode.NotFound ? "it isn't in the depot" : ex.Message), ItemStep.Is.Failed); }
        }

        private const string WornFormat = "NautilusWornItem";
        private Point? _wornPress;

        private void WornList_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            var row = ItemsControl.ContainerFromElement(WornList, e.OriginalSource as DependencyObject) as ListBoxItem;
            if (!((row?.Content as FrameworkElement)?.Tag is string id) || !_namesReady) return;
            row.IsSelected = true;
            var m = ItemMenu(ById(id));
            m.PlacementTarget = row; m.IsOpen = true;
            e.Handled = true;
        }

        private void WornList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => _wornPress = ItemsControl.ContainerFromElement(WornList, e.OriginalSource as DependencyObject) is ListBoxItem ? e.GetPosition(WornList) : (Point?)null;

        private void WornList_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (_wornPress == null || e.LeftButton != MouseButtonState.Pressed) { _wornPress = null; return; }
            var d = e.GetPosition(WornList) - _wornPress.Value;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _wornPress = null;
            if (SelectedWorn is string id) DragDrop.DoDragDrop(WornList, new DataObject(WornFormat, id), DragDropEffects.Move);
        }

        private void AvatarRoot_DragLeave(object sender, DragEventArgs e) => ViewFrame.BorderBrush = Brushes.Black;

        /// <summary>Wardrobe tiles can be dropped anywhere on the avatar's side; worn items on the wardrobe. True when it was one of those.</summary>
        private bool DragItem(DragEventArgs e, bool drop, bool overTiles)
        {
            bool tile = e.Data.GetDataPresent(ItemTiles.DragFormat), worn = e.Data.GetDataPresent(WornFormat);
            if (!tile && !worn) return false;
            bool ok = tile ? !overTiles : overTiles;
            e.Effects = !ok ? DragDropEffects.None : tile ? DragDropEffects.Copy : DragDropEffects.Move;
            e.Handled = true;
            ViewFrame.BorderBrush = tile && ok && !drop ? Main?.SelectedThemeColor ?? Brushes.Red : Brushes.Black;
            if (!drop || !ok) return true;
            string id = e.Data.GetData(tile ? ItemTiles.DragFormat : WornFormat) as string;
            if (id == null) return true;
            Dispatcher.BeginInvoke(new Action(() => { if (tile) Wear(ById(id), false); else RemoveWorn(id); }));      // after the drag has ended
            return true;
        }

        private void CollectionsBox_LostFocus(object sender, RoutedEventArgs e) => TakeCollections();
        private void CollectionsBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { TakeCollections(); e.Handled = true; } }

        private void TakeCollections()
        {
            if (_loading) return;
            var parts = CollectionsBox.Text.Split(new[] { ' ', ',', ';', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var ids = parts.Select(AvatarFile.NormalizeId).ToList();
            if (ids.Contains(null)) Status($"\"{parts[ids.IndexOf(null)]}\" is not a UUID, so the collections were left as they were.");
            else if (ids.Count > AvatarFile.MaxItems) Status($"An avatar can have {AvatarFile.MaxItems} collections at most.");
            else if (!ids.SequenceEqual(_doc.Collections, StringComparer.OrdinalIgnoreCase)) Edit(null, () => _doc.Collections = ids);
            CollectionsBox.Text = string.Join(" ", _doc.Collections);
        }

        // ------------------------------------------------------------------ right-click jobs (Shell\ShellJobs.cs)

        /// <summary>One file converted without opening it here: JSON, AVTR, 140 (rewritten in the 1.40 layout), FACE or OUTFIT. Returns the new file.</summary>
        internal static string Convert(string file, string target, string outputFolder)
        {
            var a = AvatarFile.Load(file);
            var part = target == "FACE" ? AvatarPart.FaceOnly : target == "OUTFIT" ? AvatarPart.OutfitOnly
                : a.HasFace && a.HasOutfit ? AvatarPart.Everything : a.HasFace ? AvatarPart.FaceOnly : AvatarPart.OutfitOnly;
            if (part == AvatarPart.FaceOnly && !a.HasFace) throw new InvalidDataException("There is no face in this file, only an outfit.");
            if (part == AvatarPart.OutfitOnly && !a.HasOutfit) throw new InvalidDataException("There is no outfit in this file, only a face.");
            if (target == "JSON" && part != AvatarPart.Everything) throw new InvalidDataException("The game's JSON needs a whole avatar; this file only has " + (a.HasFace ? "a face." : "an outfit."));
            string suffix = target == "JSON" ? ".avtr.json" : target == "AVTR" ? ".AVTR" : target == "140" ? "_140.AVTR" : "_" + target + ".AVTR";
            string output = Path.Combine(outputFolder, Stem(file).ToUpperInvariant() + suffix);
            a.Save(output, part, AvatarClothing.TypeOf);
            return output;
        }
    }
}
