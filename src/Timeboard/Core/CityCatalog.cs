using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Timeboard.Core
{
    /// <summary>A curated city and the Windows time zone it observes.</summary>
    public sealed class CityInfo
    {
        public CityInfo(string city, string country, string timeZoneId)
        {
            City = city;
            Country = country;
            TimeZoneId = timeZoneId;
        }

        public string City { get; }
        public string Country { get; }
        public string TimeZoneId { get; }

        public override string ToString() => $"{City}, {Country} ({TimeZoneId})";
    }

    /// <summary>One entry in the add-city picker: either a catalog city or a raw Windows time zone.</summary>
    public sealed class ZoneSearchResult
    {
        public ZoneSearchResult(string title, string subtitle, string timeZoneId, string suggestedLabel, bool isCity)
        {
            Title = title;
            Subtitle = subtitle;
            TimeZoneId = timeZoneId;
            SuggestedLabel = suggestedLabel;
            IsCity = isCity;
        }

        /// <summary>"Tokyo", or for raw zones the Windows display name "(UTC+09:00) Osaka, Sapporo, Tokyo".</summary>
        public string Title { get; }

        /// <summary>The country for cities; the zone's standard name for raw zones.</summary>
        public string Subtitle { get; }

        public string TimeZoneId { get; }

        /// <summary>Label to pre-fill, at most <see cref="ZoneEntry.MaxLabelLength"/> characters.</summary>
        public string SuggestedLabel { get; }

        public bool IsCity { get; }

        public override string ToString() => $"{Title} - {Subtitle} ({TimeZoneId})";
    }

    /// <summary>Curated major cities with their Windows time zone ids, plus search over cities and system zones.</summary>
    public static class CityCatalog
    {
        // Windows ids, not IANA. Within each zone the most prominent city comes first: FindByTimeZone returns it,
        // and it labels the machine's own zone on a fresh default board. Grouped by region for maintenance.
        private static readonly (string City, string Country, string TimeZoneId)[] Source =
        {
            // North America
            ("New York", "United States", "Eastern Standard Time"),
            ("Washington DC", "United States", "Eastern Standard Time"),
            ("Boston", "United States", "Eastern Standard Time"),
            ("Miami", "United States", "Eastern Standard Time"),
            ("Atlanta", "United States", "Eastern Standard Time"),
            ("Toronto", "Canada", "Eastern Standard Time"),
            ("Montreal", "Canada", "Eastern Standard Time"),
            ("Ottawa", "Canada", "Eastern Standard Time"),
            ("Chicago", "United States", "Central Standard Time"),
            ("Houston", "United States", "Central Standard Time"),
            ("Dallas", "United States", "Central Standard Time"),
            ("Austin", "United States", "Central Standard Time"),
            ("Winnipeg", "Canada", "Central Standard Time"),
            ("Denver", "United States", "Mountain Standard Time"),
            ("Calgary", "Canada", "Mountain Standard Time"),
            ("Phoenix", "United States", "US Mountain Standard Time"),
            ("Los Angeles", "United States", "Pacific Standard Time"),
            ("San Francisco", "United States", "Pacific Standard Time"),
            ("Seattle", "United States", "Pacific Standard Time"),
            ("Vancouver", "Canada", "Pacific Standard Time"),
            ("Anchorage", "United States", "Alaskan Standard Time"),
            ("Honolulu", "United States", "Hawaiian Standard Time"),
            ("Halifax", "Canada", "Atlantic Standard Time"),
            ("St. John's", "Canada", "Newfoundland Standard Time"),
            ("Regina", "Canada", "Canada Central Standard Time"),
            ("Mexico City", "Mexico", "Central Standard Time (Mexico)"),
            ("Monterrey", "Mexico", "Central Standard Time (Mexico)"),
            ("Tijuana", "Mexico", "Pacific Standard Time (Mexico)"),
            ("Cancún", "Mexico", "Eastern Standard Time (Mexico)"),

            // South America (before the Caribbean, so Bogotá and La Paz lead their shared zones)
            ("São Paulo", "Brazil", "E. South America Standard Time"),
            ("Rio de Janeiro", "Brazil", "E. South America Standard Time"),
            ("Brasília", "Brazil", "E. South America Standard Time"),
            ("Buenos Aires", "Argentina", "Argentina Standard Time"),
            ("Bogotá", "Colombia", "SA Pacific Standard Time"),
            ("Lima", "Peru", "SA Pacific Standard Time"),
            ("Quito", "Ecuador", "SA Pacific Standard Time"),
            ("Santiago", "Chile", "Pacific SA Standard Time"),
            ("Caracas", "Venezuela", "Venezuela Standard Time"),
            ("La Paz", "Bolivia", "SA Western Standard Time"),
            ("Manaus", "Brazil", "SA Western Standard Time"),
            ("Montevideo", "Uruguay", "Montevideo Standard Time"),
            ("Asunción", "Paraguay", "Paraguay Standard Time"),

            // Central America and the Caribbean
            ("Guatemala City", "Guatemala", "Central America Standard Time"),
            ("San José", "Costa Rica", "Central America Standard Time"),
            ("Panama City", "Panama", "SA Pacific Standard Time"),
            ("Kingston", "Jamaica", "SA Pacific Standard Time"),
            ("Havana", "Cuba", "Cuba Standard Time"),
            ("Santo Domingo", "Dominican Republic", "SA Western Standard Time"),
            ("San Juan", "Puerto Rico", "SA Western Standard Time"),
            ("Port-au-Prince", "Haiti", "Haiti Standard Time"),

            // Atlantic
            ("Nuuk", "Greenland", "Greenland Standard Time"),
            ("Ponta Delgada", "Portugal", "Azores Standard Time"),
            ("Praia", "Cape Verde", "Cape Verde Standard Time"),

            // Europe
            ("London", "United Kingdom", "GMT Standard Time"),
            ("Dublin", "Ireland", "GMT Standard Time"),
            ("Lisbon", "Portugal", "GMT Standard Time"),
            ("Edinburgh", "United Kingdom", "GMT Standard Time"),
            ("Reykjavik", "Iceland", "Greenwich Standard Time"),
            ("Paris", "France", "Romance Standard Time"),
            ("Madrid", "Spain", "Romance Standard Time"),
            ("Barcelona", "Spain", "Romance Standard Time"),
            ("Brussels", "Belgium", "Romance Standard Time"),
            ("Copenhagen", "Denmark", "Romance Standard Time"),
            ("Berlin", "Germany", "W. Europe Standard Time"),
            ("Frankfurt", "Germany", "W. Europe Standard Time"),
            ("Munich", "Germany", "W. Europe Standard Time"),
            ("Amsterdam", "Netherlands", "W. Europe Standard Time"),
            ("Rome", "Italy", "W. Europe Standard Time"),
            ("Milan", "Italy", "W. Europe Standard Time"),
            ("Zurich", "Switzerland", "W. Europe Standard Time"),
            ("Geneva", "Switzerland", "W. Europe Standard Time"),
            ("Vienna", "Austria", "W. Europe Standard Time"),
            ("Stockholm", "Sweden", "W. Europe Standard Time"),
            ("Oslo", "Norway", "W. Europe Standard Time"),
            ("Luxembourg", "Luxembourg", "W. Europe Standard Time"),
            ("Prague", "Czechia", "Central Europe Standard Time"),
            ("Budapest", "Hungary", "Central Europe Standard Time"),
            ("Belgrade", "Serbia", "Central Europe Standard Time"),
            ("Warsaw", "Poland", "Central European Standard Time"),
            ("Zagreb", "Croatia", "Central European Standard Time"),
            ("Athens", "Greece", "GTB Standard Time"),
            ("Bucharest", "Romania", "GTB Standard Time"),
            ("Helsinki", "Finland", "FLE Standard Time"),
            ("Kyiv", "Ukraine", "FLE Standard Time"),
            ("Sofia", "Bulgaria", "FLE Standard Time"),
            ("Riga", "Latvia", "FLE Standard Time"),
            ("Tallinn", "Estonia", "FLE Standard Time"),
            ("Vilnius", "Lithuania", "FLE Standard Time"),
            ("Istanbul", "Turkey", "Turkey Standard Time"),
            ("Moscow", "Russia", "Russian Standard Time"),
            ("St. Petersburg", "Russia", "Russian Standard Time"),
            ("Minsk", "Belarus", "Belarus Standard Time"),

            // Africa
            ("Cairo", "Egypt", "Egypt Standard Time"),
            ("Lagos", "Nigeria", "W. Central Africa Standard Time"),
            ("Kinshasa", "DR Congo", "W. Central Africa Standard Time"),
            ("Algiers", "Algeria", "W. Central Africa Standard Time"),
            ("Casablanca", "Morocco", "Morocco Standard Time"),
            ("Accra", "Ghana", "Greenwich Standard Time"),
            ("Dakar", "Senegal", "Greenwich Standard Time"),
            ("Nairobi", "Kenya", "E. Africa Standard Time"),
            ("Addis Ababa", "Ethiopia", "E. Africa Standard Time"),
            ("Dar es Salaam", "Tanzania", "E. Africa Standard Time"),
            ("Johannesburg", "South Africa", "South Africa Standard Time"),
            ("Cape Town", "South Africa", "South Africa Standard Time"),
            ("Khartoum", "Sudan", "Sudan Standard Time"),
            ("Windhoek", "Namibia", "Namibia Standard Time"),
            ("Port Louis", "Mauritius", "Mauritius Standard Time"),

            // Middle East and the Caucasus
            ("Dubai", "United Arab Emirates", "Arabian Standard Time"),
            ("Abu Dhabi", "United Arab Emirates", "Arabian Standard Time"),
            ("Muscat", "Oman", "Arabian Standard Time"),
            ("Riyadh", "Saudi Arabia", "Arab Standard Time"),
            ("Doha", "Qatar", "Arab Standard Time"),
            ("Kuwait City", "Kuwait", "Arab Standard Time"),
            ("Jerusalem", "Israel", "Israel Standard Time"),
            ("Tel Aviv", "Israel", "Israel Standard Time"),
            ("Amman", "Jordan", "Jordan Standard Time"),
            ("Beirut", "Lebanon", "Middle East Standard Time"),
            ("Baghdad", "Iraq", "Arabic Standard Time"),
            ("Tehran", "Iran", "Iran Standard Time"),
            ("Baku", "Azerbaijan", "Azerbaijan Standard Time"),
            ("Tbilisi", "Georgia", "Georgian Standard Time"),
            ("Yerevan", "Armenia", "Caucasus Standard Time"),

            // Asia
            ("Kabul", "Afghanistan", "Afghanistan Standard Time"),
            ("Karachi", "Pakistan", "Pakistan Standard Time"),
            ("Islamabad", "Pakistan", "Pakistan Standard Time"),
            ("Tashkent", "Uzbekistan", "West Asia Standard Time"),
            ("Almaty", "Kazakhstan", "Qyzylorda Standard Time"),
            ("Yekaterinburg", "Russia", "Ekaterinburg Standard Time"),
            ("Mumbai", "India", "India Standard Time"),
            ("New Delhi", "India", "India Standard Time"),
            ("Bengaluru", "India", "India Standard Time"),
            ("Chennai", "India", "India Standard Time"),
            ("Kolkata", "India", "India Standard Time"),
            ("Colombo", "Sri Lanka", "Sri Lanka Standard Time"),
            ("Kathmandu", "Nepal", "Nepal Standard Time"),
            ("Dhaka", "Bangladesh", "Bangladesh Standard Time"),
            ("Yangon", "Myanmar", "Myanmar Standard Time"),
            ("Bangkok", "Thailand", "SE Asia Standard Time"),
            ("Jakarta", "Indonesia", "SE Asia Standard Time"),
            ("Ho Chi Minh City", "Vietnam", "SE Asia Standard Time"),
            ("Hanoi", "Vietnam", "SE Asia Standard Time"),
            ("Novosibirsk", "Russia", "N. Central Asia Standard Time"),
            ("Singapore", "Singapore", "Singapore Standard Time"),
            ("Kuala Lumpur", "Malaysia", "Singapore Standard Time"),
            ("Manila", "Philippines", "Singapore Standard Time"),
            ("Beijing", "China", "China Standard Time"),
            ("Shanghai", "China", "China Standard Time"),
            ("Shenzhen", "China", "China Standard Time"),
            ("Hong Kong", "Hong Kong SAR", "China Standard Time"),
            ("Taipei", "Taiwan", "Taipei Standard Time"),
            ("Ulaanbaatar", "Mongolia", "Ulaanbaatar Standard Time"),
            ("Tokyo", "Japan", "Tokyo Standard Time"),
            ("Osaka", "Japan", "Tokyo Standard Time"),
            ("Seoul", "South Korea", "Korea Standard Time"),
            ("Vladivostok", "Russia", "Vladivostok Standard Time"),
            ("Petropavlovsk", "Russia", "Russia Time Zone 11"), // Petropavlovsk-Kamchatsky, UTC+12 all year
            ("Anadyr", "Russia", "Russia Time Zone 11"),

            // Oceania
            ("Sydney", "Australia", "AUS Eastern Standard Time"),
            ("Melbourne", "Australia", "AUS Eastern Standard Time"),
            ("Canberra", "Australia", "AUS Eastern Standard Time"),
            ("Brisbane", "Australia", "E. Australia Standard Time"),
            ("Adelaide", "Australia", "Cen. Australia Standard Time"),
            ("Darwin", "Australia", "AUS Central Standard Time"),
            ("Perth", "Australia", "W. Australia Standard Time"),
            ("Hobart", "Australia", "Tasmania Standard Time"),
            ("Auckland", "New Zealand", "New Zealand Standard Time"),
            ("Wellington", "New Zealand", "New Zealand Standard Time"),
            ("Chatham Islands", "New Zealand", "Chatham Islands Standard Time"),
            ("Port Moresby", "Papua New Guinea", "West Pacific Standard Time"),
            ("Suva", "Fiji", "Fiji Standard Time"),
            ("Apia", "Samoa", "Samoa Standard Time"),
            ("Nuku'alofa", "Tonga", "Tonga Standard Time"),
            ("Kiritimati", "Kiribati", "Line Islands Standard Time"),
            ("Pago Pago", "American Samoa", "UTC-11"),

            // Antarctica
            ("McMurdo Station", "Antarctica", "New Zealand Standard Time"),

            // Not a city, but the reference every world clock wants
            ("UTC", "Coordinated Universal Time", "UTC"),
        };

        // Former, alternative and local names that people still search for. They are matched like the country,
        // so the result keeps the catalog name ("kiev" finds "Kyiv").
        private static readonly Dictionary<string, string> CityAliasMap = new Dictionary<string, string>
        {
            ["Kyiv"] = "Kiev",
            ["Mumbai"] = "Bombay",
            ["Kolkata"] = "Calcutta",
            ["Chennai"] = "Madras",
            ["Bengaluru"] = "Bangalore",
            ["Ho Chi Minh City"] = "Saigon",
            ["Beijing"] = "Peking",
            ["Yangon"] = "Rangoon",
            ["Ulaanbaatar"] = "Ulan Bator",
            ["London"] = "England",
            ["Edinburgh"] = "Scotland",
            ["Petropavlovsk"] = "Kamchatka",
            ["Anadyr"] = "Chukotka",
        };

        private static readonly Dictionary<string, string> CountryAliasMap = new Dictionary<string, string>
        {
            ["United Kingdom"] = "UK Great Britain",
            ["United States"] = "USA US",
            ["United Arab Emirates"] = "UAE",
            ["Turkey"] = "Türkiye",
            ["Netherlands"] = "Holland",
            ["Czechia"] = "Czech Republic",
            ["Myanmar"] = "Burma",
        };

        // Zones Windows keeps only for compatibility ("(UTC+12:00) Petropavlovsk-Kamchatsky - Old" still applies a
        // DST rule Russia dropped in 2011). Search leaves them out; saved settings that use them still resolve.
        // The ids are listed because display names are localized, so the " - Old" check alone misses them.
        private static readonly HashSet<string> ObsoleteZoneIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Kamchatka Standard Time",
            "Mid-Atlantic Standard Time",
        };

        private static readonly IReadOnlyList<CityInfo> Curated =
            Source.Select(s => new CityInfo(s.City, s.Country, s.TimeZoneId)).ToList().AsReadOnly();

        private static readonly Lazy<IReadOnlyList<CityInfo>> AllCities = new Lazy<IReadOnlyList<CityInfo>>(() =>
            Curated.Where(c => TimeZones.TryFind(c.TimeZoneId) != null)
                   .OrderBy(c => c.City, StringComparer.InvariantCultureIgnoreCase)
                   .ToList()
                   .AsReadOnly());

        private static readonly Lazy<IReadOnlyList<CityKey>> CityKeys = new Lazy<IReadOnlyList<CityKey>>(() =>
        {
            var prominence = Curated.Select((city, index) => (city, index)).ToDictionary(x => x.city, x => x.index);
            return AllCities.Value.Select(c => new CityKey(c, prominence[c])).ToList().AsReadOnly();
        });

        private static readonly Lazy<IReadOnlyList<ZoneKey>> ZoneKeys = new Lazy<IReadOnlyList<ZoneKey>>(() =>
            TimeZoneInfo.GetSystemTimeZones().Where(z => !IsObsolete(z)).Select(z => new ZoneKey(z)).ToList().AsReadOnly());

        /// <summary>Catalog cities whose zone exists on this machine, sorted by city name.</summary>
        public static IReadOnlyList<CityInfo> All => AllCities.Value;

        /// <summary>Every curated entry in source order, including any whose zone is missing here (for self tests).</summary>
        internal static IReadOnlyList<CityInfo> CuratedEntries => Curated;

        /// <summary>Alternative names by catalog city (for self tests).</summary>
        internal static IReadOnlyDictionary<string, string> CityAliases => CityAliasMap;

        /// <summary>Alternative names by catalog country (for self tests).</summary>
        internal static IReadOnlyDictionary<string, string> CountryAliases => CountryAliasMap;

        /// <summary>True for a compatibility-only Windows zone that search should not offer.</summary>
        internal static bool IsObsolete(TimeZoneInfo zone) =>
            zone != null &&
            (ObsoleteZoneIds.Contains(zone.Id) ||
             (zone.DisplayName ?? "").TrimEnd().EndsWith(" - Old", StringComparison.OrdinalIgnoreCase));

        /// <summary>The most prominent catalog city in <paramref name="timeZoneId"/>, or null.</summary>
        public static CityInfo FindByTimeZone(string timeZoneId)
        {
            if (string.IsNullOrWhiteSpace(timeZoneId))
            {
                return null;
            }

            string id = timeZoneId.Trim();
            CityInfo city = Curated.FirstOrDefault(c => string.Equals(c.TimeZoneId, id, StringComparison.OrdinalIgnoreCase));
            return city != null && TimeZones.TryFind(city.TimeZoneId) != null ? city : null;
        }

        /// <summary>
        /// Searches cities and system time zones, case- and diacritic-insensitively. An empty query returns every
        /// catalog city. Otherwise cities come first (prefix matches before substring matches), then raw time
        /// zones except obsolete ones (<see cref="IsObsolete"/>); at most <paramref name="max"/> results (no limit if
        /// &lt;= 0). Names match old spellings ("kiev", "bombay") and offsets match as the board and the UI print
        /// them ("+5:30", "-3", "utc+5", "utc+05:30"). Never throws.
        /// </summary>
        public static IReadOnlyList<ZoneSearchResult> Search(string query, int max = 60)
        {
            try
            {
                string q = Fold(query);
                if (q.Length == 0)
                {
                    return All.Select(CityResult).ToList().AsReadOnly();
                }

                // Within a tier, name matches stay alphabetical; country/zone matches ("japan", "eastern") list the
                // most prominent city first, i.e. in source order.
                var cities = CityKeys.Value
                    .Select(key => (Key: key, Rank: key.Rank(q)))
                    .Where(m => m.Rank >= 0)
                    .OrderBy(m => m.Rank)
                    .ThenBy(m => CityKey.IsNameRank(m.Rank) ? 0 : m.Key.Prominence)
                    .Select(m => CityResult(m.Key.City));

                var zones = ZoneKeys.Value
                    .Select(key => (Key: key, Rank: key.Rank(q)))
                    .Where(m => m.Rank >= 0)
                    .OrderBy(m => m.Rank) // stable: ties stay in system order (by offset)
                    .Select(m => ZoneResult(m.Key.Zone));

                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var results = cities.Concat(zones)
                    .Where(r => seen.Add($"{r.IsCity}|{r.TimeZoneId}|{r.Title}"));

                return (max > 0 ? results.Take(max) : results).ToList().AsReadOnly();
            }
            catch (Exception ex)
            {
                AppLog.Error($"City search failed for \"{query}\".", ex);
                return Array.Empty<ZoneSearchResult>();
            }
        }

        /// <summary>
        /// A short label (at most <see cref="ZoneEntry.MaxLabelLength"/> characters) for a raw system zone, derived
        /// from its display name: "(UTC+09:00) Osaka, Sapporo, Tokyo" becomes "Osaka".
        /// </summary>
        internal static string SuggestLabel(string displayName, string standardName, string id)
        {
            const int max = ZoneEntry.MaxLabelLength;
            id = (id ?? "").Trim();

            // "UTC", "UTC-11", "UTC+12": the id itself is the clearest label.
            if (id.StartsWith("UTC", StringComparison.OrdinalIgnoreCase) && id.Length <= max)
            {
                return id;
            }

            // First place in the list, without "(Rangoon)"-style notes, " - Old" suffixes or a "City of" prefix.
            string place = StripOffsetPrefix(displayName ?? "").Split(',')[0];
            place = RemoveParentheticals(place);
            int dash = place.IndexOf(" - ", StringComparison.Ordinal);
            if (dash > 0)
            {
                place = place.Substring(0, dash);
            }

            place = CollapseWhitespace(place);
            if (place.StartsWith("City of ", StringComparison.OrdinalIgnoreCase))
            {
                place = place.Substring("City of ".Length);
            }

            if (place.Length > 0 && place.Length <= max)
            {
                return place;
            }

            // Too long ("Sri Jayawardenepura"): the standard name often reads better ("Sri Lanka").
            string standard = CollapseWhitespace(RemoveSuffix(RemoveSuffix(standardName ?? "", " Standard Time"), " Time"));
            if (standard.Length > 0 && standard.Length <= max)
            {
                return standard;
            }

            string fallback = place.Length > 0 ? place : id;
            if (fallback.Length <= max)
            {
                return fallback;
            }

            // Cut at a word boundary when possible ("West Central Africa" -> "West Central").
            int space = fallback.LastIndexOf(' ', max);
            return (space > 0 ? fallback.Substring(0, space) : fallback.Substring(0, max)).TrimEnd();
        }

        /// <summary>
        /// Search key: diacritics removed, lower-case, '.' and apostrophes dropped, other punctuation and whitespace
        /// collapsed to single spaces ("St. John's" -> "st johns", "São Paulo" -> "sao paulo"). Keeps '+', '-', ':'
        /// (and reads the typographic minus as '-') so offsets stay searchable in both the padded form of display
        /// names and the UI ("utc+05:30", "UTC−03:00" -> "utc-03:00") and the board's compact form ("+5:30", "-3").
        /// </summary>
        internal static string Fold(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "";
            }

            string decomposed;
            try
            {
                decomposed = text.Normalize(NormalizationForm.FormD);
            }
            catch (ArgumentException)
            {
                decomposed = text; // malformed UTF-16 (lone surrogate): fold what we can
            }

            var sb = new StringBuilder(decomposed.Length);
            bool pendingSpace = false;
            foreach (char raw in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(raw) == UnicodeCategory.NonSpacingMark ||
                    raw == '.' || raw == '\'' || raw == '\u2019')
                {
                    continue;
                }

                char c = raw == '\u2212' ? '-' : char.ToLowerInvariant(raw); // typographic minus, as in "UTC−03:00"
                if (!char.IsLetterOrDigit(c) && c != '+' && c != '-' && c != ':')
                {
                    pendingSpace = true;
                    continue;
                }

                if (pendingSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                }

                pendingSpace = false;
                sb.Append(FoldLetter(c));
            }

            return sb.ToString();
        }

        // Letters that do not decompose into base letter + mark.
        private static string FoldLetter(char c)
        {
            switch (c)
            {
                case 'ø': return "o";
                case 'æ': return "ae";
                case 'œ': return "oe";
                case 'ß': return "ss";
                case 'ł': return "l";
                case 'đ':
                case 'ð': return "d";
                case 'þ': return "th";
                case 'ı': return "i";
                default: return c.ToString();
            }
        }

        private static ZoneSearchResult CityResult(CityInfo city) =>
            new ZoneSearchResult(city.City, city.Country, city.TimeZoneId, city.City, isCity: true);

        private static ZoneSearchResult ZoneResult(TimeZoneInfo zone) =>
            new ZoneSearchResult(zone.DisplayName, zone.StandardName, zone.Id,
                                 SuggestLabel(zone.DisplayName, zone.StandardName, zone.Id), isCity: false);

        /// <summary>
        /// The zone's standard offset and, while daylight time is in effect, its current one, each in the board's
        /// compact form and the UI's padded form, bare and with "utc": "+5:30 utc+5:30 +05:30 utc+05:30".
        /// </summary>
        private static string OffsetTerms(TimeZoneInfo zone)
        {
            TimeSpan[] offsets = { zone.BaseUtcOffset, zone.GetUtcOffset(DateTime.UtcNow) };
            return string.Join(" ", offsets.Distinct().Select(offset =>
            {
                string compact = TimeZones.FormatOffset(offset);                     // "+5:30", "-3", "0"
                string padded = TimeZones.FormatUtcOffsetLong(offset).Substring(3); // "+05:30", "−03:00", "" for zero
                return $"{compact} utc{compact} {padded} utc{padded}";
            }));
        }

        private static string AliasOf(Dictionary<string, string> aliases, string name) =>
            aliases.TryGetValue(name, out string alias) ? alias : "";

        /// <summary>True for queries that name an offset ("+9", "-3:30", "utc+5"); see <see cref="CityKey.Rank"/>.</summary>
        private static bool HasDigit(string text) => text.Any(char.IsDigit);

        /// <summary>"(UTC+09:00) Osaka, Sapporo, Tokyo" -> "Osaka, Sapporo, Tokyo".</summary>
        private static string StripOffsetPrefix(string displayName)
        {
            string text = displayName.Trim();
            int close = text.IndexOf(')');
            return text.StartsWith("(", StringComparison.Ordinal) && close > 0 ? text.Substring(close + 1).Trim() : text;
        }

        private static string RemoveParentheticals(string text)
        {
            var sb = new StringBuilder(text.Length);
            int depth = 0;
            foreach (char c in text)
            {
                if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth = Math.Max(0, depth - 1);
                }
                else if (depth == 0)
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        private static string RemoveSuffix(string text, string suffix) =>
            text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? text.Substring(0, text.Length - suffix.Length) : text;

        private static string CollapseWhitespace(string text) =>
            string.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));

        /// <summary>True if <paramref name="q"/> starts <paramref name="text"/> or one of its words.</summary>
        private static bool StartsWord(string text, string q) =>
            text.StartsWith(q, StringComparison.Ordinal) || text.IndexOf(" " + q, StringComparison.Ordinal) >= 0;

        /// <summary>Pre-folded search fields for a catalog city.</summary>
        private sealed class CityKey
        {
            private readonly string _city;
            private readonly string _country; // country + alternative names of the city and the country
            private readonly string _zone;    // time zone id + the place names of its display name
            private readonly string _offsets; // "+5:30 utc+5:30 +05:30 utc+05:30"

            public CityKey(CityInfo city, int prominence)
            {
                City = city;
                Prominence = prominence;
                _city = Fold(city.City);
                _country = Fold(city.Country + " " + AliasOf(CountryAliasMap, city.Country) + " " + AliasOf(CityAliasMap, city.City));
                TimeZoneInfo zone = TimeZones.TryFind(city.TimeZoneId);
                _zone = Fold(city.TimeZoneId + " " + StripOffsetPrefix(zone?.DisplayName ?? ""));
                _offsets = zone != null ? Fold(OffsetTerms(zone)) : "";
            }

            public CityInfo City { get; }

            /// <summary>Position in the source list; lower = more prominent.</summary>
            public int Prominence { get; }

            /// <summary>
            /// Lower is better; -1 = no match. Every prefix tier ranks above every substring tier. Offsets count as
            /// zone matches, and only for queries with a digit: otherwise "u", "ut" or "utc" would match every city.
            /// </summary>
            public int Rank(string q)
            {
                bool offsetQuery = HasDigit(q);
                if (_city == q) return 0;
                if (_city.StartsWith(q, StringComparison.Ordinal)) return 1;
                if (StartsWord(_city, q)) return 2;
                if (StartsWord(_country, q)) return 3;
                if (StartsWord(_zone, q) || offsetQuery && StartsWord(_offsets, q)) return 4;
                if (_city.Contains(q)) return 5;
                if (_country.Contains(q) || _zone.Contains(q) || offsetQuery && _offsets.Contains(q)) return 6;
                return -1;
            }

            /// <summary>True for tiers that matched the city name itself (as opposed to its country or zone).</summary>
            public static bool IsNameRank(int rank) => rank <= 2 || rank == 5;
        }

        /// <summary>Pre-folded search fields for a system time zone.</summary>
        private sealed class ZoneKey
        {
            private readonly string _text; // id, display name (with its UTC offset), standard name and offset terms

            public ZoneKey(TimeZoneInfo zone)
            {
                Zone = zone;
                _text = Fold(zone.Id + " " + zone.DisplayName + " " + zone.StandardName + " " + OffsetTerms(zone));
            }

            public TimeZoneInfo Zone { get; }

            public int Rank(string q) => StartsWord(_text, q) ? 0 : _text.Contains(q) ? 1 : -1;
        }
    }
}
