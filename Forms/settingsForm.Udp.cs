using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;
using opentuner.Utilities;

namespace opentuner
{
    // The UDP targets of all tuners (#386): one port per tuner counted up from the first one, one output for all (only the
    // tuner switched on last streams), or an address and port for each tuner. The table shows where every tuner streams to.
    public partial class settingsForm
    {
        private const int UdpTuners = 12;
        private const int UdpRowTop = 112, UdpRowPitch = 24;
        private const int UdpExtraHeight = 18;      // the frames of players and UDP are that much higher than in the designer

        private RadioButton _udp_one, _udp_single, _udp_each;
        private TextBox _udp_one_host, _udp_one_port;
        private readonly TextBox[] _udp_host = new TextBox[UdpTuners];
        private readonly TextBox[] _udp_port = new TextBox[UdpTuners];
        private readonly CheckBox[] _udp_steady = new CheckBox[UdpTuners];
        private readonly Label[] _udp_target = new Label[UdpTuners];
        private bool _udp_loading;

        // "Output list" (#520): the same table then shows the fixed outputs; the values of the other view are kept here
        private RadioButton _udp_list;
        private bool _udp_showing_list;
        private Label _udp_first_head, _udp_check_head;
        private (string[] Hosts, string[] Ports, bool[] Ticks) _udp_tuner_values, _udp_output_values;

        private FlexCheckBox _status_page;
        private TextBox _status_page_port;
        private TextBox _status_page_callsign;

