#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Nautilus2027.Formats;
using Nautilus2027.Formats.Home;

namespace Nautilus2027
{
    /// <summary>
    /// Asked when WAV / FLAC / MP3 files are dropped on the Soundbank packer: one bank for all of them or one bank per file, the bank
    /// name, each sound's name (what the game plays it by) and whether it loops.
    /// </summary>
    internal sealed class SoundbankCreateWindow : ThemedWindow
    {
        private sealed class Row
        {
            public string Path;
            public TextBox Name;
            public CheckBox Loop;
        }

        private readonly List<Row> _rows = new List<Row>();
        private readonly RadioButton _oneBank, _perFile;
        private readonly TextBox _bankName;
        private readonly CheckBox _editable;
        private readonly TextBlock _status = new TextBlock { Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };

        /// <summary>After Create: true for one bank per file.</summary>
        public bool OneBankPerFile { get; private set; }
        /// <summary>After Create: the bank name (one bank for all files).</summary>
        public string BankName { get; private set; }
        /// <summary>After Create: the sounds, in list order.</summary>
        public List<BnkConverter.NewBankSound> Sounds { get; } = new List<BnkConverter.NewBankSound>();
        /// <summary>After Create: also unpack the new bank(s) to the Unpacked folder.</summary>
        public bool MakeEditableCopy { get; private set; }

        public SoundbankCreateWindow(IList<string> files, string settingsSummary, bool makeEditableCopy)
        {
            Title = "New Soundbank";
            Width = 720;
            Height = 600;
            MinWidth = 560;
            MinHeight = 380;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.CanResize;

            var root = new DockPanel { Margin = new Thickness(12) };

            // ---- top: how to pack, bank name
            var top = new StackPanel();
            top.Children.Add(new TextBlock
            {
                Text = $"{files.Count} sound file(s). Pack them into one bank, or make a bank for each file. Each sound is played in Home by its name (up to {HmBnk.MaxNameLength} letters, digits or _).",
                Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
            });
            var mode = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            _oneBank = Radio("All in one bank", "Pack every file as a sound of one bank, named below.", files.Count > 1);
            _perFile = Radio("One bank per file", "Make a bank for each file, named after the file, holding that one sound.", files.Count <= 1);
            mode.Children.Add(Label("All in one bank:", (string)_oneBank.ToolTip));
            mode.Children.Add(_oneBank);
            mode.Children.Add(Label("One bank per file:", (string)_perFile.ToolTip, 14));
            mode.Children.Add(_perFile);
            top.Children.Add(mode);

            var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            _bankName = new TextBox
            {
                Text = DefaultBankName(files), Width = 240, MaxLength = 60, VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "The new bank's file name (A-Z, 0-9 and _; saved upper case, as Home's banks are): NAME.BNK in the Packed folder.",
            };
            if (AppStyle("Sha1TextBoxStyle") is Style tbs) _bankName.Style = tbs;
            nameRow.Children.Add(Label("Bank name:", (string)_bankName.ToolTip));
            nameRow.Children.Add(_bankName);
            top.Children.Add(nameRow);
            _oneBank.Checked += (s, e) => _bankName.IsEnabled = true;
            _perFile.Checked += (s, e) => _bankName.IsEnabled = false;
            _bankName.IsEnabled = _oneBank.IsChecked == true;

            // column headings
            var head = RowGrid();
            head.Children.Add(Cell(new TextBlock { Text = "File", Foreground = DimText, FontWeight = FontWeights.SemiBold }, 0));
            head.Children.Add(Cell(new TextBlock { Text = "Sound name", Foreground = DimText, FontWeight = FontWeights.SemiBold }, 1));
            head.Children.Add(Cell(new TextBlock { Text = "Loop", Foreground = DimText, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center }, 2));
            head.Margin = new Thickness(9, 0, 9, 4);
            top.Children.Add(head);
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);

