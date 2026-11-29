using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Timeboard.Core;

namespace Timeboard.Board
{
    /// <summary>
    /// Draws the board for one <see cref="BoardGeometry"/> and <see cref="BoardPalette"/>: flap cells (in
    /// cell-local coordinates, 0..w × 0..h), the captions and the colons.
    /// </summary>
    /// <remarks>
    /// Everything a frame needs is built once and frozen: tile shapes, pens, a table of fold transforms, and
    /// (on first use) each character's positioned outline. Drawing an animation frame allocates nothing of its own.
    /// </remarks>
    public sealed class FlapRenderer
    {
        // Glyphs: cap height relative to the cell, and the widest ink allowed before a glyph is condensed.
        private const double GlyphCapRatio = 0.58;
        private const double GlyphMaxInkRatio = 0.82;
        private const double GlyphFitRatio = 0.78;   // widest ordinary capital, as a share of the cell width
        private const string FitSample = "ABDGHNOU048";
        private const double IconRadiusRatio = 0.33;  // sun and moon icons, as a share of the cell width

        private const double CaptionTracking = 0.22; // caption letter spacing, in ems

        // Flip shading (shade-color opacity).
        private const double FallingShade = 0.45;    // phase 1: the old top half darkens as it falls
        private const double RisingShade = 0.35;     // phase 2: the new bottom half starts shaded
        private const double RevealShade = 0.30;     // phase 1: the newly revealed top half starts in shadow
        private const double CastShade = 0.28;       // around mid-flip: shadow cast onto the old bottom half
        private const double SettleFraction = 0.18;  // tail of phase 2 spent on the settle bounce
        private const double SettleAngle = 0.20;     // radians (~11°)

        private const int ScaleSteps = 256;

        // On tiny tiles (e.g. the Windows preview monitor) a full-strength 1 px split would cut the glyphs in two.
        private const double TinyTilePixels = 12;    // cell width in device pixels
        private const double TinySplitOpacity = 0.35;

        private readonly double _w;
        private readonly double _h;
        private readonly double _px;                 // one device pixel in DIPs
        private readonly Geometry _topTile;
        private readonly Geometry _bottomTile;
        private readonly Rect _splitRect;
        private readonly Transform[] _foldScales;    // vertical scale about the split, quantized
        private readonly Brush _splitBrush;          // faded on tiny tiles
        private readonly double _shadeStrength;
        private readonly GlyphCache _glyphCache;
        private readonly Dictionary<char, Geometry> _cellGlyphs = new Dictionary<char, Geometry>();

        public FlapRenderer(BoardGeometry geometry, BoardPalette palette, BoardTypefaces typefaces)
        {
            Geometry = geometry ?? throw new ArgumentNullException(nameof(geometry));
            Palette = palette ?? throw new ArgumentNullException(nameof(palette));
            Typefaces = typefaces ?? throw new ArgumentNullException(nameof(typefaces));

            _w = geometry.CellWidth;
            _h = geometry.CellHeight;
            _px = geometry.DevicePixel;
            double half = geometry.HalfHeight;
            double gap = geometry.SplitGap;
            double radius = geometry.CornerRadius;

            // The halves meet square at the split, so a settled flap reads as one rounded tile with a hairline through it.
            _topTile = Freeze(Tile(new Rect(0, 0, _w, half), radius, 0));
            _bottomTile = Freeze(Tile(new Rect(0, half + gap, _w, half), 0, radius));
            _splitRect = new Rect(0, half, _w, gap);
            _splitBrush = _w / _px >= TinyTilePixels ? palette.Split : Faded(palette.Split, TinySplitOpacity);
            _shadeStrength = palette.ShadeStrength;

            _foldScales = new Transform[ScaleSteps + 1];
            for (int i = 0; i <= ScaleSteps; i++)
                _foldScales[i] = Freeze(new ScaleTransform(1, (double)i / ScaleSteps, 0, _h / 2));

            var flapFont = typefaces.Flap;
            double emSize = GlyphCapRatio * _h / CapRatio(flapFont);
            _glyphCache = GlyphCache.Get(flapFont, emSize, geometry.DpiScale);

            // A face wider than the flap was drawn for (a fallback font, say) is set smaller, so its ordinary
            // capitals fit without each being squeezed by a different amount.
            double widest = 0;
            foreach (char c in FitSample)
                widest = Math.Max(widest, _glyphCache[c].Bounds.IsEmpty ? 0 : _glyphCache[c].Bounds.Width);
            if (widest > GlyphFitRatio * _w)
                _glyphCache = GlyphCache.Get(flapFont, emSize * GlyphFitRatio * _w / widest, geometry.DpiScale);
        }

