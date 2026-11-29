using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Timeboard.Board;
using Timeboard.Core;

namespace Timeboard.DevTools
{
    public static partial class SelfTest
    {
        static void RunBoardTests(SelfTestContext ctx)
        {
            ctx.Run("Board.FlapCell", () => BoardTests.FlapCellTests(ctx));
            ctx.Run("Board.Geometry", () => BoardTests.GeometryTests(ctx));
            ctx.Run("Board.Palette", () => BoardTests.PaletteTests(ctx));
            ctx.Run("Board.Render", () => BoardTests.RenderSmokeTests(ctx));
            ctx.Run("Board.Lifecycle", () => BoardTests.LifecycleTests(ctx));
        }

        /// <summary>Board module tests (nested so helper names can't collide with other SelfTest parts).</summary>
        private static class BoardTests
        {
            // ---- FlapCell ----------------------------------------------------------------------------------

            private const double TestFlip = 0.1;

            public static void FlapCellTests(SelfTestContext ctx)
            {
                ctx.Equal("Board.NextStep realistic steps to drum successor", 'B', FlapCell.NextStep(DrumKind.Alpha, 'A', 'Z', true));
                ctx.Equal("Board.NextStep realistic wraps at drum end", ' ', FlapCell.NextStep(DrumKind.Alpha, '&', 'A', true));
                ctx.Equal("Board.NextStep digits wrap 9 to 0", '0', FlapCell.NextStep(DrumKind.Digits, '9', '5', true));
                ctx.Equal("Board.NextStep direct jumps to target", 'Z', FlapCell.NextStep(DrumKind.Alpha, 'A', 'Z', false));
                ctx.Equal("Board.NextStep off-drum target is direct", '\u00C9', FlapCell.NextStep(DrumKind.Alpha, 'A', '\u00C9', true));
                ctx.Equal("Board.NextStep off-drum source is direct", 'A', FlapCell.NextStep(DrumKind.Alpha, '\u00C9', 'A', true));
                ctx.Equal("Board.NextStep blank on digit drum is direct", '7', FlapCell.NextStep(DrumKind.Digits, ' ', '7', true));
                ctx.Equal("Board.NextStep same char", 'Q', FlapCell.NextStep(DrumKind.Alpha, 'Q', 'Q', true));

                ctx.Equal("Board.Flips blank to Z realistic", 26, CountFlips(DrumKind.Alpha, ' ', 'Z', true));
                ctx.Equal("Board.Flips blank to Z direct", 1, CountFlips(DrumKind.Alpha, ' ', 'Z', false));
                ctx.Equal("Board.Flips off-drum char direct", 1, CountFlips(DrumKind.Alpha, 'A', '\u00C9', true));
                ctx.Equal("Board.Flips digit 9 to 0 single step", 1, CountFlips(DrumKind.Digits, '9', '0', true));
                ctx.Equal("Board.Flips digit 5 to 0 wraps forward", 5, CountFlips(DrumKind.Digits, '5', '0', true));
                ctx.Equal("Board.Flips blank digit to 1 direct", 1, CountFlips(DrumKind.Digits, ' ', '1', true));

                // Update progress and state transitions.
                var cell = new FlapCell(DrumKind.Alpha);
                ctx.Check("Board.Cell idle initially", !cell.IsAnimating && !cell.IsFlipping && cell.Current == ' ');
                ctx.Check("Board.Cell idle update is no-op", !cell.Update(0, TestFlip, true));
                cell.SetTarget('A', 0);
                ctx.Check("Board.Cell animating after SetTarget", cell.IsAnimating && cell.Target == 'A');
                ctx.Check("Board.Cell first update starts flip", cell.Update(0, TestFlip, true) && cell.IsFlipping);
                ctx.Check("Board.Cell flip from/to", cell.FlipFrom == ' ' && cell.FlipTo == 'A');
                cell.Update(0.05, TestFlip, true);
                ctx.Check("Board.Cell progress halfway", Math.Abs(cell.FlipProgress - 0.5) < 1e-9, "progress " + cell.FlipProgress);
                ctx.Check("Board.Cell flip completes", cell.Update(0.1, TestFlip, true) && cell.Current == 'A' && !cell.IsFlipping && !cell.IsAnimating);
                ctx.Check("Board.Cell settled update is no-op", !cell.Update(0.2, TestFlip, true));
                cell.SetTarget('A', 0.3);
                ctx.Check("Board.Cell same target is no-op", !cell.IsAnimating);

                // Start delay.
                cell = new FlapCell(DrumKind.Alpha);
                cell.SetTarget('A', 1.0, 0.5);
                ctx.Check("Board.Cell waits on start delay", !cell.Update(1.3, TestFlip, true) && cell.IsAnimating && !cell.IsFlipping && cell.Current == ' ');
                cell.Update(1.55, TestFlip, true);
                ctx.Check("Board.Cell starts after delay", cell.IsFlipping && Math.Abs(cell.FlipProgress - 0.5) < 1e-9, "progress " + cell.FlipProgress);
                cell = new FlapCell(DrumKind.Alpha);
                cell.SetTarget('A', 0, 0.5);
                cell.SetTarget(' ', 0.1);
                ctx.Check("Board.Cell retarget to shown char cancels wait", !cell.IsAnimating && cell.Current == ' ');

                // Retarget mid-flight: the running flip finishes, then the unit keeps turning forwards.
                cell = new FlapCell(DrumKind.Alpha);
                cell.SetTarget('C', 0);
                cell.Update(0, TestFlip, true);
                cell.Update(0.15, TestFlip, true); // second flip, A → B, halfway
                ctx.Check("Board.Cell mid-sequence state", cell.IsFlipping && cell.FlipFrom == 'A' && cell.FlipTo == 'B');
                cell.SetTarget('A', 0.15);
                cell.Update(0.16, TestFlip, true);
                ctx.Check("Board.Cell retarget keeps current flip", cell.IsFlipping && cell.FlipFrom == 'A' && cell.FlipTo == 'B' && cell.Target == 'A');
                int flips = RunToEnd(cell, 0.16, true);
                ctx.Check("Board.Cell retarget reaches new target", cell.Current == 'A' && !cell.IsAnimating, "current '" + cell.Current + "'");
                ctx.Equal("Board.Cell retarget wraps forward around the drum", Drums.Alpha.Length, flips);

                // Snap.
                cell = new FlapCell(DrumKind.Digits, '3');
                cell.SetTarget('7', 0);
                cell.Update(0.02, TestFlip, true);
                cell.Snap('9');
                ctx.Check("Board.Cell snap", cell.Current == '9' && cell.Target == '9' && !cell.IsAnimating && !cell.IsFlipping);

                ctx.Equal("Board.PreviousStep alpha", 'Y', FlapCell.PreviousStep(DrumKind.Alpha, 'Z'));
                ctx.Equal("Board.PreviousStep digit wraps", '9', FlapCell.PreviousStep(DrumKind.Digits, '0'));
                ctx.Equal("Board.Drums.For", Drums.Digits, Drums.For(DrumKind.Digits));
            }

