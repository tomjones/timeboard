using System;
using Timeboard.Core;

namespace Timeboard.Board
{
    /// <summary>The character sets printed on the flap drums, in the order a real unit cycles through them.</summary>
    public static class Drums
    {
        public const string Alpha = " ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.,:-+/'&";
        public const string Digits = "0123456789";

        public static string For(DrumKind kind) => kind == DrumKind.Digits ? Digits : Alpha;
    }

    /// <summary>
    /// The state machine of one split-flap unit. Pure logic with no WPF dependency: time is a monotonic
    /// clock value in seconds supplied by the caller.
    /// </summary>
    /// <remarks>
    /// A unit only ever turns forwards. With realistic flips it steps through its drum one character per
    /// flip (wrapping around the end); characters that are not on the drum are reached in a single flip.
    /// Retargeting while flipping lets the current flip finish and continues from there.
    /// </remarks>
    public sealed class FlapCell
    {
        private readonly string _drum;
        private double _flipStart;   // clock time the current flip started (valid while flipping)
        private double _startAt;     // clock time the next flip may start (valid while waiting)

        public FlapCell(DrumKind drum, char initial = ' ')
        {
            Drum = drum;
            _drum = Drums.For(drum);
            Current = initial;
            Target = initial;
        }

        public DrumKind Drum { get; }

        /// <summary>Character fully displayed when idle; while flipping, the character being flipped away from.</summary>
        public char Current { get; private set; }

        public char Target { get; private set; }

        /// <summary>Flipping, or waiting on a start delay before flipping.</summary>
        public bool IsAnimating { get; private set; }

        /// <summary>A flip is in progress right now.</summary>
        public bool IsFlipping { get; private set; }

        public char FlipFrom => Current;

        public char FlipTo { get; private set; }

        /// <summary>Linear progress of the current flip, 0..1.</summary>
        public double FlipProgress { get; private set; }

        public void SetTarget(char target, double now, double startDelay = 0)
        {
            if (target == Target)
                return;

            Target = target;
            if (IsFlipping)
                return; // the running flip finishes first; Update then heads for the new target

            if (target == Current)
            {
                IsAnimating = false; // e.g. retargeted back to what is shown while waiting on a delay
                return;
            }

            // Respect both an already scheduled start (e.g. the start-up cascade) and the new delay.
            double startAt = now + Math.Max(0, startDelay);
            _startAt = IsAnimating ? Math.Max(_startAt, startAt) : startAt;
            IsAnimating = true;
        }

        public void Snap(char c)
        {
            Current = c;
            Target = c;
            FlipTo = c;
            FlipProgress = 0;
            IsFlipping = false;
            IsAnimating = false;
        }

        /// <summary>Advances the unit to clock time <paramref name="now"/>.</summary>
        /// <returns>True if what the unit shows changed (a flip started, progressed or finished).</returns>
        public bool Update(double now, double flipDuration, bool realistic)
        {
            if (!IsAnimating)
                return false;

            if (!IsFlipping)
            {
                if (now < _startAt)
                    return false;
                if (Current == Target)
                {
                    IsAnimating = false;
                    return false;
                }
                // Catch up on at most one flip's worth of time so a late first frame doesn't skip flips.
                BeginFlip(Math.Max(_startAt, now - flipDuration), realistic);
            }

            double duration = Math.Max(flipDuration, 1e-6);
            while (true)
            {
                double progress = (now - _flipStart) / duration;
                if (progress < 1)
                {
                    FlipProgress = Math.Max(0, progress);
                    return true;
                }

                // Flip finished: the new character is fully shown.
                Current = FlipTo;
                IsFlipping = false;
                FlipProgress = 0;
                if (Current == Target)
                {
                    IsAnimating = false;
                    return true;
                }

                // Chain the next flip seamlessly, but never fall more than one flip behind the clock
                // (after a stall the sequence resumes smoothly instead of fast-forwarding).
                BeginFlip(Math.Max(_flipStart + duration, now - duration), realistic);
            }
        }

        /// <summary>
        /// The next character to flip to on the way from <paramref name="from"/> to <paramref name="to"/>:
        /// the drum successor when <paramref name="realistic"/> and both characters are on the drum, else <paramref name="to"/>.
        /// </summary>
        public static char NextStep(DrumKind drum, char from, char to, bool realistic)
        {
            if (from == to || !realistic)
                return to;
            string chars = Drums.For(drum);
            int i = chars.IndexOf(from);
            if (i < 0 || chars.IndexOf(to) < 0)
                return to;
            return chars[(i + 1) % chars.Length];
        }

        /// <summary>
        /// The character a unit shows just before <paramref name="c"/> when stepping through its drum
        /// (its drum predecessor), or a blank for characters that are not on the drum.
        /// </summary>
        public static char PreviousStep(DrumKind drum, char c)
        {
            string chars = Drums.For(drum);
            int i = chars.IndexOf(c);
            return i < 0 ? ' ' : chars[(i + chars.Length - 1) % chars.Length];
        }

        private void BeginFlip(double start, bool realistic)
        {
            FlipTo = NextStep(Drum, Current, Target, realistic);
            _flipStart = start;
            FlipProgress = 0;
            IsFlipping = true;
        }
    }
}
