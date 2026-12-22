using System;
using System.Drawing;
using System.Windows.Forms;
using Serilog;

namespace opentuner
{
    // Ctrl + drag a video onto the field of another tuner (#438): the station moves there, replacing what that tuner had,
    // and the first tuner becomes free. UDP stream, volume, mute, balance and RF input stay with the tuner, so the order of
    // the retransmitted channels can be changed. Esc cancels.
    public partial class MainForm
    {
        private int _drag_from = -1;
        private int _drag_over = -1;
        private Point _drag_start;
        private bool _drag_moved;
        private System.Windows.Forms.Timer _drag_timer;
        private TunerDragHint _drag_hint;

        private void video_player_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || ModifierKeys != Keys.Control || _fullscreen_form != null || videoSource == null)
                return;

            if (videoSource.GetVideoSourceCount() < 2 || !(((Control)sender).Tag is int nr) || !videoSource.TryGetStation(nr, out _, out _))
                return;

            CancelVideoDrag();
            _drag_from = nr;
            _drag_start = Cursor.Position;

            // a timer instead of the mouse events: the same for all three players, and the button release is never missed
            _drag_timer = new System.Windows.Forms.Timer { Interval = 30 };
            _drag_timer.Tick += (s, ev) => VideoDragTick();
            _drag_timer.Start();
        }

        private void VideoDragTick()
        {
            Point position = Cursor.Position;
            Size threshold = SystemInformation.DragSize;
            if (Math.Abs(position.X - _drag_start.X) > threshold.Width || Math.Abs(position.Y - _drag_start.Y) > threshold.Height)
                _drag_moved = true;

            int target = VideoUnderMouse(position);
            if (target == _drag_from || target >= videoSource?.GetVideoSourceCount())
                target = -1;

            if ((MouseButtons & MouseButtons.Left) == 0)
            {
                int from = _drag_from;
                bool moved = _drag_moved;
                CancelVideoDrag();
                if (moved && target >= 0)
                    MoveStation(from, target);
                return;
            }

            if (!_drag_moved)
                return;

            Cursor.Current = Cursors.SizeAll;

            if (target != _drag_over)
            {
                _drag_over = target;
                if (target >= 0)
                    HighlightTuner(target);
                else
                    ClearTunerHighlight();
            }

            if (_drag_hint == null)
                _drag_hint = new TunerDragHint();
            _drag_hint.ShowAt(position, DragText(_drag_from, target), this);
        }

        private string DragText(int from, int target)
        {
            // said at once, over the tuner the drag starts on
            if (!videoSource.CanStopTuner(from))
                return NotAllowed;

            if (target < 0)
                return "Tuner " + (from + 1) + ": drop on another tuner (Esc: cancel)";

            string refused = MoveRefused(from, target);
            if (refused != null)
                return refused;

            return "Move tuner " + (from + 1) + " to " + (target + 1);
        }

        // of the sources with several tuners only the PicoTuner over Ethernet cannot stop one
        private const string NotAllowed = "Not allowed with PicoTuner";

        // null if the station can be dragged from the one tuner to the other
        private string MoveRefused(int from, int target)
        {
            // moving has to free the first tuner
            if (!videoSource.CanStopTuner(from))
                return NotAllowed;

            foreach (int nr in new[] { from, target })
            {
                if (videoSource.IsRecording(nr) == true)
                    return "Tuner " + (nr + 1) + " is recording";
            }

            return null;
        }

        private void MoveStation(int from, int target)
        {
            if (videoSource == null || !videoSource.TryGetStation(from, out uint frequency, out uint symbol_rate))
                return;

            string refused = MoveRefused(from, target);
            if (refused != null)
            {
                Log.Information("Move station: " + refused);
                return;
            }

            Log.Information("Move station: tuner " + (from + 1) + " -> " + (target + 1));

            // taken before the stop: the stop releases the tuner
            bool held = batc_spectrum?.IsHeld(from) == true;

            videoSource.SetFrequency(target, frequency, symbol_rate, true);
            videoSource.StopTuner(from);

            if (batc_spectrum != null && batc_spectrum.IsInSpectrum(frequency))
                batc_spectrum.MarkTuner(target, frequency, symbol_rate);
            batc_spectrum?.TakeOver(target, held);

            HighlightTuner(target);
        }

        // false if no video is being dragged
        private bool CancelVideoDrag()
        {
            if (_drag_from < 0)
                return false;

            _drag_from = -1;
            _drag_moved = false;
            _drag_timer?.Dispose();
            _drag_timer = null;
            _drag_hint?.Dispose();
            _drag_hint = null;
            if (_drag_over >= 0)
                ClearTunerHighlight();
            _drag_over = -1;
            return true;
        }

        // The text next to the mouse while a video is dragged: a window of its own, it has to lie over the videos.
        private sealed class TunerDragHint : Form
        {
            private readonly Label _text = new Label();

            public TunerDragHint()
            {
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                AutoSize = true;
                AutoSizeMode = AutoSizeMode.GrowAndShrink;
                BackColor = Color.FromArgb(48, 48, 48);

                _text.AutoSize = true;
                _text.ForeColor = Color.White;
                _text.Padding = new Padding(6, 4, 6, 4);
                Controls.Add(_text);
            }

            // never takes the focus from the main window
            protected override bool ShowWithoutActivation => true;

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= 0x08000000 | 0x00000080;     // WS_EX_NOACTIVATE, WS_EX_TOOLWINDOW
                    return cp;
                }
            }

            public void ShowAt(Point mouse, string text, IWin32Window owner)
            {
                if (_text.Text != text)
                    _text.Text = text;
                Location = new Point(mouse.X + 18, mouse.Y + 18);
                if (!Visible)
                    Show(owner);
            }
        }
    }
}
