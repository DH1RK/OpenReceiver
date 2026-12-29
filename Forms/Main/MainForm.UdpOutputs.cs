using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Windows.Forms;
using Serilog;

namespace opentuner
{
    // Fixed UDP outputs for OBS, vMix and others (#520, Main Settings "Output list"): every output has its own target and is
    // fed by one tuner, chosen in the right click menu of the video. Changing that tunes nothing, and the output follows its
    // station when it is moved with the mouse. The UDP stream per tuner is off in this mode.
    public partial class MainForm
    {
        // the outputs as they are set now go to the streamers and the info lines
        private void ApplyUdpOutputs()
        {
            for (int tuner = 0; tuner < _ts_streamers.Count; tuner++)
            {
                var targets = new List<IPEndPoint>();
                var numbers = new List<int>();
                foreach (int output in OutputsOfTuner(tuner))
                {
                    if (IPAddress.TryParse(_settings.udp_output_hosts[output], out IPAddress address)
                        && _settings.udp_output_ports[output] > 0 && _settings.udp_output_ports[output] <= 65535)
                    {
                        targets.Add(new IPEndPoint(address, _settings.udp_output_ports[output]));
                        numbers.Add(output + 1);
                    }
                }

                _ts_streamers[tuner].SetOutputs(targets.ToArray());
                if (tuner < info_display.Count && info_display[tuner] != null)
                    info_display[tuner].Outputs = numbers.Count > 0 ? "U" + string.Join(",", numbers) : "";
            }
        }

        private IEnumerable<int> OutputsOfTuner(int tuner) => _settings.udp_output_list
            ? Enumerable.Range(0, _settings.udp_output_on.Length).Where(i => _settings.udp_output_on[i] && _settings.udp_output_tuner[i] == tuner)
            : Enumerable.Empty<int>();

        private void SetOutputTuner(int output, int tuner)
        {
            _settings.udp_output_tuner[output] = tuner;
            Log.Information("UDP output " + (output + 1) + (tuner < 0 ? ": off" : ": tuner " + (tuner + 1)));
        }

        private void UdpOutputsChanged()
        {
            ApplyUdpOutputs();
            if (_settings_save && !_settings.no_save_on_exit)
                _settingsManager.SaveSettings(_settings);
        }

        // U key, UDP button: the tuner takes the first free output, or gives back the ones it feeds
        private void ToggleUdpOutputOfTuner(int tuner)
        {
            var own = OutputsOfTuner(tuner).ToList();
            if (own.Count > 0)
            {
                foreach (int output in own)
                    SetOutputTuner(output, -1);
            }
            else
            {
                int free = NextFreeOutput();
                if (free < 0)
                {
                    Log.Information("UDP output: none is free for tuner " + (tuner + 1) + ", choose one in the menu of the video");
                    return;
                }
                SetOutputTuner(free, tuner);
            }

            UdpOutputsChanged();
        }

        // -1 if every ticked output is fed by a tuner
        private int NextFreeOutput()
        {
            int count = videoSource.GetVideoSourceCount();
            return Enumerable.Range(0, _settings.udp_output_on.Length)
                .Where(i => _settings.udp_output_on[i] && (_settings.udp_output_tuner[i] < 0 || _settings.udp_output_tuner[i] >= count))
                .DefaultIfEmpty(-1).First();
        }

        private void AddUdpOutputMenu(ContextMenuStrip menu, int video_nr)
        {
            if (!_settings.udp_output_list || video_nr >= _ts_streamers.Count)
                return;

            menu.Items.Add(new ToolStripMenuItem("UDP outputs") { Enabled = false });
            int free = NextFreeOutput();
            var next = new ToolStripMenuItem("Start next free UDP output") { Enabled = free >= 0, ShortcutKeyDisplayString = "U" };
            next.Click += (s, e) =>
            {
                SetOutputTuner(free, video_nr);
                UdpOutputsChanged();
            };
            menu.Items.Add(next);
            for (int i = 0; i < _settings.udp_output_on.Length; i++)
            {
                if (!_settings.udp_output_on[i])
                    continue;

                int output = i;
                int tuner = _settings.udp_output_tuner[output];
                string text = "Output " + (output + 1) + " (port " + _settings.udp_output_ports[output] + ")"
                    + (tuner >= 0 && tuner != video_nr ? ", now tuner " + (tuner + 1) : "");
                var item = new ToolStripMenuItem(text) { Checked = tuner == video_nr };
                item.Click += (s, e) =>
                {
                    SetOutputTuner(output, _settings.udp_output_tuner[output] == video_nr ? -1 : video_nr);
                    UdpOutputsChanged();
                };
                menu.Items.Add(item);
            }
            menu.Items.Add(new ToolStripSeparator());
        }

        // a station was moved, swapped or inserted: its outputs go with it (origin_of: new tuner -> the one it came from)
        private void MoveUdpOutputs(Dictionary<int, int> origin_of)
        {
            var new_tuner = new Dictionary<int, int>();
            foreach (var pair in origin_of)
                new_tuner[pair.Value] = pair.Key;

            bool changed = false;
            for (int output = 0; output < _settings.udp_output_tuner.Length; output++)
            {
                if (new_tuner.TryGetValue(_settings.udp_output_tuner[output], out int tuner) && tuner != _settings.udp_output_tuner[output])
                {
                    SetOutputTuner(output, tuner);
                    changed = true;
                }
            }

            if (changed)
                UdpOutputsChanged();
        }
    }
}