            /// <summary>Animates a unit from <paramref name="from"/> to <paramref name="to"/> and counts completed flips.</summary>
            private static int CountFlips(DrumKind drum, char from, char to, bool realistic)
            {
                var cell = new FlapCell(drum, from);
                cell.SetTarget(to, 0);
                int flips = RunToEnd(cell, 0, realistic);
                return cell.Current == to && !cell.IsAnimating ? flips : -1;
            }

            /// <summary>Steps time in small increments until the unit settles; returns the number of flips completed.</summary>
            private static int RunToEnd(FlapCell cell, double start, bool realistic)
            {
                int flips = 0;
                char shown = cell.Current;
                for (double t = start; cell.IsAnimating && t < start + 60; t += TestFlip / 7)
                {
                    cell.Update(t, TestFlip, realistic);
                    if (cell.Current != shown)
                    {
                        flips++;
                        shown = cell.Current;
                    }
                }
                return flips;
            }

            // ---- BoardGeometry -----------------------------------------------------------------------------

            public static void GeometryTests(SelfTestContext ctx)
            {
                var settings = FullBoardSettings();
                var layout = BoardModel.BuildLayout(settings);
                ctx.Check("Board.Geometry full layout has every column", layout.Columns.Count == 10, "columns " + layout.Columns.Count);

                CheckGeometry(ctx, "1080p", layout, 12, new Size(1920, 1080), false, 1.0);
                CheckGeometry(ctx, "1080p@150%", layout, 12, new Size(1280, 720), false, 1.5);
                CheckGeometry(ctx, "4K", layout, 12, new Size(3840, 2160), false, 1.0);
                CheckGeometry(ctx, "portrait", layout, 12, new Size(1080, 1920), false, 1.0);
                CheckGeometry(ctx, "preview", layout, 4, new Size(152, 112), true, 1.0);
                CheckGeometry(ctx, "settings preview", layout, 5, new Size(860, 240), false, 1.0);

                // Captions are raised to a readable minimum on dense boards, yet tiny boards still fit.
                var dense = BoardGeometry.Compute(layout, 5, new Size(860, 240), false, 1.0);
                ctx.Check("Board.Geometry dense board captions readable", dense.CaptionCapHeight >= 6 - 1e-6, $"caption {dense.CaptionCapHeight:F2}");
                var tiny = BoardGeometry.Compute(layout, 12, new Size(160, 120), false, 1.0);
                ctx.Check("Board.Geometry tiny board still fits", !tiny.IsEmpty && Contains(new Rect(0, 0, 160, 120), tiny.BoardRect, 1e-6),
                    "board " + tiny.BoardRect);

                var minimal = TimeboardSettings.CreateDefault();
                minimal.Zones = new List<ZoneEntry>();   // the board then shows the local zone alone
                CheckGeometry(ctx, "single row", BoardModel.BuildLayout(minimal), 1, new Size(1920, 1080), false, 1.0);
                var sparse = BoardGeometry.Compute(BoardModel.BuildLayout(minimal), 1, new Size(3440, 1440), false, 1.0);
                ctx.Check("Board.Geometry sparse board is capped on a wide screen", sparse.CellHeight <= 0.125 * 1440 + 1 && sparse.BoardRect.Width < 0.6 * 3440,
                    $"cell height {sparse.CellHeight:F1}, board width {sparse.BoardRect.Width:F0}");

                // A board limited by its height has width to spare, which the city column takes up as blank cells.
                var eight = TimeboardSettings.CreateDefault();
                var plain = BoardModel.BuildLayout(eight);
                int rowsOfEight = BoardModel.EffectiveZones(eight).Count;
                foreach (var screen in new[] { new Size(1920, 1080), new Size(3440, 1440), new Size(5120, 1440) })
                {
                    string at = $"{screen.Width}x{screen.Height}";
                    int spare = BoardGeometry.SpareCells(plain, rowsOfEight, screen, false);
                    var padded = BoardModel.BuildLayout(eight, spare);
                    var wide = BoardGeometry.Compute(padded, rowsOfEight, screen, false);
                    double share = wide.BoardRect.Width / screen.Width;
                    ctx.Check($"Board.Geometry spare cells at {at}", spare > 0 && padded.CityCells == plain.CityCells + spare, "spare " + spare);
                    ctx.Check($"Board.Geometry padded board spans the width at {at}", share > 0.82 && share <= 0.89 && Contains(new Rect(screen), wide.BoardRect, 1e-6),
                        $"share {share:F3}");
                    ctx.Check($"Board.Geometry padding keeps the flap size at {at}",
                        Math.Abs(wide.CellWidth - BoardGeometry.Compute(plain, rowsOfEight, screen, false).CellWidth) <= 1,
                        $"cell {wide.CellWidth:F1}");
                }
                ctx.Equal("Board.Geometry no spare cells on a portrait screen", 0, BoardGeometry.SpareCells(plain, rowsOfEight, new Size(1080, 1920), false));
                ctx.Equal("Board.Geometry no spare cells for nothing", 0, BoardGeometry.SpareCells(plain, 0, new Size(1920, 1080), false));

                ctx.Check("Board.Geometry empty for zero size", BoardGeometry.Compute(layout, 12, new Size(0, 0), false).IsEmpty);
                ctx.Check("Board.Geometry empty for no rows", BoardGeometry.Compute(layout, 0, new Size(800, 600), false).IsEmpty);
                ctx.Check("Board.Geometry preview has no captions", !BoardGeometry.Compute(layout, 4, new Size(152, 112), true).HasCaptions);
            }