            // ---- bottom: options, buttons
            var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var editRow = new StackPanel { Orientation = Orientation.Horizontal };
            _editable = new CheckBox
            {
                IsChecked = makeEditableCopy, VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Also unpack each new bank to the Unpacked folder (its WAVs and NAME.bnk.json), so it can be edited and packed again later.",
            };
            if (AppStyle("ModernToggleSwitchStyle") is Style ts) _editable.Style = ts;
            editRow.Children.Add(Label("Make an editable copy (.bnk.json):", (string)_editable.ToolTip));
            editRow.Children.Add(_editable);
            bottom.Children.Add(editRow);
            bottom.Children.Add(new TextBlock { Text = settingsSummary, Foreground = DimText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            bottom.Children.Add(_status);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var create = AppButton("Create", (s, e) => Accept());
            var cancel = AppButton("Cancel", (s, e) => { DialogResult = false; });
            foreach (var b in new[] { create, cancel })
            {
                b.MinWidth = 80;
                b.Margin = new Thickness(8, 6, 0, 0);
                b.VerticalAlignment = VerticalAlignment.Center;
                buttons.Children.Add(b);
            }
            bottom.Children.Add(buttons);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);

            // ---- middle: one row per file
            var list = new StackPanel();
            var names = files.Select(f => new BnkConverter.NewBankSound { Path = f, Name = BnkConverter.SoundNameFor(f) }).ToList();
            BnkConverter.MakeNamesUnique(names);
            foreach (var n in names)
            {
                var row = new Row
                {
                    Path = n.Path,
                    Name = new TextBox
                    {
                        Text = n.Name, MaxLength = HmBnk.MaxNameLength, VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = $"The sound's name in the bank: what the game (or a script) plays it by. Up to {HmBnk.MaxNameLength} characters, no spaces.",
                    },
                    Loop = new CheckBox
                    {
                        IsChecked = HasLoop(n.Path), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = "Loop the sound (for ambience, music beds, engines). A WAV's or FLAC's own loop points are kept; otherwise the whole sound loops.",
                    },
                };
                if (AppStyle("Sha1TextBoxStyle") is Style rs) row.Name.Style = rs;
                if (AppStyle("ModernToggleSwitchStyle") is Style rl) row.Loop.Style = rl;
                row.Name.Width = double.NaN;
                row.Name.HorizontalAlignment = HorizontalAlignment.Stretch;
                var g = RowGrid();
                g.Children.Add(Cell(new TextBlock { Text = Path.GetFileName(n.Path), Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = n.Path }, 0));
                g.Children.Add(Cell(row.Name, 1));
                g.Children.Add(Cell(row.Loop, 2));
                list.Children.Add(new Border
                {
                    Child = g, Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 0, 0, 4),
                    Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0x35, 0x35, 0x35)), BorderThickness = new Thickness(1),
                });
                _rows.Add(row);
            }
            root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = PanelBack });
            Body = root;
        }

        private RadioButton Radio(string name, string tip, bool isChecked)
        {
            var r = new RadioButton { GroupName = "SoundbankCreateMode", IsChecked = isChecked, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
            if (AppStyle("ModernRadioButtonStyle") is Style st) r.Style = st;
            return r;
        }

        private static TextBlock Label(string text, string tip, double left = 0) => new TextBlock
        {
            Text = text, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(left, 0, 6, 0), ToolTip = tip,
        };

        private static Grid RowGrid()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            return g;
        }

        private static UIElement Cell(FrameworkElement e, int column)
        {
            Grid.SetColumn(e, column);
            if (column == 1) e.Margin = new Thickness(8, 0, 8, 0);
            return e;
        }

        /// <summary>The folder name when the files share one, else the first file's name.</summary>
        internal static string DefaultBankName(IList<string> files)
        {
            var dirs = files.Select(Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            string n = files.Count > 1 && dirs.Count == 1 ? Path.GetFileName(dirs[0]) : Path.GetFileNameWithoutExtension(files.FirstOrDefault() ?? "");
            return BnkConverter.BankNameFor(n);
        }

        /// <summary>Whether a WAV (smpl chunk) or FLAC (LOOPSTART tag) has its own loop; MP3s can't.</summary>
        internal static bool HasLoop(string path)
        {
            if (path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                BnkConverter.ReadAudioFile(path, out _, out int ls, out _);
                return ls >= 0;
            }
            catch (Exception) { return false; }
        }

        private void Accept()
        {
            bool perFile = _perFile.IsChecked == true;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in _rows)
            {
                string n = (r.Name.Text ?? "").Trim();
                if (n.Length == 0 || n.Length > HmBnk.MaxNameLength || n.Any(c => c < 33 || c > 126))
                {
                    _status.Text = $"{Path.GetFileName(r.Path)}: the sound name must be 1 to {HmBnk.MaxNameLength} characters, with no spaces or accented letters.";
                    r.Name.Focus();
                    return;
                }
                if (!perFile && !seen.Add(n))
                {
                    _status.Text = $"\"{n}\" is used for two sounds: names in one bank must differ.";
                    r.Name.Focus();
                    return;
                }
            }
            if (!perFile && BnkConverter.BankNameFor(_bankName.Text) == "NEW_BANK" && string.IsNullOrWhiteSpace(_bankName.Text))
            {
                _status.Text = "Enter a bank name.";
                _bankName.Focus();
                return;
            }
            OneBankPerFile = perFile;
            BankName = BnkConverter.BankNameFor(_bankName.Text);
            MakeEditableCopy = _editable.IsChecked == true;
            Sounds.Clear();
            foreach (var r in _rows)
                Sounds.Add(new BnkConverter.NewBankSound { Path = r.Path, Name = r.Name.Text.Trim(), Loop = r.Loop.IsChecked == true });
            DialogResult = true;
        }
    }
}
