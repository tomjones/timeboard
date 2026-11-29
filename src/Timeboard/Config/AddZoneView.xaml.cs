using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Timeboard.Core;

namespace Timeboard.Config
{
    /// <summary>
    /// City / time zone picker: a search box over <see cref="CityCatalog"/>, the matches with their
    /// current time, and an editable board label pre-filled from the selection.
    /// </summary>
    public partial class AddZoneView : UserControl
    {
        private readonly DispatcherTimer _clockTimer;
        private ClockFormat _clockFormat = ZoneTimeText.CultureDefault;
        private List<ZoneEntry> _existingZones = new List<ZoneEntry>();
        private List<ZoneChoice> _choices = new List<ZoneChoice>();
        private string _typedLabel;     // a label the user typed; kept while they refine the search, null = use suggestions
        private bool _refreshing;       // RefreshResults is swapping the results (the selection passes through null)
        private bool _settingLabel;     // the label box is being filled from code, not typed into

        public AddZoneView()
        {
            InitializeComponent();
            _clockTimer = new DispatcherTimer(DispatcherPriority.Background);
            _clockTimer.Tick += (s, e) =>
            {
                RefreshTimes();
                _clockTimer.Interval = ZoneTimeText.UntilNextMinute(DateTime.UtcNow); // restarts the running timer
            };
            RefreshResults();
            Loaded += OnLoaded;
            Unloaded += (s, e) => _clockTimer.Stop();
        }

        /// <summary>The search text.</summary>
        public string Query
        {
            get => SearchBox.Text;
            set => SearchBox.Text = value ?? "";
        }

        /// <summary>12/24-hour format for the times shown next to each match.</summary>
        public ClockFormat ClockFormat
        {
            get => _clockFormat;
            set
            {
                if (_clockFormat == value) return;
                _clockFormat = value;
                RefreshTimes();
            }
        }

        /// <summary>Cities already on the board; matches with the same zone and label are marked "Added".</summary>
        public IEnumerable<ZoneEntry> ExistingZones
        {
            get => _existingZones;
            set
            {
                _existingZones = value?.Where(entry => entry != null).ToList() ?? new List<ZoneEntry>();
                foreach (var choice in _choices)
                    choice.IsAdded = IsOnBoard(choice);
            }
        }

        /// <summary>The selected zone with the edited label, or null when nothing is selected.</summary>
        public ZoneEntry Result
        {
            get
            {
                if (!(ResultsList.SelectedItem is ZoneChoice choice)) return null;
                string label = (LabelBox.Text ?? "").Trim();
                return new ZoneEntry(label.Length > 0 ? label : choice.SuggestedLabel, choice.TimeZoneId);
            }
        }

        public event EventHandler Accepted;

        public event EventHandler Canceled;

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            SearchBox.Focus();
            // Keep the listed times current while the picker is open, turning over with the minute.
            _clockTimer.Interval = ZoneTimeText.UntilNextMinute(DateTime.UtcNow);
            _clockTimer.Start();
        }

