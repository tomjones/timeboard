using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Timeboard.Board;
using Timeboard.Config;
using Timeboard.Core;

namespace Timeboard.DevTools
{
    /// <summary>
    /// /render, /render-config and /render-addzone: draws the board or a settings view offscreen and saves it as
    /// a PNG, so visuals can be checked without opening a window.
    /// </summary>
    public static class RenderCommand
    {
        private const double MinSize = 16;          // DIPs
        private const double MaxSize = 8192;        // DIPs
        private const int MaxPixelSize = 16384;     // per side, after scaling

        /// <summary>Renders the subject selected by <see cref="LaunchOptions.Mode"/>; prints the PNG path. 0 on success, 1 on error.</summary>
        public static int Run(LaunchOptions options)
        {
            string command = CommandName(options.Mode);
            try
            {
                if (string.IsNullOrWhiteSpace(options.OutputPath))
                {
                    throw new UsageException($"missing output file; usage: {command} <out.png> [options]");
                }

                string outputPath = Path.GetFullPath(options.OutputPath);
                double scale = ReadNumber(options, "scale", 1, 0.1, 8);
                Subject subject = CreateSubject(options);
                var size = new Size(
                    ReadNumber(options, "width", subject.DefaultSize.Width, MinSize, MaxSize),
                    ReadNumber(options, "height", subject.DefaultSize.Height, MinSize, MaxSize));

                SavePng(Render(subject, size, scale), outputPath);
                Console.Out.WriteLine(outputPath);
                return 0;
            }
            catch (UsageException ex)
            {
                Console.Error.WriteLine($"{command}: {ex.Message}");
                return 1;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"{command}: render failed: {ex}");
                return 1;
            }
        }

        private static Subject CreateSubject(LaunchOptions options)
        {
            DateTime utc = ReadUtc(options);
            switch (options.Mode)
            {
                case LaunchMode.Render:
                {
                    bool preview = options.Has("preview");
                    double? flip = options.Has("flip") ? ReadNumber(options, "flip", 0, 0, 1) : (double?)null;
                    var board = new SplitFlapBoard { IsPreview = preview };
                    board.Apply(LoadSettings(options));
                    return new Subject(board, preview ? new Size(152, 112) : new Size(1920, 1080), Brushes.Black,
                        () => board.SnapToTime(utc, flip));
                }

                case LaunchMode.RenderConfig:
                {
                    var view = new ConfigView(LoadSettings(options), null); // null settings path: never saved
                    view.ShowPage(options.Get("page", ConfigView.PageNames[0]));
                    view.ReferenceScreen = ReadScreen(options); // not this machine's display, so renders repeat anywhere
                    return new Subject(view, new Size(860, 720), SystemColors.WindowBrush, () => view.SnapPreview(utc));
                }

                case LaunchMode.RenderAddZone:
                {
                    // As when ConfigView opens the picker: times follow the settings' clock, and cities already on the
                    // board are marked "Added".
                    TimeboardSettings settings = LoadSettings(options);
                    var view = new AddZoneView { ClockFormat = settings.ClockFormat, ExistingZones = settings.Zones, Query = options.Get("query", "") };
                    return new Subject(view, new Size(520, 560), SystemColors.WindowBrush, settle: null);
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(options), options.Mode, "Not a render mode.");
            }
        }

