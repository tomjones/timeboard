using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Timeboard.Core;

namespace Timeboard.Board
{
    /// <summary>
    /// The colors of one board theme as frozen brushes (safe to share across boards and threads).
    /// </summary>
    public sealed class BoardPalette
    {
        private const int ShadeLevels = 64;
        private const double DimStrength = 0.42;      // how far a dimmed glyph sits from its tile toward full strength
        private const double BlankTileStrength = 0.5; // how far a blank flap sits from the background toward a lettered one
        private readonly SolidColorBrush[] _shades = new SolidColorBrush[ShadeLevels + 1];

        private BoardPalette(bool isLight, Spec spec)
        {
            IsLight = isLight;

            Background = Solid(spec.Background);
            TileTop = Solid(spec.TileTop);
            TileBottom = Solid(spec.TileBottom);
            BlankTop = Solid(Mix(spec.Background, spec.TileTop, BlankTileStrength));
            BlankBottom = Solid(Mix(spec.Background, spec.TileBottom, BlankTileStrength));
            Glyph = Solid(spec.Glyph);
            GlyphDim = Solid(Mix(spec.TileTop, spec.Glyph, DimStrength));
            Colon = Solid(spec.Colon);
            Split = Solid(spec.Background); // the split is a gap: the background shows through it
            Caption = Solid(spec.Caption);
            Accent = Solid(spec.Accent);
            AccentDim = Solid(Mix(spec.TileTop, spec.Accent, DimStrength));

            ShadeStrength = spec.ShadeStrength;
            for (int i = 0; i <= ShadeLevels; i++)
                _shades[i] = Solid(WithAlpha(spec.Shade, (double)i / ShadeLevels));
        }

        public bool IsLight { get; }

        /// <summary>Multiplier for flip shading (light tiles need less shade to read the same).</summary>
        public double ShadeStrength { get; }

        public Brush Background { get; }

        /// <summary>The upper flap half.</summary>
        public Brush TileTop { get; }

        /// <summary>The lower flap half, one step darker than the upper: the board's only depth cue at rest.</summary>
        public Brush TileBottom { get; }

        /// <summary>The halves of a flap that shows no character: recessed toward the background, so the text
        /// stands out as words and the empty cells keep the grid without competing with it.</summary>
        public Brush BlankTop { get; }

        public Brush BlankBottom { get; }

        public Brush Glyph { get; }

        /// <summary>Glyphs on a row where it is night (when night rows are dimmed), and the moon icon.</summary>
        public Brush GlyphDim { get; }
        public Brush Colon { get; }
        public Brush Split { get; }
        public Brush Caption { get; }

        /// <summary>The characters of a row in this PC's time zone.</summary>
        public Brush Accent { get; }

        /// <summary><see cref="Accent"/> on a dimmed night row.</summary>
        public Brush AccentDim { get; }

        public static BoardPalette Dark { get; } = new BoardPalette(false, new Spec
        {
            Background = Rgb(0x00, 0x00, 0x00), // true black: the pixels are off on OLED panels
            TileTop = Rgb(0x1E, 0x1F, 0x22),
            TileBottom = Rgb(0x19, 0x1A, 0x1D),
            Glyph = Rgb(0xEC, 0xEC, 0xE8),
            Colon = Rgb(0x7F, 0x82, 0x89),
            Caption = Rgb(0x6A, 0x6D, 0x74),
            Accent = Rgb(0xF5, 0xC2, 0x42),
            Shade = Rgb(0x00, 0x00, 0x00),
            ShadeStrength = 1.0,
        });

        public static BoardPalette Light { get; } = new BoardPalette(true, new Spec
        {
            Background = Rgb(0xE6, 0xE8, 0xEB),
            TileTop = Rgb(0xFF, 0xFF, 0xFF),
            TileBottom = Rgb(0xF6, 0xF7, 0xF8),
            Glyph = Rgb(0x14, 0x15, 0x18),
            Colon = Rgb(0x8A, 0x8E, 0x96),
            Caption = Rgb(0x7C, 0x80, 0x88),
            Accent = Rgb(0xE0, 0x5A, 0x00),
            Shade = Rgb(0x1A, 0x1C, 0x20),
            ShadeStrength = 0.6,
        });

        /// <summary>A frozen brush of the shade color at <paramref name="alpha"/> (quantized; cached, no allocation).</summary>
        public Brush Shade(double alpha)
        {
            int level = (int)Math.Round(Clamp01(alpha) * ShadeLevels);
            return _shades[level];
        }

        /// <summary>True if Windows apps use the light theme (HKCU ... Themes\Personalize AppsUseLightTheme == 1).</summary>
        public static bool IsWindowsLightTheme()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return key?.GetValue("AppsUseLightTheme") is int value && value == 1;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Resolves a theme mode to a palette. Auto is light from 07:00 to 19:00 local time.</summary>
        public static BoardPalette Resolve(ThemeMode mode, DateTime localNow)
        {
            switch (mode)
            {
                case ThemeMode.Light:
                    return Light;
                case ThemeMode.System:
                    return IsWindowsLightTheme() ? Light : Dark;
                case ThemeMode.Auto:
                    int hour = localNow.Hour;
                    return hour >= 7 && hour < 19 ? Light : Dark;
                default:
                    return Dark;
            }
        }

        internal static double Clamp01(double value) => value < 0 ? 0 : value > 1 ? 1 : value;

        private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

        private static Color WithAlpha(Color color, double alpha) =>
            Color.FromArgb((byte)Math.Round(Clamp01(alpha) * 255), color.R, color.G, color.B);

        private static Color Mix(Color from, Color to, double amount) => Color.FromRgb(
            (byte)Math.Round(from.R + (to.R - from.R) * amount),
            (byte)Math.Round(from.G + (to.G - from.G) * amount),
            (byte)Math.Round(from.B + (to.B - from.B) * amount));

        private static SolidColorBrush Solid(Color color) => Freeze(new SolidColorBrush(color));


        private static T Freeze<T>(T freezable) where T : Freezable
        {
            freezable.Freeze();
            return freezable;
        }

        private sealed class Spec
        {
            public Color Background, TileTop, TileBottom;
            public Color Glyph, Colon, Caption, Accent, Shade;
            public double ShadeStrength;
        }
    }
}