            private static void CheckGeometry(SelfTestContext ctx, string name, BoardLayout layout, int rows, Size size, bool preview, double dpi)
            {
                string prefix = "Board.Geometry " + name + " ";
                var g = BoardGeometry.Compute(layout, rows, size, preview, dpi);
                var area = new Rect(size);
                const double eps = 1e-6;

                ctx.Check(prefix + "not empty", !g.IsEmpty);
                if (g.IsEmpty)
                    return;

                int perRow = layout.Columns.Sum(c => c.Cells);
                ctx.Equal(prefix + "cell count", rows * perRow, g.Cells.Count);
                ctx.Check(prefix + "fits", Contains(area, g.BoardRect, eps), "board " + g.BoardRect + " in " + size);
                ctx.Check(prefix + "cells inside board", g.Cells.All(c => Contains(g.BoardRect, c.Bounds, eps)));

                // The cell width comes from the target box (88% × 82%, preview 94% × 90%); pixel rounding may then
                // push the board a little past that box, never past the screen ("fits" above). Each rounded
                // segment adds at most half a device pixel: a cell gap, column gap or slot across; a row gap or
                // header line down, and 1.5 for a cell height (rounding plus the even-halves adjustment).
                double fillW = preview ? 0.94 : 0.88, fillH = preview ? 0.90 : 0.82;
                double ratioW = g.BoardRect.Width / (size.Width * fillW), ratioH = g.BoardRect.Height / (size.Height * fillH);
                int segmentsW = layout.Columns.Sum(c => c.Cells - 1) + layout.Columns.Count(c => c.GapBefore > 0);
                double slackW = 0.5 * segmentsW + 1, slackH = 1.5 * rows + 0.5 * (rows - 1) + 0.5 * 4 + 1;
                double maxW = 1 + slackW / (size.Width * dpi * fillW), maxH = 1 + slackH / (size.Height * dpi * fillH);
                // A sparse board stops growing when its flaps reach an eighth of a screen's height.
                bool capped = !preview && size.Height >= 480 && g.CellHeight >= 0.125 * size.Height - 3;
                ctx.Check(prefix + "scaled to fit", (capped || Math.Max(ratioW, ratioH) > (preview ? 0.75 : 0.9)) && ratioW <= maxW && ratioH <= maxH,
                    $"fill {ratioW:F3} x {ratioH:F3}, max {maxW:F3} x {maxH:F3}, cell height {g.CellHeight:F1}");

                double dx = g.BoardRect.X + g.BoardRect.Width / 2 - size.Width / 2;
                double dy = g.BoardRect.Y + g.BoardRect.Height / 2 - size.Height / 2;
                ctx.Check(prefix + "centered", Math.Abs(dx) <= 1 && Math.Abs(dy) <= 1, $"off by {dx:F2},{dy:F2}");

                bool overlap = false;
                foreach (var row in g.Cells.GroupBy(c => c.Row))
                {
                    var ordered = row.OrderBy(c => c.Bounds.X).ToList();
                    for (int i = 1; i < ordered.Count; i++)
                        overlap |= ordered[i - 1].Bounds.Right > ordered[i].Bounds.Left + eps;
                }
                for (int r = 1; r < rows; r++)
                    overlap |= g.RowTop(r - 1) + g.CellHeight > g.RowTop(r) + eps;
                ctx.Check(prefix + "cells don't overlap", !overlap);

                bool snapped = g.Cells.All(c => OnPixel(c.Bounds.X * dpi) && OnPixel(c.Bounds.Y * dpi) && OnPixel(c.Bounds.Width * dpi));
                snapped &= OnPixel(g.HalfHeight * dpi) && OnPixel(g.SplitGap * dpi) && g.SplitGap * dpi >= 1 - eps;
                ctx.Check(prefix + "pixel snapped", snapped);
                ctx.Check(prefix + "halves are equal", Math.Abs(2 * g.HalfHeight + g.SplitGap - g.CellHeight) < eps);

                if (g.HasCaptions)
                    ctx.Check(prefix + "captions above rows", g.Captions.All(c => c.Baseline < g.RowTop(0)));
            }

