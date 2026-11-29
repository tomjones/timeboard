using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Timeboard.Core;
using Timeboard.DevTools;

namespace Timeboard.Config
{
    /// <summary>
    /// The Config module's /selftest checks; <c>SelfTest.Run</c> runs them through <see cref="Run"/>. Views are built
    /// offscreen; the only window is a never-shown HwndSource that keyboard events need as their source. No settings
    /// file is read or written.
    /// </summary>
    internal static class ConfigSelfTests
    {
        private const string TokyoZone = "Tokyo Standard Time";
        private static readonly DateTime Utc = new DateTime(2026, 10, 4, 14, 37, 52, DateTimeKind.Utc);

        public static void Run(SelfTestContext ctx)
        {
            ctx.Run("Config.Timing", () => TimingTests(ctx));
            ctx.Run("Config.AccessibleNames", () => AccessibleNameTests(ctx));
            ctx.Run("Config.Duplicates", () => DuplicateTests(ctx));
            ctx.Run("Config.PickerLabel", () => PickerLabelTests(ctx));
            ctx.Run("Config.RenameKeys", () => RenameKeyTests(ctx));
            ctx.Run("Config.Options", () => OptionTests(ctx));
        }

        private static void TimingTests(SelfTestContext ctx)
        {
            DateTime minute = new DateTime(2026, 10, 4, 14, 37, 0, DateTimeKind.Utc);
            ctx.Equal("Config.ClockDelay just before the minute", TimeSpan.FromMilliseconds(60),
                ConfigView.NextClockDelay(minute.AddMilliseconds(59990)));
            ctx.Equal("Config.ClockDelay mid-minute", TimeSpan.FromMilliseconds(10050), ConfigView.NextClockDelay(minute.AddSeconds(50)));
            ctx.Equal("Config.ClockDelay capped", TimeSpan.FromSeconds(15), ConfigView.NextClockDelay(minute));

            ctx.Equal("Config.PreviewHeight designed size", 240.0, ConfigView.PreviewHeightFor(720));
            ctx.Equal("Config.PreviewHeight taller view", 240.0, ConfigView.PreviewHeightFor(1000));
            ctx.Equal("Config.PreviewHeight shares the shortfall", 180.0, ConfigView.PreviewHeightFor(600));
            ctx.Equal("Config.PreviewHeight minimum", 120.0, ConfigView.PreviewHeightFor(400));
        }

        private static void AccessibleNameTests(SelfTestContext ctx)
        {
            var row = new ZoneRow(new ZoneEntry("Tokyo", TokyoZone));
            row.RefreshDetails(Utc, ClockFormat.TwentyFourHour);
            string name = row.ToString();
            ctx.Check("Config.ZoneRow name", name.StartsWith("Tokyo, ") && name.Contains("UTC+09:00, 23:37") && !name.Contains(ZoneTimeText.Separator),
                name);

            var result = CityCatalog.Search("Tokyo").First(r => r.TimeZoneId == TokyoZone);
            string choice = ZoneChoice.Create(result, Utc, ClockFormat.TwentyFourHour).ToString();
            ctx.Check("Config.ZoneChoice name", choice.StartsWith(result.Title + ", ") && choice.Contains("23:37, UTC+09:00"), choice);
        }

        private static void DuplicateTests(SelfTestContext ctx)
        {
            var settings = TimeboardSettings.CreateDefault();
            settings.Zones = new[] { new ZoneEntry("Tokyo", TokyoZone), new ZoneEntry("Paris", "Romance Standard Time") }.ToList();
            var view = new ConfigView(settings, settingsPath: null);
            ctx.Check("Config.FindRow same city, other case", view.FindRow(new ZoneEntry(" tokyo ", "tokyo standard time")) != null);
            ctx.Check("Config.FindRow same zone, other city", view.FindRow(new ZoneEntry("Osaka", TokyoZone)) == null);

            var picker = new AddZoneView { ExistingZones = settings.Zones, Query = "Tokyo" };
            var choices = picker.ResultsList.Items.Cast<ZoneChoice>().ToList();
            ctx.Check("Config.Picker marks cities on the board", choices.Any(c => c.IsAdded && c.SuggestedLabel == "Tokyo"));
            ctx.Check("Config.Picker leaves other labels unmarked", choices.Where(c => c.SuggestedLabel != "Tokyo").All(c => !c.IsAdded));
        }

