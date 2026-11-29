using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Timeboard.Core;

namespace Timeboard.Config
{
    /// <summary>The "Timeboard Settings" window: hosts a <see cref="ConfigView"/>.</summary>
    public sealed class ConfigWindow : Window
    {
        // Outer size giving a client area of about 860 × 720 DIP, the layout ConfigView is designed
        // (and /render-config renders) at.
        private const double PreferredWidth = 876;
        private const double PreferredHeight = 760;

        public ConfigWindow(TimeboardSettings initial, string settingsPath)
        {
            var view = new ConfigView(initial, settingsPath);
            view.Accepted += (s, e) => this.CloseWithResult(true);
            view.Canceled += (s, e) => this.CloseWithResult(false);

            Title = "Timeboard Settings";
            Content = view;
            Background = (Brush)view.FindResource("Brush.WindowBackground");
            UseLayoutRounding = true;

            // Fit small screens: never open larger than the work area (FitToWorkArea then checks the actual monitor).
            var workArea = SystemParameters.WorkArea;
            Width = Math.Min(PreferredWidth, workArea.Width);
            Height = Math.Min(PreferredHeight, workArea.Height);
            MinWidth = Math.Min(752, workArea.Width);
            MinHeight = Math.Min(600, workArea.Height);

            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
            this.FitToWorkArea();
        }
    }

    internal static class DialogWindowExtensions
    {
        /// <summary>
        /// Closes the window, reporting <paramref name="result"/> as the DialogResult when it was shown
        /// with ShowDialog (DialogResult can't be set on a modeless window).
        /// </summary>
        public static void CloseWithResult(this Window window, bool result)
        {
            try
            {
                window.DialogResult = result;
            }
            catch (InvalidOperationException)
            {
                window.Close();
            }
        }

        /// <summary>
        /// Before the window is first shown, shrinks and moves it so that all of it, title bar and OK/Cancel
        /// included, lies in the work area of the monitor it opens on. At high scaling a fixed DIP size can be taller
        /// than the screen, and WPF's centering would then push the title bar above it or the footer under the taskbar.
        /// </summary>
        public static void FitToWorkArea(this Window window)
        {
            // SourceInitialized runs after WPF has sized and placed the new HWND for its startup location and
            // before it is shown, so nothing visibly jumps.
            window.SourceInitialized += (s, e) => FitNow(window);
        }

        private static void FitNow(Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            var target = HwndSource.FromHwnd(hwnd)?.CompositionTarget;
            var monitor = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (target == null ||
                !GetMonitorInfo(MonitorFromWindow(hwnd, MonitorDefaultToNearest), ref monitor) ||
                !GetWindowRect(hwnd, out NativeRect bounds))
            {
                return;
            }

            NativeRect work = monitor.WorkArea;

            // Minimums are DIPs; WPF enforces them on every resize, so lower them first.
            Point workSize = target.TransformFromDevice.Transform(new Point(work.Width, work.Height));
            window.MinWidth = Math.Min(window.MinWidth, workSize.X);
            window.MinHeight = Math.Min(window.MinHeight, workSize.Y);

            int width = Math.Min(bounds.Width, work.Width);
            int height = Math.Min(bounds.Height, work.Height);
            int left = Math.Max(work.Left, Math.Min(bounds.Left, work.Right - width));
            int top = Math.Max(work.Top, Math.Min(bounds.Top, work.Bottom - height));
            if (width == bounds.Width && height == bounds.Height && left == bounds.Left && top == bounds.Top)
                return;

            // In device pixels, so the result doesn't depend on WPF's per-monitor DIP conversion of Left/Top.
            // WPF picks the new bounds up from WM_WINDOWPOSCHANGED.
            SetWindowPos(hwnd, IntPtr.Zero, left, top, width, height, SwpNoZOrder | SwpNoActivate | SwpNoOwnerZOrder);
        }

        private const uint MonitorDefaultToNearest = 2;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;
        private const uint SwpNoOwnerZOrder = 0x0200;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;

            public int Width => Right - Left;

            public int Height => Bottom - Top;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect WorkArea;
            public uint Flags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo info);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
    }
}
