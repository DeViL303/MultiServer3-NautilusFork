using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace Nautilus2027
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            // Dragging some items onto the window (long paths, items Explorer can't hand over as a plain file list) made WPF
            // throw "The data area passed to a system call is too small" (0x8007007A) from inside the drag, which closed the
            // program. Drops are read safely now (Shared\DropData.cs); this keeps any such error from inside WPF's own drag
            // handling from ending the program: the drag is simply ignored.
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            // Keep hover tooltips up long enough to read the longer ones (WPF's default is 5 seconds).
            try
            {
                System.Windows.Controls.ToolTipService.ShowDurationProperty.OverrideMetadata(
                    typeof(FrameworkElement), new FrameworkPropertyMetadata(60000));
            }
            catch (ArgumentException) { }
            // hovering a setting's label shows the setting's tooltip too
            LabelToolTips.Register();
            base.OnStartup(e);
        }

        static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            if (e.Exception is COMException com && unchecked((uint)com.HResult) == 0x8007007A)
            {
                try { if (Formats.DebugLog.On) Formats.DebugLog.Write("DROP", "ignored a drag-and-drop error: " + com.Message); } catch { }
                e.Handled = true;
            }
        }
    }
}
