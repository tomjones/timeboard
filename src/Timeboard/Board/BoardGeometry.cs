using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Timeboard.Core;

namespace Timeboard.Board
{
    /// <summary>One flap cell's place on the board.</summary>
    public readonly struct CellSlot
    {
        public CellSlot(int row, int column, int index, Rect bounds)
        {
            Row = row;
            Column = column;
            Index = index;
            Bounds = bounds;
        }

        public int Row { get; }

        /// <summary>Index into <see cref="BoardLayout.Columns"/>.</summary>
        public int Column { get; }

        /// <summary>Cell index within its column.</summary>
        public int Index { get; }

        public Rect Bounds { get; }
    }

    /// <summary>A column header caption: drawn on <see cref="Baseline"/>, from <see cref="Left"/> (or ending at <see cref="Right"/>).</summary>
    public readonly struct CaptionSlot
    {
        public CaptionSlot(string text, double left, double right, double baseline, bool alignRight)
        {
            Text = text;
            Left = left;
            Right = right;
            Baseline = baseline;
            AlignRight = alignRight;
        }

        public string Text { get; }
        public double Left { get; }
        public double Right { get; }
        public double Baseline { get; }
        public bool AlignRight { get; }
    }

    /// <summary>
    /// Where everything on the board goes, for one layout, row count and render size. Proportions follow the
    /// visual spec in cell-width units (w); the board is scaled to fit and centered, and every edge that
    /// matters (cells, split, rows) lands on whole device pixels so tiles stay crisp at any DPI.
    /// All coordinates are DIPs relative to the board element.
    /// </summary>
    public sealed class BoardGeometry
    {
        /// <summary>Proportions from the visual spec, in cell widths (w) unless noted.</summary>
        internal static class Spec
        {
            public const double CellAspect = 1.70;           // h = 1.7 w
            public const double CellGap = 0.09;              // between cells of a column
            public const double RowGap = 0.28;               // between rows
            public const double ColonDot = 0.11;
            public const double ColonUpper = 0.37;           // × h, dot centers
            public const double ColonLower = 0.63;
            public const double CornerRadius = 0.10;
            public const double SplitGap = 0.012;            // × h, at least one device pixel
            public const double CaptionCap = 0.14;           // × h, caption cap height
            public const double CaptionToRows = 0.30;        // × h, caption baseline → first row
            public const double MaxCellHeight = 0.125;       // × screen height: the tallest a flap gets on a screen
            public const double ScreenMinHeight = 480;       // DIPs: areas at least this tall count as screens
            public const double MinCaptionCap = 6;           // DIPs: the legibility floor on dense or small boards
            public const double MaxCaptionCap = 0.26;        // × h: how far that floor may raise the captions
        }

        private readonly double[] _rowTops;
        private readonly double[] _columnLefts;
        private readonly double[] _columnRights;

        private BoardGeometry(double dpiScale)
        {
            DpiScale = dpiScale;
            _rowTops = Array.Empty<double>();
            _columnLefts = Array.Empty<double>();
            _columnRights = Array.Empty<double>();
            Cells = Array.Empty<CellSlot>();
            ColonCenters = Array.Empty<double>();
            Captions = Array.Empty<CaptionSlot>();
            IsEmpty = true;
        }

        private BoardGeometry(double dpiScale, PixelLayout px, int rowCount, int originX, int originY, BoardLayout layout,
            bool hasCaptions)
        {
            double D(double devicePixels) => devicePixels / dpiScale;
            double X(double devicePixels) => (originX + devicePixels) / dpiScale;
            double Y(double devicePixels) => (originY + devicePixels) / dpiScale;

            DpiScale = dpiScale;
            RowCount = rowCount;
            CellWidth = D(px.W);
            CellHeight = D(px.H);
            CellPitch = D(px.W + px.CellGap);
            SplitGap = D(px.SplitGap);
            HalfHeight = D((px.H - px.SplitGap) / 2);
            CornerRadius = D(Math.Max(1, Math.Round(Spec.CornerRadius * px.W)));
            BoardRect = new Rect(X(0), Y(0), D(px.TotalW), D(px.TotalH));
            TilesRect = new Rect(X(px.ColumnLefts[0]), Y(px.RowsTop), D(px.TilesRight - px.ColumnLefts[0]), D(px.TotalH - px.RowsTop));

            _rowTops = new double[rowCount];
            for (int r = 0; r < rowCount; r++)
                _rowTops[r] = Y(px.RowsTop + r * (px.H + px.RowGap));

            int columnCount = layout.Columns.Count;
            _columnLefts = px.ColumnLefts.Select(X).ToArray();
            _columnRights = px.ColumnRights.Select(X).ToArray();

            var cells = new List<CellSlot>();
            for (int r = 0; r < rowCount; r++)
            {
                for (int c = 0; c < columnCount; c++)
                {
                    for (int i = 0; i < layout.Columns[c].Cells; i++)
                    {
                        double left = X(px.ColumnLefts[c] + i * (px.W + px.CellGap));
                        cells.Add(new CellSlot(r, c, i, new Rect(left, _rowTops[r], CellWidth, CellHeight)));
                    }
                }
            }
            Cells = cells;

            ColonCenters = px.ColonCenters.Select(X).ToArray();
            ColonDotSize = D(Math.Max(1, Math.Round(Spec.ColonDot * px.W)));

            HasCaptions = hasCaptions;
            CaptionCapHeight = D(px.CaptionCap);
            if (hasCaptions)
            {
                var captions = new List<CaptionSlot>();
                for (int c = 0; c < columnCount; c++)
                {
                    var column = layout.Columns[c];
                    if (string.IsNullOrEmpty(column.Caption))
                        continue;
                    // The offset column's values are right-aligned, so its caption is too.
                    bool alignRight = column.Kind == ColumnKind.Offset;
                    captions.Add(new CaptionSlot(column.Caption, _columnLefts[c], _columnRights[c], Y(px.CaptionBaseline), alignRight));
                }
                Captions = captions;
            }
            else
            {
                Captions = Array.Empty<CaptionSlot>();
            }
        }

