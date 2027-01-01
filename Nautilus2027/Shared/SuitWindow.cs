#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Nautilus2027.Formats;

namespace Nautilus2027
{
    /// <summary>
    /// "Export Fullbodysuit" on the Avatar tab: makes the avatar into a full body suit object (Formats\AvatarSuit.cs, SuitObject.cs). Asks for its name, who the
    /// face is for and, in a window of its own, for animations; the clothes it is made of are listed in the description.
    /// </summary>
    internal sealed class SuitWindow : ThemedWindow
    {
        private readonly AvatarFile _avatar;
        private readonly RigGuestSuit _model;           // or an imported model, from the rig editor
        private readonly string _folder;
        private readonly ResourceDictionary _styles;
        private readonly TextBox _name, _uuid, _maker, _about;
        private readonly RadioButton _worn, _start, _fixed;
        private readonly CheckBox _skin, _hair, _eyes, _shape;      // what the wearer can change
        private readonly TextBlock _moves, _said;
        private readonly Button _go, _add, _show;
        private readonly SuitMoves _chosen = new SuitMoves();
        private readonly List<AniChoice> _came;         // animations that came with an imported model
        private string _made, _wrote;
        /// <summary>The zip that was made, or null.</summary>
        public string Made => _made;
        private bool _busy, _ownText;

        public SuitWindow(AvatarFile avatar, string name, string folder, ResourceDictionary styles) : this(avatar, null, name, folder, styles, null) { }
        public SuitWindow(RigGuestSuit model, string folder, ResourceDictionary styles, List<AniChoice> moves = null) : this(new AvatarFile { Rig = model.Female ? AvatarFile.FemaleRig : AvatarFile.MaleRig }, model, model.Name, folder, styles, moves) { }

        private SuitWindow(AvatarFile avatar, RigGuestSuit model, string name, string folder, ResourceDictionary styles, List<AniChoice> moves)
        {
            _came = moves; _avatar = avatar; _model = model; _folder = folder; _styles = styles;
            if (styles != null) Resources.MergedDictionaries.Add(styles);
            Title = "Export Fullbodysuit";
            Width = 620; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var root = new StackPanel { Margin = new Thickness(16, 10, 16, 14) };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            root.Children.Add(grid);
            int row = 0;
            void Row(string label, FrameworkElement what, string tip, VerticalAlignment at = VerticalAlignment.Center)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var t = new TextBlock { Text = label, FontWeight = FontWeights.Bold, FontSize = 12, VerticalAlignment = at, Margin = new Thickness(0, at == VerticalAlignment.Top ? 9 : 0, 0, 0) };
                Grid.SetRow(t, row); Grid.SetRow(what, row); Grid.SetColumn(what, 1);
                what.Margin = new Thickness(0, 4, 0, 4);
                if (tip != null) what.ToolTip = tip;
                grid.Children.Add(t); grid.Children.Add(what);
                row++;
            }
            _name = Box(string.IsNullOrWhiteSpace(name) || name == "NEW_AVATAR" ? (avatar.IsFemale ? "My Female Suit" : "My Male Suit") : name.Replace('_', ' '));
            Row("Name", _name, "What the suit is called in Home, and the name of its files");
            _uuid = Box(SuitObject.NewUuid());
            var id = new DockPanel();
            var fresh = Small("New", (s, e) => _uuid.Text = SuitObject.NewUuid(), "Another random UUID");
            DockPanel.SetDock(fresh, Dock.Right); fresh.Margin = new Thickness(6, 0, 0, 0);
            id.Children.Add(fresh); id.Children.Add(_uuid);
            Row("UUID", id, "The object's id. To replace a suit you already have, put its UUID here.");
            _maker = Box("Nautilus");
            Row("Made by", _maker, "The maker in OBJECT.XML and in the ODC");
            _about = Box("");
            _about.AcceptsReturn = true; _about.TextWrapping = TextWrapping.Wrap; _about.Height = 118; _about.VerticalContentAlignment = VerticalAlignment.Top; _about.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; _about.Padding = new Thickness(5, 4, 5, 4);
            Row("Description", _about, "Goes into the ODC and LOCALISATION.XML" + (model == null ? ": the clothes the suit is made of, with their UUIDs. You can change it." : ""), VerticalAlignment.Top);
            Describe();
            _name.TextChanged += (s, e) => { if (!_ownText) Describe(); };
            _about.TextChanged += (s, e) => { if (_about.Text != _wrote) _ownText = true; };

            var face = new StackPanel();
            _worn = Choice("The wearer's own", true); _start = Choice("This one, adjustable", false); _fixed = Choice("This one, fixed", false);
            var pick = new StackPanel { Orientation = Orientation.Horizontal };
            pick.Children.Add(_worn); pick.Children.Add(_start); pick.Children.Add(_fixed);
            var what = new TextBlock { Foreground = DimText, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(1, 5, 0, 0) };
            void Explain() => what.Text = _fixed.IsChecked == true
                ? "This face and build on anyone. It blinks, talks and has every expression; Home's face settings do nothing, and it can't look to the left and right."
                : _start.IsChecked == true ? "Starts from this face, and Home's face settings change it from there. It looks like this avatar when they are all in the middle. The build is the wearer's."
                : "Face and build are the wearer's, and all of Home's settings work as usual. It looks like this avatar on someone with the same settings.";
            foreach (var b in new[] { _worn, _start, _fixed }) b.Checked += (s, e) => Explain();
            Explain();
            face.Children.Add(pick); face.Children.Add(what);
            if (model == null) Row("Face", face, null, VerticalAlignment.Top);

