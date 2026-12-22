using opentuner.ExtraFeatures.LastHeard;
using opentuner.Utilities;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace opentuner
{
    // Where the list of the stations heard last (#417) stands: at the bottom of the Properties, right of the spectrum or in a
    // window of its own. Chosen in the Main Settings or with a right click on the list; place and window position are saved.
    public partial class MainForm
    {
        private const int HeardProperties = 1, HeardSpectrum = 2, HeardWindow = 3;
        // the names of the places 1 .. 3; the list is always somewhere
        internal static readonly string[] HeardPlaces = { "Bottom of the Properties", "Right of the spectrum", "Own window" };

        private LastHeardView _heard_view;
        private Form _heard_window;
        private bool _heard_started;    // a source is connected
        private Timer _heard_timer;

        // after the connect
        private void StartLastHeard()
        {
            LastHeardList.Shared.Load();
            _heard_started = true;
            _heard_timer = new Timer { Interval = 5000 };
            _heard_timer.Tick += (s, e) =>
            {
                LastHeardList.Shared.SaveNowAndThen();
                opentuner.ExtraFeatures.Statistics.TransmissionLog.Shared.Save();
            };
            _heard_timer.Start();
            tabControl1.SelectedIndexChanged += (s, e) => ShowLastHeardOnItsTab();
            ShowLastHeard();
        }

        private void PlaceLastHeard(int place)
        {
            _settings.last_heard_place = place;
            ShowLastHeard();
            SaveLastHeardPlace();
        }

        private void ShowLastHeard()
        {
            if (!_heard_started)
                return;

            RemoveLastHeard();
            int place = _settings.last_heard_place;
            if (place < HeardProperties || place > HeardWindow)
                place = HeardProperties;

            var view = new LastHeardView { ContextMenuStrip = LastHeardContextMenu() };
            view.ColumnWidths = _settings.last_heard_columns;
            view.ColumnWidthsChanged += () =>
            {
                _settings.last_heard_columns = view.ColumnWidths;
                if (view.Dock == DockStyle.Right)
                    view.Width = view.FullWidth;
                SaveLastHeardPlace();
            };
            view.StatisticsRequested += ShowStatistics;
            _heard_view = view;

            // right of the spectrum: where the spectrum is; without one the list goes to the Properties
            Control beside = batc_spectrum != null ? spectrum.Parent : null;
            if (place == HeardSpectrum && beside != null)
            {
                view.Dock = DockStyle.Right;
                view.Width = view.FullWidth;
                beside.Controls.Add(view);
                view.SendToBack();      // docks first, the spectrum fills what is left
            }
            else if (place == HeardWindow)
            {
                _heard_window = NewLastHeardWindow(view);
                _heard_window.Show(this);
            }
            else
            {
                view.MakeCollapsible(_settings.last_heard_collapsed);
                view.CollapsedChanged += () =>
                {
                    _settings.last_heard_collapsed = view.Collapsed;
                    view.Height = view.FullHeight;
                    SaveLastHeardPlace();
                };
                view.Dock = DockStyle.Bottom;
                view.Height = view.FullHeight;
                splitContainer1.Panel1.Controls.Add(view);
                view.SendToBack();
                ShowLastHeardOnItsTab();
            }
        }

        // below the Properties only with the Properties tab (several boards: "Properties-Pro", ...)
        private void ShowLastHeardOnItsTab()
        {
            if (_heard_view != null && _heard_view.Parent == splitContainer1.Panel1)
                _heard_view.Visible = tabControl1.SelectedTab?.Text.StartsWith("Properties") != false;
        }

        // at once, not only when OpenReceiver ends
        private void SaveLastHeardPlace()
        {
            if (_settings_save && !_settings.no_save_on_exit)
                _settingsManager.SaveSettings(_settings);
        }

        private void RemoveLastHeard()
        {
            if (_heard_window != null)
            {
                Form window = _heard_window;
                _heard_window = null;
                window.Close();
                window.Dispose();
            }
            if (_heard_view != null)
            {
                _heard_view.Parent?.Controls.Remove(_heard_view);
                _heard_view.Dispose();
                _heard_view = null;
            }
        }

        private ContextMenuStrip LastHeardContextMenu()
        {
            var menu = new ContextMenuStrip();
            for (int place = HeardProperties; place <= HeardWindow; place++)
            {
                int chosen = place;
                var item = new ToolStripMenuItem(HeardPlaces[place - 1]) { Checked = place == _settings.last_heard_place };
                // later: the list and this menu are made new for the new place
                item.Click += (s, e) => BeginInvoke((Action)(() => PlaceLastHeard(chosen)));
                menu.Items.Add(item);
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Automatic column widths", null, (s, e) =>
            {
                _settings.last_heard_columns = null;
                BeginInvoke((Action)(() => PlaceLastHeard(_settings.last_heard_place)));
            }));
            menu.Items.Add(new ToolStripMenuItem("Statistics...", null, (s, e) => ShowStatistics()));
            menu.Items.Add(new ToolStripMenuItem("Clear the list", null, (s, e) => LastHeardList.Shared.Clear()));
            return menu;
        }

        private Form NewLastHeardWindow(LastHeardView view)
        {
            var window = new Form
            {
                Text = "OpenReceiver - Last Heard", Icon = Icon, BackColor = view.BackColor, ShowInTaskbar = false,
                FormBorderStyle = FormBorderStyle.SizableToolWindow, StartPosition = FormStartPosition.Manual,
                MinimumSize = new Size(260, 160)
            };
            window.ClientSize = new Size(Math.Max(240, _settings.last_heard_window_width > 0 ? _settings.last_heard_window_width : view.FullWidth),
                Math.Max(120, _settings.last_heard_window_height > 0 ? _settings.last_heard_window_height : view.FullHeight));

            // only where a screen is, else in the middle of the main window
            var wanted = new Rectangle(_settings.last_heard_window_x, _settings.last_heard_window_y, window.Width, window.Height);
            bool on_screen = false;
            foreach (Screen screen in Screen.AllScreens)
                on_screen |= (_settings.last_heard_window_x != -1 || _settings.last_heard_window_y != -1) && screen.WorkingArea.IntersectsWith(wanted);
            window.Location = on_screen ? wanted.Location : new Point(Left + (Width - window.Width) / 2, Top + (Height - window.Height) / 2);

            view.Dock = DockStyle.Fill;
            window.Controls.Add(view);

            EventHandler remember = (s, e) =>
            {
                if (!window.Visible || window.WindowState != FormWindowState.Normal)
                    return;
                _settings.last_heard_window_x = window.Left;
                _settings.last_heard_window_y = window.Top;
                _settings.last_heard_window_width = window.ClientSize.Width;
                _settings.last_heard_window_height = window.ClientSize.Height;
            };
            window.Move += remember;
            window.Resize += remember;
            window.ResizeEnd += (s, e) => SaveLastHeardPlace();    // the end of moving or sizing with the mouse
            window.HandleCreated += (s, e) => DarkTheme.ApplyDialog(window);
            // closed by hand: the list goes back below the Properties (with the main window it keeps its place for the next start)
            window.FormClosing += (s, e) =>
            {
                if (e.CloseReason == CloseReason.UserClosing && _heard_window == window)
                {
                    _heard_window = null;
                    _heard_view = null;
                    BeginInvoke((Action)(() => PlaceLastHeard(HeardProperties)));
                }
            };
            return window;
        }
    }
}
