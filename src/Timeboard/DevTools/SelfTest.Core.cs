using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Timeboard.Core;

namespace Timeboard.DevTools
{
    public static partial class SelfTest
    {
        static void RunCoreTests(SelfTestContext ctx) => CoreSelfTests.Run(ctx);
    }

    /// <summary>
    /// Core module checks: formatting, layout, settings persistence, the city catalog, command line and log.
    /// Everything that touches the disk uses a private directory under %TEMP%, never the user's settings or log.
    /// </summary>
    /// <remarks>Kept out of the shared partial <see cref="SelfTest"/> class so helper names cannot collide with other modules' tests.</remarks>
    internal static class CoreSelfTests
    {
        public static void Run(SelfTestContext ctx)
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "timeboard-selftest-" + Guid.NewGuid().ToString("N"));
            try
            {
                // Corrupt-file tests log errors on purpose; keep them out of the user's real log.
                using (AppLog.RedirectForTesting(Path.Combine(tempRoot, "log", "timeboard.log")))
                {
                    ctx.Run("TimeZones", () => TimeZoneTests(ctx));
                    ctx.Run("BoardModel.NormalizeLabel", () => NormalizeLabelTests(ctx));
                    ctx.Run("BoardModel.EffectiveZones", () => EffectiveZoneTests(ctx));
                    ctx.Run("BoardModel.BuildLayout", () => LayoutTests(ctx));
                    ctx.Run("BoardModel.BuildRows formatting", () => FormattingTests(ctx));
                    ctx.Run("BoardModel.BuildRows rows", () => RowTests(ctx));
                    ctx.Run("BoardModel.BuildRows text widths", () => TextWidthTests(ctx));
                    ctx.Run("TimeboardSettings", () => SettingsTests(ctx));
                    ctx.Run("SettingsStore", () => SettingsStoreTests(ctx, Path.Combine(tempRoot, "settings")));
                    ctx.Run("CityCatalog", () => CatalogTests(ctx));
                    ctx.Run("CityCatalog.Search", () => SearchTests(ctx));
                    ctx.Run("CommandLine", () => CommandLineTests(ctx));
                }

                ctx.Run("AppLog", () => AppLogTests(ctx, Path.Combine(tempRoot, "applog")));
            }
            finally
            {
                TryDeleteDirectory(tempRoot);
            }
        }

        // ---------------------------------------------------------------- TimeZones

        static void TimeZoneTests(SelfTestContext ctx)
        {
            var offsets = new (TimeSpan Offset, string Short, string Long)[]
            {
                (TimeSpan.FromHours(9), "+9", "UTC+09:00"),
                (TimeSpan.FromHours(-4), "-4", "UTC\u221204:00"),
                (new TimeSpan(5, 30, 0), "+5:30", "UTC+05:30"),
                (new TimeSpan(5, 45, 0), "+5:45", "UTC+05:45"),
                (-new TimeSpan(3, 30, 0), "-3:30", "UTC\u221203:30"),
                (-new TimeSpan(9, 30, 0), "-9:30", "UTC\u221209:30"),
                (new TimeSpan(12, 45, 0), "+12:45", "UTC+12:45"),
                (TimeSpan.FromHours(14), "+14", "UTC+14:00"),
                (TimeSpan.FromHours(-12), "-12", "UTC\u221212:00"),
                (TimeSpan.FromMinutes(-30), "-0:30", "UTC\u221200:30"),
                (TimeSpan.FromHours(26), "+26", "UTC+26:00"),
                (TimeSpan.Zero, "0", "UTC"),
            };
            foreach (var o in offsets)
            {
                ctx.Equal($"TimeZones.FormatOffset {o.Short}", o.Short, TimeZones.FormatOffset(o.Offset));
                ctx.Equal($"TimeZones.FormatUtcOffsetLong {o.Short}", o.Long, TimeZones.FormatUtcOffsetLong(o.Offset));
            }

            ctx.Check("TimeZones.TryFind null", TimeZones.TryFind(null) == null);
            ctx.Check("TimeZones.TryFind blank", TimeZones.TryFind("  ") == null);
            ctx.Check("TimeZones.TryFind unknown", TimeZones.TryFind("Nowhere Standard Time") == null);
            ctx.Equal("TimeZones.TryFind ignores case", "Tokyo Standard Time", TimeZones.TryFind("tokyo standard time")?.Id);
            ctx.Equal("TimeZones.TryFind returns the canonical id", "W. Europe Standard Time", TimeZones.TryFind(" w. EUROPE standard time ")?.Id);
            ctx.Check("TimeZones.TryFind is cached",
                      ReferenceEquals(TimeZones.TryFind("Tokyo Standard Time"), TimeZones.TryFind("TOKYO STANDARD TIME")));
            ctx.Check("TimeZones.TryFind local zone", TimeZones.TryFind(TimeZoneInfo.Local.Id) != null);
            ctx.Check("TimeZones.TryFind UTC", TimeZones.TryFind("UTC")?.BaseUtcOffset == TimeSpan.Zero);

            ctx.Check("TimeZones.IsLocal local id", TimeZones.IsLocal(TimeZoneInfo.Local.Id));
            ctx.Check("TimeZones.IsLocal ignores case", TimeZones.IsLocal(TimeZoneInfo.Local.Id.ToUpperInvariant()));
            ctx.Check("TimeZones.IsLocal null", !TimeZones.IsLocal(null));
            ctx.Check("TimeZones.IsLocal unknown", !TimeZones.IsLocal("Nowhere Standard Time"));
        }

        // ---------------------------------------------------------------- BoardModel

        static void NormalizeLabelTests(SelfTestContext ctx)
        {
            ctx.Equal("NormalizeLabel null", "", BoardModel.NormalizeLabel(null));
            ctx.Equal("NormalizeLabel blank", "", BoardModel.NormalizeLabel(" \t "));
            ctx.Equal("NormalizeLabel trims and collapses", "NEW YORK", BoardModel.NormalizeLabel("  new   york "));
            ctx.Equal("NormalizeLabel tabs and newlines", "A B C", BoardModel.NormalizeLabel("a\tb\r\nc"));
            ctx.Equal("NormalizeLabel keeps accents", "SÃO PAULO", BoardModel.NormalizeLabel("São Paulo"));
            ctx.Equal("NormalizeLabel punctuation", "ST. JOHN'S", BoardModel.NormalizeLabel("St. John's"));

            // One char must be one displayable flap: no surrogate halves, bare combining marks or invisible chars.
            var cells = new (string Name, string Input, string Expected)[]
            {
                ("composes a decomposed accent", "Sa\u0303o Paulo", "S\u00C3O PAULO"),
                ("drops an emoji and its space", "\U0001F334 Miami", "MIAMI"),
                ("drops an emoji ZWJ sequence", "\U0001F468\u200D\U0001F469\u200D\U0001F467 Family", "FAMILY"),
                ("drops a keycap's selector and mark", "1\uFE0F\u20E3 One", "1 ONE"),
                ("drops CJK Ext-B, keeps BMP CJK", "\U00020BB7\u91CE\u5BB6", "\u91CE\u5BB6"),
                ("drops an uncomposable mark", "Q\u0301uito", "QUITO"),
                ("drops a lone surrogate", "Lone\uD83C", "LONE"),
                ("drops zero-width chars", "Ab\u200Bc\u00AD", "ABC"),
                ("only an emoji", "\U0001F30D", ""),
            };
            foreach (var c in cells)
            {
                ctx.Equal($"NormalizeLabel {c.Name}", c.Expected, BoardModel.NormalizeLabel(c.Input));
            }

            var idempotent = cells.Select(c => c.Input).Concat(new[] { "  new   york ", "São Paulo", "St. John's" })
                .Where(t => BoardModel.NormalizeLabel(BoardModel.NormalizeLabel(t)) != BoardModel.NormalizeLabel(t))
                .Select(Escape)
                .ToList();
            ctx.Check("NormalizeLabel is idempotent", idempotent.Count == 0, string.Join(", ", idempotent));
        }

        static void EffectiveZoneTests(SelfTestContext ctx)
        {
            var mixed = Settings(Z("Bad", "Nowhere Standard Time"), null, Z("Tokyo", "Tokyo Standard Time"), Z("No id", null));
            ctx.Equal("EffectiveZones skips unresolvable", new[] { "Tokyo" },
                      BoardModel.EffectiveZones(mixed).Select(z => z.Label).ToArray());

            var fallbacks = new (string Name, List<ZoneEntry> Zones)[]
            {
                ("empty", new List<ZoneEntry>()), ("null", null), ("all invalid", new List<ZoneEntry> { Z("X", "Nope") }),
            };
            foreach (var (name, zones) in fallbacks)
            {
                var s = new TimeboardSettings { Zones = zones };
                var effective = BoardModel.EffectiveZones(s);
                ctx.Check($"EffectiveZones {name} -> local", effective.Count == 1 &&
                          effective[0].Label == "Local" && effective[0].TimeZoneId == TimeZoneInfo.Local.Id,
                          string.Join(", ", effective.Select(z => z.ToString())));
            }
        }

        static void LayoutTests(SelfTestContext ctx)
        {
            // 12h, minutes only, weekday.
            var s = Settings(Z("Tokyo", "Tokyo Standard Time"));
            s.ClockFormat = ClockFormat.TwelveHour;
            s.ShowSeconds = false;
            s.ShowDay = true;
            s.ShowDate = false;
            s.Offset = OffsetDisplay.None;
            ExpectLayout(ctx, "12h+day", BoardModel.BuildLayout(s),
                         "City:6:A:0:-:CITY", "Hours:2:D:0.9:-:TIME", "Minutes:2:D:0.42:colon:", "Meridiem:2:A:0.3:-:",
                         "Weekday:3:A:0.9:-:DAY");

            // 24h with seconds, date without weekday (date gap is a full column gap), UTC offset.
            s.ClockFormat = ClockFormat.TwentyFourHour;
            s.ShowSeconds = true;
            s.ShowDay = false;
            s.ShowDate = true;
            s.Offset = OffsetDisplay.Utc;
            ExpectLayout(ctx, "24h+seconds+date+utc", BoardModel.BuildLayout(s),
                         "City:6:A:0:-:CITY", "Hours:2:D:0.9:-:TIME", "Minutes:2:D:0.42:colon:", "Seconds:2:D:0.42:colon:",
                         "DateDay:2:D:0.9:-:DATE", "DateMonth:3:A:0.42:-:", "Offset:6:A:0.9:-:UTC");

            // Everything on: the date is its own captioned group after the weekday; relative offset is captioned DIFF.
            s.ClockFormat = ClockFormat.TwelveHour;
            s.ShowDay = true;
            s.Offset = OffsetDisplay.RelativeToLocal;
            ExpectLayout(ctx, "all columns", BoardModel.BuildLayout(s),
                         "City:6:A:0:-:CITY", "Hours:2:D:0.9:-:TIME", "Minutes:2:D:0.42:colon:", "Seconds:2:D:0.42:colon:",
                         "Meridiem:2:A:0.3:-:", "Weekday:3:A:0.9:-:DAY", "DateDay:2:D:0.9:-:DATE", "DateMonth:3:A:0.42:-:",
                         "Offset:6:A:0.9:-:DIFF");

            // Bare minimum.
            s.ClockFormat = ClockFormat.TwentyFourHour;
            s.ShowSeconds = s.ShowDay = s.ShowDate = false;
            s.Offset = OffsetDisplay.None;
            ExpectLayout(ctx, "minimal", BoardModel.BuildLayout(s),
                         "City:6:A:0:-:CITY", "Hours:2:D:0.9:-:TIME", "Minutes:2:D:0.42:colon:");

            // City column width: longest normalized label, clamped to 6..16.
            var widths = new (string Name, string Label, int Cells, string Text)[]
            {
                ("short label clamps to 6", "NY", 6, "NY    "),
                ("normalized whitespace", "  Los   Angeles  ", 11, "LOS ANGELES"),
                ("16 chars fit", "Ho Chi Minh City", 16, "HO CHI MINH CITY"),
                ("over-long label cut to 16", "A very long label beyond sixteen", 16, "A VERY LONG LABE"),
                ("emoji takes no cells", "\U0001F3E0 Home", 6, "HOME  "),
                ("decomposed accent takes one cell", "Sa\u0303o Paulo", 9, "S\u00C3O PAULO"),
            };
            foreach (var w in widths)
            {
                var ws = Settings(Z(w.Label, "UTC"));
                BoardLayout layout = BoardModel.BuildLayout(ws);
                ctx.Equal($"BuildLayout city cells: {w.Name}", w.Cells, layout.CityCells);
                ctx.Equal($"BuildLayout city text: {w.Name}", w.Text,
                          BoardModel.BuildRows(ws, layout, Utc(2026, 1, 1, 0, 0))[0].Texts[0]);
            }

            var multi = Settings(Z("Rome", "W. Europe Standard Time"), Z("San Francisco", "Pacific Standard Time"));
            ctx.Equal("BuildLayout city cells use the longest label", 13, BoardModel.BuildLayout(multi).CityCells);
            BoardLayout paddedCity = BoardModel.BuildLayout(multi, cityPadding: 4);
            ctx.Equal("BuildLayout city padding adds cells", 17, paddedCity.CityCells);
            ctx.Equal("BuildRows pads the city to the wider column", "ROME" + new string(' ', 13),
                      BoardModel.BuildRows(multi, paddedCity, Utc(2026, 1, 1, 0, 0))[0].Texts[0]);
            ctx.Equal("BuildLayout ignores negative padding", 13, BoardModel.BuildLayout(multi, cityPadding: -3).CityCells);
            var empty = new TimeboardSettings { Zones = null };
            ctx.Equal("BuildLayout local fallback label", "LOCAL ",
                      BoardModel.BuildRows(empty, BoardModel.BuildLayout(empty), Utc(2026, 1, 1, 0, 0))[0].Texts[0]);

            var flags = Settings(Z("Tokyo", "Tokyo Standard Time"));
            flags.HighlightLocal = false;
            flags.DayNight = DayNightMode.Off;
            flags.ShowColumnHeaders = false;
            BoardLayout off = BoardModel.BuildLayout(flags);
            ctx.Check("BuildLayout flags off", !off.HighlightLocal && !off.DimNight && !off.ShowCaptions &&
                                               off.Columns.All(c => c.Kind != ColumnKind.DayNight));

            flags.HighlightLocal = flags.ShowColumnHeaders = true;
            flags.DayNight = DayNightMode.Dim;
            BoardLayout on = BoardModel.BuildLayout(flags);
            ctx.Check("BuildLayout flags on", on.HighlightLocal && on.DimNight && on.ShowCaptions &&
                                              on.Columns.All(c => c.Kind != ColumnKind.DayNight));

            // The icon mode adds a one-flap column at the end of the row instead of dimming it.
            flags.DayNight = DayNightMode.Icon;
            BoardLayout icon = BoardModel.BuildLayout(flags);
            BoardColumn last = icon.Columns[icon.Columns.Count - 1];
            ctx.Check("BuildLayout day/night icon column", last.Kind == ColumnKind.DayNight && last.Cells == 1 && !icon.DimNight);
            ctx.Equal("BuildRows sun at 09:00 in Tokyo", BoardModel.Sun.ToString(),
                      BoardModel.BuildRows(flags, icon, Utc(2026, 1, 1, 0, 0))[0].Texts[icon.Columns.Count - 1]);
            ctx.Equal("BuildRows moon at 21:00 in Tokyo", BoardModel.Moon.ToString(),
                      BoardModel.BuildRows(flags, icon, Utc(2026, 1, 1, 12, 0))[0].Texts[icon.Columns.Count - 1]);
        }

        static void FormattingTests(SelfTestContext ctx)
        {
            const string Eastern = "Eastern Standard Time", Pacific = "Pacific Standard Time", Sydney = "AUS Eastern Standard Time";
            const ClockFormat H24 = ClockFormat.TwentyFourHour, H12 = ClockFormat.TwelveHour;

            // Expected text: hours:minutes:seconds [meridiem] weekday day month offset.
            var cases = new (string Name, string Zone, DateTime Utc, ClockFormat Format, string Expected)[]
            {
                ("Tokyo", "Tokyo Standard Time", Utc(2026, 10, 4, 3, 12, 7), H24, "12:12:07 SUN 04 OCT +9"),
                ("Tokyo 12h noon", "Tokyo Standard Time", Utc(2026, 10, 4, 3, 12, 7), H12, "12:12:07 PM SUN 04 OCT +9"),

                // US DST starts 2026-03-08 02:00 local.
                ("US DST start: New York before", Eastern, Utc(2026, 3, 8, 6, 59, 59), H24, "01:59:59 SUN 08 MAR -5"),
                ("US DST start: New York after", Eastern, Utc(2026, 3, 8, 7, 0, 0), H24, "03:00:00 SUN 08 MAR -4"),
                ("US DST start: Los Angeles before", Pacific, Utc(2026, 3, 8, 9, 59, 59), H24, "01:59:59 SUN 08 MAR -8"),
                ("US DST start: Los Angeles after", Pacific, Utc(2026, 3, 8, 10, 0, 0), H24, "03:00:00 SUN 08 MAR -7"),
                ("US DST start: Phoenix unchanged", "US Mountain Standard Time", Utc(2026, 3, 8, 10, 0, 0), H24, "03:00:00 SUN 08 MAR -7"),
                ("Summer: Phoenix", "US Mountain Standard Time", Utc(2026, 7, 1, 19, 0, 0), H24, "12:00:00 WED 01 JUL -7"),
                ("Summer: Denver", "Mountain Standard Time", Utc(2026, 7, 1, 19, 0, 0), H24, "13:00:00 WED 01 JUL -6"),

                // EU DST starts 2026-03-29 01:00 UTC.
                ("EU DST start: London before", "GMT Standard Time", Utc(2026, 3, 29, 0, 59, 59), H24, "00:59:59 SUN 29 MAR 0"),
                ("EU DST start: London after", "GMT Standard Time", Utc(2026, 3, 29, 1, 0, 0), H24, "02:00:00 SUN 29 MAR +1"),
                ("EU DST start: Berlin before", "W. Europe Standard Time", Utc(2026, 3, 29, 0, 59, 59), H24, "01:59:59 SUN 29 MAR +1"),
                ("EU DST start: Berlin after", "W. Europe Standard Time", Utc(2026, 3, 29, 1, 0, 0), H24, "03:00:00 SUN 29 MAR +2"),

                // US DST ends 2026-11-01 02:00 local: 01:xx happens twice.
                ("US DST end: New York before", Eastern, Utc(2026, 11, 1, 5, 59, 59), H24, "01:59:59 SUN 01 NOV -4"),
                ("US DST end: New York after", Eastern, Utc(2026, 11, 1, 6, 0, 0), H24, "01:00:00 SUN 01 NOV -5"),
                ("US DST end: New York after 12h", Eastern, Utc(2026, 11, 1, 6, 0, 0), H12, " 1:00:00 AM SUN 01 NOV -5"),

                // Sydney DST ends 2026-04-05 03:00 local and starts 2026-10-04 02:00 local.
                ("Sydney DST end: before", Sydney, Utc(2026, 4, 4, 15, 59, 59), H24, "02:59:59 SUN 05 APR +11"),
                ("Sydney DST end: after", Sydney, Utc(2026, 4, 4, 16, 0, 0), H24, "02:00:00 SUN 05 APR +10"),
                ("Sydney DST start: before", Sydney, Utc(2026, 10, 3, 15, 59, 59), H24, "01:59:59 SUN 04 OCT +10"),
                ("Sydney DST start: after", Sydney, Utc(2026, 10, 3, 16, 0, 0), H24, "03:00:00 SUN 04 OCT +11"),
                ("Brisbane has no DST", "E. Australia Standard Time", Utc(2026, 10, 3, 16, 0, 0), H24, "02:00:00 SUN 04 OCT +10"),

                // Half- and quarter-hour zones.
                ("India +5:30", "India Standard Time", Utc(2026, 1, 15, 0, 0, 0), H24, "05:30:00 THU 15 JAN +5:30"),
                ("Nepal +5:45", "Nepal Standard Time", Utc(2026, 1, 15, 0, 0, 0), H24, "05:45:00 THU 15 JAN +5:45"),
                ("Kabul +4:30", "Afghanistan Standard Time", Utc(2026, 1, 15, 0, 0, 0), H24, "04:30:00 THU 15 JAN +4:30"),
                ("Newfoundland winter -3:30", "Newfoundland Standard Time", Utc(2026, 1, 15, 12, 0, 0), H24, "08:30:00 THU 15 JAN -3:30"),
                ("Newfoundland summer -2:30", "Newfoundland Standard Time", Utc(2026, 7, 15, 12, 0, 0), H24, "09:30:00 WED 15 JUL -2:30"),
                ("Adelaide winter +9:30", "Cen. Australia Standard Time", Utc(2026, 7, 15, 0, 0, 0), H24, "09:30:00 WED 15 JUL +9:30"),
                ("Adelaide summer +10:30", "Cen. Australia Standard Time", Utc(2026, 1, 15, 0, 0, 0), H24, "10:30:00 THU 15 JAN +10:30"),
                ("Chatham +12:45", "Chatham Islands Standard Time", Utc(2026, 7, 15, 0, 0, 0), H24, "12:45:00 WED 15 JUL +12:45"),

                // The same instant falls on different days around the world.
                ("Rollover: Tokyo next day", "Tokyo Standard Time", Utc(2026, 10, 4, 23, 30, 0), H24, "08:30:00 MON 05 OCT +9"),
                ("Rollover: Los Angeles same day", Pacific, Utc(2026, 10, 4, 23, 30, 0), H24, "16:30:00 SUN 04 OCT -7"),
                ("Rollover: Honolulu same day", "Hawaiian Standard Time", Utc(2026, 10, 4, 23, 30, 0), H24, "13:30:00 SUN 04 OCT -10"),
                ("Rollover: Kiritimati next day", "Line Islands Standard Time", Utc(2026, 10, 4, 23, 30, 0), H24, "13:30:00 MON 05 OCT +14"),
                ("Rollover: Tokyo new month", "Tokyo Standard Time", Utc(2026, 10, 31, 20, 0, 0), H24, "05:00:00 SUN 01 NOV +9"),
                ("Rollover: Tokyo new year", "Tokyo Standard Time", Utc(2026, 12, 31, 15, 0, 0), H24, "00:00:00 FRI 01 JAN +9"),
                ("Rollover: Tokyo new year 12h", "Tokyo Standard Time", Utc(2026, 12, 31, 15, 0, 0), H12, "12:00:00 AM FRI 01 JAN +9"),
                ("Rollover: Los Angeles old year", Pacific, Utc(2027, 1, 1, 5, 0, 0), H24, "21:00:00 THU 31 DEC -8"),

                // 12-hour clock edges (UTC zone, Sunday 4 October 2026).
                ("12h midnight", "UTC", Utc(2026, 10, 4, 0, 0, 0), H12, "12:00:00 AM SUN 04 OCT 0"),
                ("12h after midnight", "UTC", Utc(2026, 10, 4, 0, 30, 0), H12, "12:30:00 AM SUN 04 OCT 0"),
                ("12h single digit", "UTC", Utc(2026, 10, 4, 9, 5, 7), H12, " 9:05:07 AM SUN 04 OCT 0"),
                ("12h before noon", "UTC", Utc(2026, 10, 4, 11, 59, 59), H12, "11:59:59 AM SUN 04 OCT 0"),
                ("12h noon", "UTC", Utc(2026, 10, 4, 12, 0, 0), H12, "12:00:00 PM SUN 04 OCT 0"),
                ("12h 1 PM", "UTC", Utc(2026, 10, 4, 13, 0, 0), H12, " 1:00:00 PM SUN 04 OCT 0"),
                ("12h evening", "UTC", Utc(2026, 10, 4, 21, 45, 0), H12, " 9:45:00 PM SUN 04 OCT 0"),
                ("12h before midnight", "UTC", Utc(2026, 10, 4, 23, 59, 59), H12, "11:59:59 PM SUN 04 OCT 0"),
                ("24h midnight", "UTC", Utc(2026, 10, 4, 0, 0, 0), H24, "00:00:00 SUN 04 OCT 0"),
                ("24h morning", "UTC", Utc(2026, 10, 4, 9, 5, 7), H24, "09:05:07 SUN 04 OCT 0"),
                ("24h evening", "UTC", Utc(2026, 10, 4, 21, 45, 0), H24, "21:45:00 SUN 04 OCT 0"),
            };

            foreach (var c in cases)
            {
                ctx.Equal($"BuildRows {c.Name}", c.Expected, Show(c.Zone, c.Utc, c.Format));
            }

            // Raw cell texts: right-aligned offset, zero-padded seconds, space-padded 12h hours.
            var s = FullBoard(H12, Z("Mumbai", "India Standard Time"));
            BoardLayout layout = BoardModel.BuildLayout(s);
            BoardRow row = BoardModel.BuildRows(s, layout, Utc(2026, 1, 15, 3, 35, 7))[0]; // 09:05:07 IST
            ctx.Equal("BuildRows offset is right-aligned", " +5:30", Cell(layout, row, ColumnKind.Offset));
            ctx.Equal("BuildRows seconds cell", "07", Cell(layout, row, ColumnKind.Seconds));
            ctx.Equal("BuildRows 12h hour has a leading space", " 9", Cell(layout, row, ColumnKind.Hours));
            ctx.Equal("BuildRows weekday is invariant upper-case", "THU", Cell(layout, row, ColumnKind.Weekday));

            // DateTime kinds: Unspecified is UTC, Local is converted.
            DateTime instant = Utc(2026, 6, 10, 3, 12, 7);
            string expected = Show("Tokyo Standard Time", instant, H24);
            ctx.Equal("BuildRows Unspecified kind is UTC", expected,
                      Show("Tokyo Standard Time", DateTime.SpecifyKind(instant, DateTimeKind.Unspecified), H24));
            ctx.Equal("BuildRows Local kind is converted", expected, Show("Tokyo Standard Time", instant.ToLocalTime(), H24));
        }

        static void RowTests(SelfTestContext ctx)
        {
            // Day/night boundaries in Tokyo (UTC+9): 06:00 starts the day, 18:00 starts the night.
            var daylight = new (DateTime Utc, bool Day, string Name)[]
            {
                (Utc(2026, 10, 4, 20, 59, 59), false, "05:59:59"),
                (Utc(2026, 10, 4, 21, 0, 0), true, "06:00:00"),
                (Utc(2026, 10, 4, 8, 59, 59), true, "17:59:59"),
                (Utc(2026, 10, 4, 9, 0, 0), false, "18:00:00"),
            };
            var tokyo = Settings(Z("Tokyo", "Tokyo Standard Time"));
            BoardLayout tokyoLayout = BoardModel.BuildLayout(tokyo);
            foreach (var d in daylight)
            {
                ctx.Equal($"BuildRows IsDaytime at {d.Name}", d.Day, BoardModel.BuildRows(tokyo, tokyoLayout, d.Utc)[0].IsDaytime);
            }

            // Local highlighting and relative offsets, independent of this machine's zone.
            string localId = TimeZoneInfo.Local.Id;
            var s = Settings(Z("Here", localId), Z("Kiritimati", "Line Islands Standard Time"),
                             Z("Dateline", "Dateline Standard Time"), Z("Tokyo", "Tokyo Standard Time"));
            s.Offset = OffsetDisplay.RelativeToLocal;
            BoardLayout layout = BoardModel.BuildLayout(s);
            DateTime now = Utc(2026, 7, 15, 12, 0, 0);
            IReadOnlyList<BoardRow> rows = BoardModel.BuildRows(s, layout, now);
            TimeSpan localOffset = TimeZoneInfo.Local.GetUtcOffset(now);

            ctx.Equal("BuildRows one row per zone", 4, rows.Count);
            ctx.Check("BuildRows IsLocal for the local zone", rows[0].IsLocal);
            ctx.Check("BuildRows IsLocal false for other zones",
                      rows.Skip(1).All(r => r.IsLocal == string.Equals(r.TimeZoneId, localId, StringComparison.OrdinalIgnoreCase)));
            ctx.Equal("BuildRows TimeZoneId", "Tokyo Standard Time", rows[3].TimeZoneId);
            ctx.Equal("BuildRows relative offset of the local zone", "     0", Cell(layout, rows[0], ColumnKind.Offset));

            string kiritimati = Cell(layout, rows[1], ColumnKind.Offset).Trim();
            string dateline = Cell(layout, rows[2], ColumnKind.Offset).Trim();
            ctx.Check("BuildRows relative offset sign: UTC+14 is never behind", kiritimati[0] == '+' || kiritimati == "0", kiritimati);
            ctx.Check("BuildRows relative offset sign: UTC-12 is never ahead", dateline[0] == '-' || dateline == "0", dateline);
            ctx.Equal("BuildRows relative offset value",
                      TimeZones.FormatOffset(TimeSpan.FromHours(9) - localOffset).PadLeft(6), Cell(layout, rows[3], ColumnKind.Offset));
        }

        static void TextWidthTests(SelfTestContext ctx)
        {
            var zones = new[]
            {
                Z("NY", "Eastern Standard Time"), Z("São Paulo", "E. South America Standard Time"),
                Z("Chatham Islands", "Chatham Islands Standard Time"), Z("Kathmandu", "Nepal Standard Time"),
                Z("Kiritimati", "Line Islands Standard Time"), Z("Dateline", "Dateline Standard Time"),
                Z("A label that is far too long", "UTC"), Z("abcdefghijklmn\U0001F334x", "UTC"), Z("\U0001F3E0 Home", "UTC"),
            };
            var instants = new[]
            {
                Utc(2026, 3, 8, 7, 0, 0), Utc(2026, 11, 1, 6, 0, 0), Utc(2026, 10, 4, 23, 59, 59), Utc(2026, 12, 31, 12, 0, 0),
            };

            int checkedRows = 0;
            string firstProblem = null;
            foreach (ClockFormat format in new[] { ClockFormat.TwelveHour, ClockFormat.TwentyFourHour })
            foreach (bool seconds in new[] { false, true })
            foreach (bool day in new[] { false, true })
            foreach (bool date in new[] { false, true })
            foreach (OffsetDisplay offset in new[] { OffsetDisplay.None, OffsetDisplay.Utc, OffsetDisplay.RelativeToLocal })
            {
                var s = Settings(zones);
                s.ClockFormat = format;
                s.ShowSeconds = seconds;
                s.ShowDay = day;
                s.ShowDate = date;
                s.Offset = offset;
                BoardLayout layout = BoardModel.BuildLayout(s);
                foreach (DateTime instant in instants)
                foreach (BoardRow row in BoardModel.BuildRows(s, layout, instant))
                {
                    checkedRows++;
                    if (row.Texts.Count != layout.Columns.Count)
                    {
                        firstProblem ??= $"{row.TimeZoneId}: {row.Texts.Count} texts for {layout.Columns.Count} columns";
                        continue;
                    }

                    for (int i = 0; i < layout.Columns.Count; i++)
                    {
                        BoardColumn column = layout.Columns[i];
                        string text = row.Texts[i];
                        if (text == null || text.Length != column.Cells)
                        {
                            firstProblem ??= $"{row.TimeZoneId} {column.Kind}: \"{text}\" in {column.Cells} cells";
                        }
                        else if (text.Any(char.IsSurrogate))
                        {
                            firstProblem ??= $"{row.TimeZoneId} {column.Kind}: {Escape(text)} has a surrogate half in a cell";
                        }
                        else if (column.Kind != ColumnKind.City && text.Any(ch => AlphaDrum.IndexOf(ch) < 0))
                        {
                            // Only user-typed labels may contain characters outside the Alpha drum.
                            firstProblem ??= $"{row.TimeZoneId} {column.Kind}: \"{text}\" has a character outside the Alpha drum";
                        }
                    }
                }
            }

            ctx.Check($"BuildRows texts match cells and the drum ({checkedRows} rows)", firstProblem == null, firstProblem);
        }

        // ---------------------------------------------------------------- Settings

        static void SettingsTests(SelfTestContext ctx)
        {
            TimeboardSettings d = TimeboardSettings.CreateDefault();
            ClockFormat cultureFormat = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.IndexOf('H') >= 0
                ? ClockFormat.TwentyFourHour
                : ClockFormat.TwelveHour;

            ctx.Equal("Defaults: version", 1, d.Version);
            ctx.Equal("Defaults: clock format follows the culture", cultureFormat, d.ClockFormat);
            ctx.Check("Defaults: flags", !d.ShowSeconds && d.ShowDay && !d.ShowDate && d.HighlightLocal &&
                                         !d.ShowColumnHeaders && d.RealisticFlips && d.PixelShift);
            ctx.Check("Defaults: day/night, font and width", d.DayNight == DayNightMode.Dim && d.Font == BoardFont.Bahnschrift && d.FillWidth);
            ctx.Check("Defaults: enums", d.Theme == ThemeMode.Dark && d.Offset == OffsetDisplay.None &&
                                         d.FlipSpeed == FlipSpeed.Normal && d.Monitors == MonitorMode.AllDisplays);

            string[] defaultIds =
            {
                "Pacific Standard Time", "Eastern Standard Time", "GMT Standard Time", "W. Europe Standard Time",
                "Arabian Standard Time", "Singapore Standard Time", "Tokyo Standard Time", "AUS Eastern Standard Time",
            };
            string localId = TimeZoneInfo.Local.Id;
            bool localIncluded = defaultIds.Contains(localId, StringComparer.OrdinalIgnoreCase);
            var ids = d.Zones.Select(z => z.TimeZoneId).ToList();
            ctx.Equal("Defaults: zones", defaultIds, (localIncluded ? ids : ids.Skip(1)).ToArray());
            ctx.Equal("Defaults: zone labels",
                      new[] { "Los Angeles", "New York", "London", "Berlin", "Dubai", "Singapore", "Tokyo", "Sydney" },
                      d.Zones.Skip(localIncluded ? 0 : 1).Select(z => z.Label).ToArray());
            if (!localIncluded)
            {
                ctx.Equal("Defaults: local zone first", localId, d.Zones[0].TimeZoneId);
                ctx.Equal("Defaults: local zone label", CityCatalog.FindByTimeZone(localId)?.City ?? "Local", d.Zones[0].Label);
            }

            TimeboardSettings normalized = d.Clone();
            normalized.Normalize();
            ctx.Equal("Defaults survive Normalize", SettingsStore.Serialize(d), SettingsStore.Serialize(normalized));

            // Clone is deep.
            TimeboardSettings clone = d.Clone();
            clone.Zones[0].Label = "Changed";
            clone.Zones.Add(Z("Extra", "UTC"));
            ctx.Check("Clone is deep", d.Zones[0].Label != "Changed" && d.Zones.Count == ids.Count);

            // Normalize repairs hand-edited values.
            var messy = new TimeboardSettings
            {
                Version = 0,
                Zones = new List<ZoneEntry>
                {
                    null,
                    Z("", "Tokyo Standard Time"),
                    Z("   ", "UTC"),
                    Z("Unknown", "Nowhere Standard Time"),
                    Z("No id", null),
                    Z("  Tokyo  ", "tokyo standard time"),
                    Z("A label that is far too long", "UTC"),
                },
                ClockFormat = (ClockFormat)7,
                Theme = (ThemeMode)(-1),
                FlipSpeed = (FlipSpeed)5,
                Offset = (OffsetDisplay)9,
                Monitors = (MonitorMode)3,
            };
            messy.Normalize();
            ctx.Equal("Normalize drops unusable zones and trims labels", new[] { "Tokyo", "A label that is" },
                      messy.Zones.Select(z => z.Label).ToArray());
            ctx.Equal("Normalize canonicalizes time zone ids", "Tokyo Standard Time", messy.Zones[0].TimeZoneId);
            ctx.Equal("Normalize resets clock format", cultureFormat, messy.ClockFormat);
            ctx.Check("Normalize resets other enums", messy.Theme == ThemeMode.Dark && messy.FlipSpeed == FlipSpeed.Normal &&
                                                      messy.Offset == OffsetDisplay.None && messy.Monitors == MonitorMode.AllDisplays);
            ctx.Equal("Normalize sets version", 1, messy.Version);

            string once = SettingsStore.Serialize(messy);
            messy.Normalize();
            ctx.Equal("Normalize is idempotent", once, SettingsStore.Serialize(messy));

            var many = new TimeboardSettings
            {
                Zones = Enumerable.Range(1, 15).Select(i => Z("Zone " + i, "UTC")).ToList(),
                Version = 7,
            };
            many.Normalize();
            ctx.Equal("Normalize keeps the first 12 zones", Enumerable.Range(1, 12).Select(i => "Zone " + i).ToArray(),
                      many.Zones.Select(z => z.Label).ToArray());
            ctx.Equal("Normalize future version", 1, many.Version);

            var none = new TimeboardSettings { Zones = null };
            none.Normalize();
            ctx.Check("Normalize null zones -> empty list", none.Zones != null && none.Zones.Count == 0);

            // Text limits count UTF-16 units but never split a surrogate pair or keep a lone surrogate.
            var cuts = new (string Name, string Input, int Max, string Expected)[]
            {
                ("null", null, 16, ""),
                ("trims", "  Tokyo  ", 16, "Tokyo"),
                ("zero length", "Tokyo", 0, ""),
                ("cuts and trims", "Ho Chi Minh City extra", 17, "Ho Chi Minh City"),
                ("pair across the limit is dropped whole", "abcdefghijklmno\U0001F334", 16, "abcdefghijklmno"),
                ("pair inside the limit is kept", "abcdefghijklmn\U0001F334", 16, "abcdefghijklmn\U0001F334"),
                ("lone surrogates are dropped", "\uDC00To\uD83Ckyo\uD83C", 16, "Tokyo"),
                ("composes to NFC", "Sa\u0303o Paulo", 16, "S\u00E3o Paulo"),
                ("a 16-char decomposed label fits", "Sa\u0303o Paulo Centro", 16, "S\u00E3o Paulo Centro"),
            };
            foreach (var c in cuts)
            {
                ctx.Equal($"ZoneEntry.CutLabel {c.Name}", c.Expected, ZoneEntry.CutLabel(c.Input, c.Max));
            }

            ctx.Equal("ZoneEntry.CutLabel defaults to the label limit", "A label that is", ZoneEntry.CutLabel("A label that is far too long"));

            var unicode = new TimeboardSettings
            {
                Zones = new List<ZoneEntry> { Z("abcdefghijklmno\U0001F334", "UTC"), Z("\uD83C", "UTC"), Z("\U0001F3E0 Home", "UTC") },
            };
            unicode.Normalize();
            ctx.Equal("Normalize never stores a lone surrogate", new[] { "abcdefghijklmno", "\U0001F3E0 Home" },
                      unicode.Zones.Select(z => z.Label).ToArray());
            string unicodeJson = SettingsStore.Serialize(unicode);
            ctx.Check("Normalized settings serialize without lone surrogates",
                      unicodeJson.IndexOf("\\ud83c\"", StringComparison.OrdinalIgnoreCase) < 0 && !HasLoneSurrogate(unicodeJson), unicodeJson);
            unicode.Normalize();
            ctx.Equal("Normalize is idempotent for Unicode labels", unicodeJson, SettingsStore.Serialize(unicode));
        }

        static bool HasLoneSurrogate(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsSurrogatePair(text, i))
                {
                    i++;
                }
                else if (char.IsSurrogate(text[i]))
                {
                    return true;
                }
            }

            return false;
        }

        static void SettingsStoreTests(SelfTestContext ctx, string dir)
        {
            string defaults = SettingsStore.Serialize(Normalized(TimeboardSettings.CreateDefault()));

            // JSON shape and defaults for missing members.
            ctx.Equal("Deserialize {} gives the defaults", defaults, SettingsStore.Serialize(Normalized(SettingsStore.Deserialize("{}"))));
            TimeboardSettings partial = Normalized(SettingsStore.Deserialize("{\"ShowSeconds\":true,\"Theme\":1}"));
            ctx.Check("Deserialize partial JSON keeps other defaults",
                      partial.ShowSeconds && partial.Theme == ThemeMode.Light && partial.ShowDay &&
                      partial.Zones.Count == TimeboardSettings.CreateDefault().Zones.Count);
            ctx.Equal("Deserialize explicit empty zone list", 0, Normalized(SettingsStore.Deserialize("{\"Zones\":[]}")).Zones.Count);

            // A file from before the board title and the day/night icon switch were replaced still loads; the
            // members it no longer knows are skipped.
            TimeboardSettings older = Normalized(SettingsStore.Deserialize(
                "{\"Version\":1,\"Title\":\"WORLD TIME\",\"ShowDayNight\":true,\"ShowSeconds\":true,\"Theme\":1}"));
            ctx.Check("Deserialize skips members from older versions",
                      older.ShowSeconds && older.Theme == ThemeMode.Light && older.DayNight == DayNightMode.Dim && older.Font == BoardFont.Bahnschrift);
            TimeboardSettings badEnums = Normalized(SettingsStore.Deserialize("{\"Theme\":99,\"FlipSpeed\":-1,\"Monitors\":4}"));
            ctx.Check("Deserialize out-of-range enums are reset",
                      badEnums.Theme == ThemeMode.Dark && badEnums.FlipSpeed == FlipSpeed.Normal && badEnums.Monitors == MonitorMode.AllDisplays);

            string json = SettingsStore.Serialize(TimeboardSettings.CreateDefault());
            ctx.Check("Serialize is indented", json.Contains("\n"));
            ctx.Check("Serialize writes enums as numbers", json.Contains("\"Theme\":0") || json.Contains("\"Theme\": 0"), json);

            // Round trip of every member.
            var custom = new TimeboardSettings
            {
                Zones = new List<ZoneEntry> { Z("São Paulo", "E. South America Standard Time"), Z("Zürich \"HQ\"", "W. Europe Standard Time") },
                ClockFormat = ClockFormat.TwelveHour,
                ShowSeconds = true,
                Theme = ThemeMode.Auto,
                ShowDay = false,
                ShowDate = true,
                Offset = OffsetDisplay.RelativeToLocal,
                DayNight = DayNightMode.Icon,
                Font = BoardFont.Oswald,
                HighlightLocal = false,
                ShowColumnHeaders = true,
                FlipSpeed = FlipSpeed.Fast,
                RealisticFlips = false,
                Monitors = MonitorMode.PrimaryOnly,
                PixelShift = false,
            };
            string customJson = SettingsStore.Serialize(custom);
            TimeboardSettings back = SettingsStore.Deserialize(customJson);
            ctx.Equal("JSON round trip", customJson, SettingsStore.Serialize(back));
            ctx.Check("JSON round trip values",
                      back.ClockFormat == ClockFormat.TwelveHour && back.Theme == ThemeMode.Auto && back.Offset == OffsetDisplay.RelativeToLocal &&
                      back.FlipSpeed == FlipSpeed.Fast && back.Monitors == MonitorMode.PrimaryOnly && !back.PixelShift &&
                      back.Zones[1].Label == "Zürich \"HQ\"" &&
                      back.DayNight == DayNightMode.Icon && back.Font == BoardFont.Oswald);

            ctx.Equal("Deserialize accepts a leading BOM", defaults, SettingsStore.Serialize(Normalized(SettingsStore.Deserialize("\uFEFF {}"))));

            // Invalid JSON.
            foreach (string bad in new[] { "{ not json", "", "null", "[1,2]" })
            {
                ctx.Check($"Deserialize rejects {Quote(bad)}", Throws(() => SettingsStore.Deserialize(bad)));
            }

            // Files (all under the private temp directory).
            string missing = Path.Combine(dir, "missing", "settings.json");
            ctx.Equal("Load missing file gives defaults", defaults, SettingsStore.Serialize(SettingsStore.Load(missing)));

            Directory.CreateDirectory(dir);
            string corrupt = Path.Combine(dir, "corrupt.json");
            File.WriteAllText(corrupt, "{ \"Zones\": [ {\"Label\": ");
            ctx.Equal("Load corrupt file gives defaults", defaults, SettingsStore.Serialize(SettingsStore.Load(corrupt)));
            ctx.Equal("Load leaves a corrupt file alone", "{ \"Zones\": [ {\"Label\": ", File.ReadAllText(corrupt));
            string backup = corrupt + ".bad";
            ctx.Equal("Load backup path", backup, SettingsStore.BackupPath(corrupt));
            ctx.Equal("Load keeps a copy of a corrupt file", "{ \"Zones\": [ {\"Label\": ",
                      File.Exists(backup) ? File.ReadAllText(backup) : "<no backup>");

            // A wrong-typed member also makes the file unreadable; the first backup is never overwritten.
            File.WriteAllText(corrupt, "{ \"Theme\": \"Light\", \"Zones\": [] }");
            SettingsStore.Load(corrupt);
            ctx.Equal("Load never overwrites an earlier backup", "{ \"Zones\": [ {\"Label\": ", File.ReadAllText(backup));

            string valid = Path.Combine(dir, "valid.json");
            File.WriteAllText(valid, "{ \"Font\": 3 }");
            ctx.Equal("Load valid file", BoardFont.Oswald, SettingsStore.Load(valid).Font);
            ctx.Check("Load makes no backup of a valid or missing file", !File.Exists(valid + ".bad") && !File.Exists(missing + ".bad"));

            string target = Path.Combine(dir, "nested", "deeper", "settings.json");
            SettingsStore.Save(custom, target);
            ctx.Check("Save creates directories", File.Exists(target));
            ctx.Equal("Save then Load", SettingsStore.Serialize(Normalized(custom)), SettingsStore.Serialize(SettingsStore.Load(target)));

            custom.FlipSpeed = FlipSpeed.Slow;
            SettingsStore.Save(custom, target); // replaces the existing file
            ctx.Equal("Save replaces an existing file", FlipSpeed.Slow, SettingsStore.Load(target).FlipSpeed);

            byte[] bytes = File.ReadAllBytes(target);
            ctx.Check("Save writes UTF-8 without BOM", bytes.Length > 0 && bytes[0] == (byte)'{');
            ctx.Equal("Save leaves no temporary files", 1, Directory.GetFiles(Path.GetDirectoryName(target)).Length);

            ctx.Check("Save null throws ArgumentNullException", Throws<ArgumentNullException>(() => SettingsStore.Save(null, target)));
            ctx.Check("Save to an invalid path throws IOException",
                      Throws<IOException>(() => SettingsStore.Save(custom, dir + @"\bad|name\settings.json")));

            ctx.Check("DefaultPath is under %APPDATA%",
                      SettingsStore.DefaultPath.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), StringComparison.OrdinalIgnoreCase) &&
                      SettingsStore.DefaultPath.EndsWith(@"Timeboard\settings.json", StringComparison.OrdinalIgnoreCase));
        }

        // ---------------------------------------------------------------- CityCatalog

        static void CatalogTests(SelfTestContext ctx)
        {
            IReadOnlyList<CityInfo> curated = CityCatalog.CuratedEntries;
            ctx.Check($"CityCatalog size ({curated.Count})", curated.Count >= 100 && curated.Count <= 200);

            var unresolved = curated.Where(c => TimeZones.TryFind(c.TimeZoneId) == null).Select(c => c.ToString()).ToList();
            ctx.Check("CityCatalog every time zone id resolves", unresolved.Count == 0, string.Join("; ", unresolved));
            ctx.Equal("CityCatalog.All has every city", curated.Count, CityCatalog.All.Count);

            var all = CityCatalog.All;
            bool sorted = all.Zip(all.Skip(1), (a, b) => string.Compare(a.City, b.City, StringComparison.InvariantCultureIgnoreCase) <= 0).All(x => x);
            ctx.Check("CityCatalog.All is sorted by city", sorted);

            var duplicates = curated.GroupBy(c => c.City + "|" + c.Country).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            ctx.Check("CityCatalog has no duplicates", duplicates.Count == 0, string.Join("; ", duplicates));
            var tooLong = curated.Where(c => c.City.Length > ZoneEntry.MaxLabelLength || c.City.Trim() != c.City).Select(c => c.City).ToList();
            ctx.Check("CityCatalog names fit a label", tooLong.Count == 0, string.Join("; ", tooLong));
            ctx.Check("CityCatalog has countries", curated.All(c => !string.IsNullOrWhiteSpace(c.Country)));

            string[] continents = { "United States", "Brazil", "United Kingdom", "Kenya", "India", "Japan", "Australia", "Antarctica" };
            var countries = new HashSet<string>(curated.Select(c => c.Country));
            ctx.Check("CityCatalog covers every continent", continents.All(countries.Contains),
                      string.Join(", ", continents.Where(c => !countries.Contains(c))));

            string[] required =
            {
                "India Standard Time", "Nepal Standard Time", "Cen. Australia Standard Time", "Newfoundland Standard Time",
                "Iran Standard Time", "Afghanistan Standard Time", "Myanmar Standard Time", "US Mountain Standard Time",
                "Mountain Standard Time", "E. Australia Standard Time", "Canada Central Standard Time", "Hawaiian Standard Time",
                "UTC",
            };
            var zones = new HashSet<string>(curated.Select(c => c.TimeZoneId));
            ctx.Check("CityCatalog covers fractional and no-DST zones", required.All(zones.Contains),
                      string.Join(", ", required.Where(z => !zones.Contains(z))));

            var prominent = new (string Zone, string City)[]
            {
                ("Eastern Standard Time", "New York"), ("Central Standard Time", "Chicago"), ("Pacific Standard Time", "Los Angeles"),
                ("GMT Standard Time", "London"), ("W. Europe Standard Time", "Berlin"), ("Romance Standard Time", "Paris"),
                ("Tokyo Standard Time", "Tokyo"), ("AUS Eastern Standard Time", "Sydney"), ("China Standard Time", "Beijing"),
                ("India Standard Time", "Mumbai"), ("SA Pacific Standard Time", "Bogotá"), ("UTC", "UTC"),
                ("eastern standard time", "New York"), ("Russia Time Zone 11", "Petropavlovsk"),
            };
            foreach (var p in prominent)
            {
                ctx.Equal($"FindByTimeZone {p.Zone}", p.City, CityCatalog.FindByTimeZone(p.Zone)?.City);
            }

            ctx.Check("FindByTimeZone null", CityCatalog.FindByTimeZone(null) == null);
            ctx.Check("FindByTimeZone unknown", CityCatalog.FindByTimeZone("Nowhere Standard Time") == null);
            ctx.Check("FindByTimeZone zone without a city", CityCatalog.FindByTimeZone("Dateline Standard Time") == null);

            var cityNames = new HashSet<string>(curated.Select(c => c.City));
            var strayCities = CityCatalog.CityAliases.Keys.Where(k => !cityNames.Contains(k)).ToList();
            ctx.Check("CityCatalog city aliases name catalog cities", strayCities.Count == 0, string.Join(", ", strayCities));
            var strayCountries = CityCatalog.CountryAliases.Keys.Where(k => !countries.Contains(k)).ToList();
            ctx.Check("CityCatalog country aliases name catalog countries", strayCountries.Count == 0, string.Join(", ", strayCountries));

            var obsoleteCities = curated.Where(c => CityCatalog.IsObsolete(TimeZones.TryFind(c.TimeZoneId))).Select(c => c.ToString()).ToList();
            ctx.Check("CityCatalog uses no obsolete zone", obsoleteCities.Count == 0, string.Join("; ", obsoleteCities));
        }

        static void SearchTests(SelfTestContext ctx)
        {
            ZoneSearchResult First(string q) => CityCatalog.Search(q).FirstOrDefault();
            int IndexOf(IReadOnlyList<ZoneSearchResult> results, string title) =>
                results.Select((r, i) => (r, i)).Where(x => x.r.Title == title).Select(x => x.i).DefaultIfEmpty(-1).First();

            ZoneSearchResult tokyo = First("tok");
            ctx.Equal("Search 'tok' finds Tokyo first", "Tokyo", tokyo?.Title);
            ctx.Check("Search city result fields", tokyo != null && tokyo.IsCity && tokyo.Subtitle == "Japan" &&
                                                   tokyo.TimeZoneId == "Tokyo Standard Time" && tokyo.SuggestedLabel == "Tokyo");
            ctx.Equal("Search is case-insensitive", "Tokyo", First("TOKYO")?.Title);
            ctx.Equal("Search 'sao' finds Sao Paulo", "São Paulo", First("sao")?.Title);
            ctx.Equal("Search accented upper-case query finds Sao Paulo", "São Paulo", First("SÃO PAULO")?.Title);
            ctx.Equal("Search 'bogota' finds Bogota", "Bogotá", First("bogota")?.Title);
            ctx.Equal("Search 'york' matches a later word", "New York", First("york")?.Title);
            ctx.Equal("Search ignores punctuation", "St. John's", First("st johns")?.Title);
            ctx.Equal("Search by country", new[] { "Tokyo", "Osaka" }, CityCatalog.Search("japan").Where(r => r.IsCity).Select(r => r.Title).ToArray());
            ctx.Equal("Search by country lists the most prominent city first", "Mumbai", First("india")?.Title);
            ctx.Equal("Search by zone lists the most prominent city first", "New York", First("eastern")?.Title);

            IReadOnlyList<ZoneSearchResult> lon = CityCatalog.Search("lon");
            ctx.Check("Search prefix matches rank before substring matches",
                      IndexOf(lon, "London") == 0 && IndexOf(lon, "Barcelona") > 0, string.Join(", ", lon.Select(r => r.Title)));

            IReadOnlyList<ZoneSearchResult> eastern = CityCatalog.Search("eastern");
            ctx.Check("Search 'eastern' finds the raw zone",
                      eastern.Any(r => !r.IsCity && r.TimeZoneId == "Eastern Standard Time"));
            ctx.Check("Search 'eastern' finds cities in the zone", eastern.Any(r => r.IsCity && r.Title == "New York"));
            ctx.Check("Search lists cities before raw zones",
                      eastern.SkipWhile(r => r.IsCity).All(r => !r.IsCity) && eastern.First().IsCity);

            ctx.Equal("Search empty query lists every city", CityCatalog.All.Count, CityCatalog.Search("").Count);
            ctx.Check("Search null query lists every city", CityCatalog.Search(null).Count == CityCatalog.All.Count &&
                                                            CityCatalog.Search(null).All(r => r.IsCity));
            ctx.Equal("Search with no match", 0, CityCatalog.Search("zzqqxx").Count);
            ctx.Equal("Search respects max", 5, CityCatalog.Search("a", 5).Count);

            IReadOnlyList<ZoneSearchResult> broad = CityCatalog.Search("an", 0);
            ctx.Check("Search returns no duplicates",
                      broad.Select(r => $"{r.IsCity}|{r.TimeZoneId}|{r.Title}").Distinct().Count() == broad.Count);

            // Obsolete "- Old" zones are never offered; Kamchatka finds the current UTC+12 zone instead.
            string[] obsoleteIds = { "Kamchatka Standard Time", "Mid-Atlantic Standard Time" };
            ctx.Check("Search 'kamchatka' finds the current zone",
                      CityCatalog.Search("kamchatka").Any(r => r.TimeZoneId == "Russia Time Zone 11"));
            ctx.Equal("Search 'kamchatka' lists the city first", "Petropavlovsk", First("kamchatka")?.Title);
            foreach (string q in new[] { "kamchatka", "petropavlovsk", "old", "mid-atlantic", "-2", "+12" })
            {
                var offered = CityCatalog.Search(q, 0).Where(r => obsoleteIds.Contains(r.TimeZoneId)).Select(r => r.Title).ToList();
                ctx.Check($"Search {Quote(q)} offers no obsolete zone", offered.Count == 0, string.Join("; ", offered));
            }

            foreach (TimeZoneInfo zone in TimeZoneInfo.GetSystemTimeZones().Where(z => obsoleteIds.Contains(z.Id)))
            {
                ctx.Check($"IsObsolete {zone.Id}", CityCatalog.IsObsolete(zone));
                ctx.Check($"Obsolete zone still resolves for saved settings: {zone.Id}", TimeZones.TryFind(zone.Id) != null);
            }

            ctx.Check("IsObsolete current zone", !CityCatalog.IsObsolete(TimeZones.TryFind("Russia Time Zone 11")));
            ctx.Check("IsObsolete null", !CityCatalog.IsObsolete(null));

            // Offsets as the board ("+5:30", "-3") and the UI ("UTC+05:30", "UTC\u221203:00") print them.
            var offsets = new (string Query, string City)[]
            {
                ("+5:30", "Mumbai"), ("utc+5:30", "Mumbai"), ("utc+05:30", "Mumbai"), ("+05:30", "Mumbai"), ("UTC+5:45", "Kathmandu"),
                ("-3", "Buenos Aires"), ("utc-3", "Buenos Aires"), ("UTC\u221203:00", "Buenos Aires"), ("utc+5", "Karachi"), ("+9", "Tokyo"),
            };
            foreach (var o in offsets)
            {
                IReadOnlyList<ZoneSearchResult> found = CityCatalog.Search(o.Query, 0);
                ctx.Check($"Search offset {Escape(o.Query)} finds {o.City}", found.Any(r => r.IsCity && r.Title == o.City),
                          string.Join(", ", found.Take(8).Select(r => r.Title)));
            }

            ctx.Equal("Search '+5:30' lists the most prominent city first", "Mumbai", First("+5:30")?.Title);
            ctx.Check("Search '+5:30' also finds the raw zone", CityCatalog.Search("+5:30").Any(r => !r.IsCity && r.TimeZoneId == "India Standard Time"));
            ctx.Check("Search 'utc+5' finds raw zones", CityCatalog.Search("utc+5").Any(r => !r.IsCity && r.TimeZoneId == "Pakistan Standard Time"));
            var utcCities = CityCatalog.Search("utc", 0).Where(r => r.IsCity).Select(r => r.Title).ToList();
            ctx.Check("Search 'utc' does not match every city by offset", utcCities.Count <= 3 && utcCities[0] == "UTC", string.Join(", ", utcCities));
            ctx.Check("Search 'ut' does not match every city by offset", !CityCatalog.Search("ut", 0).Any(r => r.Title == "Tokyo"));

            // Former and alternative names.
            var aliases = new (string Query, string City)[]
            {
                ("kiev", "Kyiv"), ("bombay", "Mumbai"), ("calcutta", "Kolkata"), ("saigon", "Ho Chi Minh City"), ("peking", "Beijing"),
                ("uk", "London"), ("england", "London"), ("great britain", "London"), ("t\u00fcrkiye", "Istanbul"), ("turkiye", "Istanbul"),
            };
            foreach (var a in aliases)
            {
                ctx.Equal($"Search alias {Quote(a.Query)}", a.City, First(a.Query)?.Title);
            }

            ZoneSearchResult kyiv = First("kiev");
            ctx.Check("Search alias keeps the catalog name and label", kyiv != null && kyiv.SuggestedLabel == "Kyiv" && kyiv.Subtitle == "Ukraine");

            var missedAliases = CityCatalog.CityAliases
                .Where(a => !CityCatalog.Search(a.Value, 0).Any(r => r.IsCity && r.Title == a.Key))
                .Concat(CityCatalog.CountryAliases.Where(a => !CityCatalog.Search(a.Value, 0).Any(r => r.IsCity && r.Subtitle == a.Key)))
                .Select(a => $"{a.Value} -> {a.Key}")
                .ToList();
            ctx.Check("Search finds every alias", missedAliases.Count == 0, string.Join("; ", missedAliases));

            foreach (string odd in new[] { "(", "\\", "+", "utc+05:30", "\uD800", "\u0301", "\u2212", "0", new string('x', 5000), "  \t " })
            {
                ctx.Check($"Search never throws on {Escape(odd)}",
                          !Throws(() => CityCatalog.Search(odd)) && CityCatalog.Search(odd) != null);
            }

            // Raw zone labels.
            var labels = new (string Display, string Standard, string Id, string Expected)[]
            {
                ("(UTC+09:00) Osaka, Sapporo, Tokyo", "Tokyo Standard Time", "Tokyo Standard Time", "Osaka"),
                ("(UTC+06:30) Yangon (Rangoon)", "Myanmar Standard Time", "Myanmar Standard Time", "Yangon"),
                ("(UTC-02:00) Mid-Atlantic - Old", "Mid-Atlantic Standard Time", "Mid-Atlantic Standard Time", "Mid-Atlantic"),
                ("(UTC-08:00) Pacific Time (US & Canada)", "Pacific Standard Time", "Pacific Standard Time", "Pacific Time"),
                ("(UTC-03:00) City of Buenos Aires", "Argentina Standard Time", "Argentina Standard Time", "Buenos Aires"),
                ("(UTC+05:30) Sri Jayawardenepura", "Sri Lanka Standard Time", "Sri Lanka Standard Time", "Sri Lanka"),
                ("(UTC+01:00) West Central Africa", "W. Central Africa Standard Time", "W. Central Africa Standard Time", "West Central"),
                ("(UTC-11:00) Coordinated Universal Time-11", "UTC-11", "UTC-11", "UTC-11"),
                ("(UTC) Coordinated Universal Time", "Coordinated Universal Time", "UTC", "UTC"),
                (null, null, "Some Zone", "Some Zone"),
            };
            foreach (var l in labels)
            {
                ctx.Equal($"SuggestLabel {Quote(l.Display ?? l.Id)}", l.Expected, CityCatalog.SuggestLabel(l.Display, l.Standard, l.Id));
            }

            var rawLabels = TimeZoneInfo.GetSystemTimeZones()
                .Select(z => (z.Id, Label: CityCatalog.SuggestLabel(z.DisplayName, z.StandardName, z.Id)))
                .Where(x => x.Label.Length == 0 || x.Label.Length > ZoneEntry.MaxLabelLength)
                .Select(x => $"{x.Id} -> \"{x.Label}\"")
                .ToList();
            ctx.Check("SuggestLabel fits every system zone", rawLabels.Count == 0, string.Join("; ", rawLabels));

            ctx.Equal("Fold removes diacritics", "sao paulo zurich oresund", CityCatalog.Fold("São Paulo Zürich Øresund"));
            ctx.Equal("Fold drops '.' and apostrophes", "st johns", CityCatalog.Fold("St. John's"));
            ctx.Equal("Fold collapses separators", "utc+05:30 chennai kolkata", CityCatalog.Fold("(UTC+05:30) Chennai,  Kolkata"));
            ctx.Equal("Fold reads the typographic minus as '-'", "utc-03:00", CityCatalog.Fold("UTC\u221203:00"));
        }

        // ---------------------------------------------------------------- CommandLine

        static void CommandLineTests(SelfTestContext ctx)
        {
            LaunchOptions P(params string[] args) => CommandLine.Parse(args);

            var modes = new (string[] Args, LaunchMode Mode, long Handle)[]
            {
                (new string[0], LaunchMode.Configure, 0),
                (null, LaunchMode.Configure, 0),
                (new[] { "/s" }, LaunchMode.ScreenSaver, 0),
                (new[] { "/S" }, LaunchMode.ScreenSaver, 0),
                (new[] { "-S" }, LaunchMode.ScreenSaver, 0),
                (new[] { "/p", "1234" }, LaunchMode.Preview, 1234),
                (new[] { "/p:1234" }, LaunchMode.Preview, 1234),
                (new[] { "/P:0x1A2B" }, LaunchMode.Preview, 0x1A2B),
                (new[] { "/p", "-5" }, LaunchMode.Preview, -5),
                (new[] { "/p", "nonsense" }, LaunchMode.Preview, 0),
                (new[] { "/p", "99999999999999999999999" }, LaunchMode.Preview, 0),
                (new[] { "/c:1234" }, LaunchMode.Configure, 1234),
                (new[] { "/c", "1234" }, LaunchMode.Configure, 1234),
                (new[] { "/c" }, LaunchMode.Configure, 0),
                (new[] { "/c:" }, LaunchMode.Configure, 0),
                (new[] { "/a", "1234" }, LaunchMode.ChangePassword, 1234),
                (new[] { "/w" }, LaunchMode.Windowed, 0),
                (new[] { "/x" }, LaunchMode.Configure, 0),
                (new[] { "whatever" }, LaunchMode.Configure, 0),
                (new[] { "/x", "/s" }, LaunchMode.Configure, 0),
                (new[] { "/x", "1234" }, LaunchMode.Configure, 0),
                (new[] { "1234", "5678" }, LaunchMode.Configure, 0),
                (new[] { null, " ", "/s" }, LaunchMode.ScreenSaver, 0),
                (new[] { "--settings", @"C:\t\s.json", "/s" }, LaunchMode.ScreenSaver, 0),
                (new[] { "/render", "out.png" }, LaunchMode.Render, 0),
                (new[] { "/RENDER-CONFIG", "out.png" }, LaunchMode.RenderConfig, 0),
                (new[] { "/render-addzone", "out.png" }, LaunchMode.RenderAddZone, 0),
                (new[] { "/selftest" }, LaunchMode.SelfTest, 0),
            };
            foreach (var m in modes)
            {
                string name = m.Args == null ? "null" : string.Join(" ", m.Args.Select(a => a ?? "<null>"));
                LaunchOptions options = P(m.Args);
                ctx.Check($"CommandLine [{name}]", options.Mode == m.Mode && options.WindowHandle.ToInt64() == m.Handle,
                          $"got {options.Mode} {options.WindowHandle.ToInt64()}");
            }

            LaunchOptions render = P("/render", @"C:\out\board.png", "--width", "800", "--THEME", "light", "--flip", "0.5",
                                     "--preview", "--settings", @"C:\t\s.json", "--utc=2026-10-04T12:00:00Z");
            ctx.Equal("CommandLine render output path", @"C:\out\board.png", render.OutputPath);
            ctx.Equal("CommandLine --key value", "800", render.Get("width"));
            ctx.Equal("CommandLine keys are case-insensitive", "light", render.Get("theme"));
            ctx.Equal("CommandLine Get accepts --key", "light", render.Get("--Theme"));
            ctx.Equal("CommandLine GetDouble", 0.5, render.GetDouble("flip", 1));
            ctx.Equal("CommandLine GetDouble integer", 800.0, render.GetDouble("width", 0));
            ctx.Check("CommandLine bare flag", render.Has("preview") && render.Get("preview") == "true");
            ctx.Equal("CommandLine --key=value", "2026-10-04T12:00:00Z", render.Get("utc"));
            ctx.Equal("CommandLine settings path", @"C:\t\s.json", render.SettingsPath);
            ctx.Equal("CommandLine Get fallback", "dark", render.Get("missing", "dark"));
            ctx.Equal("CommandLine GetDouble fallback when missing", 2.5, render.GetDouble("missing", 2.5));
            ctx.Equal("CommandLine GetDouble fallback when invalid", 2.5, P("/render", "x.png", "--scale", "big").GetDouble("scale", 2.5));
            ctx.Equal("CommandLine GetDouble rejects NaN", 2.5, P("/render", "x.png", "--scale", "NaN").GetDouble("scale", 2.5));
            ctx.Equal("CommandLine GetDouble negative value", -0.25, P("/render", "x.png", "--flip", "-0.25").GetDouble("flip", 0));

            ctx.Equal("CommandLine flag before output path", "out.png", P("/render", "--preview", "out.png").OutputPath);
            ctx.Equal("CommandLine options before output path", "out.png", P("/render-addzone", "--query", "new york", "out.png").OutputPath);
            ctx.Equal("CommandLine quoted value with spaces", "new york", P("/render-addzone", "out.png", "--query", "new york").Get("query"));
            ctx.Equal("CommandLine selftest --out", @"C:\t\results.txt", P("/selftest", "--out", @"C:\t\results.txt").OutputPath);
            ctx.Check("CommandLine selftest without --out", P("/selftest").OutputPath == null);
            ctx.Check("CommandLine no output for /s", P("/s", "extra").OutputPath == null);
            ctx.Check("CommandLine no settings path by default", P("/s").SettingsPath == null);
            ctx.Check("CommandLine bare --settings is not a path", P("/s", "--settings").SettingsPath == null);
            ctx.Equal("CommandLine settings after /p handle", @"C:\s.json", P("/p", "42", "--settings", @"C:\s.json").SettingsPath);
            ctx.Equal("CommandLine /p handle before options", 42L, P("/p", "42", "--settings", @"C:\s.json").WindowHandle.ToInt64());
            ctx.Check("CommandLine Named excludes switches", P("/s", "--a", "1").Named.Count == 1);
        }

        // ---------------------------------------------------------------- AppLog

        static void AppLogTests(SelfTestContext ctx, string dir)
        {
            ctx.Check("AppLog default path", AppLog.LogPath.EndsWith(@"Timeboard\timeboard.log", StringComparison.OrdinalIgnoreCase));

            string path = Path.Combine(dir, "nested", "timeboard.log");
            string original = AppLog.LogPath;
            using (AppLog.RedirectForTesting(path))
            {
                ctx.Equal("AppLog redirect", path, AppLog.LogPath);
                AppLog.Error("selftest error", new InvalidOperationException("boom"));
                AppLog.Info("selftest info");
                AppLog.Info(null);
                AppLog.Error(null, null);
                string text = File.Exists(path) ? File.ReadAllText(path) : "";
                ctx.Check("AppLog creates the directory and file", File.Exists(path));
                ctx.Check("AppLog writes errors with exceptions", text.Contains("[ERROR]") && text.Contains("selftest error") &&
                                                                  text.Contains("InvalidOperationException") && text.Contains("boom"));
                ctx.Check("AppLog writes info", text.Contains("[INFO]") && text.Contains("selftest info"));

                string filler = new string('x', 1000);
                for (int i = 0; i < 600; i++)
                {
                    AppLog.Info($"line {i:000} {filler}");
                }

                long length = new FileInfo(path).Length;
                string capped = File.ReadAllText(path);
                ctx.Check($"AppLog caps the file ({length} bytes)", length <= AppLog.MaxBytes + 4096);
                ctx.Check("AppLog keeps the newest lines", capped.Contains("line 599 ") && !capped.Contains("line 000 "));
                ctx.Check("AppLog trims at a line boundary", capped.StartsWith("20", StringComparison.Ordinal));
            }

            ctx.Equal("AppLog redirect restored", original, AppLog.LogPath);

            using (AppLog.RedirectForTesting(dir + @"\bad|name\x.log"))
            {
                ctx.Check("AppLog never throws on a bad path", !Throws(() => AppLog.Error("unwritable", new Exception("x"))));
            }
        }

        // ---------------------------------------------------------------- helpers

        static ZoneEntry Z(string label, string timeZoneId) => new ZoneEntry(label, timeZoneId);

        static DateTime Utc(int year, int month, int day, int hour, int minute, int second = 0) =>
            new DateTime(year, month, day, hour, minute, second, DateTimeKind.Utc);

        static TimeboardSettings Settings(params ZoneEntry[] zones) => new TimeboardSettings { Zones = zones.ToList() };

        static TimeboardSettings FullBoard(ClockFormat format, params ZoneEntry[] zones)
        {
            TimeboardSettings s = Settings(zones);
            s.ClockFormat = format;
            s.ShowSeconds = s.ShowDay = s.ShowDate = true;
            s.Offset = OffsetDisplay.Utc;
            return s;
        }

        static TimeboardSettings Normalized(TimeboardSettings s)
        {
            s.Normalize();
            return s;
        }

        /// <summary>The single-zone row at <paramref name="utc"/> as "hh:mm:ss [AM] DAY dd MON offset".</summary>
        static string Show(string zoneId, DateTime utc, ClockFormat format)
        {
            TimeboardSettings s = FullBoard(format, Z("Test", zoneId));
            BoardLayout layout = BoardModel.BuildLayout(s);
            BoardRow row = BoardModel.BuildRows(s, layout, utc)[0];

            var sb = new StringBuilder();
            for (int i = 0; i < layout.Columns.Count; i++)
            {
                string text = row.Texts[i];
                switch (layout.Columns[i].Kind)
                {
                    case ColumnKind.City:
                        break;
                    case ColumnKind.Hours:
                        sb.Append(text);
                        break;
                    case ColumnKind.Minutes:
                    case ColumnKind.Seconds:
                        sb.Append(':').Append(text);
                        break;
                    default:
                        sb.Append(' ').Append(text.Trim());
                        break;
                }
            }

            return sb.ToString();
        }

        static string Cell(BoardLayout layout, BoardRow row, ColumnKind kind)
        {
            for (int i = 0; i < layout.Columns.Count; i++)
            {
                if (layout.Columns[i].Kind == kind)
                {
                    return row.Texts[i];
                }
            }

            return null;
        }

        /// <summary>Compares columns against "Kind:cells:A|D:gap:colon|-:caption" specs.</summary>
        static void ExpectLayout(SelfTestContext ctx, string name, BoardLayout layout, params string[] expected)
        {
            string[] actual = layout.Columns
                .Select(c => string.Format(CultureInfo.InvariantCulture, "{0}:{1}:{2}:{3}:{4}:{5}", c.Kind, c.Cells,
                                           c.Drum == DrumKind.Alpha ? "A" : "D", c.GapBefore, c.ColonBefore ? "colon" : "-", c.Caption))
                .ToArray();
            ctx.Equal($"BuildLayout columns: {name}", expected, actual);
            ctx.Equal($"BuildLayout CityCells: {name}", layout.Columns[0].Cells, layout.CityCells);
        }

        // The Alpha drum (Board's Drums.Alpha), restated so Core tests do not depend on Board.
        const string AlphaDrum = " ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.,:-+/'&";

        static bool Throws(Action action) => Throws<Exception>(action);

        static bool Throws<TException>(Action action) where TException : Exception
        {
            try
            {
                action();
                return false;
            }
            catch (Exception ex)
            {
                return ex is TException;
            }
        }

        static string Quote(string text) => "\"" + text + "\"";

        /// <summary>Short ASCII rendering of arbitrary text for test names.</summary>
        static string Escape(string text)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in text.Length > 12 ? text.Substring(0, 12) : text)
            {
                sb.Append(c >= ' ' && c <= '~' ? c.ToString() : $"\\u{(int)c:X4}");
            }

            return sb.Append(text.Length > 12 ? "...\"" : "\"").ToString();
        }

        static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
