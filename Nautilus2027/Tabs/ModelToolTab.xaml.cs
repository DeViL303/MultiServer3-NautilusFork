#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Nautilus2027.Formats;

namespace Nautilus2027
{
    // "MDL / HKX" tab: convert models, convert collisions, and turn models into collisions.
    public partial class ModelToolTab : UserControl
    {
        private static MainWindow Main => MainWindow.Instance;
        private static string ModelOutputDirectory(string format) => Path.Combine(Main._settings.ModelToolDirectory, format);
        private static string CollisionOutputDirectory(string format) => Path.Combine(Main._settings.CollisionToolDirectory, format);

        public ModelToolTab()
        {
            InitializeComponent();
            MaxTextureSizeComboBox.ItemsSource = MaxTextureSizeOptions;
            MaxTextureSizeComboBox.SelectedIndex = 0;
            ModelVersionComboBox.IsEnabled = true;
            CollisionComplexityComboBox.ItemsSource = new[] { "1", "2", "3", "4", "As is" };
            CollisionComplexityComboBox.SelectedIndex = 4;   // 5 - As is: highest-detail generated collision
            CollisionMaxTrianglesComboBox.ItemsSource = MaxTriangleChoices.Select(c => c.Label).ToArray();
            CollisionMaxTrianglesComboBox.SelectedIndex = 0;  // Auto: simplify by complexity only
        }

        // Output formats chosen with the radio buttons (each RadioButton's Tag is the format).
        private string _modelTarget = "MDL";
        private string _collisionTarget = "HKX";

