using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Timeboard.Board;
using Timeboard.Core;

namespace Timeboard.Config
{
    /// <summary>
    /// The settings screen: a live board preview, the cities list and the display options.
    /// Works on a private copy of the settings; nothing is written until OK.
    /// </summary>
    public partial class ConfigView : UserControl
    {
        /// <summary>Rows shown by the preview; keeps the flaps legible in a 240 DIP panel.</summary>
        private const int PreviewRows = 5;
        private const double PreviewCornerRadius = 8;
        /// <summary>The view's designed height (/render-config's default); the preview is full height from here up.</summary>
        private const double DesignHeight = 720;
        private const double PreviewMaxHeight = 240;
        private const double PreviewMinHeight = 120;
        private static readonly TimeSpan TextEditDelay = TimeSpan.FromMilliseconds(150);
        /// <summary>Longest gap between clock refreshes (Match Windows / Auto can switch the preview's palette).</summary>
        private static readonly TimeSpan ClockRefreshInterval = TimeSpan.FromSeconds(15);
        private static readonly Brush NoteOnDarkBackground = Frozen(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
        private static readonly Brush NoteOnDarkText = Frozen(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
        private static readonly Brush NoteOnLightBackground = Frozen(Color.FromArgb(0x12, 0x00, 0x00, 0x00));
        private static readonly Brush NoteOnLightText = Frozen(Color.FromArgb(0x99, 0x00, 0x00, 0x00));

        private readonly string _settingsPath;
        private readonly ObservableCollection<ZoneRow> _rows = new ObservableCollection<ZoneRow>();
        private readonly List<Action> _controlUpdaters = new List<Action>();
        private readonly DispatcherTimer _previewDelay;
        private readonly DispatcherTimer _clockTimer;

        private TimeboardSettings _edited;   // working copy; Zones are rebuilt from _rows on demand
        private bool _updatingControls;      // true while controls are being filled from _edited
        private bool _running;               // preview animating and clocks ticking
        private DateTime? _frozenUtc;        // set by SnapPreview: everything shows this instant
        private Size _referenceScreen = new Size(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);

        public ConfigView(TimeboardSettings initial, string settingsPath)
        {
            InitializeComponent();
            _settingsPath = settingsPath;

            PreviewBoard = new SplitFlapBoard { MaxRows = PreviewRows };
            PreviewHost.Child = PreviewBoard;
            PreviewHost.SizeChanged += (s, e) =>
                PreviewHost.Clip = new RectangleGeometry(new Rect(e.NewSize), PreviewCornerRadius, PreviewCornerRadius);
            SizeChanged += (s, e) => PreviewPanel.Height = PreviewHeightFor(e.NewSize.Height);

            _previewDelay = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TextEditDelay };
            _previewDelay.Tick += (s, e) => ApplyPreview();
            _clockTimer = new DispatcherTimer(DispatcherPriority.Background);
            _clockTimer.Tick += (s, e) =>
            {
                RefreshClocks();
                UpdatePreviewNoteColors(); // Match Windows / Auto can switch the board's palette
                _clockTimer.Interval = NextClockDelay(DateTime.UtcNow); // restarts the running timer
            };

            CitiesList.ItemsSource = _rows;
            BindPages();
            VersionText.Text = "Version " + typeof(ConfigView).Assembly.GetName().Version.ToString(3);
            BindOptions();
            Load(initial ?? TimeboardSettings.CreateDefault());

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        /// <summary>The edited settings as they would be saved (normalized clone).</summary>
        public TimeboardSettings Result => BuildSettings();

        public SplitFlapBoard PreviewBoard { get; }

        /// <summary>The size of the screen the preview stands for, in DIPs: the primary display unless set.</summary>
        public Size ReferenceScreen
        {
            get => _referenceScreen;
            set
            {
                _referenceScreen = value;
                ApplyPreview();
            }
        }

        /// <summary>Raised after OK once <see cref="Result"/> has been saved.</summary>
        public event EventHandler Accepted;

        public event EventHandler Canceled;

        /// <summary>For offscreen rendering: stops all timers and shows <paramref name="utc"/> settled.</summary>
        public void SnapPreview(DateTime utc)
        {
            _frozenUtc = utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
            StopLiveUpdates();
            RefreshClocks();
            ApplyPreview();
        }

        private DateTime UtcNow => _frozenUtc ?? DateTime.UtcNow;

        private ZoneRow SelectedRow => CitiesList.SelectedItem as ZoneRow;

        // ----- Settings <-> controls -----

        private void Load(TimeboardSettings settings)
        {
            _edited = settings.Clone();
            _edited.Normalize();

            foreach (var row in _rows)
                row.PropertyChanged -= OnRowPropertyChanged;
            _rows.Clear();
            foreach (var zone in _edited.Zones)
                AddRow(zone);

            _updatingControls = true;
            try
            {
                foreach (var update in _controlUpdaters)
                    update();
            }
            finally
            {
                _updatingControls = false;
            }

            RefreshClocks();
            UpdateCityCommands();
            ApplyPreview();
        }

        private TimeboardSettings BuildSettings()
        {
            var settings = _edited.Clone();
            settings.Zones = _rows.Select(row => row.ToEntry()).ToList();
            settings.Normalize();
            return settings;
        }

        private void BindOptions()
        {
            BindChoice(ClockChoice, s => s.ClockFormat, (s, v) => s.ClockFormat = v);
            BindToggle(ShowSecondsToggle, s => s.ShowSeconds, (s, v) => s.ShowSeconds = v);
            BindChoice(ThemeChoice, s => s.Theme, (s, v) => s.Theme = v);
            AddFontCards();
            BindChoice(FontChoice, s => s.Font, (s, v) => s.Font = v, columns: FontChoice.Columns);
            BindToggle(ColumnHeadersToggle, s => s.ShowColumnHeaders, (s, v) => s.ShowColumnHeaders = v);
            BindToggle(HighlightLocalToggle, s => s.HighlightLocal, (s, v) => s.HighlightLocal = v);
            BindToggle(ShowDayToggle, s => s.ShowDay, (s, v) => s.ShowDay = v);
            BindToggle(ShowDateToggle, s => s.ShowDate, (s, v) => s.ShowDate = v);
            BindChoice(OffsetChoice, s => s.Offset, (s, v) => s.Offset = v);
            BindChoice(DayNightChoice, s => s.DayNight, (s, v) => s.DayNight = v);
            BindChoice(FlipSpeedChoice, s => s.FlipSpeed, (s, v) => s.FlipSpeed = v);
            BindToggle(RealisticFlipsToggle, s => s.RealisticFlips, (s, v) => s.RealisticFlips = v);
            BindChoice(MonitorsChoice, s => s.Monitors, (s, v) => s.Monitors = v);
            BindToggle(FillWidthToggle, s => s.FillWidth, (s, v) => s.FillWidth = v);
            BindToggle(PixelShiftToggle, s => s.PixelShift, (s, v) => s.PixelShift = v);
        }

        /// <summary>The names of the option pages, in order (the tags of the page switch).</summary>
        internal static readonly string[] PageNames = { "Clock", "Appearance", "Behavior" };

        /// <summary>Shows one of the option pages (see <see cref="PageNames"/>); unknown names are ignored.</summary>
        public void ShowPage(string name)
        {
            var button = PageChoice.Children.OfType<RadioButton>()
                .FirstOrDefault(b => string.Equals((string)b.Tag, name, StringComparison.OrdinalIgnoreCase));
            if (button != null)
                button.IsChecked = true;
        }

        /// <summary>The page switch shows one page of options at a time, starting with the first.</summary>
        private void BindPages()
        {
            var buttons = PageChoice.Children.OfType<RadioButton>().ToList();
            var pages = new FrameworkElement[] { ClockPage, AppearancePage, BehaviorPage };
            for (int i = 0; i < buttons.Count; i++)
            {
                int index = i;
                buttons[i].Checked += (s, e) =>
                {
                    for (int p = 0; p < pages.Length; p++)
                        pages[p].Visibility = p == index ? Visibility.Visible : Visibility.Collapsed;
                    PageScroller.ScrollToTop();
                };
            }
            SelectWithArrowKeys(PageChoice, buttons, columns: 0);
            buttons[0].IsChecked = true;
        }

        /// <summary>One card per board font; the card's own font is the one it stands for, so its sample shows it.</summary>
        private void AddFontCards()
        {
            var style = (Style)FindResource("FontCard");
            foreach (BoardFont font in BoardFonts.All)
            {
                Typeface face = BoardFonts.For(font).Flap;
                FontChoice.Children.Add(new RadioButton
                {
                    Style = style,
                    Content = BoardFonts.DisplayName(font),
                    Tag = font.ToString(),
                    FontFamily = face.FontFamily,
                    FontWeight = face.Weight,
                    FontStretch = face.Stretch,
                    ToolTip = font == BoardFont.Bahnschrift ? "Built into Windows" : null,
                });
            }
        }

        /// <summary>Two-way link between a toggle switch and a boolean setting.</summary>
        private void BindToggle(ToggleButton toggle, Func<TimeboardSettings, bool> get, Action<TimeboardSettings, bool> set)
        {
            _controlUpdaters.Add(() => toggle.IsChecked = get(_edited));
            RoutedEventHandler changed = (s, e) =>
            {
                if (_updatingControls) return;
                set(_edited, toggle.IsChecked == true);
                OnOptionChanged();
            };
            toggle.Checked += changed;
            toggle.Unchecked += changed;
        }

        /// <summary>
        /// Two-way link between a group of radio buttons tagged with enum names (a segmented control, or a grid
        /// <paramref name="columns"/> wide) and an enum setting. Only the selected button is a tab stop; arrow keys
        /// select a neighbor.
        /// </summary>
        private void BindChoice<T>(Panel group, Func<TimeboardSettings, T> get, Action<TimeboardSettings, T> set, int columns = 0) where T : struct
        {
            var buttons = group.Children.OfType<RadioButton>().ToList();
            _controlUpdaters.Add(() =>
            {
                string current = get(_edited).ToString();
                foreach (var button in buttons)
                    button.IsChecked = (string)button.Tag == current;
            });
            foreach (var button in buttons)
            {
                var value = (T)Enum.Parse(typeof(T), (string)button.Tag);
                button.Checked += (s, e) =>
                {
                    if (_updatingControls) return;
                    set(_edited, value);
                    OnOptionChanged();
                };
            }
            SelectWithArrowKeys(group, buttons, columns);
        }

        /// <summary>
        /// Arrow keys select a neighbor in a group of radio buttons: the previous or next one, and in a grid
        /// <paramref name="columns"/> wide, Up and Down move a whole row.
        /// </summary>
        private static void SelectWithArrowKeys(Panel group, List<RadioButton> buttons, int columns)
        {
            group.PreviewKeyDown += (s, e) =>
            {
                int row = columns > 0 ? columns : 1;
                int step = e.Key == Key.Right ? 1
                         : e.Key == Key.Left ? -1
                         : e.Key == Key.Down ? row
                         : e.Key == Key.Up ? -row
                         : 0;
                int current = buttons.FindIndex(b => b.IsKeyboardFocused);
                if (step == 0 || current < 0) return;
                int target = current + step;
                if (columns > 0 && (target < 0 || target >= buttons.Count))
                    return; // no row above the first or below the last
                var next = buttons[(target + buttons.Count) % buttons.Count];
                next.IsChecked = true;
                next.Focus();
                e.Handled = true;
            };
        }

        private void OnOptionChanged()
        {
            RefreshClocks(); // the 12/24-hour choice affects the city subtitles
            ApplyPreview();
        }

        // ----- Preview & clocks -----

        private void SchedulePreview()
        {
            _previewDelay.Stop();
            _previewDelay.Start();
        }

        private void ApplyPreview()
        {
            _previewDelay.Stop();
            var settings = BuildSettings();
            settings.PixelShift = false; // a nudging board inside a small panel just looks like a glitch

            // The panel is far wider for its height than any screen, so the preview takes the blank flaps the
            // board would get on the reference screen, with all its rows, and shows that board scaled down.
            PreviewBoard.CityPadding = BoardGeometry.SpareCells(
                BoardModel.BuildLayout(settings), BoardModel.EffectiveZones(settings).Count, ReferenceScreen, preview: false);
            PreviewBoard.Apply(settings);
            if (_frozenUtc.HasValue)
                PreviewBoard.SnapToTime(_frozenUtc.Value);
            UpdatePreviewNoteColors();
        }

        private void UpdatePreviewNoteColors()
        {
            bool light = PreviewBoard.Palette?.IsLight == true;
            PreviewNote.Background = light ? NoteOnLightBackground : NoteOnDarkBackground;
            PreviewNoteText.Foreground = light ? NoteOnLightText : NoteOnDarkText;

            // The font samples are set in the board's current colors (its background, so the chip also shows
            // on the white card when the board is light).
            if (PreviewBoard.Palette != null)
            {
                Resources["Brush.FontChip"] = PreviewBoard.Palette.Background;
                Resources["Brush.FontChipText"] = PreviewBoard.Palette.Glyph;
            }
        }

        private void RefreshClocks()
        {
            var utc = UtcNow;
            foreach (var row in _rows)
                row.RefreshDetails(utc, _edited.ClockFormat);
        }

        /// <summary>
        /// Delay to the next clock refresh: just after the next minute boundary, so the city times turn over with
        /// the preview board above them, and never more than <see cref="ClockRefreshInterval"/>.
        /// </summary>
        internal static TimeSpan NextClockDelay(DateTime utcNow)
        {
            TimeSpan toMinute = ZoneTimeText.UntilNextMinute(utcNow);
            return toMinute < ClockRefreshInterval ? toMinute : ClockRefreshInterval;
        }

        /// <summary>
        /// The preview's height for a view <paramref name="viewHeight"/> DIPs tall: full size at the designed height
        /// and above; on shorter screens (high scaling) it gives up half of the shortfall, down to a minimum, so the
        /// cities list keeps room too.
        /// </summary>
        internal static double PreviewHeightFor(double viewHeight)
        {
            double height = PreviewMaxHeight - (DesignHeight - viewHeight) / 2;
            return Math.Max(PreviewMinHeight, Math.Min(PreviewMaxHeight, height));
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_running || _frozenUtc.HasValue) return;
            _running = true;
            RefreshClocks();
            _clockTimer.Interval = NextClockDelay(DateTime.UtcNow);
            _clockTimer.Start();
            PreviewBoard.Start();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e) => StopLiveUpdates();

        private void StopLiveUpdates()
        {
            _running = false;
            _clockTimer.Stop();
            _previewDelay.Stop();
            PreviewBoard.Stop();
        }

        // ----- Cities -----

        private ZoneRow AddRow(ZoneEntry entry)
        {
            var row = new ZoneRow(entry);
            row.RefreshDetails(UtcNow, _edited.ClockFormat);
            row.PropertyChanged += OnRowPropertyChanged;
            _rows.Add(row);
            return row;
        }

        private void OnRowPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ZoneRow.Label))
                SchedulePreview();
        }

        private void OnCitiesChanged()
        {
            UpdateCityCommands();
            ApplyPreview();
        }

        private void UpdateCityCommands()
        {
            int index = CitiesList.SelectedIndex;
            bool full = _rows.Count >= TimeboardSettings.MaxZones;
            AddButton.IsEnabled = !full;
            AddButton.ToolTip = full ? $"The board shows up to {TimeboardSettings.MaxZones} cities" : null;
            RemoveButton.IsEnabled = index >= 0;
            MoveUpButton.IsEnabled = index > 0;
            MoveDownButton.IsEnabled = index >= 0 && index < _rows.Count - 1;
            CountText.Text = $"{_rows.Count} / {TimeboardSettings.MaxZones}";
            EmptyCitiesText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            RenameHint.Visibility = _rows.Count == 0 ? Visibility.Hidden : Visibility.Visible;

            // The preview only has room for the first few rows; say so rather than look like a city went missing.
            PreviewNote.Visibility = _rows.Count > PreviewRows ? Visibility.Visible : Visibility.Collapsed;
            PreviewNoteText.Text = $"Showing {PreviewRows} of {_rows.Count} cities";
        }

        private void OnCitySelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateCityCommands();

        private void OnAddCity(object sender, RoutedEventArgs e)
        {
            if (_rows.Count >= TimeboardSettings.MaxZones) return;

            var dialog = new AddZoneWindow
            {
                ClockFormat = _edited.ClockFormat,
                ExistingZones = _rows.Select(r => r.ToEntry()).ToList(),
            };
            var owner = Window.GetWindow(this);
            if (owner != null)
                dialog.Owner = owner;
            else
                dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            if (dialog.ShowDialog() != true || dialog.Result == null) return;

            // An identical row would only use up one of the board's slots: show the one that's already there.
            var existing = FindRow(dialog.Result);
            if (existing != null)
            {
                SelectRow(existing);
                FocusRow(existing);
                return;
            }

            var row = AddRow(dialog.Result);
            SelectRow(row);
            OnCitiesChanged();
            if (!AddButton.IsEnabled)
                FocusRow(row); // the list is now full and the Add button can't keep focus
        }

        private void OnRemove(object sender, RoutedEventArgs e) => RunListCommand(sender as UIElement, RemoveSelected);

        private void OnMoveUp(object sender, RoutedEventArgs e) => RunListCommand(sender as UIElement, () => MoveSelected(-1));

        private void OnMoveDown(object sender, RoutedEventArgs e) => RunListCommand(sender as UIElement, () => MoveSelected(+1));

        /// <summary>
        /// Runs a cities-list command, then keeps keyboard focus sensible: back on the selected row when
        /// focus was in the list, or when the command button that had focus has just disabled itself
        /// (e.g. after moving a city to the top).
        /// </summary>
        private void RunListCommand(UIElement source, Action command)
        {
            bool listHadFocus = CitiesList.IsKeyboardFocusWithin;
            bool sourceHadFocus = source?.IsKeyboardFocused == true;
            command();
            if (listHadFocus || (sourceHadFocus && !source.IsEnabled))
                FocusSelectedRow();
        }

        private void RemoveSelected()
        {
            var row = SelectedRow;
            if (row == null) return;

            int index = _rows.IndexOf(row);
            row.PropertyChanged -= OnRowPropertyChanged;
            _rows.RemoveAt(index);
            if (_rows.Count > 0)
                SelectRow(_rows[Math.Min(index, _rows.Count - 1)]);
            OnCitiesChanged();
        }

        private void MoveSelected(int delta)
        {
            var row = SelectedRow;
            if (row == null) return;

            int from = _rows.IndexOf(row);
            int to = from + delta;
            if (to < 0 || to >= _rows.Count) return;

            _rows.Move(from, to);
            SelectRow(row);
            OnCitiesChanged();
        }

        /// <summary>The row that shows the same city as <paramref name="entry"/> (same zone and label), if any.</summary>
        internal ZoneRow FindRow(ZoneEntry entry) => _rows.FirstOrDefault(row => ZoneEntries.SameCity(row.ToEntry(), entry));

        private void SelectRow(ZoneRow row)
        {
            CitiesList.SelectedItem = row;
            CitiesList.ScrollIntoView(row);
        }

        private ListBoxItem ContainerFor(ZoneRow row) =>
            row == null ? null : CitiesList.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem;

        /// <summary>Focuses a row's list item once its container has been (re)generated.</summary>
        private void FocusRow(ZoneRow row)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => ContainerFor(row)?.Focus()));
        }

        private void FocusSelectedRow()
        {
            if (SelectedRow != null)
                FocusRow(SelectedRow);
            else
                CitiesList.Focus();
        }

        private void BeginRename(ZoneRow row)
        {
            var box = FindDescendant<TextBox>(ContainerFor(row));
            if (box == null) return;
            box.Focus();
            box.SelectAll();
        }

        /// <summary>Clicking or tabbing into a row's label selects that row.</summary>
        private void OnCitiesListPreviewGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (e.NewFocus is DependencyObject focused &&
                ItemsControl.ContainerFromElement(CitiesList, focused) is ListBoxItem item)
            {
                item.IsSelected = true;
            }
        }

        private void OnCitiesListPreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Alt+Up/Down move the city even while its name is being edited (they mean nothing to a text box);
            // focus goes back to the row, which commits the name.
            if (Keyboard.Modifiers == ModifierKeys.Alt && (e.SystemKey == Key.Up || e.SystemKey == Key.Down) && SelectedRow != null)
            {
                int delta = e.SystemKey == Key.Up ? -1 : +1;
                RunListCommand(null, () => MoveSelected(delta));
                e.Handled = true;
                return;
            }

            // Everything else (Delete, F2, ...) belongs to the text box while a name is being edited.
            if (e.OriginalSource is TextBox) return;

            if (e.Key == Key.Delete && SelectedRow != null)
            {
                RunListCommand(null, RemoveSelected);
                e.Handled = true;
            }
            else if (e.Key == Key.F2 && SelectedRow != null)
            {
                BeginRename(SelectedRow);
                e.Handled = true;
            }
        }

        /// <summary>A rename starts when a name box gets focus; remember the name so Esc can put it back.</summary>
        private void OnLabelGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            ((sender as FrameworkElement)?.DataContext as ZoneRow)?.BeginEdit();
        }

        private void OnLabelPreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Enter finishes the rename instead of pressing OK; Esc abandons it instead of pressing Cancel
            // (a second Esc, now on the row, still cancels the dialog).
            if (e.Key != Key.Enter && e.Key != Key.Escape) return;
            if (e.Key == Key.Escape)
                ((sender as FrameworkElement)?.DataContext as ZoneRow)?.CancelEdit();
            if (ItemsControl.ContainerFromElement(CitiesList, (DependencyObject)sender) is ListBoxItem item)
                item.Focus();
            e.Handled = true;
        }

        private void OnLabelLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            ((sender as FrameworkElement)?.DataContext as ZoneRow)?.CommitLabel();
        }

        private static Brush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        internal static T FindDescendant<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null) return null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match) return match;
                var nested = FindDescendant<T>(child);
                if (nested != null) return nested;
            }
            return null;
        }

        // ----- Footer -----

        private void OnRestoreDefaults(object sender, RoutedEventArgs e)
        {
            Load(TimeboardSettings.CreateDefault());
        }

        private void OnOk(object sender, RoutedEventArgs e)
        {
            foreach (var row in _rows)
                row.CommitLabel();

            try
            {
                SettingsStore.Save(BuildSettings(), _settingsPath);
            }
            catch (Exception ex)
            {
                AppLog.Error("Saving settings failed", ex);
                ShowSaveError(ex);
                return;
            }

            Accepted?.Invoke(this, EventArgs.Empty);
        }

        private void OnCancel(object sender, RoutedEventArgs e)
        {
            Canceled?.Invoke(this, EventArgs.Empty);
        }

        private void ShowSaveError(Exception ex)
        {
            const string caption = "Timeboard Settings";
            string message = "Your settings couldn't be saved.\n\n" + ex.Message;
            var owner = Window.GetWindow(this);
            if (owner != null)
                MessageBox.Show(owner, message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                MessageBox.Show(message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>One editable line of the cities list.</summary>
    internal sealed class ZoneRow : INotifyPropertyChanged
    {
        private string _label;
        private string _details = "";
        private string _labelBeforeEdit;

        public ZoneRow(ZoneEntry entry)
        {
            TimeZoneId = entry.TimeZoneId;
            _label = entry.Label ?? "";
            Zone = TimeZones.TryFind(TimeZoneId);
            ZoneName = Zone?.DisplayName ?? TimeZoneId;
            IsLocal = TimeZones.IsLocal(TimeZoneId);
            FallbackLabel = ChooseFallbackLabel(_label, TimeZoneId);
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public string TimeZoneId { get; }

        public TimeZoneInfo Zone { get; }

        /// <summary>Windows display name of the zone, e.g. "(UTC+09:00) Osaka, Sapporo, Tokyo".</summary>
        public string ZoneName { get; }

        public bool IsLocal { get; }

        /// <summary>Label used when the user clears the text box (shown as its placeholder).</summary>
        public string FallbackLabel { get; }

        public string Label
        {
            get => _label;
            set
            {
                value = value ?? "";
                if (value == _label) return;
                _label = value;
                OnPropertyChanged();
            }
        }

        /// <summary>Subtitle such as "UTC+09:00 · 4:12 AM".</summary>
        public string Details
        {
            get => _details;
            private set
            {
                if (value == _details) return;
                _details = value;
                OnPropertyChanged();
            }
        }

        private string EffectiveLabel => string.IsNullOrWhiteSpace(_label) ? FallbackLabel : _label.Trim();

        /// <summary>Blank labels are not allowed: put the fallback back.</summary>
        public void CommitLabel()
        {
            if (string.IsNullOrWhiteSpace(_label))
                Label = FallbackLabel;
        }

        /// <summary>Starts a rename: remembers the label for <see cref="CancelEdit"/>.</summary>
        public void BeginEdit() => _labelBeforeEdit = _label;

        /// <summary>Abandons the rename in progress: restores the label as it was at <see cref="BeginEdit"/>.</summary>
        public void CancelEdit()
        {
            if (_labelBeforeEdit != null)
                Label = _labelBeforeEdit;
        }

        public ZoneEntry ToEntry() => new ZoneEntry(EffectiveLabel, TimeZoneId);

        /// <summary>
        /// What screen readers announce for the row (UI Automation falls back to ToString for list items),
        /// e.g. "Tokyo, UTC+09:00, 4:12 AM tomorrow".
        /// </summary>
        public override string ToString() =>
            string.Join(", ", new[] { EffectiveLabel, IsLocal ? "local" : null, Details?.Replace(ZoneTimeText.Separator, ", ") }
                .Where(part => !string.IsNullOrEmpty(part)));

        public void RefreshDetails(DateTime utc, ClockFormat format)
        {
            Details = Zone == null ? "Time zone not found on this PC" : ZoneTimeText.Describe(Zone, utc, format);
        }

        private static string ChooseFallbackLabel(string label, string timeZoneId)
        {
            string fallback = !string.IsNullOrWhiteSpace(label)
                ? label
                : CityCatalog.FindByTimeZone(timeZoneId)?.City ?? "City";
            return ZoneEntry.CutLabel(fallback);
        }

        private void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>Formats a zone's current time for the settings UI.</summary>
    internal static class ZoneTimeText
    {
        public const string Separator = " · ";

        /// <summary>The default clock format for this user's culture (24-hour if the short time pattern uses "H").</summary>
        public static ClockFormat CultureDefault => TimeboardSettings.DefaultClockFormat;

        /// <summary>"4:12 AM" or "04:12".</summary>
        public static string Time(TimeZoneInfo zone, DateTime utc, ClockFormat format)
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
            return local.ToString(format == ClockFormat.TwelveHour ? "h:mm tt" : "HH:mm", CultureInfo.InvariantCulture);
        }

        /// <summary>"UTC+09:00".</summary>
        public static string Offset(TimeZoneInfo zone, DateTime utc) => TimeZones.FormatUtcOffsetLong(zone.GetUtcOffset(utc));

        /// <summary>"UTC+09:00 · 4:12 AM", plus "tomorrow"/"yesterday" when the date differs from this PC's.</summary>
        public static string Describe(TimeZoneInfo zone, DateTime utc, ClockFormat format)
        {
            string text = Offset(zone, utc) + Separator + Time(zone, utc, format);
            int dayDifference = (TimeZoneInfo.ConvertTimeFromUtc(utc, zone).Date
                                 - TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.Local).Date).Days;
            if (dayDifference > 0) return text + " tomorrow";
            if (dayDifference < 0) return text + " yesterday";
            return text;
        }

        /// <summary>
        /// Time from <paramref name="utcNow"/> until just after the next minute boundary, when the displayed times
        /// change. The small margin keeps a timer that fires a few milliseconds early from refreshing too soon.
        /// </summary>
        public static TimeSpan UntilNextMinute(DateTime utcNow) =>
            TimeSpan.FromTicks(TimeSpan.TicksPerMinute - utcNow.Ticks % TimeSpan.TicksPerMinute) + TimeSpan.FromMilliseconds(50);
    }

    internal static class ZoneEntries
    {
        /// <summary>
        /// Whether two entries put the same row on the board: the same zone and the same label (the board upper-cases
        /// labels, so case doesn't count). Different cities sharing a zone, such as Paris and Berlin, are different rows.
        /// </summary>
        public static bool SameCity(ZoneEntry a, ZoneEntry b) =>
            a != null && b != null &&
            string.Equals(a.TimeZoneId, b.TimeZoneId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals((a.Label ?? "").Trim(), (b.Label ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
