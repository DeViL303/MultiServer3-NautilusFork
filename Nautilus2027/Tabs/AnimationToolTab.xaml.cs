#nullable disable
using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using Nautilus2027.Formats;
using Nautilus2027.Formats.Home;

namespace Nautilus2027
{
    // "ANI / SKN" tab: Home .ANI clips and .SKN skeletons to GLB / FBX, and GLB / FBX back to ANI / SKN
    // (Formats/AnimationConverter.cs, Formats/Home/HmAnimation.cs, HmSkeleton.cs).
    public partial class AnimationToolTab : UserControl
    {
        private static MainWindow Main => MainWindow.Instance;

        private static readonly string[] AnimationExtensions = AnimationConverter.AnimationExtensions;
        private static readonly string[] SkeletonExtensions = AnimationConverter.SkeletonExtensions;

        private static string AnimationOutputDirectory(string format) => Path.Combine(Main._settings.AnimationToolDirectory, format);
        private static string SkeletonOutputDirectory(string format) => Path.Combine(Main._settings.SkeletonToolDirectory, format);

        private string _animationTarget = "ANI";
        private string _skeletonTarget = "SKN";
        private HmAnimation.AniEncoding _animationEncoding = HmAnimation.AniEncoding.Full;

        public AnimationToolTab()
        {
            InitializeComponent();
            AnimationEncodingComboBox.IsEnabled = _animationTarget == "ANI";
            AnimationKeyReductionComboBox.IsEnabled = _animationTarget == "ANI";
            _animationEncoding = EncodingFromTag((AnimationEncodingComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString());
        }

        // ------------------------------------------------------------------ animation side

        private void AniDragDropHandler(object sender, DragEventArgs e)
        {
            if (DropData.HasFiles(e.Data))
                FileListTools.AddFilesOrObjects(DropData.GetFiles(e.Data), AnimationExtensions, ANIToolTextBox, ANIToolDragAreaText, "Animation Converter");
        }

        private void ClickToBrowseAniHandler(object sender, MouseButtonEventArgs e) =>
            FileListTools.BrowseForFiles($"Animation files|{FileListTools.ExtensionFilter(AnimationExtensions)}", AnimationExtensions, ANIToolTextBox, ANIToolDragAreaText, "Animation Converter", objects: true);

        private void AnimationTargetRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton rb && rb.Tag is string format)
            {
                _animationTarget = format;
                if (AnimationEncodingComboBox != null) AnimationEncodingComboBox.IsEnabled = format == "ANI";
                if (AnimationKeyReductionComboBox != null) AnimationKeyReductionComboBox.IsEnabled = format == "ANI";
            }
        }

