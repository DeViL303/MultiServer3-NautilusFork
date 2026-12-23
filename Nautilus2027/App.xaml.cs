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

            // Explorer's "Nautilus Tools" right-click menu starts the exe with --shell, once per selected item. The first one
            // becomes a background worker with no window; the others hand their item to it and close (Shell\ShellHost.cs).
            switch (ShellHost.Start(e.Args))
            {
                case ShellHost.Mode.HandedOver:
                    Shutdown(0);
                    return;
                case ShellHost.Mode.Worker:
                    ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    // after the "Please wait" box has been drawn: build the main window, never shown (its tabs do the work)
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
                    {
                        var engine = new Nautilus2027.MainWindow();
                        this.MainWindow = engine;
                        ShellHost.WindowReady();
                    }));
                    return;
            }
            var window = new Nautilus2027.MainWindow();
            this.MainWindow = window;
            window.Show();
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
