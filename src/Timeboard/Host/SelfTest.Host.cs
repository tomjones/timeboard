using System;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Timeboard.Host;

namespace Timeboard.DevTools
{
    public static partial class SelfTest
    {
        static void RunHostTests(SelfTestContext ctx)
        {
            ctx.Run("Host.ScreenSaverWindow", () => HostTests.ScreenSaverWindowTests(ctx));
            ctx.Run("Host.RenderDpi", () => HostTests.RenderDpiTests(ctx));
        }

        /// <summary>Host module tests (nested so helper names can't collide with other SelfTest parts).</summary>
        private static class HostTests
        {
            /// <summary>
            /// The messages that end the screensaver. The window gets a handle but is never shown, so nothing
            /// appears on screen and it never takes the foreground.
            /// </summary>
            public static void ScreenSaverWindowTests(SelfTestContext ctx)
            {
                var window = new ScreenSaverWindow(DisplayMonitor.GetAll().First(m => m.IsPrimary), board: null);
                int dismissals = 0;
                window.DismissRequested += (s, e) => dismissals++;
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(window).EnsureHandle();
                    ctx.Check("Host.ScreenSaverWindow handle created hidden", hwnd != IntPtr.Zero && hwnd == window.Handle && !NativeMethods.IsWindowVisible(hwnd));

                    int Dismissals(int message, long wParam)
                    {
                        int before = dismissals;
                        NativeMethods.SendMessage(hwnd, message, new IntPtr(wParam), IntPtr.Zero);
                        return dismissals - before;
                    }

                    ctx.Equal("Host.ScreenSaverWindow gaining activation keeps running", 0, Dismissals(NativeMethods.WM_ACTIVATEAPP, 1));
                    ctx.Equal("Host.ScreenSaverWindow losing activation dismisses", 1, Dismissals(NativeMethods.WM_ACTIVATEAPP, 0));
                    ctx.Equal("Host.ScreenSaverWindow display change dismisses", 1, Dismissals(NativeMethods.WM_DISPLAYCHANGE, 32));
                    ctx.Check("Host.ScreenSaverWindow still hidden", !NativeMethods.IsWindowVisible(hwnd));
                }
                finally
                {
                    window.Close();
                }
            }

            /// <summary>Offscreen renders lay the tree out at the output DPI, as on a monitor at that scale.</summary>
            public static void RenderDpiTests(SelfTestContext ctx)
            {
                foreach (double scale in new[] { 1.0, 1.5, 2.0 })
                {
                    var probe = new DpiProbe();
                    var size = new Size(40, 30);
                    var bitmap = RenderCommand.Render(new RenderCommand.Subject(probe, size, Brushes.Black, settle: null), size, scale);
                    string name = FormattableString.Invariant($"Host.RenderDpi scale {scale:0.0}");
                    ctx.Equal(name + " lays out at that DPI", scale, probe.MeasuredDpi);
                    ctx.Equal(name + " bitmap pixels", (40 * scale, 30 * scale), ((double)bitmap.PixelWidth, (double)bitmap.PixelHeight));
                }
            }

            /// <summary>Records the DPI scale it was laid out at.</summary>
            private sealed class DpiProbe : FrameworkElement
            {
                public double MeasuredDpi { get; private set; }

                protected override Size MeasureOverride(Size availableSize)
                {
                    MeasuredDpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
                    return base.MeasureOverride(availableSize);
                }
            }
        }
    }
}
