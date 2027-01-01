using System;
using System.Windows.Controls;
using System.Collections.Generic;
using System.Windows.Threading;

namespace Nautilus2027
{
    public static class TemporaryMessageHelper
    {
        private static Dictionary<TextBlock, (DispatcherTimer Timer, string OriginalText)> messageTimers = new Dictionary<TextBlock, (DispatcherTimer, string)>();

        public static void ShowTemporaryMessage(TextBlock textBlock, string message, int displayTimeInMilliseconds)
        {
            if (messageTimers.ContainsKey(textBlock))
            {
                var (timer, _) = messageTimers[textBlock];
                timer.Stop();  // Stop the existing timer if it's running
            }
            else
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(displayTimeInMilliseconds) };
                timer.Tick += (sender, args) =>
                {
                    timer.Stop();
                    textBlock.Text = messageTimers[textBlock].OriginalText;
                };
                messageTimers[textBlock] = (timer, textBlock.Text); // Save the original text and timer
            }

            textBlock.Text = message;
            messageTimers[textBlock].Timer.Start();
        }
    }
}
