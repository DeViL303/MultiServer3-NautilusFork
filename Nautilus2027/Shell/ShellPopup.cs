#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Nautilus2027
{
    /// <summary>
    /// The small Nautilus-styled box in the bottom-right corner while a right-click job runs in the background: "Please wait",
    /// then "Done" (click it to show the result in Explorer) or what went wrong (click it for the log). It never takes the
    /// keyboard focus and closes by itself, except after CDS encryption: then it stays open with each original file's SHA1
    /// (needed in the scene / object listing) and Copy buttons, until closed with its X.
    /// </summary>
    internal sealed class ShellPopup : Window
    {
        private static ShellPopup _instance;
        public static Color Theme = Color.FromRgb(0xE6, 0x1E, 0x1E);

        private static readonly Brush Dim = Frozen(Color.FromRgb(0xA0, 0xA0, 0xA0));
        private static readonly Brush Panel = Frozen(Color.FromRgb(0x1B, 0x1B, 0x1B));

        private readonly TextBlock _message = new TextBlock { Foreground = Brushes.White, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        private readonly TextBlock _detail = new TextBlock { Foreground = Dim, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        private readonly ProgressBar _bar = new ProgressBar { Height = 4, IsIndeterminate = true, BorderThickness = new Thickness(0), Margin = new Thickness(0, 8, 0, 0) };
        private readonly StackPanel _hashes = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        private readonly Button _close;
        private readonly DispatcherTimer _closeTimer = new DispatcherTimer();
        private string _clickPath;

        /// <summary>True while the box is on screen.</summary>
        public static bool IsOpen => _instance != null;

        /// <summary>Shows (or updates) the "Please wait" box.</summary>
        public static void Working(string message, string detail)
        {
            var p = Get();
            p._closeTimer.Stop();
            p._clickPath = null;
            p.Cursor = Cursors.Arrow;
            p._close.Visibility = Visibility.Visible;   // 1.40: while working, the X stops the job (it asks first)
            p._close.ToolTip = "Stop this job";
            p._hashes.Visibility = Visibility.Collapsed;
            p._hashes.Children.Clear();
            p._bar.Visibility = Visibility.Visible;
            p._bar.IsIndeterminate = true;
            p.Set(message, detail);
        }

        /// <summary>
        /// Shows the step a running job is on in the "Please wait" box's second line (nothing when the box isn't showing
        /// "Please wait"). UI thread only (ShellRun.Progress gets there from any thread).
        /// </summary>
        public static void Step(string detail)
        {
            var p = _instance;
            if (p == null || p._bar.Visibility != Visibility.Visible || string.IsNullOrEmpty(detail)) return;
            p._detail.Text = detail;
            p._detail.ToolTip = detail;
        }

        /// <summary>Shows the result for a few seconds; a click opens <paramref name="clickPath"/> (selected in Explorer).</summary>
        public static void Finished(string message, string detail, string clickPath, TimeSpan stay)
        {
            var p = ShowResult(message, detail, clickPath);
            p._closeTimer.Interval = stay;
            p._closeTimer.Start();
        }

        /// <summary>
        /// Shows the result with a row per file: its name, the SHA1 of the original (unencrypted) file and a Copy button.
        /// Stays open until closed.
        /// </summary>
        public static void FinishedWithHashes(string message, string detail, string clickPath, IList<(string File, string Sha1)> hashes)
        {
            var p = ShowResult(message, detail, clickPath);
            p._hashes.Children.Clear();
            p._hashes.Children.Add(new TextBlock { Text = "SHA1 of the original file" + (hashes.Count == 1 ? "" : "s") + ":", Foreground = Dim, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) });

            var rows = new StackPanel();
            foreach (var h in hashes) rows.Children.Add(p.HashRow(h.File, h.Sha1));
            p._hashes.Children.Add(new ScrollViewer
            {
                Content = rows,
                MaxHeight = 260,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            });
            if (hashes.Count > 1)
            {
                var all = p.SmallButton("Copy All");
                all.HorizontalAlignment = HorizontalAlignment.Right;
                all.Margin = new Thickness(0, 6, 0, 0);
                all.ToolTip = "Copy every file name and SHA1, one per line";
                all.Click += (s, e) => CopyText(all, string.Join(Environment.NewLine, hashes.Select(h => h.File + " " + h.Sha1)));
                p._hashes.Children.Add(all);
            }
            p._hashes.Visibility = Visibility.Visible;
        }

        public static void CloseNow()
        {
            _instance?.Close();
        }

        private static ShellPopup ShowResult(string message, string detail, string clickPath)
        {
            var p = Get();
            p._closeTimer.Stop();
            p._clickPath = clickPath;
            p.Cursor = clickPath != null ? Cursors.Hand : Cursors.Arrow;
            p._bar.IsIndeterminate = false;
            p._bar.Visibility = Visibility.Collapsed;
            p._close.Visibility = Visibility.Visible;
            p._close.ToolTip = "Close";
            p._hashes.Visibility = Visibility.Collapsed;
            p._hashes.Children.Clear();
            p.Set(message, detail);
            return p;
        }

        private static ShellPopup Get()
        {
            if (_instance == null)
            {
                _instance = new ShellPopup();
                _instance.Show();
            }
            return _instance;
        }

        private ShellPopup()
        {
            try { Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Nautilus2027;component/Themes/Styles.xaml", UriKind.Relative) }); }
            catch (Exception) { }   // still works unstyled

            Title = "Nautilus Tools";
            Width = 400;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = SystemParameters.WorkArea.Right - Width - 8;
            Top = SystemParameters.WorkArea.Bottom - 120;

            var theme = new SolidColorBrush(Theme);
            _bar.Foreground = theme;
            _bar.Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A));

            _close = new Button
            {
                Content = "\u2715", Width = 22, Height = 22, Padding = new Thickness(0), FontSize = 11, Cursor = Cursors.Hand,
                Background = Brushes.Transparent, Foreground = Dim, BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, ToolTip = "Close", Focusable = false,
            };
            _close.Click += (s, e) =>
            {
                if (_bar.Visibility == Visibility.Visible && ShellHost.IsWorker) ShellHost.AskStop();   // a job is running
                else Close();
            };

            var head = new DockPanel();
            DockPanel.SetDock(_close, Dock.Right);
            head.Children.Add(_close);
            head.Children.Add(new TextBlock { Text = "Nautilus Tools", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(head);
            text.Children.Add(_message);
            text.Children.Add(_detail);
            text.Children.Add(_bar);
            text.Children.Add(_hashes);

            var row = new DockPanel();
            var icon = LoadIcon();
            if (icon != null)
            {
                var image = new Image { Source = icon, Width = 32, Height = 32, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
                DockPanel.SetDock(image, Dock.Left);
                row.Children.Add(image);
            }
            row.Children.Add(text);

            Content = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x24, 0x24, 0x24)),
                BorderBrush = theme,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(14, 10, 10, 12),
                Margin = new Thickness(8),
                Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = 0.5 },
                Child = row,
            };

            SizeChanged += (s, e) => PlaceInCorner();
            // a click on the message (not on a button or a SHA1 box) opens the result
            _message.MouseLeftButtonUp += (s, e) => OnClick();
            _detail.MouseLeftButtonUp += (s, e) => OnClick();
            if (icon != null) ((Image)row.Children[0]).MouseLeftButtonUp += (s, e) => OnClick();
            _closeTimer.Tick += (s, e) => { _closeTimer.Stop(); Close(); };
            Closed += (s, e) => { if (ReferenceEquals(_instance, this)) _instance = null; };
            SourceInitialized += (s, e) => MakeNonActivating();
        }

        private UIElement HashRow(string file, string sha1)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var texts = new StackPanel();
            texts.Children.Add(new TextBlock { Text = file, Foreground = Brushes.White, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = file });
            // a read-only box, so the SHA1 can also be selected by hand
            texts.Children.Add(new TextBox
            {
                Text = sha1, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Panel, Foreground = Dim,
                FontFamily = new FontFamily("Consolas"), FontSize = 11, Padding = new Thickness(3, 1, 3, 1), Margin = new Thickness(0, 1, 0, 0),
            });
            grid.Children.Add(texts);

            var copy = SmallButton("Copy");
            copy.Margin = new Thickness(8, 0, 0, 0);
            copy.VerticalAlignment = VerticalAlignment.Center;
            copy.ToolTip = "Copy this SHA1";
            copy.Click += (s, e) => CopyText(copy, sha1);
            Grid.SetColumn(copy, 1);
            grid.Children.Add(copy);
            return grid;
        }

        private Button SmallButton(string text)
        {
            var b = new Button { Content = text, MinWidth = 56, Height = 24, Cursor = Cursors.Hand, Focusable = false, FontSize = 12 };
            if (TryFindResource("DarkModeButtonSmallStyle") is Style st) b.Style = st;
            return b;
        }

        /// <summary>Copies to the clipboard (trying again for a moment if another program has it open) and says so on the button.</summary>
        private static void CopyText(Button button, string text)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    Clipboard.SetDataObject(text, true);   // true: stays on the clipboard after this background job closes
                    object before = button.Content;
                    button.Content = "Copied";
                    var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                    t.Tick += (s, e) => { t.Stop(); button.Content = before; };
                    t.Start();
                    return;
                }
                catch (COMException) { Thread.Sleep(50); }
                catch (Exception) { break; }
            }
            button.Content = "Couldn't copy";
        }

        private void Set(string message, string detail)
        {
            _message.Text = message ?? "";
            _detail.Text = detail ?? "";
            _detail.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void PlaceInCorner()
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 4;
            Top = area.Bottom - ActualHeight - 4;
        }

        private void OnClick()
        {
            if (_clickPath == null) return;
            try
            {
                if (File.Exists(_clickPath) || Directory.Exists(_clickPath))
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_clickPath}\"") { UseShellExecute = true });
            }
            catch (Exception) { }
            // with SHA1s shown, stay open: they may still be needed
            if (_hashes.Visibility != Visibility.Visible) Close();
        }

        private static ImageSource LoadIcon()
        {
            try
            {
                string png = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dependencies", "icon.png");
                if (!File.Exists(png)) return null;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(png);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 64;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch (Exception) { return null; }
        }

        private static Brush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        private void MakeNonActivating()
        {
            try
            {
                const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
            }
            catch (Exception) { }
        }
    }
}
