using System;
using System.Drawing;
using System.Windows.Forms;
using opentuner.MediaPlayers;
using opentuner.MediaSources.Minitiouner;

namespace opentuner
{
    // The audio settings of the receiver ("AUD" in the tuner bar, #357): the volume scale of the slider and one volume for all tuners.
    // The sliders are the ones of the properties. The scale takes effect at once, the volume for all tuners when the slider is let go.
    internal sealed class AudioForm : Form
    {
        private readonly MainSettings _settings;
        private readonly Action _changed;
        private readonly CheckBox _db_scale;
        private readonly SpectrumSlider _range;
        private readonly SpectrumSlider _max_level;
        private readonly SpectrumSlider _all_volume;
        private readonly CheckBox _alc_on;
        private readonly SpectrumSlider _alc_target;
        private readonly SpectrumSlider _alc_boost;
        private readonly SpectrumSlider _alc_ceiling;
        private readonly Label _alc_target_text;
        private readonly Label _alc_boost_text;
        private readonly Label _alc_ceiling_text;
        private readonly Label _range_text;
        private readonly Label _max_text;
        private readonly Label _all_text;
        private readonly Label _example;

        public AudioForm(MainSettings settings, Action changed, Action<int> all_tuners_volume)
        {
            _settings = settings;
            _changed = changed;

            Text = "Audio (AUD)";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Font = new Font("Segoe UI", 9F);
            ClientSize = new Size(460, 470);

            var note = new Label
            {
                Left = 12, Top = 10, Width = 436, Height = 60, AutoSize = false,
                Text = "The volume slider (0 to 100 %) normally is linear in the amplitude: the lower quarter covers 28 dB, the upper three quarters only 12 dB. "
                    + "On the dB scale every step of the slider is the same number of dB. This works with the FFMPEG player."
            };
            _db_scale = new CheckBox { Left = 12, Top = 74, Width = 436, Text = "dB scale for the volume slider", Checked = settings.audio_db_scale };

            _range = Row("Range :", 108, AudioCurve.MinRangeDb, AudioCurve.MaxRangeDb, settings.audio_range_db, out _range_text);
            _max_level = Row("Level at 100 % :", 140, AudioCurve.MinMaxLevelDb, AudioCurve.MaxMaxLevelDb, settings.audio_max_level_db, out _max_text);
            _example = new Label { Left = 12, Top = 176, Width = 436, Height = 18, AutoSize = false };

            _alc_on = new CheckBox { Left = 12, Top = 208, Width = 436, Text = "ALC: level control (normaliser and limiter, FFMPEG player)", Checked = settings.audio_alc_on };
            _alc_target = Row("Target level :", 240, AudioAlc.MinTargetDb, AudioAlc.MaxTargetDb, settings.audio_alc_target_db, out _alc_target_text);
            _alc_boost = Row("Max boost :", 272, AudioAlc.MinBoostDb, AudioAlc.MaxBoostDb, settings.audio_alc_boost_db, out _alc_boost_text);
            _alc_ceiling = Row("Ceiling :", 304, AudioAlc.MinCeilingDb, AudioAlc.MaxCeilingDb, settings.audio_alc_ceiling_db, out _alc_ceiling_text);
            var alc_hint = new Label { Left = 12, Top = 336, Width = 436, Height = 34, AutoSize = false, ForeColor = Color.Silver,
                Text = "The normaliser brings every station to the target level (it may raise a quiet one by the max boost), the limiter keeps the loud ones under the ceiling." };

            _all_volume = Row("All tuners :", 380, 0, 100, settings.audio_all_volume, out _all_text);
            var hint = new Label { Left = 12, Top = 410, Width = 436, Height = 20, AutoSize = false, Text = "One volume for every tuner: all tuners get it when you let go; muted ones stay muted." };
            var close = new Button { Text = "Close", Left = 364, Top = 436, Width = 84, Height = 26, DialogResult = DialogResult.Cancel };

            Controls.AddRange(new Control[] { note, _db_scale, _example, _alc_on, alc_hint, hint, close });
            CancelButton = close;
            DarkTheme.ApplyDialog(this);

            _db_scale.CheckedChanged += (s, e) => Apply();
            _alc_on.CheckedChanged += (s, e) => ApplyAlc();
            // the filters of the ALC take new values only when the chain is built again: when the slider is let go (or the wheel stops it)
            foreach (SpectrumSlider slider in new[] { _alc_target, _alc_boost, _alc_ceiling })
            {
                slider.ValueChanged += (s, e) => ShowValues();
                slider.MouseUp += (s, e) => ApplyAlc();
                WheelSteps(slider, up => 2 * up, ApplyAlc);
            }
            _range.ValueChanged += (s, e) => Apply();
            _max_level.ValueChanged += (s, e) => Apply();
            _all_volume.ValueChanged += (s, e) =>
            {
                _settings.audio_all_volume = _all_volume.Value;
                ShowValues();
            };
            _all_volume.MouseUp += (s, e) => all_tuners_volume?.Invoke(_all_volume.Value);
            _alc_target.Enabled = _alc_boost.Enabled = _alc_ceiling.Enabled = _alc_on.Checked;

            // the mouse wheel: 2 dB per notch (the volume of all tuners in the steps of the volume scale, set at once)
            WheelSteps(_range, up => 2 * up);
            WheelSteps(_max_level, up => 2 * up);
            WheelSteps(_all_volume, up =>
            {
                int next = up > 0 ? opentuner.Utilities.VolumeSteps.Up(_all_volume.Value) : opentuner.Utilities.VolumeSteps.Down(_all_volume.Value);
                return Math.Max(0, Math.Min(100, next)) - _all_volume.Value;
            }, () => all_tuners_volume?.Invoke(_all_volume.Value));
            Apply();
        }

