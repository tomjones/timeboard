using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Timeboard.Core;

namespace Timeboard.Board
{
    /// <summary>
    /// The split-flap world clock: one row per time zone, each character on its own animated flap.
    /// Paints its whole render area (background included), so hosts only need to size it.
    /// </summary>
    /// <remarks>
    /// Visual tree: a background visual, then a container (moved by the burn-in pixel shift) holding the
    /// captions, the colons and one <see cref="DrawingVisual"/> per flap. Only flaps whose appearance changes are re-rendered; <see cref="CompositionTarget.Rendering"/>
    /// is subscribed only while a flap animates, and the clock ticks once per second, just after the boundary.
    /// </remarks>
    public sealed class SplitFlapBoard : FrameworkElement
    {
        private const int PreviewMaxRows = 4;
        private const double TickLatency = 0.012;          // seconds after the second boundary to tick
        private const double RowRipple = 0.03;             // seconds between rows when the time changes
        private const double PixelShiftStep = 3;           // DIPs; a 5 × 5 pattern spans ±6 DIPs

        private readonly VisualCollection _visuals;
        private readonly DrawingVisual _background = new DrawingVisual();
        private readonly ContainerVisual _content = new ContainerVisual();
        private readonly DrawingVisual _captions = new DrawingVisual();
        private readonly DrawingVisual _colons = new DrawingVisual();
        private readonly TranslateTransform _shift = new TranslateTransform();
        private readonly DispatcherTimer _tickTimer;
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private TimeboardSettings _settings;
        private TimeboardSettings _display;                // what is laid out: _settings, or its compact preview form
        private BoardLayout _layout;
        private BoardPalette _palette;
        private BoardGeometry _geometry;
        private FlapRenderer _renderer;
        private List<Flap> _flaps = new List<Flap>();
        private IReadOnlyList<BoardRow> _rows;             // rows currently shown (their day/night and local state pick the ink)
        private Func<DateTime> _utcClock = () => DateTime.UtcNow;
        private bool _isPreview;
        private int _maxRows;
        private int _cityPadding;                          // blank cells added to the city column to span the width
        private int? _fixedCityPadding;

        private bool _running;
        private bool _suspended;                           // running, but paused while unloaded
        private bool _renderingHooked;
        private long _lastMinute = long.MinValue;          // minute of the last theme/pixel-shift check
        private DateTime? _snapUtc;                        // set while showing a SnapToTime snapshot
        private double? _snapFlip;

        public SplitFlapBoard()
        {
            _content.Transform = _shift;
            _content.Children.Add(_captions);
            _content.Children.Add(_colons);
            _visuals = new VisualCollection(this) { _background, _content };

            _tickTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
            _tickTimer.Tick += OnTick;

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;

            Apply(TimeboardSettings.CreateDefault());
        }

        /// <summary>
        /// Compact mode for the Windows preview monitor: only the city and time columns of at most 4 rows (so the
        /// thumbnail stays legible), no captions, no pixel shift, no start cascade.
        /// </summary>
        public bool IsPreview
        {
            get => _isPreview;
            set
            {
                if (_isPreview == value)
                    return;
                _isPreview = value;
                BuildDisplayLayout();
                UpdatePixelShift();
                Rebuild();
            }
        }

        /// <summary>Maximum number of rows shown; 0 = all rows.</summary>
        public int MaxRows
        {
            get => _maxRows;
            set
            {
                value = Math.Max(0, value);
                if (_maxRows == value)
                    return;
                _maxRows = value;
                Rebuild();
            }
        }

        /// <summary>
        /// Blank cells added to the city column so the board spans a wide screen (when the settings ask for
        /// that). Null, the default, means as many as fit this element; a host that draws the board smaller than
        /// the screen it stands for (the settings preview) sets the number that screen would get.
        /// </summary>
        public int? CityPadding
        {
            get => _fixedCityPadding;
            set
            {
                if (_fixedCityPadding == value)
                    return;
                _fixedCityPadding = value;
                Rebuild();
            }
        }

        /// <summary>The wall clock (UTC). Defaults to <see cref="DateTime.UtcNow"/>.</summary>
        public Func<DateTime> UtcClock
        {
            get => _utcClock;
            set => _utcClock = value ?? (() => DateTime.UtcNow);
        }

        /// <summary>A copy of the settings currently shown.</summary>
        public TimeboardSettings Settings => _settings.Clone();

        /// <summary>The palette currently in use.</summary>
        public BoardPalette Palette => _palette;

