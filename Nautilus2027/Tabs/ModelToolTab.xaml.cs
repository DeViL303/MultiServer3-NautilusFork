#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Nautilus2027.Formats;
using Ookii.Dialogs.Wpf;

namespace Nautilus2027
{
    // "MDL / HKX" tab: convert models, convert collisions, and turn models into collisions.
    public partial class ModelToolTab : UserControl
    {
        private static MainWindow Main => MainWindow.Instance;

        internal static string OutputRoot => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Output");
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

        internal async Task ModelConvertButton_ClickAsync(bool besideInput = false)
        {
            string target = FormatOf(_modelTarget);
            int maxTextureSize = SelectedMaxTextureSize ?? 0;
            ushort modelVersion = _modelTarget == "MDL_MR04" ? ModelConverter.LegacyMr04Version : SelectedModelVersion;
            double? scale = ScalePercent(ModelScaleTextBox, MDLToolDragAreaText);
            if (scale == null) return;
            double scalePercent = scale.Value;
            var overwrite = Main._settings.FileOverwriteBehavior;
            await RunConversion(MDLToolTextBox, MDLToolDragAreaText, ModelConverter.ModelExtensions, "Model Converter", target,
                file => ModelConverter.ConvertModel(file, target, besideInput ? ShellRun.OutputFor(file) : ModelOutputDirectory(target), overwrite, maxTextureSize, modelVersion, scalePercent),
                settings: $"target {_modelTarget} ({target}), HM version 0x{modelVersion:x4}, max texture size {(maxTextureSize > 0 ? maxTextureSize.ToString() : "as is")}, scale {scalePercent:0.##}%, output folder {ModelOutputDirectory(target)}",
                describe: ModelConverter.Describe);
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
        internal static async Task RunConversion(TextBox list, TextBlock dragText, string[] extensions, string toolName, string target,
            Func<string, ModelConverter.Result> convert, Func<string, string> confirmationMessage = null, string settings = null, Func<string, string> describe = null)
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
                            sb.AppendLine($"-- SKIPPED: {name} output already exists - See settings to change");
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
