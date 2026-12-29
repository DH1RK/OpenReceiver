using opentuner.MediaSources.Minitiouner;
using Serilog;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace opentuner
{
    // The global volume at the right end of the menu bar: a loudspeaker ("Mute all") with a slider (#407). The slider is the volume
    // The volume slider for all tuners: every tuner gets it when the slider is let go, muted ones stay muted. The first press of the loudspeaker mutes every tuner that is on and remembers which ones they were,
    // the next press switches on only those again (if none is remembered, all of them). The right mouse button does the same, and when it switches on it sets the volume of the slider on every tuner again (#489). The symbol is the one of the info line (green loudspeaker, red = all muted).
    public partial class MainForm
    {
        private int _volume_wheel_rest;

        private const string MuteAllSymbolOn = "🔊";    // loudspeaker, as in the info line
        private const string MuteAllSymbolMuted = "\U0001F507";   // muted loudspeaker

        private ToolStripMenuItem _mute_all_item;
        private System.Windows.Forms.Timer _mute_all_timer;
        private SpectrumSlider _volume_slider;
        private readonly ToolTip _volume_tip = new ToolTip { ShowAlways = true };

        // the tuners that were on when "Mute all" was pressed
        private readonly List<int> _mute_all_restore = new List<int>();

        private void BuildGlobalVolumeSlider()
        {
            _volume_slider = new SpectrumSlider { Minimum = 0, Maximum = 100, Width = 130, TabStop = false };
            _volume_slider.ValueChanged += (s, e) =>
            {
                _settings.audio_all_volume = _volume_slider.Value;
                _volume_tip.SetToolTip(_volume_slider, "Volume of all tuners: " + _volume_slider.Value + " % (set when let go; muted tuners stay muted)");
            };
            _volume_slider.MouseUp += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                    SetAllVolumes(_volume_slider.Value);
            };
            _volume_slider.MouseWheel += (s, e) =>
            {
                if (e is HandledMouseEventArgs handled)
                    handled.Handled = true;
                int notches = opentuner.Utilities.VolumeSteps.Notches(ref _volume_wheel_rest, e.Delta);
                if (notches == 0)
                    return;
                _volume_slider.Value = opentuner.Utilities.VolumeSteps.Turn(_volume_slider.Value, notches);
                SetAllVolumes(_volume_slider.Value);
            };

            // right aligned items: the first one added is the rightmost, so this is added before the loudspeaker
            menuStrip1.Items.Add(new ToolStripControlHost(_volume_slider)
            {
                Alignment = ToolStripItemAlignment.Right,
                AutoSize = false,
                Size = new Size(130, SpectrumSlider.StandardHeight),
                Margin = new Padding(0, 0, 4, 0)
            });
        }

        private void BuildMuteAllButton()
        {
            BuildGlobalVolumeSlider();

            _mute_all_item = new ToolStripMenuItem
            {
                Alignment = ToolStripItemAlignment.Right,
                DisplayStyle = ToolStripItemDisplayStyle.Text,
                Font = new Font("Segoe UI Emoji", 12, FontStyle.Bold),
                AutoToolTip = false,
                ToolTipText = "Mute all streams; press again to switch on the ones that were on before. Right click: the same, switching on sets the volume of the slider on every tuner"
            };
            _mute_all_item.Click += (s, e) =>
            {
                if ((e as MouseEventArgs)?.Button != MouseButtons.Right)
                    ToggleMuteAll();
            };
            _mute_all_item.MouseUp += (s, e) =>
            {
                if (e.Button == MouseButtons.Right && ToggleMuteAll())
                    SetAllVolumes(_settings.audio_all_volume);      // switched on: with the volume of the slider (#489)
            };
            menuStrip1.ShowItemToolTips = true;
            menuStrip1.Items.Add(_mute_all_item);

            // the audio is also changed by keys, buttons and the Stream Deck: look at it again and again
            _mute_all_timer = new System.Windows.Forms.Timer { Interval = 500 };
            _mute_all_timer.Tick += (s, e) => UpdateMuteAllButton();
            _mute_all_timer.Start();
            UpdateMuteAllButton();
        }

        // true if no tuner is on (and there is at least one that can be muted)
        private bool AllMuted()
        {
            if (videoSource == null)
                return false;

            bool any_mutable = false;
            for (int i = 0; i < videoSource.GetVideoSourceCount(); i++)
            {
                bool? muted = videoSource.IsMuted(i);
                if (!muted.HasValue)
                    continue;

                any_mutable = true;
                if (!muted.Value)
                    return false;
            }

            return any_mutable;
        }

        // true if it switched tuners on, false if it muted them (or there is no source)
        private bool ToggleMuteAll()
        {
            if (videoSource == null)
            {
                Log.Information("Mute all: no source connected, nothing to do");
                return false;
            }

            int count = videoSource.GetVideoSourceCount();

            var on = new List<int>();
            var states = new List<string>();
            for (int i = 0; i < count; i++)
            {
                bool? is_muted = videoSource.IsMuted(i);
                states.Add((i + 1) + "=" + (is_muted.HasValue ? (is_muted.Value ? "muted" : "on") : "no player"));
                if (is_muted == false)
                    on.Add(i);
            }

            Log.Information("Mute all: tuners " + string.Join(", ", states) + "; " + (on.Count > 0 ? "muting " + on.Count : "switching on again " + _mute_all_restore.Count));

            if (on.Count > 0)
            {
                _mute_all_restore.Clear();
                _mute_all_restore.AddRange(on);

                foreach (int i in on)
                    ToggleMuteAndShow(i);
            }
            else
            {
                // nothing remembered (e.g. all tuners were muted from the start): switch on every tuner that has a player
                var switch_on = new List<int>(_mute_all_restore);
                if (switch_on.Count == 0)
                {
                    for (int i = 0; i < count; i++)
                        switch_on.Add(i);
                }

                foreach (int i in switch_on)
                {
                    if (i < count && videoSource.IsMuted(i) == true)
                        ToggleMuteAndShow(i);
                }

                _mute_all_restore.Clear();
            }

            UpdateMuteAllButton();
            return on.Count == 0;
        }

        private void UpdateMuteAllButton()
        {
            if (_mute_all_item == null)
                return;

            // the value may have been set elsewhere (settings loaded)
            if (_settings != null && _volume_slider != null && !_volume_slider.Capture && _volume_slider.Value != _settings.audio_all_volume)
                _volume_slider.Value = _settings.audio_all_volume;

            bool muted = AllMuted();
            _mute_all_item.Enabled = videoSource != null;
            _mute_all_item.Text = muted ? MuteAllSymbolMuted : MuteAllSymbolOn;
            _mute_all_item.ForeColor = videoSource == null ? Color.Gray : (muted ? Color.IndianRed : Color.LimeGreen);
        }
    }
}