        public BoardGeometry Geometry { get; }
        public BoardPalette Palette { get; }
        public BoardTypefaces Typefaces { get; }

        /// <summary>Draws <paramref name="cell"/> as it currently looks, its character in <paramref name="ink"/> (default: the glyph color).</summary>
        public void DrawCell(DrawingContext dc, FlapCell cell, Brush ink = null)
        {
            if (cell.IsFlipping)
                DrawFlip(dc, cell.FlipFrom, cell.FlipTo, cell.FlipProgress, ink);
            else
                DrawStatic(dc, cell.Current, ink);
        }

        /// <summary>Draws a settled flap showing <paramref name="c"/>.</summary>
        public void DrawStatic(DrawingContext dc, char c, Brush ink = null)
        {
            ink = ink ?? Palette.Glyph;
            DrawHalf(dc, top: true, c, 0, ink);
            DrawHalf(dc, top: false, c, 0, ink);
            DrawSplit(dc);
        }

        /// <summary>
        /// Draws a flap mid-flip from <paramref name="from"/> to <paramref name="to"/> at linear
        /// <paramref name="progress"/> (0..1). Phase 1 folds the old top half down onto the split; phase 2
        /// unfolds the new bottom half from the split, with a small settle at the end.
        /// </summary>
        public void DrawFlip(DrawingContext dc, char from, char to, double progress, Brush ink = null)
        {
            ink = ink ?? Palette.Glyph;
            double p = BoardPalette.Clamp01(progress);
            if (p < 0.5)
            {
                double q = p / 0.5;
                double fold = q * q; // ease-in: the flap accelerates as it falls (0 = upright, 1 = edge-on)
                DrawHalf(dc, top: true, to, RevealShade * (1 - q), ink);
                DrawHalf(dc, top: false, from, CastShade * fold, ink); // the falling flap starts to shade the bottom
                DrawSplit(dc);

                dc.PushTransform(FoldScale(Math.Cos(fold * Math.PI / 2)));
                DrawHalf(dc, top: true, from, FallingShade * fold, ink);
                dc.Pop();
            }
            else
            {
                double q = (p - 0.5) / 0.5;
                double angle; // radians away from flat
                if (q < 1 - SettleFraction)
                {
                    double t = q / (1 - SettleFraction);
                    angle = Math.PI / 2 * (1 - t) * (1 - t); // ease-out
                }
                else
                {
                    double t = (q - (1 - SettleFraction)) / SettleFraction;
                    angle = SettleAngle * Math.Sin(Math.PI * t); // a tiny bounce off the stop
                }
                double open = angle / (Math.PI / 2);

                DrawHalf(dc, top: true, to, 0, ink);
                DrawHalf(dc, top: false, from, CastShade * open, ink);
                DrawSplit(dc);

                dc.PushTransform(FoldScale(Math.Cos(angle)));
                DrawHalf(dc, top: false, to, RisingShade * open, ink);
                dc.Pop();
            }
        }