            CheckBox Tick(string text, string tip) { var c = AppCheckBox(text, true); c.Margin = new Thickness(1, 0, 16, 0); c.ToolTip = tip; return c; }
            _skin = Tick("Skin colour", model == null ? "The skin takes on the colour chosen in Home, and the head also its eyebrows, make-up and so on. Off: as on this avatar." : "The skin takes on the colour chosen in Home; what is painted on it stays. Off: as in the file.");
            _hair = Tick("Hair colour", "Hair and beard take on the colours chosen in Home. Off: as they are now.");
            _eyes = Tick("Eye colour", "The eyes become the ones chosen in Home. Off: as they are now.");
            _shape = Tick("Face shape", "Home's face settings shape this face, and its eyes look to the left and right. It looks as made when they are all in the middle. Off: always as made.");
            var live = new WrapPanel();
            foreach (var t in model == null ? new[] { _skin, _hair, _eyes } : new[] { _skin, _hair, _eyes, _shape }) live.Children.Add(t);
            Row("Changeable", live, "What takes on the settings of whoever wears the suit");
            if (model != null) { foreach (var t in new[] { _skin, _hair, _eyes, _shape }) t.IsEnabled = false; Loaded += async (s, e) => await Look(); }

            if (_came != null) ForeignMoves.Sort(_came, avatar.IsFemale, (box, m) => _chosen[box] = m);
            var motion = new DockPanel();
            _add = Small(_came?.Count > 0 ? "Change Animations..." : "Add Animations...", (s, e) => Animate(), "Your own walk, run, idles and turns, and up to five dances");
            DockPanel.SetDock(_add, Dock.Right); _add.Margin = new Thickness(8, 0, 0, 0);
            _moves = new TextBlock { Foreground = DimText, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            motion.Children.Add(_add); motion.Children.Add(_moves);
            Row("Animations", motion, null);
            ShowMoves();

            _said = new TextBlock { Foreground = DimText, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Text = "Makes a zip with OBJECTS\\UUID in it. Drop that on the Archive tab to make the SDAT.", MaxHeight = 170 };
            root.Children.Add(new ScrollViewer { Content = _said, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 170 });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            _show = AppButton("  Show in Folder  ", (s, e) => { if (_made != null && File.Exists(_made)) System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + _made + "\""); });
            _show.Visibility = Visibility.Collapsed;
            _go = AppButton("  Export Fullbodysuit  ", async (s, e) => await Export());
            _go.IsDefault = false;
            var close = AppButton("  Close  ", (s, e) => Close());
            close.IsCancel = true;
            foreach (var b in new[] { _show, _go, close }) { b.Margin = new Thickness(6, 0, 0, 0); buttons.Children.Add(b); }
            root.Children.Add(buttons);
            Body = root;
            Closing += (s, e) => { if (_busy) e.Cancel = true; };
        }

        /// <summary>What an imported model has that can be the wearer's.</summary>
        private async Task Look()
        {
            RigFit.ForSuit k;
            try { k = await Task.Run(() => _model.Known); }
            catch (Exception ex) { DebugLog.Error("Suit", "looking at the model", ex); foreach (var t in new[] { _skin, _hair, _eyes, _shape }) t.IsChecked = false; return; }
            void Set(CheckBox t, bool can, bool good, string why) { t.IsEnabled = can; t.IsChecked = can && good; ToolTipService.SetShowOnDisabled(t, true); if (!can || !good) t.ToolTip = t.ToolTip + "\n" + why; }
            Set(_skin, k.Tone != null, true, "Not here: the face hasn't the colour of human skin.");
            Set(_hair, k.HasHair || k.HasBeard, true, "Not here: no hair was found. A part called Hair is.");
            Set(_eyes, k.Eye != null, true, "Not here: it has no eyeballs of their own.");
            Set(_shape, true, k.FaceFits, "It may look odd here: " + k.FaceWhy + ".");
        }

        private SuitFace Face => _fixed.IsChecked == true ? SuitFace.Fixed : _start.IsChecked == true ? SuitFace.Start : SuitFace.Wearer;
        internal SuitLive Live => new SuitLive { Skin = _skin.IsChecked == true, Hair = _hair.IsChecked == true, Eyes = _eyes.IsChecked == true, Face = _shape.IsChecked == true };

        private TextBox Box(string text) => new TextBox { Text = text, Style = AppStyle("AvatarNumberStyle"), Width = double.NaN, Height = 25, TextAlignment = TextAlignment.Left, Padding = new Thickness(5, 0, 5, 0), FontSize = 12 };
        private Button Small(string text, RoutedEventHandler click, string tip) { var b = new Button { Content = $"  {text}  ", Style = AppStyle("AvatarButtonStyle"), ToolTip = tip, Margin = new Thickness(0) }; b.Click += click; return b; }
        private RadioButton Choice(string text, bool on) => new RadioButton { Content = text, IsChecked = on, GroupName = "SuitFace", Style = AppStyle("AvatarChoiceStyle") };