            private static TimeboardSettings FullBoardSettings()
            {
                var ids = new[]
                {
                    "Pacific Standard Time", "Mountain Standard Time", "Central Standard Time", "Eastern Standard Time",
                    "E. South America Standard Time", "GMT Standard Time", "W. Europe Standard Time", "Arabian Standard Time",
                    "India Standard Time", "Singapore Standard Time", "Tokyo Standard Time", "AUS Eastern Standard Time",
                };
                var settings = TimeboardSettings.CreateDefault();
                settings.Zones = ids.Select((id, i) => new ZoneEntry(i == 0 ? "Sixteen Chars Ok" : "Zone " + i, id)).ToList();
                settings.ClockFormat = ClockFormat.TwelveHour;
                settings.ShowSeconds = true;
                settings.ShowDay = true;
                settings.ShowDate = true;
                settings.Offset = OffsetDisplay.Utc;
                settings.DayNight = DayNightMode.Icon;
                settings.HighlightLocal = true;
                settings.ShowColumnHeaders = true;
                return settings;
            }

            private static bool Contains(Rect outer, Rect inner, double eps) =>
                inner.Left >= outer.Left - eps && inner.Top >= outer.Top - eps &&
                inner.Right <= outer.Right + eps && inner.Bottom <= outer.Bottom + eps;