        /// <summary>Draws the column captions, if the board has them.</summary>
        public void DrawCaptions(DrawingContext dc)
        {
            var g = Geometry;
            if (g.IsEmpty || !g.HasCaptions)
                return;

            var font = Typefaces.Caption;
            var cache = GlyphCache.Get(font, g.CaptionCapHeight / CapRatio(font), g.DpiScale);
            foreach (var caption in g.Captions)
            {
                double x = caption.Left;
                if (caption.AlignRight)
                    x = caption.Right - cache.MeasureWidth(caption.Text, CaptionTracking);
                DrawTrackedText(dc, cache, caption.Text, x, SnapY(caption.Baseline), CaptionTracking, Palette.Caption);
            }
        }

        /// <summary>Draws the colon separators of every row.</summary>
        public void DrawColons(DrawingContext dc)
        {
            var g = Geometry;
            if (g.IsEmpty)
                return;

            double dot = g.ColonDotSize;
            double dotRadius = dot / 2;
            for (int r = 0; r < g.RowCount; r++)
            {
                double top = g.RowTop(r);
                foreach (double cx in g.ColonCenters)
                {
                    double x = SnapX(cx - dot / 2);
                    dc.DrawRoundedRectangle(Palette.Colon, null, new Rect(x, SnapY(top + g.ColonUpperY - dot / 2), dot, dot), dotRadius, dotRadius);
                    dc.DrawRoundedRectangle(Palette.Colon, null, new Rect(x, SnapY(top + g.ColonLowerY - dot / 2), dot, dot), dotRadius, dotRadius);
                }
            }
        }

        private void DrawHalf(DrawingContext dc, bool top, char c, double shade, Brush ink)
        {
            var tile = top ? _topTile : _bottomTile;
            var glyph = CellGlyph(c);
            Brush fill = glyph != null
                ? (top ? Palette.TileTop : Palette.TileBottom)
                : (top ? Palette.BlankTop : Palette.BlankBottom);
            dc.DrawGeometry(fill, null, tile);

            dc.PushClip(tile);
            if (glyph != null)
                dc.DrawGeometry(ink, null, glyph);
            shade *= _shadeStrength;
            if (shade > 0.004)
                dc.DrawRectangle(Palette.Shade(shade), null, tile.Bounds);
            dc.Pop();
        }

        private void DrawSplit(DrawingContext dc) => dc.DrawRectangle(_splitBrush, null, _splitRect);

        private Transform FoldScale(double scale)
        {
            int step = (int)Math.Round(BoardPalette.Clamp01(scale) * ScaleSteps);
            return _foldScales[step];
        }

        /// <summary>The outline of <paramref name="c"/> placed in the cell: cap height centered on the split; null for blanks.</summary>
        private Geometry CellGlyph(char c)
        {
            if (c == ' ')
                return null;
            if (_cellGlyphs.TryGetValue(c, out var placed))
                return placed;

            if (c == BoardModel.Sun || c == BoardModel.Moon)
            {
                placed = c == BoardModel.Sun ? SunIcon() : MoonIcon();
                _cellGlyphs[c] = placed;
                return placed;
            }

            var outline = _glyphCache[c];
            if (outline.IsBlank)
            {
                _cellGlyphs[c] = null;
                return null;
            }

            // Condense the rare glyph that is too wide for the flap (e.g. 'W', 'M'), then center its ink.
            var ink = outline.Bounds;
            double maxInk = GlyphMaxInkRatio * _w;
            double scaleX = ink.Width > maxInk ? maxInk / ink.Width : 1;
            double offsetX = (_w - ink.Width * scaleX) / 2 - ink.Left * scaleX;
            double baseline = (_h + _glyphCache.CapHeight) / 2;

            placed = new GeometryGroup
            {
                Children = { outline.Geometry },
                Transform = new MatrixTransform(scaleX, 0, 0, 1, offsetX, baseline),
            };
            placed.Freeze();
            _cellGlyphs[c] = placed;
            return placed;
        }

