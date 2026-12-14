#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Nautilus2027.Formats;

namespace Nautilus2027
{
    /// <summary>Popup listing the waves found in the selected BNK / SBlk-compatible SMT files.</summary>
    internal sealed class BnkPreviewWindow : ThemedWindow
    {
        private readonly MediaPlayer _player = new MediaPlayer();
        private readonly string _tempDirectory = Path.Combine(Path.GetTempPath(), "Nautilus-BnkPreview", Guid.NewGuid().ToString("N"));
        private readonly TextBlock _status = new TextBlock { Foreground = DimText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        private Button _activeButton;

        public BnkPreviewWindow(IEnumerable<string> bankPaths)
        {
            Title = "BNK / SMT Audio Preview";
            Width = 820;
            Height = 680;
            MinWidth = 540;
            MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.CanResize;

            var root = new DockPanel { Margin = new Thickness(12) };
            var intro = new TextBlock
            {
                Text = "Each row is one wave found in the selected bank files. Play starts that wave; starting another wave stops the current one.",
                Foreground = Brushes.White,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10),
            };
            DockPanel.SetDock(intro, Dock.Top);
            root.Children.Add(intro);

            var footer = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 8, 0, 0) };
            var footerButtons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            // both buttons the same size and margins (overriding only one's margin let it stretch to the row's height)
            var stop = AppButton("Stop", (s, e) => StopPlayback());
            var close = AppButton("Close", (s, e) => Close());
            foreach (var b in new[] { stop, close })
            {
                b.MinWidth = 80;
                b.Margin = new Thickness(8, 6, 0, 0);
                b.VerticalAlignment = VerticalAlignment.Center;
                footerButtons.Children.Add(b);
            }
            footer.Children.Add(_status);
            footer.Children.Add(footerButtons);
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            var list = new StackPanel();
            list.Children.Add(new TextBlock
            {
                Text = "Scanning bank waves...",
                Foreground = DimText,
                Margin = new Thickness(8),
                Name = "LoadingMessage",
            });

            var scroll = new ScrollViewer
            {
                Content = list,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Background = PanelBack,
            };
            root.Children.Add(scroll);
            Body = root;

            Loaded += async (s, e) => await LoadWaveRowsAsync(bankPaths, list);

            _player.Volume = 1.0;
            _player.MediaOpened += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_activeButton != null)
                {
                    _player.Play();
                    _status.Text = "Playing preview";
                }
            }));
            _player.MediaEnded += (s, e) => Dispatcher.BeginInvoke(new Action(StopPlayback));
            _player.MediaFailed += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
            {
                string message = e.ErrorException?.Message ?? "Windows could not open this audio stream.";
                StopPlayback();
                _status.Text = "Playback failed: " + message;
            }));
            Closed += (s, e) => Cleanup();
        }

        private async Task LoadWaveRowsAsync(IEnumerable<string> bankPaths, StackPanel list)
        {
            List<BnkPreviewItem> items;
            try
            {
                items = await Task.Run(() => BnkConverter.GetPreviewItems(bankPaths));
            }
            catch (Exception ex)
            {
                list.Children.Clear();
                list.Children.Add(new TextBlock
                {
                    Text = "Could not scan the listed banks: " + ex.Message,
                    Foreground = Brushes.OrangeRed,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(8),
                });
                _status.Text = "Preview scan failed";
                return;
            }

            list.Children.Clear();
            if (items.Count == 0)
            {
                list.Children.Add(new TextBlock
                {
                    Text = "No BNK / SMT waves were found in the listed files.",
                    Foreground = DimText,
                    Margin = new Thickness(8),
                });
            }
            else
            {
                foreach (var item in items)
                    list.Children.Add(CreateRow(item));
            }
            _status.Text = $"Found {items.Count} wave(s)";
        }

        private UIElement CreateRow(BnkPreviewItem item)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(item.WaveName) ? item.BankName : $"{item.BankName}  /  {item.WaveIndex:00} - {item.WaveName}",
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            };
            text.Children.Add(title);
            string details = item.CanPlay
                ? $"{item.Codec}  |  {item.SampleRate:N0} Hz  |  {item.DurationSeconds:0.00} sec"
                : "Not playable: " + item.Error;
            text.Children.Add(new TextBlock { Text = details, Foreground = DimText, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            Grid.SetColumn(text, 0);
            grid.Children.Add(text);

            if (item.CanPlay)
            {
                var play = AppButton("Play", (s, e) => Play(item, (Button)s));
                play.MinWidth = 76;
                play.Margin = new Thickness(12, 0, 0, 0);
                play.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(play, 1);
                grid.Children.Add(play);
            }

            return new Border
            {
                Child = grid,
                Padding = new Thickness(9, 7, 9, 7),
                Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x35, 0x35, 0x35)),
                BorderThickness = new Thickness(1),
            };
        }

        private void Play(BnkPreviewItem item, Button button)
        {
            if (_activeButton == button)
            {
                StopPlayback();
                return;
            }

            StopPlayback();
            try
            {
                string file = BnkConverter.CreatePreviewFile(item, _tempDirectory);
                _activeButton = button;
                button.Content = "Stop";
                _status.Text = "Loading " + item.WaveName + "...";
                _player.Open(new Uri(Path.GetFullPath(file), UriKind.Absolute));
                _player.Play(); // WPF queues playback until MediaOpened if the file is not ready yet.
            }
            catch (Exception ex)
            {
                StopPlayback();
                _status.Text = "Could not preview " + item.WaveName + ": " + ex.Message;
            }
        }

        private void StopPlayback()
        {
            _player.Stop();
            _player.Close();
            if (_activeButton != null) _activeButton.Content = "Play";
            _activeButton = null;
            _status.Text = "Playback stopped";
        }

        private void Cleanup()
        {
            try { StopPlayback(); } catch { }
            try { if (Directory.Exists(_tempDirectory)) Directory.Delete(_tempDirectory, true); } catch { }
        }
    }
}
