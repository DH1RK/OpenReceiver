using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Serilog;

namespace opentuner
{
    // Click a video, hold and drag it onto another tuner (a video or a tile of the tuner bar), #438 and #521:
    //   drag          move: the station goes to the target, the first tuner becomes free
    //   Shift + drag  swap: the two tuners exchange their stations
    //   Ctrl + drag   insert: the station goes to the target, the stations in its way shift by one up to the next free tuner
    // Volume, mute, balance, the station text (TELE) and the fixed UDP outputs (#520) go with the station; the UDP stream of
    // the tuner, recording and RF input stay with the tuner. Esc cancels.
    public partial class MainForm
    {
        private const int DragHoldMs = 500;     // a short click with a slip of the mouse is not a drag

        private enum DragMode { Move, Swap, Insert }

        // what one drag does: the tuners that get a station and the tuner that is stopped afterwards (-1 = none)
        private sealed class DragPlan
        {
            public readonly List<(int Tuner, int Origin, uint Frequency, uint SymbolRate, bool Held)> Tunes = new List<(int, int, uint, uint, bool)>();
            public int Stop = -1;
            public string Refused;
        }

        private int _drag_from = -1;
        private int _drag_over = -1;
        private Point _drag_start;
        private DateTime _drag_pressed;
        private bool _drag_moved;
        private System.Windows.Forms.Timer _drag_timer;
        private TunerDragHint _drag_hint;

        private void video_player_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || _fullscreen_form != null || videoSource == null)
                return;

            if (videoSource.GetVideoSourceCount() < 2 || !(((Control)sender).Tag is int nr) || !videoSource.TryGetStation(nr, out _, out _))
                return;

            CancelVideoDrag();
            _drag_from = nr;
            _drag_start = Cursor.Position;
            _drag_pressed = DateTime.UtcNow;

