#nullable disable
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Nautilus2027
{
    /// <summary>
    /// Makes sure the taskbar shows the window's own (tinted) icon. Windows asks the window for it when it makes the taskbar button;
    /// Nautilus is still busy starting then, so the answer can come too late and the button keeps the plain program icon. So the icon
    /// is also put on the window's class, which Windows can read without asking, and is set again when the button has been made.
    /// </summary>
    internal static class TaskbarIcon
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern IntPtr CopyIcon(IntPtr icon);
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
        [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW")] private static extern IntPtr SetClassLongPtr64(IntPtr hwnd, int index, IntPtr value);
        [DllImport("user32.dll", EntryPoint = "SetClassLongW")] private static extern int SetClassLong32(IntPtr hwnd, int index, int value);

        private const int WM_GETICON = 0x7F, GCLP_HICON = -14, GCLP_HICONSM = -34;
        private static readonly uint ButtonMade = RegisterWindowMessage("TaskbarButtonCreated");      // also sent when Explorer restarts
        private static IntPtr _big, _small;     // copies that belong to the window class

        public static void Attach(Window w)
        {
            w.SourceInitialized += (s, e) =>
            {
                ToClass(w);
                HwndSource.FromHwnd(new WindowInteropHelper(w).Handle)?.AddHook((IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
                {
                    if ((uint)msg == ButtonMade) Later(w);
                    return IntPtr.Zero;
                });
            };
            w.ContentRendered += (s, e) => Later(w);
        }

        /// <summary>Call after the window got another icon.</summary>
        public static void Changed(Window w) { if (new WindowInteropHelper(w).Handle != IntPtr.Zero) ToClass(w); }

        // once the window has time again
        private static void Later(Window w) => w.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!(w.Icon is BitmapSource now)) return;
            var again = new WriteableBitmap(now);       // a new object, so WPF hands Windows a new icon
            again.Freeze();
            w.Icon = again;
            ToClass(w);
        }), DispatcherPriority.ApplicationIdle);

        private static void ToClass(Window w)
        {
            IntPtr hwnd = new WindowInteropHelper(w).Handle;
            Put(hwnd, 1, GCLP_HICON, ref _big);
            Put(hwnd, 0, GCLP_HICONSM, ref _small);
        }

        private static void Put(IntPtr hwnd, int which, int index, ref IntPtr mine)
        {
            IntPtr icon = SendMessage(hwnd, WM_GETICON, (IntPtr)which, IntPtr.Zero);
            IntPtr copy = icon == IntPtr.Zero ? IntPtr.Zero : CopyIcon(icon);       // WPF removes its own when the icon changes
            if (copy == IntPtr.Zero) return;
            if (IntPtr.Size == 8) SetClassLongPtr64(hwnd, index, copy); else SetClassLong32(hwnd, index, copy.ToInt32());
            if (mine != IntPtr.Zero) DestroyIcon(mine);
            mine = copy;
        }
    }
}
