using System;
using System.Linq;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.IO;
using System.Threading;
using HomeTools.AFS;
using CustomLogger;

namespace Nautilus2027
{
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        internal static bool DeployHCDBFlag = false;
        internal static bool DeploySceneListFlag = false;
        private FileScannerStandalone fileScanner;
        // The single main window; tabs use this to reach shared state.
        internal static MainWindow Instance { get; private set; } = null!;

        public MainWindow()
        {
            Instance = this;
            InitializeComponent();

            if (!ShellHost.IsWorker) CatalogueTabView.InitializeWebView2();   // not needed by right-click background jobs

            Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);

            LoggerAccessor.SetupLogger("Nautilus2027", Directory.GetCurrentDirectory());
            fileScanner = new FileScannerStandalone(CheckerTabView.Sha1TextBox);

            DataContext = this;
            // Load settings when the window initializes
            _settings = SettingsManager.LoadSettings();

            // Convert the theme color from settings to a Color object
            Color themeColor = (Color)ColorConverter.ConvertFromString(_settings.ThemeColor);

            // Convert the theme color to a SolidColorBrush
            _selectedThemeColor = new SolidColorBrush(themeColor);

            // Apply the theme color to the UI
            ApplySettingsToUI();

            // Update the taskbar icon with the theme color from settings
            TaskbarIcon.Attach(this);
            SettingsTabView.UpdateTaskbarIconWithTint(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dependencies\\icon.png"), themeColor);

            AFSClass.MapperHelperFolder = Directory.GetCurrentDirectory();

            if (!ShellHost.IsWorker) _ = new Timer(AFSClass.ScheduledUpdate, null, TimeSpan.Zero, TimeSpan.FromMinutes(1440));

            logFlushTimer = new Timer(_ => FlushLogBuffer(), null, Timeout.Infinite, Timeout.Infinite);
            // the format tools' detailed debug log goes to logs\debug.log, only while "Enable Debug Logs" is on
            Nautilus2027.Formats.DebugLog.IsEnabled = () => _settings != null && _settings.SaveDebugLogToggle == SaveDebugLog.True;
            Nautilus2027.Formats.DebugLog.Sink = LogDebugInfo;

            DbEditorTabView.InitializeComboBoxEventHandlers();
            // the archive tool's start-up defaults (were set on Loaded, which a right-click background job never gets),
            // then every tool's remembered options on top (Shared\UiStateStore.cs): the window and right-click jobs use them
            ArchiveToolTabView.MainWindow_Loaded(this, null);
            UiStateStore.AttachToolOptions(this);
            this.Loaded += (s, e) => ApplyUiScale();
            this.Closing += MainWindow_Closing;
            SetupDragTabSwitching();
            // job temp folders a killed job left behind (Shared\AppTemp.cs): a day old or more
            System.Threading.Tasks.Task.Run(AppTemp.CleanStale);
            // Explorer right-click menu: on first run ask whether to add it (Shell\ShellMenuWindow.cs)
            this.ContentRendered += (s, e) => ShellMenuWindow.OnMainWindowShown(this);
            // right-click > Nautilus Tools > Edit in Nautilus on an .AVTR
            if (ShellHost.AvatarToEdit != null)
            {
                // asked for by name, so shown even when it is hidden in Settings
                foreach (TabItem tab in ListedTabs().Where(t => ReferenceEquals(t.Content, AvatarTabView))) tab.Visibility = Visibility.Visible;
                SelectLastUsedTab(RememberLastTabUsed.AvatarTool);
                this.ContentRendered += (s, e) => AvatarTabView.OpenFile(ShellHost.AvatarToEdit);
            }

            SceneListTabView.txtSceneType.SelectedItem = SceneListTabView.txtSceneType.Items.OfType<ComboBoxItem>().FirstOrDefault(item => item.Content.ToString() == "GlobalSpace");
            SceneListTabView.txtdHost.SelectedItem = SceneListTabView.txtdHost.Items.OfType<ComboBoxItem>().FirstOrDefault(item => item.Content.ToString() == "en-US");
        }


        // Title BAR Controls

        private void Minimize_Click(object sender, RoutedEventArgs e)
        {
            this.WindowState = System.Windows.WindowState.Minimized;
        }

        private void Maximize_Click(object sender, RoutedEventArgs e)
        {

        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
                this.DragMove();
        }