        private void AnimationEncoding_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (sender is ComboBox combo && combo.SelectedItem is ComboBoxItem item)
                _animationEncoding = EncodingFromTag(item.Tag?.ToString());
        }

        private static HmAnimation.AniEncoding EncodingFromTag(string tag) =>
            tag == "PACKED" ? HmAnimation.AniEncoding.Packed : tag == "HALF" ? HmAnimation.AniEncoding.Half : HmAnimation.AniEncoding.Full;

        private int SelectedKeyReduction =>
            int.TryParse((AnimationKeyReductionComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out int level) ? level : 0;

        private async void AnimationConvertButton_Click(object sender, RoutedEventArgs e) => await AnimationConvertButton_ClickAsync();

        internal async Task AnimationConvertButton_ClickAsync(bool besideInput = false)
        {
            string target = _animationTarget;
            var overwrite = Main._settings.FileOverwriteBehavior;
            var encoding = _animationEncoding;
            int keyReduction = SelectedKeyReduction;
            double? scale = ModelToolTab.ScalePercent(AnimationScaleTextBox, ANIToolDragAreaText);
            if (scale == null) return;
            double scalePercent = scale.Value;
            double? speed = ModelToolTab.SpeedPercent(AnimationSpeedTextBox, ANIToolDragAreaText, Nautilus2027.Formats.Home.HmScale.MinSpeedPercent, Nautilus2027.Formats.Home.HmScale.MaxSpeedPercent);
            if (speed == null) return;
            double speedPercent = speed.Value;
            await ModelToolTab.RunConversion(ANIToolTextBox, ANIToolDragAreaText, AnimationExtensions, "Animation Converter", target,
                file => AnimationConverter.ConvertAnimation(file, target, besideInput ? ShellRun.OutputFor(file) : AnimationOutputDirectory(target), overwrite, 0, false, encoding, keyReduction, scalePercent, speedPercent),
                settings: $"target {target}, encoding {encoding}, key reduction {keyReduction}, scale {scalePercent:0.##}%, speed {speedPercent:0.##}%, output folder {AnimationOutputDirectory(target)}",
                describe: Describe);
        }

        private async void AnimationInspectButton_Click(object sender, RoutedEventArgs e) =>
            await Inspect(ANIToolTextBox, ANIToolDragAreaText, AnimationExtensions);

        internal void AnimationPreviewButton_Click(object sender, RoutedEventArgs e) =>
            ModelToolTab.OpenPreview(ANIToolTextBox, ANIToolDragAreaText, AnimationExtensions, "Animation Preview", AnimationPreview.ForAnimation);

        // ------------------------------------------------------------------ skeleton side

        private void SknDragDropHandler(object sender, DragEventArgs e)
        {
            if (DropData.HasFiles(e.Data))
                FileListTools.AddFilesOrObjects(DropData.GetFiles(e.Data), SkeletonExtensions, SKNToolTextBox, SKNToolDragAreaText, "Skeleton Converter");
        }

        private void ClickToBrowseSknHandler(object sender, MouseButtonEventArgs e) =>
            FileListTools.BrowseForFiles($"Skeleton files|{FileListTools.ExtensionFilter(SkeletonExtensions)}", SkeletonExtensions, SKNToolTextBox, SKNToolDragAreaText, "Skeleton Converter", objects: true);

        private void SkeletonTargetRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton rb && rb.Tag is string format)
            {
                _skeletonTarget = format;
            }
        }

        private async void SkeletonConvertButton_Click(object sender, RoutedEventArgs e) => await SkeletonConvertButton_ClickAsync();

        internal async Task SkeletonConvertButton_ClickAsync(bool besideInput = false)
        {
            // SKN, SKN (legacy face) and SKN (extended face) are three radio buttons: the format is SKN for all three
            string target = _skeletonTarget.StartsWith("SKN", StringComparison.Ordinal) ? "SKN" : _skeletonTarget;
            string rigProfile = _skeletonTarget == "SKN_LEGACY" ? HmSkeletonProfiles.LegacyFace : _skeletonTarget == "SKN_EXTENDED" ? HmSkeletonProfiles.ExtendedFace : HmSkeletonProfiles.Preserve;
            double? scale = ModelToolTab.ScalePercent(SkeletonScaleTextBox, SKNToolDragAreaText);
            if (scale == null) return;
            double scalePercent = scale.Value;
            var overwrite = Main._settings.FileOverwriteBehavior;
            await ModelToolTab.RunConversion(SKNToolTextBox, SKNToolDragAreaText, SkeletonExtensions, "Skeleton Converter", target,
                file => AnimationConverter.ConvertSkeleton(file, target, besideInput ? ShellRun.OutputFor(file) : SkeletonOutputDirectory(target), overwrite, 0, rigProfile, scalePercent),
                file => AnimationConverter.SkeletonProfileConfirmationMessage(file, target, rigProfile),
                settings: $"target {target}, face rig {rigProfile}, scale {scalePercent:0.##}%, output folder {SkeletonOutputDirectory(target)}",
                describe: Describe);
        }

        private async void SkeletonInspectButton_Click(object sender, RoutedEventArgs e) =>
            await Inspect(SKNToolTextBox, SKNToolDragAreaText, SkeletonExtensions);

        internal void SkeletonPreviewButton_Click(object sender, RoutedEventArgs e) =>
            ModelToolTab.OpenPreview(SKNToolTextBox, SKNToolDragAreaText, SkeletonExtensions, "Skeleton Preview", AnimationPreview.ForSkeleton);

        // ------------------------------------------------------------------ shared

        private static async Task Inspect(TextBox list, TextBlock dragText, string[] extensions)
        {
            var files = FileListTools.ListedFiles(list, extensions);
            if (files.Count == 0)
            {
                TemporaryMessageHelper.ShowTemporaryMessage(dragText, "No files listed.", 2000);
                return;
            }

            Main.LogDebugInfo($"ANI / SKN: Inspecting {files.Count} file(s)");
            string report = await Task.Run(() =>
            {
                var sb = new StringBuilder();
                foreach (var file in files)
                {
                    try
                    {
                        sb.Append(Describe(file));
                    }
                    catch (Exception ex)
                    {
                        sb.AppendLine($"-- ERROR: {Path.GetFileName(file)}: {ex.Message}"); DebugLog.Error("ANI / SKN Inspect", "inspect " + file, ex);
                    }
                }
                return sb.ToString();
            });

            FileListTools.AppendReport(list, report);
            ModelToolTab.LogInspect("ANI / SKN Inspect", files, report);
            TemporaryMessageHelper.ShowTemporaryMessage(dragText, $"Inspected {files.Count} file(s)", 3000);
        }

        private static string Describe(string path) => AnimationConverter.Describe(path);

        private void ToolTextBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is TextBox box)
                FileListTools.ShowInExplorer(FileListTools.FileOnClickedLine(box),
                    box == ANIToolTextBox ? AnimationOutputDirectory(_animationTarget) : SkeletonOutputDirectory(_skeletonTarget.StartsWith("SKN", StringComparison.Ordinal) ? "SKN" : _skeletonTarget), "ANI / SKN");
        }

        // Handler used in this tab's XAML that lives in MainWindow.
        private void ClearListHandler(object sender, RoutedEventArgs e) => Main.ClearListHandler(sender, e);
    }
}
