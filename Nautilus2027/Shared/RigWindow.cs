#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Nautilus2027.Formats;

namespace Nautilus2027
{
    /// <summary>Asked on the MDL tab when a model comes with bones, face shapes or the form of a person: on the avatar's skeleton, on its own, or still?</summary>
    internal sealed class RigQuestion : ThemedWindow
    {
        public RigKeep Keep { get; private set; }
        public bool Female { get; private set; }
        public bool ForAll { get; private set; }
        /// <summary>A full body suit, with the animations that were found.</summary>
        public bool Suit { get; private set; }

        private double? _height;                // chosen here, in metres
        private bool _asItIs;

        /// <summary>The Scale % for a model that isn't worn, given the tab's: for this model, and for the others with "The same for".</summary>
        public double PercentFor(ModelSize size, double percent) =>
            _asItIs ? 100 : _height == null && (percent != 100 || size == null || !size.Odd(percent)) ? percent : size?.PercentFor(_height ?? ModelSize.Avatar) ?? percent;

        public RigQuestion(string file, (int Bones, string Maker, bool Person, int Shapes, int Face, bool Female) has, int others, ResourceDictionary styles, IReadOnlyList<ForeignMoves.Found> moves = null, ModelSize size = null, double percent = 100)
        {
            if (styles != null) Resources.MergedDictionaries.Add(styles);
            Title = "Convert to MDL: " + file;
            Width = 520; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var root = new StackPanel { Margin = new Thickness(18, 10, 18, 14) };
            var facts = new List<string>();
            if (has.Bones > 1) facts.Add($"{has.Bones} bones{(has.Maker != null ? $" ({has.Maker})" : "")}");
            if (has.Shapes > 0) facts.Add($"{has.Shapes} shape{(has.Shapes == 1 ? "" : "s")}{(has.Face > 0 ? $", enough for {has.Face} of Home's 43 face movements" : "")}");
            int inside = moves?.Count(m => !m.Beside) ?? 0, beside = moves?.Count(m => m.Beside) ?? 0;
            string Many(int n) => n + (n == 1 ? " animation" : " animations");
            int faces = moves?.Count(m => !m.Beside && m.Face != null) ?? 0;
            if (inside > 0) facts.Add(Many(inside) + (faces == 0 ? "" : faces == inside ? " with a moving face" : $" ({faces} with a moving face)"));
            string text0 = facts.Count == 0 ? "This model looks like a person, but has no bones." : "This model has " + (facts.Count == 1 ? facts[0] : string.Join(", ", facts.Take(facts.Count - 1)) + " and " + facts[facts.Count - 1]) + ".";
            if (beside > 0) text0 += $" There {(beside == 1 ? "is" : "are")} {beside} more next to it that {(beside == 1 ? "fits" : "fit")}.".Replace(" more next", inside > 0 ? " more next" : (beside == 1 ? " animation next" : " animations next"));
            root.Children.Add(new TextBlock { Text = text0, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(0, 0, 0, inside + beside > 0 ? 4 : 12) });
            if (inside + beside > 0)
            {
                var names = moves.Select(m => m.Name).Distinct().ToList();
                root.Children.Add(new TextBlock { Text = string.Join(", ", names.Take(12)) + (names.Count > 12 ? $" and {names.Count - 12} more" : ""), Foreground = DimText, TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 12), ToolTip = string.Join("\n", moves.Select(m => $"{m.Name}  ({m.Length:0.0} s, {System.IO.Path.GetFileName(m.File)})")) });
            }

            var list = new List<RadioButton>();
            void Add(object keep, string text, string more, FrameworkElement extra = null)
            {
                var b = new RadioButton { GroupName = "Rig", Tag = keep, Style = AppStyle("ModernRadioButtonStyle"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 10, 0) };
                var t = new StackPanel { Background = Brushes.Transparent, Cursor = Cursors.Hand };
                var top = new StackPanel { Orientation = Orientation.Horizontal };
                top.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.Bold, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
                if (extra != null) { extra.Margin = new Thickness(14, 0, 0, 0); top.Children.Add(extra); }
                t.Children.Add(top);
                t.Children.Add(new TextBlock { Text = more, Foreground = DimText, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
                t.MouseLeftButtonUp += (s, e) => b.IsChecked = true;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
                DockPanel.SetDock(b, Dock.Left);
                row.Children.Add(b); row.Children.Add(t);
                root.Children.Add(row);
                list.Add(b);
            }
            var man = new RadioButton { Content = "Male", GroupName = "RigBody", IsChecked = !has.Female, Style = AppStyle("AvatarChoiceStyle") };
            var woman = new RadioButton { Content = "Female", GroupName = "RigBody", IsChecked = has.Female, Style = AppStyle("AvatarChoiceStyle") };
            var bodies = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 0, 0, 14) };
            bodies.Children.Add(new TextBlock { Text = "On the body of a", Foreground = DimText, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            bodies.Children.Add(man); bodies.Children.Add(woman);
            Add("suit", inside + beside > 0 ? "Full body suit with its animations" : "Full body suit", "A whole object that avatars can wear, ready for an SDAT. " + (inside + beside > 0 ? "Its animations are moved onto the avatar's skeleton and put in the right boxes: walk, run, idle, and the rest in the emote menu. You can change them." : "You can add animations.") + " You check the points of its rig first.");
            Add(RigKeep.Avatar, "Only the model, rigged for an avatar", "An MDL on the avatar's skeleton, for clothes. It moves with Home's own animations, and its face can blink, talk and show expressions.");
            root.Children.Add(bodies);
            Add(RigKeep.Own, has.Bones > 1 ? "Convert it completely, as it is" : "Leave it as it is", has.Bones > 1 ? $"With its own skeleton (SKN){(inside + beside > 0 ? " and its animations (ANI)" : "")}, for things that aren't worn, such as companions." : "A still model, for furniture and scenes.");
            if (has.Bones > 1) Add(RigKeep.None, "No skeleton", "A still model, for furniture and scenes.");
            list[has.Person ? 0 : 2].IsChecked = true;
            if (size?.PercentFor(1) != null) root.Children.Add(HeightRow(size, percent, () => { if (list[0].IsChecked == true || list[1].IsChecked == true) list[2].IsChecked = true; }));
            foreach (var b in new[] { man, woman }) b.Checked += (s, e) => { if (list[0].IsChecked != true && list[1].IsChecked != true) list[0].IsChecked = true; };

            var all = AppCheckBox($"The same for the other {others} model{(others == 1 ? "" : "s")}", false);
            all.Margin = new Thickness(2, 0, 0, 0); all.FontSize = 11.5; all.VerticalAlignment = VerticalAlignment.Center;
            all.Visibility = others > 0 ? Visibility.Visible : Visibility.Hidden;
            var foot = new DockPanel { LastChildFill = false };
            var ok = AppButton("  Continue  ", (s, e) => { var chosen = list.First(b => b.IsChecked == true).Tag; Suit = chosen is string; Keep = chosen is RigKeep k ? k : RigKeep.Avatar; Female = woman.IsChecked == true; ForAll = all.IsChecked == true; DialogResult = true; });
            ok.IsDefault = true; ok.Margin = new Thickness(0);
            var skip = AppButton("  Skip This Model  ", (s, e) => DialogResult = false);
            skip.IsCancel = true; skip.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(skip, Dock.Right); DockPanel.SetDock(ok, Dock.Right);
            foot.Children.Add(all); foot.Children.Add(skip); foot.Children.Add(ok);
            root.Children.Add(foot);
            Body = root;
        }

        /// <summary>How tall it will be in Home, to change. An odd size (a file made in centimetres, say) starts at an avatar's height.</summary>
        private FrameworkElement HeightRow(ModelSize size, double percent, Action used)
        {
            var box = new TextBox { Style = AppStyle("AvatarNumberStyle"), Width = 62, Height = 23, VerticalAlignment = VerticalAlignment.Center };
            var says = new TextBlock { Foreground = DimText, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) };
            bool odd = percent == 100 && size.Odd(percent), filling = false;
            void Say()
            {
                double p = PercentFor(size, percent);
                says.Text = $"{ModelSize.Text(size.At(p).Value)}, at {p.ToString("0.##", CultureInfo.InvariantCulture)}% of the file's size." +
                            (odd && _height == null && !_asItIs ? $" As it is, it would be {ModelSize.Text(size.At(100).Value.Y)} tall." : "") + " An avatar is 1.80 m. Worn models always get an avatar's size.";
            }
            void Fill() { filling = true; double tall = size.At(PercentFor(size, percent)).Value.Y; box.Text = tall.ToString(tall < 0.1 ? "0.00##" : "0.00", CultureInfo.InvariantCulture); filling = false; Say(); }
            box.TextChanged += (s, e) =>
            {
                if (filling) return;
                used();
                bool ok = double.TryParse(box.Text.Trim().TrimEnd('m').Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double h) && h > 0 && h < 100000;
                if (ok) { _height = h; _asItIs = false; Say(); } else says.Text = "Type a height in metres, such as 1.80.";
            };
            box.LostKeyboardFocus += (s, e) => Fill();
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = "Height in Home, if not worn", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Text = "m", Foreground = DimText, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 10, 0) });
            foreach (var b in new[] { AppButton("As It Is", (s, e) => { used(); _height = null; _asItIs = true; Fill(); }) })
            {
                b.FontSize = 11.5; b.Padding = new Thickness(6, 2, 6, 2); b.Margin = new Thickness(0, 0, 6, 0);
                row.Children.Add(b);
            }
            Fill();
            var all = new StackPanel { Margin = new Thickness(26, 0, 0, 14) };
            all.Children.Add(row); all.Children.Add(says);
            return all;
        }
    }

    /// <summary>
    /// The rig editor: the model with the points it is rigged by, to drag into place from the front and the side, and beside it the result on the avatar's skeleton, standing,
    /// walking or making faces. Formats\RigFit.cs does the work.
    /// </summary>
    internal sealed class RigWindow : ThemedWindow
    {
        private readonly string _file;
        private readonly RigFit _rig;
        private readonly RigBoard _board;
        private readonly AvatarView _view = new AvatarView { WholeBody = true };
        private readonly TextBlock _facts, _count;
        private int _level = 1;                         // the one shown
        private readonly ComboBox _face, _show;
        private readonly CheckBox _mirror, _weights, _fingers;
        private readonly Button _make, _suit;
        private readonly DispatcherTimer _wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        private readonly StackPanel _parts = new StackPanel();
        private readonly ResourceDictionary _styles;
        private List<RigFit.Fitted> _fitted;
        private RigFit _made;                           // the settings _fitted was made with
        private int _serial;
        private bool _busy, _filling;
        private Task _work = Task.CompletedTask;

        /// <summary>The model on the avatar's skeleton, when the window was closed with Make MDL.</summary>
        public RigJob Job { get; private set; }

        private readonly IReadOnlyList<ForeignMoves.Found> _moves;      // the animations that came with the model
        private readonly bool _forSuit;

        /// <summary>forSuit: a full body suit is what it is for, and the window closes when that has been made.</summary>
        public RigWindow(string file, RigFit rig, ResourceDictionary styles, IReadOnlyList<ForeignMoves.Found> moves = null, bool forSuit = false)
        {
            _file = file; _rig = rig; _styles = styles; _moves = moves; _forSuit = forSuit;
            if (styles != null) Resources.MergedDictionaries.Add(styles);
            Title = "Rig for an Avatar: " + System.IO.Path.GetFileName(file);
            Width = 1180; Height = 780; MinWidth = 900; MinHeight = 560; WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var root = new Grid { Margin = new Thickness(12, 8, 12, 12) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition());
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(232) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            void Put(FrameworkElement e, int row, int column) { Grid.SetRow(e, row); Grid.SetColumn(e, column); root.Children.Add(e); }
            Button Small(string text, Action click, string tip) { var b = new Button { Content = $" {text} ", Style = AppStyle("AvatarButtonStyle"), ToolTip = tip, Margin = new Thickness(0, 0, 5, 0) }; b.Click += (s, e) => click(); return b; }

            // above the points: from where
            _board = new RigBoard(_rig) { SelectedThemeColor = SelectedThemeColor };
            _board.Changed += () => Again();
            _board.Pointed += t => Hint(t);
            var from = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 7) };
            foreach (var (name, face, side, tip) in new[] { ("Front", false, false, "The whole body from the front"), ("Side", false, true, "The whole body from the side: how far forward or back the points are"), ("Face", true, false, "The face from the front"), ("Face Side", true, true, "The face from the side") })
            {
                var b = new RadioButton { Content = name, GroupName = "RigFrom", IsChecked = name == "Front", Style = AppStyle("AvatarChoiceStyle"), ToolTip = tip };
                b.Checked += (s, e) => { _board.Look(face, side); _view.WholeBody = !face; };
                from.Children.Add(b);
            }
            from.Children.Add(new Border { Width = 10 });
            from.Children.Add(Small("Undo", () => _board.Undo(), "Put the last point back (Ctrl+Z)"));
            from.Children.Add(Small("Guess Again", () => { _board.Remember(); _rig.Guess(); _board.Refresh(); FillParts(); Again(); }, "Find all points again, for example after changing the parts or the way it faces"));
            from.Children.Add(Small("Turn", () => Turn(Vector3.UnitY, 90), "Turn the model a quarter to the left. It should face you in the front view."));
            from.Children.Add(Small("Tip", () => Turn(Vector3.UnitX, -90), "Tip the model over a quarter, when it is lying down"));
            Put(from, 0, 0);
            Put(new Border { Child = _board, Background = Brushes.Black, BorderBrush = Brushes.Black, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0) }, 1, 0);

            // above the result: what it does
            ComboBox Combo(double width, string tip) => new ComboBox { Style = AppStyle("DarkModeComboBoxStyle"), Width = width, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
            var over = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 7) };
            over.Children.Add(new TextBlock { Text = "Result", FontWeight = FontWeights.Bold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            _show = Combo(170, "Try it out: the avatar's own movements and expressions");
            over.Children.Add(_show);
            var level = Combo(76, "The model as it is close by, and the lighter ones Home shows further away");
            foreach (string l in new[] { "LOD 1", "LOD 2", "LOD 3" }) level.Items.Add(new ComboBoxItem { Content = l });
            level.SelectedIndex = 0; level.Margin = new Thickness(8, 0, 0, 0);
            level.SelectionChanged += (s, e) => { e.Handled = true; _level = level.SelectedIndex + 1; Again(); };
            over.Children.Add(level);
            _count = new TextBlock { Foreground = DimText, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            over.Children.Add(_count);
            Put(over, 0, 1);
            Put(new Border { Child = _view, BorderBrush = Brushes.Black, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 10, 0) }, 1, 1);

            // options
            var opt = new StackPanel();
            TextBlock Head(string t, double above = 12) => new TextBlock { Text = t, Style = AppStyle("AvatarHeadingStyle"), Margin = new Thickness(0, above, 0, 5) };
            opt.Children.Add(Head("Avatar", 0));
            var bodies = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (bool f in new[] { false, true })
            {
                var b = new RadioButton { Content = f ? "Female" : "Male", GroupName = "RigWho", IsChecked = _rig.Female == f, Style = AppStyle("AvatarChoiceStyle") };
                b.Checked += (s, e) => { _rig.Female = f; FillShow(); Again(); };
                bodies.Children.Add(b);
            }
            opt.Children.Add(bodies);
            CheckBox Tick(string text, bool on, string tip, Action<bool> set)
            {
                var c = AppCheckBox(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 11.5 }, on);
                c.ToolTip = tip; c.Margin = new Thickness(0, 0, 0, 7);
                c.Checked += (s, e) => { if (!_filling) set(true); }; c.Unchecked += (s, e) => { if (!_filling) set(false); };
                opt.Children.Add(c);
                return c;
            }
            opt.Children.Add(Head("Rig"));
            _mirror = Tick("Both sides together", true, "Moving a point on one side moves the one on the other side too", v => _board.Mirror = v);
            bool skin = _rig.HasBones && _rig.Parts.Any(p => p.Source.Skin != null);
            _weights = Tick("Skin weights from the file", _rig.OwnWeights, skin ? "Off: work them out from the points and the avatar's body" : "The file has no bones that are known, so the weights are worked out from the points and the avatar's body", v => { _rig.OwnWeights = v; _fingers.IsEnabled = v && _rig.HasFingers; if (!v) _fingers.IsChecked = false; Again(); });
            _weights.IsEnabled = skin;
            _fingers = Tick("Fingers move one by one", _rig.Fingers, _rig.HasFingers ? "Off: the fingers stay as they are and go along with the hand" : "Only when the file has bones in its fingers", v => { _rig.Fingers = v; Again(); });
            _fingers.IsEnabled = _rig.HasFingers && _rig.OwnWeights;
            opt.Children.Add(Head("Face movements"));
            _face = Combo(226, "Blinking, brows, mouth, jaw: 43 movements that Home's expressions, emotes and talking use");
            foreach (var (t, v) in _rig.FaceShapes > 0 ? new[] { ($"The file's {_rig.FaceShapes}, the rest from the avatar", RigFace.FileThenAvatar), ($"Only the file's {_rig.FaceShapes}", RigFace.File), ("All from the avatar", RigFace.Avatar), ("None", RigFace.None) } : new[] { ("From the avatar", RigFace.Avatar), ("None", RigFace.None) }) _face.Items.Add(new ComboBoxItem { Content = t, Tag = v });
            _face.SelectedIndex = 0;
            _rig.Face = (RigFace)((ComboBoxItem)_face.SelectedItem).Tag;
            _face.SelectionChanged += (s, e) => { e.Handled = true; _rig.Face = (RigFace)((ComboBoxItem)_face.SelectedItem).Tag; Again(); };
            opt.Children.Add(_face);
            opt.Children.Add(Head("Triangles"));
            opt.Children.Add(TrianglesRow());
            opt.Children.Add(Head("Parts"));
            var legend = new DockPanel { Margin = new Thickness(0, 0, 12, 3) };
            foreach (var (t, tip) in new[] { ("Face", "Moves with the face. Untick hats, glasses and hair that get bent."), ("In", "Goes into the model") }) { var l = new TextBlock { Text = t, Width = 34, TextAlignment = TextAlignment.Center, FontSize = 10.5, Foreground = DimText, ToolTip = tip }; DockPanel.SetDock(l, Dock.Right); legend.Children.Add(l); }
            legend.Children.Add(new TextBlock { Text = $"{_rig.Parts.Count} part{(_rig.Parts.Count == 1 ? "" : "s")}", FontSize = 10.5, Foreground = DimText });
            opt.Children.Add(legend);
            var side2 = new DockPanel();
            DockPanel.SetDock(opt, Dock.Top);
            side2.Children.Add(opt);
            side2.Children.Add(new Border { Background = PanelBack, CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 4, 0, 4), Child = new ScrollViewer { Content = _parts, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
            Grid.SetRowSpan(side2, 2);
            Put(side2, 0, 2);

            // under it
            var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            Grid.SetColumnSpan(foot, 3);
            var cancel = AppButton("  Cancel  ", (s, e) => Close());
            _make = AppButton("  Make MDL  ", async (s, e) => await Make());
            _make.ToolTip = "Convert with this rig, with the MDL tab's settings: LOD1, and the lighter LOD2 and LOD3 for further away";
            _suit = AppButton("  Full Body Suit...  ", async (s, e) => await Suit());
            if (_forSuit) _make.Visibility = Visibility.Collapsed;
            _suit.ToolTip = "Make the whole object: three levels of detail, textures, XMLs and ODC in a zip, with animations of your own if you like";
            foreach (var b in new[] { cancel, _suit, _make }) { b.Margin = new Thickness(6, 0, 0, 0); b.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(b, Dock.Right); foot.Children.Add(b); }
            _facts = new TextBlock { FontSize = 11.5, Foreground = DimText, TextWrapping = TextWrapping.Wrap, MaxHeight = 48, VerticalAlignment = VerticalAlignment.Center };
            foot.Children.Add(_facts);
            Put(foot, 2, 0);
            Body = root;

            FillParts(); FillShow();
            _show.SelectionChanged += (s, e) => { e.Handled = true; Play(); };
            _wait.Tick += (s, e) => { _wait.Stop(); _ = Work(); };
            Loaded += (s, e) =>
            {
                _view.Show(new AvatarFile { Rig = _rig.Female ? AvatarFile.FemaleRig : AvatarFile.MaleRig }, false, false, false, false);
                Hint(null);
                _ = Work();
            };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { _board.Undo(); e.Handled = true; } };
            Closing += (s, e) => { if (_busy) e.Cancel = true; };
        }

        /// <summary>The most triangles there may be. Heavier models start at what Home's own full body suits have.</summary>
        private FrameworkElement TrianglesRow()
        {
            if (_rig.TrianglesInFile > RigFit.HomeSuit) _rig.MaxTriangles = RigFit.HomeSuit;
            var box = new TextBox { Style = AppStyle("AvatarNumberStyle"), Width = 62, Height = 23, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = "The most triangles the model may have. Fewer are lighter for Home; the face loses the least." };
            bool filling = false;
            void Fill() { filling = true; box.Text = (_rig.MaxTriangles > 0 ? _rig.MaxTriangles : _rig.TrianglesInFile).ToString("#,0", CultureInfo.InvariantCulture); filling = false; }
            void Set(int most) { int was = _rig.MaxTriangles; _rig.MaxTriangles = most; if (most != was) Again(); }
            box.TextChanged += (s, e) =>
            {
                if (filling || !int.TryParse(System.Text.RegularExpressions.Regex.Replace(box.Text, "[ .,]", ""), out int n) || n < 200) return;       // still typing
                Set(n >= _rig.TrianglesInFile ? 0 : n);
            };
            box.LostKeyboardFocus += (s, e) => Fill();
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(box);
            foreach (var (text, most, tip) in new[] { ("18,000", RigFit.HomeSuit, "As many as the heaviest of Home's own full body suits"), ("12,000", RigFit.HomeAvatar, "As many as a dressed avatar of Home's"), ("All", 0, "As many as the file has") })
            {
                var b = new Button { Content = text, Style = AppStyle("AvatarButtonStyle"), ToolTip = tip, Margin = new Thickness(0, 0, 4, 0), IsEnabled = most < _rig.TrianglesInFile };
                b.Click += (s, e) => { Set(most); Fill(); };
                row.Children.Add(b);
            }
            Fill();
            var all = new StackPanel();
            all.Children.Add(row);
            all.Children.Add(new TextBlock { Text = $"The file has {_rig.TrianglesInFile.ToString("#,0", CultureInfo.InvariantCulture)}.", Foreground = DimText, FontSize = 10.5, Margin = new Thickness(0, 4, 0, 0) });
            return all;
        }

        private void Turn(Vector3 axis, float degrees)
        {
            _board.Forget();
            _rig.Turn(System.Numerics.Quaternion.CreateFromAxisAngle(axis, degrees * (float)Math.PI / 180));
            _rig.Guess();
            _board.Refresh();
            FillParts();
            Again();
        }

        private void Hint(string point) { if (_fitted == null || point != null) _facts.Text = point ?? "Drag the points onto the joints. Wheel zooms, right-drag moves the picture."; else Facts(); }
        private void Facts() => _facts.Text = string.Join(". ", _made.Notes.Where(n => !n.StartsWith("left out", StringComparison.Ordinal) && n.Length < 260).Select(n => char.ToUpperInvariant(n[0]) + n.Substring(1))) + ".";

        private void FillParts()
        {
            _filling = true;
            _parts.Children.Clear();
            foreach (var p in _rig.Parts)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 6, 0), Height = 22 };
                CheckBox Box(bool on, Action<bool> set)
                {
                    var c = AppCheckBox(null, on);
                    c.Width = 34; c.HorizontalAlignment = HorizontalAlignment.Center; c.VerticalAlignment = VerticalAlignment.Center; c.Padding = new Thickness(0);
                    c.Checked += (s, e) => { if (!_filling) { set(true); _board.Refresh(); Again(); } }; c.Unchecked += (s, e) => { if (!_filling) { set(false); _board.Refresh(); Again(); } };
                    DockPanel.SetDock(c, Dock.Right);
                    return c;
                }
                row.Children.Add(Box(p.Moves, v => p.Moves = v));
                row.Children.Add(Box(p.Used, v => p.Used = v));
                string mat = p.Source.Material >= 0 && p.Source.Material < _rig.Doc.Materials.Count ? _rig.Doc.Materials[p.Source.Material].Name : "";
                row.Children.Add(new TextBlock { Text = p.Name, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = $"{p.Name}\n{mat}\n{p.Vertices:N0} vertices, {p.Tris.Length / 3:N0} triangles" });
                _parts.Children.Add(row);
            }
            _filling = false;
        }

        private void FillShow()
        {
            string was = (_show.SelectedItem as ComboBoxItem)?.Content as string;
            _show.Items.Clear();
            _show.Items.Add(new ComboBoxItem { Content = "Standing" });
            var all = AvatarAnimations.For(_rig.Female);
            foreach (string n in new[] { "Idle", "Walk", "Fast walk", "Jog", "Run", "Wave", "Cheer", "Applaud", "Thumbs Down", "Bow", "Shrug", "Salsa", "Rave", "Robot", "Twist dance" })
                if (all.Body.FirstOrDefault(m => m.Name == n) is { } m) _show.Items.Add(new ComboBoxItem { Content = m.Name, Tag = m });
            foreach (string n in new[] { "Happy", "Sad", "Angry", "Confused", "Unwell", "Laugh", "Yawn", "Text chat 1", "Voice chat 1", "Look down", "Look right and up" })
                if (all.Face.FirstOrDefault(m => m.Name == n) is { } m) _show.Items.Add(new ComboBoxItem { Content = "Face: " + m.Name, Tag = (Face: m, 0) });
            _show.SelectedItem = _show.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Content == was) ?? _show.Items[0];
        }

        private void Play()
        {
            var all = AvatarAnimations.For(_rig.Female);
            object what = (_show.SelectedItem as ComboBoxItem)?.Tag;
            _view.Motion = what is AvatarMove m ? new AvatarMotion(all, m, null, true) : what is ValueTuple<AvatarMove, int> f ? new AvatarMotion(all, null, f.Item1, true) : null;
        }

        /// <summary>Something changed: work it out again as soon as things are quiet.</summary>
        private void Again() { _serial++; _wait.Stop(); _wait.Start(); }

        private async Task Work()
        {
            await _work;
            int serial = _serial;
            var done = new TaskCompletionSource<bool>();
            _work = done.Task;
            try
            {
                var now = _rig.Snapshot(); int level = _level;
                var (parts, guest, many) = await Task.Run(() =>
                {
                    var p = now.Fit(s => Dispatcher.BeginInvoke(new Action(() => { if (_fitted == null) _facts.Text = char.ToUpperInvariant(s[0]) + s.Substring(1) + "..."; })));
                    var shown = now.Level(p, level);
                    return (p, new AvatarGuest(now, shown), shown.Sum(f => f.Tris.Length / 3));
                });
                if (serial == _serial || _fitted == null)
                {
                    _fitted = parts; _made = now;
                    _count.Text = many.ToString("#,0", CultureInfo.InvariantCulture) + " triangles";
                    _view.Guest = guest;
                    _view.Show(new AvatarFile { Rig = now.Female ? AvatarFile.FemaleRig : AvatarFile.MaleRig }, false, false, false, false);
                    if (_view.Motion == null) Play();
                    Facts();
                }
            }
            catch (Exception ex) { DebugLog.Error("Rig", _file, ex); _facts.Text = "That doesn't work: " + ex.Message; }
            finally { done.SetResult(true); }
        }

        /// <summary>Waits until the result is that of the points as they are now.</summary>
        internal async Task Ready() { while (_wait.IsEnabled || !_work.IsCompleted || _fitted == null) { if (_wait.IsEnabled) { _wait.Stop(); await Work(); } else await _work; await Task.Delay(10); } }

        private void Lock(bool on) { _busy = on; _make.IsEnabled = _suit.IsEnabled = _board.IsEnabled = !on; Cursor = on ? Cursors.Wait : null; }

        internal async Task Make()
        {
            Lock(true);
            try { await Ready(); var (rig, parts) = (_made, _fitted); Job = await Task.Run(() => new RigJob { Keep = RigKeep.Avatar, Doc = rig.ToSource(parts), Further = new[] { 2, 3 }.Select(l => rig.ToSource(rig.Level(parts, l))).ToList(), Notes = rig.Notes.ToList() }); }
            finally { Lock(false); }
            Close();
        }

        internal async Task Suit()
        {
            Lock(true);
            RigGuestSuit made; string facts = _facts.Text;
            var moves = new List<AniChoice>();
            try
            {
                await Ready();
                made = new RigGuestSuit(_file, _made, _fitted);
                if (_moves != null && _moves.Count > 0)
                {
                    bool female = _made.Female;
                    facts = _facts.Text;
                    _facts.Text = $"Moving {_moves.Count} animation{(_moves.Count == 1 ? "" : "s")} onto the avatar...";
                    moves = await Task.Run(() => ForeignMoves.Move(_moves.ToList(), female));
                }
            }
            finally { _facts.Text = facts; Lock(false); }
            var w = new SuitWindow(made, System.IO.Path.GetDirectoryName(_file), _styles, moves) { Owner = this };
            w.ShowDialog();
            if (w.Made == null || !_forSuit) return;
            Job = new RigJob { Keep = RigKeep.Avatar, Suit = w.Made };
            Close();
        }
    }

    /// <summary>An imported model on its way to a full body suit (SuitWindow).</summary>
    internal sealed class RigGuestSuit
    {
        private readonly RigFit _rig;
        private readonly List<RigFit.Fitted> _parts;
        public readonly string Name, File;
        public RigGuestSuit(string file, RigFit rig, List<RigFit.Fitted> parts) { File = System.IO.Path.GetFileName(file); Name = System.IO.Path.GetFileNameWithoutExtension(file).Replace('_', ' '); _rig = rig; _parts = parts; }
        public bool Female => _rig.Female;
        public AvatarGuest Guest => new AvatarGuest(_rig, _parts);
        private RigFit.ForSuit _known;
        /// <summary>What there is on the model for the wearer to change. Takes a moment the first time.</summary>
        public RigFit.ForSuit Known { get { lock (_parts) return _known ??= _rig.Suited(_parts); } }
        public SuitModels Models(string folder, SuitLive live, Action<string> say)
        {
            say("looking at skin, hair and eyes");
            var known = Known;
            say("building the model");
            var built = ModelConverter.BuildForSuit(_rig.ToSource(_parts), "SUIT");
            var o = AvatarModel.SuitOf(built.Model, built.Textures, known, live, _rig.Female, folder, say);
            o.Notes.InsertRange(0, _rig.Notes.Concat(built.Log.Where(l => l.StartsWith("WARNING", StringComparison.Ordinal))));
            return o;
        }
    }

    /// <summary>The model from the front or the side, with its points to drag.</summary>
    internal sealed class RigBoard : Grid
    {
        private readonly RigFit _rig;
        private readonly Image _image = new Image { Stretch = Stretch.Fill };
        private readonly Canvas _over = new Canvas { ClipToBounds = true, Background = Brushes.Transparent };
        private readonly Dictionary<(RigPoint, bool Right), Ellipse> _dots = new Dictionary<(RigPoint, bool), Ellipse>();
        private readonly List<(Line Line, (RigPoint, bool) A, (RigPoint, bool) B)> _lines = new List<(Line, (RigPoint, bool), (RigPoint, bool))>();
        private readonly TextBlock _name = new TextBlock { FontSize = 11, Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), Padding = new Thickness(4, 1, 4, 2), IsHitTestVisible = false, Visibility = Visibility.Hidden };
        private readonly Stack<Dictionary<(RigPoint, bool), Vector3>> _undo = new Stack<Dictionary<(RigPoint, bool), Vector3>>();
        private float _by, _tall;                       // model units to metres; metres from top to bottom of the picture
        private Vector3 _middle;                        // of the picture, in metres
        private bool _face, _side, _drawing, _dirty;
        private (RigPoint, bool)? _held, _picked;
        private Point _from;
        private bool _panning;
        private List<AvatarMesh> _meshes;

        public Brush SelectedThemeColor { get; set; }
        public bool Mirror = true;
        /// <summary>A point was moved.</summary>
        public event Action Changed;
        /// <summary>What to say about the point under the mouse, or null.</summary>
        public event Action<string> Pointed;

        private static readonly (RigPoint A, RigPoint B, bool Pair)[] Bones =
        {
            (RigPoint.Hips, RigPoint.Chest, false), (RigPoint.Chest, RigPoint.Neck, false), (RigPoint.Neck, RigPoint.Head, false), (RigPoint.Head, RigPoint.Top, false), (RigPoint.Neck, RigPoint.Shoulder, true), (RigPoint.Shoulder, RigPoint.Elbow, true), (RigPoint.Elbow, RigPoint.Wrist, true), (RigPoint.Wrist, RigPoint.Fingers, true),
            (RigPoint.Hips, RigPoint.Hip, true), (RigPoint.Hip, RigPoint.Knee, true), (RigPoint.Knee, RigPoint.Ankle, true), (RigPoint.Ankle, RigPoint.Toe, true),
            (RigPoint.EyeIn, RigPoint.LidTop, true), (RigPoint.LidTop, RigPoint.EyeOut, true), (RigPoint.EyeOut, RigPoint.LidLow, true), (RigPoint.LidLow, RigPoint.EyeIn, true), (RigPoint.Mouth, RigPoint.LipTop, true), (RigPoint.Mouth, RigPoint.LipLow, true), (RigPoint.Mouth, RigPoint.Lips, true),
        };

        private static (string Name, string Help) Say(RigPoint p)
        {
            switch (p)
            {
                case RigPoint.Hips: return ("Hips", "the middle between the two hip joints");
                case RigPoint.Chest: return ("Chest", "in the spine, at about the armpits");
                case RigPoint.Neck: return ("Neck", "the bottom of the neck");
                case RigPoint.Head: return ("Head", "where the head turns: behind the jaw, at the ear lobes");
                case RigPoint.Top: return ("Top of the head", "without a hat");
                case RigPoint.Shoulder: return ("Shoulder", "the joint, a little under the top of the shoulder");
                case RigPoint.Elbow: return ("Elbow", "the middle of the joint");
                case RigPoint.Wrist: return ("Wrist", "the middle of the joint");
                case RigPoint.Fingers: return ("Finger tips", "the end of the middle finger");
                case RigPoint.Hip: return ("Hip joint", "at the top of the leg, in its middle");
                case RigPoint.Knee: return ("Knee", "the middle of the joint");
                case RigPoint.Ankle: return ("Ankle", "the middle of the joint");
                case RigPoint.Toe: return ("Ball of the foot", "on the ground");
                case RigPoint.Nose: return ("Nose", "its tip");
                case RigPoint.LipTop: return ("Upper lip", "its upper edge, in the middle");
                case RigPoint.Lips: return ("Lips", "where the lips meet, in the middle");
                case RigPoint.LipLow: return ("Lower lip", "its lower edge, in the middle");
                case RigPoint.Chin: return ("Chin", "its tip");
                case RigPoint.EyeIn: return ("Inner corner of the eye", "towards the nose");
                case RigPoint.EyeOut: return ("Outer corner of the eye", "towards the ear");
                case RigPoint.LidTop: return ("Upper eyelid", "its edge, in the middle");
                case RigPoint.LidLow: return ("Lower eyelid", "its edge, in the middle");
                case RigPoint.Brow: return ("Eyebrow", "its middle");
                default: return ("Corner of the mouth", "where the lips end");
            }
        }

        public RigBoard(RigFit rig)
        {
            _rig = rig;
            Children.Add(_image); Children.Add(_over);
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
            Focusable = true; FocusVisualStyle = null; ClipToBounds = true;
            _over.MouseLeftButtonDown += Down; _over.MouseMove += Move; _over.MouseLeftButtonUp += (s, e) => Up();
            _over.MouseRightButtonDown += (s, e) => { _panning = true; _from = e.GetPosition(_over); _over.CaptureMouse(); e.Handled = true; };
            _over.MouseRightButtonUp += (s, e) => { _panning = false; _over.ReleaseMouseCapture(); };
            _over.LostMouseCapture += (s, e) => { _panning = false; if (_held != null) Up(); };
            _over.MouseWheel += Wheel;
            KeyDown += Nudge;
            SizeChanged += (s, e) => { Place(); Draw(); };
            Loaded += (s, e) => { if (_dots.Count == 0) Refresh(); };
        }

        /// <summary>The body or the face, from the front or the side.</summary>
        public void Look(bool face, bool side) { bool other = face != _face; _face = face; _side = side; _picked = null; if (other || _tall == 0) Centre(); Build(); Place(); Draw(); }

        /// <summary>The model or its parts changed.</summary>
        public void Refresh()
        {
            var (lo, hi) = _rig.Box();
            _by = 1.85f / Math.Max(1e-9f, hi.Y - lo.Y);
            _meshes = AvatarModel.Unposed(_rig, _by);
            Centre(); Build(); Place(); Draw();
        }

        private void Centre()
        {
            var (lo, hi) = _rig.Box();
            if (_face)
            {
                Vector3 chin = _rig.Points[(RigPoint.Chin, false)], top = _rig.Points[(RigPoint.Top, false)];
                _middle = new Vector3(chin.X, chin.Y + 0.42f * (top.Y - chin.Y), chin.Z) * _by; _tall = 1.45f * (top.Y - chin.Y) * _by;
            }
            else { _middle = (lo + hi) / 2 * _by; _tall = Math.Max((hi.Y - lo.Y) * 1.08f, (hi.X - lo.X) * 1.08f * (float)(ActualWidth > 10 ? ActualHeight / ActualWidth : 1)) * _by; }
        }

        private double Scale => ActualHeight / _tall;
        private float Across(Vector3 p) => _side ? p.Z : p.X;           // from the side it looks to the right
        private Point At(Vector3 p) { p *= _by; return new Point(ActualWidth / 2 + (Across(p) - Across(_middle)) * Scale, ActualHeight / 2 - (p.Y - _middle.Y) * Scale); }

        private void Build()
        {
            _over.Children.Clear(); _dots.Clear(); _lines.Clear();
            bool Mine((RigPoint P, bool Right) k) => RigFit.OnFace(k.P) == _face && !(_side && !k.Right && RigFit.Paired(k.P));      // from the side only the near ones
            foreach (var (a, b, pair) in Bones)
                foreach (bool r in pair ? new[] { false, true } : new[] { false })
                {
                    (RigPoint, bool) ka = (a, r && RigFit.Paired(a)), kb = (b, r && RigFit.Paired(b));
                    if (!Mine((a, _side || r)) && !Mine(ka) || !Mine(kb) || RigFit.Paired(a) && !Mine(ka)) continue;
                    var l = new Line { Stroke = new SolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF)), StrokeThickness = _face ? 1 : 1.5, IsHitTestVisible = false };
                    _over.Children.Add(l); _lines.Add((l, ka, kb));
                }
            foreach (var k in _rig.Points.Keys.Where(Mine))
            {
                double size = _face ? 11 : 13;
                var d = new Ellipse { Width = size, Height = size, StrokeThickness = 1.5, Cursor = Cursors.Hand, Tag = k };
                d.MouseEnter += (s, e) => { if (_held == null) Name(k); };
                d.MouseLeave += (s, e) => { if (_held == null) Name(_picked); };
                _over.Children.Add(d); _dots[k] = d;
            }
            _over.Children.Add(_name);
            Paint();
        }

        private void Paint()
        {
            foreach (var kv in _dots)
            {
                bool on = _picked != null && (kv.Key == _picked || Mirror && kv.Key.Item1 == _picked.Value.Item1);
                kv.Value.Fill = on ? SelectedThemeColor ?? Brushes.Red : new SolidColorBrush(Color.FromArgb(0xC0, 0x18, 0x18, 0x18));
                kv.Value.Stroke = on ? Brushes.White : SelectedThemeColor ?? Brushes.Red;
            }
        }

        private void Name((RigPoint P, bool Right)? k)
        {
            if (k == null || !_dots.TryGetValue(k.Value, out var d)) { _name.Visibility = Visibility.Hidden; Pointed?.Invoke(null); return; }
            var (name, help) = Say(k.Value.P);
            _name.Text = RigFit.Paired(k.Value.P) ? $"{name}, {(k.Value.Right ? "right" : "left")}" : name;
            _name.Visibility = Visibility.Visible;
            double x = Canvas.GetLeft(d) + d.Width + 5, y = Canvas.GetTop(d) - 4;
            _name.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (x + _name.DesiredSize.Width > ActualWidth) x = Canvas.GetLeft(d) - _name.DesiredSize.Width - 5;
            Canvas.SetLeft(_name, x); Canvas.SetTop(_name, Math.Max(0, y));
            Pointed?.Invoke($"{_name.Text}: {help}. Drag it, or use the arrow keys.");
        }

        private void Place()
        {
            if (ActualHeight < 10 || _tall == 0) return;
            foreach (var kv in _dots) { var p = At(_rig.Points[kv.Key]); Canvas.SetLeft(kv.Value, p.X - kv.Value.Width / 2); Canvas.SetTop(kv.Value, p.Y - kv.Value.Height / 2); }
            foreach (var (l, a, b) in _lines) { Point p = At(_rig.Points[a]), q = At(_rig.Points[b]); l.X1 = p.X; l.Y1 = p.Y; l.X2 = q.X; l.Y2 = q.Y; }
            if (_name.Visibility == Visibility.Visible) Name(_held ?? _picked);
        }

        private async void Draw()
        {
            _dirty = true;
            if (_drawing || _meshes == null || ActualWidth < 10 || ActualHeight < 10) return;
            _drawing = true;
            try
            {
                while (_dirty)
                {
                    _dirty = false;
                    var dpi = VisualTreeHelper.GetDpi(this);
                    int w = Math.Max(8, (int)(ActualWidth * dpi.DpiScaleX)), h = Math.Max(8, (int)(ActualHeight * dpi.DpiScaleY));
                    var (meshes, middle, tall, side, female) = (_meshes, _middle, _tall, _side, _rig.Female);
                    byte[] px = null;
                    try { px = await Task.Run(() => AvatarView.Still(female, meshes, middle, side ? -(float)Math.PI / 2 : 0, tall, w, h)); }
                    catch (Exception ex) { DebugLog.Error("Rig", "picture", ex); }
                    if (px != null) _image.Source = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
                }
            }
            finally { _drawing = false; }
        }

        // ------------------------------------------------------------------ moving

        public void Remember() => _undo.Push(new Dictionary<(RigPoint, bool), Vector3>(_rig.Points));
        public void Forget() => _undo.Clear();
        public void Undo()
        {
            if (_undo.Count == 0) return;
            foreach (var kv in _undo.Pop()) _rig.Points[kv.Key] = kv.Value;
            Place();
            Changed?.Invoke();
        }

        private void Down(object sender, MouseButtonEventArgs e)
        {
            Focus();
            var at = e.GetPosition(_over);
            // the nearest point, also a little beside it
            var near = _dots.Select(d => (d.Key, Far: (At(_rig.Points[d.Key]) - at).Length)).OrderBy(d => d.Far).FirstOrDefault();
            _picked = _dots.Count > 0 && near.Far < 14 ? near.Key : ((RigPoint, bool)?)null;
            Paint(); Name(_picked);
            if (_picked == null) return;
            Remember();
            _held = _picked; _from = at;
            _over.CaptureMouse();
            e.Handled = true;
        }

        private void Move(object sender, MouseEventArgs e)
        {
            var at = e.GetPosition(_over);
            var by = at - _from;
            if (_panning)
            {
                var d = new Vector3(_side ? 0 : (float)(-by.X / Scale), (float)(by.Y / Scale), _side ? (float)(-by.X / Scale) : 0);
                _middle += d; _from = at;
                Place(); Draw();
                return;
            }
            if (_held == null || by.Length == 0) return;
            _from = at;
            Shift(_held.Value, (float)(by.X / Scale / _by), (float)(-by.Y / Scale / _by));
        }

        /// <summary>Moves a point across and up in the picture; what the picture doesn't show follows from the model's surface.</summary>
        internal void Shift((RigPoint P, bool Right) k, float across, float up)
        {
            var was = _rig.Points[k];
            var p = _side ? new Vector3(was.X, was.Y + up, was.Z + across) : new Vector3(was.X + across, was.Y + up, was.Z);
            float line = _rig.Points[(RigPoint.Hips, false)].X;
            if (!RigFit.Paired(k.P) && Mirror) p.X = was.X;                         // in the middle it stays
            if (!_side)
            {
                if (_face) p.Z = _rig.FaceDepth(p.X, p.Y) ?? was.Z;
                else if (k.P != RigPoint.Toe && k.P != RigPoint.Top) p.Z = _rig.MiddleDepth(p.X, p.Y, was.Z) ?? was.Z;
            }
            _rig.Points[k] = p;
            if (Mirror && RigFit.Paired(k.P)) _rig.Points[(k.P, !k.Right)] = new Vector3(2 * line - p.X, p.Y, p.Z);
            Place();
        }

        private void Up()
        {
            if (_held == null) return;
            _held = null;
            _over.ReleaseMouseCapture();
            var last = _undo.Count > 0 ? _undo.Peek() : null;
            if (last != null && last.All(kv => _rig.Points[kv.Key] == kv.Value)) { _undo.Pop(); return; }      // only clicked
            Changed?.Invoke();
        }

        private void Wheel(object sender, MouseWheelEventArgs e)
        {
            // the place under the mouse stays where it is
            var at = e.GetPosition(_over);
            float was = _tall;
            _tall = Math.Max(0.02f, Math.Min(6, _tall * (float)Math.Pow(1.0012, -e.Delta)));
            float dx = (float)((at.X - ActualWidth / 2) / ActualHeight), dy = (float)((ActualHeight / 2 - at.Y) / ActualHeight), by = was - _tall;
            _middle += new Vector3(_side ? 0 : dx * by, dy * by, _side ? dx * by : 0);
            Place(); Draw();
            e.Handled = true;
        }

        private void Nudge(object sender, KeyEventArgs e)
        {
            if (_picked == null) return;
            float step = (float)(((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 5 : 1) / Scale / _by);
            float x = e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0, y = e.Key == Key.Up ? step : e.Key == Key.Down ? -step : 0;
            if (x == 0 && y == 0) return;
            if (!e.IsRepeat) Remember();
            Shift(_picked.Value, x, y);
            Changed?.Invoke();
            e.Handled = true;
        }
    }
}