        private void RefreshResults()
        {
            string query = (SearchBox.Text ?? "").Trim();
            if (query.Length == 0)
                _typedLabel = null; // an emptied search starts over: the next pick gets its suggested label

            var utc = DateTime.UtcNow;
            _choices = CityCatalog.Search(query)
                .Select(result => ZoneChoice.Create(result, utc, _clockFormat))
                .Where(choice => choice != null)
                .ToList();
            foreach (var choice in _choices)
                choice.IsAdded = IsOnBoard(choice);

            _refreshing = true;
            try
            {
                ResultsList.ItemsSource = _choices;
                if (_choices.Count > 0)
                {
                    // With a query, pre-select the best match so Enter adds it right away.
                    if (query.Length > 0)
                        ResultsList.SelectedIndex = 0;
                    ResultsList.ScrollIntoView(_choices[0]);
                }
            }
            finally
            {
                _refreshing = false;
            }

            OnSelectedChoiceChanged();
            EmptyTitle.Text = $"No matches for “{query}”";
            EmptyState.Visibility = _choices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Updates the listed times in place (keeping the selection and scroll position).</summary>
        private void RefreshTimes()
        {
            var utc = DateTime.UtcNow;
            foreach (var choice in _choices)
                choice.Refresh(utc, _clockFormat);
        }

        private bool IsOnBoard(ZoneChoice choice) =>
            _existingZones.Any(entry => ZoneEntries.SameCity(entry, new ZoneEntry(choice.SuggestedLabel, choice.TimeZoneId)));

        private void OnSearchTextChanged(object sender, TextChangedEventArgs e) => RefreshResults();

        /// <summary>Up/Down in the search box move through the matches without leaving the box.</summary>
        private void OnSearchPreviewKeyDown(object sender, KeyEventArgs e)
        {
            int count = ResultsList.Items.Count;
            if (count == 0 || (e.Key != Key.Down && e.Key != Key.Up)) return;

            int index = ResultsList.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
            ResultsList.SelectedIndex = Math.Max(0, Math.Min(count - 1, index));
            ResultsList.ScrollIntoView(ResultsList.SelectedItem);
            e.Handled = true;
        }

        private void OnResultSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_refreshing)
                OnSelectedChoiceChanged();
        }

        /// <summary>
        /// Enables Add and the label box for the selected match and fills the label: the user's own label if they
        /// typed one (refining the search or picking another match keeps it), otherwise the match's suggestion.
        /// </summary>
        private void OnSelectedChoiceChanged()
        {
            var choice = ResultsList.SelectedItem as ZoneChoice;
            AddButton.IsEnabled = choice != null;
            LabelBox.IsEnabled = choice != null;

            _settingLabel = true;
            try
            {
                // With nothing selected, leave no grayed-out label from an earlier pick behind.
                LabelBox.Text = choice == null ? "" : _typedLabel ?? choice.SuggestedLabel;
                LabelBox.Tag = choice?.SuggestedLabel; // placeholder: clearing the box falls back to it
            }
            finally
            {
                _settingLabel = false;
            }
        }

        private void OnLabelTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_settingLabel) return;
            // Clearing the box, or typing the suggestion itself, goes back to following the selection.
            string typed = (LabelBox.Text ?? "").Trim();
            _typedLabel = typed.Length == 0 || typed == LabelBox.Tag as string ? null : LabelBox.Text;
        }

        private void OnResultsDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left &&
                e.OriginalSource is DependencyObject source &&
                ItemsControl.ContainerFromElement(ResultsList, source) is ListBoxItem)
            {
                Accept();
            }
        }

        private void OnAdd(object sender, RoutedEventArgs e) => Accept();

        private void OnCancel(object sender, RoutedEventArgs e) => Canceled?.Invoke(this, EventArgs.Empty);

        private void Accept()
        {
            if (Result != null)
                Accepted?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>One row of the picker's results.</summary>
    internal sealed class ZoneChoice : INotifyPropertyChanged
    {
        private readonly TimeZoneInfo _zone;
        private string _time;
        private string _offset;
        private bool _isAdded;

        private ZoneChoice(ZoneSearchResult result, TimeZoneInfo zone)
        {
            _zone = zone;
            Title = result.Title;
            Subtitle = result.Subtitle;
            TimeZoneId = result.TimeZoneId;
            SuggestedLabel = ZoneEntry.CutLabel(result.SuggestedLabel ?? result.Title);
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public string Title { get; }
        public string Subtitle { get; }
        public string TimeZoneId { get; }
        public string SuggestedLabel { get; }

        /// <summary>Current time in the zone, e.g. "4:12 AM".</summary>
        public string Time
        {
            get => _time;
            private set => Set(ref _time, value);
        }

        /// <summary>Current UTC offset, e.g. "UTC+09:00".</summary>
        public string Offset
        {
            get => _offset;
            private set => Set(ref _offset, value);
        }

        /// <summary>The board already has this city under its suggested label.</summary>
        public bool IsAdded
        {
            get => _isAdded;
            set => Set(ref _isAdded, value);
        }

        /// <summary>Null when the zone can't be resolved on this machine.</summary>
        public static ZoneChoice Create(ZoneSearchResult result, DateTime utc, ClockFormat format)
        {
            var zone = result == null ? null : TimeZones.TryFind(result.TimeZoneId);
            if (zone == null) return null;
            var choice = new ZoneChoice(result, zone);
            choice.Refresh(utc, format);
            return choice;
        }

        public void Refresh(DateTime utc, ClockFormat format)
        {
            Time = ZoneTimeText.Time(_zone, utc, format);
            Offset = ZoneTimeText.Offset(_zone, utc);
        }

        /// <summary>What screen readers announce for the result, e.g. "Tokyo, Japan, 4:12 AM, UTC+09:00".</summary>
        public override string ToString() =>
            string.Join(", ", new[] { Title, Subtitle, Time, Offset, IsAdded ? "already on the board" : null }
                .Where(part => !string.IsNullOrWhiteSpace(part)));

        private void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
