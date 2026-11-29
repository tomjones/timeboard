using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Timeboard.Board;
using Timeboard.Core;

namespace Timeboard.Host
{
    /// <summary>Runs the board in an ordinary resizable window (/w), for development and demos.</summary>
    internal static class WindowedRunner
    {
        public static int Run(Application app, TimeboardSettings settings)
        {
            var board = new SplitFlapBoard();
            board.Apply(settings);

            var window = new Window
            {
                Title = "Timeboard",
                Width = 1280,
                Height = 720,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Background = Brushes.Black,
                Content = board,
            };
            window.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    window.Close();
                }
            };
            window.ContentRendered += (s, e) => board.Start();
            window.Closed += (s, e) =>
            {
                board.Stop();
                app.Shutdown();
            };

            app.MainWindow = window;
            window.Show();
            return app.Run();
        }
    }
}
