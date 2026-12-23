#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Nautilus2027.Formats;

namespace Nautilus2027
{
    // The bottom row: what the tab did last and, while items are fetched and put on, what is happening to each of them
    public partial class AvatarTab
    {
        private sealed class ItemLine
        {
            public string Name;
            public ItemStep Now;
            public DateTime Since;
            public double In;           // how much of its download is in
            public readonly Queue<ItemStep> Next = new Queue<ItemStep>();       // most steps take a few milliseconds: each is shown long enough to be seen
        }

        private readonly List<ItemLine> _lines = new List<ItemLine>();
        private readonly Dictionary<string, ItemLine> _lineOf = new Dictionary<string, ItemLine>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _history = new List<string>();
        private DispatcherTimer _lineTimer;
        private TextBox _historyBox;
        private string _said = "";
        private DateTime _saidAt;

        private void Status(string text)
        {
            _said = text ?? "";
            _saidAt = DateTime.UtcNow;
            if (_said.Length > 0) Remember(DateTime.Now, _said);
            ShowLine(_said);
        }

        private void ShowLine(string text)
        {
            StatusText.Text = string.IsNullOrEmpty(text) ? " " : text;
            StatusText.ToolTip = string.IsNullOrEmpty(text) ? null : text.Replace("   |   ", "\n") + "\n\nClick for the list of everything done.";
        }

        private void Remember(DateTime at, string text)
        {
            string line = at.ToString("HH:mm:ss.ff") + "  " + text;
            _history.Add(line);
            if (_history.Count > 2000) _history.RemoveRange(0, 500);
            if (_historyBox == null) return;
            bool end = _historyBox.VerticalOffset + _historyBox.ViewportHeight >= _historyBox.ExtentHeight - 4;
            _historyBox.AppendText((_historyBox.Text.Length > 0 ? "\n" : "") + line);
            if (end) _historyBox.ScrollToEnd();
        }

        private void HookSteps() => ItemSteps.Said += s => Dispatcher.BeginInvoke(new Action(() => TakeStep(s)));

        private void TakeStep(ItemStep s)
        {
            if (s.Part == null) Remember(s.At, s.Name + ": " + s.Text);
            if (!_lineOf.TryGetValue(s.Id, out var l)) { _lineOf[s.Id] = l = new ItemLine { Name = s.Name }; _lines.Add(l); }
            // a newer count takes the place of the one that is showing
            if (s.Part != null && l.Next.Count == 0 && l.Now?.Part != null) l.Now = s;
            else if (s.Part == null || l.Next.Count == 0) l.Next.Enqueue(s);
            if (_lineTimer == null)
            {
                _lineTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(60) };
                _lineTimer.Tick += (o, e) => MoveLines();
            }
            if (!_lineTimer.IsEnabled) { _lineTimer.Start(); MoveLines(); }
        }

        private static bool Over(ItemLine l) => l.Next.Count == 0 && l.Now != null && l.Now.State != ItemStep.Is.Working;

        private void MoveLines()
        {
            var now = DateTime.UtcNow;
            foreach (var l in _lines)
            {
                // the more there are waiting, the faster they go by
                double each = l.Now == null ? 0 : l.Next.Count > 12 ? 60 : l.Next.Count > 5 ? 120 : 220;
                if (l.Next.Count > 0 && (now - l.Since).TotalMilliseconds >= each) { l.Now = l.Next.Dequeue(); l.Since = now; }
                if (l.Now?.Part != null) l.In = l.Now.Part.Value;
                else if (l.In > 0) l.In = 1;
            }

            bool downloading = _lines.Any(l => l.Now?.Part != null);
            StepBar.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
            if (downloading) StepFill.Width = StepBar.Width * Math.Max(0, Math.Min(1, _lines.Where(l => l.In > 0).Select(l => l.In).DefaultIfEmpty(0).Average()));

            string before = _said.Length > 0 && (now - _saidAt).TotalSeconds < 4 ? _said + "   |   " : "";
            if (_lines.All(l => Over(l) && (now - l.Since).TotalSeconds > 1.2))
            {
                // all done: say how it went
                _lineTimer.Stop();
                var bad = _lines.Where(l => l.Now.State == ItemStep.Is.Failed).ToList();
                var good = _lines.Except(bad).ToList();
                string text = _lines.Count == 1 ? _lines[0].Name + ": " + _lines[0].Now.Text
                    : string.Join("   |   ", new[]
                    {
                        good.Count > 0 ? $"{good.Count} item{(good.Count == 1 ? "" : "s")} loaded: {string.Join(", ", good.Select(l => l.Name))}" : null,
                        bad.Count > 0 ? "Not loaded: " + string.Join(", ", bad.Select(l => $"{l.Name} ({l.Now.Text})")) : null,
                    }.Where(x => x != null));
                if (_lines.Count > 1) Remember(DateTime.Now, text);
                _lines.Clear();
                _lineOf.Clear();
                ShowLine(before + text);
                return;
            }
            // the ones being worked on, in the order they started
            var busy = _lines.Where(l => l.Now != null && !(Over(l) && (now - l.Since).TotalSeconds > 1.2)).OrderBy(l => Over(l) ? 1 : 0).ToList();
            if (busy.Count == 0) return;
            int most = ActualWidth > 1200 ? 3 : 2;
            ShowLine(before + string.Join("   |   ", busy.Take(most).Select(l => l.Name + ": " + l.Now.Text)) + (busy.Count > most ? $"   |   +{busy.Count - most} more" : ""));
        }

        private void StatusRow_Click(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (_historyBox != null) { Window.GetWindow(_historyBox)?.Activate(); return; }
            var box = new TextBox
            {
                IsReadOnly = true, AcceptsReturn = true, Text = string.Join("\n", _history), Background = ThemedWindow.PanelBack, Foreground = Plain, BorderThickness = new Thickness(0), Padding = new Thickness(8),
                FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 12, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap, ContextMenu = null,
            };
            var copy = new Button { Content = "  Copy All  ", Style = S("AvatarButtonStyle"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            copy.Click += (o, a) => { try { Clipboard.SetText(box.Text.Replace("\n", "\r\n")); } catch (Exception ex) { Status("Could not copy: " + ex.Message); } };
            var panel = new DockPanel { Margin = new Thickness(10) };
            DockPanel.SetDock(copy, Dock.Bottom);
            panel.Children.Add(copy);
            panel.Children.Add(box);
            var w = new ThemedWindow { Title = "Avatar Activity", Width = 820, Height = 460, MinWidth = 360, MinHeight = 200, Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner, Body = panel };
            w.Closed += (o, a) => _historyBox = null;
            _historyBox = box;
            w.Loaded += (o, a) => box.ScrollToEnd();
            w.Show();
        }
    }
}
