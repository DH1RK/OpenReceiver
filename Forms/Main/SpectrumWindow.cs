using System;
using System.Drawing;
using System.Windows.Forms;

namespace opentuner
{
    // The spectrum in a window of its own (arrow at the top right of the spectrum). Position, size and state are kept in the settings.
    internal sealed class SpectrumWindow : Form
    {
        private readonly MainSettings _settings;

        public SpectrumWindow(Control spectrum, MainSettings settings, Icon icon)
        {
            _settings = settings;
            Text = "OR Spectrum";
            BackColor = Color.Black;
            Icon = icon;
            ShowInTaskbar = true;
            KeyPreview = false;
            MinimumSize = new Size(300, 160);
            StartPosition = FormStartPosition.Manual;

            Size = new Size(settings.spectrum_window_width >= 300 ? settings.spectrum_window_width : 1000,
                settings.spectrum_window_height >= 160 ? settings.spectrum_window_height : 320);
            Rectangle wanted = new Rectangle(settings.spectrum_window_x, settings.spectrum_window_y, Width, Height);
            // only where a screen is: a monitor that is gone does not hide the window
            if (settings.spectrum_window_x != -1 || settings.spectrum_window_y != -1)
            {
                foreach (Screen screen in Screen.AllScreens)
                {
                    if (screen.WorkingArea.IntersectsWith(wanted))
                    {
                        Location = wanted.Location;
                        break;
                    }
                }
            }
            else
                StartPosition = FormStartPosition.CenterParent;

            spectrum.Dock = DockStyle.Fill;
            Controls.Add(spectrum);

            if (settings.spectrum_window_state == 2)
                WindowState = FormWindowState.Maximized;
            Serilog.Log.Information("Spectrum window: restoring {Width} x {Height} at {X}, {Y}, state {State}", settings.spectrum_window_width,
                settings.spectrum_window_height, settings.spectrum_window_x, settings.spectrum_window_y, WindowState);
        }

        // what is stored: the normal bounds (also while maximised or minimised) and the state
        public void Remember()
        {
            Rectangle bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            if (bounds.Width < 300 || bounds.Height < 160)
                return;
            _settings.spectrum_window_x = bounds.X;
            _settings.spectrum_window_y = bounds.Y;
            _settings.spectrum_window_width = bounds.Width;
            _settings.spectrum_window_height = bounds.Height;
            _settings.spectrum_window_state = WindowState == FormWindowState.Maximized ? 2 : 0;
        }

        protected override void OnMove(EventArgs e) { base.OnMove(e); if (IsHandleCreated && Visible) Remember(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (IsHandleCreated && Visible) Remember(); }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            Remember();
            // the file is written with the main settings
            Serilog.Log.Information("Spectrum window: closing, {Width} x {Height} at {X}, {Y}, state {State}", _settings.spectrum_window_width,
                _settings.spectrum_window_height, _settings.spectrum_window_x, _settings.spectrum_window_y, WindowState);
            base.OnFormClosing(e);
        }
    }
}
