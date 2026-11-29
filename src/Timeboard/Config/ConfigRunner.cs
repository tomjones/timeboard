using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Timeboard.Core;

namespace Timeboard.Config
{
    /// <summary>Entry point for the Configure launch mode (Screen Saver Settings → "Settings…").</summary>
    public static class ConfigRunner
    {
        public static int Run(Application app, LaunchOptions options, TimeboardSettings settings)
        {
            var window = new ConfigWindow(settings, options?.SettingsPath);
            if (app != null)
                app.MainWindow = window;

            // "/c:<hwnd>": sit on top of, and centered over, the Screen Saver Settings dialog.
            // A stale handle is ignored rather than failing window creation.
            IntPtr owner = options?.WindowHandle ?? IntPtr.Zero;
            if (owner == IntPtr.Zero || !IsWindow(owner))
            {
                window.ShowDialog();
                return 0;
            }

            new WindowInteropHelper(window).Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.ShowInTaskbar = false;

            using (var modality = new ForeignOwnerModality(owner))
            {
                // Hand the owner back while our window still exists, so Windows activates it when we close (as
                // DialogBox does); Closed covers shutdown paths that skip Closing.
                window.Closing += (s, e) => { if (!e.Cancel) modality.Release(); };
                window.Closed += (s, e) => modality.Release();
                window.ShowDialog();
            }

            return 0;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnableWindow(IntPtr hWnd, [MarshalAs(UnmanagedType.Bool)] bool bEnable);

        /// <summary>
        /// Makes the dialog modal to an owner in another process. WPF's ShowDialog only disables windows on its own
        /// thread, so without this the Screen Saver Settings dialog stays live: a second "Settings…" click would open
        /// another editor, and Preview would start the screensaver over ours. scrnsave.lib's DialogBox(hParent)
        /// disables the owner the same way.
        /// </summary>
        private sealed class ForeignOwnerModality : IDisposable
        {
            private readonly IntPtr _owner;
            private bool _disabled;

            public ForeignOwnerModality(IntPtr owner)
            {
                _owner = owner;
                // EnableWindow returns true when the window was already disabled; then it isn't ours to re-enable.
                _disabled = !EnableWindow(owner, false);
                // Program exits through Environment.Exit on a fatal background error; never leave the owner dead.
                AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
            }

            /// <summary>Re-enables the owner if we disabled it. Safe to call more than once.</summary>
            public void Release()
            {
                if (!_disabled) return;
                _disabled = false;
                if (IsWindow(_owner))
                    EnableWindow(_owner, true);
            }

            public void Dispose()
            {
                Release();
                AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
            }

            private void OnProcessExit(object sender, EventArgs e) => Release();
        }
    }
}
