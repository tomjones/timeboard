using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Timeboard.Board;
using Timeboard.Core;

namespace Timeboard.Host
{
    /// <summary>
    /// Runs the live preview (/p hwnd) inside the little monitor of the Screen Saver Settings dialog: a compact
    /// board in a child window of that dialog, until the dialog goes away.
    /// </summary>
    /// <remarks>
    /// The child is created visible but never activated or focused, so the dialog keeps the keyboard. The board is
    /// not focusable, so clicking the preview does not move focus either.
    /// </remarks>
    internal sealed class PreviewHost
    {
        private static readonly TimeSpan ParentPollInterval = TimeSpan.FromMilliseconds(500);

        private readonly Application _app;
        private readonly IntPtr _parent;
        private readonly SplitFlapBoard _board;
        private readonly HwndSource _source;
        private readonly DispatcherTimer _parentPoll;
        private NativeMethods.RECT _parentClient;
        private bool _exiting;

        private PreviewHost(Application app, IntPtr parent, NativeMethods.RECT parentClient, TimeboardSettings settings)
        {
            _app = app;
            _parent = parent;
            _parentClient = parentClient;

            _parentPoll = new DispatcherTimer(DispatcherPriority.Background) { Interval = ParentPollInterval };
            _parentPoll.Tick += (s, e) => PollParent();

            _board = new SplitFlapBoard { IsPreview = true, Focusable = false };
            _board.Apply(settings);

            _source = new HwndSource(new HwndSourceParameters("Timeboard preview")
            {
                ParentWindow = parent,
                WindowStyle = NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_CLIPCHILDREN,
                PositionX = 0,
                PositionY = 0,
                Width = parentClient.Width,
                Height = parentClient.Height,
            });
            _source.Disposed += (s, e) => Exit();
            FitBoard();
            _source.RootVisual = _board;
        }

        /// <summary>Shows the preview in <paramref name="parent"/> and runs until it is destroyed; 1 if the handle is unusable.</summary>
        public static int Run(Application app, IntPtr parent, TimeboardSettings settings)
        {
            if (parent == IntPtr.Zero || !NativeMethods.IsWindow(parent) || !TryGetClientRect(parent, out NativeMethods.RECT client))
            {
                AppLog.Info($"Preview: parent window 0x{parent.ToInt64():X} is not a usable window.");
                return 1;
            }

            PreviewHost host;
            try
            {
                host = new PreviewHost(app, parent, client, settings);
            }
            catch (Win32Exception) when (!NativeMethods.IsWindow(parent))
            {
                // The settings dialog tears down its preview while the user scrolls through the list, so the parent
                // can vanish between the check above and creating the child window.
                AppLog.Info($"Preview: parent window 0x{parent.ToInt64():X} closed during startup.");
                return 1;
            }

            host.Start();
            return app.Run();
        }

        private void Start()
        {
            _board.Start();
            _parentPoll.Start();
        }

        private static bool TryGetClientRect(IntPtr hwnd, out NativeMethods.RECT client) =>
            NativeMethods.GetClientRect(hwnd, out client) && client.Width > 0 && client.Height > 0;

        /// <summary>Sizes the board in DIPs to the child window's physical size, at the child's actual DPI.</summary>
        private void FitBoard()
        {
            Vector size = _source.CompositionTarget.TransformFromDevice.Transform(
                new Vector(_parentClient.Width, _parentClient.Height));
            _board.Width = size.X;
            _board.Height = size.Y;
        }

        /// <summary>
        /// Exits once the dialog is gone (in case the child's destruction went unnoticed), and follows the preview
        /// area if the dialog resizes it, e.g. after moving to a monitor with a different DPI.
        /// </summary>
        private void PollParent()
        {
            if (!NativeMethods.IsWindow(_parent) || !TryGetClientRect(_parent, out NativeMethods.RECT client))
            {
                Exit();
                return;
            }

            if (!client.SameAs(_parentClient))
            {
                _parentClient = client;
                NativeMethods.SetWindowPos(_source.Handle, IntPtr.Zero, 0, 0, client.Width, client.Height,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            }

            // Also picks up DPI changes, which alter the DIP size without a change in pixels.
            FitBoard();
        }

        private void Exit()
        {
            if (_exiting)
            {
                return;
            }

            _exiting = true;
            _parentPoll.Stop();
            _board.Stop();
            _app.Shutdown();
        }
    }
}