        /// <summary>The day icon: a disc with eight rays, centered on the split.</summary>
        private Geometry SunIcon()
        {
            var center = new Point(_w / 2, _h / 2);
            double radius = IconRadiusRatio * _w;
            var sun = new GeometryGroup { FillRule = FillRule.Nonzero };
            sun.Children.Add(new EllipseGeometry(center, radius * 0.44, radius * 0.44));
            double rayWidth = radius * 0.17;
            for (int i = 0; i < 8; i++)
            {
                var ray = new RectangleGeometry(
                    new Rect(center.X - rayWidth / 2, center.Y - radius, rayWidth, radius * 0.30), rayWidth / 2, rayWidth / 2,
                    new RotateTransform(i * 45, center.X, center.Y));
                sun.Children.Add(ray);
            }
            sun.Freeze();
            return sun;
        }

        /// <summary>The night icon: a crescent (a disc minus a disc offset up and to the right), centered on the split.</summary>
        private Geometry MoonIcon()
        {
            var center = new Point(_w / 2, _h / 2);
            double radius = IconRadiusRatio * _w * 0.86;
            var disc = new EllipseGeometry(center, radius, radius);
            var bite = new EllipseGeometry(new Point(center.X + radius * 0.52, center.Y - radius * 0.34), radius * 0.86, radius * 0.86);
            var moon = new CombinedGeometry(GeometryCombineMode.Exclude, disc, bite);
            moon.Freeze();
            return moon;
        }

        private static void DrawTrackedText(DrawingContext dc, GlyphCache cache, string text, double x, double baseline, double tracking, Brush brush)
        {
            double spacing = tracking * cache.EmSize;
            foreach (char c in text)
            {
                var outline = cache[c];
                if (!outline.IsBlank)
                {
                    dc.PushTransform(new TranslateTransform(x, baseline));
                    dc.DrawGeometry(brush, null, outline.Geometry);
                    dc.Pop();
                }
                x += outline.Advance + spacing;
            }
        }

        private double SnapX(double x) => Math.Round(x / _px) * _px;

        private double SnapY(double y) => Math.Round(y / _px) * _px;

        /// <summary>Cap height as a fraction of the em size for <paramref name="typeface"/>.</summary>
        private static double CapRatio(Typeface typeface) =>
            typeface.TryGetGlyphTypeface(out var glyphs) && glyphs.CapsHeight > 0.3 ? glyphs.CapsHeight : 0.7;

        /// <summary>A rectangle with separate top and bottom corner radii.</summary>
        private static Geometry Tile(Rect r, double topRadius, double bottomRadius)
        {
            double tr = Math.Min(topRadius, Math.Min(r.Width, r.Height) / 2);
            double br = Math.Min(bottomRadius, Math.Min(r.Width, r.Height) / 2);
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(new Point(r.Left + tr, r.Top), isFilled: true, isClosed: true);
                ctx.LineTo(new Point(r.Right - tr, r.Top), true, false);
                ctx.ArcTo(new Point(r.Right, r.Top + tr), new Size(tr, tr), 0, false, SweepDirection.Clockwise, true, false);
                ctx.LineTo(new Point(r.Right, r.Bottom - br), true, false);
                ctx.ArcTo(new Point(r.Right - br, r.Bottom), new Size(br, br), 0, false, SweepDirection.Clockwise, true, false);
                ctx.LineTo(new Point(r.Left + br, r.Bottom), true, false);
                ctx.ArcTo(new Point(r.Left, r.Bottom - br), new Size(br, br), 0, false, SweepDirection.Clockwise, true, false);
                ctx.LineTo(new Point(r.Left, r.Top + tr), true, false);
                ctx.ArcTo(new Point(r.Left + tr, r.Top), new Size(tr, tr), 0, false, SweepDirection.Clockwise, true, false);
            }
            return geometry;
        }

        private static Brush Faded(Brush brush, double opacity)
        {
            var faded = brush.CloneCurrentValue();
            faded.Opacity *= opacity;
            return Freeze(faded);
        }

        private static T Freeze<T>(T freezable) where T : Freezable
        {
            freezable.Freeze();
            return freezable;
        }
    }
}
