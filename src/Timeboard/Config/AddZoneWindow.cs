using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Timeboard.Core;

namespace Timeboard.Config
{
    /// <summary>Modal "Add a city" picker hosting an <see cref="AddZoneView"/>.</summary>
    public sealed class AddZoneWindow : Window
    {
        private readonly AddZoneView _view = new AddZoneView();
        private bool _accepted;

        public AddZoneWindow()
        {
            _view.Accepted += (s, e) =>
            {
                _accepted = true;
                this.CloseWithResult(true);
            };
            _view.Canceled += (s, e) => this.CloseWithResult(false);

            Title = "Add a city";
            Content = _view;
            Background = (Brush)_view.FindResource("Brush.WindowBackground");
            UseLayoutRounding = true;
            Width = 520;
            Height = 560;
            MinWidth = 460; // keeps "Up to 16 characters" beside the label box whole
            MinHeight = 440;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            this.FitToWorkArea();
        }

        /// <summary>The chosen zone and label, or null if the picker was canceled.</summary>
        public ZoneEntry Result => _accepted ? _view.Result : null;

        /// <summary>Cities already on the board; the picker marks them "Added".</summary>
        public IEnumerable<ZoneEntry> ExistingZones
        {
            get => _view.ExistingZones;
            set => _view.ExistingZones = value;
        }

        /// <summary>12/24-hour format for the times shown in the results.</summary>
        public ClockFormat ClockFormat
        {
            get => _view.ClockFormat;
            set => _view.ClockFormat = value;
        }
    }
}
