using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Timeboard.Core;

namespace Timeboard.Board
{
    /// <summary>The outline of one character: a frozen geometry with its baseline origin at (0, 0).</summary>
    public sealed class GlyphOutline
    {
        internal GlyphOutline(Geometry geometry, double advance)
        {
            Geometry = geometry;
            Advance = advance;
            Bounds = geometry.Bounds; // Rect.Empty for blanks
        }

        public Geometry Geometry { get; }

        /// <summary>Advance width in DIPs.</summary>
        public double Advance { get; }

        /// <summary>Ink bounds relative to the baseline origin; empty for blank characters.</summary>
        public Rect Bounds { get; }

        public bool IsBlank => Bounds.IsEmpty || Bounds.Width <= 0 || Bounds.Height <= 0;
    }

    /// <summary>
    /// Character outlines for one typeface at one em size, built once with
    /// <see cref="FormattedText.BuildGeometry"/> (which also handles font fallback) and frozen.
    /// Instances are shared through <see cref="Get"/> so boards of equal size reuse them.
    /// </summary>
    public sealed class GlyphCache
    {
        private const int MaxSharedCaches = 12;
        private static readonly object SharedLock = new object();
        private static readonly LinkedList<GlyphCache> Shared = new LinkedList<GlyphCache>(); // most recently used first

        private readonly Dictionary<char, GlyphOutline> _outlines = new Dictionary<char, GlyphOutline>();
        private readonly double _pixelsPerDip;

        private GlyphCache(Typeface typeface, double emSize, double pixelsPerDip)
        {
            Typeface = typeface;
            EmSize = emSize;
            _pixelsPerDip = pixelsPerDip;

            // Measure the cap height from real ink rather than font metrics, so fallback fonts behave too.
            var h = Build('H');
            CapHeight = h.IsBlank ? emSize * 0.7 : -h.Bounds.Top;
        }

        public Typeface Typeface { get; }
        public double EmSize { get; }

        /// <summary>Height of a capital letter above the baseline, in DIPs.</summary>
        public double CapHeight { get; }

        /// <summary>Returns the shared cache for this typeface, em size and DPI (created on first use).</summary>
        public static GlyphCache Get(Typeface typeface, double emSize, double pixelsPerDip)
        {
            if (typeface == null)
                throw new ArgumentNullException(nameof(typeface));
            emSize = Math.Max(0.5, Math.Round(emSize * 64) / 64); // tolerate float noise in the key
            lock (SharedLock)
            {
                for (var node = Shared.First; node != null; node = node.Next)
                {
                    var cache = node.Value;
                    if (cache.EmSize == emSize && cache._pixelsPerDip == pixelsPerDip && cache.Typeface.Equals(typeface))
                    {
                        Shared.Remove(node);
                        Shared.AddFirst(node);
                        return cache;
                    }
                }

                var created = new GlyphCache(typeface, emSize, pixelsPerDip);
                Shared.AddFirst(created);
                while (Shared.Count > MaxSharedCaches)
                    Shared.RemoveLast();
                return created;
            }
        }

        public GlyphOutline this[char c]
        {
            get
            {
                lock (_outlines)
                {
                    if (!_outlines.TryGetValue(c, out var outline))
                    {
                        outline = Build(c);
                        _outlines[c] = outline;
                    }
                    return outline;
                }
            }
        }

        /// <summary>Total advance of <paramref name="text"/> with <paramref name="tracking"/> (em fraction) between letters.</summary>
        public double MeasureWidth(string text, double tracking)
        {
            if (string.IsNullOrEmpty(text))
                return 0;
            double width = 0;
            foreach (char c in text)
                width += this[c].Advance;
            return width + tracking * EmSize * (text.Length - 1);
        }

        private GlyphOutline Build(char c)
        {
            // Half of a surrogate pair can't be shaped alone; it would draw as a missing-glyph box.
            if (char.IsSurrogate(c))
                return new GlyphOutline(Geometry.Empty, 0);

            var text = new FormattedText(
                c.ToString(),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                Typeface,
                EmSize,
                Brushes.Black,
                _pixelsPerDip);

            Geometry geometry = text.BuildGeometry(new Point(0, -text.Baseline));
            if (geometry == null || geometry.IsEmpty())
                geometry = Geometry.Empty;
            else
                geometry = PathGeometry.CreateFromGeometry(geometry);
            if (!geometry.IsFrozen)
                geometry.Freeze();
            return new GlyphOutline(geometry, text.WidthIncludingTrailingWhitespace);
        }
    }