        private void ModelTargetRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton rb && rb.Tag is string format)
                _modelTarget = format;
            if (ModelVersionComboBox != null)
                ModelVersionComboBox.IsEnabled = string.Equals(_modelTarget, "MDL", StringComparison.OrdinalIgnoreCase);   // HM only
        }

        private void CollisionTargetRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton rb && rb.Tag is string format)
                _collisionTarget = format;
        }

        // HKX (5.0) and HKX (3.3) are two radio buttons: the format written is HKX either way
        private ModelConverter.HkxExportTargetVersion SelectedHkxExportVersion =>
            _collisionTarget == "HKX33" ? ModelConverter.HkxExportTargetVersion.LegacyHavok330B2 : ModelConverter.HkxExportTargetVersion.HomeHavok500R1;

        private static string FormatOf(string target) => target == "HKX33" ? "HKX" : target == "MDL_MR04" ? "MDL" : target;

        /// <summary>Triangle limits for triangle-mesh collision (large levels). 0 = by complexity.</summary>
        private static readonly (string Label, int Triangles)[] MaxTriangleChoices =
        {
            ("Auto", 0), ("50k", 50000), ("30k", 30000), ("20k", 20000), ("10k", 10000), ("5k", 5000), ("2k", 2000),
        };

        private int SelectedMaxTriangles => MaxTriangleChoices[Math.Clamp(CollisionMaxTrianglesComboBox.SelectedIndex, 0, MaxTriangleChoices.Length - 1)].Triangles;

        /// <summary>Collision complexity preset 1 (fewest, biggest boxes) .. 5 (exact, largest files).</summary>
        private int SelectedComplexity => Math.Max(0, CollisionComplexityComboBox.SelectedIndex) + 1;

        private static readonly string[] MaxTextureSizeOptions = { "As is", "2048", "1536", "1024", "512", "256" };

        private ushort SelectedModelVersion
        {
            get
            {
                var selected = ModelVersionComboBox?.SelectedItem as ComboBoxItem;
                string tag = selected?.Tag as string;
                return ushort.TryParse(tag, System.Globalization.NumberStyles.HexNumber, null, out ushort version) ? version : (ushort)0x0104;
            }
        }

        /// <summary>The scale box's value (0.10 to 10000.00 %, at most two decimals; a comma works as the decimal point too),
        /// or null (with a message) when it isn't.</summary>
        internal static double? ScalePercent(TextBox box, TextBlock dragText)
        {
            string t = (box?.Text ?? "100").Trim().TrimEnd('%').Trim().Replace(',', '.');
            if (t.Length == 0) t = "100";
            bool ok = System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d{1,5}(\.\d{0,2})?$|^\.\d{1,2}$") &&
                      double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) &&
                      v >= Nautilus2027.Formats.Home.HmScale.MinPercent - 1e-9 && v <= Nautilus2027.Formats.Home.HmScale.MaxPercent + 1e-9;
            if (ok) return Math.Round(double.Parse(t, System.Globalization.CultureInfo.InvariantCulture), 2);
            TemporaryMessageHelper.ShowTemporaryMessage(dragText, "Scale must be from 0.10 to 10000.00 (%), with at most two decimal places.", 3000);
            return null;
        }

        /// <summary>A speed box's value (<paramref name="min"/> to <paramref name="max"/> %, at most two decimals; a comma works as
        /// the decimal point too), or null (with a message) when it isn't.</summary>
        internal static double? SpeedPercent(TextBox box, TextBlock dragText, double min, double max)
        {
            string t = (box?.Text ?? "100").Trim().TrimEnd('%').Trim().Replace(',', '.');
            if (t.Length == 0) t = "100";
            bool ok = System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d{1,4}(\.\d{0,2})?$") &&
                      double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) &&
                      v >= min - 1e-9 && v <= max + 1e-9;
            if (ok) return Math.Round(double.Parse(t, System.Globalization.CultureInfo.InvariantCulture), 2);
            TemporaryMessageHelper.ShowTemporaryMessage(dragText, $"Speed must be from {min:0.##} to {max:0.##} (%), with at most two decimal places.", 3000);
            return null;
        }

        // ------------------------------------------------------------------ height in Home, beside Scale %

        private readonly System.Windows.Threading.DispatcherTimer _heightWait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private (string File, DateTime Written, ModelSize Size) _measured;
        private string _measuring;
        private const long Biggest = 200L << 20;       // bigger files aren't read just for this

        private void ModelHeight_Changed(object sender, RoutedEventArgs e)
        {
            if (ShellHost.IsWorker || ModelHeightText == null) return;
            if (!_heightWait.IsEnabled && _heightWait.Tag == null) { _heightWait.Tag = this; _heightWait.Tick += async (s, x) => { _heightWait.Stop(); await ShowHeight(); }; }
            _heightWait.Stop(); _heightWait.Start();
        }

        /// <summary>The listed model on the clicked line, or the first one.</summary>
        private string ModelInHand()
        {
            var files = FileListTools.ListedFiles(MDLToolTextBox, ModelConverter.ModelExtensions);
            string clicked = files.Count > 1 ? FileListTools.FileOnClickedLine(MDLToolTextBox) : null;
            return files.FirstOrDefault(f => string.Equals(f, clicked, StringComparison.OrdinalIgnoreCase)) ?? files.FirstOrDefault();
        }

        /// <summary>Reads the model in hand if need be, and shows how tall it will be.</summary>
        private async Task ShowHeight()
        {
            string file = ModelInHand();
            if (file == null) { ModelHeightText.Text = ""; ModelHeightText.ToolTip = null; return; }
            try
            {
                var info = new FileInfo(file);
                if (_measured.File != file || _measured.Written != info.LastWriteTimeUtc)
                {
                    if (_measuring != null) { _heightWait.Start(); return; }       // one at a time; the list may have changed meanwhile
                    if (info.Length > Biggest) { ModelHeightText.Text = ""; return; }
                    _measuring = file;
                    ModelSize size = null;
                    try { size = await Task.Run(() => ModelSize.Of(file)); }
                    catch (Exception ex) { DebugLog.Write("Model Converter", $"{file}: its size couldn't be read: {ex.Message}"); }
                    finally { _measuring = null; }
                    _measured = (file, info.LastWriteTimeUtc, size);
                    if (ModelInHand() != file) { _heightWait.Start(); return; }
                }
                bool ok = double.TryParse(ModelScaleTextBox.Text.Trim().TrimEnd('%').Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double p) && p > 0;
                var at = ok ? _measured.Size?.At(p) : null;
                ModelHeightText.Text = at == null ? "" : ModelSize.Text(at.Value.Y) + " tall";
                ModelHeightText.ToolTip = at == null ? null : $"{Path.GetFileName(file)} in Home: {ModelSize.Text(at.Value)}. An avatar is 1.80 m tall. With several files, click a line to see that one.";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { ModelHeightText.Text = ""; }
        }

        /// <summary>Selected max texture size in pixels, or null for "As is".</summary>
        private int? SelectedMaxTextureSize =>
            int.TryParse(MaxTextureSizeComboBox.SelectedItem as string, out int size) ? size : (int?)null;

        // ------------------------------------------------------------------ model side

        private void MdlDragDropHandler(object sender, DragEventArgs e)
        {
            if (DropData.HasFiles(e.Data))
                FileListTools.AddFilesOrObjects(DropData.GetFiles(e.Data), ModelConverter.ModelExtensions, MDLToolTextBox, MDLToolDragAreaText, "Model Converter");
        }

        private void ClickToBrowseMdlHandler(object sender, MouseButtonEventArgs e) =>
            FileListTools.BrowseForFiles($"Model files|{FileListTools.ExtensionFilter(ModelConverter.ModelExtensions)}", ModelConverter.ModelExtensions, MDLToolTextBox, MDLToolDragAreaText, "Model Converter", objects: true);

        private async void ModelConvertButton_Click(object sender, RoutedEventArgs e) => await ModelConvertButton_ClickAsync();

        internal async Task ModelConvertButton_ClickAsync(bool besideInput = false, bool ownBones = false)
        {
            string target = FormatOf(_modelTarget);
            int maxTextureSize = SelectedMaxTextureSize ?? 0;
            ushort modelVersion = _modelTarget == "MDL_MR04" ? ModelConverter.LegacyMr04Version : SelectedModelVersion;
            double? scale = ScalePercent(ModelScaleTextBox, MDLToolDragAreaText);
            if (scale == null) return;
            double scalePercent = scale.Value;
            var overwrite = Main._settings.FileOverwriteBehavior;
            // a model with bones or a face that aren't Home's: what is to become of them?
            var rigs = target == "MDL" && _modelTarget != "MDL_MR04" && !besideInput && !ShellHost.IsWorker ? await AskAboutRigs(scalePercent) : ownBones ? await OwnBones(scalePercent) : new Dictionary<string, RigJob>();
            if (rigs == null) return;
            await RunConversion(MDLToolTextBox, MDLToolDragAreaText, ModelConverter.ModelExtensions, "Model Converter", target,
                file => rigs.TryGetValue(file, out var rig) && (rig == null || rig.Suit != null) ? null : ModelConverter.ConvertModel(file, target, besideInput ? ShellRun.OutputFor(file) : ModelOutputDirectory(target), overwrite, maxTextureSize, modelVersion, scalePercent, rig),
                skipped: file => !rigs.TryGetValue(file, out var rig) ? null : rig == null ? "left out, as asked" : rig.Suit != null ? "made into a full body suit: " + rig.Suit : null,
                settings: $"target {_modelTarget} ({target}), HM version 0x{modelVersion:x4}, max texture size {(maxTextureSize > 0 ? maxTextureSize.ToString() : "as is")}, scale {scalePercent:0.##}%, output folder {ModelOutputDirectory(target)}",
                describe: ModelConverter.Describe);
        }

        // ------------------------------------------------------------------ rigging

        private static readonly string[] RigExtensions = { ".glb", ".fbx", ".obj" };

        /// <summary>For each listed model that needs a decision, what was chosen; null as the value: skip it. Null: nothing should be converted.</summary>
        private async Task<Dictionary<string, RigJob>> AskAboutRigs(double percent)
        {
            var jobs = new Dictionary<string, RigJob>(StringComparer.OrdinalIgnoreCase);
            var files = FileListTools.ListedFiles(MDLToolTextBox, ModelConverter.ModelExtensions).Where(f => FileListTools.HasExtension(f, RigExtensions)).ToList();
            RigQuestion forAll = null;
            for (int i = 0; i < files.Count; i++)
            {
                string file = files[i];
                try
                {
                    TemporaryMessageHelper.ShowTemporaryMessage(MDLToolDragAreaText, $"Reading {Path.GetFileName(file)}...", 2000);
                    var (doc, has, moves, size) = await Task.Run(() => { var d = ModelConverter.LoadSource(file); var h = RigFit.Ask(d); return (d, h, h == null ? null : ForeignMoves.Look(file), h == null ? null : ModelSize.Of(d)); });
                    if (has == null) continue;
                    var q = forAll;
                    if (q == null)
                    {
                        q = new RigQuestion(Path.GetFileName(file), has.Value, files.Count - i - 1, Main.AvatarTabView?.Resources, moves, size, percent) { Owner = Main };
                        if (q.ShowDialog() != true) { jobs[file] = null; continue; }
                        if (q.ForAll) forAll = q;
                    }
                    jobs[file] = q.Keep == RigKeep.Avatar ? await RigOne(file, doc, q.Female, moves, q.Suit) : new RigJob { Keep = q.Keep, Percent = q.PercentFor(size, percent), Beside = moves.Where(m => m.Beside).Select(m => m.File).Distinct().ToList() };
                }
                catch (Exception ex)
                {
                    // the conversion itself says what is wrong with the file
                    Main.LogDebugInfo($"Model Converter: {Path.GetFileName(file)} couldn't be looked at before converting: {ex.Message}");
                    DebugLog.Error("Model Converter", "rig question " + file, ex);
                }
            }
            return jobs;
        }

        /// <summary>Every listed model keeps its skeleton and gets its animations. One made in other units (over 10 m, under 10 cm) becomes as tall as an avatar, as the question window suggests.</summary>
        private async Task<Dictionary<string, RigJob>> OwnBones(double percent)
        {
            var jobs = new Dictionary<string, RigJob>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in FileListTools.ListedFiles(MDLToolTextBox, ModelConverter.ModelExtensions))
                try
                {
                    var (moves, size) = await Task.Run(() => (ForeignMoves.Look(file), ModelSize.Of(file)));
                    jobs[file] = new RigJob { Keep = RigKeep.Own, Percent = size.Odd(percent) ? size.PercentFor(ModelSize.Avatar) : null, Beside = moves.Where(m => m.Beside).Select(m => m.File).Distinct().ToList() };
                }
                catch (Exception ex) { DebugLog.Error("Model Converter", "bones of " + file, ex); }       // the conversion itself says what is wrong
            return jobs;
        }

        /// <summary>The rig editor for one model; null when it was closed without a result.</summary>
        private static async Task<RigJob> RigOne(string file, Nautilus2027.Formats.Home.SourceDoc doc, bool? female, List<ForeignMoves.Found> moves = null, bool suit = false)
        {
            moves ??= await Task.Run(() => ForeignMoves.Look(file));
            var rig = await Task.Run(() => { var r = new RigFit(doc ?? ModelConverter.LoadSource(file)); if (female != null) r.Female = female.Value; return r; });
            var w = new RigWindow(file, rig, Main.AvatarTabView?.Resources, moves, suit);
            if (Main.IsVisible) w.Owner = Main;
            else { w.WindowStartupLocation = WindowStartupLocation.CenterScreen; w.ShowInTaskbar = true; w.Loaded += (s, e) => { ShellPopup.CloseNow(); w.Activate(); }; }      // right-click job: no main window
            w.ShowDialog();
            return w.Job;
        }

        private async void ModelRigButton_Click(object sender, RoutedEventArgs e)
        {
            var files = FileListTools.ListedFiles(MDLToolTextBox, ModelConverter.ModelExtensions).Where(f => FileListTools.HasExtension(f, RigExtensions)).ToList();
            string clicked = FileListTools.FileOnClickedLine(MDLToolTextBox), file = clicked != null && FileListTools.HasExtension(clicked, RigExtensions) && File.Exists(clicked) ? clicked : files.FirstOrDefault();
            if (file == null) { TemporaryMessageHelper.ShowTemporaryMessage(MDLToolDragAreaText, "List a GLB, FBX or OBJ first.", 2500); return; }
            var job = await RigAsync(file, false);
            if (job != null) await RigConvertAsync(file, job, ModelOutputDirectory("MDL"));
        }

        /// <summary>Opens the rig editor; null when it was closed, or the file couldn't be read.</summary>
        internal async Task<RigJob> RigAsync(string file, bool suit)
        {
            try
            {
                TemporaryMessageHelper.ShowTemporaryMessage(MDLToolDragAreaText, $"Reading {Path.GetFileName(file)}...", 2000);
                return await RigOne(file, null, null, null, suit);
            }
            catch (Exception ex)
            {
                DebugLog.Error("Model Converter", "rig " + file, ex);
                FileListTools.AppendReport(MDLToolTextBox, $"-- ERROR: {Path.GetFileName(file)}: {ex.Message}");
                return null;
            }
        }

        /// <summary>Converts what came out of the rig editor.</summary>
        internal async Task RigConvertAsync(string file, RigJob job, string folder)
        {
            ushort version = _modelTarget == "MDL" ? SelectedModelVersion : (ushort)0x0104;
            int size = SelectedMaxTextureSize ?? 0;
            var overwrite = Main._settings.FileOverwriteBehavior;
            try
            {
                var r = await Task.Run(() => ModelConverter.ConvertModel(file, "MDL", folder, overwrite, size, version, 100, job));
                FileListTools.AppendReport(MDLToolTextBox, r == null ? $"-- SKIPPED: {Path.GetFileName(file)} output already exists - See settings to change" : $"-- Success: {Path.GetFileName(file)} -> {r.OutputPath}{(r.Renamed ? " (Renamed)" : "")} ({r.Summary})\n" + string.Join("\n", r.Details.Select(d => "     " + d)));
                TemporaryMessageHelper.ShowTemporaryMessage(MDLToolDragAreaText, r == null ? "Skipped" : "Converted", 2500);
            }
            catch (Exception ex)
            {
                DebugLog.Error("Model Converter", "rig " + file, ex);
                FileListTools.AppendReport(MDLToolTextBox, $"-- ERROR: {Path.GetFileName(file)}: {ex.Message}");
            }
        }

        private async void ModelInspectButton_Click(object sender, RoutedEventArgs e) =>
            await RunInspect(MDLToolTextBox, MDLToolDragAreaText, ModelConverter.ModelExtensions, "Model Converter");

        // ------------------------------------------------------------------ collision side

        private void HkxDragDropHandler(object sender, DragEventArgs e)
        {
            if (DropData.HasFiles(e.Data))
                FileListTools.AddFilesOrObjects(DropData.GetFiles(e.Data), ModelConverter.CollisionExtensions, HKXToolTextBox, HKXToolDragAreaText, "Collision Converter");
        }

        private void ClickToBrowseHkxHandler(object sender, MouseButtonEventArgs e) =>
            FileListTools.BrowseForFiles($"Collision and model files|{FileListTools.ExtensionFilter(ModelConverter.CollisionExtensions)}", ModelConverter.CollisionExtensions, HKXToolTextBox, HKXToolDragAreaText, "Collision Converter", objects: true);

        private async void CollisionConvertButton_Click(object sender, RoutedEventArgs e) => await CollisionConvertButton_ClickAsync();

        internal async Task CollisionConvertButton_ClickAsync(bool besideInput = false)
        {
            string target = FormatOf(_collisionTarget);
            var overwrite = Main._settings.FileOverwriteBehavior;
            int complexity = SelectedComplexity;
            int maxTriangles = SelectedMaxTriangles;
            var hkxTargetVersion = SelectedHkxExportVersion;
            double? scale = ScalePercent(CollisionScaleTextBox, HKXToolDragAreaText);
            if (scale == null) return;
            double scalePercent = scale.Value;
            await RunConversion(HKXToolTextBox, HKXToolDragAreaText, ModelConverter.CollisionExtensions, "Collision Converter", target,
                file => ModelConverter.ConvertToCollision(file, target, besideInput ? ShellRun.OutputFor(file) : CollisionOutputDirectory(target), overwrite, complexity, hkxTargetVersion, maxTriangles, scalePercent),
                settings: $"target {target}, HKX version {hkxTargetVersion}, complexity {complexity}, max triangles {maxTriangles}, scale {scalePercent:0.##}%, output folder {CollisionOutputDirectory(target)}",
                describe: ModelConverter.Describe);
        }

        private async void CollisionInspectButton_Click(object sender, RoutedEventArgs e) =>
            await RunInspect(HKXToolTextBox, HKXToolDragAreaText, ModelConverter.CollisionExtensions, "Collision Converter");

        // ------------------------------------------------------------------ shared actions

        /// <param name="settings">The tool's settings for this run, for the debug log (format, scale, speed, encoding...).</param>
        /// <param name="describe">The tool's Inspect text for a file: with debug logging on, each input and output is described in the log.</param>
        /// <param name="skipped">Why convert gave no result for a file, or null when its output exists already.</param>
        internal static async Task RunConversion(TextBox list, TextBlock dragText, string[] extensions, string toolName, string target,
            Func<string, ModelConverter.Result> convert, Func<string, string> confirmationMessage = null, string settings = null, Func<string, string> describe = null, Func<string, string> skipped = null)
        {
            var files = FileListTools.TakeFiles(list, extensions);
            if (files.Count == 0)
            {
                TemporaryMessageHelper.ShowTemporaryMessage(dragText, "No files listed.", 2000);
                return;
            }

            // Confirm any potentially lossy operation on the UI thread, never inside Task.Run.
            var approvedFiles = new List<string>();
            var preflight = new StringBuilder();
            foreach (var file in files)
            {
                try
                {
                    string prompt = confirmationMessage?.Invoke(file);
                    if (string.IsNullOrWhiteSpace(prompt))
                    {
                        approvedFiles.Add(file);
                        continue;
                    }
                    var choice = ShellHost.IsWorker ? MessageBoxResult.Yes : MessageBox.Show(Main, prompt, toolName + " – Confirm conversion",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                    if (choice == MessageBoxResult.Yes) approvedFiles.Add(file);
                    else preflight.AppendLine($"-- CANCELLED: {Path.GetFileName(file)} was left unchanged (user declined the conversion).");
                }
                catch (NotSupportedException ex)
                {
                    preflight.AppendLine($"-- Not supported: {Path.GetFileName(file)}: {ex.Message}");
                }
                catch (Exception ex)
                {
                    preflight.AppendLine($"-- ERROR: {Path.GetFileName(file)}: preflight failed: {ex.Message}");
                }
            }

            Main.LogDebugInfo($"{toolName}: Converting {approvedFiles.Count} approved of {files.Count} file(s) to {target}");
            if (DebugLog.On)
            {
                DebugLog.Write(toolName, $"==== run: {approvedFiles.Count} approved of {files.Count} listed file(s) -> {target}; overwrite: {Main._settings.FileOverwriteBehavior}");
                if (!string.IsNullOrWhiteSpace(settings)) DebugLog.Write(toolName, "settings: " + settings);
                DebugLog.Write(toolName, "environment: " + DebugLog.Environment());
                foreach (var f in files.Except(approvedFiles)) DebugLog.Write(toolName, "not approved / preflight refused: " + f);
                if (preflight.Length > 0) DebugLog.Block(toolName, "preflight:", preflight.ToString());
            }
            LogBox.Line(list, $"-- Converting {approvedFiles.Count} approved of {files.Count} file(s) to {target}...");
            TemporaryMessageHelper.ShowTemporaryMessage(dragText, $"Converting {approvedFiles.Count} file(s) to {target}...", 2000);

            if (approvedFiles.Count == 0)
            {
                if (preflight.Length == 0) preflight.AppendLine("-- No files were approved for conversion.");
                FileListTools.AppendReport(list, preflight.ToString());
                TemporaryMessageHelper.ShowTemporaryMessage(dragText, "No files converted", 2500);
                return;
            }

            var (report, converted) = await Task.Run(() =>
            {
                var sb = new StringBuilder();
                int ok = 0;
                int index = 0;
                foreach (var file in approvedFiles)
                {
                    string name = Path.GetFileName(file);
                    index++;
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    bool log = DebugLog.On;
                    if (log)
                    {
                        DebugLog.Write(toolName, $"---- file {index} of {approvedFiles.Count}: {file}");
                        DebugLog.Write(toolName, "input: " + DebugLog.FileFacts(file));
                        LogDescribe(toolName, "input", file, describe);
                    }
                    try
                    {
                        var result = convert(file);
                        if (result == null)
                        {
                            string why = skipped?.Invoke(file);
                            sb.AppendLine(why != null && why.StartsWith("made into", StringComparison.Ordinal) ? $"-- Success: {name} {why}" : $"-- SKIPPED: {name} {why ?? "output already exists - See settings to change"}");
                            if (log) DebugLog.Write(toolName, $"skipped (output exists, overwrite is {Main._settings.FileOverwriteBehavior}) after {clock.ElapsedMilliseconds:N0} ms");
                            continue;
                        }
                        ok++;
                        sb.AppendLine($"-- Success: {name} -> {result.OutputPath}" + (result.Renamed ? " (Renamed)" : "") + $" ({result.Summary})");
                        foreach (var detail in result.Details)
                            sb.AppendLine($"     {detail}");
                        if (log)
                        {
                            DebugLog.Write(toolName, $"success in {clock.ElapsedMilliseconds:N0} ms{(result.Renamed ? " (output renamed: a file of that name existed)" : "")}: {result.Summary}");
                            DebugLog.Lines(toolName, $"details ({result.Details.Count}):", result.Details);
                            DebugLog.Write(toolName, "output: " + DebugLog.FileFacts(result.OutputPath));
                            // other files written beside the main output (a CDATA beside an ATMOS, a .json beside a GLB...)
                            try
                            {
                                string dir = Directory.Exists(result.OutputPath) ? result.OutputPath : Path.GetDirectoryName(result.OutputPath);
                                string stem = Path.GetFileNameWithoutExtension(result.OutputPath ?? "");
                                if (stem.Contains('.')) stem = stem.Substring(0, stem.IndexOf('.'));
                                if (dir != null && Directory.Exists(dir) && !Directory.Exists(result.OutputPath))
                                    foreach (var side in Directory.GetFiles(dir, stem + ".*").Where(x => !string.Equals(x, result.OutputPath, StringComparison.OrdinalIgnoreCase)))
                                        if (File.GetLastWriteTime(side) >= DateTime.Now.AddMilliseconds(-clock.ElapsedMilliseconds - 2000))
                                            DebugLog.Write(toolName, "also written: " + DebugLog.FileFacts(side));
                            }
                            catch (Exception ex) { DebugLog.Write(toolName, "could not list the files written beside the output: " + ex.Message); }
                            if (result.OutputPath != null && File.Exists(result.OutputPath)) LogDescribe(toolName, "output", result.OutputPath, describe);
                        }
                    }
                    catch (NotSupportedException ex)
                    {
                        sb.AppendLine($"-- Not supported: {name}: {ex.Message}");
                        if (log) DebugLog.Error(toolName, $"not supported after {clock.ElapsedMilliseconds:N0} ms", ex);
                    }
                    catch (Exception ex)
                    {
                        sb.AppendLine($"-- ERROR: {name}: {ex.Message}");
                        if (log) DebugLog.Error(toolName, $"failed after {clock.ElapsedMilliseconds:N0} ms", ex);
                    }
                }
                sb.AppendLine($"-- {ok} of {approvedFiles.Count} approved file(s) converted to {target}.");
                return (sb.ToString(), ok);
            });

            FileListTools.AppendReport(list, preflight.ToString() + report);
            Main.LogDebugInfo($"{toolName}: {converted} of {approvedFiles.Count} approved file(s) converted to {target}");
            DebugLog.Write(toolName, "==== run finished");
            TemporaryMessageHelper.ShowTemporaryMessage(dragText, $"{converted} of {approvedFiles.Count} approved file(s) converted", 3000);
        }

        /// <summary>The tool's Inspect text for a file into the debug log (never fails the conversion).</summary>
        internal static void LogDescribe(string toolName, string role, string file, Func<string, string> describe)
        {
            if (describe == null || !DebugLog.On) return;
            try
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                string text = describe(file);
                DebugLog.Block(toolName, $"{role} inspected ({clock.ElapsedMilliseconds:N0} ms):", text);
            }
            catch (Exception ex) { DebugLog.Write(toolName, $"{role} could not be inspected: {ex.GetType().Name}: {ex.Message}"); }
        }

        /// <summary>An Inspect report into the debug log, with any errors in full.</summary>
        internal static void LogInspect(string toolName, List<string> files, string report)
        {
            if (!DebugLog.On) return;
            DebugLog.Write(toolName, $"==== inspect {files.Count} file(s)");
            foreach (var f in files) DebugLog.Write(toolName, "file: " + DebugLog.FileFacts(f));
            DebugLog.Block(toolName, "report:", report);
        }

        private static async Task RunInspect(TextBox list, TextBlock dragText, string[] extensions, string toolName)
        {
            var files = FileListTools.ListedFiles(list, extensions);
            if (files.Count == 0)
            {
                TemporaryMessageHelper.ShowTemporaryMessage(dragText, "No files listed.", 2000);
                return;
            }

            Main.LogDebugInfo($"{toolName}: Inspecting {files.Count} file(s)");
            string report = await Task.Run(() =>
            {
                var sb = new StringBuilder();
                foreach (var file in files)
                {
                    try
                    {
                        sb.Append(ModelConverter.Describe(file));
                    }
                    catch (Exception ex)
                    {
                        sb.AppendLine($"-- ERROR: {Path.GetFileName(file)}: {ex.Message}"); DebugLog.Error(toolName, "inspect " + file, ex);
                    }
                }
                return sb.ToString();
            });

            FileListTools.AppendReport(list, report);
            LogInspect(toolName, files, report);
            TemporaryMessageHelper.ShowTemporaryMessage(dragText, $"Inspected {files.Count} file(s)", 3000);
        }

        // ------------------------------------------------------------------ preview

        internal void ModelPreviewButton_Click(object sender, RoutedEventArgs e) =>
            OpenPreview(MDLToolTextBox, MDLToolDragAreaText, ModelConverter.ModelExtensions, "Model Preview", ModelPreview.ForModel);

        internal void CollisionPreviewButton_Click(object sender, RoutedEventArgs e)
        {
            int complexity = SelectedComplexity;
            int maxTriangles = SelectedMaxTriangles;
            OpenPreview(HKXToolTextBox, HKXToolDragAreaText, ModelConverter.CollisionExtensions, "Collision Preview", f => ModelPreview.ForCollision(f, complexity, maxTriangles));
        }

        /// <summary>
        /// The 3D viewer for a tool's listed files (and converted outputs on result lines), starting with the file on the
        /// line last clicked.
        /// </summary>
        internal static void OpenPreview(TextBox list, TextBlock dragText, string[] extensions, string title, Func<string, PreviewData> load)
        {
            var files = FileListTools.ListedFiles(list, extensions);
            string clicked = FileListTools.FileOnClickedLine(list);
            if (clicked != null && FileListTools.HasExtension(clicked, extensions) && !files.Contains(clicked, StringComparer.OrdinalIgnoreCase))
                files.Insert(0, clicked);
            if (files.Count == 0)
            {
                TemporaryMessageHelper.ShowTemporaryMessage(dragText, "No files listed to preview.", 2000);
                return;
            }
            int start = clicked != null ? Math.Max(0, files.FindIndex(f => string.Equals(f, clicked, StringComparison.OrdinalIgnoreCase))) : 0;
            try
            {
                Main.LogDebugInfo($"{title}: opening the viewer on {files.Count} file(s)");
                DebugLog.Lines(title, $"==== viewer on {files.Count} file(s), starting at {start + 1}:", files);
                var w = new PreviewWindow(title, files, start, LoggedLoad(title, load));
                if (ShellHost.IsWorker) w.WindowStartupLocation = WindowStartupLocation.CenterScreen;   // right-click job: no main window
                else w.Owner = Main;
                w.Show();
            }
            catch (Exception ex)
            {
                Main.LogDebugInfo($"{title}: could not open the viewer: {ex.Message}");
                TemporaryMessageHelper.ShowTemporaryMessage(dragText, "Could not open the viewer", 2000);
            }
        }

        /// <summary>A preview loader that writes each load to the debug log: the file, the time taken, what was built, and any error in full.</summary>
        private static Func<string, PreviewData> LoggedLoad(string title, Func<string, PreviewData> load) => file =>
        {
            if (!DebugLog.On) return load(file);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            DebugLog.Write(title, "loading: " + DebugLog.FileFacts(file));
            try
            {
                var d = load(file);
                if (d == null) { DebugLog.Write(title, $"nothing to show ({clock.ElapsedMilliseconds:N0} ms)"); return d; }
                int meshes = d.Layers.Sum(l => l.Meshes.Count);
                long tris = d.Layers.Sum(l => l.Meshes.Sum(m => (long)(m.Tris?.Length ?? 0) / 3));
                long verts = d.Layers.Sum(l => l.Meshes.Sum(m => (long)(m.P?.Length ?? 0) / 3));
                DebugLog.Write(title, $"loaded in {clock.ElapsedMilliseconds:N0} ms: \"{d.Title}\", {d.Layers.Count} layer(s), {meshes} mesh(es), {verts:N0} vertices, {tris:N0} triangles");
                foreach (var l in d.Layers)
                    DebugLog.Write(title, $"    layer \"{l.Name}\": {l.Meshes.Count} mesh(es){(l.Visible ? "" : ", hidden")}{(l.Tint.HasValue ? $", tint 0x{l.Tint.Value:x8}" : "")}");
                DebugLog.Lines(title, "info:", d.Info);
                if (d.Animation != null)
                {
                    DebugLog.Write(title, $"animation \"{d.Animation.Name}\": {d.Animation.Duration:0.###} s{(d.Animation.Loop ? ", loops" : "")}");
                    DebugLog.Lines(title, "animation info:", d.Animation.Info);
                }
                return d;
            }
            catch (Exception ex)
            {
                DebugLog.Error(title, $"could not load {file} ({clock.ElapsedMilliseconds:N0} ms)", ex);
                throw;
            }
        };

        /// <summary>Double-click a listed file or result to show it in Explorer; elsewhere opens the output folder.</summary>
        private void ToolTextBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (!(sender is TextBox box))
                return;
            string folder = box == MDLToolTextBox ? ModelOutputDirectory(FormatOf(_modelTarget)) : CollisionOutputDirectory(FormatOf(_collisionTarget));
            FileListTools.ShowInExplorer(FileListTools.FileOnClickedLine(box), folder, "MDL / HKX");
        }

        // Handler used in this tab's XAML that lives in MainWindow.
        private void ClearListHandler(object sender, RoutedEventArgs e) => Main.ClearListHandler(sender, e);
    }
}