        private void BuildUdpTargets()
        {
            _udp_loading = true;
            foreach (Control old in groupBox1.Controls)
                old.Visible = false;

            const int status_row = 28;      // the row of the status page below the table (#504)
            groupBox1.Height += UdpExtraHeight + status_row;
            groupBox3.Height += UdpExtraHeight + status_row;
            foreach (Control below in new Control[] { groupBox4, btnSave, btnCancel })
                below.Top += UdpExtraHeight + status_row;
            ClientSize = new Size(ClientSize.Width, ClientSize.Height + status_row);

            var tips = new ToolTip { AutoPopDelay = 30000 };
            string[] hosts = _settings.streamer_udp_hosts;
            int[] ports = _settings.streamer_udp_ports;
            bool one = Enumerable.Range(0, UdpTuners).All(i => hosts[i] == hosts[0] && ports[i] == ports[0] + i);

            bool single = _settings.streamer_udp_exclusive;
            _udp_one = new RadioButton { Text = "One port per tuner", AutoSize = true, Location = new Point(14, 22), Checked = !single && one };
            _udp_single = new RadioButton { Text = "One output, the last U wins", AutoSize = true, Location = new Point(14, 45), Checked = single };
            _udp_each = new RadioButton { Text = "A target for each tuner", AutoSize = true, Location = new Point(14, 68), Checked = !single && !one };
            groupBox1.Controls.Add(_udp_one);
            groupBox1.Controls.Add(_udp_single);
            groupBox1.Controls.Add(_udp_each);
            groupBox1.Controls.Add(new Label { Text = "IP:", AutoSize = true, Location = new Point(238, 26) });
            _udp_one_host = UdpBox(hosts[0], 280, 23, 122, 45);
            groupBox1.Controls.Add(new Label { Text = "Port:", AutoSize = true, Location = new Point(238, 52) });
            _udp_one_port = UdpBox(ports[0].ToString(), 280, 49, 56, 5);
            tips.SetToolTip(_udp_one, "Every tuner streams to this address; tuner 1 uses this port, tuner 2 the next one and so on. Several can stream at once.");
            tips.SetToolTip(_udp_single, "All tuners use the same address and port, but only one streams at a time: U (or the UDP button) on another tuner takes the output over.\n" +
                                         "One input in the other program is enough. Some players have to be restarted when the programme changes.");

            foreach (var head in new (string text, int x)[] { ("Tuner", 14), ("IP address", 62), ("Port", 196), ("Steady", 258), ("Player opens", 308) })
            {
                var label = new Label { Text = head.text, AutoSize = true, Location = new Point(head.x, 92) };
                groupBox1.Controls.Add(label);
                if (head.x == 14)
                    _udp_first_head = label;
                if (head.x == 258)
                    _udp_check_head = label;
            }

            _udp_list = new RadioButton { Text = "Output list (OBS, vMix)", AutoSize = true, Location = new Point(236, 70) };
            groupBox1.Controls.Add(_udp_list);
            tips.SetToolTip(_udp_list, "Fixed outputs, each with its own target; tick the ones in use. Which tuner feeds an output is chosen with a\n" +
                                       "right click on its video (or U: the first free one). Changing that tunes nothing, and an output follows its\n" +
                                       "station when it is moved with the mouse. There is no UDP stream per tuner then.");

            string steady_text = "Steady UDP stream: the stream is on from the start and stays on when the signal is lost or the tuner is stopped (Stop TS).\n" +
                                 "Data is sent only while a signal is received. Switch it off with the UDP button, the U key or a click on the U in the info line.\n" +
                                 "External players do not notice a change of the codec.";
            for (int tuner = 0; tuner < UdpTuners; tuner++)
            {
                int y = UdpRowTop + tuner * UdpRowPitch;
                groupBox1.Controls.Add(new Label { Text = (tuner + 1).ToString(), AutoSize = true, Location = new Point(22, y + 3) });
                _udp_host[tuner] = UdpBox(hosts[tuner], 62, y, 130, 45);
                _udp_port[tuner] = UdpBox(ports[tuner].ToString(), 196, y, 56, 5);
                _udp_steady[tuner] = new FlexCheckBox { Text = "", AutoSize = true, Location = new Point(272, y + 2), Checked = _settings.streamer_udp_steady[tuner] };
                _udp_target[tuner] = new Label { AutoSize = true, Location = new Point(308, y + 3) };
                tips.SetToolTip(_udp_steady[tuner], steady_text);
                int number = tuner;
                _udp_steady[tuner].CheckedChanged += (s, e) => { if (!_udp_showing_list) OnlyOneSteady(number); };
                groupBox1.Controls.Add(_udp_steady[tuner]);
                groupBox1.Controls.Add(_udp_target[tuner]);
            }

            int status_top = UdpRowTop + UdpTuners * UdpRowPitch + 6;
            _status_page = new FlexCheckBox { Text = "Status line for OBS, callsign:", AutoSize = true, Location = new Point(14, status_top + 2),
                                              Checked = _settings.status_page_enabled };
            groupBox1.Controls.Add(_status_page);
            _status_page_callsign = UdpBox(_settings.status_page_callsign, 250, status_top, 80, 12);
            _status_page_callsign.CharacterCasing = CharacterCasing.Upper;
            groupBox1.Controls.Add(new Label { Text = "Port:", AutoSize = true, Location = new Point(338, status_top + 3) });
            _status_page_port = UdpBox(_settings.status_page_port.ToString(), 376, status_top, 36, 5);
            _status_page_port.Width = 38;
            tips.SetToolTip(_status_page_callsign, "Your callsign: /status?own shows the tuner which receives a station of this name.");
            tips.SetToolTip(_status_page, "The info line as a web page for a Browser source in OBS (this PC only).\n" +
                                          "http://127.0.0.1:port/status shows the tuner which streams by UDP,\n" +
                                          "http://127.0.0.1:port/status?own the tuner which receives your callsign.\n" +
                                          "/status?tuner=2 shows a fixed tuner, /status?output=2 the one which feeds output 2 (Output list). " +
                                          "&width=1280 sets the width of the line, &scale=2 enlarges it sharply.");

            _udp_one.CheckedChanged += (s, e) => ShowUdpTargets();
            _udp_single.CheckedChanged += (s, e) => { OnlyOneSteady(-1); ShowUdpTargets(); };
            foreach (TextBox box in new[] { _udp_one_host, _udp_one_port }.Concat(_udp_host).Concat(_udp_port))
                box.TextChanged += (s, e) => ShowUdpTargets();
            _udp_output_values = (_settings.udp_output_hosts.Take(UdpTuners).ToArray(),
                                  _settings.udp_output_ports.Take(UdpTuners).Select(p => p.ToString()).ToArray(),
                                  _settings.udp_output_on.Take(UdpTuners).ToArray());
            _udp_list.CheckedChanged += (s, e) => ShowUdpView(_udp_list.Checked);
            _udp_loading = false;
            ShowUdpTargets();
            if (_settings.udp_output_list)
                _udp_list.Checked = true;
        }