        private void Describe()
        {
            var lines = new List<string> { $"{_name.Text.Trim()} - full body suit made with Nautilus{(_model != null ? " from " + _model.File : "")}. Clothing used:" };
            foreach (string id in _avatar.Clothing)
            {
                var i = AvatarClothing.Find(id);
                if (i?.Slot == "Race") continue;
                lines.Add(i == null ? id : $"{i.Place}: {i.Name} ({id})");
            }
            if (lines.Count == 1) lines[0] = lines[0].Replace(" Clothing used:", "");
            _wrote = string.Join("\r\n", lines);
            _about.Text = _wrote;
        }

        private void Animate()
        {
            var w = new SuitMovesWindow(_avatar, _chosen, _styles, _model?.Guest, _came) { Owner = this };
            w.ShowDialog();
            ShowMoves();
        }

        private void ShowMoves()
        {
            var on = _chosen.All.ToList();
            int dances = on.Count(m => m.Use == SuitUse.Dance);
            var parts = on.Where(m => m.Use != SuitUse.Dance).Select(m => SuitMoves.Label(m.Use).ToLowerInvariant()).ToList();
            if (dances > 0) parts.Add(dances == 1 ? "1 dance" : dances + " dances");
            _moves.Text = parts.Count == 0 ? "None: the avatar moves as usual" : "Own " + string.Join(", ", parts);
            int over = (_came?.Count ?? 0) - on.Count;
            if (over > 0 && on.Count >= SuitMoves.MostDances) _moves.Text += $" ({over} left over)";
            _moves.ToolTip = string.Join("\n", on.Select(m => $"{SuitMoves.Label(m.Use)}: {m.Name}"));
        }

        private void Say(string text) => Dispatcher.BeginInvoke(new Action(() => _said.Text = text));

        private async Task Export()
        {
            string id = AvatarFile.NormalizeId(_uuid.Text);
            if (id == null) { Say("The UUID should be four groups of eight letters and digits (0-9, A-F)."); _uuid.Focus(); return; }
            if (string.IsNullOrWhiteSpace(_name.Text)) { Say("Give the suit a name first."); _name.Focus(); return; }
            var d = new SaveFileDialog { Title = "Save the suit's object", Filter = "Zip (*.zip)|*.zip", FileName = id + "_T000.zip", OverwritePrompt = true };
            if (!string.IsNullOrEmpty(_folder)) try { Directory.CreateDirectory(_folder); d.InitialDirectory = _folder; } catch (Exception) { }
            if (d.ShowDialog(this) != true) return;
            var info = new SuitInfo { Uuid = id, Name = _name.Text.Trim(), Description = _about.Text.Trim(), Maker = _maker.Text.Trim(), Author = _maker.Text.Trim(), Moves = _chosen.All.ToList() };
            if (_model != null) { Say("Looking at the model..."); await Task.Run(() => _model.Known); }
            await Make(d.FileName, info, Face, Live);
        }

        /// <summary>Makes the zip and says how it went. Also used by tests.</summary>
        internal async Task<bool> Make(string path, SuitInfo info, SuitFace face, SuitLive live)
        {
            _busy = true; _go.IsEnabled = _add.IsEnabled = false; _show.Visibility = Visibility.Collapsed;
            Cursor = Cursors.Wait;
            var a = _avatar.Clone();
            try
            {
                if (HomeItems.Online)
                {
                    var want = a.Clothing.Where(x => HomeItems.Want(x)).ToList();
                    if (want.Count > 0) Say($"Getting {want.Count} item(s)...");
                    await Task.WhenAll(want.Select(async x => { try { await HomeItems.Get(x); } catch (InvalidOperationException) { } }));
                }
                var notes = await Task.Run(() =>
                {
                    Action<string> tell = s => Say(char.ToUpperInvariant(s[0]) + s.Substring(1) + "...");
                    var suit = _model != null ? _model.Models(SuitObject.Stem(info.Name), live, tell) : AvatarModel.Suit(a, face, live, SuitObject.Stem(info.Name), tell);
                    var guest = _model?.Guest;
                    Say("Making the pictures...");
                    try { info.SmallPng = Png(AvatarView.Picture(a, true, false, 128, 128, guest), 128, 128); info.LargePng = Png(AvatarView.Picture(a, true, true, 320, 176, guest), 320, 176); }
                    catch (Exception ex) { DebugLog.Error("Suit", "pictures", ex); suit.Notes.Add("the menu pictures couldn't be made: " + ex.Message); }
                    Say("Writing the zip...");
                    SuitObject.Write(path, info, suit, n => SuitAnimations.OwnFile(a.IsFemale, n), suit.Notes);
                    return suit.Notes;
                });
                _made = path;
                _said.Text = $"Saved {path}" + (notes.Count > 0 ? "\n\n" + string.Join("\n", notes.Distinct().Select(n => "- " + n)) : "");
                _show.Visibility = Visibility.Visible;
                MainWindow.Instance?.LogDebugInfo($"Avatar: made the suit {path}. {string.Join(" ", notes)}");
                return true;
            }
            catch (Exception ex)
            {
                _said.Text = "Couldn't make the suit: " + ex.Message;
                MainWindow.Instance?.LogDebugInfo($"Avatar: suit {path}: {ex}");
                return false;
            }
            finally { _busy = false; _go.IsEnabled = _add.IsEnabled = true; Cursor = null; }
        }