    /// <summary>The typefaces of one board font: the flap face and the caption face.</summary>
    public sealed class BoardTypefaces
    {
        internal BoardTypefaces(Typeface flap, Typeface caption)
        {
            Flap = flap;
            Caption = caption;
        }

        public Typeface Flap { get; }
        public Typeface Caption { get; }
    }

    /// <summary>
    /// The fonts a board can be set in. Bahnschrift ships with Windows; the others are embedded as resources
    /// (Assets/Fonts), so the program stays a single file. Anything that fails to load falls back to Bahnschrift,
    /// and Bahnschrift to Segoe UI.
    /// </summary>
    public static class BoardFonts
    {
        private static readonly Uri EmbeddedFonts = new Uri("pack://application:,,,/Timeboard;component/Assets/Fonts/");
        private static readonly Dictionary<BoardFont, BoardTypefaces> Loaded = new Dictionary<BoardFont, BoardTypefaces>();

        /// <summary>Every font, in the order the settings offer them.</summary>
        public static IReadOnlyList<BoardFont> All { get; } = (BoardFont[])Enum.GetValues(typeof(BoardFont));

        /// <summary>The name shown in the settings.</summary>
        public static string DisplayName(BoardFont font)
        {
            switch (font)
            {
                case BoardFont.RobotoCondensed: return "Roboto";
                case BoardFont.BarlowSemiCondensed: return "Barlow";
                case BoardFont.Oswald: return "Oswald";
                case BoardFont.PlexSansCondensed: return "IBM Plex Sans";
                case BoardFont.FiraSansCondensed: return "Fira Sans";
                case BoardFont.SairaSemiCondensed: return "Saira";
                case BoardFont.PlexMono: return "IBM Plex Mono";
                default: return "Bahnschrift";
            }
        }

        /// <summary>The typefaces for <paramref name="font"/> (created once; a FontFamily built from a pack URI is never collected).</summary>
        public static BoardTypefaces For(BoardFont font)
        {
            lock (Loaded)
            {
                if (!Loaded.TryGetValue(font, out var typefaces))
                {
                    typefaces = Load(font);
                    Loaded[font] = typefaces;
                }
                return typefaces;
            }
        }

        private static BoardTypefaces Load(BoardFont font)
        {
            switch (font)
            {
                case BoardFont.RobotoCondensed: return Embedded("Roboto Condensed", FontWeights.Normal);
                case BoardFont.BarlowSemiCondensed: return Embedded("Barlow Semi Condensed", FontWeights.Medium);
                case BoardFont.Oswald: return Embedded("Oswald", FontWeights.Normal);
                case BoardFont.PlexSansCondensed: return Embedded("IBM Plex Sans Condensed", FontWeights.Medium);
                case BoardFont.FiraSansCondensed: return Embedded("Fira Sans Condensed", FontWeights.Medium);
                case BoardFont.SairaSemiCondensed: return Embedded("Saira SemiCondensed", FontWeights.Medium);
                case BoardFont.PlexMono: return Embedded("IBM Plex Mono", FontWeights.Medium);
                default: return Bahnschrift();
            }
        }

        /// <summary>An embedded family comes in one weight, which serves the flaps and the captions alike.</summary>
        private static BoardTypefaces Embedded(string familyName, FontWeight weight)
        {
            try
            {
                var typeface = new Typeface(new FontFamily(EmbeddedFonts, "./#" + familyName), FontStyles.Normal, weight, FontStretches.Normal);
                if (typeface.TryGetGlyphTypeface(out _))
                    return new BoardTypefaces(typeface, typeface);
            }
            catch (Exception ex) when (ex is UriFormatException || ex is InvalidOperationException || ex is System.IO.IOException || ex is NotSupportedException)
            {
                // Fall through: a board in the wrong typeface is better than no board.
            }
            return Bahnschrift();
        }

        private static BoardTypefaces Bahnschrift() => new BoardTypefaces(
            System("Bahnschrift", FontWeights.Normal, FontStretches.SemiCondensed, FontWeights.SemiBold),
            System("Bahnschrift", FontWeights.Normal, FontStretches.Normal, FontWeights.Normal));

        private static Typeface System(string familyName, FontWeight weight, FontStretch stretch, FontWeight fallbackWeight)
        {
            var preferred = new Typeface(new FontFamily(familyName), FontStyles.Normal, weight, stretch);
            if (preferred.TryGetGlyphTypeface(out _))
                return preferred;
            return new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, fallbackWeight, FontStretches.Normal);
        }
    }
}
