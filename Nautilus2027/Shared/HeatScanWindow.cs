#nullable disable
using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Nautilus2027.Formats;

namespace Nautilus2027
{
    /// <summary>
    /// Checker tab, "Heat Scan...": every clothing item, portable and piece of furniture of a catalogue gets the memory it
    /// needs (MAIN_KB, HOST_KB, VRAM_KB in Metadata), read from its BAR on the CDN; furniture's own heat is compared with it
    /// in a report. See HeatScanner.
    /// </summary>
    internal sealed class HeatScanWindow : ThemedWindow
    {
        private readonly TextBox _file, _csv, _url, _parallel, _log;
        private readonly CheckBox _clothing, _portables, _furniture, _again;
        private string _csvAuto = "";     // the CSV last filled in for the catalogue (replaced when the catalogue changes, unless edited)
        private readonly ProgressBar _bar = new ProgressBar { Height = 14, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 8, 0, 4) };
        private readonly TextBlock _status = new TextBlock { Foreground = DimText, TextWrapping = TextWrapping.Wrap };
        private readonly Button _start, _stop, _close;
        private CancellationTokenSource _cts;
        private Task _running;
        private DateTime _began;
        private bool _closeWhenDone;

        public HeatScanWindow(string catalogue = null)
        {
            Title = "Item Memory (Heat) Scan";
            Width = 900;
            Height = 700;
            MinWidth = 640;
            MinHeight = 460;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.CanResize;

            var root = new DockPanel { Margin = new Thickness(12) };
            var top = new StackPanel();
            top.Children.Add(new TextBlock
            {
                Text = "Works out how much main, host and video memory each clothing item, portable and piece of furniture of a catalogue needs: its object.bar is downloaded from the CDN, " +
                       "extracted and mapped by the Archive tab, every texture (.dds) and the lod1 models added up, then the download and files are deleted.\n" +
                       "Every item is written to the CSV as soon as it is done, and items already in it (or already with values in the catalogue) are skipped, so a scan carries on where the last one stopped. " +
                       "At the end (or when you stop) a new catalogue is written next to the one you picked, with MAIN_KB, HOST_KB and VRAM_KB for each item; the one you picked is not changed. " +
                       "Furniture keeps its own heat (MAIN_HEAT...): \"NAME furniture heat.csv\" compares it with what each piece measured.",
                Foreground = Brushes.White,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10),
            });

            _file = Box(catalogue ?? "", "The catalogue: an .hcdb, or its SQL (SQLite) file.");
            var browse = AppButton("Browse...", (s, e) => Browse());
            top.Children.Add(Row("Catalogue:", _file, browse));
            _csv = Box("", "The CSV to carry on in: found for the catalogue (its NAME.heat.csv, or the one from before a scan renamed it to NAME (1)); pick another to carry on in that one.");
            top.Children.Add(Row("CSV:", _csv, AppButton("Browse...", (s, e) => BrowseCsv())));
            _file.TextChanged += (s, e) => FillCsv();
            FillCsv();
            _url = Box(new HeatScanOptions().UrlPattern, "Where each item's archive is; {uuid} (or UUID_HERE) is the item's id.");
            top.Children.Add(Row("Item URL:", _url, null));

