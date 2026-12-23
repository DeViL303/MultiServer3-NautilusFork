using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Ookii.Dialogs.Wpf;
using Nautilus2027.Formats;

namespace Nautilus2027
{
    // "Soundbank" tab: packer on the left, unpacker on the right (Sony SCREAM BNK sound banks).
    public partial class SoundbankTab : UserControl
    {
        private static MainWindow Main => MainWindow.Instance;
        private bool settingsLoaded;

        public SoundbankTab()
        {
            InitializeComponent();
        }

        // Fill the options from the saved settings (called once at startup).
        internal void ApplySettings(AppSettings settings)
        {
            if (settings.SoundbankUnpackFlac) SoundbankUnpackFlacRadioButton.IsChecked = true;
            else if (settings.SoundbankUnpackMp3) SoundbankUnpackMp3RadioButton.IsChecked = true;
            else SoundbankUnpackWavRadioButton.IsChecked = true;
            SoundbankCombineAllCheckBox.IsChecked = settings.SoundbankCombineAll;
            SoundbankNewRateComboBox.SelectedItem = SoundbankNewRateComboBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => (string)i.Tag == settings.SoundbankSampleRate.ToString()) ?? SoundbankNewRateComboBox.Items[0];
            SoundbankNewCodecComboBox.SelectedIndex = settings.SoundbankNewPcm16 ? 1 : 0;
            settingsLoaded = true;
        }

        private void SoundbankOption_Changed(object sender, RoutedEventArgs e)
        {
            if (!settingsLoaded || Main?._settings == null) return;
            Main._settings.SoundbankUnpackMp3 = SoundbankUnpackMp3RadioButton.IsChecked == true;
            Main._settings.SoundbankUnpackFlac = SoundbankUnpackFlacRadioButton.IsChecked == true;
            Main._settings.SoundbankCombineAll = SoundbankCombineAllCheckBox.IsChecked == true;
            Main._settings.SoundbankSampleRate = SelectedRate;
            Main._settings.SoundbankNewPcm16 = SoundbankNewCodecComboBox.SelectedIndex == 1;
            SettingsManager.SaveSettings(Main._settings);
        }

        private static string PackedDirectory() =>
            string.IsNullOrWhiteSpace(Main._settings.SoundbankPackedDirectory)
                ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Output", "Soundbank", "Packed")
                : Main._settings.SoundbankPackedDirectory;

        private static string UnpackedDirectory() =>
            string.IsNullOrWhiteSpace(Main._settings.SoundbankUnpackedDirectory)
                ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Output", "Soundbank", "Unpacked")
                : Main._settings.SoundbankUnpackedDirectory;

        // ------------------------------------------------------------------ shared list handling

        private static bool IsBank(string f) =>
            f.EndsWith(".bnk", StringComparison.OrdinalIgnoreCase) ||
            f.EndsWith(".smt", StringComparison.OrdinalIgnoreCase);

        private static bool IsUnpackedList(string f) => f.EndsWith(".bnk.json", StringComparison.OrdinalIgnoreCase);

