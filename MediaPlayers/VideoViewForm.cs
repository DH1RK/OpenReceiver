using LibVLCSharp.Shared;
using opentuner.MediaSources;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace opentuner
{
    public partial class VideoViewForm : Form
    {
        private OTSource _video_source;
        private int _device_id;
        private string _title;

        public VideoViewForm(Control video_control, String title, int device_id, OTSource video_source, Control[] extra_controls)
        {
            InitializeComponent();

            _video_source = video_source;
            _title = title;
            _device_id = device_id;

            this.Text = title;


            foreach (Control control in extra_controls)
            {
                Controls.Add(control);
            }

            Controls.Add(video_control);
        }

        private MainSettings _settings;

        // The window of a tuner comes back where it was and as large (#383); call before Show. The values are saved with the
        // settings when OpenReceiver ends.
        public void KeepPlace(MainSettings settings)
        {
            if (_device_id < 0 || _device_id >= 12)
                return;
            if (settings.video_window_places == null || settings.video_window_places.Length < 12)
                Array.Resize(ref settings.video_window_places, 12);
            _settings = settings;

            int[] place = settings.video_window_places[_device_id];
            if (place == null || place.Length < 5 || place[2] < 200 || place[3] < 120)
                return;

            Size = new Size(place[2], place[3]);
            var wanted = new Rectangle(place[0], place[1], Width, Height);
            // only where a screen is: a monitor that is gone does not hide the window
            if (Screen.AllScreens.Any(screen => screen.WorkingArea.IntersectsWith(wanted)))
            {
                StartPosition = FormStartPosition.Manual;
                Location = wanted.Location;
            }
            if (place[4] == 1)
                WindowState = FormWindowState.Maximized;
        }

        // what is stored: the normal bounds (also while maximised or minimised) and whether it is maximised
        private void Remember()
        {
            if (_settings == null || !IsHandleCreated || !Visible)
                return;
            Rectangle bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            if (bounds.Width < 200 || bounds.Height < 120)
                return;
            _settings.video_window_places[_device_id] = new[] { bounds.X, bounds.Y, bounds.Width, bounds.Height, WindowState == FormWindowState.Maximized ? 1 : 0 };
        }

        protected override void OnMove(EventArgs e) { base.OnMove(e); Remember(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Remember(); }
        protected override void OnFormClosing(FormClosingEventArgs e) { Remember(); base.OnFormClosing(e); }

    }
}
