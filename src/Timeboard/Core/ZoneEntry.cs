using System;
using System.Runtime.Serialization;
using System.Text;

namespace Timeboard.Core
{
    /// <summary>One row of the board: a user-chosen label and the Windows time zone it shows.</summary>
    [DataContract]
    public sealed class ZoneEntry
    {
        public const int MaxLabelLength = 16;

        public ZoneEntry()
        {
        }

        public ZoneEntry(string label, string timeZoneId)
        {
            Label = label;
            TimeZoneId = timeZoneId;
        }

        /// <summary>User label, e.g. "Tokyo". The board shows it upper-cased.</summary>
        [DataMember(Order = 1)]
        public string Label { get; set; }

        /// <summary>Windows time zone id, e.g. "Tokyo Standard Time".</summary>
        [DataMember(Order = 2)]
        public string TimeZoneId { get; set; }

        public ZoneEntry Clone() => new ZoneEntry(Label, TimeZoneId);

        public override string ToString() => $"{Label} ({TimeZoneId})";

        /// <summary>
        /// Limits user text (a label) to
        /// <paramref name="maxLength"/> UTF-16 units: composes it to NFC, drops unpaired surrogates, trims, and cuts
        /// without splitting a surrogate pair, then trims again. Null becomes "". Use this for every such limit so
        /// an invalid lone surrogate never reaches settings.json.
        /// </summary>
        public static string CutLabel(string text, int maxLength = MaxLabelLength)
        {
            if (string.IsNullOrEmpty(text) || maxLength <= 0)
            {
                return "";
            }

            string clean = RemoveLoneSurrogates(text);
            try
            {
                clean = clean.Normalize(NormalizationForm.FormC);
            }
            catch (ArgumentException)
            {
                // Not expected once lone surrogates are gone; keep the text as typed.
            }

            clean = clean.Trim();
            if (clean.Length > maxLength)
            {
                // Never keep the high half of a pair (an emoji or CJK Ext-B character) whose low half is cut off.
                clean = clean.Substring(0, char.IsHighSurrogate(clean[maxLength - 1]) ? maxLength - 1 : maxLength);
            }

            return clean.TrimEnd();
        }

        private static string RemoveLoneSurrogates(string text)
        {
            StringBuilder sb = null;
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsSurrogatePair(text, i))
                {
                    sb?.Append(text, i, 2);
                    i++;
                }
                else if (char.IsSurrogate(text[i]))
                {
                    sb ??= new StringBuilder(text, 0, i, text.Length);
                }
                else
                {
                    sb?.Append(text[i]);
                }
            }

            return sb?.ToString() ?? text;
        }
    }
}