        public event PropertyChangedEventHandler? PropertyChanged = delegate { };

        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private void TabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_movingTabs) return;   // not the user picking a tab
            if (e.Source is TabControl && e.AddedItems.Count > 0)
            {
                // Assuming each TabItem's Tag property is set to the corresponding enum value
                var selectedTab = (TabItem)e.AddedItems[0];
                if (Enum.TryParse<RememberLastTabUsed>(selectedTab.Tag.ToString(), out var lastTabUsed))
                {
                    _settings.LastTabUsed = lastTabUsed;
                    SettingsManager.SaveSettings(_settings);
                }
            }
        }

        // Tab-level handlers (attached to the TabItem itself) forwarded to the tab.
        private void Path2HashTabItem_Drop(object sender, DragEventArgs e) => Path2HashTabView.Path2HashTabItem_Drop(sender, e);
        private void SceneIDTabItem_Drop(object sender, DragEventArgs e) => SceneIdsTabView.SceneIDTabItem_Drop(sender, e);

        // ------------------------------------------------------------------ drag files over a tab button for 2 s: that tab opens

        private TabItem _dragHoverTab;
        // 1.40: closing Nautilus ends the process (App.xaml.cs). A Heat Scan still running is asked about first and, when it
        // is to stop, writes what it has done before Nautilus closes.
        private bool _closeAfterScan;
        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (e.Cancel || ShellHost.IsWorker) return;
            var scan = OwnedWindows.OfType<HeatScanWindow>().FirstOrDefault(w => w.IsScanning);
            if (scan == null) return;
            e.Cancel = true;
            if (_closeAfterScan) return;   // already stopping: closes when the scan has written its catalogue
            if (MessageBox.Show(this, "A Heat Scan is running. Stop it and close Nautilus? What it has done so far is kept in the CSV and written to the new catalogue first.",
                    "Nautilus", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _closeAfterScan = true;
            scan.StopThenClose(() => Close());
        }

        private System.Windows.Threading.DispatcherTimer _dragHoverTimer;

        /// <summary>
        /// While files are dragged over the window, holding them over another tab's button for 2 seconds switches to that tab
        /// (so they can be dropped on it). The tab buttons accept the drag only for this (no drop on them, except the tabs
        /// that always took drops on their button: SceneIDs, Path2Hash); what is inside the tabs is unchanged.
        /// </summary>
        private void SetupDragTabSwitching()
        {
            _dragHoverTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _dragHoverTimer.Tick += (s, e) =>
            {
                _dragHoverTimer.Stop();
                if (_dragHoverTab != null && !_dragHoverTab.IsSelected && _dragHoverTab.IsEnabled && _dragHoverTab.Visibility == Visibility.Visible)
                    MainTabControl.SelectedItem = _dragHoverTab;
            };
            foreach (TabItem tab in MainTabControl.Items.OfType<TabItem>())
            {
                bool ownDrop = tab.AllowDrop;      // these tabs take drops on their button themselves
                // AllowDrop is inherited through the tab's content: keep the content as it was (no drops unless it says so)
                if (!ownDrop && tab.Content is UIElement content && content.ReadLocalValue(UIElement.AllowDropProperty) == DependencyProperty.UnsetValue)
                    content.AllowDrop = false;
                tab.AllowDrop = true;
                TabItem t = tab;
                tab.DragEnter += (s, e) => DragOverTab(t, e, ownDrop);
                tab.DragOver += (s, e) => DragOverTab(t, e, ownDrop);
                tab.DragLeave += (s, e) =>
                {
                    Point p = e.GetPosition(t);
                    bool inside = p.X >= 0 && p.Y >= 0 && p.X < t.ActualWidth && p.Y < t.ActualHeight;
                    if (!inside && ReferenceEquals(_dragHoverTab, t)) StopDragHover();
                };
                if (!ownDrop)
                    tab.Drop += (s, e) => { StopDragHover(); e.Handled = true; };
            }
            // a drop anywhere (or a cancelled drag) ends the wait
            PreviewDrop += (s, e) => StopDragHover();
            PreviewDragLeave += (s, e) =>
            {
                Point p = e.GetPosition(this);
                if (p.X < 0 || p.Y < 0 || p.X >= ActualWidth || p.Y >= ActualHeight) StopDragHover();
            };
        }

        private void DragOverTab(TabItem tab, DragEventArgs e, bool ownDrop)
        {
            if (!ReferenceEquals(_dragHoverTab, tab))
            {
                _dragHoverTab = tab;
                _dragHoverTimer.Stop();
                if (!tab.IsSelected) _dragHoverTimer.Start();
            }
            if (!ownDrop)
            {
                e.Effects = DragDropEffects.None;   // the button only switches tabs: nothing is dropped on it
                e.Handled = true;
            }
        }

        private void StopDragHover()
        {
            _dragHoverTimer?.Stop();
            _dragHoverTab = null;
        }
    }
}
