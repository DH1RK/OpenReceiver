using opentuner.ExtraFeatures.DjConsole;
using opentuner.MediaPlayers;
using opentuner.Utilities;
using Serilog;
using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace opentuner
{
    // What the controls of the DJ console do (#512). The pads choose the active tuner (1 to 8), the other controls act on it. The
    // console has no Shift button, so a button's second function is a long press. Used are the pads, Cue, Sync, headphone, tempo
    // slider and level knob of the left deck, Load, Master Level and the browse encoder; Cue Level and the right Play button belong
    // to OpenTransmitter.
    public partial class MainForm
    {
        private DjConsole _dj;
        private System.Windows.Forms.Timer _dj_timer;

        private const int DjTickMs = 25;
        private const int DjLongPressMs = 600;

        // buttons that are held: status << 8 | note, since when, and whether the long press has been run
        private readonly Dictionary<int, (long Since, bool Done)> _dj_held = new Dictionary<int, (long, bool)>();

        private readonly Dictionary<int, int> _dj_values = new Dictionary<int, int>();   // the controllers moved since the last tick

        private void StartDjConsole()
        {
            if (!_settings.dj_console_enabled || _dj != null)
                return;

            _dj = DjConsole.Open(out string problem);
            if (_dj == null)
            {
                Log.Warning("DJ console: " + problem);
                BeginInvoke(new Action(() => MessageBox.Show(this, problem, "DJ console", MessageBoxButtons.OK, MessageBoxIcon.Warning)));
                return;
            }

            Log.Information("DJ console: connected");
            _dj_timer = new System.Windows.Forms.Timer { Interval = DjTickMs };
            _dj_timer.Tick += DjTick;
            _dj_timer.Start();
        }

        private void StopDjConsole()
        {
            _dj_timer?.Stop();
            _dj_timer?.Dispose();
            _dj_timer = null;

            _dj?.Dispose();
            _dj = null;
        }

        private void DjTick(object sender, EventArgs e)
        {
            if (_dj == null || _closing)
                return;

            long now = Environment.TickCount64;

            while (_dj.Received.TryDequeue(out DjConsole.Message message))
                DjMessage(message, now);

            if (videoSource == null)
                return;

            foreach (var value in _dj_values)
                DjController(value.Key >> 8, value.Key & 0xFF, value.Value);
            _dj_values.Clear();

            foreach (int key in new List<int>(_dj_held.Keys))
            {
                var held = _dj_held[key];
                if (!held.Done && now - held.Since >= DjLongPressMs && DjPress(key >> 8, key & 0xFF, true))
                    _dj_held[key] = (held.Since, true);
            }

            DjLeds();
        }

        private void DjMessage(DjConsole.Message message, long now)
        {
            int kind = message.Status & 0xF0;
            int channel = message.Status & 0x0F;

            if (kind == 0xB0)
            {
                // the browse encoder reports steps: 1.. = right, ..127 = left
                if (message.Data1 == 0x00 && channel == 0x0F)
                    batc_spectrum?.BrowseStep(message.Data2 < 64 ? 1 : -1);
                else if (message.Data1 != 0x06)     // the jog wheels have no function
                    _dj_values[(message.Status << 8) | message.Data1] = message.Data2;     // only the newest position counts
                return;
            }

            if (kind != 0x90 && kind != 0x80)
                return;

            int key = ((0x90 | channel) << 8) | message.Data1;
            bool down = kind == 0x90 && message.Data2 > 0;

            Log.Debug("DJ console: " + message);

            // The headphone buttons latch in the console: one press sends "on", the next one "off". Each of the two is a press.
            if (message.Data1 == 0x1B && channel <= 1)
            {
                if (videoSource != null)
                    DjPress(key >> 8, key & 0xFF, false);
                _dj.ForgetLed(key >> 8, key & 0xFF);
                return;
            }

            if (down)
            {
                _dj_held[key] = (now, false);
            }
            else if (_dj_held.TryGetValue(key, out var held))
            {
                _dj_held.Remove(key);
                if (!held.Done && videoSource != null)
                    DjPress(key >> 8, key & 0xFF, false);
                _dj.ForgetLed(key >> 8, key & 0xFF);
            }
        }

        // the tuner selected last (by a pad, a click or a key), the first one if none was yet
        private int DjActiveTuner() => _selected_tuner >= 0 && _selected_tuner < videoSource.GetVideoSourceCount() ? _selected_tuner : 0;

        // A button was pressed short (when let go) or long (while held). False if it has no long function.
        private bool DjPress(int status, int note, bool long_press)
        {
            // pads: status 94 / 95, the note's low digit is the pad, the high one the pad mode (all modes do the same)
            if (status == 0x94 || status == 0x95)
            {
                int pad = note & 0x0F;
                if (pad < 1 || pad > 4)
                    return false;

                int tuner = (status - 0x94) * 4 + pad - 1;
                if (tuner >= videoSource.GetVideoSourceCount())
                    return true;

                if (long_press)
                    ToggleUdpStream(tuner);
                else
                    SelectTuner(tuner);
                return true;
            }

            int active = DjActiveTuner();

            if (status == 0x9F)
            {
                if (long_press)
                    return false;

                if (note == 0x02)                          // Load 1
                    SendSignalReport(active);
                else if (note == 0x06)                      // the browse encoder pressed
                    batc_spectrum?.BrowseTune(active);
                return true;
            }

            if (status == 0x90 && note == 0x1B)             // headphone
            {
                if (videoSource.IsMuted(active).HasValue)
                    ToggleMuteAndShow(active);
                return true;
            }

            if (status != 0x90)
                return false;

            switch (note)
            {
                case 0x01:                                  // Cue
                    if (!CanChangeVideoLayout)
                        return true;
                    if (long_press)
                        ShowLargeVideo(active, true);
                    else if (_large_video == active)
                        ShowVideoGrid();
                    else
                        ShowLargeVideo(active, false);
                    return true;

                case 0x02:                                  // Sync
                    if (long_press)
                        StopDecoder(active);
                    else
                        RetuneTuner(active);
                    return true;
            }

            return false;
        }

        // the knobs and sliders
        private void DjController(int status, int controller, int value)
        {
            if (status == 0xBF && controller == 0x0A)       // Master Level
            {
                _settings.audio_all_volume = value * 100 / 127;
                if (_volume_slider != null)
                    _volume_slider.Value = _settings.audio_all_volume;
                SetAllVolumes(_settings.audio_all_volume);
            }
            else if (status == 0xB0 && controller == 0x16)      // Level: audio left / right of the active tuner
            {
                int tuner = DjActiveTuner();

                // in steps of 5, the middle of the knob is the centre
                int balance = AudioBalance.Clamp((int)Math.Round((value - 64) * 100 / 63.0 / 5) * 5);
                if (videoSource.SupportsBalance(tuner) && videoSource.GetBalance(tuner) != balance)
                    SetVideoBalance(tuner, balance);
            }
            else if (status == 0xB0 && controller == 0x09)      // Tempo slider: volume of the active tuner, up = louder
            {
                DjVolume(DjActiveTuner(), (127 - value) * 100 / 127);
            }
        }

        // the volume of a tuner that is on; a muted one stays muted
        private void DjVolume(int tuner, int volume)
        {
            if (tuner < 0)
                return;

            int current = videoSource.GetVolume(tuner);
            if (current < 0 || current == volume || (videoSource.IsMuted(tuner) == true && !_turned_to_zero.Contains(tuner)))
                return;

            TurnVolume(tuner, volume - current);
            if (volume_display.Count > tuner)
                volume_display[tuner].UpdateVolume(videoSource.GetVolume(tuner));
            if (tuner < info_display.Count && info_display[tuner] != null)
                info_display[tuner].SetVolume(videoSource.GetVolume(tuner));
        }

        // Pads: only the one of the active tuner is lit. Cue = it is large, headphone = it is muted.
        private void DjLeds()
        {
            int active = DjActiveTuner();

            for (int deck = 0; deck < 2; deck++)
            {
                for (int pad = 1; pad <= 4; pad++)
                {
                    bool lit = active == deck * 4 + pad - 1;
                    for (int mode = 0; mode < 4; mode++)
                        _dj.SetLed(0x94 + deck, mode * 0x10 + pad, lit);
                }

                _dj.SetLed(0x90 + deck, 0x1B, deck == 0 && videoSource.IsMuted(active) == true);
                _dj.SetLed(0x90 + deck, 0x00, false);
                _dj.SetLed(0x90 + deck, 0x01, deck == 0 && _large_video == active);
            }
        }
    }
}
