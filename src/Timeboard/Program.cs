using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Timeboard.Config;
using Timeboard.Core;
using Timeboard.DevTools;
using Timeboard.Host;

namespace Timeboard
{
    /// <summary>Entry point: maps the Windows screensaver protocol (and the developer switches) onto the runners.</summary>
    internal static class Program
    {
        private static LaunchMode? _mode;
        private static int _fatalReported;
        private static volatile bool _failed;

        [STAThread]
        private static int Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            try
            {
                LaunchOptions options = CommandLine.Parse(args);
                _mode = options.Mode;

                // The Application must exist before any other WPF object; shutdown is always explicit because
                // some modes run without windows and the screensaver closes several at once.
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += OnDispatcherUnhandledException;

                int exitCode = Dispatch(app, options);
                return _failed ? 1 : exitCode;
            }
            catch (Exception ex)
            {
                ReportFatal(ex);
                return 1;
            }
        }

        private static int Dispatch(Application app, LaunchOptions options)
        {
            switch (options.Mode)
            {
                case LaunchMode.ChangePassword:
                    return 0; // Windows 9x password hook; nothing to do on NT.
                case LaunchMode.SelfTest:
                    return RunSelfTest(options.OutputPath);
                case LaunchMode.Render:
                case LaunchMode.RenderConfig:
                case LaunchMode.RenderAddZone:
                    return RenderCommand.Run(options);
            }

            // Every remaining mode shows the board or edits the settings.
            TimeboardSettings settings = SettingsStore.Load(options.SettingsPath);
            switch (options.Mode)
            {
                case LaunchMode.ScreenSaver:
                    return ScreenSaverRunner.Run(app, settings);
                case LaunchMode.Preview:
                    return PreviewHost.Run(app, options.WindowHandle, settings);
                case LaunchMode.Windowed:
                    return WindowedRunner.Run(app, settings);
                default:
                    return ConfigRunner.Run(app, options, settings);
            }
        }

        /// <summary>Runs the self tests, writing results to stdout (when redirected) and to <paramref name="outputPath"/> if given.</summary>
        private static int RunSelfTest(string outputPath)
        {
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                return SelfTest.Run(Console.Out);
            }

            outputPath = Path.GetFullPath(outputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            using var file = new StreamWriter(outputPath, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            using var both = new TeeWriter(Console.Out, file);
            return SelfTest.Run(both);
        }

        private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            // Handle it so WPF does not crash the process with a Windows Error Reporting dialog; shut down instead.
            e.Handled = true;
            ReportFatal(e.Exception);
            Application.Current?.Shutdown(1);
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            // A non-UI thread failed and the runtime is about to terminate the process. Exiting first keeps the
            // crash dialog away (it would appear over the screensaver).
            ReportFatal(e.ExceptionObject as Exception);
            Environment.Exit(1);
        }

        /// <summary>
        /// Logs the first fatal error and tells the user only where someone is there to read it: a message box for
        /// the settings dialog and windowed mode, stderr for the command-line tools, and nothing in /s or /p.
        /// </summary>
        private static void ReportFatal(Exception ex)
        {
            _failed = true;
            if (Interlocked.Exchange(ref _fatalReported, 1) != 0)
            {
                return;
            }

            AppLog.Error($"Unhandled exception in {_mode?.ToString() ?? "startup"} mode.", ex);
            try
            {
                switch (_mode)
                {
                    case LaunchMode.Configure:
                    case LaunchMode.Windowed:
                        MessageBox.Show(
                            "Timeboard ran into a problem and has to close.\n\n" +
                            $"{ex?.Message}\n\nDetails were written to {AppLog.LogPath}",
                            "Timeboard", MessageBoxButton.OK, MessageBoxImage.Error);
                        break;
                    case LaunchMode.Render:
                    case LaunchMode.RenderConfig:
                    case LaunchMode.RenderAddZone:
                    case LaunchMode.SelfTest:
                        Console.Error.WriteLine($"Timeboard: unhandled exception: {ex}");
                        break;
                }
            }
            catch
            {
                // Reporting is best effort; the error is already in the log.
            }
        }

        /// <summary>Writes everything to several writers at once (it does not own or close them).</summary>
        private sealed class TeeWriter : TextWriter
        {
            private readonly TextWriter[] _targets;

            public TeeWriter(params TextWriter[] targets)
                : base(CultureInfo.InvariantCulture)
            {
                _targets = targets;
            }

            public override Encoding Encoding => Encoding.UTF8;

            public override void Write(char value)
            {
                foreach (var target in _targets)
                {
                    target.Write(value);
                }
            }

            public override void Write(string value)
            {
                foreach (var target in _targets)
                {
                    target.Write(value);
                }
            }

            public override void Write(char[] buffer, int index, int count)
            {
                foreach (var target in _targets)
                {
                    target.Write(buffer, index, count);
                }
            }

            public override void Flush()
            {
                foreach (var target in _targets)
                {
                    target.Flush();
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    Flush();
                }

                base.Dispose(disposing);
            }
        }
    }
}
