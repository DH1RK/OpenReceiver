using opentuner.ExtraFeatures.Statistics;
using System.Drawing;
using System.Windows.Forms;

namespace opentuner
{
    // The window "Statistics" (#465), opened from "Last heard"; its place and size are saved.
    public partial class MainForm
    {
        private StatisticsForm _statistics_window;

        private void ShowStatistics()
        {
            if (_statistics_window != null && !_statistics_window.IsDisposed)
            {
                if (_statistics_window.WindowState == FormWindowState.Minimized)
                    _statistics_window.WindowState = FormWindowState.Normal;
                _statistics_window.Activate();
                return;
            }

            StatisticsForm window = new StatisticsForm { Icon = Icon, StartPosition = FormStartPosition.Manual };
            if (_settings.statistics_window_width > 0 && _settings.statistics_window_height > 0)
                window.ClientSize = new Size(_settings.statistics_window_width, _settings.statistics_window_height);

            // only where a screen is, else in the middle of the main window
            var wanted = new Rectangle(_settings.statistics_window_x, _settings.statistics_window_y, window.Width, window.Height);
            bool on_screen = false;
            foreach (Screen screen in Screen.AllScreens)
                on_screen |= (_settings.statistics_window_x != -1 || _settings.statistics_window_y != -1) && screen.WorkingArea.IntersectsWith(wanted);
            window.Location = on_screen ? wanted.Location : new Point(Left + (Width - window.Width) / 2, Top + (Height - window.Height) / 2);

            window.ResizeEnd += (s, e) => RememberStatisticsWindow(window);
            window.FormClosing += (s, e) => RememberStatisticsWindow(window);
            _statistics_window = window;
            window.Show(this);
        }

        private void RememberStatisticsWindow(Form window)
        {
            if (window.WindowState != FormWindowState.Normal)
                return;
            _settings.statistics_window_x = window.Left;
            _settings.statistics_window_y = window.Top;
            _settings.statistics_window_width = window.ClientSize.Width;
            _settings.statistics_window_height = window.ClientSize.Height;
            SaveLastHeardPlace();
        }
    }
}