            // a timer instead of the mouse events: the same for all three players, and the button release is never missed
            _drag_timer = new System.Windows.Forms.Timer { Interval = 30 };
            _drag_timer.Tick += (s, ev) => VideoDragTick();
            _drag_timer.Start();
        }

        private void VideoDragTick()
        {
            bool released = (MouseButtons & MouseButtons.Left) == 0;
            if ((DateTime.UtcNow - _drag_pressed).TotalMilliseconds < DragHoldMs)
            {
                if (released)
                    CancelVideoDrag();      // a click
                return;
            }

            Point position = Cursor.Position;
            Size threshold = SystemInformation.DragSize;
            if (Math.Abs(position.X - _drag_start.X) > threshold.Width || Math.Abs(position.Y - _drag_start.Y) > threshold.Height)
                _drag_moved = true;

            int target = TunerUnderMouse(position);
            if (target == _drag_from || target >= videoSource?.GetVideoSourceCount())
                target = -1;

            DragMode mode = ModifierKeys == Keys.Shift ? DragMode.Swap : ModifierKeys == Keys.Control ? DragMode.Insert : DragMode.Move;

            if (released)
            {
                int from = _drag_from;
                bool moved = _drag_moved;
                CancelVideoDrag();
                if (moved && target >= 0)
                    DropStation(mode, from, target);
                return;
            }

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
            _drag_hint.ShowAt(position, DragText(mode, _drag_from, target), this);
        }

        // a video, else a tile of the tuner bar (with "Dyn" a free tuner has no video)
        private int TunerUnderMouse(Point position)
        {
            int video = VideoUnderMouse(position);
            if (video >= 0)
                return video;

            int tile = _tuner_bar?.TunerAt(position) ?? -1;
            return tile >= 0 ? tile : _tuner_bar_row?.TunerAt(position) ?? -1;
        }

        private string DragText(DragMode mode, int from, int target)
        {
            if (target < 0)
                return "Tuner " + (from + 1) + ": drop on another tuner\nShift: swap, Ctrl: insert, Esc: cancel";

            DragPlan plan = PlanDrag(mode, from, target);
            if (plan.Refused != null)
                return plan.Refused;

            switch (mode)
            {
                case DragMode.Swap:
                    return "Swap tuner " + (from + 1) + " and " + (target + 1);
                case DragMode.Insert:
                    return "Insert tuner " + (from + 1) + " at " + (target + 1) + (plan.Tunes.Count > 1 ? ", " + (plan.Tunes.Count - 1) + " shift" : "");
                default:
                    return "Move tuner " + (from + 1) + " to " + (target + 1) + (videoSource.TryGetStation(target, out _, out _) ? ", replaces its station" : "");
            }
        }

        private DragPlan PlanDrag(DragMode mode, int from, int target)
        {
            var plan = new DragPlan();
            if (videoSource == null || !videoSource.TryGetStation(from, out uint frequency, out uint symbol_rate))
            {
                plan.Refused = "Tuner " + (from + 1) + " has no station";
                return plan;
            }

            // taken before anything is tuned or stopped: the stop releases the tuner
            bool held = batc_spectrum?.IsHeld(from) == true;

            if (mode == DragMode.Swap && videoSource.TryGetStation(target, out uint other_frequency, out uint other_symbol_rate))
            {
                plan.Tunes.Add((target, from, frequency, symbol_rate, held));
                plan.Tunes.Add((from, target, other_frequency, other_symbol_rate, batc_spectrum?.IsHeld(target) == true));
            }
            else if (mode == DragMode.Insert)
            {
                // the way from the target towards the first tuner, up to the next free one (the first tuner is free itself)
                int step = from > target ? 1 : -1;
                int end = target;
                while (end != from && videoSource.TryGetStation(end, out _, out _))
                    end += step;

                for (int nr = end; nr != target; nr -= step)
                {
                    videoSource.TryGetStation(nr - step, out uint f, out uint sr);
                    plan.Tunes.Add((nr, nr - step, f, sr, batc_spectrum?.IsHeld(nr - step) == true));
                }
                plan.Tunes.Add((target, from, frequency, symbol_rate, held));
                if (end != from)
                    plan.Stop = from;
            }
            else
            {
                // move, and a swap with a free tuner
                plan.Tunes.Add((target, from, frequency, symbol_rate, held));
                plan.Stop = from;
            }

            // of the sources with several tuners only the PicoTuner over Ethernet cannot stop one
            if (plan.Stop >= 0 && !videoSource.CanStopTuner(plan.Stop))
                plan.Refused = "Not allowed with PicoTuner";

            var changed = new List<int>();
            foreach (var tune in plan.Tunes)
                changed.Add(tune.Tuner);
            if (plan.Stop >= 0)
                changed.Add(plan.Stop);

            foreach (int nr in changed)
            {
                if (videoSource.IsRecording(nr) == true)
                    plan.Refused = "Tuner " + (nr + 1) + " is recording";
            }

            return plan;
        }

        private void DropStation(DragMode mode, int from, int target)
        {
            DragPlan plan = PlanDrag(mode, from, target);
            if (plan.Refused != null)
            {
                Log.Information(mode + " station: " + plan.Refused);
                return;
            }

            Log.Information(mode + " station: tuner " + (from + 1) + " -> " + (target + 1) + ", " + plan.Tunes.Count + " tuned"
                + (plan.Stop >= 0 ? ", tuner " + (plan.Stop + 1) + " stopped" : ""));

            // before the tuning: a player that starts again takes the stored volume and mute
            MoveTunerSettings(plan);

            foreach (var tune in plan.Tunes)
                videoSource.SetFrequency(tune.Tuner, tune.Frequency, tune.SymbolRate, true);

            if (plan.Stop >= 0)
                videoSource.StopTuner(plan.Stop);

            foreach (var tune in plan.Tunes)
            {
                if (batc_spectrum != null && batc_spectrum.IsInSpectrum(tune.Frequency))
                    batc_spectrum.MarkTuner(tune.Tuner, tune.Frequency, tune.SymbolRate);
                batc_spectrum?.TakeOver(tune.Tuner, tune.Held);
            }

            HighlightTuner(target);
        }

        // Volume, mute, balance and TELE go with the stations. A tuner that gives its station away without getting one takes
        // over what is left, so nothing is lost.
        private void MoveTunerSettings(DragPlan plan)
        {
            var origin_of = new Dictionary<int, int>();
            foreach (var tune in plan.Tunes)
                origin_of[tune.Tuner] = tune.Origin;

            var involved = new SortedSet<int>(origin_of.Keys);
            involved.UnionWith(origin_of.Values);

            var left_tuners = new Queue<int>();
            var left_origins = new Queue<int>();
            foreach (int nr in involved)
            {
                if (!origin_of.ContainsKey(nr))
                    left_tuners.Enqueue(nr);
                if (!origin_of.ContainsValue(nr))
                    left_origins.Enqueue(nr);
            }
            while (left_tuners.Count > 0 && left_origins.Count > 0)
                origin_of[left_tuners.Dequeue()] = left_origins.Dequeue();

            MoveUdpOutputs(origin_of);

            // read all first. A muted tuner is switched on for that: only then it tells its volume.
            var settings = new Dictionary<int, (bool? Muted, int Volume, int Balance, Utilities.StationTextOverlay.State_ Text)>();
            foreach (int nr in involved)
            {
                bool? muted = videoSource.IsMuted(nr);
                if (muted == true)
                    videoSource.ToggleMute(nr);
                settings[nr] = (muted, videoSource.GetVolume(nr), videoSource.GetBalance(nr),
                    nr < _text_overlays.Count ? _text_overlays[nr]?.Save() : null);
            }

            foreach (var pair in origin_of)
            {
                int nr = pair.Key;
                var from = settings[pair.Value];

                if (from.Muted.HasValue && from.Volume >= 0 && videoSource.GetVolume(nr) >= 0)
                {
                    videoSource.UpdateVolume(nr, from.Volume - videoSource.GetVolume(nr));
                    if (videoSource.IsMuted(nr).HasValue && videoSource.IsMuted(nr) != from.Muted)
                        videoSource.ToggleMute(nr);
                }

                if (videoSource.SupportsBalance(nr))
                    videoSource.SetBalance(nr, from.Balance);

                if (from.Text != null && nr < _text_overlays.Count && _text_overlays[nr] != null)
                {
                    _text_overlays[nr].Restore(from.Text);
                    ShowTeleState(nr);
                }

                if (nr < info_display.Count && info_display[nr] != null)
                    info_display[nr].SetVolume(videoSource.GetVolume(nr));
            }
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
