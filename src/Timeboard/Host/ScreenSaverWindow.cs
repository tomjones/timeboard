using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Timeboard.Board;

namespace Timeboard.Host
{
    /// <summary>
    /// A borderless, topmost window covering exactly one monitor while the screensaver runs. It hosts a board,
    /// or stays black on secondary displays when the board is limited to the primary one.
    /// </summary>
    /// <remarks>
    /// Raises <see cref="DismissRequested"/> for input that always ends the screensaver (keys, mouse buttons,
    /// wheel, touch), and when it can no longer do its job: another application took the foreground, or the
    /// displays changed. Mouse movement is left to the runner, which applies one threshold across all monitors.
    /// </remarks>
    internal sealed class ScreenSaverWindow : Window
    {
        private readonly NativeMethods.RECT _bounds;
        private IntPtr _hwnd;

        public ScreenSaverWindow(DisplayMonitor monitor, SplitFlapBoard board)
        {
            Monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
            Board = board;
            _bounds = monitor.Bounds;

            Title = "Timeboard";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = monitor.IsPrimary;
            Background = Brushes.Black;
            Cursor = Cursors.None;
            Content = board;
        }

        /// <summary>Raised on any key, mouse button, wheel or touch input, on losing activation, and on a display change.</summary>
        public event EventHandler DismissRequested;

        public DisplayMonitor Monitor { get; }

        /// <summary>The window handle; <see cref="IntPtr.Zero"/> until it is created (on first show).</summary>
        public IntPtr Handle => _hwnd;

        /// <summary>The board shown on this monitor, or null for a plain black display.</summary>
        public SplitFlapBoard Board { get; }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);

            // SourceInitialized runs before the window is first shown, so it appears directly in place.
            CoverMonitor();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            // Alt combinations and F10 arrive here too, as Key.System.
            base.OnPreviewKeyDown(e);
            e.Handled = true;
            Dismiss();
        }

        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseDown(e);
            e.Handled = true;
            Dismiss();
        }

        protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
        {
            base.OnPreviewMouseWheel(e);
            e.Handled = true;
            Dismiss();
        }

        protected override void OnPreviewStylusDown(StylusDownEventArgs e)
        {
            // Touch and pen: dismiss on contact rather than waiting for the promoted mouse click.
            base.OnPreviewStylusDown(e);
            Dismiss();
        }

        private void Dismiss() => DismissRequested?.Invoke(this, EventArgs.Empty);

        /// <summary>
        /// Places the window over its monitor's full rectangle, in physical pixels. When the move lands on a
        /// monitor with a different DPI, WPF resizes the window to the system's DPI-scaled suggestion, so the
        /// placement is applied once more at the new DPI, where it sticks.
        /// </summary>
        private void CoverMonitor()
        {
            for (int attempt = 0; attempt < 2 && !IsCoveringMonitor(); attempt++)
            {
                NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST,
                    _bounds.Left, _bounds.Top, _bounds.Width, _bounds.Height,
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
            }
        }

        private bool IsCoveringMonitor() =>
            NativeMethods.GetWindowRect(_hwnd, out NativeMethods.RECT current) && current.SameAs(_bounds);

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            switch (msg)
            {
                case NativeMethods.WM_SYSCOMMAND:
                    // The idle timer can ask the foreground window to start the screensaver again: we are it.
                    if ((wParam.ToInt64() & NativeMethods.SC_MASK) == NativeMethods.SC_SCREENSAVE)
                    {
                        handled = true;
                    }

                    break;

                case NativeMethods.WM_KEYDOWN:
                case NativeMethods.WM_SYSKEYDOWN:
                case NativeMethods.WM_MOUSEHWHEEL:
                    // Backstop for keys WPF did not route as KeyDown, and the horizontal wheel, which WPF has no event for.
                    Dismiss();
                    break;

                case NativeMethods.WM_ACTIVATEAPP:
                    // As DefScreenSaverProc does: another application took the foreground (a reminder, an update
                    // prompt, a shell gesture). It sits hidden under our topmost windows and would now get the keys
                    // meant to wake the PC, so end the screensaver instead.
                    if (wParam == IntPtr.Zero)
                    {
                        Dismiss();
                    }

                    break;

                case NativeMethods.WM_DISPLAYCHANGE:
                    // Monitors were added or removed, or changed mode: our per-monitor bounds are stale and any new
                    // display shows the desktop. End the screensaver rather than re-laying out every window.
                    Dismiss();
                    break;

                case NativeMethods.WM_DPICHANGED:
                    // WPF is about to apply the system's suggested (rescaled) bounds; restore ours once it has.
                    Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(CoverMonitor));
                    break;
            }

            return IntPtr.Zero;
        }
    }
}