            private static bool OnPixel(double devicePixels) => Math.Abs(devicePixels - Math.Round(devicePixels)) < 1e-6;

            // ---- BoardPalette ------------------------------------------------------------------------------

            public static void PaletteTests(SelfTestContext ctx)
            {
                var noon = new DateTime(2026, 10, 4, 12, 0, 0);
                var night = new DateTime(2026, 10, 4, 23, 0, 0);
                ctx.Check("Board.Palette Auto at 12:00 is light", BoardPalette.Resolve(ThemeMode.Auto, noon).IsLight);
                ctx.Check("Board.Palette Auto at 23:00 is dark", !BoardPalette.Resolve(ThemeMode.Auto, night).IsLight);
                ctx.Check("Board.Palette Auto boundaries", !BoardPalette.Resolve(ThemeMode.Auto, noon.AddHours(-5).AddMinutes(-1)).IsLight
                    && BoardPalette.Resolve(ThemeMode.Auto, noon.AddHours(-5)).IsLight
                    && !BoardPalette.Resolve(ThemeMode.Auto, noon.AddHours(7)).IsLight);
                ctx.Check("Board.Palette Dark is fixed", BoardPalette.Resolve(ThemeMode.Dark, noon) == BoardPalette.Dark && BoardPalette.Resolve(ThemeMode.Dark, night) == BoardPalette.Dark);
                ctx.Check("Board.Palette Light is fixed", BoardPalette.Resolve(ThemeMode.Light, noon) == BoardPalette.Light && BoardPalette.Resolve(ThemeMode.Light, night) == BoardPalette.Light);
                var system = BoardPalette.Resolve(ThemeMode.System, noon);
                ctx.Check("Board.Palette System follows Windows", system.IsLight == BoardPalette.IsWindowsLightTheme());
                ctx.Check("Board.Palette brushes frozen", BoardPalette.Dark.Glyph.IsFrozen && BoardPalette.Light.TileTop.IsFrozen && BoardPalette.Dark.Shade(0.4).IsFrozen);

                // The tiles are flat, so legibility rests on three steps of tone: glyph against tile, tile against
                // background, and the split (the background showing through) against the tile.
                foreach (var palette in new[] { BoardPalette.Dark, BoardPalette.Light })
                {
                    string theme = palette.IsLight ? "light" : "dark";
                    double glyph = Luma(palette.Glyph), top = Luma(palette.TileTop), bottom = Luma(palette.TileBottom);
                    double background = Luma(palette.Background);
                    ctx.Check($"Board.Palette {theme} glyph stands out from the tile", Math.Abs(glyph - top) > 180 && Math.Abs(glyph - bottom) > 180,
                        $"glyph {glyph:F1}, tile {top:F1}/{bottom:F1}");
                    ctx.Check($"Board.Palette {theme} tile stands out from the background", Math.Abs(top - background) > 12 && Math.Abs(bottom - background) > 12,
                        $"tile {top:F1}/{bottom:F1}, background {background:F1}");
                    ctx.Check($"Board.Palette {theme} split is the background", Luma(palette.Split) == background);
                }
            }

            private static double Luma(Brush brush)
            {
                var c = ((SolidColorBrush)brush).Color;
                return 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
            }

            // ---- Rendering smoke test ----------------------------------------------------------------------