        // Lifecycle state, read by /selftest.
        internal bool IsRenderingHooked => _renderingHooked;
        internal bool IsTickScheduled => _tickTimer.IsEnabled;
        internal int FlapVisualCount => _content.Children.Count - 2; // minus the captions and the colons

        /// <summary>The characters row <paramref name="row"/>'s flaps show right now, left to right (/selftest).</summary>
        internal string ShownText(int row) => new string(_flaps.Where(f => f.Row == row).Select(f => f.Cell.Current).ToArray());

        protected override int VisualChildrenCount => _visuals.Count;

        protected override Visual GetVisualChild(int index) => _visuals[index];

        /// <summary>
        /// Shows <paramref name="settings"/> (cloned). Flaps whose place on the board survives keep their
        /// characters, so a running board flips to the new content instead of starting over.
        /// </summary>
        public void Apply(TimeboardSettings settings)
        {
            if (settings == null)
                throw new ArgumentNullException(nameof(settings));

            _settings = settings.Clone();
            _settings.Normalize();
            BuildDisplayLayout();
            SetPalette(BoardPalette.Resolve(_settings.Theme, CurrentLocalTime()));
            UpdatePixelShift();
            Rebuild();
        }

        /// <summary>Starts the clock. The first display cascades from blank flaps to the current time.</summary>
        public void Start()
        {
            if (_running)
                return;
            _running = true;
            _suspended = false;
            _snapUtc = null;
            _snapFlip = null;

            double now = Now;
            var utc = UtcNow();
            var rows = BuildRows(utc);
            foreach (var flap in _flaps)
            {
                flap.Cell.Snap(' ');
                flap.Cell.SetTarget(CharAt(rows, flap), now, _isPreview ? 0 : CascadeDelay(flap));
            }
            _rows = rows;
            _lastMinute = long.MinValue; // re-resolve the theme and pixel shift now
            CheckMinute(utc);
            RepaintAll();
            HookRenderingIfAnimating();
            ScheduleTick(utc);
        }

        /// <summary>Stops the clock and animations; animating flaps settle on their targets. Safe to call repeatedly.</summary>
        public void Stop()
        {
            _running = false;
            _suspended = false;
            _tickTimer.Stop();
            UnhookRendering();
            foreach (var flap in _flaps)
            {
                if (flap.Cell.IsAnimating)
                {
                    flap.Cell.Snap(flap.Cell.Target);
                    Repaint(flap);
                }
            }
        }

        /// <summary>
        /// Shows <paramref name="utc"/> settled, synchronously and without timers (offscreen rendering).
        /// Kind Unspecified is treated as UTC; Local is converted. With <paramref name="flipProgress"/>, every
        /// non-blank flap is drawn mid-flip from its drum predecessor to its character at that progress.
        /// </summary>
        public void SnapToTime(DateTime utc, double? flipProgress = null)
        {
            Stop();
            _snapUtc = AsUtc(utc);
            _snapFlip = flipProgress.HasValue ? BoardPalette.Clamp01(flipProgress.Value) : (double?)null;
            ApplySnapshot();
            UpdatePixelShift();
            RepaintAll();
        }

        protected override Size MeasureOverride(Size availableSize) => new Size(
            double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? 0 : availableSize.Height);

        protected override Size ArrangeOverride(Size finalSize) => finalSize;

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            Relayout();
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            UpdatePixelShift(); // re-snap the shift to the new pixel grid
            Relayout();
        }

        private double Now => _clock.Elapsed.TotalSeconds;

        private double FlipDuration
        {
            get
            {
                switch (_settings.FlipSpeed)
                {
                    case FlipSpeed.Slow: return 0.14;
                    case FlipSpeed.Fast: return 0.05;
                    default: return 0.085;
                }
            }
        }

        private int RowCount
        {
            get
            {
                int rows = BoardModel.EffectiveZones(_display).Count;
                if (_maxRows > 0)
                    rows = Math.Min(rows, _maxRows);
                if (_isPreview)
                    rows = Math.Min(rows, PreviewMaxRows);
                return rows;
            }
        }

        private DateTime UtcNow() => AsUtc(_utcClock());

        private DateTime CurrentLocalTime() => (_snapUtc ?? UtcNow()).ToLocalTime();

