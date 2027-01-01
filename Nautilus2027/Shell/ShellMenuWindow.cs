#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nautilus2027
{
    /// <summary>
    /// "Add Nautilus Tools to the right-click menu?": a tick box for each kind of file (and folders). Asked once on first run,
    /// and opened again from Settings to change or remove the menu.
    /// </summary>
    internal sealed class ShellMenuWindow : ThemedWindow
    {
        private readonly Dictionary<string, CheckBox> _boxes = new Dictionary<string, CheckBox>(StringComparer.OrdinalIgnoreCase);
        private readonly TextBlock _status = new TextBlock { Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        private readonly AppSettings _settings;
        private CheckBox _modern;                      // also in Windows 11's main menu (ShellModernMenu.cs); null when not possible
        private readonly List<Button> _actionButtons = new List<Button>();

        /// <summary>
        /// When the main window appears. Each copy of Nautilus has its own settings, so:
        ///  - menu set up and it runs this copy: keep it up to date;
        ///  - menu set up but the copy it runs is gone (moved / deleted): quietly point it at this copy, same file types;
        ///  - menu set up for another copy that still exists: ask (once per other copy) whether this copy should run it;
        ///  - no menu: ask the first-run question once.
        /// </summary>
        public static void OnMainWindowShown(MainWindow main)
        {
            var settings = main._settings;
            if (settings == null) return;
            try
            {
                switch (ShellMenu.Owner(out string other))
                {
                    case ShellMenu.MenuOwner.ThisCopy:
                        ShellMenu.RefreshIfMoved(settings);
                        MarkAsked(settings);
                        return;
                    case ShellMenu.MenuOwner.Missing:
                        main.LogDebugInfo($"Right-click menu: the Nautilus it ran ({other ?? "unknown"}) is gone; using this copy");
                        ShellMenu.TakeOver(settings);
                        return;
                    case ShellMenu.MenuOwner.OtherCopy:
                        MarkAsked(settings);
                        if (string.Equals(settings.ShellMenuKeepOther, other, StringComparison.OrdinalIgnoreCase)) return;
                        main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => AskTakeOver(main, other)));
                        return;
                }
                // no menu in the registry
                if (ShellMenu.SavedTypes(settings).Count > 0)
                {
                    // it was removed outside Nautilus (the launcher offers that): don't add it back
                    settings.ShellMenuTypes = "";
                    SettingsManager.SaveSettings(settings);
                }
                if (settings.ShellMenuPromptShown) return;
                // after the window has finished appearing, so the question shows over it
                main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => Open(main, firstRun: true)));
            }
            catch (Exception ex) { main.LogDebugInfo("Right-click menu: startup check failed: " + ex.Message); }
        }

        private static void MarkAsked(AppSettings settings)
        {
            if (settings.ShellMenuPromptShown) return;
            settings.ShellMenuPromptShown = true;
            SettingsManager.SaveSettings(settings);
        }

        private static void AskTakeOver(MainWindow main, string other)
        {
            var settings = main._settings;
            var ask = new ShellTakeOverWindow(other);
            if (main.IsVisible) ask.Owner = main;
            else ask.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ask.ShowDialog();
            if (!ask.Decided) return;   // just closed: ask again next time
            try
            {
                if (ask.UseThisCopy)
                {
                    settings.ShellMenuKeepOther = "";
                    string note = ShellMenu.TakeOver(settings);
                    main.LogDebugInfo($"Right-click menu: now runs this copy (was {other})");
                    if (note != null) MessageBox.Show(main, note, "Explorer Right-Click Menu", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    settings.ShellMenuKeepOther = other;
                    SettingsManager.SaveSettings(settings);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(main, "Could not change the right-click menu: " + ex.Message, "Explorer Right-Click Menu", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>Opens the window (modal). <paramref name="firstRun"/>: the first-run question rather than the Settings version.</summary>
        public static void Open(Window owner, bool firstRun)
        {
            var main = MainWindow.Instance;
            var win = new ShellMenuWindow(main._settings, firstRun);
            if (owner != null && owner.IsVisible) win.Owner = owner;
            else win.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            win.ShowDialog();
            if (firstRun && !main._settings.ShellMenuPromptShown)
            {
                // closed or "Not now": don't ask again (Settings has the button)
                main._settings.ShellMenuPromptShown = true;
                SettingsManager.SaveSettings(main._settings);
            }
        }

        private ShellMenuWindow(AppSettings settings, bool firstRun)
        {
            _settings = settings;
            Title = "Explorer Right-Click Menu";
            Width = 560;
            Height = 640;
            MinWidth = 460;
            MinHeight = 420;
            ResizeMode = ResizeMode.CanResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            bool installed = ShellMenu.IsInstalled();
            var saved = ShellMenu.SavedTypes(settings);
            if (installed && saved.Count == 0) saved = ShellMenu.InstalledTypes();   // set up from another copy
            bool useSaved = installed && saved.Count > 0;

            var root = new DockPanel { Margin = new Thickness(14) };

            // ---- top: the question
            var top = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var heading = new TextBlock
            {
                Text = firstRun ? "Add Nautilus Tools to the right-click menu?" : "Nautilus Tools right-click menu",
                FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6),
            };
            ThemeText(heading);
            top.Children.Add(heading);
            top.Children.Add(new TextBlock
            {
                Text = "Right-click a Home file or folder in Windows Explorer to get a \"Nautilus Tools\" sub-menu with what Nautilus " +
                       "can do with it: Unpack and Map archives, Create BAR / SDAT / SHARC from folders, Convert to GLB / FBX / OBJ, " +
                       "Create Full Body Suits, Compile / Decompile, Preview and more. It runs in the background (a small \"Please wait\" box shows while it works, " +
                       "no Nautilus window, no questions; only full body suits and rigging open the rig editor) and what's made is saved next to the file you right-clicked.",
                Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap,
            });
            top.Children.Add(new TextBlock
            {
                Text = "Choose the file types to add it for. Only your Windows account is changed (no administrator rights needed). " +
                       "On Windows 11 it's under \"Show more options\". You can change this any time in Settings.",
                Foreground = DimText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
            });
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);

            // ---- bottom: buttons
            var bottom = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            var buttons = new DockPanel { LastChildFill = false };
            var selectAll = AppButton("All", (s, e) => SetAll(true));
            var selectNone = AppButton("None", (s, e) => SetAll(false));
            var selectDefault = AppButton("Home Types", (s, e) => { foreach (var t in ShellMenu.Types) _boxes[t.Id].IsChecked = t.OnByDefault; });
            selectAll.ToolTip = "Tick every type";
            selectNone.ToolTip = "Untick every type";
            selectDefault.ToolTip = "Tick the Home file types, folders and 3D models, but not common formats such as PNG, WAV, JSON or XML";
            foreach (var b in new[] { selectAll, selectNone, selectDefault })
            {
                b.Margin = new Thickness(0, 0, 6, 0);
                b.MinWidth = 60;
                DockPanel.SetDock(b, Dock.Left);
                buttons.Children.Add(b);
            }

            var cancel = AppButton(firstRun ? "Not Now" : "Cancel", (s, e) => Close());
            var apply = AppButton(firstRun ? "Yes, Add Menu" : "Save", (s, e) => ApplyChoice());
            var remove = AppButton("Remove Menu", (s, e) => RemoveMenu());
            remove.ToolTip = "Take the Nautilus Tools menu off every file type and folders";
            foreach (var b in new[] { cancel, apply })
            {
                b.Margin = new Thickness(6, 0, 0, 0);
                b.MinWidth = 90;
                DockPanel.SetDock(b, Dock.Right);
                buttons.Children.Add(b);
            }
            if (!firstRun && installed)
            {
                remove.Margin = new Thickness(6, 0, 0, 0);
                DockPanel.SetDock(remove, Dock.Right);
                buttons.Children.Add(remove);
            }
            if (ShellModernMenu.IsSupported)
            {
                var label = new StackPanel();
                label.Children.Add(new TextBlock { Text = "Also show it in Windows 11's main right-click menu", Foreground = Brushes.White });
                label.Children.Add(new TextBlock
                {
                    Text = "Like WinRAR: not only under \"Show more options\". Windows may ask for administrator permission once.",
                    Foreground = DimText, FontSize = 11, TextWrapping = TextWrapping.Wrap,
                });
                _modern = AppCheckBox(label, settings.ShellMenuModern || ShellModernMenu.IsInstalled());
                _modern.Margin = new Thickness(0, 0, 0, 10);
                bottom.Children.Add(_modern);
            }
            bottom.Children.Add(buttons);
            bottom.Children.Add(_status);
            _actionButtons.AddRange(new[] { selectAll, selectNone, selectDefault, cancel, apply, remove });
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);

            // ---- middle: a tick box per type, with its extensions and what the menu offers
            var list = new StackPanel { Margin = new Thickness(8, 6, 8, 6) };
            bool commonHeader = false;
            foreach (var type in ShellMenu.Types)
            {
                if (!type.OnByDefault && !commonHeader)
                {
                    commonHeader = true;
                    list.Children.Add(new TextBlock
                    {
                        Text = "Common formats (also used by other programs):",
                        Foreground = DimText, Margin = new Thickness(0, 10, 0, 4),
                    });
                }
                bool ticked = useSaved ? saved.Contains(type.Id) : type.OnByDefault;
                string kinds = type.Folders ? "folders" : string.Join(" ", type.Extensions);
                var label = new StackPanel();
                label.Children.Add(new TextBlock { Text = type.Label, Foreground = Brushes.White });
                label.Children.Add(new TextBlock { Text = kinds, Foreground = DimText, FontSize = 11 });
                var box = AppCheckBox(label, ticked);
                box.Margin = new Thickness(0, 3, 0, 3);
                box.ToolTip = "Menu: " + string.Join(", ", ShellMenu.Actions.Where(a => a.Type == type.Id).Select(a => a.Label).Distinct());
                _boxes[type.Id] = box;
                list.Children.Add(box);
            }
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = list,
                Background = PanelBack,
            };
            root.Children.Add(scroll);

            Body = root;
        }

        private void SetAll(bool on)
        {
            foreach (var b in _boxes.Values) b.IsChecked = on;
        }

        private void Busy(bool busy, string message)
        {
            foreach (var b in _actionButtons) b.IsEnabled = !busy;
            if (_modern != null) _modern.IsEnabled = !busy;
            _status.Foreground = Brushes.White;
            _status.Text = message ?? "";
        }

        private void Problem(string message)
        {
            Busy(false, null);
            _status.Foreground = Brushes.OrangeRed;
            _status.Text = message;
        }

        private async void ApplyChoice()
        {
            var chosen = _boxes.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
            bool wantModern = _modern != null && _modern.IsChecked == true && chosen.Count > 0;
            string note = null;
            try
            {
                if (chosen.Count == 0)
                {
                    ShellMenu.RemoveAll();
                    _settings.ShellMenuTypes = "";
                    _settings.ShellMenuPromptShown = true;
                }
                else
                    note = ShellMenu.Apply(chosen, _settings);
                if (_modern != null) _settings.ShellMenuModern = _modern.IsChecked == true;
                SettingsManager.SaveSettings(_settings);
                MainWindow.Instance?.LogDebugInfo($"Right-click menu: set up for {(chosen.Count == 0 ? "nothing" : string.Join(", ", chosen))}");
            }
            catch (Exception ex)
            {
                Problem("Could not change the right-click menu: " + ex.Message);
                return;
            }

            // Windows 11's main menu: add / refresh it, or take it away (PowerShell: a few seconds)
            if (wantModern || (ShellModernMenu.IsSupported && ShellModernMenu.IsInstalled()))
            {
                Busy(true, wantModern ? "Adding Nautilus Tools to Windows 11's main right-click menu..." : "Removing Nautilus Tools from Windows 11's main right-click menu...");
                string error = await System.Threading.Tasks.Task.Run(() => wantModern ? ShellModernMenu.Install() : ShellModernMenu.Remove());
                MainWindow.Instance?.LogDebugInfo("Right-click menu: Windows 11 main menu " + (wantModern ? "add" : "remove") + ": " + (error ?? "done"));
                if (error != null)
                {
                    Problem((wantModern ? "The menu is under \"Show more options\", but adding it to Windows 11's main menu didn't work: "
                                        : "Couldn't take it out of Windows 11's main menu: ") + error);
                    // the rest is saved: let them close the window themselves after reading this
                    return;
                }
            }
            Busy(false, null);
            if (note != null) MessageBox.Show(this, note, "Explorer Right-Click Menu", MessageBoxButton.OK, MessageBoxImage.Information);
            if (IsVisible) DialogResult = true;
        }

        private async void RemoveMenu()
        {
            try
            {
                ShellMenu.RemoveAll();
                _settings.ShellMenuTypes = "";
                _settings.ShellMenuPromptShown = true;
                SettingsManager.SaveSettings(_settings);
                MainWindow.Instance?.LogDebugInfo("Right-click menu: removed");
            }
            catch (Exception ex)
            {
                Problem("Could not remove the right-click menu: " + ex.Message);
                return;
            }
            if (ShellModernMenu.IsSupported && ShellModernMenu.IsInstalled())
            {
                Busy(true, "Removing Nautilus Tools from Windows 11's main right-click menu...");
                string error = await System.Threading.Tasks.Task.Run(() => ShellModernMenu.Remove());
                if (error != null)
                {
                    Problem("Removed from \"Show more options\", but not from Windows 11's main menu: " + error);
                    return;
                }
            }
            Busy(false, null);
            if (IsVisible) DialogResult = true;
        }
    }
}
