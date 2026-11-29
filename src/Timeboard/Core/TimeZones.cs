using System;
using System.Collections.Generic;
using System.Globalization;

namespace Timeboard.Core
{
    /// <summary>Time zone lookup and offset formatting.</summary>
    public static class TimeZones
    {
        private const char MinusSign = '\u2212'; // typographic minus for UI text

        // Resolving against the enumerated system list (rather than FindSystemTimeZoneById) gives case-insensitive
        // lookups that always return the canonical id; on .NET Framework, FindSystemTimeZoneById keeps whatever
        // casing it was given and stops matching other casings once the list has been enumerated.
        private static readonly Lazy<Dictionary<string, TimeZoneInfo>> SystemZones =
            new Lazy<Dictionary<string, TimeZoneInfo>>(LoadSystemZones);

        /// <summary>The system time zone with this id (case-insensitive), or null if the id is null, blank or unknown.</summary>
        public static TimeZoneInfo TryFind(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            id = id.Trim();

            // The machine's own zone comes from TimeZoneInfo.Local so the local row always agrees with the
            // taskbar clock, e.g. when "Adjust for daylight saving time automatically" is off.
            TimeZoneInfo local = TimeZoneInfo.Local;
            if (string.Equals(local.Id, id, StringComparison.OrdinalIgnoreCase))
            {
                return local;
            }

            return SystemZones.Value.TryGetValue(id, out TimeZoneInfo zone) ? zone : null;
        }

        /// <summary>True if <paramref name="id"/> is this machine's time zone.</summary>
        public static bool IsLocal(string id) =>
            !string.IsNullOrWhiteSpace(id) &&
            string.Equals(id.Trim(), TimeZoneInfo.Local.Id, StringComparison.OrdinalIgnoreCase);

        /// <summary>Compact board form: "+9", "-4", "+5:30", "-3:30", "+12:45", and "0" for zero.</summary>
        public static string FormatOffset(TimeSpan offset)
        {
            if (offset == TimeSpan.Zero)
            {
                return "0";
            }

            var (sign, hours, minutes) = Split(offset, '-');
            return minutes == 0
                ? string.Format(CultureInfo.InvariantCulture, "{0}{1}", sign, hours)
                : string.Format(CultureInfo.InvariantCulture, "{0}{1}:{2:00}", sign, hours, minutes);
        }

        /// <summary>UI form: "UTC+09:00", "UTC−03:30" (typographic minus), and "UTC" for zero.</summary>
        public static string FormatUtcOffsetLong(TimeSpan offset)
        {
            if (offset == TimeSpan.Zero)
            {
                return "UTC";
            }

            var (sign, hours, minutes) = Split(offset, MinusSign);
            return string.Format(CultureInfo.InvariantCulture, "UTC{0}{1:00}:{2:00}", sign, hours, minutes);
        }

        private static (char Sign, int Hours, int Minutes) Split(TimeSpan offset, char minus)
        {
            TimeSpan magnitude = offset.Duration();
            return (offset < TimeSpan.Zero ? minus : '+', (int)magnitude.TotalHours, magnitude.Minutes);
        }

        private static Dictionary<string, TimeZoneInfo> LoadSystemZones()
        {
            var zones = new Dictionary<string, TimeZoneInfo>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (TimeZoneInfo zone in TimeZoneInfo.GetSystemTimeZones())
                {
                    zones[zone.Id] = zone;
                }
            }
            catch (Exception ex)
            {
                // Registry unreadable: only the local zone will resolve, and the board falls back to it.
                AppLog.Error("Could not enumerate the system time zones.", ex);
            }

            return zones;
        }
    }
}
