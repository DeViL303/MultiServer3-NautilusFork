using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;
using System.Diagnostics;
using System.IO;
using ColorPicker;
using System.Windows.Media.Imaging;

namespace Nautilus2027
{
    // "Settings" tab.
    public partial class SettingsTab : UserControl
    {
        private static MainWindow Main => MainWindow.Instance;

        public SettingsTab()
        {
            InitializeComponent();
        }

        // Fill this tab's controls from the saved settings (called once at startup).
        internal void ApplySettings(AppSettings settings)
        {
            BuildTabRows(settings);
            ShowThemeHex(Main.ThemeColor);
            _loadingScale = true;
            UiScaleCombo.SelectedItem = UiScaleCombo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == settings.UiScalePercent.ToString()) ?? UiScaleCombo.Items[0];
            _loadingScale = false;
            ToggleSwitchLiteCatalogue.IsChecked = settings.LiteCatalogueEnabled;
            switch (settings.SaveDebugLogToggle)
            {
                case SaveDebugLog.True:
                    ToggleSwitchDebugLogEnable.IsChecked = true;
                    break;
                case SaveDebugLog.False:
                    ToggleSwitchDebugLogEnable.IsChecked = false;
                    break;
            }
            ToggleSwitchOfflinePshome.IsChecked = settings.UseOnlineCatalogue; // Apply offline mode setting
        }

        private void ToggleSwitchLiteCatalogue_Checked(object sender, RoutedEventArgs e)
        {
            Main._settings.LiteCatalogueEnabled = ToggleSwitchLiteCatalogue.IsChecked == true;
            SettingsManager.SaveSettings(Main._settings);
        }


        private void ToggleSwitchOfflineCheckedChanged(object sender, RoutedEventArgs e)
        {
            // Update the setting based on the toggle switch state
            Main._settings.UseOnlineCatalogue = ToggleSwitchOfflinePshome.IsChecked == true;

            // Save settings to persist the change
            SettingsManager.SaveSettings(Main._settings);

        }


        private void CheckBoxDebugLogsEnable_Checked(object sender, RoutedEventArgs e)
        {
            if (Main._settings != null)
            {
                Main._settings.SaveDebugLogToggle = SaveDebugLog.True;
                SettingsManager.SaveSettings(Main._settings);
            }
        }

        private void CheckBoxDebugLogsEnable_UnChecked(object sender, RoutedEventArgs e)
        {
            if (Main._settings != null)
            {
                Main._settings.SaveDebugLogToggle = SaveDebugLog.False;
                SettingsManager.SaveSettings(Main._settings);
            }
        }

        private void NewColorPicker_ColorChanged(object sender, EventArgs e)
        {
            var colorPicker = sender as StandardColorPicker;
            if (colorPicker != null && !_applyingHex)
            {
                // Directly use SelectedColor as it is not nullable
                Color newColor = colorPicker.SelectedColor;
                Main._settings.ThemeColor = newColor.ToString();
                SettingsManager.SaveSettings(Main._settings);
                ShowThemeColor(newColor);
                ShowThemeHex(newColor);
            }
        }

        private void ShowThemeColor(Color color)
        {
            Main.SelectedThemeColor = new SolidColorBrush(color);

            // Assuming your icon is a resource in the project, otherwise provide a full path
            string iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dependencies\\icon.png");
            UpdateTaskbarIconWithTint(iconPath, color);
        }

        // ------------------------------------------------------------------ theme colour as a hex code

        private bool _applyingHex;      // the picker is following the hex box: its ColorChanged has nothing to add

        private static string ToHex(Color c) => $"{c.R:X2}{c.G:X2}{c.B:X2}";

        private static bool TryParseHex(string text, out Color color)
        {
            color = default;
            string hex = (text ?? "").Trim().TrimStart('#');
            if (hex.Length != 6 || !hex.All(Uri.IsHexDigit)) return false;
            int rgb = Convert.ToInt32(hex, 16);
            color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            return true;
        }

        private void ShowThemeHex(Color color) => ThemeHexBox.Text = ToHex(color);

