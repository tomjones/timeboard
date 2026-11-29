using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using Timeboard.Board;
using Timeboard.Core;

namespace Timeboard.Host
{
    /// <summary>
    /// Runs the full-screen screensaver (/s): a topmost window on every monitor, the board on the primary display
    /// (or on all of them), and exit at the first sign of the user.
    /// </summary>
    internal sealed class ScreenSaverRunner
    {
        // Session-local, so screensavers in other user sessions do not block each other.
        private const string InstanceMutexName = @"Local\Timeboard.ScreenSaver";

        /// <summary>Mouse travel from the first observed position, in physical pixels, that ends the screensaver.</summary>
        private const int MouseMoveThreshold = 8;

        private readonly Application _app;
        private readonly List<ScreenSaverWindow> _windows = new List<ScreenSaverWindow>();
        private NativeMethods.POINT? _mouseOrigin;
        private bool _exiting;

        private ScreenSaverRunner(Application app) => _app = app;

        /// <summary>Shows the screensaver and runs the message loop until the user returns.</summary>
        public static int Run(Application app, TimeboardSettings settings)
        {
            // Windows may launch /s again while one is showing (e.g. when the idle timer fires anew); one is enough.
            using var instance = new Mutex(initiallyOwned: false, InstanceMutexName, out bool createdNew);
            if (!createdNew)
            {
                return 0;
            }

            new ScreenSaverRunner(app).ShowWindows(settings);
            return app.Run();
        }

        private void ShowWindows(TimeboardSettings settings)
        {
            // Primary last: the last window shown is the active one, and only the active window gets keyboard input.
            foreach (var monitor in DisplayMonitor.GetAll().OrderBy(m => m.IsPrimary))
            {
                bool showBoard = monitor.IsPrimary || settings.Monitors == MonitorMode.AllDisplays;
                var window = new ScreenSaverWindow(monitor, showBoard ? CreateBoard(settings) : null);
                window.DismissRequested += (s, e) => Exit();
                window.PreviewMouseMove += (s, e) => OnMouseMoved();
                window.ContentRendered += OnContentRendered;
                window.Closed += (s, e) => Exit();
                _windows.Add(window);
                window.Show();
            }

            TakeForeground(_windows.First(w => w.Monitor.IsPrimary));
            Mouse.OverrideCursor = Cursors.None;

            // The first observed position. Windows sends synthetic mouse moves when the windows appear; they report
            // this same position and are ignored by the threshold.
            if (NativeMethods.GetCursorPos(out NativeMethods.POINT position))
            {
                _mouseOrigin = position;
            }

            _app.SessionEnding += (s, e) => Exit();
        }

        /// <summary>
        /// Activates <paramref name="primary"/>. Keys only reach the foreground window, and Windows can refuse a
        /// foreground change, so check that one of ours got it and ask once more if not. Once we have it, losing it
        /// ends the screensaver (see <see cref="ScreenSaverWindow"/>).
        /// </summary>
        private void TakeForeground(ScreenSaverWindow primary)
        {
            primary.Activate();
            if (IsOurs(NativeMethods.GetForegroundWindow()))
            {
                return;
            }

            if (!NativeMethods.SetForegroundWindow(primary.Handle) || !IsOurs(NativeMethods.GetForegroundWindow()))
            {
                AppLog.Info("Screensaver: could not take the foreground; keys may not dismiss it.");
            }

            bool IsOurs(IntPtr hwnd) => hwnd != IntPtr.Zero && _windows.Any(w => w.Handle == hwnd);
        }

        private static SplitFlapBoard CreateBoard(TimeboardSettings settings)
        {
            var board = new SplitFlapBoard();
            board.Apply(settings);
            return board;
        }

        /// <summary>Boards start once their window is on screen, so the opening cascade is seen from the start.</summary>
        private void OnContentRendered(object sender, EventArgs e)
        {
            var window = (ScreenSaverWindow)sender;
            window.ContentRendered -= OnContentRendered;
            if (!_exiting)
            {
                window.Board?.Start();
            }
        }

        private void OnMouseMoved()
        {
            // Screen coordinates, so movement is measured the same way whichever monitor the cursor is over.
            if (!NativeMethods.GetCursorPos(out NativeMethods.POINT position))
            {
                return;
            }

            if (!(_mouseOrigin is NativeMethods.POINT origin))
            {
                _mouseOrigin = position;
                return;
            }

            long dx = position.X - origin.X;
            long dy = position.Y - origin.Y;
            if (dx * dx + dy * dy > MouseMoveThreshold * MouseMoveThreshold)
            {
                Exit();
            }
        }

        private void Exit()
        {
            if (_exiting)
            {
                return;
            }

            _exiting = true;
            foreach (var window in _windows)
            {
                window.Board?.Stop();
            }

            _app.Shutdown();
        }
    }

    /// <summary>A display's bounds in physical pixels, in virtual-screen coordinates.</summary>
    internal sealed class DisplayMonitor
    {
        private DisplayMonitor(NativeMethods.RECT bounds, bool isPrimary, string deviceName)
        {
            Bounds = bounds;
            IsPrimary = isPrimary;
            DeviceName = deviceName;
        }

        public NativeMethods.RECT Bounds { get; }

        public bool IsPrimary { get; }

        /// <summary>For diagnostics, e.g. "\\.\DISPLAY1"; null for the fallback monitor.</summary>
        public string DeviceName { get; }

        public override string ToString() => $"{DeviceName ?? "display"} {Bounds}{(IsPrimary ? " primary" : "")}";

        /// <summary>
        /// Every attached display; exactly one is primary. Falls back to the primary screen's size if enumeration
        /// yields nothing.
        /// </summary>
        public static IReadOnlyList<DisplayMonitor> GetAll()
        {
            var found = new List<(NativeMethods.RECT Bounds, bool IsPrimary, string Device)>();
            NativeMethods.MonitorEnumProc callback = (IntPtr hMonitor, IntPtr hdc, ref NativeMethods.RECT clip, IntPtr data) =>
            {
                var info = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFOEX)) };
                if (NativeMethods.GetMonitorInfo(hMonitor, ref info) && info.rcMonitor.Width > 0 && info.rcMonitor.Height > 0)
                {
                    found.Add((info.rcMonitor, (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0, info.szDevice));
                }

                return true;
            };
            NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);

            if (found.Count == 0)
            {
                var screen = new NativeMethods.RECT(0, 0,
                    NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSCREEN),
                    NativeMethods.GetSystemMetrics(NativeMethods.SM_CYSCREEN));
                found.Add((screen, true, null));
            }

            bool hasPrimary = found.Any(m => m.IsPrimary);
            return found
                .Select((m, index) => new DisplayMonitor(m.Bounds, m.IsPrimary || (!hasPrimary && index == 0), m.Device))
                .ToList();
        }
    }
}
