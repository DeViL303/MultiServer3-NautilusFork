#nullable disable
using System;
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
    // "EFX / PROBE" tab: particle effects (.EFX, and where scenes place them) and light probes (.PROBE) to JSON / GLB
    // and back (Formats/AtmosEfxConverter.cs, Home/HmEfx.cs, Home/HmProbe.cs, HomeScene.cs).
    public partial class EfxProbeTab : UserControl
    {
        private static MainWindow Main => MainWindow.Instance;

        private static readonly string[] EfxExtensions = AtmosEfxConverter.EfxExtensions;
        private static readonly string[] ProbeExtensions = AtmosEfxConverter.ProbeExtensions;

        private static string EfxOutputDirectory(string format) => Path.Combine(Main._settings.EfxToolDirectory, format);
        private static string ProbeOutputDirectory(string format) => Path.Combine(Main._settings.ProbeToolDirectory, format);

        private string _efxTarget = "EFX";
        private string _probeTarget = "PROBE";

        public EfxProbeTab()
        {
            InitializeComponent();
        }

        // ------------------------------------------------------------------ EFX side

        private void EfxDragDropHandler(object sender, DragEventArgs e)
        {
            if (DropData.HasFiles(e.Data))
                FileListTools.AddFilesOrObjects(DropData.GetFiles(e.Data), EfxExtensions, EFXToolTextBox, EFXToolDragAreaText, "EFX Converter", AtmosEfxConverter.AcceptsEfx);
        }

        private void ClickToBrowseEfxHandler(object sender, MouseButtonEventArgs e) =>
            FileListTools.BrowseForFiles($"Particle effects|{FileListTools.ExtensionFilter(EfxExtensions)}", EfxExtensions, EFXToolTextBox, EFXToolDragAreaText, "EFX Converter", objects: true, accept: AtmosEfxConverter.AcceptsEfx);

        private void EfxTargetRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton rb && rb.Tag is string format)
                _efxTarget = format;
        }

        private async void EfxConvertButton_Click(object sender, RoutedEventArgs e) => await EfxConvertButton_ClickAsync();

        internal async Task EfxConvertButton_ClickAsync(bool besideInput = false)
        {
            string target = _efxTarget;
            var overwrite = Main._settings.FileOverwriteBehavior;
            await ModelToolTab.RunConversion(EFXToolTextBox, EFXToolDragAreaText, EfxExtensions, "EFX Converter", target,
                file => AtmosEfxConverter.ConvertEfx(file, target, besideInput ? ShellRun.OutputFor(file) : EfxOutputDirectory(target), overwrite),
                settings: $"target {target}, output folder {EfxOutputDirectory(target)}",
                describe: AtmosEfxConverter.DescribeEfx);
        }

        private async void EfxInspectButton_Click(object sender, RoutedEventArgs e) =>
            await Inspect(EFXToolTextBox, EFXToolDragAreaText, EfxExtensions, AtmosEfxConverter.DescribeEfx);

        internal void EfxPreviewButton_Click(object sender, RoutedEventArgs e) =>
            ModelToolTab.OpenPreview(EFXToolTextBox, EFXToolDragAreaText, EfxExtensions, "EFX Preview", AtmosEfxConverter.PreviewEfx);

        // ------------------------------------------------------------------ PROBE side

        private void ProbeDragDropHandler(object sender, DragEventArgs e)
        {
            if (DropData.HasFiles(e.Data))
                FileListTools.AddFilesOrObjects(DropData.GetFiles(e.Data), ProbeExtensions, PROBEToolTextBox, PROBEToolDragAreaText, "PROBE Converter", AtmosEfxConverter.AcceptsProbe);
        }

        private void ClickToBrowseProbeHandler(object sender, MouseButtonEventArgs e) =>
            FileListTools.BrowseForFiles($"Light probes|{FileListTools.ExtensionFilter(ProbeExtensions)}", ProbeExtensions, PROBEToolTextBox, PROBEToolDragAreaText, "PROBE Converter", objects: true, accept: AtmosEfxConverter.AcceptsProbe);

        private void ProbeTargetRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton rb && rb.Tag is string format)
                _probeTarget = format;
        }

        private async void ProbeConvertButton_Click(object sender, RoutedEventArgs e) => await ProbeConvertButton_ClickAsync();

        internal async Task ProbeConvertButton_ClickAsync(bool besideInput = false)
        {
            string target = _probeTarget;
            double? scale = ModelToolTab.ScalePercent(ProbeScaleTextBox, PROBEToolDragAreaText);
            if (scale == null) return;
            double scalePercent = scale.Value;
            bool discardLiveLights = false;

            // BORP has no live-light table. Ask once for the whole batch before allowing the
            // explicitly lossy downgrade; other safety checks (sparse grids, PCA count,
            // reserved fields and unknown trailing data) remain enforced by the converter.
            if (string.Equals(target, "BORP", StringComparison.OrdinalIgnoreCase))
            {
                var files = FileListTools.ListedFiles(PROBEToolTextBox, ProbeExtensions);
                var affected = new System.Collections.Generic.List<string>();
                int totalLights = 0;
                foreach (var file in files)
                {
                    try
                    {
                        int lightCount = AtmosEfxConverter.ProbeLiveLightDowngradeCount(file, out string sourceFormat);
                        if (lightCount > 0)
                        {
                            affected.Add($"{Path.GetFileName(file)} ({sourceFormat}): {lightCount:N0} live-light record(s)");
                            totalLights += lightCount;
                        }
                    }
                    catch (Exception ex)
                    {
                        // The normal conversion report will show the detailed per-file error.
                        Main.LogDebugInfo($"PROBE downgrade preflight: {Path.GetFileName(file)}: {ex.Message}");
                    }
                }

                if (affected.Count > 0)
                {
                    const int maxShown = 12;
                    var message = new StringBuilder();
                    message.AppendLine("BORP cannot store editable scene-light records.");
                    message.AppendLine();
                    message.AppendLine($"{totalLights:N0} live-light record(s) in {affected.Count:N0} file(s) will be removed from the BORP output.");
                    message.AppendLine();
                    message.AppendLine("The baked lighting grid, cluster coefficients and supported per-sample flags will be retained. The live lights (their type, position, colour, direction and other settings) will NOT be saved in the BORP file. This may change the result if your tools or game use those editable light records separately from the baked volume.");
                    message.AppendLine();
                    message.AppendLine("This cannot be undone from the BORP file alone. Keep the original PR file, or choose No and export its lights to JSON first.");
                    message.AppendLine();
                    message.AppendLine("Files affected:");
                    foreach (var item in affected.Take(maxShown)) message.AppendLine("  • " + item);
                    if (affected.Count > maxShown) message.AppendLine($"  … and {affected.Count - maxShown:N0} more file(s)");
                    message.AppendLine();
                    message.Append("Do you want to continue and discard these live-light records?");

                    var answer = MessageBox.Show(message.ToString(), "Confirm lossy PROBE → BORP conversion",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                    if (answer != MessageBoxResult.Yes)
                    {
                        TemporaryMessageHelper.ShowTemporaryMessage(PROBEToolDragAreaText, "BORP conversion cancelled; no files were changed.", 3000);
                        return;
                    }
                    discardLiveLights = true;
                }
            }

            var overwrite = Main._settings.FileOverwriteBehavior;
            await ModelToolTab.RunConversion(PROBEToolTextBox, PROBEToolDragAreaText, ProbeExtensions, "PROBE Converter", target,
                file => AtmosEfxConverter.ConvertProbe(file, target, besideInput ? ShellRun.OutputFor(file) : ProbeOutputDirectory(target), overwrite, discardLiveLights, scalePercent),
                settings: $"target {target}, scale {scalePercent:0.##}%, discard live lights (BORP) {discardLiveLights}, output folder {ProbeOutputDirectory(target)}",
                describe: AtmosEfxConverter.DescribeProbe);
        }

        private async void ProbeInspectButton_Click(object sender, RoutedEventArgs e) =>
            await Inspect(PROBEToolTextBox, PROBEToolDragAreaText, ProbeExtensions, AtmosEfxConverter.DescribeProbe);

        internal void ProbePreviewButton_Click(object sender, RoutedEventArgs e) =>
            ModelToolTab.OpenPreview(PROBEToolTextBox, PROBEToolDragAreaText, ProbeExtensions, "PROBE Preview", AtmosEfxConverter.PreviewProbe);

        // ------------------------------------------------------------------ shared

        private static async Task Inspect(TextBox list, TextBlock dragText, string[] extensions, Func<string, string> describe)
        {
            var files = FileListTools.ListedFiles(list, extensions);
            if (files.Count == 0)
            {
                TemporaryMessageHelper.ShowTemporaryMessage(dragText, "No files listed.", 2000);
                return;
            }
            Main.LogDebugInfo($"EFX / PROBE: Inspecting {files.Count} file(s)");
            string report = await Task.Run(() =>
            {
                var sb = new StringBuilder();
                foreach (var file in files)
                {
                    try { sb.Append(describe(file)); }
                    catch (Exception ex) { sb.AppendLine($"-- ERROR: {Path.GetFileName(file)}: {ex.Message}"); DebugLog.Error("EFX / PROBE Inspect", "inspect " + file, ex); }
                }
                return sb.ToString();
            });
            FileListTools.AppendReport(list, report);
            ModelToolTab.LogInspect("EFX / PROBE Inspect", files, report);
            TemporaryMessageHelper.ShowTemporaryMessage(dragText, $"Inspected {files.Count} file(s)", 3000);
        }

        private void ToolTextBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is TextBox box)
                FileListTools.ShowInExplorer(FileListTools.FileOnClickedLine(box),
                    box == EFXToolTextBox ? EfxOutputDirectory(_efxTarget) : ProbeOutputDirectory(_probeTarget), "EFX / PROBE");
        }

        // Handler used in this tab's XAML that lives in MainWindow.
        private void ClearListHandler(object sender, RoutedEventArgs e) => Main.ClearListHandler(sender, e);
    }
}