        private static byte[] Png(byte[] bgra, int w, int h)
        {
            var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, bgra, w * 4);
            var e = new PngBitmapEncoder();
            e.Frames.Add(BitmapFrame.Create(b));
            using (var m = new MemoryStream()) { e.Save(m); return m.ToArray(); }
        }
    }

    /// <summary>The animations chosen for a suit: one for each use, and up to five dances.</summary>
    internal sealed class SuitMoves
    {
        public const int MostDances = SuitBoxes.Dances;
        public static readonly SuitUse[] Single = SuitBoxes.Single;
        private readonly Dictionary<int, SuitMove> _at = new Dictionary<int, SuitMove>();       // by box: Single's, then the dances

        public SuitMove this[int box] { get => _at.TryGetValue(box, out var m) ? m : null; set { if (value == null) _at.Remove(box); else _at[box] = value; } }
        public static SuitUse UseOf(int box) => box < Single.Length ? Single[box] : SuitUse.Dance;
        public static int Boxes => Single.Length + MostDances;
        public IEnumerable<SuitMove> All => _at.OrderBy(x => x.Key).Select(x => x.Value);

        public static string Label(SuitUse use)
        {
            switch (use)
            {
                case SuitUse.FastWalk: return "Fast walk";
                case SuitUse.IdleLeft: return "Idle, left";
                case SuitUse.IdleRight: return "Idle, right";
                case SuitUse.TurnLeft: return "Turn left";
                case SuitUse.TurnRight: return "Turn right";
                default: return use.ToString();
            }
        }

        public static string Tip(SuitUse use)
        {
            switch (use)
            {
                case SuitUse.Walk: return "Walking. Also used for the fast walk when that box is empty.";
                case SuitUse.FastWalk: return "Between walking and running. Empty: the walk above, or the game's own.";
                case SuitUse.Run: return "Running. Empty: the game's own, if one of the others is filled.";
                case SuitUse.Idle: return "Standing still";
                case SuitUse.IdleLeft: return "Another way to stand, in the game with the weight on the left leg. The avatar changes between the idles by itself.";
                case SuitUse.IdleRight: return "Another way to stand, in the game with the weight on the right leg. The avatar changes between the idles by itself.";
                case SuitUse.TurnLeft: return "A glance or turn to the left now and then while standing (upper body)";
                case SuitUse.TurnRight: return "A glance or turn to the right now and then while standing (upper body)";
                default: return "In the emote menu, under the suit's own page. Click the name to change it.";
            }
        }
    }

    /// <summary>The boxes for a suit's animations, each with an Add button, and a preview that plays them.</summary>
    internal sealed class SuitMovesWindow : ThemedWindow
    {
        private readonly AvatarFile _avatar;
        private readonly SuitMoves _moves;
        private readonly List<AniChoice> _came;
        private readonly ResourceDictionary _styles;
        private readonly AvatarView _view = new AvatarView { WholeBody = true };
        private readonly List<(Border Box, TextBox Name, TextBlock Info, Button Add, Button Clear)> _rows = new List<(Border, TextBox, TextBlock, Button, Button)>();
        private bool _filling;

        /// <summary>guest: an imported model to show in place of the avatar, or null.</summary>
        public SuitMovesWindow(AvatarFile avatar, SuitMoves moves, ResourceDictionary styles, AvatarGuest guest = null, List<AniChoice> came = null)
        {
            _came = came; _avatar = avatar; _moves = moves; _styles = styles; _view.Guest = guest;
            if (styles != null) Resources.MergedDictionaries.Add(styles);
            Title = "Suit Animations"; Width = 800; Height = 590; MinWidth = 640; MinHeight = 590; WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var root = new Grid { Margin = new Thickness(14, 8, 14, 12) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.55, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition());
            var left = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
            for (int i = 0; i < SuitMoves.Boxes; i++)
            {
                if (i == 0 || i == 3 || i == 8) left.Children.Add(new TextBlock { Text = i == 0 ? "Moving" : i == 3 ? "Standing" : "Dances", Style = AppStyle("AvatarHeadingStyle"), Margin = new Thickness(0, i == 0 ? 0 : 9, 0, 3) });
                left.Children.Add(MakeRow(i));
            }
            root.Children.Add(left);
            var right = new DockPanel();
            Grid.SetColumn(right, 1);
            var done = AppButton("  Done  ", (s, e) => Close());
            done.IsDefault = done.IsCancel = true;
            done.HorizontalAlignment = HorizontalAlignment.Right; done.Margin = new Thickness(0, 10, 0, 0);
            DockPanel.SetDock(done, Dock.Bottom);
            right.Children.Add(done);
            var hint = new TextBlock { Text = "Click a filled box to play it. Empty boxes keep the avatar's usual animation.", Foreground = DimText, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 0) };
            DockPanel.SetDock(hint, Dock.Bottom);
            right.Children.Add(hint);
            right.Children.Add(new Border { Child = _view, Background = Brushes.Black, BorderBrush = Brushes.Black, BorderThickness = new Thickness(1) });
            root.Children.Add(right);
            Body = root;
            Loaded += (s, e) => { _view.Show(_avatar, AvatarClothing.IsLoaded, false, false, false); Fill(); };
        }

        private FrameworkElement MakeRow(int at)
        {
            var use = SuitMoves.UseOf(at);
            var g = new Grid { Height = 31, ToolTip = SuitMoves.Tip(use) };
            foreach (double w in new double[] { 78, 0, 62, 24 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            g.Children.Add(new TextBlock { Text = use == SuitUse.Dance ? "Dance " + (at - SuitMoves.Single.Length + 1) : SuitMoves.Label(use), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
            var name = new TextBox { Style = AppStyle("AvatarNumberStyle"), Width = double.NaN, Height = 23, TextAlignment = TextAlignment.Left, Background = Brushes.Transparent, IsReadOnly = use != SuitUse.Dance, Cursor = use == SuitUse.Dance ? null : Cursors.Hand, MaxLength = 60 };
            var info = new TextBlock { Foreground = DimText, FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
            DockPanel.SetDock(info, Dock.Right);
            var inside = new DockPanel();
            inside.Children.Add(info); inside.Children.Add(name);
            var box = new Border { Background = PanelBack, CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 0, 2, 0), Margin = new Thickness(0, 2, 6, 2), Child = inside, BorderBrush = Brushes.Black, BorderThickness = new Thickness(1) };
            Grid.SetColumn(box, 1);
            box.PreviewMouseLeftButtonDown += (s, e) => Play(_moves[at]);
            name.TextChanged += (s, e) => { if (!_filling && _moves[at] != null) _moves[at].Name = name.Text; };
            var add = new Button { Content = "Add", Style = AppStyle("AvatarButtonStyle"), Margin = new Thickness(0), Width = 60 };
            add.Click += (s, e) =>
            {
                var b = new AnimationBrowser(_avatar, use, _styles, _view.Guest, _came) { Owner = this };
                if (b.ShowDialog() != true) return;
                _moves[at] = b.Chosen;
                Fill();
                Play(b.Chosen);
            };
            Grid.SetColumn(add, 2);
            var clear = new Button { Content = "\u2715", FontSize = 9, Style = AppStyle("AvatarButtonStyle"), Margin = new Thickness(4, 0, 0, 0), Width = 20, Padding = new Thickness(0), ToolTip = "Take it out" };
            clear.Click += (s, e) => { _moves[at] = null; Fill(); Play(null); };
            Grid.SetColumn(clear, 3);
            g.Children.Add(box); g.Children.Add(add); g.Children.Add(clear);
            _rows.Add((box, name, info, add, clear));
            return g;
        }

        private void Fill()
        {
            _filling = true;
            for (int i = 0; i < _rows.Count; i++)
            {
                var m = _moves[i];
                var (box, name, info, add, clear) = _rows[i];
                name.Text = m?.Name ?? "";
                name.Visibility = m == null ? Visibility.Hidden : Visibility.Visible;
                info.Text = m == null ? "" : AnimationBrowser.About(m.Length, SuitMoves.UseOf(i) <= SuitUse.Run ? m.Speed : 0);
                add.Content = m == null ? "Add" : "Change";
                clear.Visibility = m == null ? Visibility.Hidden : Visibility.Visible;
            }
            _filling = false;
        }

        private void Play(SuitMove m) => _view.Motion = AnimationBrowser.Motion(_avatar, m?.Body, m?.Face, m?.Intro, m?.IntroFace);
    }

    /// <summary>
    /// Finds an animation for a suit: the animation packs with their pictures from psho.me, everything else in the catalogue, the game's own ones, or a file.
    /// Clicking a pack gets it and lists every animation in it.
    /// </summary>
    internal sealed class AnimationBrowser : ThemedWindow
    {
        private readonly AvatarFile _avatar;
        private readonly SuitUse _use;
        private readonly ItemTiles _tiles = new ItemTiles();
        private readonly ComboBox _from, _sort;
        private readonly CheckBox _both;
        private readonly TextBox _find;
        private readonly TextBlock _found, _state;
        private readonly ListBox _list;
        private readonly AvatarView _view = new AvatarView { WholeBody = true };
        private readonly Button _take;
        private readonly System.Windows.Threading.DispatcherTimer _wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        private int _turn;
        private const string Own = "own", Model = "model";
        private readonly List<AniChoice> _came;

        public SuitMove Chosen { get; private set; }

        private sealed class Line
        {
            public string Name, Info;
            public Func<AniChoice> Read;
            private AniChoice _read;
            public AniChoice Choice => _read ??= Read();
        }

        public AnimationBrowser(AvatarFile avatar, SuitUse use, ResourceDictionary styles, AvatarGuest guest = null, List<AniChoice> came = null)
        {
            _came = came; _avatar = avatar; _use = use; _view.Guest = guest;
            if (styles != null) Resources.MergedDictionaries.Add(styles);
            Title = "Add Animation: " + SuitMoves.Label(use);
            Width = 1010; Height = 690; MinWidth = 760; MinHeight = 480; WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var root = new Grid { Margin = new Thickness(12, 8, 12, 12) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition());

            // left: the packs
            var left = new DockPanel { Margin = new Thickness(0, 0, 12, 0) };
            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            DockPanel.SetDock(bar, Dock.Top);
            ComboBox Combo(double width, string tip, params (string Name, string Tag)[] items)
            {
                var c = new ComboBox { Style = AppStyle("DarkModeComboBoxStyle"), Width = width, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
                foreach (var (n, t) in items) c.Items.Add(new ComboBoxItem { Content = n, Tag = t });
                c.SelectedIndex = 0;
                return c;
            }
            _from = Combo(150, "Where to look", ("Animation packs", "Portable-Animation"), ("Locomotion", "Portable-Locomotion"), ("Outfits", "outfit"), ("Whole catalogue", ""), ("The game's own", Own));
            if (use <= SuitUse.Run) _from.SelectedIndex = 1;
            if (came?.Count > 0) { _from.Items.Insert(0, new ComboBoxItem { Content = "From this model", Tag = Model }); _from.SelectedIndex = 0; }
            _sort = Combo(74, "Which come first", ("A - Z", ""), ("Newest", "new"), ("Oldest", "old"));
            _find = new TextBox { Style = AppStyle("AvatarNumberStyle"), Width = double.NaN, Height = 24, TextAlignment = TextAlignment.Left, Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(6, 0, 6, 0), ToolTip = "Search by name, or paste an item's UUID" };
            DockPanel.SetDock(_sort, Dock.Right);
            bar.Children.Add(_from); bar.Children.Add(_sort); bar.Children.Add(_find);
            left.Children.Add(bar);
            var foot = new DockPanel { Margin = new Thickness(0, 7, 0, 0) };
            DockPanel.SetDock(foot, Dock.Bottom);
            var file = new Button { Content = "  From a File...  ", Style = AppStyle("AvatarButtonStyle"), Margin = new Thickness(0), ToolTip = "An .ANI file of your own, a zip with an unpacked object, or a GLB or FBX with animations of a person, such as Mixamo's" };
            file.Click += (s, e) => FromFile();
            _both = AppCheckBox($"Also those for {(avatar.IsFemale ? "men" : "women")}", false);
            _both.FontSize = 11.5; _both.Margin = new Thickness(12, 0, 0, 0); _both.VerticalAlignment = VerticalAlignment.Center;
            _both.ToolTip = "Packs whose name says they are for the other body. Their animations are fitted to this one.";
            _found = new TextBlock { Foreground = DimText, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            foot.Children.Add(file); foot.Children.Add(_both); foot.Children.Add(_found);
            left.Children.Add(foot);
            left.Children.Add(new Border { Background = AppPanel, CornerRadius = new CornerRadius(3), Padding = new Thickness(4), Child = _tiles });
            root.Children.Add(left);

            // right: what is in the one that was clicked
            var right = new Grid();
            Grid.SetColumn(right, 1);
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.35, GridUnitType.Star) });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _state = new TextBlock { FontSize = 11.5, Foreground = DimText, Height = 24, Margin = new Thickness(0, 0, 0, 7), TextTrimming = TextTrimming.CharacterEllipsis, Padding = new Thickness(0, 4, 0, 0) };
            right.Children.Add(_state);
            _list = new ListBox { Style = AppStyle("AvatarListStyle"), Margin = new Thickness(2) };
            var row = new FrameworkElementFactory(typeof(DockPanel));
            var about = new FrameworkElementFactory(typeof(TextBlock));
            about.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(LineView.Info)));
            about.SetValue(TextBlock.ForegroundProperty, DimText); about.SetValue(TextBlock.FontSizeProperty, 10.5); about.SetValue(DockPanel.DockProperty, Dock.Right); about.SetValue(MarginProperty, new Thickness(8, 0, 0, 0)); about.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            var called = new FrameworkElementFactory(typeof(TextBlock));
            called.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(LineView.Name)));
            called.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            row.AppendChild(about); row.AppendChild(called);
            _list.ItemTemplate = new DataTemplate { VisualTree = row };
            _list.SelectionChanged += (s, e) => PlaySelected();
            _list.MouseDoubleClick += (s, e) => { if (_take.IsEnabled) Take(); };
            var frame = new Border { Background = AppPanel, CornerRadius = new CornerRadius(3), Child = _list };
            Grid.SetRow(frame, 1); right.Children.Add(frame);
            var view = new Border { Child = _view, BorderBrush = Brushes.Black, BorderThickness = new Thickness(1), Margin = new Thickness(0, 8, 0, 0) };
            Grid.SetRow(view, 2); right.Children.Add(view);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            _take = AppButton("  Use This One  ", (s, e) => Take());
            _take.IsEnabled = false;
            var cancel = AppButton("  Cancel  ", (s, e) => DialogResult = false);
            cancel.IsCancel = true; _take.Margin = new Thickness(0); cancel.Margin = new Thickness(6, 0, 0, 0);
            buttons.Children.Add(_take); buttons.Children.Add(cancel);
            Grid.SetRow(buttons, 3); right.Children.Add(buttons);
            root.Children.Add(right);
            Body = root;

            _tiles.SelectionChanged += Pick;
            _from.SelectionChanged += (s, e) => { e.Handled = true; Search(); };
            _sort.SelectionChanged += (s, e) => { e.Handled = true; Search(); };
            _both.Checked += (s, e) => Search(); _both.Unchecked += (s, e) => Search();
            _find.TextChanged += (s, e) => { _wait.Stop(); _wait.Start(); };
            _find.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Search(); e.Handled = true; } };
            _wait.Tick += (s, e) => { _wait.Stop(); Search(); };
            Loaded += async (s, e) =>
            {
                _view.Show(_avatar, AvatarClothing.IsLoaded, false, false, false);
                _tiles.Note = "Loading the catalogue...";
                await Task.Run(() => HomeCatalogue.Entries.Count + AvatarClothing.Items.Count);
                Search();
                _find.Focus();
            };
        }

        private static Brush AppPanel => PanelBack;

        /// <summary>One row of the list.</summary>
        public sealed class LineView { public string Name { get; set; } public string Info { get; set; } internal object Line; }

        internal static string About(float length, float speed) => (length > 0 ? $"{length:0.0} s" : "") + (speed > 0 ? $", {speed:0.0} m/s" : "");

        /// <summary>A motion for the preview from clips that aren't the game's.</summary>
        internal static AvatarMotion Motion(AvatarFile a, byte[] body, byte[] face, byte[] intro, byte[] introFace)
        {
            if (body == null) return null;
            try
            {
                var all = AvatarAnimations.For(a.IsFemale);
                string b = all.Put(SuitAnimations.ForBody(body, a.IsFemale)), i = all.Put(SuitAnimations.ForBody(intro, a.IsFemale));
                return new AvatarMotion(all, new AvatarMove { Group = "", Name = b, Loop = true, Clips = new[] { b }, Intro = i != null ? new[] { i } : Array.Empty<string>(), FaceClip = all.Put(face) ?? all.IdleFace, FaceIntro = all.Put(introFace) }, null, true);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is IndexOutOfRangeException) { DebugLog.Error("Suit animations", "preview", ex); return null; }
        }

        /// <summary>"(Male)", "for Women" ... in a pack's name; null when it says neither or both.</summary>
        internal static bool? SaidFor(string name)
        {
            bool f = Regex.IsMatch(name ?? "", "\\b(female|women|woman|girls?|ladies)\\b", RegexOptions.IgnoreCase), m = Regex.IsMatch(name ?? "", "\\b(male|men|man|boys?|guys?)\\b", RegexOptions.IgnoreCase);
            return f == m ? (bool?)null : f;
        }

        private void Search()
        {
            _wait.Stop();
            if (!HomeCatalogue.IsLoaded) return;
            string from = (string)((ComboBoxItem)_from.SelectedItem).Tag;
            if (from == Model)
            {
                _tiles.Show(Array.Empty<WardrobeItem>());
                _tiles.Note = "The animations that came with this model are in the list on the right.";
                _found.Text = "";
                string w = _find.Text.Trim();
                Fill(Lines(_came.Where(c => w.Length == 0 || c.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0).ToList(), _came.Select(c => c.File).Distinct().Count() > 1), "The model's own animations");
                return;
            }
            if (from == Own)
            {
                _tiles.Show(Array.Empty<WardrobeItem>());
                _tiles.Note = "The animations Home itself has are in the list on the right.";
                _found.Text = "";
                string q = _find.Text.Trim();
                Fill(SuitAnimations.Own(_avatar.IsFemale).Where(x => q.Length == 0 || (x.Move.Name + " " + x.Move.Group).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(x => OwnOrder(x.Move))
                    .Select(x => new Line { Name = x.Move.Name, Info = x.Move.Group, Read = x.Read }).ToList(), "The game's own animations");
                return;
            }
            var found = HomeCatalogue.Search(null, null, _find.Text).Where(e => !e.IsBundle && (from.Length == 0 || (from == "outfit" ? HomeCatalogue.Wearable(e) is { } w && w.Slot == "Outfit" : e.Category == from)));
            int all = 0;
            var shown = new List<CatalogueEntry>();
            foreach (var e in found)
            {
                all++;
                bool? f = HomeCatalogue.Wearable(e) is { } worn ? worn.Female : SaidFor(e.Name);
                if (_both.IsChecked == true || f == null || f == _avatar.IsFemale) shown.Add(e);
            }
            if (_sort.SelectedIndex > 0)
                shown = (_sort.SelectedIndex == 1 ? shown.Where(e => e.FirstSeen.Length > 0).OrderByDescending(e => e.FirstSeen, StringComparer.Ordinal) : shown.Where(e => e.FirstSeen.Length > 0).OrderBy(e => e.FirstSeen, StringComparer.Ordinal)).Concat(shown.Where(e => e.FirstSeen.Length == 0)).ToList();
            string id = AvatarFile.NormalizeId(_find.Text);
            var tiles = shown.Select(e => { var t = WardrobeItem.Of(e); t.Sub = null; if (_both.IsChecked == true) t.Body = SaidFor(e.Name) is bool f ? f ? "F" : "M" : null; return t; }).ToList();
            if (tiles.Count == 0 && id != null) tiles.Add(new WardrobeItem { Id = id, Name = id });
            _tiles.Note = tiles.Count > 0 ? "" : all > 0 ? $"Only for {(_avatar.IsFemale ? "men" : "women")}. Tick the box below to see them." : "Nothing found. Try fewer words, or \"Whole catalogue\".";
            _tiles.Show(tiles);
            _found.Text = $"{tiles.Count:N0} found";
            if (_list.ItemsSource == null) _state.Text = "Click a pack to see its animations";
        }

        private int OwnOrder(AvatarMove m)
        {
            string g = m.Group;
            bool fits = _use <= SuitUse.Run ? g == "Walking" : _use == SuitUse.Dance ? g == "Dances" : _use >= SuitUse.TurnLeft ? m.Name.StartsWith("Turn", StringComparison.Ordinal) : g == "Standing";
            return fits ? 0 : 1;
        }

        private async void Pick()
        {
            var item = _tiles.Selected;
            if (item == null) return;
            int turn = ++_turn;
            Fill(null, $"Getting {item.Name}...");
            Action<string> tell = t => { if (turn == _turn) _state.Text = t; };
            Action<ItemStep> heard = step => { if (string.Equals(step.Id, item.Id, StringComparison.OrdinalIgnoreCase)) Dispatcher.BeginInvoke(new Action(() => { if (_list.ItemsSource == null) tell($"{item.Name}: {step.Text}"); })); };
            ItemSteps.Said += heard;
            try
            {
                string path = AvatarModel.ObjectIndex().TryGetValue(item.Id, out string own) ? own : HomeItems.Folder(item.Id);
                if (path == null)
                {
                    if (!HomeItems.Online) { tell($"{item.Name} isn't here yet, and Online is off on the Avatar tab."); return; }
                    path = await HomeItems.Get(item.Id);
                }
                var found = await Task.Run(() => SuitAnimations.In(path));
                if (turn != _turn) return;
                Fill(Lines(found), found.Count == 0 ? $"{item.Name} has no body animations in it" : $"{item.Name}: {found.Count} animation{(found.Count == 1 ? "" : "s")}");
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                HomeItems.Retry();
                tell($"{item.Name} can't be had: {ex.Message}");
            }
            finally { ItemSteps.Said -= heard; }
        }

        private List<Line> Lines(List<AniChoice> found, bool files = false)
        {
            bool female = _avatar.IsFemale;
            string wanted = _use <= SuitUse.Run ? "Walking" : _use == SuitUse.Dance ? "Emote" : _use >= SuitUse.TurnLeft ? "Turning" : "Standing";
            return found.OrderBy(c => (female ? c.Female : c.Male) ? 0 : 1).ThenBy(c => c.Kind == wanted ? 0 : 1).ThenBy(c => c.Name.EndsWith("(start)", StringComparison.Ordinal) ? 1 : 0)
                .Select(c => new Line { Name = c.Name, Info = string.Join(", ", new[] { c.Kind.ToLowerInvariant(), About(c.Length, _use <= SuitUse.Run ? c.Speed : 0), c.Extras, (female ? c.Female : c.Male) ? "" : female ? "made for men" : "made for women", files ? Path.GetFileName(c.File) : "" }.Where(x => x.Length > 0)), Read = () => c }).ToList();
        }

        private void Fill(List<Line> lines, string say)
        {
            _state.Text = say;
            _list.ItemsSource = lines?.Select(l => new LineView { Name = l.Name, Info = l.Info, Line = l }).ToList();
            _take.IsEnabled = false;
            if (lines != null && lines.Count > 0) _list.SelectedIndex = 0; else _view.Motion = null;
        }

        private AniChoice Selected => ((_list.SelectedItem as LineView)?.Line as Line)?.Choice;

        private void PlaySelected()
        {
            var c = Selected;
            _take.IsEnabled = c != null;
            _view.Motion = c == null ? null : Motion(_avatar, c.Body, c.Face, _use == SuitUse.Dance ? c.Intro : null, _use == SuitUse.Dance ? c.IntroFace : null);
        }

        private async void FromFile()
        {
            var d = new OpenFileDialog { Title = "Open an animation", Filter = "Animations and objects (*.ani, *.zip, *.glb, *.gltf, *.fbx)|*.ani;*.zip;*.glb;*.gltf;*.fbx" };
            if (d.ShowDialog(this) != true) return;
            await Open(d.FileName);
        }

        internal async Task Open(string file)
        {
            int turn = ++_turn;
            bool female = _avatar.IsFemale;
            try
            {
                Fill(null, $"Reading {Path.GetFileName(file)}...");
                var found = await Task.Run(() => ForeignMoves.Files.Contains(Path.GetExtension(file).ToLowerInvariant()) ? ForeignMoves.In(file, female) : SuitAnimations.In(file));
                if (turn != _turn) return;
                Fill(Lines(found), found.Count == 0 ? Path.GetFileName(file) + " has no body animations in it" : $"{Path.GetFileName(file)}: {found.Count} animation{(found.Count == 1 ? "" : "s")}");
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { _state.Text = "Can't open it: " + ex.Message; }
        }

        private void Take()
        {
            var c = Selected;
            if (c == null) return;
            Chosen = c.ToMove(_use, _avatar.IsFemale);
            DialogResult = true;
        }
    }
}
