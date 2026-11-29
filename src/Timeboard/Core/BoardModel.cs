using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Timeboard.Core
{
    /// <summary>What a board column shows.</summary>
    public enum ColumnKind { City, Hours, Minutes, Seconds, Meridiem, Weekday, DateDay, DateMonth, Offset, DayNight }

    /// <summary>Which character drum a column's flap units carry.</summary>
    public enum DrumKind { Alpha, Digits }

    /// <summary>One column of flap cells, shared by every row.</summary>
    public sealed class BoardColumn
    {
        public BoardColumn(ColumnKind kind, int cells, DrumKind drum, double gapBefore, bool colonBefore, string caption)
        {
            Kind = kind;
            Cells = cells;
            Drum = drum;
            GapBefore = gapBefore;
            ColonBefore = colonBefore;
            Caption = caption;
        }

        public ColumnKind Kind { get; }

        /// <summary>Number of flap cells.</summary>
        public int Cells { get; }

        public DrumKind Drum { get; }

        /// <summary>Horizontal space before this column, in cell-width units (0 for the first column).</summary>
        public double GapBefore { get; }

        /// <summary>Draw a static colon separator centered in <see cref="GapBefore"/>.</summary>
        public bool ColonBefore { get; }

        /// <summary>Header caption drawn left-aligned above this column, or null.</summary>
        public string Caption { get; }

        public override string ToString() => $"{Kind}[{Cells}]";
    }

    /// <summary>The column structure of the board, derived from settings.</summary>
    public sealed class BoardLayout
    {
        public BoardLayout(IEnumerable<BoardColumn> columns, bool highlightLocal, bool dimNight, bool showCaptions)
        {
            Columns = (columns ?? throw new ArgumentNullException(nameof(columns))).ToList().AsReadOnly();
            HighlightLocal = highlightLocal;
            DimNight = dimNight;
            ShowCaptions = showCaptions;
            CityCells = Columns.FirstOrDefault(c => c.Kind == ColumnKind.City)?.Cells ?? 0;
        }

        public IReadOnlyList<BoardColumn> Columns { get; }

        /// <summary>Rows in this machine's time zone are drawn in the accent color.</summary>
        public bool HighlightLocal { get; }

        /// <summary>Rows where it is night are drawn in gray.</summary>
        public bool DimNight { get; }

        public bool ShowCaptions { get; }

        public int CityCells { get; }
    }

    /// <summary>The text of one board row at one instant.</summary>
    public sealed class BoardRow
    {
        public BoardRow(IReadOnlyList<string> texts, string timeZoneId, bool isLocal, bool isDaytime)
        {
            Texts = texts ?? throw new ArgumentNullException(nameof(texts));
            TimeZoneId = timeZoneId;
            IsLocal = isLocal;
            IsDaytime = isDaytime;
        }

        /// <summary>One string per layout column; Texts[i].Length == Columns[i].Cells.</summary>
        public IReadOnlyList<string> Texts { get; }

        public string TimeZoneId { get; }

        /// <summary>The row shows this machine's time zone.</summary>
        public bool IsLocal { get; }

        /// <summary>06:00 &lt;= zone-local time &lt; 18:00.</summary>
        public bool IsDaytime { get; }

        public override string ToString() => string.Join("|", Texts);
    }

    /// <summary>Turns settings and an instant into board layout and row texts. Pure logic, no UI.</summary>
    public static class BoardModel
    {
        public const string LocalLabel = "Local";

        /// <summary>The characters a <see cref="ColumnKind.DayNight"/> flap shows; the board draws them as icons.</summary>
        public const char Sun = '\u2600';
        public const char Moon = '\u263E';
        public const int MinCityCells = 6;
        public const int MaxCityCells = ZoneEntry.MaxLabelLength;

        private const double ColumnGap = 0.9;   // between column groups (city | time | day | date | offset)
        private const double ColonGap = 0.42;   // hh:mm:ss
        private const double MeridiemGap = 0.3; // mm AM
        private const double MonthGap = 0.42;   // 04 OCT: as wide as a colon gap, so "04" and "OCT" read apart

        private static readonly TimeSpan DayStart = TimeSpan.FromHours(6);
        private static readonly TimeSpan DayEnd = TimeSpan.FromHours(18);

        /// <summary>
        /// The zones the board shows: those that resolve on this machine, in order. With none left, the board
        /// shows the machine's own zone labeled <see cref="LocalLabel"/>.
        /// </summary>
        public static IReadOnlyList<ZoneEntry> EffectiveZones(TimeboardSettings s)
        {
            if (s == null)
            {
                throw new ArgumentNullException(nameof(s));
            }

            var zones = (s.Zones ?? Enumerable.Empty<ZoneEntry>())
                .Where(z => z != null && TimeZones.TryFind(z.TimeZoneId) != null)
                .ToList();

            if (zones.Count == 0)
            {
                zones.Add(new ZoneEntry(LocalLabel, TimeZoneInfo.Local.Id));
            }

            return zones.AsReadOnly();
        }

        /// <summary>
        /// The columns for <paramref name="s"/>. <paramref name="cityPadding"/> adds that many blank cells to the
        /// city column: the board uses it to span a screen wider than its content.
        /// </summary>
        public static BoardLayout BuildLayout(TimeboardSettings s, int cityPadding = 0)
        {
            if (s == null)
            {
                throw new ArgumentNullException(nameof(s));
            }

            int longestLabel = EffectiveZones(s).Max(z => NormalizeLabel(z.Label).Length);
            int cityCells = Clamp(longestLabel, MinCityCells, MaxCityCells) + Math.Max(0, cityPadding);

            var columns = new List<BoardColumn>
            {
                new BoardColumn(ColumnKind.City, cityCells, DrumKind.Alpha, 0, false, "CITY"),
                new BoardColumn(ColumnKind.Hours, 2, DrumKind.Digits, ColumnGap, false, "TIME"),
                new BoardColumn(ColumnKind.Minutes, 2, DrumKind.Digits, ColonGap, true, null),
            };

            if (s.ShowSeconds)
            {
                columns.Add(new BoardColumn(ColumnKind.Seconds, 2, DrumKind.Digits, ColonGap, true, null));
            }

            if (s.ClockFormat == ClockFormat.TwelveHour)
            {
                columns.Add(new BoardColumn(ColumnKind.Meridiem, 2, DrumKind.Alpha, MeridiemGap, false, null));
            }

            if (s.ShowDay)
            {
                columns.Add(new BoardColumn(ColumnKind.Weekday, 3, DrumKind.Alpha, ColumnGap, false, "DAY"));
            }

            if (s.ShowDate)
            {
                // A full column gap even after the weekday: with MonthGap at 0.42 a narrower break would make
                // "SUN 04 OCT" read as one evenly spaced group under two captions.
                columns.Add(new BoardColumn(ColumnKind.DateDay, 2, DrumKind.Digits, ColumnGap, false, "DATE"));
                columns.Add(new BoardColumn(ColumnKind.DateMonth, 3, DrumKind.Alpha, MonthGap, false, null));
            }

            if (s.Offset != OffsetDisplay.None)
            {
                string caption = s.Offset == OffsetDisplay.RelativeToLocal ? "DIFF" : "UTC";
                columns.Add(new BoardColumn(ColumnKind.Offset, 6, DrumKind.Alpha, ColumnGap, false, caption));
            }

            if (s.DayNight == DayNightMode.Icon)
            {
                columns.Add(new BoardColumn(ColumnKind.DayNight, 1, DrumKind.Alpha, ColumnGap, false, null));
            }

            return new BoardLayout(columns, s.HighlightLocal, s.DayNight == DayNightMode.Dim, s.ShowColumnHeaders);
        }

        /// <summary>
        /// Row texts for every effective zone at <paramref name="utcNow"/> (Kind Unspecified is treated as UTC,
        /// Local is converted). Texts always match the layout's cell counts.
        /// </summary>
        public static IReadOnlyList<BoardRow> BuildRows(TimeboardSettings s, BoardLayout layout, DateTime utcNow)
        {
            if (s == null)
            {
                throw new ArgumentNullException(nameof(s));
            }

            if (layout == null)
            {
                throw new ArgumentNullException(nameof(layout));
            }

            DateTime utc = utcNow.Kind == DateTimeKind.Local
                ? utcNow.ToUniversalTime()
                : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);

            // The meridiem column is present exactly when the layout was built for a 12-hour clock.
            bool twelveHour = layout.Columns.Any(c => c.Kind == ColumnKind.Meridiem);
            TimeSpan localOffset = TimeZoneInfo.Local.GetUtcOffset(utc);

            var rows = new List<BoardRow>();
            foreach (ZoneEntry entry in EffectiveZones(s))
            {
                TimeZoneInfo zone = TimeZones.TryFind(entry.TimeZoneId);
                DateTime time = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
                TimeSpan offset = zone.GetUtcOffset(utc);
                TimeSpan shownOffset = s.Offset == OffsetDisplay.RelativeToLocal ? offset - localOffset : offset;

                bool isDaytime = time.TimeOfDay >= DayStart && time.TimeOfDay < DayEnd;
                var texts = layout.Columns
                    .Select(column => Fit(CellText(column.Kind, entry, time, shownOffset, twelveHour, isDaytime), column))
                    .ToList()
                    .AsReadOnly();

                rows.Add(new BoardRow(texts, zone.Id, TimeZones.IsLocal(zone.Id), isDaytime));
            }

            return rows.AsReadOnly();
        }

        /// <summary>
        /// Composes to NFC, drops characters that cannot fill a flap on their own (see <see cref="FillsCell"/>), trims,
        /// collapses internal whitespace runs to one space and upper-cases; null becomes "". Every char of the result
        /// is one displayable BMP character, so one char is always one flap.
        /// </summary>
        public static string NormalizeLabel(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return "";
            }

            string composed;
            try
            {
                composed = text.Normalize(NormalizationForm.FormC); // decomposed "São" keeps its tilde on the A
            }
            catch (ArgumentException)
            {
                composed = text; // malformed UTF-16 (lone surrogate): it is dropped below
            }

            var sb = new StringBuilder(composed.Length);
            bool pendingSpace = false;
            foreach (char c in composed)
            {
                if (char.IsWhiteSpace(c))
                {
                    pendingSpace = true;
                }
                else if (FillsCell(c))
                {
                    if (pendingSpace && sb.Length > 0)
                    {
                        sb.Append(' ');
                    }

                    pendingSpace = false;
                    sb.Append(c);
                }
            }

            return sb.ToString().ToUpperInvariant();
        }

        /// <summary>
        /// False for chars that would show as a broken glyph box or a bare mark in their own cell: surrogate halves
        /// (emoji, CJK Ext-B), combining marks that NFC could not compose, and invisible control/format chars such
        /// as the zero-width joiner inside emoji sequences.
        /// </summary>
        private static bool FillsCell(char c)
        {
            if (char.IsSurrogate(c))
            {
                return false;
            }

            switch (CharUnicodeInfo.GetUnicodeCategory(c))
            {
                case UnicodeCategory.NonSpacingMark:
                case UnicodeCategory.SpacingCombiningMark:
                case UnicodeCategory.EnclosingMark:
                case UnicodeCategory.Control:
                case UnicodeCategory.Format:
                    return false;
                default:
                    return true;
            }
        }

        private static string CellText(ColumnKind kind, ZoneEntry entry, DateTime time, TimeSpan offset, bool twelveHour, bool isDaytime)
        {
            DateTimeFormatInfo invariant = CultureInfo.InvariantCulture.DateTimeFormat;
            switch (kind)
            {
                case ColumnKind.City:
                    return NormalizeLabel(entry.Label);
                case ColumnKind.Hours:
                    return twelveHour ? TwelveHour(time.Hour).ToString(CultureInfo.InvariantCulture).PadLeft(2)
                                      : TwoDigits(time.Hour);
                case ColumnKind.Minutes:
                    return TwoDigits(time.Minute);
                case ColumnKind.Seconds:
                    return TwoDigits(time.Second);
                case ColumnKind.Meridiem:
                    return time.Hour < 12 ? "AM" : "PM";
                case ColumnKind.Weekday:
                    return invariant.GetAbbreviatedDayName(time.DayOfWeek).ToUpperInvariant();
                case ColumnKind.DateDay:
                    return TwoDigits(time.Day);
                case ColumnKind.DateMonth:
                    return invariant.GetAbbreviatedMonthName(time.Month).ToUpperInvariant();
                case ColumnKind.Offset:
                    return TimeZones.FormatOffset(offset);
                case ColumnKind.DayNight:
                    return (isDaytime ? Sun : Moon).ToString();
                default:
                    return "";
            }
        }

        /// <summary>Pads or cuts <paramref name="text"/> to the column width; offsets align right, everything else left.</summary>
        private static string Fit(string text, BoardColumn column)
        {
            int cells = Math.Max(0, column.Cells);
            if (text.Length > cells)
            {
                return text.Substring(0, cells);
            }

            return column.Kind == ColumnKind.Offset ? text.PadLeft(cells) : text.PadRight(cells);
        }

        private static int TwelveHour(int hour) => hour % 12 == 0 ? 12 : hour % 12;

        private static string TwoDigits(int value) => value.ToString("00", CultureInfo.InvariantCulture);

        private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
    }
}
