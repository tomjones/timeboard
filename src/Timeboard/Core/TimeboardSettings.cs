using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;

namespace Timeboard.Core
{
    /// <summary>
    /// All user-configurable options. Persisted as JSON by <see cref="SettingsStore"/>.
    /// </summary>
    /// <remarks>
    /// DataContractJsonSerializer does not run constructors or field initializers, so defaults are applied
    /// in <see cref="OnDeserializing"/>; members missing from the JSON keep those defaults.
    /// </remarks>
    [DataContract]
    public sealed class TimeboardSettings
    {
        public const int MaxZones = 12;
        public const int CurrentVersion = 1;

        // Default board, west to east. The machine's own zone is added in front when it is not among these.
        private static readonly (string Label, string TimeZoneId)[] DefaultZoneSpecs =
        {
            ("Los Angeles", "Pacific Standard Time"),
            ("New York", "Eastern Standard Time"),
            ("London", "GMT Standard Time"),
            ("Berlin", "W. Europe Standard Time"),
            ("Dubai", "Arabian Standard Time"),
            ("Singapore", "Singapore Standard Time"),
            ("Tokyo", "Tokyo Standard Time"),
            ("Sydney", "AUS Eastern Standard Time"),
        };

        /// <summary>Creates settings with every option at its default, including the default zones.</summary>
        public TimeboardSettings()
        {
            ApplyScalarDefaults();
            Zones = CreateDefaultZones();
        }

        [DataMember(Order = 1)] public int Version { get; set; }
        [DataMember(Order = 2)] public List<ZoneEntry> Zones { get; set; }
        [DataMember(Order = 3)] public ClockFormat ClockFormat { get; set; }
        [DataMember(Order = 4)] public bool ShowSeconds { get; set; }
        [DataMember(Order = 5)] public ThemeMode Theme { get; set; }
        [DataMember(Order = 6)] public bool ShowDay { get; set; }
        [DataMember(Order = 7)] public bool ShowDate { get; set; }
        [DataMember(Order = 8)] public OffsetDisplay Offset { get; set; }
        [DataMember(Order = 9)] public DayNightMode DayNight { get; set; }
        [DataMember(Order = 10)] public bool HighlightLocal { get; set; }
        [DataMember(Order = 12)] public bool ShowColumnHeaders { get; set; }
        [DataMember(Order = 13)] public FlipSpeed FlipSpeed { get; set; }
        [DataMember(Order = 14)] public bool RealisticFlips { get; set; }
        [DataMember(Order = 15)] public MonitorMode Monitors { get; set; }
        [DataMember(Order = 16)] public bool PixelShift { get; set; }
        [DataMember(Order = 17)] public BoardFont Font { get; set; }
        [DataMember(Order = 18)] public bool FillWidth { get; set; }

        public static TimeboardSettings CreateDefault() => new TimeboardSettings();

        /// <summary>24-hour if the current culture's short time pattern uses 'H', otherwise 12-hour.</summary>
        public static ClockFormat DefaultClockFormat
        {
            get
            {
                string pattern = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern ?? "";
                return pattern.IndexOf('H') >= 0 ? ClockFormat.TwentyFourHour : ClockFormat.TwelveHour;
            }
        }

        /// <summary>Deep copy.</summary>
        public TimeboardSettings Clone()
        {
            var copy = (TimeboardSettings)MemberwiseClone();
            copy.Zones = Zones?.Select(z => z?.Clone()).ToList();
            return copy;
        }

        /// <summary>
        /// Repairs anything a hand-edited or outdated file could contain: drops unusable zones, trims and
        /// length-limits text, resets out-of-range enum values. Idempotent; never throws.
        /// </summary>
        public void Normalize()
        {
            var zones = new List<ZoneEntry>();
            foreach (var entry in Zones ?? Enumerable.Empty<ZoneEntry>())
            {
                if (zones.Count == MaxZones)
                {
                    break;
                }

                string label = Cut(entry?.Label, ZoneEntry.MaxLabelLength);
                var zone = TimeZones.TryFind(entry?.TimeZoneId);
                if (label.Length == 0 || zone == null)
                {
                    continue;
                }

                // Store the canonical spelling of the id so comparisons elsewhere stay simple.
                zones.Add(new ZoneEntry(label, zone.Id));
            }

            Zones = zones;
            ClockFormat = Defined(ClockFormat, DefaultClockFormat);
            Theme = Defined(Theme, ThemeMode.Dark);
            Offset = Defined(Offset, OffsetDisplay.None);
            DayNight = Defined(DayNight, DayNightMode.Dim);
            Font = Defined(Font, BoardFont.Bahnschrift);
            FlipSpeed = Defined(FlipSpeed, FlipSpeed.Normal);
            Monitors = Defined(Monitors, MonitorMode.AllDisplays);
            Version = CurrentVersion;
        }

        private void ApplyScalarDefaults()
        {
            Version = CurrentVersion;
            ClockFormat = DefaultClockFormat;
            ShowSeconds = false;
            Theme = ThemeMode.Dark;
            ShowDay = true;
            ShowDate = false;
            Offset = OffsetDisplay.None;
            DayNight = DayNightMode.Dim;
            HighlightLocal = true;
            ShowColumnHeaders = false;
            FlipSpeed = FlipSpeed.Normal;
            RealisticFlips = true;
            Monitors = MonitorMode.AllDisplays;
            PixelShift = true;
            Font = BoardFont.Bahnschrift;
            FillWidth = true;
        }

        private static List<ZoneEntry> CreateDefaultZones()
        {
            var zones = DefaultZoneSpecs.Select(z => new ZoneEntry(z.Label, z.TimeZoneId)).ToList();

            string localId = TimeZoneInfo.Local.Id;
            if (!zones.Any(z => string.Equals(z.TimeZoneId, localId, StringComparison.OrdinalIgnoreCase)))
            {
                string label = CityCatalog.FindByTimeZone(localId)?.City ?? "Local";
                zones.Insert(0, new ZoneEntry(label, localId));
            }

            return zones;
        }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            ApplyScalarDefaults();
            Zones = null; // resolved after deserialization, so a file without "Zones" gets the default board
        }

        [OnDeserialized]
        private void OnDeserialized(StreamingContext context)
        {
            Zones ??= CreateDefaultZones();
        }

        /// <summary>Trims and cuts to <paramref name="maxLength"/> without splitting a surrogate pair; null becomes "".</summary>
        private static string Cut(string text, int maxLength) => ZoneEntry.CutLabel(text, maxLength);

        private static T Defined<T>(T value, T fallback) where T : struct, Enum =>
            Enum.IsDefined(typeof(T), value) ? value : fallback;
    }
}
