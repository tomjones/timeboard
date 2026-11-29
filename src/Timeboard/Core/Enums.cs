namespace Timeboard.Core
{
    // Persisted settings enums. They serialize as their numeric values, so never renumber existing members.

    /// <summary>How the hours column is shown.</summary>
    public enum ClockFormat
    {
        TwelveHour = 0,
        TwentyFourHour = 1,
    }

    /// <summary>Board color scheme.</summary>
    public enum ThemeMode
    {
        Dark = 0,
        Light = 1,
        /// <summary>Follow the Windows app theme (light/dark).</summary>
        System = 2,
        /// <summary>Light from 07:00 to 19:00 local time, dark otherwise.</summary>
        Auto = 3,
    }

    /// <summary>Duration of a single flap flip.</summary>
    public enum FlipSpeed
    {
        Slow = 0,
        Normal = 1,
        Fast = 2,
    }

    /// <summary>What the optional offset column shows.</summary>
    public enum OffsetDisplay
    {
        None = 0,
        /// <summary>The zone's offset from UTC, e.g. "+9".</summary>
        Utc = 1,
        /// <summary>The zone's offset relative to this machine's time zone, e.g. "+14".</summary>
        RelativeToLocal = 2,
    }

    /// <summary>How a row shows whether it is day or night in its city.</summary>
    public enum DayNightMode
    {
        Off = 0,
        /// <summary>Rows where it is night are drawn in gray.</summary>
        Dim = 1,
        /// <summary>A sun or moon on a flap of its own at the end of each row.</summary>
        Icon = 2,
    }

    /// <summary>The typeface on the flaps. Bahnschrift ships with Windows; the others are embedded in the program.</summary>
    public enum BoardFont
    {
        Bahnschrift = 0,
        RobotoCondensed = 1,
        BarlowSemiCondensed = 2,
        Oswald = 3,
        PlexSansCondensed = 4,
        FiraSansCondensed = 5,
        SairaSemiCondensed = 6,
        PlexMono = 7,
    }

    /// <summary>Which displays show the board while the screensaver runs.</summary>
    public enum MonitorMode
    {
        AllDisplays = 0,
        /// <summary>Only the primary display shows the board; the others are plain black.</summary>
        PrimaryOnly = 1,
    }
}