            var opts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
            _clothing = AppCheckBox("Clothing", true);
            _portables = AppCheckBox("Portables", true);
            _furniture = AppCheckBox("Furniture", true);
            _furniture.ToolTip = "Furniture gets MAIN_KB / HOST_KB / VRAM_KB too; its own heat is not changed. The report compares the two.";
            _again = AppCheckBox("Also items that already have values", false);
            _again.ToolTip = "Scan items again that already have MAIN_KB / HOST_KB / VRAM_KB in the catalogue. Items already in the CSV are still not scanned again: rename the CSV to start over.";
            foreach (var c in new[] { _clothing, _portables, _furniture, _again }) { c.Margin = new Thickness(0, 0, 18, 0); c.VerticalAlignment = VerticalAlignment.Center; opts.Children.Add(c); }
            opts.Children.Add(new TextBlock { Text = "Downloads at once:", Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            _parallel = Box("8", "1 to 32 items at the same time.");
            _parallel.Width = 46;
            opts.Children.Add(_parallel);
            top.Children.Add(opts);
            top.Children.Add(_bar);
            top.Children.Add(_status);
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            _start = AppButton("Start", async (s, e) => await StartAsync());
            _stop = AppButton("Stop", (s, e) => _cts?.Cancel());
            _close = AppButton("Close", (s, e) => Close());
            _stop.IsEnabled = false;
            foreach (var b in new[] { _start, _stop, _close }) { b.MinWidth = 80; b.Margin = new Thickness(8, 0, 0, 0); buttons.Children.Add(b); }
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);

            _log = new TextBox
            {
                IsReadOnly = true, TextWrapping = TextWrapping.NoWrap, AcceptsReturn = true, Margin = new Thickness(0, 8, 0, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = PanelBack, Foreground = Brushes.White, FontFamily = new FontFamily("Consolas"), FontSize = 12,
            };
            root.Children.Add(_log);
            Body = root;
        }

        private TextBox Box(string text, string tip)
        {
            var b = new TextBox { Text = text, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center, MinHeight = 23 };
            if (AppStyle("Sha1TextBoxStyle") is Style st) b.Style = st;
            return b;
        }

        private static FrameworkElement Row(string label, TextBox box, Button button)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var t = new TextBlock { Text = label, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            g.Children.Add(t);
            Grid.SetColumn(box, 1); g.Children.Add(box);
            if (button != null) { button.Margin = new Thickness(8, 0, 0, 0); Grid.SetColumn(button, 2); g.Children.Add(button); }
            return g;
        }

        private void Browse()
        {
            var d = new OpenFileDialog { Title = "Catalogue to scan", Filter = "Catalogues (*.hcdb;*.sql;*.sqlite;*.db)|*.hcdb;*.sql;*.sqlite;*.db|All files (*.*)|*.*" };
            if (d.ShowDialog(this) == true) _file.Text = d.FileName;
        }

        /// <summary>The CSV box follows the catalogue (HeatScanner.FindCsv) until it is changed by hand.</summary>
        private void FillCsv()
        {
            if (_csv == null || _csv.Text != _csvAuto) return;
            string f = _file.Text.Trim().Trim('"');
            _csvAuto = f.Length > 0 && File.Exists(f) ? HeatScanner.FindCsv(Path.GetFullPath(f)) : "";
            _csv.Text = _csvAuto;
        }

        private void BrowseCsv()
        {
            string cur = _csv.Text.Trim().Trim('"');
            var d = new OpenFileDialog
            {
                Title = "CSV to carry on in", Filter = "Heat scan CSV (*.heat.csv)|*.heat.csv|CSV files (*.csv)|*.csv|All files (*.*)|*.*", CheckFileExists = false,
                InitialDirectory = Directory.Exists(Path.GetDirectoryName(cur) ?? "") ? Path.GetDirectoryName(cur) : null,
            };
            if (d.ShowDialog(this) == true) _csv.Text = d.FileName;
        }

        private void Write(string line)
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => Write(line))); return; }
            string stamped = DateTime.Now.ToString("HH:mm:ss") + "  " + line;
            if (_log.LineCount > 2000) _log.Text = _log.Text.Substring(_log.Text.Length / 2);
            _log.AppendText(stamped + Environment.NewLine);
            _log.ScrollToEnd();
            MainWindow.Instance?.LogDebugInfo("[Heat] " + line);
        }

        private void Show(HeatScanProgress p)
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => Show(p))); return; }
            int left = p.Total - p.Skipped;
            _bar.Maximum = Math.Max(1, left);
            _bar.Value = p.Done;
            string eta = "";
            double secs = (DateTime.Now - _began).TotalSeconds;
            if (p.Done > 5 && secs > 3)
            {
                double rate = p.Done / secs;
                TimeSpan t = TimeSpan.FromSeconds((left - p.Done) / Math.Max(rate, 0.001));
                eta = $", {rate:0.0} items/s, about {(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00} left";
            }
            _status.Text = $"{p.Done} of {left} done ({p.Skipped} were already in the CSV): {p.Ok} ok, {p.NotFound} not on the CDN, {p.Failed} failed; " +
                           $"{p.Fetched / 1048576.0:0.0} MB downloaded{eta}";
        }

        private async Task StartAsync()
        {
            string file = _file.Text.Trim().Trim('"');
            if (!File.Exists(file)) { Write("Pick a catalogue first (.hcdb or .sql)."); return; }
            if (!int.TryParse(_parallel.Text.Trim(), out int par) || par < 1 || par > 32) { Write("Downloads at once: a number from 1 to 32."); return; }
            if (!_url.Text.Contains("{uuid}") && !_url.Text.Contains("UUID_HERE")) { Write("The item URL needs {uuid} (or UUID_HERE) where the item's id goes."); return; }
            var o = new HeatScanOptions
            {
                CataloguePath = Path.GetFullPath(file), UrlPattern = _url.Text.Trim(), Clothing = _clothing.IsChecked == true, Portables = _portables.IsChecked == true,
                Furniture = _furniture.IsChecked == true, Again = _again.IsChecked == true, Parallel = par,
            };
            if (!o.Clothing && !o.Portables && !o.Furniture) { Write("Tick Clothing, Portables, Furniture or any of them."); return; }
            string csv = _csv.Text.Trim().Trim('"');
            if (csv.Length == 0) csv = HeatScanner.FindCsv(o.CataloguePath);
            if (!csv.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || !Directory.Exists(Path.GetDirectoryName(Path.GetFullPath(csv)) ?? "")) { Write("The CSV: a .csv file in a folder that exists."); return; }
            o.CsvPath = Path.GetFullPath(csv);
            _cts = new CancellationTokenSource();
            SetRunning(true);
            _began = DateTime.Now;
            var scanner = new HeatScanner { Log = Write, Progress = Show };
            Write($"Scanning {Path.GetFileName(o.CataloguePath)} (CSV: {o.CsvPath}" + (File.Exists(o.CsvPath) ? ", carrying on)" : ", new)"));
            try
            {
                _running = Task.Run(() => scanner.RunAsync(o, _cts.Token));
                await _running;
                Write(_cts.IsCancellationRequested ? "Stopped." : "Done.");
            }
            catch (Exception ex) { Write("The scan stopped with an error: " + ex.Message); }
            finally
            {
                _running = null;
                SetRunning(false);
                _cts.Dispose(); _cts = null;
                if (_closeWhenDone) Close();
            }
        }

        private void SetRunning(bool on)
        {
            _start.IsEnabled = !on;
            _stop.IsEnabled = on;
            foreach (UIElement c in new UIElement[] { _file, _csv, _url, _parallel, _clothing, _portables, _furniture, _again }) c.IsEnabled = !on;
        }

        /// <summary>A scan is running (1.40: the main window asks before closing Nautilus).</summary>
        internal bool IsScanning => _running != null;
        private Action _afterClose;

        /// <summary>Stops the running scan; once it has written its catalogue this window closes and then runs <paramref name="after"/>.</summary>
        internal void StopThenClose(Action after)
        {
            _afterClose = after;
            if (_running == null) { Close(); return; }
            _cts?.Cancel();
            _closeWhenDone = true;
            _stop.IsEnabled = false; _close.IsEnabled = false;
            Write("Stopping: writing the new catalogue, then this window and Nautilus close.");
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            var after = _afterClose;
            _afterClose = null;
            if (after != null) Dispatcher.BeginInvoke(after);
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_running != null)
            {
                if (MessageBox.Show(this, "A scan is running. Stop it? What is done so far is kept in the CSV and written to the new catalogue.", Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                { e.Cancel = true; return; }
                _cts?.Cancel();
                e.Cancel = true;            // closes when the scan has written its catalogue
                _closeWhenDone = true;
                _stop.IsEnabled = false; _close.IsEnabled = false;
                Write("Stopping: writing the new catalogue, then this window closes.");
                return;
            }
            base.OnClosing(e);
        }
    }
}