            public static void RenderSmokeTests(SelfTestContext ctx)
            {
                var settings = TimeboardSettings.CreateDefault();
                settings.Theme = ThemeMode.Dark;
                var utc = new DateTime(2026, 10, 4, 14, 32, 0, DateTimeKind.Utc);

                var board = new SplitFlapBoard();
                board.Apply(settings);
                board.SnapToTime(utc);
                var still = Render(board, 640, 360);
                ctx.Check("Board.Render draws glyphs", CountBright(still) > 200, "bright pixels " + CountBright(still));

                board.SnapToTime(utc, 0.3);
                var flipping = Render(board, 640, 360);
                ctx.Check("Board.Render mid-flip differs from settled", !SamePixels(still, flipping));

                // Like BoardModel.BuildRows: Unspecified is UTC, Local is converted (not relabeled).
                int rowCount = BoardModel.EffectiveZones(settings).Count;
                board.SnapToTime(utc);
                string shown = ShownRows(board, rowCount);
                board.SnapToTime(utc.ToLocalTime());
                ctx.Equal("Board.SnapToTime converts a Local time", shown, ShownRows(board, rowCount));
                board.SnapToTime(DateTime.SpecifyKind(utc, DateTimeKind.Unspecified));
                ctx.Equal("Board.SnapToTime treats Unspecified as UTC", shown, ShownRows(board, rowCount));

                board.IsPreview = true;
                board.SnapToTime(utc);
                ctx.Check("Board.Render preview draws glyphs", CountBright(Render(board, 152, 112)) > 10);

                // A flap shows one UTF-16 unit: half of a surrogate pair must show blank, not a missing-glyph box.
                var emoji = TimeboardSettings.CreateDefault();
                emoji.Zones = new List<ZoneEntry> { new ZoneEntry("Smile \U0001F642 ok", "Tokyo Standard Time") };
                board.IsPreview = false;
                board.Apply(emoji);
                board.SnapToTime(utc);
                string row = board.ShownText(0);
                ctx.Check("Board.Render no surrogate halves on flaps", row.Length > 0 && !row.Any(char.IsSurrogate), "row '" + row + "'");
                ctx.Check("Board.Render lone surrogate glyph is blank", GlyphCache.Get(BoardFonts.For(BoardFont.Bahnschrift).Flap, 24, 1.0)['\uD83D'].IsBlank);

                // Every font loads as itself: an embedded face that failed to load would quietly become Bahnschrift.
                foreach (BoardFont font in BoardFonts.All)
                {
                    Typeface face = BoardFonts.For(font).Flap;
                    bool embedded = face.FontFamily.Source.Contains("#");
                    ctx.Check($"Board.Fonts {font} loads", face.TryGetGlyphTypeface(out _) && (embedded || font == BoardFont.Bahnschrift),
                        "family " + face.FontFamily.Source);

                    var inFont = TimeboardSettings.CreateDefault();
                    inFont.Font = font;
                    board.Apply(inFont);
                    board.SnapToTime(utc);
                    ctx.Check($"Board.Fonts {font} draws glyphs", CountBright(Render(board, 640, 360)) > 200);
                }

                // Filling the width: the board pads its city column to span its own area unless told how much, or not to.
                var fill = TimeboardSettings.CreateDefault();
                int named = BoardModel.BuildLayout(fill).Columns.Sum(c => c.Cells) * BoardModel.EffectiveZones(fill).Count;
                board.Apply(fill);
                board.SnapToTime(utc);
                Render(board, 1720, 720);
                ctx.Check("Board.FillWidth pads the city column on a wide area", board.FlapVisualCount > named, $"{board.FlapVisualCount} flaps, {named} named");
                string namedRow = string.Concat(BoardModel.BuildRows(fill, BoardModel.BuildLayout(fill), utc)[0].Texts);
                ctx.Check("Board.FillWidth padding is blank",
                    board.ShownText(0).Length > namedRow.Length && board.ShownText(0).Replace(" ", "") == namedRow.Replace(" ", ""),
                    "row '" + board.ShownText(0) + "'");
                board.CityPadding = 2;
                ctx.Equal("Board.FillWidth a host can set the padding", named + 2 * BoardModel.EffectiveZones(fill).Count, board.FlapVisualCount);
                board.CityPadding = null;
                fill.FillWidth = false;
                board.Apply(fill);
                Render(board, 1720, 720);
                ctx.Equal("Board.FillWidth off leaves the board as named", named, board.FlapVisualCount);

                // Day and night, for Tokyo at 09:00 and at 21:00.
                var day = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                var night = day.AddHours(12);
                var tokyo = TimeboardSettings.CreateDefault();
                tokyo.Zones = new List<ZoneEntry> { new ZoneEntry("Tokyo", "Tokyo Standard Time") };
                tokyo.HighlightLocal = false;
                byte[] Shot(DayNightMode mode, DateTime at)
                {
                    tokyo.DayNight = mode;
                    board.Apply(tokyo);
                    board.SnapToTime(at);
                    return Render(board, 640, 360);
                }

                ctx.Check("Board.DayNight dimming leaves a day row alone", SamePixels(Shot(DayNightMode.Off, day), Shot(DayNightMode.Dim, day)));
                int plain = CountBright(Shot(DayNightMode.Off, night)), dimmed = CountBright(Shot(DayNightMode.Dim, night));
                ctx.Check("Board.DayNight dimming grays a night row", dimmed < plain / 2, $"bright pixels {dimmed} dimmed, {plain} plain");
                Shot(DayNightMode.Icon, day);
                ctx.Check("Board.DayNight icon flap shows the sun by day", board.ShownText(0).EndsWith(BoardModel.Sun.ToString(), StringComparison.Ordinal));
                Shot(DayNightMode.Icon, night);
                ctx.Check("Board.DayNight icon flap shows the moon by night", board.ShownText(0).EndsWith(BoardModel.Moon.ToString(), StringComparison.Ordinal));
                ctx.Check("Board.DayNight icons differ", !SamePixels(Shot(DayNightMode.Icon, day), Shot(DayNightMode.Off, day)));
            }