        /// <summary>True when there is no room to draw anything (zero size or no rows).</summary>
        public bool IsEmpty { get; }

        public double DpiScale { get; }

        /// <summary>One device pixel in DIPs.</summary>
        public double DevicePixel => 1 / DpiScale;

        public int RowCount { get; }
        public double CellWidth { get; }
        public double CellHeight { get; }

        /// <summary>The distance from one cell of a column to the next: the cell width plus the gap.</summary>
        public double CellPitch { get; }

        /// <summary>Height of the gap between the two flap halves (≥ 1 device pixel).</summary>
        public double SplitGap { get; }

        /// <summary>Height of each flap half; the split gap sits between them, so H = 2·HalfHeight + SplitGap.</summary>
        public double HalfHeight { get; }

        public double CornerRadius { get; }

        /// <summary>Bounds of everything drawn: the captions and the tiles.</summary>
        public Rect BoardRect { get; }

        /// <summary>Bounds of the tile area only (first cell's left to last cell's right, all rows).</summary>
        public Rect TilesRect { get; }

        /// <summary>Every cell, row-major, then column, then index.</summary>
        public IReadOnlyList<CellSlot> Cells { get; }

        /// <summary>X centers of the colon separators (identical on every row).</summary>
        public IReadOnlyList<double> ColonCenters { get; }

        public double ColonDotSize { get; }

        public bool HasCaptions { get; }
        public IReadOnlyList<CaptionSlot> Captions { get; }
        public double CaptionCapHeight { get; }

        public double RowTop(int row) => _rowTops[row];

        public double RowCenterY(int row) => _rowTops[row] + CellHeight / 2;

        public double ColumnLeft(int column) => _columnLefts[column];

        public double ColumnRight(int column) => _columnRights[column];

        /// <summary>Y positions (relative to a row's top) of the two colon dot centers.</summary>
        public double ColonUpperY => Spec.ColonUpper * CellHeight;

        public double ColonLowerY => Spec.ColonLower * CellHeight;

        /// <summary>
        /// Computes the geometry. The board fills at most 88% × 82% of <paramref name="available"/>
        /// (preview: 94% × 90%) and never exceeds it after pixel rounding.
        /// </summary>
        public static BoardGeometry Compute(BoardLayout layout, int rowCount, Size available, bool preview, double dpiScale = 1.0)
        {
            if (layout == null)
                throw new ArgumentNullException(nameof(layout));
            if (!(dpiScale > 0) || double.IsInfinity(dpiScale))
                dpiScale = 1.0;
            if (rowCount <= 0 || layout.Columns.Count == 0 || !IsUsable(available))
                return new BoardGeometry(dpiScale);

            bool hasCaptions = !preview && layout.ShowCaptions && layout.Columns.Any(c => !string.IsNullOrEmpty(c.Caption));

            double availW = Math.Floor(available.Width * dpiScale);
            double availH = Math.Floor(available.Height * dpiScale);
            double fillW = WidthShare(preview);
            double fillH = preview ? 0.90 : 0.82;

            // Ideal cell width in device pixels from the proportional units, then shrink until the
            // pixel-rounded layout really fits.
            double unitsW = WidthUnits(layout);
            double unitsH = HeightUnits(rowCount, hasCaptions);
            double ideal = Math.Min(availW * fillW / unitsW, availH * fillH / unitsH);

            // A board with only a few rows would otherwise grow until it spans the screen (three cities on an
            // ultrawide monitor become a wall of type), so on a screen a flap is never taller than a set share
            // of the height. Small panels such as the settings preview are exempt: there the board should fill.
            if (!preview && availH >= Spec.ScreenMinHeight * dpiScale)
                ideal = Math.Min(ideal, Spec.MaxCellHeight * availH / Spec.CellAspect);
            int w = Math.Max(1, (int)Math.Floor(ideal));

            PixelLayout px = PixelLayout.Build(layout, rowCount, w, hasCaptions, dpiScale);
            while (w > 1 && (px.TotalW > availW || px.TotalH > availH))
                px = PixelLayout.Build(layout, rowCount, --w, hasCaptions, dpiScale);

            int originX = (int)Math.Floor((availW - px.TotalW) / 2);
            int originY = (int)Math.Floor((availH - px.TotalH) / 2);
            return new BoardGeometry(dpiScale, px, rowCount, originX, originY, layout, hasCaptions);
        }