        // the table changes between the tuners and the outputs
        private void ShowUdpView(bool list)
        {
            if (list == _udp_showing_list)
                return;

            var current = (_udp_host.Select(b => b.Text).ToArray(), _udp_port.Select(b => b.Text).ToArray(), _udp_steady.Select(b => b.Checked).ToArray());
            if (_udp_showing_list)
                _udp_output_values = current;
            else
                _udp_tuner_values = current;

            _udp_loading = true;
            _udp_showing_list = list;
            var values = list ? _udp_output_values : _udp_tuner_values;
            for (int row = 0; row < UdpTuners; row++)
            {
                _udp_host[row].Text = values.Hosts[row];
                _udp_port[row].Text = values.Ports[row];
                _udp_steady[row].Checked = values.Ticks[row];
            }
            _udp_first_head.Text = list ? "Out" : "Tuner";
            _udp_check_head.Text = list ? "On" : "Steady";
            _udp_loading = false;
            ShowUdpTargets();
        }

        // the fields are added after DarkTheme.ApplyDialog, so they get the dark style here
        private TextBox UdpBox(string text, int x, int y, int width, int length)
        {
            var box = new TextBox { Text = text, Location = new Point(x, y), Width = width, MaxLength = length, Font = new Font(groupBox1.Font.FontFamily, 9F),
                                    BackColor = DarkTheme.Input, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            groupBox1.Controls.Add(box);
            return box;
        }

        // with one address for all the table shows the result, greyed out; a target used twice is red
        private void ShowUdpTargets()
        {
            if (_udp_loading)
                return;

            _udp_loading = true;
            bool one = _udp_one.Checked, single = _udp_single.Checked;
            _udp_one_host.Enabled = _udp_one_port.Enabled = one || single;
            for (int tuner = 0; tuner < UdpTuners; tuner++)
            {
                _udp_host[tuner].Enabled = _udp_port[tuner].Enabled = _udp_each.Checked || _udp_showing_list;
                if (one || single)
                {
                    _udp_host[tuner].Text = _udp_one_host.Text;
                    _udp_port[tuner].Text = !int.TryParse(_udp_one_port.Text, out int first) ? "" : (single ? first : first + tuner).ToString();
                }
            }
            _udp_loading = false;

            HashSet<int> twice = single ? new HashSet<int>() : DoubleUdpTargets();     // one output: the same target on purpose
            for (int tuner = 0; tuner < UdpTuners; tuner++)
            {
                _udp_target[tuner].Text = "udp://@:" + _udp_port[tuner].Text.Trim();
                _udp_target[tuner].ForeColor = twice.Contains(tuner) ? Color.OrangeRed : Color.White;
            }
        }

        // with one output only one tuner can have a steady stream; tuner -1: keeps the first one ticked
        private void OnlyOneSteady(int tuner)
        {
            if (_udp_loading || !_udp_single.Checked || (tuner >= 0 && !_udp_steady[tuner].Checked))
                return;

            if (tuner < 0)
                tuner = Array.FindIndex(_udp_steady, box => box.Checked);
            for (int other = 0; other < UdpTuners; other++)
                if (other != tuner)
                    _udp_steady[other].Checked = false;
        }

        private bool SaveUdpOutputs()
        {
            var hosts = new string[UdpTuners];
            var ports = new int[UdpTuners];
            for (int row = 0; row < UdpTuners; row++)
            {
                hosts[row] = _udp_host[row].Text.Trim();
                if (!IPAddress.TryParse(hosts[row], out IPAddress address) || address.AddressFamily != AddressFamily.InterNetwork)
                {
                    MessageBox.Show("UDP output " + (row + 1) + ": \"" + hosts[row] + "\" is not an IP address (for example 127.0.0.1)");
                    return false;
                }
                if (!int.TryParse(_udp_port[row].Text, out ports[row]) || ports[row] < 1 || ports[row] > 65535)
                {
                    MessageBox.Show("UDP output " + (row + 1) + ": the port must be 1 to 65535");
                    return false;
                }
            }

            var twice = DoubleUdpTargets().Where(i => _udp_steady[i].Checked).OrderBy(i => i).ToList();
            if (twice.Count > 1 && MessageBox.Show("The outputs " + string.Join(", ", twice.Select(i => i + 1)) +
                    " share a UDP target, their streams would mix in the player. Save anyway?", "UDP streaming",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return false;

            _settings.udp_output_list = true;
            for (int row = 0; row < UdpTuners; row++)
            {
                _settings.udp_output_hosts[row] = hosts[row];
                _settings.udp_output_ports[row] = ports[row];
                _settings.udp_output_on[row] = _udp_steady[row].Checked;
            }
            return true;
        }

        private HashSet<int> DoubleUdpTargets() => new HashSet<int>(Enumerable.Range(0, UdpTuners)
            .GroupBy(i => _udp_host[i].Text.Trim() + ":" + _udp_port[i].Text.Trim())
            .Where(g => g.Count() > 1).SelectMany(g => g));

        // false: an entry is not usable (or the user wants to correct a double target), the dialog stays open
        private bool SaveUdpTargets()
        {
            if (_udp_showing_list)
                return SaveUdpOutputs();

            var hosts = new string[UdpTuners];
            var ports = new int[UdpTuners];
            for (int tuner = 0; tuner < UdpTuners; tuner++)
            {
                // the streamer takes an IPv4 address, no host name
                hosts[tuner] = _udp_host[tuner].Text.Trim();
                if (!IPAddress.TryParse(hosts[tuner], out IPAddress address) || address.AddressFamily != AddressFamily.InterNetwork)
                {
                    MessageBox.Show("UDP stream of tuner " + (tuner + 1) + ": \"" + hosts[tuner] + "\" is not an IP address (for example 127.0.0.1)");
                    return false;
                }
                if (!int.TryParse(_udp_port[tuner].Text, out ports[tuner]) || ports[tuner] < 1 || ports[tuner] > 65535)
                {
                    MessageBox.Show("UDP stream of tuner " + (tuner + 1) + ": the port must be 1 to 65535");
                    return false;
                }
            }

            HashSet<int> twice = _udp_single.Checked ? new HashSet<int>() : DoubleUdpTargets();
            if (twice.Count > 0 && MessageBox.Show("The tuners " + string.Join(", ", twice.OrderBy(i => i).Select(i => i + 1)) +
                    " share a UDP target, their streams would mix in the player. Save anyway?", "UDP streaming",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return false;

            _settings.udp_output_list = false;
            _settings.streamer_udp_exclusive = _udp_single.Checked;
            for (int tuner = 0; tuner < UdpTuners; tuner++)
            {
                _settings.streamer_udp_hosts[tuner] = hosts[tuner];
                _settings.streamer_udp_ports[tuner] = ports[tuner];
                _settings.streamer_udp_steady[tuner] = _udp_steady[tuner].Checked;
            }
            return true;
        }
    }
}