        /// <summary>Kind Unspecified is taken as UTC; Local is converted.</summary>
        private static DateTime AsUtc(DateTime time) =>
            time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc);

        // ---- Structure ---------------------------------------------------------------------------------

        private void BuildDisplayLayout()
        {
            _display = _isPreview ? CompactForPreview(_settings) : _settings;
            _layout = BoardModel.BuildLayout(_display, _cityPadding);
        }

        /// <summary>
        /// The preview monitor is only about 152 × 112 px: a full-width board would shrink every flap to a few
        /// pixels, so the preview shows just the city and time of the first rows, with the city column sized
        /// for those rows.
        /// </summary>
        private static TimeboardSettings CompactForPreview(TimeboardSettings settings)
        {
            var compact = settings.Clone();
            compact.Zones = BoardModel.EffectiveZones(settings).Take(PreviewMaxRows).Select(z => z.Clone()).ToList();
            compact.ShowSeconds = false;
            compact.ShowDay = false;
            compact.ShowDate = false;
            compact.Offset = OffsetDisplay.None;
            if (compact.DayNight == DayNightMode.Icon)
                compact.DayNight = DayNightMode.Off; // night rows still dim in the preview; the icon flap has no room
            return compact;
        }

        /// <summary>
        /// Re-creates the flap list for the current layout and row count. A flap at the same row, column kind
        /// and index survives (with its character and any running animation); new flaps start blank.
        /// </summary>
        private void Rebuild()
        {
            UpdateCityPadding();
            RebuildFlaps();
            Relayout();
        }

        /// <summary>
        /// Re-reads how many blank cells the city column gets for the current size and settings; true if the
        /// number, and with it the layout, changed.
        /// </summary>
        private bool UpdateCityPadding()
        {
            int padding = 0;
            if (_settings.FillWidth && _fixedCityPadding.HasValue)
            {
                padding = Math.Max(0, _fixedCityPadding.Value);
            }
            else if (_settings.FillWidth && !_isPreview)
            {
                double dpiScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
                padding = BoardGeometry.SpareCells(BoardModel.BuildLayout(_display), RowCount, RenderSize, false, dpiScale);
            }

            if (padding == _cityPadding)
                return false;
            _cityPadding = padding;
            _layout = BoardModel.BuildLayout(_display, padding);
            return true;
        }

        private void RebuildFlaps()
        {
            var previous = new Dictionary<(int, ColumnKind, int), Flap>();
            foreach (var flap in _flaps)
                previous[(flap.Row, flap.Kind, flap.Index)] = flap;

            var flaps = new List<Flap>();
            int rowCount = RowCount;
            for (int r = 0; r < rowCount; r++)
            {
                int rowCell = 0;
                for (int c = 0; c < _layout.Columns.Count; c++)
                {
                    var column = _layout.Columns[c];
                    for (int i = 0; i < column.Cells; i++, rowCell++)
                    {
                        if (!previous.TryGetValue((r, column.Kind, i), out var flap) || flap.Cell.Drum != column.Drum)
                            flap = new Flap(new FlapCell(column.Drum, flap?.Cell.Current ?? ' '));
                        flap.Row = r;
                        flap.Column = c;
                        flap.Index = i;
                        flap.Kind = column.Kind;
                        flap.RowCell = rowCell;
                        flaps.Add(flap);
                    }
                }
            }
            _flaps = flaps;

            _content.Children.Clear();
            _content.Children.Add(_captions);
            _content.Children.Add(_colons);
            foreach (var flap in _flaps)
                _content.Children.Add(flap.Visual);

            if (_running && !_suspended)
                SyncToClock(UtcNow(), ripple: !_isPreview, repaint: false);
            else if (_snapUtc.HasValue)
                ApplySnapshot();
        }

        /// <summary>Recomputes the geometry for the current size and DPI and repaints everything.</summary>
        private void Relayout()
        {
            if (UpdateCityPadding())
                RebuildFlaps(); // the size changed how many cells fit across

            double dpiScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            _geometry = BoardGeometry.Compute(_layout, RowCount, RenderSize, _isPreview, dpiScale);
            _renderer = _geometry.IsEmpty ? null : new FlapRenderer(_geometry, _palette, BoardFonts.For(_settings.Font));

            if (!_geometry.IsEmpty)
            {
                var slots = _geometry.Cells;
                for (int k = 0; k < _flaps.Count && k < slots.Count; k++)
                    _flaps[k].Visual.Offset = (Vector)slots[k].Bounds.TopLeft;
            }
            RepaintAll();
        }

        // ---- Clock -------------------------------------------------------------------------------------

        private void OnTick(object sender, EventArgs e)
        {
            if (!_running || _suspended)
                return;
            var utc = UtcNow();
            SyncToClock(utc, ripple: !_isPreview, repaint: true);
            ScheduleTick(utc);
        }

        /// <summary>Arms the timer for just after the next whole second.</summary>
        private void ScheduleTick(DateTime utc)
        {
            long ticksIntoSecond = utc.Ticks % TimeSpan.TicksPerSecond;
            var delay = TimeSpan.FromTicks(TimeSpan.TicksPerSecond - ticksIntoSecond) + TimeSpan.FromSeconds(TickLatency);
            _tickTimer.Stop();
            _tickTimer.Interval = delay;
            _tickTimer.Start();
        }

        /// <summary>
        /// Points every flap at the text for <paramref name="utc"/>; changed flaps start flipping. With
        /// <paramref name="repaint"/>, also repaints when the theme or a row's ink (day/night, local) changed.
        /// </summary>
        private void SyncToClock(DateTime utc, bool ripple, bool repaint)
        {
            bool themeChanged = CheckMinute(utc);

            double now = Now;
            var rows = BuildRows(utc);
            foreach (var flap in _flaps)
            {
                char target = CharAt(rows, flap);
                if (flap.Cell.Target != target)
                    flap.Cell.SetTarget(target, now, ripple ? RowRipple * flap.Row : 0);
            }

            bool inkChanged = InkDiffers(_rows, rows);
            _rows = rows;
            if (repaint && (themeChanged || inkChanged))
                RepaintAll();
            HookRenderingIfAnimating();
        }

        /// <summary>Once a minute: advances the pixel shift and re-resolves System/Auto themes.</summary>
        /// <returns>True if the palette changed (everything needs repainting).</returns>
        private bool CheckMinute(DateTime utc)
        {
            long minute = utc.Ticks / TimeSpan.TicksPerMinute;
            if (minute == _lastMinute)
                return false;
            _lastMinute = minute;

            UpdatePixelShift();
            return SetPalette(BoardPalette.Resolve(_settings.Theme, utc.ToLocalTime()));
        }

        /// <summary>Switches to <paramref name="palette"/>; returns true if it differs from the current one.</summary>
        private bool SetPalette(BoardPalette palette)
        {
            if (palette == _palette)
                return false;
            _palette = palette;
            _renderer = _geometry == null || _geometry.IsEmpty ? null : new FlapRenderer(_geometry, _palette, BoardFonts.For(_settings.Font));
            return true;
        }

        /// <summary>
        /// Burn-in protection: every minute the board moves one step along a serpentine path through a
        /// 5 × 5 grid of offsets (±6 DIPs), and back again, so it never jumps further than one step.
        /// </summary>
        private void UpdatePixelShift()
        {
            bool enabled = _settings != null && _settings.PixelShift && !_isPreview && !_snapUtc.HasValue;
            double x = 0, y = 0;
            if (enabled)
            {
                long minute = UtcNow().Ticks / TimeSpan.TicksPerMinute;
                int step = (int)(minute % 48);
                if (step >= 25)
                    step = 48 - step;        // walk back along the path: 0..24..1
                int row = step / 5;
                int col = row % 2 == 0 ? step % 5 : 4 - step % 5;
                x = (col - 2) * PixelShiftStep;
                y = (row - 2) * PixelShiftStep;
            }

            double pixel = 1 / VisualTreeHelper.GetDpi(this).DpiScaleX;
            _shift.X = Math.Round(x / pixel) * pixel;
            _shift.Y = Math.Round(y / pixel) * pixel;
        }

        // ---- Animation ---------------------------------------------------------------------------------

        private void HookRenderingIfAnimating()
        {
            if (_renderingHooked || !_running || _suspended)
                return;
            foreach (var flap in _flaps)
            {
                if (flap.Cell.IsAnimating)
                {
                    CompositionTarget.Rendering += OnRendering;
                    _renderingHooked = true;
                    return;
                }
            }
        }

        private void UnhookRendering()
        {
            if (!_renderingHooked)
                return;
            CompositionTarget.Rendering -= OnRendering;
            _renderingHooked = false;
        }

        private void OnRendering(object sender, EventArgs e)
        {
            double now = Now;
            double duration = FlipDuration;
            bool realistic = _settings.RealisticFlips;
            bool animating = false;
            foreach (var flap in _flaps)
            {
                var cell = flap.Cell;
                if (!cell.IsAnimating)
                    continue;
                if (cell.Update(now, duration, realistic))
                    Repaint(flap);
                animating |= cell.IsAnimating;
            }
            if (!animating)
                UnhookRendering();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!_suspended)
                return;
            _suspended = false;
            var utc = UtcNow();
            SyncToClock(utc, ripple: false, repaint: true);
            ScheduleTick(utc);
        }

        /// <summary>A running board that leaves the visual tree pauses, so it can't leak timer or frame hooks.</summary>
        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (!_running)
                return;
            _suspended = true;
            _tickTimer.Stop();
            UnhookRendering();
        }

        // ---- Painting ----------------------------------------------------------------------------------

        /// <summary>Sets every flap (and the theme) to the snapshot time, without painting.</summary>
        private void ApplySnapshot()
        {
            var utc = _snapUtc.Value;
            var rows = BuildRows(utc);
            foreach (var flap in _flaps)
                flap.Cell.Snap(CharAt(rows, flap));
            _rows = rows;
            SetPalette(BoardPalette.Resolve(_settings.Theme, utc.ToLocalTime()));
        }

        private void RepaintAll()
        {
            using (var dc = _background.RenderOpen())
                dc.DrawRectangle(_palette.Background, null, new Rect(RenderSize));

            using (var dc = _captions.RenderOpen())
                _renderer?.DrawCaptions(dc);

            using (var dc = _colons.RenderOpen())
                _renderer?.DrawColons(dc);

            foreach (var flap in _flaps)
                Repaint(flap);
        }

        private void Repaint(Flap flap)
        {
            using (var dc = flap.Visual.RenderOpen())
            {
                if (_renderer == null)
                    return;
                var cell = flap.Cell;
                if (_snapFlip.HasValue && !cell.IsAnimating && cell.Current != ' ')
                    _renderer.DrawFlip(dc, FlapCell.PreviousStep(cell.Drum, cell.Current), cell.Current, _snapFlip.Value, InkFor(flap));
                else
                    _renderer.DrawCell(dc, cell, InkFor(flap));
            }
        }

        /// <summary>
        /// The color of a flap's character: the accent on a row in this PC's time zone, gray on a row where it
        /// is night (when night rows are dimmed) and for the moon icon, the glyph color otherwise.
        /// </summary>
        private Brush InkFor(Flap flap)
        {
            var row = _rows != null && flap.Row < _rows.Count ? _rows[flap.Row] : null;
            if (row == null)
                return _palette.Glyph;

            bool dim = _layout.DimNight && !row.IsDaytime;
            dim |= flap.Kind == ColumnKind.DayNight && !row.IsDaytime;
            if (_layout.HighlightLocal && row.IsLocal)
                return dim ? _palette.AccentDim : _palette.Accent;
            return dim ? _palette.GlyphDim : _palette.Glyph;
        }

        // ---- Helpers -----------------------------------------------------------------------------------

        private IReadOnlyList<BoardRow> BuildRows(DateTime utc) => BoardModel.BuildRows(_display, _layout, utc);

        private static char CharAt(IReadOnlyList<BoardRow> rows, Flap flap)
        {
            if (rows == null || flap.Row >= rows.Count)
                return ' ';
            var texts = rows[flap.Row].Texts;
            if (flap.Column >= texts.Count)
                return ' ';
            string text = texts[flap.Column];
            if (text == null || flap.Index >= text.Length)
                return ' ';
            // A flap shows one UTF-16 unit, so half of a surrogate pair (emoji, rare CJK) would draw as a
            // missing-glyph box: show it blank instead.
            char c = text[flap.Index];
            return char.IsSurrogate(c) ? ' ' : c;
        }

        private static bool InkDiffers(IReadOnlyList<BoardRow> a, IReadOnlyList<BoardRow> b)
        {
            if (a == null || b == null || a.Count != b.Count)
                return true;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].IsLocal != b[i].IsLocal || a[i].IsDaytime != b[i].IsDaytime)
                    return true;
            }
            return false;
        }

        /// <summary>Start-up cascade: left to right, top to bottom, with a little deterministic jitter.</summary>
        private static double CascadeDelay(Flap flap)
        {
            uint hash = unchecked((uint)(flap.Row * 397 + flap.RowCell) * 2654435761u);
            double jitter = ((hash >> 16) & 0xFFFF) / 65535.0 * 0.2;
            return 0.05 * flap.RowCell + 0.07 * flap.Row + jitter;
        }

        /// <summary>A flap unit and its visual, with its current place on the board.</summary>
        private sealed class Flap
        {
            public Flap(FlapCell cell) => Cell = cell;

            public FlapCell Cell { get; }
            public DrawingVisual Visual { get; } = new DrawingVisual();
            public int Row { get; set; }
            public int Column { get; set; }       // index into the layout's columns
            public int Index { get; set; }        // cell index within the column
            public int RowCell { get; set; }      // cell index across the whole row
            public ColumnKind Kind { get; set; }
        }
    }
}
