#nullable disable
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Nautilus2027.Formats;

namespace Nautilus2027
{
    // What the Revamped EBOOT adds to avatars (Formats/AvatarExtras.cs). The tab normally only shows what Home itself has; holding R for five
    // seconds while the tab is open offers the rest, until Nautilus is closed or R is held again.
    public partial class AvatarTab
    {
        private const double HoldSeconds = 5;
        private RadioButton _revampedButton;
        private Window _watched;
        private DispatcherTimer _hold;
        private DateTime _heldSince;
        private bool _asking, _done;

        // ------------------------------------------------------------------ holding R

        private void WatchKeys()
        {
            var w = Window.GetWindow(this);
            if (w == null || w == _watched) return;
            _watched = w;
            w.PreviewKeyDown += Window_PreviewKeyDown;
        }

        /// <summary>Boxes where R is part of what is being typed.</summary>
        private bool TypingWords => Keyboard.FocusedElement is TextBox t && (t == FindBox || t == SearchBox || t == CollectionsBox || !AvatarRoot.IsAncestorOf(t)) || Keyboard.FocusedElement is ComboBoxItem;

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.R || !IsVisible || !_built || Keyboard.Modifiers != ModifierKeys.None || TypingWords) return;
            if (Keyboard.FocusedElement is TextBox) e.Handled = true;       // a number box: no letters there
            if (e.IsRepeat && _done) e.Handled = true;      // held longer than needed
            if (e.IsRepeat || _asking || _hold != null) return;
            _done = false;
            _heldSince = DateTime.UtcNow;
            var angle = View3D.Angle;       // R also tilts the preview, when that has the focus
            _hold = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(100) };
            _hold.Tick += (s, a) =>
            {
                bool still = Keyboard.IsKeyDown(Key.R) && IsVisible && _watched.IsActive && Keyboard.Modifiers == ModifierKeys.None && !TypingWords;
                if (still && (DateTime.UtcNow - _heldSince).TotalSeconds < HoldSeconds) return;
                _hold.Stop();
                _hold = null;
                if (!still) return;
                _done = true;
                View3D.Angle = angle;
                Held();
            };
            _hold.Start();
        }

        private void Held()
        {
            if (AvatarExtras.Shown) { ShowRevamped(false); Status("The Revamped features are hidden again. Avatars that use them keep them."); return; }
            _asking = true;
            try
            {
                if (!AskRevamped()) return;
                ShowRevamped(true);
                Status("The Revamped features are on until Nautilus is closed. Hold R for five seconds to hide them again.");
            }
            finally { _asking = false; }
        }

        private bool AskRevamped()
        {
            var w = new ThemedWindow { Title = "Revamped Features", Width = 470, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = Window.GetWindow(this) };
            var root = new StackPanel { Margin = new Thickness(16, 10, 16, 14) };
            void Say(string text, Brush colour, double size, double below) => root.Children.Add(new TextBlock { Text = text, Foreground = colour, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, below) });
            Say("You need to be using a Revamped EBOOT for these features.", Brushes.White, 14, 10);
            Say("This adds the avatar options that PlayStation Home doesn't have by itself: bust, rear, body, head, neck, nose, feet and hand sizes, any skin and eye colour, make-up for men, facial hair for women, and clothes of the other gender.", Dim, 12, 8);
            Say("They are saved in the AVTR file. Home without the Revamped EBOOT still opens the avatar, but doesn't show them, and clothes of the other gender can look wrong. Other players only see them if they use it too. Use the newest one: older ones don't know all of these.", Dim, 12, 14);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var yes = w.AppButton("  Enable  ", (s, e) => w.DialogResult = true);
            yes.IsDefault = true;
            var no = w.AppButton("  Cancel  ", (s, e) => w.DialogResult = false);
            no.IsCancel = true;
            row.Children.Add(yes); row.Children.Add(no);
            root.Children.Add(row);
            w.Body = root;
            return w.ShowDialog() == true;
        }

        private void ShowRevamped(bool on)
        {
            AvatarExtras.Shown = on;
            _revampedButton.Visibility = _pastLimits.Visibility = BodyBox.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            _raw.Clear();
            RawPanel.Children.Clear();      // some of its names change
            FindBox.Text = "";
            _wornShown = null;
            SetLimits();
            var section = on ? _revampedButton : _section == RevampedSection ? SectionPanel.Children.OfType<RadioButton>().First() : null;
            if (section != null && section.IsChecked != true) section.IsChecked = true;      // shows it too
            else ShowSection();
            RefreshAll();
            Search();
        }

        // ------------------------------------------------------------------ which settings are there

        private bool Offered(int id) => AvatarExtras.Shown || AvatarControls.Revamped(id, _doc.IsFemale) == null;
        private bool OfferedGroup(Group g) => g.Card != null ? Offered(g.Card.Colour.Id) : g.Rows.Any(r => Offered(r.Control.Id));

        // ------------------------------------------------------------------ own colours, putting back

        private static int Channel(AvatarFile a, int id, int channel) { var (r, g, b) = a.GetColour(id); return channel == 0 ? r : channel == 1 ? g : b; }

        /// <summary>The smallest change a colour can take: some of its bits can be used for something else.</summary>
        private int ColourUnit(int id) => id == AvatarExtras.SkinColour ? 9 : id == AvatarExtras.EyeColour ? 18 : AvatarExtras.KeptInColour(_doc.Controls, id) + 1;

        private void AddOwnColourParts(ColourCard k, DockPanel head)
        {
            k.State = new TextBlock { Foreground = Dim, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 1, 0, 0) };
            head.Children.Add(k.State);
            k.Off = new Button { Content = "  Use Ready-Made  ", Style = S("AvatarButtonStyle"), Height = 18, FontSize = 10.5, Margin = new Thickness(8, 0, 0, 0), ToolTip = k.Colour.Id == AvatarExtras.SkinColour ? "Back to the skin tone chosen under Body & skin" : "Back to the eye colour chosen under Eyes" };
            k.Off.Click += (s, e) => UseReadyMade(k.Colour.Id, -1);
            head.Children.Add(k.Off);
        }

        private void RefreshOwnColour(ColourCard k)
        {
            bool own = AvatarExtras.OwnColour(_doc.Controls, k.Colour.Id) != null;
            k.State.Text = own ? "" : k.Colour.Id == AvatarExtras.SkinColour ? "not used: skin tone " + _doc.Get(0) : "not used: " + AvatarSkin.EyeNames[Math.Max(0, Math.Min(5, _doc.Get(66)))];
            k.Off.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>which: one of Home's skin tones or eye colours, or -1 for the one the avatar has set.</summary>
        private void UseReadyMade(int id, int which) => Edit(null, () =>
        {
            AvatarExtras.SetOwnColour(_doc.Controls, id, null);
            if (which >= 0) _doc.Set(id == AvatarExtras.SkinColour ? 0 : 66, which);
        });

        /// <summary>One setting or colour of one avatar given to another.</summary>
        private static void Copy(AvatarFile from, AvatarFile to, int id)
        {
            if (AvatarExtras.IsOwnColour(id)) { AvatarExtras.SetOwnColour(to.Controls, id, AvatarExtras.OwnColour(from.Controls, id)); return; }
            if (AvatarControls.Colours.Any(c => c.Id == id))
            {
                var (r, g, b) = from.GetColour(id);
                to.SetColour(id, r, g, b);
                return;
            }
            to.Set(id, from.Get(id));
            // the tone or eye colour as it was: also with an own colour in its place
            if (id == 0 || id == 66) Copy(from, to, id == 0 ? AvatarExtras.SkinColour : AvatarExtras.EyeColour);
        }

        private void Restore(int id) => Copy(_opened, _doc, id);
        private void PutBack(int id) => Edit(null, () => Restore(id));

        /// <summary>Not as it was when the avatar was opened, as far as anybody can see.</summary>
        private bool Changed(int id)
        {
            byte[] a = _doc.Controls, b = _opened.Controls;
            if (AvatarExtras.IsExtra(id)) return AvatarExtras.Get(a, id) != AvatarExtras.Get(b, id);
            if (AvatarExtras.IsOwnColour(id)) return AvatarExtras.OwnColour(a, id) != AvatarExtras.OwnColour(b, id);
            return AvatarControls.Colours.Any(c => c.Id == id) ? Enumerable.Range(id, 3).Any(i => !AvatarExtras.SameToSee(a, b, i)) : !AvatarExtras.SameToSee(a, b, id);
        }

        // ------------------------------------------------------------------ Baby Avatar

        /// <summary>The biggest head on half the body, as Baby Avatar in Home's New menu; again for the normal sizes.</summary>
        private Button MakeBabyButton()
        {
            var b = new Button { Content = "  Baby Avatar  ", Style = S("AvatarButtonStyle"), Height = 18, FontSize = 10.5, Margin = new Thickness(10, 0, 0, 0), ToolTip = "The biggest head on a body of half the size. Click again for the normal sizes." };
            b.Click += (s, e) => Edit(null, () =>
            {
                bool baby = _doc.Get(AvatarExtras.HeadSize) == 100 && _doc.Get(AvatarExtras.BodyTall) == -100;
                _doc.Set(AvatarExtras.HeadSize, baby ? 0 : 100);
                _doc.Set(AvatarExtras.BodyWidth, baby ? 0 : -100);
                _doc.Set(AvatarExtras.BodyTall, baby ? 0 : -100);
            });
            return b;
        }
    }
}