        /// <summary>Adds the matching files (and those inside dropped folders) to a list, without repeats.</summary>
        private void AddItems(IEnumerable<string> items, Func<string, bool> accept, TextBox box, TextBlock dragText, string noneMessage)
        {
            var found = new List<string>();
            foreach (var item in items)
            {
                if (File.Exists(item) && accept(item)) found.Add(item);
                else if (Directory.Exists(item))
                    try
                    {
                        found.AddRange(Directory.EnumerateFiles(item, "*.*", SearchOption.AllDirectories)
                            .Where(accept)
                            .Where(f => !Path.GetFileName(f).Equals(BnkConverter.OriginalName, StringComparison.OrdinalIgnoreCase)));
                    }
                    catch (Exception ex) { Main.LogDebugInfo($"Soundbank: could not read {item}: {ex.Message}"); }
            }
            var have = new HashSet<string>(box.Text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()), StringComparer.OrdinalIgnoreCase);
            var add = found.Where(f => have.Add(f)).ToList();
            if (add.Count > 0)
            {
                string text = box.Text;
                box.Text = (text.Length > 0 && !text.EndsWith("\n") ? text + Environment.NewLine : text) + string.Join(Environment.NewLine, add);
                box.ScrollToEnd();
                TemporaryMessageHelper.ShowTemporaryMessage(dragText, $"{add.Count} items added", 2000);
                Main.LogDebugInfo($"Soundbank: {add.Count} item(s) added");
            }
            else
                TemporaryMessageHelper.ShowTemporaryMessage(dragText, found.Count > 0 ? "Already listed" : noneMessage, 2000);
        }

        private static List<string> ListedFiles(TextBox box, Func<string, bool> accept) =>
            box.Text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim())
               .Where(f => LogBox.LooksLikePath(f) && accept(f) && File.Exists(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        private static void OpenFolder(string dir, string tool)
        {
            try
            {
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = dir, UseShellExecute = true, Verb = "open" });
                Main.LogDebugInfo($"Soundbank {tool}: opened {dir}");
            }
            catch (Exception ex)
            {
                Main.LogDebugInfo($"Soundbank {tool}: ERROR: unable to open {dir} - {ex.Message}");
                MessageBox.Show($"Unable to open the folder: {ex.Message}");
            }
        }

        // ------------------------------------------------------------------ packer (left)

        private void SoundbankPackerDragDropHandler(object sender, DragEventArgs e)
        {
            if (DropData.HasFiles(e.Data))
                PackerItemsDropped(DropData.GetFiles(e.Data).ToList());
        }

        private void ClickToBrowseHandlerSoundbankPacker(object sender, MouseButtonEventArgs e)
        {
            var dialog = new VistaOpenFileDialog
            {
                Filter = "Sound files and unpacked soundbanks (*.wav;*.flac;*.mp3;*.bnk.json)|*.wav;*.flac;*.mp3;*.bnk.json|Sound files (*.wav;*.flac;*.mp3)|*.wav;*.flac;*.mp3|Unpacked soundbanks (*.bnk.json)|*.bnk.json",
                Multiselect = true
            };
            if (dialog.ShowDialog() == true)
                PackerItemsDropped(dialog.FileNames.ToList());
        }

        // ------------------------------------------------------------------ new banks from WAV / MP3

        /// <summary>The "Sample rate" choice: 0 = Keep (packing: the replaced sound's rate; new banks: each file's own rate).</summary>
        private int SelectedRate => int.TryParse((SoundbankNewRateComboBox.SelectedItem as ComboBoxItem)?.Tag as string, out int r) ? r : 0;

        /// <summary>
        /// Items dropped / chosen for the packer: .bnk.json lists (and folders holding them) are listed for packing; WAV / MP3 files
        /// (dropped as files, or in a dropped folder that holds no .bnk.json) open the new-bank window.
        /// </summary>
        private void PackerItemsDropped(List<string> items)
        {
            var audio = new List<string>();
            var others = new List<string>();
            foreach (var item in items)
            {
                if (File.Exists(item) && BnkConverter.IsAudioFile(item)) audio.Add(item);
                else if (Directory.Exists(item))
                {
                    bool hasLists = false;
                    try { hasLists = Directory.EnumerateFiles(item, "*.bnk.json", SearchOption.AllDirectories).Any(); } catch (Exception) { }
                    if (hasLists) others.Add(item);   // an unpacked bank: its WAVs belong to it
                    else
                        try { audio.AddRange(Directory.EnumerateFiles(item, "*.*", SearchOption.AllDirectories).Where(BnkConverter.IsAudioFile).OrderBy(f => f, StringComparer.OrdinalIgnoreCase)); }
                        catch (Exception ex) { Main.LogDebugInfo($"Soundbank: could not read {item}: {ex.Message}"); }
                }
                else others.Add(item);
            }
            if (others.Count > 0 || audio.Count == 0)
                AddItems(others, IsUnpackedList, SoundbankPackerTextBox, SoundbankPackerDragAreaText, "No sound files or unpacked .bnk.json files found");
            if (audio.Count > 0) _ = CreateBanksFromAudio(audio.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        }

        internal async Task CreateBanksFromAudio(List<string> files, string outputDirectory = null)
        {
            int rate = SelectedRate;
            bool pcm16 = SoundbankNewCodecComboBox.SelectedIndex == 1;
            string summary = $"Sample rate: {(rate > 0 ? rate.ToString("N0") + " Hz" : "each file's own")}, codec: {(pcm16 ? "PCM16" : "PS-ADPCM")} " +
                             "(set under the packer's drop area). Banks go to the Packed folder.";
            bool makeEditableCopy, oneBankPerFile;
            string bankName;
            List<BnkConverter.NewBankSound> sounds;
            if (ShellHost.IsWorker)
            {
                // right-click job: no questions, one bank named like the New Soundbank window would name it
                sounds = files.Select(f => new BnkConverter.NewBankSound { Path = f, Name = BnkConverter.SoundNameFor(f), Loop = SoundbankCreateWindow.HasLoop(f) }).ToList();
                BnkConverter.MakeNamesUnique(sounds);
                bankName = SoundbankCreateWindow.DefaultBankName(files);
                makeEditableCopy = false;
                oneBankPerFile = false;
            }
            else
            {
                var win = new SoundbankCreateWindow(files, summary, Main._settings.SoundbankNewEditableCopy) { Owner = Window.GetWindow(this) };
                if (win.ShowDialog() != true) return;
                if (Main._settings.SoundbankNewEditableCopy != win.MakeEditableCopy)
                {
                    Main._settings.SoundbankNewEditableCopy = win.MakeEditableCopy;
                    SettingsManager.SaveSettings(Main._settings);
                }
                makeEditableCopy = win.MakeEditableCopy;
                oneBankPerFile = win.OneBankPerFile;
                bankName = win.BankName;
                sounds = win.Sounds;
            }
            var options = new BnkConverter.NewBankOptions
            {
                SampleRate = rate,
                Codec = pcm16 ? Formats.Home.BnkCodec.Pcm16BE : Formats.Home.BnkCodec.PsAdpcm,
                MakeEditableCopy = makeEditableCopy,
            };
            var jobs = oneBankPerFile
                ? sounds.Select(s => (Name: Path.GetFileNameWithoutExtension(s.Path), Sounds: new List<BnkConverter.NewBankSound> { s })).ToList()
                : new List<(string Name, List<BnkConverter.NewBankSound> Sounds)> { (bankName, sounds) };
            string outDir = outputDirectory ?? PackedDirectory(), editRoot = outputDirectory ?? UnpackedDirectory();
            var overwrite = Main._settings.FileOverwriteBehavior;
            Main.LogDebugInfo($"Soundbank New: {files.Count} file(s) -> {jobs.Count} bank(s), rate {rate}, {(pcm16 ? "PCM16" : "PS-ADPCM")}, editable copy {options.MakeEditableCopy}");
            int ok = 0;
            foreach (var job in jobs)
            {
                var lines = await Task.Run(() =>
                {
                    try { return BnkConverter.CreateBank(job.Name, job.Sounds, outDir, overwrite, options, editRoot); }
                    catch (Exception ex)
                    {
                        DebugLog.Error("Soundbank New", $"{job.Name} failed", ex);
                        return new List<string> { $"-- ERROR: {BnkConverter.BankNameFor(job.Name)}.BNK: {ex.Message}" };
                    }
                });
                if (lines.Count > 0 && lines[0].StartsWith("-- Success")) ok++;
                LogBox.Append(SoundbankPackerTextBox, string.Join(Environment.NewLine, lines) + Environment.NewLine, log: true);
            }
            TemporaryMessageHelper.ShowTemporaryMessage(SoundbankPackerDragAreaText, $"{ok} of {jobs.Count} new bank(s) made", 3000);
        }

        private async void SoundbankPackButtonClick(object sender, RoutedEventArgs e) => await SoundbankPackButtonClickAsync();

        internal async Task SoundbankPackButtonClickAsync(Func<string, string> outputFor = null)
        {
            var lists = LogBox.TakeLines(SoundbankPackerTextBox).Where(f => IsUnpackedList(f) && File.Exists(f)).ToList();
            if (lists.Count == 0)
            {
                TemporaryMessageHelper.ShowTemporaryMessage(SoundbankPackerDragAreaText, "No unpacked .bnk.json files listed", 2000);
                return;
            }
            string outDir = PackedDirectory();
            var overwrite = Main._settings.FileOverwriteBehavior;
            int packRate = SelectedRate;
            string rateText = packRate > 0 ? packRate + " Hz" : "keep";
            Main.LogDebugInfo($"Soundbank Pack: {lists.Count} bank(s), sample rate {rateText}");
            int ok = 0;
            foreach (var l in lists)
            {
                var lines = await Task.Run(() =>
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    if (DebugLog.On)
                    {
                        DebugLog.Write("Soundbank Pack", $"---- {l}: output folder {outDir}, overwrite {overwrite}, sample rate {rateText}");
                        DebugLog.Write("Soundbank Pack", "list: " + DebugLog.FileFacts(l));
                        try
                        {
                            // every sound file beside the list, with its size and hash, so an edited one can be spotted
                            string folder = Path.GetDirectoryName(l);
                            foreach (var w in Directory.GetFiles(folder ?? ".", "*.*").Where(BnkConverter.IsAudioFile))
                                DebugLog.Write("Soundbank Pack", "    sound beside it: " + DebugLog.FileFacts(w));
                        }
                        catch (Exception ex) { DebugLog.Write("Soundbank Pack", "could not list the sounds: " + ex.Message); }
                    }
                    try
                    {
                        var r = BnkConverter.Pack(l, outputFor?.Invoke(l) ?? outDir, overwrite, packRate);
                        DebugLog.Lines("Soundbank Pack", $"done in {clock.ElapsedMilliseconds:N0} ms:", r);
                        return r;
                    }
                    catch (Exception ex)
                    {
                        DebugLog.Error("Soundbank Pack", $"{l} failed after {clock.ElapsedMilliseconds:N0} ms", ex);
                        return new List<string> { $"-- ERROR: {Path.GetFileName(l)}: {ex.Message}" };
                    }
                });
                if (lines.Count > 0 && lines[0].StartsWith("-- Success")) ok++;
                LogBox.Append(SoundbankPackerTextBox, string.Join(Environment.NewLine, lines) + Environment.NewLine, log: true);
            }
            TemporaryMessageHelper.ShowTemporaryMessage(SoundbankPackerDragAreaText, $"{ok} of {lists.Count} bank(s) packed", 3000);
        }

        private void ClearSoundbankPackerListHandler(object sender, RoutedEventArgs e)
        {
            SoundbankPackerTextBox.Clear();
            TemporaryMessageHelper.ShowTemporaryMessage(SoundbankPackerDragAreaText, "List cleared", 2000);
        }

        private void SoundbankPackerTextBox_MouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenFolder(PackedDirectory(), "Packer");

        // ------------------------------------------------------------------ unpacker (right)

        private void SoundbankUnpackerDragDropHandler(object sender, DragEventArgs e)
        {
            if (DropData.HasFiles(e.Data))
                AddItems(DropData.GetFiles(e.Data), IsBank, SoundbankUnpackerTextBox, SoundbankUnpackerDragAreaText, "No BNK or compatible SMT files found");
        }

        private void ClickToBrowseHandlerSoundbankUnpacker(object sender, MouseButtonEventArgs e)
        {
            var dialog = new VistaOpenFileDialog
            {
                Filter = "Soundbanks (*.bnk;*.smt)|*.bnk;*.smt",
                Multiselect = true
            };
            if (dialog.ShowDialog() == true)
                AddItems(dialog.FileNames, IsBank, SoundbankUnpackerTextBox, SoundbankUnpackerDragAreaText, "No BNK or compatible SMT files found");
        }

        private async void SoundbankUnpackButtonClick(object sender, RoutedEventArgs e) => await SoundbankUnpackButtonClickAsync();

        internal async Task SoundbankUnpackButtonClickAsync(bool besideInput = false)
        {
            var inputFiles = LogBox.TakeLines(SoundbankUnpackerTextBox).Where(f => IsBank(f) && File.Exists(f)).ToList();   // the list moves into memory; the box shows the log
            if (inputFiles.Count == 0)
            {
                TemporaryMessageHelper.ShowTemporaryMessage(SoundbankUnpackerDragAreaText, "No banks to unpack", 2000);
                return;
            }
            string outputDirectory = UnpackedDirectory();
            Directory.CreateDirectory(outputDirectory);

            BnkOutputFormat outputFormat = SoundbankUnpackMp3RadioButton.IsChecked == true ? BnkOutputFormat.Mp3
                : SoundbankUnpackFlacRadioButton.IsChecked == true ? BnkOutputFormat.Flac : BnkOutputFormat.Wav;
            bool combineAll = SoundbankCombineAllCheckBox.IsChecked == true;
            Main.LogDebugInfo($"Soundbank Unpack: {inputFiles.Count} bank(s), {outputFormat}, combine all {combineAll}");
            if (DebugLog.On)
            {
                DebugLog.Write("Soundbank Unpack", $"==== run: {inputFiles.Count} item(s), format {outputFormat}, combine all {combineAll}, output folder {outputDirectory}, overwrite {Main._settings.FileOverwriteBehavior}");
                DebugLog.Write("Soundbank Unpack", "environment: " + DebugLog.Environment());
            }
            int ok = 0;
            foreach (var inputFile in inputFiles)
            {
                var lines = await Task.Run(() =>
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    if (DebugLog.On)
                    {
                        DebugLog.Write("Soundbank Unpack", $"---- {inputFile}: format {outputFormat}, combine all {combineAll}, output folder {outputDirectory}");
                        DebugLog.Write("Soundbank Unpack", "input: " + DebugLog.FileFacts(inputFile));
                        ModelToolTab.LogDescribe("Soundbank Unpack", "input", inputFile, BnkConverter.Describe);
                    }
                    try
                    {
                        var r = BnkConverter.Unpack(inputFile, besideInput ? ShellRun.OutputFor(inputFile) : outputDirectory, outputFormat, combineAll);
                        DebugLog.Lines("Soundbank Unpack", $"done in {clock.ElapsedMilliseconds:N0} ms:", r);
                        return r;
                    }
                    catch (Exception ex)
                    {
                        DebugLog.Error("Soundbank Unpack", $"{inputFile} failed after {clock.ElapsedMilliseconds:N0} ms", ex);
                        return new List<string> { $"-- ERROR: {Path.GetFileName(inputFile)}: {ex.Message}" };
                    }
                });
                if (lines.Count > 0 && lines[0].StartsWith("-- Unpacked")) ok++;
                LogBox.Append(SoundbankUnpackerTextBox, string.Join(Environment.NewLine, lines) + Environment.NewLine, log: true);
                SoundbankUnpackerTextBox.ScrollToEnd();
            }
            Main.LogDebugInfo("Soundbank Unpack: finished");
            TemporaryMessageHelper.ShowTemporaryMessage(SoundbankUnpackerDragAreaText, $"{ok} of {inputFiles.Count} bank(s) unpacked", 3000);
        }

        private async void SoundbankInspectButtonClick(object sender, RoutedEventArgs e)
        {
            var items = ListedFiles(SoundbankUnpackerTextBox, IsBank);
            if (items.Count == 0)
            {
                TemporaryMessageHelper.ShowTemporaryMessage(SoundbankUnpackerDragAreaText, "No banks listed", 2000);
                return;
            }
            Main.LogDebugInfo($"Soundbank Inspect: {items.Count} file(s)");
            string report = await Task.Run(() =>
            {
                var sb = new StringBuilder();
                foreach (var f in items)
                    try { sb.Append(BnkConverter.Describe(f)); }
                    catch (Exception ex) { sb.AppendLine($"-- ERROR: {Path.GetFileName(f)}: {ex.Message}"); DebugLog.Error("Soundbank Inspect", "inspect " + f, ex); }
                return sb.ToString();
            });
            FileListTools.AppendReport(SoundbankUnpackerTextBox, report);
            ModelToolTab.LogInspect("Soundbank Inspect", items, report);
        }

        internal void SoundbankPreviewButtonClick(object sender, RoutedEventArgs e)
        {
            var items = ListedFiles(SoundbankUnpackerTextBox, IsBank);
            if (items.Count == 0)
            {
                TemporaryMessageHelper.ShowTemporaryMessage(SoundbankUnpackerDragAreaText, "List a BNK / compatible SMT file first", 2000);
                return;
            }
            try
            {
                var preview = new BnkPreviewWindow(items);
                var owner = Window.GetWindow(this);
                if (owner != null && !ShellHost.IsWorker) preview.Owner = owner;
                else preview.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                preview.ShowDialog();
            }
            catch (Exception ex)
            {
                Main.LogDebugInfo($"Soundbank Preview: {ex.Message}");
                DebugLog.Error("Soundbank Preview", "could not open the preview", ex);
                MessageBox.Show($"Could not open the sound preview: {ex.Message}", "Soundbank Preview", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ClearSoundbankUnpackerListHandler(object sender, RoutedEventArgs e)
        {
            SoundbankUnpackerTextBox.Clear();
            TemporaryMessageHelper.ShowTemporaryMessage(SoundbankUnpackerDragAreaText, "List cleared", 2000);
        }

        private void SoundbankUnpackerTextBox_MouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenFolder(UnpackedDirectory(), "Unpacker");
    }
}