        private void ThemeHexBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            // not a whole colour yet, or the one already in use (also when the picker filled the box in)
            if (Main?._settings == null || !TryParseHex(ThemeHexBox.Text, out Color color) || ToHex(color) == ToHex(Main.ThemeColor)) return;
            _applyingHex = true;
            try { Main.ThemeColor = color; }   // saves it and moves the picker
            finally { _applyingHex = false; }
            ShowThemeColor(color);
        }

        // Done typing: tidy the box up (no #), or put the colour in use back when it isn't a colour
        private void ThemeHexBox_LostFocus(object sender, RoutedEventArgs e) => ShowThemeHex(Main.ThemeColor);

        private void ThemeHexBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            ShowThemeHex(Main.ThemeColor);
            ThemeHexBox.SelectAll();
            e.Handled = true;
        }


        internal void UpdateTaskbarIconWithTint(string iconPath, System.Windows.Media.Color tint)
        {
            // Load the existing icon
            BitmapImage originalIcon = new BitmapImage(new Uri(iconPath));

            // Create a WriteableBitmap from the original icon
            WriteableBitmap writeableBitmap = new WriteableBitmap(originalIcon);

            // Iterate over all pixels to apply the tint only on non-transparent pixels
            writeableBitmap.Lock();
            unsafe
            {
                // Pointer to the back buffer
                IntPtr buffer = writeableBitmap.BackBuffer;
                int stride = writeableBitmap.BackBufferStride;

                // Tint strength (0-255)
                byte tintStrength = 255; // Maximum strength

                for (int y = 0; y < writeableBitmap.PixelHeight; y++)
                {
                    for (int x = 0; x < writeableBitmap.PixelWidth; x++)
                    {
                        // Calculate the pixel's position
                        int position = y * stride + x * 4;

                        // Apply tint only to non-transparent pixels
                        byte* pixel = (byte*)buffer.ToPointer() + position;
                        byte alpha = pixel[3];
                        if (alpha > 0) // This checks if the pixel is not fully transparent
                        {
                            pixel[0] = (byte)((pixel[0] * (255 - tintStrength) + tint.B * tintStrength) / 255);
                            pixel[1] = (byte)((pixel[1] * (255 - tintStrength) + tint.G * tintStrength) / 255);
                            pixel[2] = (byte)((pixel[2] * (255 - tintStrength) + tint.R * tintStrength) / 255);
                        }
                    }
                }
            }
            writeableBitmap.AddDirtyRect(new Int32Rect(0, 0, writeableBitmap.PixelWidth, writeableBitmap.PixelHeight));
            writeableBitmap.Unlock();

            // Use the WriteableBitmap as the window's icon
            Main.Icon = writeableBitmap;
            TaskbarIcon.Changed(Main);
        }


        // Explorer "Nautilus Tools" right-click menu (Shell\ShellMenuWindow.cs)
        private void ShellMenuButton_Click(object sender, RoutedEventArgs e) => ShellMenuWindow.Open(Window.GetWindow(this), firstRun: false);

        private void ViewLogButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Determine the path to the log file next to the executable
                string exeDirectory = AppDomain.CurrentDomain.BaseDirectory;
                string logFilePath = Path.Combine(exeDirectory, "logs", "debug.log");

                // Check if the log file exists
                if (File.Exists(logFilePath))
                {
                    // Use Process.Start to open the log file with the default associated application
                    Process.Start(new ProcessStartInfo(logFilePath) { UseShellExecute = true });
                }
                else
                {
                    // Show a message if the log file does not exist
                    MessageBox.Show("Log file not found.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                // Log the exception and display an error message
                Main.LogDebugInfo($"Error opening log file: {ex.Message}");
                MessageBox.Show($"Failed to open the log file. Error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // Settings Tab - Set directories


        // ------------------------------------------------------------------ interface size

        private bool _loadingScale;

        private void UiScaleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Main?._settings == null || !(UiScaleCombo.SelectedItem is ComboBoxItem item) || !int.TryParse(item.Tag as string, out int pct)) return;
            if (!_loadingScale)
            {
                Main._settings.UiScalePercent = pct;
                SettingsManager.SaveSettings(Main._settings);
                if (Main.IsLoaded) Main.ApplyUiScale();
            }
            ShowUiScaleInfo();
        }

        internal void ShowUiScaleInfo()
        {
            if (Main == null) return;
            double dpi = 1;
            try { dpi = VisualTreeHelper.GetDpi(Main).DpiScaleX; } catch (Exception) { }
            UiScaleInfo.Text = $"Windows display scale {dpi * 100:0}%, interface {Main.ResolveUiScale() * 100:0}%";
        }

        // ------------------------------------------------------------------ one row per tab: shown or hidden, order, output folder

        private sealed class OutputFolderRow
        {
            public string TabTag, Tab, Tools;      // TabTag: the TabItem.Tag in MainWindow.xaml
            public Func<AppSettings, string> Get;
            public Action<AppSettings, string> Set;
        }

        private static readonly OutputFolderRow[] OutputFolderRows =
        {
            new OutputFolderRow { TabTag = "ArchiveTool", Tab = "BAR_SDAT_SHARC", Tools = "Created, Unpacked", Get = s => s.ArchiveOutputRoot, Set = (s, v) => s.ArchiveOutputRoot = v },
            new OutputFolderRow { TabTag = "CDSTool", Tab = "CDS", Tools = "Encrypted, Decrypted", Get = s => s.CdsOutputRoot, Set = (s, v) => s.CdsOutputRoot = v },
            new OutputFolderRow { TabTag = "HCDBTool", Tab = "HCDB_SQL", Tools = "HCDB, SQL, LST (DB Editor too)", Get = s => s.HcdbOutputRoot, Set = (s, v) => s.HcdbOutputRoot = v },
            new OutputFolderRow { TabTag = "SceneList", Tab = "SceneList", Tools = "ToDeploy (TSS too)", Get = s => s.SceneListOutputRoot, Set = (s, v) => s.SceneListOutputRoot = v },
            new OutputFolderRow { TabTag = "LUACTool", Tab = "LUA_LUAC", Tools = "LUAC (compiler), LUA (decompiler)", Get = s => s.LuaOutputRoot, Set = (s, v) => s.LuaOutputRoot = v },
            new OutputFolderRow { TabTag = "ModelTool", Tab = "MDL_HKX", Tools = "MDL, HKX", Get = s => s.ModelOutputRoot, Set = (s, v) => s.ModelOutputRoot = v },
            new OutputFolderRow { TabTag = "AnimationTool", Tab = "ANI_SKN", Tools = "ANI, SKN", Get = s => s.AnimationOutputRoot, Set = (s, v) => s.AnimationOutputRoot = v },
            new OutputFolderRow { TabTag = "AtmosEffectsTool", Tab = "ATMOS_CDATA", Tools = "ATMOS, CDATA", Get = s => s.AtmosOutputRoot, Set = (s, v) => s.AtmosOutputRoot = v },
            new OutputFolderRow { TabTag = "EfxProbeTool", Tab = "EFX_PROBE", Tools = "EFX (and EFX\\Scenes), PROBE", Get = s => s.EfxOutputRoot, Set = (s, v) => s.EfxOutputRoot = v },
            new OutputFolderRow { TabTag = "AgfRigTool", Tab = "AGF_RIG", Tools = "AGF, RIG", Get = s => s.AgfRigOutputRoot, Set = (s, v) => s.AgfRigOutputRoot = v },
            new OutputFolderRow { TabTag = "AvatarTool", Tab = "AVATAR", Tools = "AVTR (where Save As starts)", Get = s => s.AvatarOutputRoot, Set = (s, v) => s.AvatarOutputRoot = v },
            new OutputFolderRow { TabTag = "Catalogue", Tab = "Catalogue", Tools = "Downloads", Get = s => s.CatalogueOutputRoot, Set = (s, v) => s.CatalogueOutputRoot = v },
            new OutputFolderRow { TabTag = "SoundbankTool", Tab = "Soundbank", Tools = "Packed, Unpacked", Get = s => s.SoundbankOutputRoot, Set = (s, v) => s.SoundbankOutputRoot = v },
        };

        private void BuildTabRows(AppSettings settings)
        {
            OutputFoldersPanel.Children.Clear();
            foreach (TabItem tab in Main.ListedTabs())
            {
                TabItem t = tab;
                var panel = new StackPanel { Orientation = Orientation.Horizontal };
                var shown = new CheckBox { IsChecked = t.Visibility == Visibility.Visible, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Show this tab" };
                shown.SetResourceReference(StyleProperty, "DarkCheckBoxStyle");
                shown.Checked += (s, e) => Main.SetTabShown(t, true);
                shown.Unchecked += (s, e) => Main.SetTabShown(t, false);
                panel.Children.Add(shown);
                panel.Children.Add(new TextBlock { Text = t.Header?.ToString(), Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Width = 140 });
                // tabs that don't write files have no folder
                var folder = OutputFolderRows.FirstOrDefault(r => r.TabTag == t.Tag?.ToString());
                if (folder != null) AddOutputFolder(panel, folder, settings);

                // looks like the buttons (DarkModeButtonSmallStyle), to show that the row can be picked up
                var row = new Border
                {
                    Tag = t, Child = panel, Height = 24, Width = 1010, HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(5, 1, 5, 1), Padding = new Thickness(5, 0, 5, 0),
                    BorderBrush = Brushes.Black, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Background = RowBack, Cursor = Cursors.SizeNS
                };
                row.MouseLeftButtonDown += TabRow_MouseLeftButtonDown;
                OutputFoldersPanel.Children.Add(row);
            }
        }

        private void AddOutputFolder(StackPanel panel, OutputFolderRow r, AppSettings settings)
        {
            var boxStyle = TryFindResource("SettingsTextBoxStyle") as Style;
            var buttonStyle = TryFindResource("DarkModeButtonSmallStyle") as Style;
            string current = r.Get(settings);
            if (string.IsNullOrWhiteSpace(current)) current = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Output", r.Tab);
            var box = new TextBox { Width = 450, Text = current, Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.IBeam, ToolTip = "Tools write to: " + r.Tools };
            if (boxStyle != null) box.Style = boxStyle;
            box.TextChanged += (s, e) =>
            {
                if (Main?._settings == null) return;
                r.Set(Main._settings, box.Text);
                SettingsManager.SaveSettings(Main._settings);
            };
            panel.Children.Add(box);
            var change = new Button { Content = "Change", Cursor = Cursors.Hand, FontSize = 12, Height = 20, Margin = new Thickness(8, 0, 0, 0), Width = 70 };
            if (buttonStyle != null) change.Style = buttonStyle;
            change.Click += (s, e) =>
            {
                var folder = FileListTools.PickFolder(Directory.Exists(box.Text) ? box.Text : AppDomain.CurrentDomain.BaseDirectory);
                if (folder != null) box.Text = folder;
            };
            panel.Children.Add(change);
            var open = new Button { Content = "Open", Cursor = Cursors.Hand, FontSize = 12, Height = 20, Margin = new Thickness(10, 0, 0, 0), Width = 60 };
            if (buttonStyle != null) open.Style = buttonStyle;
            open.Click += (s, e) => OpenOutputFolder(box.Text);
            panel.Children.Add(open);
            panel.Children.Add(new TextBlock { Text = "-> " + r.Tools, Foreground = new SolidColorBrush(Color.FromRgb(0x90, 0x90, 0x90)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), FontSize = 11 });
        }

        // Dragging a row: the rows make way as it moves, and the tabs follow when it is let go. The panel takes the mouse, not the
        // row, which would lose it each time it is moved in the panel. (Not Windows drag and drop: the tab buttons react to that.)
        private static readonly Brush RowBack = new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x18));
        private static readonly Brush RowDragBack = new SolidColorBrush(Color.FromRgb(0x40, 0x40, 0x40));
        private Border _dragRow;
        private double _dragStartY;
        private bool _dragMoving, _dragChanged;

        // the tick box, folder box and buttons keep their own clicks, so this is the rest of the row
        private void TabRow_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!OutputFoldersPanel.CaptureMouse()) return;
            _dragRow = (Border)sender;
            _dragStartY = e.GetPosition(OutputFoldersPanel).Y;
            _dragMoving = _dragChanged = false;
            _dragRow.Background = RowDragBack;
            OutputFoldersPanel.Cursor = Cursors.SizeNS;
            e.Handled = true;
        }

        private void TabRows_MouseMove(object sender, MouseEventArgs e)
        {
            if (_dragRow == null) return;
            double y = e.GetPosition(OutputFoldersPanel).Y;
            if (!_dragMoving && Math.Abs(y - _dragStartY) < 4) return;   // just a click
            _dragMoving = true;
            var rows = OutputFoldersPanel.Children;
            int from = rows.IndexOf(_dragRow);
            int to = Math.Clamp((int)Math.Floor(y / (OutputFoldersPanel.ActualHeight / rows.Count)), 0, rows.Count - 1);   // all rows are as high
            if (to == from) return;
            rows.RemoveAt(from);
            rows.Insert(to, _dragRow);
            _dragChanged = true;
            _dragRow.BringIntoView();
        }

        private void TabRows_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragRow != null) OutputFoldersPanel.ReleaseMouseCapture();   // ends in TabRows_LostMouseCapture
        }

        // let go, or interrupted (e.g. Alt+Tab): the tabs get the order the rows are in
        private void TabRows_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (_dragRow == null) return;      // a folder box or button in a row let go of the mouse
            _dragRow.Background = RowBack;
            _dragRow = null;
            OutputFoldersPanel.Cursor = null;
            if (_dragChanged) Main.SetTabOrder(OutputFoldersPanel.Children.OfType<Border>().Select(b => (TabItem)b.Tag).ToList());
        }

        private void OpenOutputFolder(string folder)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(folder)) return;
                Directory.CreateDirectory(folder);
                Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true, Verb = "open" });
            }
            catch (Exception ex)
            {
                Main.LogDebugInfo($"Settings: could not open {folder}: {ex.Message}");
                MessageBox.Show($"Error opening directory: {ex.Message}");
            }
        }

        private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = e.Uri.AbsoluteUri,
                UseShellExecute = true
            });
            e.Handled = true;
        }


        // Handlers used in this tab's XAML that live elsewhere.
    }
}