        /// <summary>--screen WIDTHxHEIGHT: the screen the settings preview stands for (default 1920x1080).</summary>
        private static Size ReadScreen(LaunchOptions options)
        {
            string value = options.Get("screen", "1920x1080");
            string[] parts = value.Split('x', 'X');
            if (parts.Length == 2
                && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double width)
                && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double height)
                && width >= MinSize && height >= MinSize && width <= MaxSize && height <= MaxSize)
            {
                return new Size(width, height);
            }

            throw new UsageException($"--screen must be WIDTHxHEIGHT, such as 3440x1440 (got \"{value}\")");
        }

        private static TimeboardSettings LoadSettings(LaunchOptions options)
        {
            TimeboardSettings settings = SettingsStore.Load(options.SettingsPath);
            if (options.Has("theme"))
            {
                string value = options.Get("theme");
                if (!Enum.TryParse(value, ignoreCase: true, out ThemeMode theme) || !Enum.IsDefined(typeof(ThemeMode), theme))
                {
                    throw new UsageException($"--theme must be dark, light, system or auto (got \"{value}\")");
                }

                settings.Theme = theme;
            }

            return settings;
        }

        /// <summary>Lays the subject out at <paramref name="size"/> DIPs and renders it at 96 × <paramref name="scale"/> DPI.</summary>
        internal static BitmapSource Render(Subject subject, Size size, double scale)
        {
            int pixelWidth = (int)Math.Ceiling(size.Width * scale);
            int pixelHeight = (int)Math.Ceiling(size.Height * scale);
            if (pixelWidth > MaxPixelSize || pixelHeight > MaxPixelSize)
            {
                throw new UsageException($"output would be {pixelWidth}x{pixelHeight} px; the limit is {MaxPixelSize} px per side");
            }

            // The opaque root gives transparent views the background they would have in their window, and keeps the
            // element at the bitmap origin whatever its margins.
            var root = new Border { Background = subject.Background, Child = subject.Element };

            // Lay the tree out on the output's pixel grid, as a window on a 96 × scale DPI monitor would. This must come
            // before the first layout: SetRootDpi does not raise OnDpiChanged, so elements only see it when laid out.
            VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
            Layout(root, size);
            subject.Settle?.Invoke(); // after the first layout, so the element snaps at its final size
            Layout(root, size);

            // Let deferred work (bindings, templates, anything the snap queued) run, then settle the layout again.
            root.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Layout(root, size);

            var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(root);
            bitmap.Freeze();
            return bitmap;
        }

        private static void Layout(UIElement root, Size size)
        {
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
        }

        private static void SavePng(BitmapSource bitmap, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(path);
            encoder.Save(stream);
        }

        private static double ReadNumber(LaunchOptions options, string key, double fallback, double min, double max)
        {
            if (!options.Has(key))
            {
                return fallback;
            }

            double value = options.GetDouble(key, double.NaN);
            if (double.IsNaN(value) || value < min || value > max)
            {
                throw new UsageException(FormattableString.Invariant(
                    $"--{key} must be a number from {min} to {max} (got \"{options.Get(key)}\")"));
            }

            return value;
        }

        private static DateTime ReadUtc(LaunchOptions options)
        {
            if (!options.Has("utc"))
            {
                return DateTime.UtcNow;
            }

            string text = options.Get("utc");
            const DateTimeStyles styles = DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal;
            if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, styles, out DateTime utc))
            {
                throw new UsageException($"--utc must be an ISO-8601 date and time such as 2026-10-04T14:05:00Z (got \"{text}\")");
            }

            return DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        }

        private static string CommandName(LaunchMode mode)
        {
            switch (mode)
            {
                case LaunchMode.RenderConfig: return "/render-config";
                case LaunchMode.RenderAddZone: return "/render-addzone";
                default: return "/render";
            }
        }

        /// <summary>What to render: the element, its default size, the background under it, and how to freeze it in time.</summary>
        internal sealed class Subject
        {
            public Subject(FrameworkElement element, Size defaultSize, Brush background, Action settle)
            {
                Element = element;
                DefaultSize = defaultSize;
                Background = background;
                Settle = settle;
            }

            public FrameworkElement Element { get; }

            public Size DefaultSize { get; }

            public Brush Background { get; }

            public Action Settle { get; }
        }

        /// <summary>Bad command-line input: reported as a one-line message instead of a stack trace.</summary>
        private sealed class UsageException : Exception
        {
            public UsageException(string message)
                : base(message)
            {
            }
        }
    }
}