            private static string ShownRows(SplitFlapBoard board, int rows) =>
                string.Join("|", Enumerable.Range(0, rows).Select(board.ShownText));

            // ---- Lifecycle ---------------------------------------------------------------------------------

            /// <summary>
            /// Timer and frame-hook bookkeeping (a leaked CompositionTarget.Rendering hook burns CPU for as long as
            /// the screensaver runs). The dispatcher isn't pumped, so nothing here depends on wall-clock time.
            /// </summary>
            public static void LifecycleTests(SelfTestContext ctx)
            {
                var settings = TimeboardSettings.CreateDefault();
                settings.Theme = ThemeMode.Dark;
                settings.FillWidth = false; // the counts below are of the flaps the settings name, with no padding
                var utc = new DateTime(2026, 10, 4, 14, 32, 0, DateTimeKind.Utc);
                var layout = BoardModel.BuildLayout(settings);
                var rows = BoardModel.BuildRows(settings, layout, utc);
                int flapCount = rows.Count * layout.Columns.Sum(c => c.Cells);

                var board = new SplitFlapBoard { UtcClock = () => utc };
                board.Apply(settings);
                Render(board, 640, 360);
                ctx.Check("Board.Lifecycle idle board has no hooks", !board.IsRenderingHooked && !board.IsTickScheduled);

                board.Start();
                ctx.Check("Board.Lifecycle Start hooks animation and timer", board.IsRenderingHooked && board.IsTickScheduled);

                for (int i = 0; i < 20; i++)
                    board.Apply(settings);
                ctx.Equal("Board.Lifecycle Apply while running keeps one visual per flap", flapCount, board.FlapVisualCount);
                ctx.Check("Board.Lifecycle Apply while running keeps the timer", board.IsTickScheduled);

                board.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
                ctx.Check("Board.Lifecycle Unloaded releases hooks", !board.IsRenderingHooked && !board.IsTickScheduled);
                board.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                ctx.Check("Board.Lifecycle Loaded re-arms timer", board.IsTickScheduled);

                board.Stop();
                board.Stop();
                ctx.Check("Board.Lifecycle Stop releases hooks (idempotent)", !board.IsRenderingHooked && !board.IsTickScheduled);
                ctx.Equal("Board.Lifecycle Stop settles flaps on the clock's text",
                    string.Join("|", rows.Select(r => string.Concat(r.Texts))), ShownRows(board, rows.Count));

                board.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                ctx.Check("Board.Lifecycle Loaded after Stop stays stopped", !board.IsRenderingHooked && !board.IsTickScheduled);
            }

            private static byte[] Render(SplitFlapBoard board, int width, int height)
            {
                board.Measure(new Size(width, height));
                board.Arrange(new Rect(0, 0, width, height));
                board.UpdateLayout();
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(board);
                var pixels = new byte[width * height * 4];
                bitmap.CopyPixels(pixels, width * 4, 0);
                return pixels;
            }

            private static int CountBright(byte[] bgra)
            {
                int count = 0;
                for (int i = 0; i < bgra.Length; i += 4)
                {
                    if (bgra[i] > 180 && bgra[i + 1] > 180 && bgra[i + 2] > 180)
                        count++;
                }
                return count;
            }

            private static bool SamePixels(byte[] a, byte[] b) => a.Length == b.Length && a.SequenceEqual(b);
        }
    }
}
