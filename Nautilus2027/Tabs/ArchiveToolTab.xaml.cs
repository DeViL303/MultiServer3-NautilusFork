using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Threading;
using Ookii.Dialogs.Wpf;
using System.Collections.Concurrent;
using HomeTools.AFS;
using HomeTools.BARFramework;
using HomeTools.UnBAR;
using System.IO.Compression;
using System.Data;
using System.Buffers;
using HomeTools.Crypto;

namespace Nautilus2027
{
    // "BAR / SDAT / SHARC" tab.
    public partial class ArchiveToolTab : UserControl
    {
        private static MainWindow Main => MainWindow.Instance;

        public ArchiveToolTab()
        {
            InitializeComponent();
        }

        // The archive timestamp box: up to 8 hex digits, FFFFFFFF when empty or not valid hex.
        /// <summary>Set by right-click jobs (Shell\ShellJobs.cs): this timestamp for every archive, ignoring the Timestamp field and any timestamp.txt.</summary>
        internal int? ForcedTimestamp;

        private int ArchiveCreatorTimestamp()
        {
            if (ForcedTimestamp.HasValue) return ForcedTimestamp.Value;
            string t = (ArchiveCreatorTimestampTextBox.Text ?? "").Trim();
            if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) t = t.Substring(2);
            if (t.Length > 0 && t.Length <= 8 && uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out uint v))
                return unchecked((int)v);
            Main.LogDebugInfo($"Archive Creator: timestamp '{ArchiveCreatorTimestampTextBox.Text}' isn't 1-8 hex digits, using FFFFFFFF");
            return -1;
        }

        // Fill this tab's controls from the saved settings (called once at startup).
        internal void ApplySettings(AppSettings settings)
        {
            switch (settings.ArchiveTypeSettingRem)
            {
                case ArchiveTypeSetting.BAR:
                    RadioButtonArchiveCreatorBAR.IsChecked = true;
                    break;
                case ArchiveTypeSetting.BAR_S:
                    RadioButtonArchiveCreatorBAR_S.IsChecked = true;
                    break;
                case ArchiveTypeSetting.SDAT:
                    RadioButtonArchiveCreatorSDAT.IsChecked = true;
                    break;
                case ArchiveTypeSetting.SDAT_SHARC:
                    RadioButtonArchiveCreatorSDAT_SHARC.IsChecked = true;
                    break;
                case ArchiveTypeSetting.CORE_SHARC:
                    RadioButtonArchiveCreatorCORE_SHARC.IsChecked = true;
                    break;
                // Added setting for creating config sharcs
                case ArchiveTypeSetting.CONFIG_SHARC:
                    RadioButtonArchiveCreatorCONFIG_SHARC.IsChecked = true;
                    break;

            };
            ShowSdatVersionForType();
            sdatVersionLoaded = true;
            switch (settings.ArchiveMapperSettingRem)
            {
                case ArchiveMapperSetting.NORM:
                    CheckBoxArchiveMapperFAST.IsChecked = false;

                    break;
                case ArchiveMapperSetting.FAST:
                    CheckBoxArchiveMapperFAST.IsChecked = true;
                    break;
                case ArchiveMapperSetting.EXP:
                    CheckBoxArchiveMapperEXP.IsChecked = true;
                    break;

            };
        }

        private static SemaphoreSlim semaphore = new SemaphoreSlim(1, 1);

        private static Dictionary<string, string> hashToPath = new Dictionary<string, string>();
        private static bool isHelperLoaded = false;
        internal void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // Defaults, before the remembered choices (Shared\UiStateStore.cs) are put back over them
            CheckBoxArchiveCreatorRenameCDN.IsChecked = true;
            CheckBoxArchiveMapperDeleteFilestxt.IsChecked = true;
        }

        private void RadioButtonArchiveCreatorBAR_Checked(object sender, RoutedEventArgs e)
        {
            if (Main._settings != null)
            {
                Main._settings.ArchiveTypeSettingRem = ArchiveTypeSetting.BAR;
                SettingsManager.SaveSettings(Main._settings);
                ShowSdatVersionForType();
               
            }
        }

        private void RadioButtonArchiveCreatorBAR_S_Checked(object sender, RoutedEventArgs e)
        {
            if (Main._settings != null)
            {
                Main._settings.ArchiveTypeSettingRem = ArchiveTypeSetting.BAR_S;
                SettingsManager.SaveSettings(Main._settings);
                ShowSdatVersionForType();
                
            }
        }

        private void RadioButtonArchiveCreatorSDAT_Checked(object sender, RoutedEventArgs e)
        {
            if (Main._settings != null)
            {
                Main._settings.ArchiveTypeSettingRem = ArchiveTypeSetting.SDAT;
                SettingsManager.SaveSettings(Main._settings);
                ShowSdatVersionForType();
               
            }
        }

        private void RadioButtonArchiveCreatorSDAT_SHARC_Checked(object sender, RoutedEventArgs e)
        {
            if (Main._settings != null)
            {
                Main._settings.ArchiveTypeSettingRem = ArchiveTypeSetting.SDAT_SHARC;
                SettingsManager.SaveSettings(Main._settings);
                ShowSdatVersionForType();
                
            }
        }

        private void RadioButtonArchiveCreatorCORE_SHARC_Checked(object sender, RoutedEventArgs e)
        {
            if (Main._settings != null)
            {
                Main._settings.ArchiveTypeSettingRem = ArchiveTypeSetting.CORE_SHARC;
                SettingsManager.SaveSettings(Main._settings);
                ShowSdatVersionForType();
                
            }
        }

        private void RadioButtonArchiveCreatorCONFIG_SHARC_Checked(object sender, RoutedEventArgs e)
        {
            if (Main._settings != null)
            {
                Main._settings.ArchiveTypeSettingRem = ArchiveTypeSetting.CONFIG_SHARC;
                SettingsManager.SaveSettings(Main._settings);
                ShowSdatVersionForType();
               
            }
        }



        // The SDAT version picked next to the timestamp: 4 (4.0.0), 3 (3.3.0) or 2 (2.4.0).
        private int ArchiveCreatorSdatVersion()
        {
            if (ArchiveCreatorSdatVersionComboBox.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int v))
                return v;
            return SdatSharcSelected() ? 4 : 2;
        }

        private bool sdatVersionLoaded;

        private bool SdatSharcSelected() => RadioButtonArchiveCreatorSDAT_SHARC?.IsChecked == true; // null while the window is still being built

        // Shows the remembered version for the selected type: SDAT (default 2.4.0) or SDAT SHARC (default 4.0.0).
        // The drop-down is greyed out for the types that make no SDAT.
        private void ShowSdatVersionForType()
        {
            if (ArchiveCreatorSdatVersionComboBox == null)
                return;
            bool sharc = SdatSharcSelected();
            bool sdat = sharc || RadioButtonArchiveCreatorSDAT?.IsChecked == true;
            int v = sharc ? (Main?._settings?.SdatVersionSharc ?? 4) : (Main?._settings?.SdatVersionBar ?? 2);
            if (v != 2 && v != 3 && v != 4)
                v = sharc ? 4 : 2;
            bool wasLoaded = sdatVersionLoaded;
            sdatVersionLoaded = false; // selecting here is not a user choice
            foreach (object o in ArchiveCreatorSdatVersionComboBox.Items)
                if (o is ComboBoxItem item && item.Tag?.ToString() == v.ToString())
                    ArchiveCreatorSdatVersionComboBox.SelectedItem = item;
            sdatVersionLoaded = wasLoaded;
            ArchiveCreatorSdatVersionComboBox.IsEnabled = sdat;
        }

        private void ArchiveCreatorSdatVersion_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!sdatVersionLoaded || Main?._settings == null)
                return;
            if (SdatSharcSelected())
                Main._settings.SdatVersionSharc = ArchiveCreatorSdatVersion();
            else
                Main._settings.SdatVersionBar = ArchiveCreatorSdatVersion();
            SettingsManager.SaveSettings(Main._settings);
        }

        // Makes files.txt (every file in the folder, files.txt itself included, by relative path in name order) and
        // adds the files to the archive. The list is the same whether or not an earlier run left a files.txt in the
        // folder, so recreating an archive from the same files gives the same SHA1. v1.38: files.txt goes into the
        // archive from memory; nothing is written to the folder being packed (a files.txt already there is left alone).
        //
        // Data order: for each object in the folder (a RESOURCES.XML), the files the game reads when the object loads
        // go first, back to back, in the order it reads them: OBJECT.XML, RESOURCES.XML, LOCALISATION.XML, then every
        // resource in RESOURCES.XML that is not deferred (deferred_loading not 1, true or yes), in document order.
        // Everything else follows in name order. The PS3 then reads an object's start-up files in one pass instead of
        // seeking all over the archive for each one (a rig reads ~160 files spread over ~30 MB). The archive's table
        // is sorted by name hash on its own, so lookups are unchanged; only where the data sits changes. A folder
        // with no RESOURCES.XML, or one that does not parse, is packed in plain name order as before.
        private void AddFilesInLoadOrder(BARArchive bararchive, string root, int i)
        {
            string filesTxt = Path.GetFullPath(Path.Combine(root, "files.txt"));
            List<string> relPaths = Directory.GetFiles(root, "*.*", SearchOption.AllDirectories)
                .Where(f => !string.Equals(Path.GetFullPath(f), filesTxt, StringComparison.OrdinalIgnoreCase))
                .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
                .Append("files.txt")
                .OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r, StringComparer.Ordinal)
                .ToList();

            var listText = new System.Text.StringBuilder();
            foreach (string rel in relPaths)
                listText.Append($"file=\"{rel}\"").Append(Environment.NewLine);   // as StreamWriter.WriteLine wrote it
            byte[] filesTxtBytes = new System.Text.UTF8Encoding(false).GetBytes(listText.ToString());
            Main.LogDebugInfo($"Archive Creation: Processing item {i + 1}: files.txt lists {relPaths.Count} file paths");

            // Start-up files first (see above), then the rest in name order.
            Dictionary<string, string> byUpper = new(StringComparer.Ordinal);
            foreach (string rel in relPaths)
                byUpper.TryAdd(rel.ToUpperInvariant(), rel);
            List<string> order = new();
            HashSet<string> placed = new(StringComparer.OrdinalIgnoreCase);
            void Place(string rel)
            {
                if (byUpper.TryGetValue(rel.Replace('\\', '/').ToUpperInvariant(), out string? found) && placed.Add(found))
                    order.Add(found);
            }
            foreach (string resources in relPaths.Where(r => string.Equals(Path.GetFileName(r), "RESOURCES.XML", StringComparison.OrdinalIgnoreCase)))
            {
                string dir = resources.Contains('/') ? resources[..(resources.LastIndexOf('/') + 1)] : string.Empty;
                List<string> startup = new();
                try
                {
                    System.Xml.Linq.XDocument doc = System.Xml.Linq.XDocument.Load(Path.Combine(root, resources.Replace('/', Path.DirectorySeparatorChar)));
                    foreach (System.Xml.Linq.XElement el in doc.Descendants())
                    {
                        string? file = el.Attribute("file")?.Value;
                        if (string.IsNullOrWhiteSpace(file))
                            continue;
                        string deferred = (el.Attribute("deferred_loading")?.Value ?? string.Empty).Trim();
                        if (deferred == "1" || deferred.Equals("true", StringComparison.OrdinalIgnoreCase) || deferred.Equals("yes", StringComparison.OrdinalIgnoreCase))
                            continue;
                        startup.Add(dir + file.Trim().TrimStart('/', '\\'));
                    }
                }
                catch (Exception ex)
                {
                    Main.LogDebugInfo($"Archive Creation: Processing item {i + 1}: {resources} could not be read ({ex.Message}), its files stay in name order.");
                    continue;
                }
                int before = order.Count;
                Place(dir + "OBJECT.XML");
                Place(resources);
                Place(dir + "LOCALISATION.XML");
                foreach (string rel in startup)
                    Place(rel);
                Main.LogDebugInfo($"Archive Creation: Processing item {i + 1}: {order.Count - before} start-up files of {resources} placed first.");
            }
            foreach (string rel in relPaths)
                Place(rel);

            foreach (string rel in order)
            {
                string fullPath = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                if (string.Equals(Path.GetFullPath(fullPath), filesTxt, StringComparison.OrdinalIgnoreCase))
                {
                    using (var list = new MemoryStream(filesTxtBytes))
                        bararchive.AddFile(fullPath, list, BARAddFileOptions.Default);
                }
                else bararchive.AddFile(fullPath);
                Main.LogDebugInfo($"Archive Creation: Processing item {i + 1}: Added file to archive: {fullPath}");
            }
        }

        // TAB 1: Logic for Archive Creation

        private async void ArchiveCreatorExecuteButtonClick(object sender, RoutedEventArgs e)
        {
            Main.LogDebugInfo("Archive Creation: Process Initiated");
            TemporaryMessageHelper.ShowTemporaryMessage(ArchiveCreatorDragAreaText, "Processing....", 1000000);

            // Check and create output directory if it doesn't exist
            if (!Directory.Exists(Main._settings.BarSdatSharcOutputDirectory))
            {
                Directory.CreateDirectory(Main._settings.BarSdatSharcOutputDirectory);
                Main.LogDebugInfo($"Archive Creation: Output directory created at {Main._settings.BarSdatSharcOutputDirectory}");
            }

            string itemsToArchive = string.Join(Environment.NewLine, LogBox.TakeLines(ArchiveCreatorTextBox));   // the list moves into memory; the box shows the log
            if (!string.IsNullOrWhiteSpace(itemsToArchive))
            {
                string[] itemsPaths = itemsToArchive.Split(new string[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);

                Main.LogDebugInfo($"Archive Creation: Starting creation for {itemsPaths.Length} items");
                bool archiveCreationSuccess = await CreateArchiveAsync(itemsPaths, Main._settings.ArchiveTypeSettingRem);

                string message = archiveCreationSuccess ? "Success: Archives Created" : "Archive Creation Failed";
                TemporaryMessageHelper.ShowTemporaryMessage(ArchiveCreatorDragAreaText, message, 2000);

                Main.LogDebugInfo($"Archive Creation: Result - {message}");
            }
            else
            {
                Main.LogDebugInfo("Archive Creation: Aborted - No items listed for Archive Creation.");
                TemporaryMessageHelper.ShowTemporaryMessage(ArchiveCreatorDragAreaText, "No items listed for Archive Creation.", 2000);
            }
        }



        private void ArchiveCreatorDragDropHandler(object sender, DragEventArgs e)
        {
            Main.LogDebugInfo("Archive Creation: Drag and Drop Initiated");
            TemporaryMessageHelper.ShowTemporaryMessage(ArchiveCreatorDragAreaText, "Processing....", 1000000);

            if (DropData.HasFiles(e.Data))
            {
                string[] droppedItems = DropData.GetFiles(e.Data);
                List<string> itemsToAdd = new List<string>();

                foreach (var item in droppedItems)
                {
                    Main.LogDebugInfo($"Processing item: {item}");

                    if (Directory.Exists(item))
                    {
                        string itemWithTrailingSlash = item.EndsWith(Path.DirectorySeparatorChar.ToString()) ? item : item + Path.DirectorySeparatorChar;
                        itemsToAdd.Add(itemWithTrailingSlash);
                        Main.LogDebugInfo($"Directory added with trailing slash: {itemWithTrailingSlash}");
                    }
                    else if (File.Exists(item) && Path.GetExtension(item).ToLowerInvariant() == ".zip")
                    {
                        itemsToAdd.Add(item);
                        Main.LogDebugInfo($"ZIP file added: {item}");
                    }
                }

                if (itemsToAdd.Count > 0)
                {
                    Dispatcher.Invoke(() =>
                    {
                        var existingItemsSet = new HashSet<string>(ArchiveCreatorTextBox.Text.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries));
                        int initialCount = existingItemsSet.Count;

                        existingItemsSet.UnionWith(itemsToAdd);
                        int newItemsCount = existingItemsSet.Count - initialCount;
                        int duplicatesCount = itemsToAdd.Count - newItemsCount;

                        ArchiveCreatorTextBox.Text = string.Join(Environment.NewLine, existingItemsSet);

                        string message = $"{newItemsCount} item(s) added";
                        if (duplicatesCount > 0)
                        {
                            message += $", {duplicatesCount} duplicate(s) filtered";
                        }
                        TemporaryMessageHelper.ShowTemporaryMessage(ArchiveCreatorDragAreaText, message, 2000);

                        Main.LogDebugInfo($"Archive Creation: {newItemsCount} items added, {duplicatesCount} duplicates filtered from Drag and Drop.");
                    });
                }
                else
                {
                    Main.LogDebugInfo("Archive Creation: Drag and Drop - No valid ZIP files or folders found.");
                    TemporaryMessageHelper.ShowTemporaryMessage(ArchiveCreatorDragAreaText, "No valid ZIP files or folders found.", 2000);
                }
            }
            else
            {
                Main.LogDebugInfo("Archive Creation: Drag and Drop - No Data Present.");
                TemporaryMessageHelper.ShowTemporaryMessage(ArchiveCreatorDragAreaText, "Drag and Drop operation failed - No Data Present.", 2000);
            }
        }



        private async void ClickToBrowseArchiveCreatorHandler(object sender, RoutedEventArgs e)
        {
            Main.LogDebugInfo("Archive Creation: Browsing for files Initiated");

            // Disable the main window to prevent interactions while the dialog is open
            Main.IsEnabled = false;

            var openFileDialog = new VistaOpenFileDialog
            {
                Filter = "ZIP files (*.zip)|*.zip",
                Multiselect = true
            };

            string message = "No items selected.";
            int displayTime = 2000; // Default to 2 seconds for the message display.

            bool? result = openFileDialog.ShowDialog();

            // Await a delay to absorb any unintentional clicks that happen after the dialog closes
            await Task.Delay(10); // 500 ms delay

            // Re-enable the main window after the delay
            Main.IsEnabled = true;

            if (result == true)
            {
                var selectedItems = openFileDialog.FileNames;

                if (selectedItems.Any())
                {
                    Main.LogDebugInfo($"Archive Creation: {selectedItems.Length} items selected via File Browser.");

                    Dispatcher.Invoke(() =>
                    {
                        var existingItemsSet = new HashSet<string>(ArchiveCreatorTextBox.Text.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries));
                        existingItemsSet.UnionWith(selectedItems); // Adds selected zip files, removes duplicates
                        ArchiveCreatorTextBox.Text = string.Join(Environment.NewLine, existingItemsSet);

                        message = $"{selectedItems.Length} items added to the list";
                        displayTime = 1000; // Change display time since items were added
                    });
                }
                else
                {
                    Main.LogDebugInfo("Archive Creation: File Browser - No ZIP files were selected.");
                    message = "No ZIP files selected.";
                }
            }
            else
            {
                Main.LogDebugInfo("Archive Creation: File Browser - Dialog Cancelled.");
            }

            TemporaryMessageHelper.ShowTemporaryMessage(ArchiveCreatorDragAreaText, message, displayTime);
        }



        private void CheckBoxArchiveMapperFAST_Checked(object sender, RoutedEventArgs e)
        {
            if (Main._settings != null)
            {
                Main._settings.ArchiveMapperSettingRem = ArchiveMapperSetting.FAST;
                SettingsManager.SaveSettings(Main._settings);
            }
            // Uncheck the CORE CheckBox if it's checked

            CheckBoxArchiveMapperEXP.IsChecked = false;
        }

        private void CheckBoxArchiveMapperFAST_Unchecked(object sender, RoutedEventArgs e)
        {

            {
                Main._settings.ArchiveMapperSettingRem = ArchiveMapperSetting.NORM;
                SettingsManager.SaveSettings(Main._settings);
            }
        }

        private void CheckBoxArchiveMapperEXP_Checked(object sender, RoutedEventArgs e)
        {
            if (Main._settings != null)
            {
                Main._settings.ArchiveMapperSettingRem = ArchiveMapperSetting.EXP;
                SettingsManager.SaveSettings(Main._settings);
            }
            // Uncheck the SLOW CheckBox if it's checked
            CheckBoxArchiveMapperFAST.IsChecked = false;

        }

        private void CheckBoxArchiveMapperEXP_Unchecked(object sender, RoutedEventArgs e)
        {
            if (Main._settings != null && !CheckBoxArchiveMapperFAST.IsChecked.Value)
            {
                Main._settings.ArchiveMapperSettingRem = ArchiveMapperSetting.NORM;
                SettingsManager.SaveSettings(Main._settings);
            }
        }




        internal async Task<bool> CreateArchiveAsync(string[] itemPaths, ArchiveTypeSetting type)
        {
            // Check if the "Ignore timestamp.txt" checkbox is enabled and delete the timestamp.txt file if it exists
            if (CheckBoxArchiveCreatorDeleteTimestamp.IsChecked == true)
            {
                foreach (string itemPath in itemPaths)
                {
                    string directoryPath = Path.GetDirectoryName(itemPath);
                    if (directoryPath != null)
                    {
                        string timestampFilePath = Path.Combine(directoryPath, "timestamp.txt");
                        if (File.Exists(timestampFilePath))
                        {
                            File.Delete(timestampFilePath);
                            Main.LogDebugInfo($"timestamp.txt file ignored in directory: {directoryPath}");
                            await Dispatcher.InvokeAsync(() =>
                            {
                                LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}timestamp.txt file ignored in directory: {directoryPath}");
                                ArchiveCreatorTextBox.ScrollToEnd();
                            });
                        }
                    }
                }
            }

            // Filter out lines starting with "Archive:" and log the start of the archive creation process
            var validItemPaths = itemPaths.Where(p => !p.Trim().StartsWith("Archive Creator:")).ToArray();
            Main.LogDebugInfo($"Archive Creation: Beginning Archive Creation for {validItemPaths.Length} items with type {type}.");
            await Dispatcher.InvokeAsync(() =>
            {
                LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Beginning Archive Creation for {validItemPaths.Length} items with type {type}.");
                ArchiveCreatorTextBox.ScrollToEnd();
            });

            bool allItemsProcessed = true;
            int i = 0;

            foreach (string itemPath in validItemPaths)
            {
                try
                {
                    Main.LogDebugInfo($"Archive Creation: Processing item {i + 1}: {itemPath}");
                    await Dispatcher.InvokeAsync(() =>
                    {
                        LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Processing item {i + 1}: {itemPath}");
                        ArchiveCreatorTextBox.ScrollToEnd();
                    });

                    if (itemPath.ToLower().EndsWith(".zip"))
                    {
                        string filename = Path.GetFileNameWithoutExtension(itemPath);
                        Main.LogDebugInfo($"Archive Creation: Processing item {i + 1}: Extracting ZIP: {filename}");

                        await Dispatcher.InvokeAsync(() =>
                        {
                            LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Processing item {i + 1}: Extracting ZIP: {filename}");
                            ArchiveCreatorTextBox.ScrollToEnd();
                        });

                        // Combine the temporary folder path with the unique folder name
                        string temppath = Path.Combine(AppTemp.Root, "zip_" + Guid.NewGuid().ToString("N"));   // Nautilus's Temp folder, deleted once packed (v1.38)
                        Main.LogDebugInfo($"Archive Creation: Processing item {i + 1}: Temporary extraction path: {temppath}");

                        await Dispatcher.InvokeAsync(() =>
                        {
                            LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Processing item {i + 1}: Temporary extraction path: {temppath}");
                            ArchiveCreatorTextBox.ScrollToEnd();
                        });

                        UncompressFile(itemPath, temppath);

                        bool sdat = false;
                        BARArchive? bararchive = null;

                        // Declare the fileExtension variable
                        string fileExtension = "";

                        switch (Main._settings.ArchiveTypeSettingRem)
                        {
                            case ArchiveTypeSetting.BAR:
                                bararchive = new BARArchive($"{Main._settings.BarSdatSharcOutputDirectory}/{filename}.BAR", temppath, (int)CdnMode.RETAIL, ArchiveCreatorTimestamp(), false, true);
                                fileExtension = ".BAR"; // Set file extension
                                break;
                            case ArchiveTypeSetting.BAR_S:
                                bararchive = new BARArchive($"{Main._settings.BarSdatSharcOutputDirectory}/{filename}.bar", temppath, (int)CdnMode.RETAIL, ArchiveCreatorTimestamp(), true, true);
                                fileExtension = ".bar"; // Set file extension
                                break;
                            case ArchiveTypeSetting.SDAT:
                                bararchive = new BARArchive($"{Main._settings.BarSdatSharcOutputDirectory}/{filename}.BAR", temppath, (int)CdnMode.RETAIL, ArchiveCreatorTimestamp(), false, true);
                                sdat = true;
                                fileExtension = ".sdat";  // Set file extension
                                break;
                            case ArchiveTypeSetting.CORE_SHARC:
                                bararchive = new BARArchive($"{Main._settings.BarSdatSharcOutputDirectory}/{filename}.SHARC", temppath, (int)CdnMode.RETAIL, ArchiveCreatorTimestamp(), true, true, ToolsImplementation.base64DefaultSharcKey);
                                fileExtension = ".SHARC"; // Set file extension
                                break;
                            case ArchiveTypeSetting.SDAT_SHARC:
                                sdat = true;
                                bararchive = new BARArchive($"{Main._settings.BarSdatSharcOutputDirectory}/{filename}.SHARC", temppath, (int)CdnMode.RETAIL, ArchiveCreatorTimestamp(), true, true, ToolsImplementation.base64CDNKey2);
                                fileExtension = ".sdat"; // Set file extension
                                break;
                            case ArchiveTypeSetting.CONFIG_SHARC:
                                bararchive = new BARArchive($"{Main._settings.BarSdatSharcOutputDirectory}/{filename}.sharc", temppath, (int)CdnMode.RETAIL, ArchiveCreatorTimestamp(), true, true, ToolsImplementation.base64CDNKey2);
                                fileExtension = ".sharc"; // Set file extension
                                break;
                        }

                        if (ForcedTimestamp == null && File.Exists(temppath + "/timestamp.txt"))
                            bararchive.BARHeader.UserData = Convert.ToInt32(File.ReadAllText(temppath + "/timestamp.txt"), 16);

                        bararchive.AllowWhitespaceInFilenames = true;

                        // Each object's start-up files first, then every other file (files.txt included) in name
                        // order, so the same files always give the same archive and SHA1.
                        AddFilesInLoadOrder(bararchive, temppath, i);

                        bararchive.CreateManifest();

                        bararchive.Save();

                        bararchive = null;
                        AppTemp.Delete(temppath);   // the ZIP's extracted copy

                        if (sdat && File.Exists(Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.SHARC"))
                        {
                            Main.LogDebugInfo($"Archive Creation: Starting SDAT encryption for SHARC file: {filename}.SHARC");
                            RunUnBAR.RunEncrypt(Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.SHARC", Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.sdat", ArchiveCreatorSdatVersion());
                            File.Delete(Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.SHARC");
                            Main.LogDebugInfo($"Archive Creation: SDAT encryption completed and original SHARC file deleted for: {filename}.SHARC");
                        }
                        else if (sdat && File.Exists(Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.BAR"))
                        {
                            Main.LogDebugInfo($"Archive Creation: Starting SDAT encryption for BAR file: {filename}.BAR");
                            RunUnBAR.RunEncrypt(Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.BAR", Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.sdat", ArchiveCreatorSdatVersion());
                            File.Delete(Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.BAR");
                            Main.LogDebugInfo($"Archive Creation: SDAT encryption completed and original BAR file deleted for: {filename}.BAR");
                        }

                        // Log to the textbox after creating the archive
                        await Dispatcher.InvokeAsync(() =>
                        {
                            LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Success {filename}{fileExtension} Created.");
                            ArchiveCreatorTextBox.ScrollToEnd();
                        });

                        // Allow UI to process its queue
                        await LogBox.Breathe();   // let the window redraw now and then (was a 50 ms wait per item)
                    }
                    else
                    {
                        string? folderPath = Path.GetDirectoryName(itemPath);
                        string? filename = Path.GetFileName(folderPath);

                        bool sdat = false;
                        BARArchive? bararchive = null;

                        string fileExtension = "";

                        switch (Main._settings.ArchiveTypeSettingRem)
                        {
                            case ArchiveTypeSetting.BAR:
                                bararchive = new BARArchive($"{Main._settings.BarSdatSharcOutputDirectory}/{filename}.BAR", folderPath, (int)CdnMode.RETAIL, ArchiveCreatorTimestamp(), false, true);
                                fileExtension = ".BAR"; // Set the file extension
                                break;
                            case ArchiveTypeSetting.BAR_S:
                                bararchive = new BARArchive($"{Main._settings.BarSdatSharcOutputDirectory}/{filename}.bar", folderPath, (int)CdnMode.RETAIL, ArchiveCreatorTimestamp(), true, true);
                                fileExtension = ".bar"; // Set the file extension
                                break;
                            case ArchiveTypeSetting.SDAT:
                                bararchive = new BARArchive($"{Main._settings.BarSdatSharcOutputDirectory}/{filename}.BAR", folderPath, (int)CdnMode.RETAIL, ArchiveCreatorTimestamp(), false, true);
                                sdat = true;
                                fileExtension = ".sdat"; // Set the file extension
                                break;
                            case ArchiveTypeSetting.CORE_SHARC:
                                bararchive = new BARArchive($"{Main._settings.BarSdatSharcOutputDirectory}/{filename}.SHARC", folderPath, (int)CdnMode.RETAIL, ArchiveCreatorTimestamp(), true, true, ToolsImplementation.base64DefaultSharcKey);
                                fileExtension = ".SHARC"; // Set the file extension
                                break;
                            case ArchiveTypeSetting.SDAT_SHARC:
                                sdat = true;
                                bararchive = new BARArchive($"{Main._settings.BarSdatSharcOutputDirectory}/{filename}.SHARC", folderPath, (int)CdnMode.RETAIL, ArchiveCreatorTimestamp(), true, true, ToolsImplementation.base64CDNKey2);
                                fileExtension = ".sdat"; // Set the file extension
                                break;
                            case ArchiveTypeSetting.CONFIG_SHARC:
                                bararchive = new BARArchive($"{Main._settings.BarSdatSharcOutputDirectory}/{filename}.sharc", folderPath, (int)CdnMode.RETAIL, ArchiveCreatorTimestamp(), true, true, ToolsImplementation.base64CDNKey2);
                                fileExtension = ".sharc"; // Set the file extension
                                break;
                        }

                        if (ForcedTimestamp == null && File.Exists(folderPath + "/timestamp.txt"))
                            bararchive.BARHeader.UserData = Convert.ToInt32(File.ReadAllText(folderPath + "/timestamp.txt"), 16);

                        bararchive.AllowWhitespaceInFilenames = true;

                        // Each object's start-up files first, then every other file (files.txt included) in name
                        // order, so the same files always give the same archive and SHA1.
                        AddFilesInLoadOrder(bararchive, folderPath, i);

                        bararchive.CreateManifest();
                        Main.LogDebugInfo("Archive Creation: Manifest created for archive.");

                        bararchive.Save();

                        bararchive = null;
                        Main.LogDebugInfo($"Archive Creation: New Archive Saved at: {Main._settings.BarSdatSharcOutputDirectory}\\{filename}{fileExtension}.");

                        if (sdat && File.Exists(Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.SHARC"))
                        {
                            RunUnBAR.RunEncrypt(Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.SHARC", Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.sdat", ArchiveCreatorSdatVersion());
                            File.Delete(Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.SHARC");
                            Main.LogDebugInfo($"Archive Creation: SDAT encryption completed and original SHARC file deleted for: {filename}.SHARC");
                        }
                        else if (sdat && File.Exists(Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.BAR"))
                        {
                            RunUnBAR.RunEncrypt(Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.BAR", Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.sdat", ArchiveCreatorSdatVersion());
                            File.Delete(Main._settings.BarSdatSharcOutputDirectory + $"/{filename}.BAR");
                            Main.LogDebugInfo($"Archive Creation: SDAT encryption completed and original BAR file deleted for: {filename}.BAR");
                        }

                        // Log to the textbox after creating the archive
                        await Dispatcher.InvokeAsync(() =>
                        {
                            LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Success {filename}{fileExtension} Created.");
                            ArchiveCreatorTextBox.ScrollToEnd();
                        });

                        // Allow UI to process its queue
                        await LogBox.Breathe();   // let the window redraw now and then (was a 50 ms wait per item)
                    }

                    i++;
                }
                catch (Exception ex)
                {
                    Main.LogDebugInfo($"Archive Creation: Error processing item {i + 1}: {itemPath}, {ex.Message}");
                    await Dispatcher.InvokeAsync(() =>
                    {
                        LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Error processing item {i + 1}: {itemPath}, {ex.Message}");
                        ArchiveCreatorTextBox.ScrollToEnd();
                    });
                    allItemsProcessed = false;
                }
            }

            // Check if renaming is enabled
            if (CheckBoxArchiveCreatorRenameCDN.IsChecked == true &&
                (RadioButtonArchiveCreatorBAR.IsChecked == true || RadioButtonArchiveCreatorSDAT.IsChecked == true || RadioButtonArchiveCreatorSDAT_SHARC.IsChecked == true))
            {
                Main.LogDebugInfo("Rename for CDN is enabled.");

                // Get all files in the output directory
                var outputFiles = Directory.GetFiles(Main._settings.BarSdatSharcOutputDirectory);

                foreach (var outputFilePath in outputFiles)
                {
                    string outputFileName = Path.GetFileName(outputFilePath);
                    Main.LogDebugInfo($"Processing file: {outputFileName}");

                    // Delete .map files found in the root directory
                    if (Path.GetExtension(outputFileName).Equals(".map", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            File.Delete(outputFilePath);
                            Main.LogDebugInfo($"Deleted .map file: {outputFileName}");
                            await Dispatcher.InvokeAsync(() =>

                            {
                                LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Deleted {outputFileName}");
                                ArchiveCreatorTextBox.ScrollToEnd();
                            });
                        }
                        catch (Exception ex)
                        {
                            Main.LogDebugInfo($"Failed to delete .map file: {outputFileName}, {ex.Message}");
                            await Dispatcher.InvokeAsync(() =>
                            {
                                LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Failed to delete {outputFileName}: {ex.Message}");
                                ArchiveCreatorTextBox.ScrollToEnd();
                            });
                        }

                        continue; // Skip further processing for this file
                    }

                    string pattern = @"^[A-F0-9]{8}-[A-F0-9]{8}-[A-F0-9]{8}-[A-F0-9]{8}_T\d{3}\..+$";

                    Main.LogDebugInfo($"Checking if file matches pattern: {pattern}");

                    if (Regex.IsMatch(outputFileName, pattern, RegexOptions.IgnoreCase))
                    {
                        Main.LogDebugInfo($"File matches pattern: {outputFileName}");
                        string newFileName = Regex.Replace(outputFileName, @"(_T\d{3})(\..+)$", "/object$1$2", RegexOptions.IgnoreCase);

                        // Remove '_T000' from the file name if present
                        newFileName = Regex.Replace(newFileName, @"_T000(?=\..+$)", "", RegexOptions.IgnoreCase);

                        string newFilePath = Path.Combine(Main._settings.BarSdatSharcOutputDirectory, "Objects", newFileName);

                        // Ensure the target directory exists
                        Directory.CreateDirectory(Path.GetDirectoryName(newFilePath));

                        // Ensure unique filename
                        int counter = 1;
                        string uniqueFilePath = newFilePath;
                        while (File.Exists(uniqueFilePath))
                        {
                            uniqueFilePath = Path.Combine(Path.GetDirectoryName(newFilePath), $"{Path.GetFileNameWithoutExtension(newFilePath)}({counter}){Path.GetExtension(newFilePath)}");
                            counter++;
                        }

                        // Additional debug check to avoid incorrect naming
                        while (File.Exists(uniqueFilePath))
                        {
                            // Log each step of the filename modification
                            Main.LogDebugInfo($"File exists, generating new filename to avoid conflict: {uniqueFilePath}");

                            uniqueFilePath = Path.Combine(Path.GetDirectoryName(newFilePath), $"{Path.GetFileNameWithoutExtension(newFilePath)}({counter}){Path.GetExtension(newFilePath)}");
                            counter++;
                        }

                        try
                        {
                            File.Move(outputFilePath, uniqueFilePath);
                            Main.LogDebugInfo($"Renamed file: {outputFileName} to {Path.GetFileName(uniqueFilePath)}");
                            await Dispatcher.InvokeAsync(() =>
                            {
                                LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Renamed {outputFileName} to {Path.GetFileName(uniqueFilePath)}");
                                ArchiveCreatorTextBox.ScrollToEnd();
                            });
                        }
                        catch (Exception ex)
                        {
                            Main.LogDebugInfo($"Failed to rename file: {outputFileName} to {Path.GetFileName(uniqueFilePath)}, {ex.Message}");
                            await Dispatcher.InvokeAsync(() =>
                            {
                                LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Failed to rename {outputFileName} to {Path.GetFileName(uniqueFilePath)}: {ex.Message}");
                                ArchiveCreatorTextBox.ScrollToEnd();
                            });
                        }
                    }
                    else
                    {
                        Main.LogDebugInfo($"File does not match pattern: {outputFileName}");

                        // Check for a $ in the filename if it doesn't match the pattern
                        if (outputFileName.Contains("$"))
                        {
                            string newFileName = outputFileName.Replace("$", "\\");

                            string newFilePath = Path.Combine(Main._settings.BarSdatSharcOutputDirectory, "Scenes", newFileName);

                            // Ensure the target directory exists
                            Directory.CreateDirectory(Path.GetDirectoryName(newFilePath));

                            // Ensure unique filename
                            int counter = 1;
                            string uniqueFilePath = newFilePath;
                            while (File.Exists(uniqueFilePath))
                            {
                                uniqueFilePath = Path.Combine(Path.GetDirectoryName(newFilePath), $"{Path.GetFileNameWithoutExtension(newFilePath)}({counter}){Path.GetExtension(newFilePath)}");
                                counter++;
                            }

                            try
                            {
                                File.Move(outputFilePath, uniqueFilePath);
                                Main.LogDebugInfo($"Moved file: {outputFileName} to {Path.GetFileName(uniqueFilePath)}");
                                await Dispatcher.InvokeAsync(() =>
                                {
                                    LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Moved {outputFileName} to {Path.GetFileName(uniqueFilePath)}");
                                    ArchiveCreatorTextBox.ScrollToEnd();
                                });
                            }
                            catch (Exception ex)
                            {
                                Main.LogDebugInfo($"Failed to move file: {outputFileName} to {Path.GetFileName(uniqueFilePath)}, {ex.Message}");
                                await Dispatcher.InvokeAsync(() =>
                                {
                                    LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Failed to move {outputFileName} to {Path.GetFileName(uniqueFilePath)}: {ex.Message}");
                                    ArchiveCreatorTextBox.ScrollToEnd();
                                });
                            }
                        }
                    }
                }
            }

            if (CheckBoxArchiveCreatorRenameLocal.IsChecked == true &&
                (RadioButtonArchiveCreatorBAR.IsChecked == true || RadioButtonArchiveCreatorCORE_SHARC.IsChecked == true))
            {
                var outputFiles = Directory.GetFiles(Main._settings.BarSdatSharcOutputDirectory);

                foreach (var outputFilePath in outputFiles)
                {
                    string outputFileName = Path.GetFileName(outputFilePath);

                    // Delete .map files found in the root directory
                    if (Path.GetExtension(outputFileName).Equals(".map", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            File.Delete(outputFilePath);
                            Main.LogDebugInfo($"Archive Creation: Deleted {outputFileName}");
                            await Dispatcher.InvokeAsync(() =>
                            {
                                LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Deleted {outputFileName}");
                                ArchiveCreatorTextBox.ScrollToEnd();
                            });
                        }
                        catch (Exception ex)
                        {
                            Main.LogDebugInfo($"Archive Creation: Failed to delete {outputFileName}: {ex.Message}");
                            await Dispatcher.InvokeAsync(() =>
                            {
                                LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Failed to delete {outputFileName}: {ex.Message}");
                                ArchiveCreatorTextBox.ScrollToEnd();
                            });
                        }

                        continue; // Skip further processing for this file
                    }

                    string pattern = @"^[A-F0-9]{8}-[A-F0-9]{8}-[A-F0-9]{8}-[A-F0-9]{8}_T\d{3}\..+$";

                    if (Regex.IsMatch(outputFileName, pattern, RegexOptions.IgnoreCase))
                    {
                        string uuid = Regex.Match(outputFileName, @"^[A-F0-9]{8}-[A-F0-9]{8}-[A-F0-9]{8}-[A-F0-9]{8}").Value;

                        // Create the new folder path with the parent OBJECTS folder
                        string newFolder = Path.Combine(Main._settings.BarSdatSharcOutputDirectory, "OBJECTS", uuid);

                        // Ensure the target directory exists
                        Directory.CreateDirectory(newFolder);

                        // Define the new file path
                        string newFilePath = Path.Combine(newFolder, $"{uuid}{Path.GetExtension(outputFileName)}");

                        // Ensure unique filename
                        int counter = 1;
                        string uniqueFilePath = newFilePath;
                        while (File.Exists(uniqueFilePath))
                        {
                            uniqueFilePath = Path.Combine(newFolder, $"{uuid}({counter}){Path.GetExtension(outputFileName)}");
                            counter++;
                        }

                        try
                        {
                            File.Move(outputFilePath, uniqueFilePath);
                            Main.LogDebugInfo($"Archive Creation: Renamed {outputFileName} to {Path.GetFileName(uniqueFilePath)}");
                            await Dispatcher.InvokeAsync(() =>
                            {
                                LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Renamed {outputFileName} to {Path.GetFileName(uniqueFilePath)}");
                                ArchiveCreatorTextBox.ScrollToEnd();
                            });
                        }
                        catch (Exception ex)
                        {
                            Main.LogDebugInfo($"Archive Creation: Failed to rename {outputFileName} to {Path.GetFileName(uniqueFilePath)}: {ex.Message}");
                            await Dispatcher.InvokeAsync(() =>
                            {
                                LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Failed to rename {outputFileName} to {Path.GetFileName(uniqueFilePath)}: {ex.Message}");
                                ArchiveCreatorTextBox.ScrollToEnd();
                            });
                        }
                    }
                }
            }

            // Log the completion and result of the archive creation process
            Main.LogDebugInfo("Archive Creation: Process Success");
            await Dispatcher.InvokeAsync(() =>
            {
                LogBox.Append(ArchiveCreatorTextBox, $"{Environment.NewLine}Archive Creator: Process Success\nArchive Creator: Double click here to open the output folder");
                ArchiveCreatorTextBox.ScrollToEnd();
            });

            return allItemsProcessed;
        }



        // TAB 1: Logic for Unpacking Archives

        private async void ArchiveUnpackerExecuteButtonClick(object sender, RoutedEventArgs e) => await ArchiveUnpackerExecuteButtonClickAsync();

        internal async Task ArchiveUnpackerExecuteButtonClickAsync()
        {
            Main.LogDebugInfo("Archive Unpacker: Process Initiated");
            TemporaryMessageHelper.ShowTemporaryMessage(ArchiveUnpackerDragAreaText, "Processing....", 2000);

            Directory.CreateDirectory(Main._settings.MappedOutputDirectory);
            Main.LogDebugInfo($"Archive Unpacker: Output directory created at {Main._settings.MappedOutputDirectory}");

            string filesToUnpack = string.Join(Environment.NewLine, LogBox.TakeLines(ArchiveUnpackerTextBox));   // the list moves into memory; the box shows the log
            if (!string.IsNullOrWhiteSpace(filesToUnpack))
            {
                string[] filePaths = filesToUnpack.Split(new string[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);

                Main.LogDebugInfo($"Archive Unpacker: Starting unpacking for {filePaths.Length} files");
                bool unpackingSuccess = await UnpackFilesAsync(filePaths);

                string message = unpackingSuccess ? $"Success: {filePaths.Length} Files Extracted" : "Extracting Failed";
                TemporaryMessageHelper.ShowTemporaryMessage(ArchiveUnpackerDragAreaText, message, 2000);

                Main.LogDebugInfo($"Archive Unpacker: Result - {message}");

                // Archives found inside what was just unpacked and mapped (object SHARCs inside CORE_OBJECTS.SHARC, BARs inside
                // a scene...): once the whole operation is done, offer to unpack and map them too, each round as its own
                // operation, exactly as if they had been dragged in. Asked again for archives inside those, and so on.
                var handled = new HashSet<string>(filePaths.Select(f => Path.GetFullPath(f.Trim())), StringComparer.OrdinalIgnoreCase);
                int round = 1;
                string innerTemp = null;
                string InnerTemp() => innerTemp ??= AppTemp.NewFolder("inner");
                try
                {
                while (unpackingSuccess)
                {
                    var inner = FindInnerArchives(_lastMappedFolders, InnerTemp).Where(f => handled.Add(Path.GetFullPath(f))).ToList();
                    if (inner.Count == 0) break;
                    Main.LogDebugInfo($"Archive Unpacker: {inner.Count} inner archive(s) found after round {round}");
                    var shown = inner.Take(12).Select(f => "  " + Path.GetFileName(f)).ToList();
                    if (inner.Count > shown.Count) shown.Add($"  ... and {inner.Count - shown.Count} more");
                    var answer = ShellHost.IsWorker ? MessageBoxResult.Yes : !AskInnerArchives ? MessageBoxResult.No : MessageBox.Show(Main,
                        $"Mapping is complete. The archive(s) just unpacked contain {inner.Count} inner archive(s):{Environment.NewLine}{Environment.NewLine}" +
                        string.Join(Environment.NewLine, shown) + Environment.NewLine + Environment.NewLine +
                        "Extract them too? Each one is handled as its own archive, as if you had dragged it in.",
                        "Archive Extractor – Inner archives found", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
                    if (answer != MessageBoxResult.Yes)
                    {
                        Main.LogDebugInfo("Archive Unpacker: Inner archives left as they are (user chose No)");
                        await Dispatcher.InvokeAsync(() => LogBox.Append(ArchiveUnpackerTextBox, $"{Environment.NewLine}Archive Unpacker: {inner.Count} inner archive(s) left unmapped."));
                        break;
                    }
                    round++;
                    await Dispatcher.InvokeAsync(() =>
                    {
                        LogBox.Append(ArchiveUnpackerTextBox, $"{Environment.NewLine}Archive Unpacker: Inner archives (round {round}): unpacking and mapping {inner.Count} archive(s)");
                        foreach (var f in inner) LogBox.Append(ArchiveUnpackerTextBox, $"{Environment.NewLine}{f}");
                        ArchiveUnpackerTextBox.ScrollToEnd();
                    });
                    TemporaryMessageHelper.ShowTemporaryMessage(ArchiveUnpackerDragAreaText, $"Processing {inner.Count} inner archive(s)....", 2000);
                    unpackingSuccess = await UnpackFilesAsync(inner.ToArray());
                    string innerMessage = unpackingSuccess ? $"Success: {inner.Count} Inner Archives Extracted" : "Extracting Failed";
                    TemporaryMessageHelper.ShowTemporaryMessage(ArchiveUnpackerDragAreaText, innerMessage, 2000);
                    Main.LogDebugInfo($"Archive Unpacker: Inner archives round {round} - {innerMessage}");
                }
                }
                finally { AppTemp.Delete(innerTemp); }   // the renamed copies of unnamed inner archives
            }
            else
            {
                Main.LogDebugInfo("Archive Unpacker: Aborted - No files listed for Unpacking.");
                TemporaryMessageHelper.ShowTemporaryMessage(ArchiveUnpackerDragAreaText, "No files listed to extract.", 2000);
            }
        }



       private void ArchiveUnpackerDragDropHandler(object sender, DragEventArgs e)
{
    if (DropData.HasFiles(e.Data))
    {
        string[] droppedItems = DropData.GetFiles(e.Data);
        List<string> validFiles = new List<string>();
        var validExtensions = new HashSet<string>(new[] { ".bar", ".sdat", ".sharc", ".dat" }, StringComparer.OrdinalIgnoreCase);

        // Use parallel processing to speed up file discovery
        Parallel.ForEach(droppedItems, item =>
        {
            if (Directory.Exists(item))
            {
                var filesInDirectory = Directory.EnumerateFiles(item, "*.*", SearchOption.AllDirectories)
                    .Where(file => validExtensions.Contains(Path.GetExtension(file)))
                    .ToList();

                lock (validFiles) // Locking to avoid race condition when adding to the shared list
                {
                    validFiles.AddRange(filesInDirectory);
                }
            }
            else if (File.Exists(item) && validExtensions.Contains(Path.GetExtension(item)))
            {
                lock (validFiles) // Locking for thread safety
                {
                    validFiles.Add(item);
                }
            }
        });

        if (validFiles.Count > 0)
        {
            Dispatcher.Invoke(() =>
            {
                var existingFilesSet = new HashSet<string>(ArchiveUnpackerTextBox.Text.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries));
                int initialCount = existingFilesSet.Count;

                existingFilesSet.UnionWith(validFiles); // Automatically removes duplicates

                // Use StringBuilder for efficient string concatenation
                ArchiveUnpackerTextBox.Text = string.Join(Environment.NewLine, existingFilesSet);
            });
        }
    }
}





        private async void ClickToBrowseArchiveUnpackerHandler(object sender, RoutedEventArgs e)
        {
            Main.LogDebugInfo("Archive Unpacker: Browsing for files Initiated");

            // Disable the main window to prevent interactions while the dialog is open
            Main.IsEnabled = false;

            var openFileDialog = new VistaOpenFileDialog
            {
                Filter = "Supported files (*.bar;*.sdat;*.sharc;*.dat)|*.bar;*.sdat;*.sharc;*.dat",
                Multiselect = true
            };

            string message = "No files selected.";
            int displayTime = 2000; // Default to 2 seconds for the message display.

            bool? result = openFileDialog.ShowDialog();

            // Await a delay to absorb any unintentional clicks that happen after the dialog closes
            await Task.Delay(10); // 500 ms delay

            // Re-enable the main window after the delay
            Main.IsEnabled = true;

            if (result == true)
            {
                var selectedFiles = openFileDialog.FileNames;

                if (selectedFiles.Any())
                {
                    Main.LogDebugInfo($"Archive Unpacker: {selectedFiles.Length} files selected via File Browser.");

                    Dispatcher.Invoke(() =>
                    {
                        var existingFilesSet = new HashSet<string>(ArchiveUnpackerTextBox.Text.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries));
                        int initialCount = existingFilesSet.Count;
                        existingFilesSet.UnionWith(selectedFiles);
                        int newFilesCount = existingFilesSet.Count - initialCount;
                        int duplicatesCount = selectedFiles.Length - newFilesCount;

                        ArchiveUnpackerTextBox.Text = string.Join(Environment.NewLine, existingFilesSet);

                        string addedFilesMessage = newFilesCount > 0 ? $"{newFilesCount} files added" : "No new files added";
                        string duplicatesMessage = duplicatesCount > 1 ? $", {duplicatesCount} duplicates filtered" : "";
                        message = addedFilesMessage + duplicatesMessage;

                        TemporaryMessageHelper.ShowTemporaryMessage(ArchiveUnpackerDragAreaText, message, displayTime);
                    });
                }
                else
                {
                    Main.LogDebugInfo("Archive Unpacker: File Browser - No compatible files were selected.");
                    message = "No compatible files selected.";
                }
            }
            else
            {
                Main.LogDebugInfo("Archive Unpacker: File Browser - Dialog Cancelled.");
            }

            TemporaryMessageHelper.ShowTemporaryMessage(ArchiveUnpackerDragAreaText, message, displayTime);
        }



        private string currentFilePath;
        private string CurrentWorkFolder;
        private string UserSuppliedPathPrefix = string.Empty;
        private string UUIDFoundInPath = string.Empty;
        private string CurrentUUID = string.Empty;
        private string SceneFolderAkaID = string.Empty;
        private string GuessedUUID = string.Empty;

        // the folders the last unpack operation mapped (searched afterwards for archives inside them)
        private readonly List<string> _lastMappedFolders = new List<string>();

        /// <summary>False while another job (the heat scan, a tool's archive drop) uses this tab: archives inside are left as they are, without asking.</summary>
        internal bool AskInnerArchives = true;

        // one archive at a time through the tab, whoever asks (the heat scan, the tools' drops)
        private static readonly SemaphoreSlim ExtractGate = new SemaphoreSlim(1, 1);

        /// <summary>
        /// Extracts and maps one archive (BAR, SDAT, SHARC) into outDir with this tab, as the right-click Extract does: on the
        /// UI thread, one archive at a time, with the automatic mapper (normal, then the COREDATA list, then the UUID guess)
        /// on and Verify, Patch MDLs, Repack All and Offline Mode off for the job, the path box empty (the UUID comes from the
        /// file's name or the archive) and no question about archives inside it (they are left as they are). The tab's
        /// settings are put back afterwards. Safe to call from any thread.
        /// </summary>
        internal static async Task ExtractAndMapAsync(string archive, string outDir)
        {
            await ExtractGate.WaitAsync().ConfigureAwait(false);
            try
            {
                await Application.Current.Dispatcher.InvokeAsync(async () =>
                {
                    MainWindow main = MainWindow.Instance;
                    var tab = main.ArchiveToolTabView;
                    // Verify first: it is put back last, after Repack All / Offline Mode (whose Checked handlers turn it on)
                    var toggles = new List<(CheckBox Box, bool Value)>
                    {
                        (tab.CheckBoxArchiveMapperVerify, false),          // no check report: not needed, and slower
                        (tab.CheckBoxArchiveMapperEXP, true),              // the automatic mapper
                        (tab.CheckBoxArchiveMapperPatchMDLs, false),
                        (tab.CheckBoxArchiveMapperRepackAll, false),
                        (tab.CheckBoxArchiveMapperOfflineMode, false),
                    };
                    string pathBox = tab.ArchiveUnpackerPathTextBox.Text;
                    main._settings.StagingOverrides["BAR_SDAT_SHARC"] = outDir;
                    tab.AskInnerArchives = false;
                    try
                    {
                        tab.ArchiveUnpackerPathTextBox.Text = "";
                        await ShellRun.WithChecks(toggles, async () =>
                        {
                            ShellRun.SetList(tab.ArchiveUnpackerTextBox, new[] { archive });
                            await tab.ArchiveUnpackerExecuteButtonClickAsync();
                        });
                    }
                    finally
                    {
                        tab.AskInnerArchives = true;
                        tab.ArchiveUnpackerPathTextBox.Text = pathBox;
                        main._settings.StagingOverrides.TryRemove("BAR_SDAT_SHARC", out _);
                    }
                }).Task.Unwrap().ConfigureAwait(false);
            }
            finally { ExtractGate.Release(); }
        }

        private static readonly HashSet<string> InnerArchiveExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".bar", ".sharc", ".sdat" };

        /// <summary>
        /// Archives inside the given mapped folders: files named .bar / .sharc / .sdat, or any file that starts like one
        /// (a BAR / SHARC in either byte order, or an SDAT) whatever its name, for entries the mapper couldn't name.
        /// </summary>
        private static List<string> FindInnerArchives(IEnumerable<string> folders, Func<string> tempDir)
        {
            var found = new List<string>();
            foreach (string folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(folder)) continue;
                foreach (string f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        if (InnerArchiveExtensions.Contains(Path.GetExtension(f))) { found.Add(f); continue; }
                        var head = new byte[4];
                        using (var fs = File.OpenRead(f))
                            if (fs.Read(head, 0, 4) < 4) continue;
                        bool bar = (head[0] == 0xAD && head[1] == 0xEF && head[2] == 0x17 && head[3] == 0xE1) ||
                                   (head[0] == 0xE1 && head[1] == 0x17 && head[2] == 0xEF && head[3] == 0xAD);
                        bool sdat = head[0] == 0x4E && head[1] == 0x50 && head[2] == 0x44 && head[3] == 0x00;
                        if (bar || sdat)
                        {
                            // the unpacker goes by extension: an unnamed archive gets a copy with the right one, in
                            // Nautilus's Temp folder (v1.38: not next to the file, where it stayed in the output)
                            string named = Path.Combine(tempDir(), Guid.NewGuid().ToString("N").Substring(0, 8), Path.GetFileName(f) + (sdat ? ".sdat" : ".sharc"));
                            Directory.CreateDirectory(Path.GetDirectoryName(named));
                            File.Copy(f, named);
                            found.Add(named);
                        }
                    }
                    catch (Exception ex) { Main.LogDebugInfo($"Archive Unpacker: could not check {f} for an inner archive: {ex.Message}"); }
                }
            }
            return found;
        }

        private async Task<bool> UnpackFilesAsync(string[] filePaths)
        {
            Stopwatch TotalJobStopwatch = Stopwatch.StartNew();
            _lastMappedFolders.Clear();
            Main.LogDebugInfo($"Archive Unpacker: Beginning unpacking process for {filePaths.Length} files");

            string ogfilename = string.Empty;
            string Outputpath = Main._settings.MappedOutputDirectory;

            Directory.CreateDirectory(Outputpath);

            // Filter out lines starting with "Archive Unpacker:"
            filePaths = filePaths.Where(path => !path.StartsWith("Archive Unpacker:")).ToArray();

            foreach (string filePath in filePaths)
            {
                Stopwatch extractionStopwatch = Stopwatch.StartNew();
                currentFilePath = filePath;

                if (filePath.IndexOf(@"\Scenes\", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string[] pathParts = filePath.Split(new[] { @"\Scenes\" }, StringSplitOptions.None);
                    if (pathParts.Length > 1)
                    {
                        string[] subPathParts = pathParts[1].Split('\\');
                        if (subPathParts.Length > 0)
                        {
                            SceneFolderAkaID = subPathParts[0];
                            Main.LogDebugInfo($"SceneFolderAkaID: {SceneFolderAkaID}");
                        }
                    }
                }


                Main.LogDebugInfo($"Archive Unpacker: Now processing file: {currentFilePath}");

                // Log start of processing to ArchiveUnpackerTextBox
                await Dispatcher.InvokeAsync(() =>
                {
                  
                });

                if (File.Exists(filePath))
                {
                    string filename = Path.GetFileName(filePath);

                    // Determine the action based on file extension
                    if (filename.ToLower().EndsWith(".bar") || filename.ToLower().EndsWith(".dat"))
                    {
                        // the archive is read from a copy in Nautilus's Temp folder (v1.38: was in the output folder, where it stayed)
                        string copyDir = AppTemp.NewFolder("archive");
                        string barfile = Path.Combine(copyDir, filename);
                        try
                        {
                            File.Copy(filePath, barfile);
                            await RunUnBAR.Run(Directory.GetCurrentDirectory(), barfile, Outputpath, false, (int)CdnMode.RETAIL);
                        }
                        finally { AppTemp.Delete(copyDir); }
                        ogfilename = filename;
                        filename = filename[..^4];

                        extractionStopwatch.Stop();
                        Main.LogDebugInfo($"Archive Unpacker: Extraction Complete for {filename} (Time Taken {extractionStopwatch.ElapsedMilliseconds}ms)");
                    }
                    else if (filename.ToLower().EndsWith(".sharc"))
                    {
                        string copyDir = AppTemp.NewFolder("archive");
                        string barfile = Path.Combine(copyDir, filename);
                        try
                        {
                            File.Copy(filePath, barfile);
                            await RunUnBAR.Run(Directory.GetCurrentDirectory(), barfile, Outputpath, false, (int)CdnMode.RETAIL);
                        }
                        finally { AppTemp.Delete(copyDir); }
                        ogfilename = filename;
                        filename = filename[..^6];

                        extractionStopwatch.Stop();
                        Main.LogDebugInfo($"Archive Unpacker: Extraction Complete for {filename} (Time Taken {extractionStopwatch.ElapsedMilliseconds}ms)");
                    }
                    else if (filename.ToLower().EndsWith(".sdat"))
                    {
                        // the decrypted .dat the SDAT is extracted from is an in-between file: deleted afterwards (v1.38)
                        string datFile = Path.Combine(Outputpath, Path.GetFileNameWithoutExtension(filename) + ".dat");
                        bool datThere = File.Exists(datFile);
                        await RunUnBAR.Run(Directory.GetCurrentDirectory(), filePath, Outputpath, true, (int)CdnMode.RETAIL);
                        if (!datThere) { try { File.Delete(datFile); } catch (Exception) { } }
                        ogfilename = filename;
                        filename = filename[..^5];

                        extractionStopwatch.Stop();
                        Main.LogDebugInfo($"Archive Unpacker: Extraction Complete for {filename} (Time Taken {extractionStopwatch.ElapsedMilliseconds}ms)");
                    }
                    else if (filename.ToLower().EndsWith(".zip"))
                    {
                        string barfile = Outputpath + $"/{filename}";
                        UncompressFile(barfile, Outputpath);
                        ogfilename = filename;
                        filename = filename[..^4];
                        extractionStopwatch.Stop();
                        Main.LogDebugInfo($"Archive Unpacker: Extraction Complete for {filename} (Time Taken {extractionStopwatch.ElapsedMilliseconds}ms)");
                    }
                    else
                    {
                        // Skip the file if it doesn't match any known types
                        continue;
                    }

                    // Determine if the directory exists and has files for mapping
                    string directoryToMap = Directory.Exists(Outputpath + $"/{filename}") ? Outputpath + $"/{filename}" : Outputpath;
                    CurrentWorkFolder = directoryToMap;
                    // only an archive's own folder is searched for inner archives (never the whole output folder)
                    if (!string.Equals(Path.GetFullPath(directoryToMap), Path.GetFullPath(Outputpath), StringComparison.OrdinalIgnoreCase))
                        _lastMappedFolders.Add(directoryToMap);
                    int fileCount = Directory.GetFiles(directoryToMap).Length;

                    if (fileCount > 0)
                    {
                        // Check if the CheckBoxArchiveMapperEXP is checked for experimental mapping
                        if (CheckBoxArchiveMapperEXP.IsChecked == true)
                        {
                            await ExperimentalMapperAsync(directoryToMap, ogfilename);
                        }
                        else
                        {
                            // Proceed with standard mapping logic
                            if (CheckBoxArchiveMapperFAST.IsChecked == true)
                                await AFSClass.AFSMapStart(directoryToMap, ArchiveUnpackerPathTextBox.Text, string.Empty);
                            else
                            {
                                LegacyMapper? map = new();
                                await map.MapperStart(directoryToMap, Directory.GetCurrentDirectory(), ArchiveUnpackerPathTextBox.Text, string.Empty);
                                map = null;
                            }
                        }
                    }

                    // Log completion of processing to ArchiveUnpackerTextBox
                    await Dispatcher.InvokeAsync(() =>
                    {
                        
                    });

                    // Allow UI to process its queue
                    await LogBox.Breathe();   // let the window redraw now and then (was a 50 ms wait per item)
                }
            }

            TotalJobStopwatch.Stop();
            Main.LogDebugInfo($"Archive Unpacker: Job Complete - All files processed (Time Taken {TotalJobStopwatch.ElapsedMilliseconds}ms)");

            // Log completion of all files to ArchiveUnpackerTextBox
            await Dispatcher.InvokeAsync(() =>
            {
               
            });

            return true;
        }


        /// <summary>
        /// A line of the mapper's progress: in the debug log, in the unpacker's log box and, during a right-click job, in the
        /// "Please wait" box.
        /// </summary>
        private void MapLog(string line)
        {
            Main.LogDebugInfo("Archive Unpacker: " + line);
            Dispatcher.Invoke(() =>
            {
                LogBox.Append(ArchiveUnpackerTextBox, $"{Environment.NewLine}Archive Unpacker: {line}");
                ArchiveUnpackerTextBox.ScrollToEnd();
            });
            ShellRun.Progress(line);
        }

        /// <summary>Files in the folder's root that still have a hash for a name (8 hex digits, any extension): not mapped yet.</summary>
        private static List<string> UnmappedFiles(string directoryPath) =>
            Directory.EnumerateFiles(directoryPath, "*", SearchOption.TopDirectoryOnly)
                .Where(f => Regex.IsMatch(Path.GetFileNameWithoutExtension(f), @"^[A-F0-9]{8}(\..+)?$")).ToList();

        /// <summary>
        /// Maps one unpacked archive. v1.38: one mode for everything, each step only for what the steps before left unmapped:
        ///  1. normal mapping (paths found in the files, the UUID or prefix from the box or the archive's path, scene names);
        ///  2. the list of known COREDATA file names (was Coredata Mode: COREDATA, CORE_OBJECTS, SHADERS, CONFIG, 0.41 BARs);
        ///  3. a UUID guessed from the hashes (was Raw Cache / Guess UUID Mode: SDATs straight from a CACHE folder). The guess
        ///     is kept only if it names at least one more file, so a wrong guess can't rename the folder.
        /// Each step is shown in the log box as it runs.
        /// </summary>
        public async Task ExperimentalMapperAsync(string directoryPath, string ogfilename)
        {
            CurrentUUID = string.Empty;
            GuessedUUID = string.Empty;
            UUIDFoundInPath = string.Empty;
            UserSuppliedPathPrefix = string.Empty;
            Stopwatch MappingStopwatch = Stopwatch.StartNew();
            CheckForUUID();

            string label = string.IsNullOrEmpty(ogfilename) ? Path.GetFileName(directoryPath) : ogfilename;
            Main.LogDebugInfo($"Archive Unpacker: Starting experimental mapping for directory: {directoryPath}");
            try
            {
                // 1. normal mapping
                MapLog($"{label}: normal mapping...");
                var allFilePaths = Directory.GetFiles(directoryPath, "*.*", SearchOption.AllDirectories);
                int total = allFilePaths.Length;
                var hashesToPaths = await InitialScanForPaths(ScannableFiles(allFilePaths));
                Main.LogDebugInfo($"Archive Unpacker: Total unique hashes and paths found: {hashesToPaths.Count}");
                await RenameFiles(allFilePaths, new ConcurrentDictionary<string, string>(hashesToPaths), directoryPath);
                if (CheckForUnmappedFiles(directoryPath))
                    await TryMapSceneFile(directoryPath);
                var left = UnmappedFiles(directoryPath);
                MapLog(left.Count == 0 ? $"{label}: normal mapping named every file ({total})."
                                       : $"{label}: normal mapping left {left.Count} of {total} file(s) unmapped.");

                // 2. known COREDATA file names
                if (left.Count > 0)
                {
                    MapLog($"{label}: trying the COREDATA file names on the {left.Count} unmapped file(s)...");
                    int named = await MapFromCoreDataList(directoryPath);
                    left = UnmappedFiles(directoryPath);
                    MapLog($"{label}: COREDATA file names named {named} file(s), {left.Count} still unmapped.");
                }

                // 3. guess the object's UUID
                if (left.Count > 0)
                {
                    MapLog($"{label}: trying to guess the object's UUID (raw cache) for the {left.Count} unmapped file(s)...");
                    string uuidBefore = CurrentUUID;
                    await UUIDguesserCheckAsync(directoryPath);
                    if (string.IsNullOrEmpty(GuessedUUID))
                        MapLog($"{label}: no UUID could be guessed.");
                    else
                    {
                        string guessed = GuessedUUID.Trim('/').Split('/').Last().ToUpperInvariant();
                        MapLog($"{label}: guessed UUID {guessed}, mapping again...");
                        int before = left.Count;
                        var now = Directory.GetFiles(directoryPath, "*.*", SearchOption.AllDirectories);
                        var again = await InitialScanForPaths(ScannableFiles(now));
                        await RenameFiles(left.ToArray(), new ConcurrentDictionary<string, string>(again), directoryPath);
                        if (CheckForUnmappedFiles(directoryPath))
                            await TryMapSceneFile(directoryPath);
                        left = UnmappedFiles(directoryPath);
                        int named = before - left.Count;
                        if (named > 0)
                            MapLog($"{label}: with UUID {guessed}: {named} more file(s) named, {left.Count} still unmapped.");
                        else
                        {
                            // nothing named with it: most likely a wrong guess (hash clash), so it must not rename the folder
                            CurrentUUID = uuidBefore;
                            GuessedUUID = string.Empty;
                            MapLog($"{label}: UUID {guessed} named nothing more, so it is not used.");
                        }
                    }
                }

                MapLog(left.Count == 0 ? $"{label}: all files mapped."
                                       : $"{label}: {left.Count} file(s) could not be mapped (the folder gets _CHECK).");
                await FinalFolderCheckAsync(directoryPath);
            }
            catch (Exception ex)
            {
                Main.LogDebugInfo($"Error in mapping operation: {ex.Message}");
                MapLog($"{label}: mapping stopped: {ex.Message}");
            }

            MappingStopwatch.Stop();
            Main.LogDebugInfo($"Archive Unpacker: Mapping Completed (Time Taken {MappingStopwatch.ElapsedMilliseconds}ms)");
        }

        /// <summary>The files whose contents are searched for paths (not DDS / MP3 / MP4).</summary>
        private static string[] ScannableFiles(IEnumerable<string> files) =>
            files.Where(path => !path.EndsWith(".dds") && !path.EndsWith(".mp3") && !path.EndsWith(".mp4")).ToArray();

        private async Task UUIDguesserCheckAsync(string directoryPath)
        {
            await semaphore.WaitAsync();
            try
            {
                string exeLocation = System.Reflection.Assembly.GetExecutingAssembly().Location;
                string dependencyPath = Path.Combine(Path.GetDirectoryName(exeLocation), "dependencies", "uuid_helper.txt");

                // Dictionary to store prefix to UUID mappings
                Dictionary<string, string> prefixToUUID = new Dictionary<string, string>();

                if (File.Exists(dependencyPath))
                {
                    var fileLines = await File.ReadAllLinesAsync(dependencyPath);
                    foreach (var line in fileLines)
                    {
                        var parts = line.Split(':');
                        if (parts.Length == 2)
                        {
                            // Store each prefix and its corresponding UUID
                            prefixToUUID[parts[0]] = parts[1];
                        }
                    }

                    Main.LogDebugInfo($"UUID Guesser Check: uuid_helper.txt found with {fileLines.Length} lines.");
                }
                else
                {
                    Main.LogDebugInfo("UUID Guesser Check: uuid_helper.txt not found.");
                    return;
                }

                // Get all files in the root of the directory path, excluding subdirectories
                var rootFiles = Directory.GetFiles(directoryPath, "*", SearchOption.TopDirectoryOnly);

                // Check for files that start with any of the prefixes
                foreach (var filePath in rootFiles)
                {
                    string filenameWithoutExtension = Path.GetFileNameWithoutExtension(filePath);
                    foreach (var entry in prefixToUUID)
                    {
                        if (filenameWithoutExtension.StartsWith(entry.Key))
                        {
                            // Format and set the GuessedUUID with prefix, suffix and make it lowercase
                            string formattedUUID = $"objects/{entry.Value.ToLower()}/";
                            Main.LogDebugInfo($"UUID Guesser Check: Guessed UUID = {formattedUUID}");

                            // Only set CurrentUUID if it's currently empty
                            if (string.IsNullOrEmpty(CurrentUUID))
                            {
                                CurrentUUID = entry.Value.ToUpper(); // Set CurrentUUID to the raw UUID value from the file
                                Main.LogDebugInfo($"UUID Guesser Check: CurrentUUID set to {CurrentUUID}");
                            }

                            // Update GuessedUUID regardless of CurrentUUID's state
                            GuessedUUID = formattedUUID;
                            return; // Stop checking after the first match
                        }
                    }
                }

                // If no UUID is guessed
                if (string.IsNullOrEmpty(GuessedUUID))
                {
                    Main.LogDebugInfo("UUID Guesser Check: No matching UUID guessed from file names.");
                }
            }
            finally
            {
                semaphore.Release();
            }
        }

        /// <summary>
        /// Names the files in the folder's root whose hash is in the list of known COREDATA file names
        /// (dependencies\core_data_mapper_helper.txt, loaded once). Returns how many were named.
        /// </summary>
        private async Task<int> MapFromCoreDataList(string directoryPath)
        {
            if (!isHelperLoaded)
            {
                string exeLocation = System.Reflection.Assembly.GetExecutingAssembly().Location;
                string dependencyPath = Path.Combine(Path.GetDirectoryName(exeLocation), "dependencies", "core_data_mapper_helper.txt");
                if (!File.Exists(dependencyPath))
                {
                    MapLog("core_data_mapper_helper.txt not found: COREDATA file names skipped.");
                    return 0;
                }
                var fileLines = await File.ReadAllLinesAsync(dependencyPath);
                foreach (var line in fileLines)
                {
                    var parts = line.Split(':');
                    if (parts.Length == 2)
                        hashToPath[parts[0].Trim()] = parts[1].Trim();   // hash -> path
                }
                isHelperLoaded = true;
                Main.LogDebugInfo($"Map CoreData: core_data_mapper_helper.txt loaded with {fileLines.Length} lines.");
            }

            int filesRenamedCount = 0;
            foreach (var filePath in Directory.GetFiles(directoryPath, "*", SearchOption.TopDirectoryOnly))
            {
                if (!hashToPath.TryGetValue(Path.GetFileNameWithoutExtension(filePath), out var newPath)) continue;
                string newFilePath = Path.Combine(directoryPath, newPath);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(newFilePath));
                    File.Move(filePath, newFilePath);
                    Main.LogDebugInfo($"Map CoreData: Renamed {filePath} to {newFilePath}");
                    filesRenamedCount++;
                }
                catch (Exception ex)
                {
                    Main.LogDebugInfo($"Map CoreData: Failed to rename {filePath} to {newFilePath}: {ex.Message}");
                }
                await Task.Yield();
            }
            return filesRenamedCount;
        }


        private async Task RenameFiles(string[] allFilePaths, ConcurrentDictionary<string, string> hashesToPaths, string directoryPath)
        {
            Stopwatch RenameFilesStopwatch = Stopwatch.StartNew();
            var options = new ParallelOptions { MaxDegreeOfParallelism = 2 };
            Parallel.ForEach(allFilePaths, options, filePath =>
            {
                var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(filePath); // Convert filename to uppercase to match hex hash
                if (hashesToPaths.TryGetValue(fileNameWithoutExtension, out var newPath))
                {
                    // Ensure newPath is uppercase
                    newPath = newPath.ToUpper();

                    // Determine if newPath already contains a file extension
                    var newPathHasExtension = !string.IsNullOrEmpty(Path.GetExtension(newPath));
                    var fileExtension = newPathHasExtension ? string.Empty : Path.GetExtension(filePath).ToUpper(); // Add original extension only if newPath doesn't have one

                    var newFileName = $"{newPath}{fileExtension}";
                    var newFilePath = Path.Combine(Path.GetDirectoryName(filePath), newFileName);

                    // Ensure the target directory exists
                    var newFileDirectory = Path.GetDirectoryName(newFilePath);
                    Directory.CreateDirectory(newFileDirectory);

                    try
                    {
                        File.Move(filePath, newFilePath, true); // Overwrites the file if it already exists
                                                                // LogDebugInfo($"Archive Unpacker: Renamed {filePath} to {newFilePath}");
                    }
                    catch (Exception ex)
                    {
                        Main.LogDebugInfo($"Archive Unpacker: Failed to rename {filePath} to {newFilePath}: {ex.Message}");
                    }
                }
            });
            RenameFilesStopwatch.Stop();

            Main.LogDebugInfo($"Archive Unpacker: Mapping Stage 3 Complete - Renamed files by Hash (Time Taken {RenameFilesStopwatch.ElapsedMilliseconds}ms)");
        }


        private bool CheckForUnmappedFiles(string directoryPath)
        {
            Stopwatch CheckForUnmappedStopwatch = Stopwatch.StartNew();
            // LogDebugInfo($"Archive Unpacker: Checking for unmapped files in {directoryPath}");

            string pattern = @"^[A-F0-9]{8}(\..+)?$";
            bool hasUnmappedFiles = Directory.EnumerateFiles(directoryPath, "*", SearchOption.TopDirectoryOnly)
                                              .Any(file => Regex.IsMatch(Path.GetFileNameWithoutExtension(file), pattern));

            // LogDebugInfo(hasUnmappedFiles ? "Archive Unpacker: Unmapped files found." : "Archive Unpacker: No unmapped files found.");
            CheckForUnmappedStopwatch.Stop();
            return hasUnmappedFiles;
        }

        private async Task FinalFolderCheckAsync(string directoryPath)
        {
            Main.LogDebugInfo($"Archive Unpacker: Starting directory final check: {directoryPath}");

            int mapped = _lastMappedFolders.IndexOf(directoryPath);   // archives inside it are looked for afterwards, wherever it ends up
            string directoryName = Path.GetFileName(directoryPath);
            string parentDirectoryPath = Directory.GetParent(directoryPath)?.FullName ?? string.Empty;
            string newDirectoryName = directoryPath;

            // Handling when CurrentUUID is not set and the directory ends with "_DAT"
            if (string.IsNullOrEmpty(CurrentUUID) && directoryName.EndsWith("_DAT"))
            {
                newDirectoryName = await FindAndRenameForSceneFile(directoryPath, directoryName, parentDirectoryPath);
                if (newDirectoryName != directoryPath && !Directory.Exists(newDirectoryName))
                {
                    Directory.Move(directoryPath, newDirectoryName);
                    Main.LogDebugInfo($"Directory renamed from '{directoryPath}' to '{newDirectoryName}'.");
                    directoryPath = newDirectoryName; // Update directoryPath for subsequent operations
                }
            }

            // Handling when CurrentUUID is set
            if (!string.IsNullOrEmpty(CurrentUUID))
            {
                if (directoryName.StartsWith("object_"))
                {
                    newDirectoryName = Path.Combine(parentDirectoryPath, CurrentUUID + directoryName.Substring("object".Length));
                }
                else if (directoryName.Equals("object", StringComparison.OrdinalIgnoreCase))
                {
                    newDirectoryName = Path.Combine(parentDirectoryPath, CurrentUUID + "_T000");
                }
                if (directoryName.EndsWith("_DAT"))
                {
                    newDirectoryName = Path.Combine(parentDirectoryPath, CurrentUUID + "_UNKN_" + directoryName);
                }

                // Refined conflict check
                if (newDirectoryName != directoryPath && !Directory.Exists(newDirectoryName))
                {
                    Directory.Move(directoryPath, newDirectoryName);
                    Main.LogDebugInfo($"Directory renamed from '{directoryPath}' to '{newDirectoryName}'.");
                    directoryPath = newDirectoryName; // Update directoryPath for subsequent operations
                }
            }
            else if (!directoryName.StartsWith("object_", StringComparison.OrdinalIgnoreCase) && !directoryName.Contains("object", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(SceneFolderAkaID))
                {
                    newDirectoryName = Path.Combine(parentDirectoryPath, SceneFolderAkaID + "$" + directoryName);
                    SceneFolderAkaID = string.Empty;

                    // Enhanced conflict check
                    if (newDirectoryName != directoryPath && !Directory.Exists(newDirectoryName))
                    {
                        try
                        {
                            Directory.Move(directoryPath, newDirectoryName);
                            Main.LogDebugInfo($"Directory renamed from '{directoryPath}' to '{newDirectoryName}'.");
                            directoryPath = newDirectoryName; // Update directoryPath for subsequent operations
                        }
                        catch (Exception ex)
                        {
                            Main.LogDebugInfo($"Failed to rename directory from '{directoryPath}' to '{newDirectoryName}'. Exception: {ex.Message}");
                        }
                    }
                    else
                    {
                        Main.LogDebugInfo($"New directory name '{newDirectoryName}' already exists or is the same as the original. No renaming necessary.");
                    }
                }
                else
                {
                    Main.LogDebugInfo($"SceneFolderAkaID is not set. Skipping renaming.");
                }
            }

            // File handling and deletion logic remains unchanged
            string file1 = Path.Combine(directoryPath, "1BA97CA6");
            string file2 = Path.Combine(directoryPath, "7AB93954");
            string targetFile1 = Path.Combine(directoryPath, "__$manifest$__");
            string targetFile2 = Path.Combine(directoryPath, "files.txt");

            if (CheckBoxArchiveMapperDeleteFilestxt.IsChecked == true)
            {
                if (File.Exists(file1)) File.Delete(file1);
                if (File.Exists(file2)) File.Delete(file2);
                if (File.Exists(targetFile1)) File.Delete(targetFile1);
                if (File.Exists(targetFile2)) File.Delete(targetFile2);
            }
            else
            {
                if (File.Exists(file1))
                {
                    if (File.Exists(targetFile1)) File.Delete(targetFile1); // Overwrite if it exists
                    File.Move(file1, targetFile1);
                }
                if (File.Exists(file2))
                {
                    if (File.Exists(targetFile2)) File.Delete(targetFile2); // Overwrite if it exists
                    File.Move(file2, targetFile2);
                }
            }

            // Check and patch files if enabled
            if (CheckBoxArchiveMapperPatchMDLs.IsChecked == true)
            {
                var mdlFiles = Directory.GetFiles(directoryPath, "*.MDL", SearchOption.AllDirectories);
                foreach (var mdlFile in mdlFiles)
                {
                    byte[] fileBytes = File.ReadAllBytes(mdlFile);
                    if (fileBytes.Length > 4 && fileBytes[3] == 0x04)
                    {
                        fileBytes[3] = 0x03;
                        File.WriteAllBytes(mdlFile, fileBytes);
                    }
                }

                var sceneFiles = Directory.GetFiles(directoryPath, "*.scene", SearchOption.AllDirectories);
                foreach (var sceneFile in sceneFiles)
                {
                    string fileContent = File.ReadAllText(sceneFile);
                    if (fileContent.Contains("file:///"))
                    {
                        fileContent = fileContent.Replace("file:///", "file://");
                        File.WriteAllText(sceneFile, fileContent);
                    }
                }
            }

            // Scanning logic remains unchanged
            if (CheckBoxArchiveMapperVerify.IsChecked ?? false)
            {
                Stopwatch scanStopwatch = Stopwatch.StartNew();
                FileScanner scanner = new FileScanner();
                await scanner.ScanDirectoryAsync(directoryPath);
                scanStopwatch.Stop();
                Main.LogDebugInfo($"FileScanner: Scanned directory {directoryPath} (Time Taken: {scanStopwatch.ElapsedMilliseconds}ms)");
            }

            // Moving directory to "Complete" folder with enhanced conflict resolution
            bool hasUnmappedFiles = CheckForUnmappedFiles(directoryPath);
            string checkedFolder = Path.Combine(parentDirectoryPath, "Complete");
            Directory.CreateDirectory(checkedFolder);
            string finalDirectoryPath = Path.Combine(checkedFolder, Path.GetFileName(directoryPath));
            if (hasUnmappedFiles)
            {
                finalDirectoryPath += "_CHECK";
            }

            // Enhanced conflict resolution when moving to "Complete"
            if (Directory.Exists(finalDirectoryPath))
            {
                Main.LogDebugInfo($"Conflict detected: '{finalDirectoryPath}' already exists. Checking contents...");

                // Check if the existing directory is empty or contains expected contents
                var existingFiles = Directory.GetFiles(finalDirectoryPath);
                var existingDirs = Directory.GetDirectories(finalDirectoryPath);

                // If empty, consider removing it before moving
                if (!existingFiles.Any() && !existingDirs.Any())
                {
                    Main.LogDebugInfo($"Existing directory '{finalDirectoryPath}' is empty. Deleting it to avoid conflict.");
                    Directory.Delete(finalDirectoryPath);
                }
                else
                {
                    // Add a suffix only if a real conflict is found
                    int suffixCounter = 2;
                    string baseNewDirectoryName = finalDirectoryPath;
                    while (Directory.Exists(finalDirectoryPath))
                    {
                        Main.LogDebugInfo($"Attempting to resolve conflict by renaming to '{finalDirectoryPath} ({suffixCounter})'.");
                        finalDirectoryPath = $"{baseNewDirectoryName} ({suffixCounter++})";
                    }
                }
            }

            // Final move operation with updated path
            Directory.Move(directoryPath, finalDirectoryPath);
            if (mapped >= 0) _lastMappedFolders[mapped] = finalDirectoryPath;
            Main.LogDebugInfo($"Archive Unpacker: Directory moved to 'checked' at '{finalDirectoryPath}'.");

            // Copy JobReport.txt if exists
            string sourceFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "JobReport.txt");
            string destinationFile = Path.Combine(checkedFolder, "JobReport.txt");
            if (File.Exists(sourceFile))
            {
                File.Copy(sourceFile, destinationFile, overwrite: true);
                Main.LogDebugInfo($"JobReport.txt was copied to '{destinationFile}'.");
            }

            // Check if repacking is enabled
            if (CheckBoxArchiveMapperRepackAll.IsChecked == true)
            {
                Main.LogDebugInfo($"Repacker: Starting repacking for folder {finalDirectoryPath}");

                // Call the repacker and wait for it to finish
                bool repackSuccess = await StartRepackingAsync(finalDirectoryPath);

                if (repackSuccess)
                {
                    Main.LogDebugInfo($"Repacker: Repacking completed successfully for folder {finalDirectoryPath}");
                }
                else
                {
                    Main.LogDebugInfo($"Repacker: Repacking failed for folder {finalDirectoryPath}");
                }
            }
            else
            {
                Main.LogDebugInfo("Repacker: Repacking is disabled, skipping.");
            }

            // Call CreateHDKFolderStructure if CheckBoxArchiveMapperOfflineMode is checked
            if (CheckBoxArchiveMapperOfflineMode.IsChecked ?? false)
            {
                await CreateHDKFolderStructure(finalDirectoryPath);
            }
        }


        private async Task<bool> StartRepackingAsync(string folderPath)
        {
            try
            {
                // Simulate the drag-and-drop process by adding the folder path to the items list
                List<string> itemsToAdd = new List<string>();
                string itemWithTrailingSlash = folderPath.EndsWith(Path.DirectorySeparatorChar.ToString()) ? folderPath : folderPath + Path.DirectorySeparatorChar;
                itemsToAdd.Add(itemWithTrailingSlash);

                if (itemsToAdd.Count > 0)
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        // Retrieve existing items from ArchiveCreatorTextBox and add new items
                        var existingItemsSet = new HashSet<string>(ArchiveCreatorTextBox.Text.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries));
                        int initialCount = existingItemsSet.Count;

                        existingItemsSet.UnionWith(itemsToAdd);
                        int newItemsCount = existingItemsSet.Count - initialCount;
                        int duplicatesCount = itemsToAdd.Count - newItemsCount;

                        ArchiveCreatorTextBox.Text = string.Join(Environment.NewLine, existingItemsSet);

                        // Display a message about the items added
                        string message = $"{newItemsCount} item(s) added";
                        if (duplicatesCount > 0)
                        {
                            message += $", {duplicatesCount} duplicate(s) filtered";
                        }
                        TemporaryMessageHelper.ShowTemporaryMessage(ArchiveCreatorDragAreaText, message, 2000);

                        Main.LogDebugInfo($"Archive Creation: {newItemsCount} items added, {duplicatesCount} duplicates filtered from simulated Drag and Drop.");
                    });
                }
                else
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        Main.LogDebugInfo("Simulated Drag and Drop - No valid ZIP files or folders found.");
                        TemporaryMessageHelper.ShowTemporaryMessage(ArchiveCreatorDragAreaText, "No valid ZIP files or folders found.", 2000);
                    });

                    return false; // Indicate failure due to no valid items
                }

                // Simulate clicking the create button after the drag-and-drop operation
                await Task.Delay(100); // Give time for UI to update
                ArchiveCreatorExecuteButtonClick(this, new RoutedEventArgs());

                return true; // Indicate success
            }
            catch (Exception ex)
            {
                Main.LogDebugInfo($"Repacker: An error occurred during repacking: {ex.Message}");
                return false; // Indicate failure
            }
        }

        private void CheckBoxArchiveMapperRepackAll_Checked(object sender, RoutedEventArgs e)
        {
            // Check and enable the CheckBoxArchiveMapperVerify checkbox
            CheckBoxArchiveMapperVerify.IsChecked = true;


            // Disable the other specified checkboxes
            CheckBoxArchiveMapperOfflineMode.IsChecked = false;
        }

        private void CheckBoxArchiveMapperOfflineMode_Checked(object sender, RoutedEventArgs e)
        {
            // Check and enable the CheckBoxArchiveMapperVerify checkbox
            CheckBoxArchiveMapperVerify.IsChecked = true;


            // Disable the other specified checkboxes
            CheckBoxArchiveMapperRepackAll.IsChecked = false;
        }

        
        private async Task<string> FindAndRenameForSceneFile(string directoryPath, string directoryName, string parentDirectoryPath)
        {
            string newDirectoryName = directoryPath;  // Default to the original directory path if no .SCENE file is found

            try
            {
                // Get all .SCENE files in the directory, including subdirectories
                var sceneFiles = Directory.GetFiles(directoryPath, "*.SCENE", SearchOption.AllDirectories);
                string sceneFilePath = sceneFiles.FirstOrDefault();

                if (!string.IsNullOrEmpty(sceneFilePath))
                {
                    string sceneFileName = Path.GetFileNameWithoutExtension(sceneFilePath);
                    newDirectoryName = Path.Combine(parentDirectoryPath, sceneFileName + "_" + directoryName);
                    Main.LogDebugInfo($"Found .SCENE file: {sceneFileName}, renaming directory to '{newDirectoryName}'.");
                }
            }
            catch (Exception ex)
            {
                Main.LogDebugInfo($"Error finding .SCENE file: {ex.Message}");
            }

            return newDirectoryName;
        }


        private async Task CreateHDKFolderStructure(string directoryPath)
        {
            // Define a local function to recursively search for resources.xml
            string FindResourcesXml(string path)
            {
                foreach (var directory in Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories))
                {
                    string filePath = Path.Combine(directory, "resources.xml");
                    if (File.Exists(filePath))
                    {
                        return filePath;
                    }
                }
                return null; // Return null if not found
            }

            // Use the local function to find resources.xml
            string resourcesXmlPath = FindResourcesXml(directoryPath);
            if (!string.IsNullOrEmpty(resourcesXmlPath))
            {
                Main.LogDebugInfo($"resources.xml found at: {resourcesXmlPath}");
                // Move files listed in resources.xml
                await MoveAllExceptSpecificFiles(resourcesXmlPath, directoryPath);
            }
            else
            {
                Main.LogDebugInfo("resources.xml not found in the directory structure.");
            }
        }

        private async Task MoveAllExceptSpecificFiles(string resourcesXmlPath, string targetDirectoryPath)
        {
            // Determine the source directory from the resources.xml file path
            string sourceDirectoryPath = Path.GetDirectoryName(resourcesXmlPath);

            // List of files to exclude from moving, using a case-insensitive comparison
            var excludeFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "resources.xml",
        "object.xml",
        "localisation.xml",
        "editor.oxml",
        "object.odc",
        "catalogueentry.xml",
        "validation.xml",
        "main.lua",
        "large.png",
        "small.png"
    };

            // Move all files from source directory to target directory, except the excluded ones
            var files = Directory.EnumerateFiles(sourceDirectoryPath);
            foreach (var file in files)
            {
                string fileName = Path.GetFileName(file);
                if (!excludeFiles.Contains(fileName))
                {
                    string destFile = Path.Combine(targetDirectoryPath, fileName);
                    File.Move(file, destFile);
                }
            }

            // Move all directories from source directory to target directory
            var directories = Directory.EnumerateDirectories(sourceDirectoryPath);
            foreach (var dir in directories)
            {
                string dirName = Path.GetFileName(dir);
                string destDir = Path.Combine(targetDirectoryPath, dirName);
                Directory.Move(dir, destDir);
            }

            // Delete the timestamp.txt file in targetDirectoryPath if it exists
            string timestampFilePath = Path.Combine(targetDirectoryPath, "timestamp.txt");
            if (File.Exists(timestampFilePath))
            {
                File.Delete(timestampFilePath);
            }

            // Ensure that the operation does not block the main thread
            await Task.CompletedTask;
        }

        private async Task<ConcurrentDictionary<string, string>> InitialScanForPaths(IEnumerable<string> filePaths)
        {
            Stopwatch FilescanforpathsStopwatch = Stopwatch.StartNew();
            Main.LogDebugInfo($"Archive Unpacker: Starting initial scan of {filePaths.Count()} files.");

            var hashesToPaths = new ConcurrentDictionary<string, string>();
            var options = new ParallelOptions { MaxDegreeOfParallelism = 4 };
            var allProcessedMatches = new ConcurrentBag<string>();

            string[] specialPrefixes1 = { "ptools", "tenvi", "xenvi", "natgp", "hatgp", "tatgp" };
            string[] specialPrefixes2 = { "file:///resource_root/build/", "file://resource_root/build/" };
            string[] staticPaths = { "resources.xml", "object.xml", "localisation.xml", "catalogueentry.xml", "object.odc", "editor.oxml", "large.png", "small.png", "maker.png", "files.txt", "__$manifest$__" };
            string ddsPattern = @"[a-z0-9][a-z0-9_. \\/-]*\.dds";
            string quotedPattern = @"(?:file|source|efx_filename)=""([a-z0-9_.() :\\/-]*)""";

            Parallel.ForEach(filePaths, options, filePath =>
            {
                try
                {
                    var contentString = File.ReadAllText(filePath).Replace("\\", "/");
                    var matches = new List<string>();

                    // Add dynamically found paths from regex searches
                    matches.AddRange(Regex.Matches(contentString, ddsPattern, RegexOptions.IgnoreCase).Select(m => m.Value.ToLower()));
                    matches.AddRange(Regex.Matches(contentString, quotedPattern, RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value.ToLower()));

                    // Process all matches, regardless of content
                    foreach (var match in matches)
                    {
                        ProcessAndAddMatches(match, allProcessedMatches, specialPrefixes1, specialPrefixes2);
                    }

                    // Add static paths directly to allProcessedMatches without condition
                    foreach (var staticPath in staticPaths)
                    {
                        ProcessAndAddMatches(staticPath, allProcessedMatches, specialPrefixes1, specialPrefixes2);
                    }
                }
                catch (Exception ex)
                {
                    Main.LogDebugInfo($"Archive Unpacker: Error processing file {filePath}: {ex.Message}");
                }
            });

            // Now process each unique path for hashing
            foreach (var processedMatch in allProcessedMatches.Distinct())
            {
                int hashOfPath = ComputeAFSHash(processedMatch);
                string hexHash = hashOfPath.ToString("X8");
                hashesToPaths.TryAdd(hexHash, processedMatch.ToUpper());
            }

            FilescanforpathsStopwatch.Stop();
            Main.LogDebugInfo($"Archive Unpacker: Mapping Stage 2 - Path Scan Complete. Total matches found {hashesToPaths.Count} (Time Taken {FilescanforpathsStopwatch.ElapsedMilliseconds}ms)");

            return hashesToPaths;
        }


        private void ProcessAndAddMatches(string match, ConcurrentBag<string> allProcessedMatches, string[] specialPrefixes1, string[] specialPrefixes2)
        {
            string processedMatch = match;

            // Trim 1 byte from the start if the match starts with any of the specialPrefixes1
            foreach (var prefix in specialPrefixes1)
            {
                if (processedMatch.StartsWith(prefix))
                {
                    processedMatch = processedMatch.Substring(1); // Trim 1 byte from the start
                    break;
                }
            }

            // Trim the entire prefix for specialPrefixes2
            foreach (var prefix in specialPrefixes2)
            {
                if (processedMatch.StartsWith(prefix))
                {
                    processedMatch = processedMatch.Substring(prefix.Length); // Trim the whole prefix
                    break;
                }
            }

            var processedMatches = new List<string> { processedMatch };

            // Additional processing for specific endings
            if (processedMatch.EndsWith(".probe"))
            {
                processedMatches.Add(processedMatch.Replace(".probe", ".scene"));
                processedMatches.Add(processedMatch.Replace(".probe", ".ocean"));
            }
            else if (processedMatch.EndsWith(".atmos"))
            {
                processedMatches.Add(processedMatch.Replace(".atmos", ".cdata"));
            }

            // Append UUID or UserSuppliedPathPrefix if present
            if (!string.IsNullOrEmpty(UUIDFoundInPath))
            {
                processedMatches.AddRange(processedMatches.ToList().Select(pm => UUIDFoundInPath + pm));
            }
            if (!string.IsNullOrEmpty(UserSuppliedPathPrefix))
            {
                processedMatches.AddRange(processedMatches.ToList().Select(pm => UserSuppliedPathPrefix + pm));
            }

            // Append GuessedUUID if not empty and the checkbox is checked
            if (!string.IsNullOrEmpty(GuessedUUID))
            {
                processedMatches.AddRange(processedMatches.ToList().Select(pm => GuessedUUID + pm));
            }

            // Add all processed matches to the concurrent bag
            foreach (var finalMatch in processedMatches)
            {
                allProcessedMatches.Add(finalMatch);
            }
        }




        private async Task TryMapSceneFile(string directoryPath)
        {
            // Check if CurrentUUID is already set; if yes, skip the function
            if (!string.IsNullOrEmpty(CurrentUUID))
            {
                Main.LogDebugInfo("Archive Unpacker: CurrentUUID is already set, skipping scene file mapping.");
                return;  // Exit the function early
            }

            Stopwatch SceneFileLookupStopwatch = Stopwatch.StartNew();
            Main.LogDebugInfo($"Archive Unpacker: Unmapped file detected in: {directoryPath} - Checking if it's a known scene file in lookup table");

            string helperFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dependencies\\scene_file_mapper_helper.txt");

            if (!File.Exists(helperFilePath))
            {
                Main.LogDebugInfo("Archive Unpacker: Helper file not found.");
                return;
            }

            Main.LogDebugInfo("Archive Unpacker: Helper file found, processing mappings.");

            var fileMappings = new Dictionary<string, string>();
            foreach (var line in File.ReadAllLines(helperFilePath))
            {
                var parts = line.Split(new[] { ':' }, 2);
                if (parts.Length == 2)
                {
                    string hashPart = parts[0].Trim();
                    string pathPart = parts[1].Trim();
                    fileMappings[hashPart] = pathPart;
                }
            }

            var filesInRootDirectory = Directory.EnumerateFiles(directoryPath, "*.*", SearchOption.TopDirectoryOnly);

            foreach (var filePath in filesInRootDirectory)
            {
                string fileName = Path.GetFileNameWithoutExtension(filePath);
                if (fileMappings.TryGetValue(fileName, out var newRelativePath))
                {
                    var newFilePath = Path.Combine(directoryPath, newRelativePath);
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(newFilePath)); // Ensure the directory exists
                        File.Move(filePath, newFilePath); // Attempt to move the file
                    }
                    catch (Exception ex)
                    {
                        Main.LogDebugInfo($"Archive Unpacker: Error renaming file from {filePath} to {newFilePath}: {ex.Message}");
                    }
                }
            }

            SceneFileLookupStopwatch.Stop(); // Stop timing the extraction
            Main.LogDebugInfo($"Archive Unpacker: Mapping Stage 4 Complete - Scene filename lookup (Time Taken {SceneFileLookupStopwatch.ElapsedMilliseconds}ms)");
        }


        public void CheckForUUID()
        {
            // Define a regex pattern for the UUID format 8-8-8-8, possibly followed by underscores and other characters
            string uuidPattern = @"\b([a-f0-9]{8}-[a-f0-9]{8}-[a-f0-9]{8}-[a-f0-9]{8})(?:_[\w]*)?\b";

            // Initialize a variable to hold any found UUID temporarily
            string tempUUID = string.Empty;

            // Check ArchiveUnpackerPathTextBox for a UUID
            Match match = Regex.Match(ArchiveUnpackerPathTextBox.Text.ToLower(), uuidPattern);
            if (!string.IsNullOrEmpty(ArchiveUnpackerPathTextBox.Text) && !match.Success)
            {
                // If there's a string but no UUID, save it as UserSuppliedPath in lowercase
                UserSuppliedPathPrefix = ArchiveUnpackerPathTextBox.Text.ToLower();
            }

            if (match.Success)
            {
                // Save the found UUID, ignoring any suffix
                tempUUID = match.Groups[1].Value.ToLower();
                // If a UUID is found, save it as UserSuppliedUUID in lowercase, prepended and appended as specified
                UserSuppliedPathPrefix = "objects/" + tempUUID + "/";
            }

            // Check currentFilePath for a UUID in lowercase
            match = Regex.Match(currentFilePath.ToLower(), uuidPattern);
            if (match.Success)
            {
                // Save the found UUID, ignoring any suffix
                tempUUID = match.Groups[1].Value.ToLower();
                // If a UUID is found in currentFilePath, save it as UUIDFoundInPath in lowercase, prepended and appended as specified
                UUIDFoundInPath = "objects/" + tempUUID + "/";
            }

            // If any UUID was found, save it to CurrentUUID
            if (!string.IsNullOrEmpty(tempUUID))
            {
                CurrentUUID = tempUUID.ToUpper();
            }

            Main.LogDebugInfo($"UUID Check: UUIDFoundInPath set to {UUIDFoundInPath}, CurrentUUID set to {CurrentUUID}, UserSuppliedPathPrefix set to {UserSuppliedPathPrefix}");
        }


        private int ComputeAFSHash(string text)
        {
            unchecked
            {
                int hashOfPath = 0;
                foreach (char ch in text)
                    hashOfPath = hashOfPath * 37 + ch;
                Main.LogDebugInfo($"Computed Hash: {hashOfPath} for Text: {text}");

                return hashOfPath;
            }
        }

        private static void UncompressFile(string compressedFilePath, string extractionFolderPath)
        {
            try
            {
                ZipFile.ExtractToDirectory(compressedFilePath, extractionFolderPath);
            }
            catch (Exception ex)
            {
                CustomLogger.LoggerAccessor.LogInfo($"[File Uncompress] - An error occurred: {ex}");
            }
        }


        private void ArchiveUnpackerTextBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            // Get the text from the MappedOutputDirectoryTextBox
            string path = Main._settings.MappedOutputDirectory;

            // Check if the path is a valid directory, if not create it
            if (!Directory.Exists(path))
            {
                Directory.CreateDirectory(path);
            }

            // Open the directory in File Explorer
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true,
                Verb = "open"
            });
        }

        private void ArchiveCreatorTextBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            // Get the text from the BarSdatSharcOutputDirectoryTextBox
            string path = Main._settings.BarSdatSharcOutputDirectory;

            // Check if the path is a valid directory, if not create it
            if (!Directory.Exists(path))
            {
                Directory.CreateDirectory(path);
            }

            // Open the directory in File Explorer
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true,
                Verb = "open"
            });
        }

        private void CheckBoxArchiveCreatorRenameCDN_Checked(object sender, RoutedEventArgs e)
        {
            if (CheckBoxArchiveCreatorRenameLocal.IsChecked == true)
            {
                CheckBoxArchiveCreatorRenameLocal.IsChecked = false;
            }
        }

        private void CheckBoxArchiveCreatorRenameCDN_Unchecked(object sender, RoutedEventArgs e)
        {
            // Optionally handle when the CDN checkbox is unchecked
        }

        private void CheckBoxArchiveCreatorRenameLocal_Checked(object sender, RoutedEventArgs e)
        {
            if (CheckBoxArchiveCreatorRenameCDN.IsChecked == true)
            {
                CheckBoxArchiveCreatorRenameCDN.IsChecked = false;
            }
        }

        private void CheckBoxArchiveCreatorRenameLocal_Unchecked(object sender, RoutedEventArgs e)
        {
            // Optionally handle when the Local checkbox is unchecked
        }

        // Handlers used in this tab's XAML that live elsewhere.
        private void ClearListHandler(object sender, RoutedEventArgs e) => Main.ClearListHandler(sender, e);
    }
}