        /// <summary>
        /// How many more cells fit across the board's share of the width at the cell size <see cref="Compute"/>
        /// chooses for <paramref name="layout"/>. A board limited by its height (most boards on a landscape
        /// screen, and every board on an ultrawide one) has room to spare; one limited by its width has none.
        /// </summary>
        public static int SpareCells(BoardLayout layout, int rowCount, Size available, bool preview, double dpiScale = 1.0)
        {
            var geometry = Compute(layout, rowCount, available, preview, dpiScale);
            if (geometry.IsEmpty)
                return 0;
            double spare = available.Width * WidthShare(preview) - geometry.BoardRect.Width;
            return Math.Max(0, (int)Math.Floor(spare / geometry.CellPitch + 1e-9));
        }

        /// <summary>The share of the available width the board may fill.</summary>
        private static double WidthShare(bool preview) => preview ? 0.94 : 0.88;

        private static bool IsUsable(Size size) =>
            size.Width >= 1 && size.Height >= 1 && !double.IsInfinity(size.Width) && !double.IsInfinity(size.Height);

        private static double WidthUnits(BoardLayout layout)
        {
            double units = 0;
            foreach (var column in layout.Columns)
                units += column.GapBefore + column.Cells + (column.Cells - 1) * Spec.CellGap;
            return units;
        }

        private static double HeightUnits(int rows, bool hasCaptions) =>
            (rows * Spec.CellAspect + (rows - 1) * Spec.RowGap) + HeaderHeight(hasCaptions) * Spec.CellAspect;

        /// <summary>Header height above the first row, in cell heights.</summary>
        private static double HeaderHeight(bool hasCaptions) =>
            hasCaptions ? Spec.CaptionCap + Spec.CaptionToRows : 0;

        /// <summary>The board laid out in whole device pixels with its top-left at (0, 0).</summary>
        private sealed class PixelLayout
        {
            public int W, H, SplitGap, CellGap, RowGap, CaptionCap;
            public double TotalW, TotalH, RowsTop, TilesRight;
            public double CaptionBaseline;
            public double[] ColumnLefts, ColumnRights;
            public List<double> ColonCenters = new List<double>();

            public static PixelLayout Build(BoardLayout layout, int rows, int w, bool hasCaptions, double dpiScale)
            {
                var px = new PixelLayout { W = w };

                // Cell height: keep the two halves equal so the split falls on a whole pixel.
                px.H = Math.Max(3, Round(Spec.CellAspect * w));
                px.SplitGap = Math.Max(1, Round(Spec.SplitGap * px.H));
                if ((px.H - px.SplitGap) % 2 != 0)
                    px.H++;
                px.CellGap = AtLeastOne(Spec.CellGap * w);
                px.RowGap = AtLeastOne(Spec.RowGap * w);

                // Horizontal: the columns and the gaps between them.
                double x = 0;
                int count = layout.Columns.Count;
                px.ColumnLefts = new double[count];
                px.ColumnRights = new double[count];
                for (int c = 0; c < count; c++)
                {
                    var column = layout.Columns[c];
                    double gap = column.GapBefore > 0 ? AtLeastOne(column.GapBefore * w) : 0;
                    if (column.ColonBefore)
                        px.ColonCenters.Add(x + gap / 2);
                    x += gap;
                    px.ColumnLefts[c] = x;
                    x += column.Cells * w + (column.Cells - 1) * px.CellGap;
                    px.ColumnRights[c] = x;
                }
                px.TilesRight = x;
                px.TotalW = x;

                // Vertical: captions, then rows. Caption text scales with the cells, but on dense boards and in
                // the settings preview it is raised to a readable minimum (bounded by the cell height, so tiny
                // boards still shrink to fit).
                px.CaptionCap = Math.Max(Round(Spec.CaptionCap * px.H),
                    Math.Min(Round(Spec.MinCaptionCap * dpiScale), Round(Spec.MaxCaptionCap * px.H)));
                double y = 0;
                if (hasCaptions)
                {
                    y += px.CaptionCap;
                    px.CaptionBaseline = y;
                    y += Round(Spec.CaptionToRows * px.H);
                }
                px.RowsTop = y;
                px.TotalH = y + rows * px.H + (rows - 1) * px.RowGap;
                return px;
            }

            private static int Round(double value) => (int)Math.Floor(value + 0.5);

            private static int AtLeastOne(double value) => Math.Max(1, Round(value));
        }
    }
}