        // the wheel moves the slider by the change that `step` gives for a notch up (+1) or down (-1)
        private static void WheelSteps(SpectrumSlider slider, Func<int, int> step, Action done = null)
        {
            slider.MouseWheel += (s, e) =>
            {
                if (e is HandledMouseEventArgs handled)
                    handled.Handled = true;
                if (e.Delta == 0)
                    return;

                int value = Math.Max(slider.Minimum, Math.Min(slider.Maximum, slider.Value + step(e.Delta > 0 ? 1 : -1)));
                if (value != slider.Value)
                {
                    slider.Value = value;
                    done?.Invoke();
                }
            };
        }

        // a row like the volume of the properties: the name, the slider, the value behind it
        private SpectrumSlider Row(string title, int top, int min, int max, int value, out Label value_label)
        {
            var name = new Label { Left = 12, Top = top, Width = 130, Height = SpectrumSlider.StandardHeight, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Text = title };
            var slider = new SpectrumSlider { Left = 146, Top = top, Width = 230, Height = SpectrumSlider.StandardHeight, Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, value)) };
            value_label = new Label { Left = 382, Top = top, Width = 70, Height = SpectrumSlider.StandardHeight, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
            Controls.AddRange(new Control[] { name, slider, value_label });
            return slider;
        }

        private static string Db(int value) => (value > 0 ? "+" : "") + value + " dB";

        private void ApplyAlc()
        {
            _settings.audio_alc_on = _alc_on.Checked;
            _settings.audio_alc_target_db = _alc_target.Value;
            _settings.audio_alc_boost_db = _alc_boost.Value;
            _settings.audio_alc_ceiling_db = _alc_ceiling.Value;
            AudioAlc.Configure(_settings.audio_alc_on, _settings.audio_alc_target_db, _settings.audio_alc_boost_db, _settings.audio_alc_ceiling_db);
            _alc_target.Enabled = _alc_boost.Enabled = _alc_ceiling.Enabled = _alc_on.Checked;
            ShowValues();
            _changed?.Invoke();
        }

        private void ShowValues()
        {
            _alc_target_text.Text = Db(_alc_target.Value);
            _alc_boost_text.Text = Db(_alc_boost.Value);
            _alc_ceiling_text.Text = Db(_alc_ceiling.Value);
            _range_text.Text = _range.Value + " dB";
            _max_text.Text = (_max_level.Value > 0 ? "+" : "") + _max_level.Value + " dB";
            _all_text.Text = _all_volume.Value + " %";
            _example.Text = "Slider 100 %: " + AudioCurve.Text(100) + "    50 %: " + AudioCurve.Text(50) + "    25 %: " + AudioCurve.Text(25) + "    5 %: " + AudioCurve.Text(5) + "    1 %: " + AudioCurve.Text(1);
        }

        private void Apply()
        {
            _settings.audio_db_scale = _db_scale.Checked;
            _settings.audio_range_db = _range.Value;
            _settings.audio_max_level_db = _max_level.Value;
            _range.Enabled = _max_level.Enabled = _db_scale.Checked;
            AudioCurve.Configure(_settings.audio_db_scale, _settings.audio_range_db, _settings.audio_max_level_db);
            ShowValues();
            _changed?.Invoke();
        }
    }
}