        private static void PickerLabelTests(SelfTestContext ctx)
        {
            var picker = new AddZoneView { Query = "Toky" };
            string suggestion = (picker.ResultsList.SelectedItem as ZoneChoice)?.SuggestedLabel;
            ctx.Check("Config.Picker pre-fills the suggestion", !string.IsNullOrEmpty(suggestion) && picker.LabelBox.Text == suggestion);

            picker.LabelBox.Text = "Home";
            picker.Query = "Tokyo";
            ctx.Equal("Config.Picker keeps a typed label when refining", "Home", picker.LabelBox.Text);

            picker.Query = "Tokyozzq";
            ctx.Check("Config.Picker no match clears and disables the label",
                picker.LabelBox.Text == "" && !picker.LabelBox.IsEnabled && !picker.AddButton.IsEnabled);
            picker.Query = "Tokyo";
            ctx.Equal("Config.Picker typed label comes back with a match", "Home", picker.LabelBox.Text);

            picker.Query = "";
            ctx.Check("Config.Picker empty search clears the label", picker.LabelBox.Text == "" && !picker.LabelBox.IsEnabled);
            picker.Query = "Tokyo";
            ctx.Equal("Config.Picker starts over after an empty search", suggestion, picker.LabelBox.Text);
        }

        /// <summary>The option pages, and the choices that are built in code or map onto enums.</summary>
        private static void OptionTests(SelfTestContext ctx)
        {
            var view = new ConfigView(TimeboardSettings.CreateDefault(), settingsPath: null);
            var pages = new FrameworkElement[] { view.ClockPage, view.AppearancePage, view.BehaviorPage };
            string Visible() => string.Join(",", pages.Where(p => p.Visibility == Visibility.Visible).Select(p => p.Name));

            ctx.Equal("Config.Pages opens on the first page", "ClockPage", Visible());
            for (int i = 0; i < ConfigView.PageNames.Length; i++)
            {
                view.ShowPage(ConfigView.PageNames[i].ToLowerInvariant());
                ctx.Equal($"Config.Pages shows only {ConfigView.PageNames[i]}", pages[i].Name, Visible());
            }
            view.ShowPage("no such page");
            ctx.Equal("Config.Pages ignores an unknown page", "BehaviorPage", Visible());

            var fonts = view.FontChoice.Children.OfType<RadioButton>().ToList();
            ctx.Equal("Config.Fonts one card per font", Board.BoardFonts.All.Count, fonts.Count);
            ctx.Check("Config.Fonts the default is selected", fonts.Single(f => f.IsChecked == true).Tag as string == nameof(BoardFont.Bahnschrift));
            fonts.First(f => (string)f.Tag == nameof(BoardFont.Oswald)).IsChecked = true;
            ctx.Equal("Config.Fonts choosing a card sets the font", BoardFont.Oswald, view.Result.Font);
            ctx.Equal("Config.Fonts the preview follows", BoardFont.Oswald, view.PreviewBoard.Settings.Font);

            view.DayNightChoice.Children.OfType<RadioButton>().First(b => (string)b.Tag == nameof(DayNightMode.Icon)).IsChecked = true;
            ctx.Equal("Config.DayNight choosing a segment sets the mode", DayNightMode.Icon, view.Result.DayNight);
        }

        private static void RenameKeyTests(SelfTestContext ctx)
        {
            var settings = TimeboardSettings.CreateDefault();
            settings.Zones = new[] { new ZoneEntry("Tokyo", TokyoZone), new ZoneEntry("London", "GMT Standard Time") }.ToList();
            var view = new ConfigView(settings, settingsPath: null);
            bool canceled = false;
            view.Canceled += (s, e) => canceled = true;

            // Never shown (no WS_VISIBLE): keyboard events just need a PresentationSource.
            using var source = new HwndSource(new HwndSourceParameters("Timeboard self-test") { WindowStyle = 0, Width = 860, Height = 720 });
            source.RootVisual = view;
            view.Measure(new Size(860, 720));
            view.Arrange(new Rect(0, 0, 860, 720));
            view.UpdateLayout();

            var item = (ListBoxItem)view.CitiesList.ItemContainerGenerator.ContainerFromIndex(0);
            var box = ConfigView.FindDescendant<TextBox>(item);
            var row = (ZoneRow)item?.DataContext;
            if (box == null || row == null)
            {
                ctx.Check("Config.Rename row text box", false, "no text box in the first row");
                return;
            }

            box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, box) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
            box.Text = "Tok";
            ctx.Equal("Config.Rename edits the label", "Tok", row.Label);

            var esc = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            box.RaiseEvent(esc);
            ctx.Check("Config.Rename Esc is kept from the Cancel button", esc.Handled && !canceled);
            ctx.Equal("Config.Rename Esc restores the label", "Tokyo", row.Label);

            box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, box) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
            box.Text = "Home";
            var enter = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            box.RaiseEvent(enter);
            ctx.Check("Config.Rename Enter keeps the new label", enter.Handled && row.Label == "Home", row.Label);
            source.RootVisual = null;
        }
    }
}
