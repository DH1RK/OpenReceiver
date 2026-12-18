using System;
using System.Linq;
using System.Net;
using System.Windows.Forms;
using opentuner.MediaSources.WbSdr;

namespace opentuner.MediaSources.WinterHill
{
    public partial class WinterHillSettingsForm : Form
    {
        private WinterHillSettings _settings;
        private readonly LnbSupplyGroup groupLnbSupply;

        public WinterHillSettingsForm(WinterHillSettings Settings)
        {
            InitializeComponent();
            DarkTheme.ApplyDialog(this);

            _settings = Settings;

            comboDefaultInterface.SelectedIndex = _settings.DefaultInterface;
            txtWHWSIp.Text = _settings.WinterHillWSHost;
            txtWHWSPort.Text = _settings.WinterHillWSPort.ToString();
            txtWHWSBaseUdp.Text = _settings.WinterHillWSUdpBasePort.ToString();
            txtWHWSReceivers.Text = _settings.WinterHillWSReceivers.ToString();
            txtWHWSTsAddress.Text = _settings.TS_Address;

            txtUDPBasePort.Text = _settings.WinterHillUdpBasePort.ToString();
            txtUDPIP.Text = _settings.WinterHillUdpHost.ToString();

            chkSecondPicoTuner.Checked = _settings.SecondPicoTuner;
            txtSecondUDPIP.Text = _settings.WinterHillUdpHost2;
            txtSecondUDPBasePort.Text = _settings.WinterHillUdpBasePort2.ToString();
            EnableSecondPicoTunerFields();

            TextBox[] offset_boxes = FreqOffsetBoxes();
            for (int tuner = 0; tuner < offset_boxes.Length; tuner++)
                offset_boxes[tuner].Text = _settings.DefaultOffset[tuner].ToString();

            // the LNB supply of a MiniTiouner board for the WebSocket variant, under the offsets; the buttons move down by its height
            groupLnbSupply = new LnbSupplyGroup(_settings.LnbSupply, _settings.LnbSupplyOutput, _settings.LnbSupplyBoard, _settings.LnbSupplyDisplay);
            groupLnbSupply.Text = "LNB supply (MiniTiouner board), WinterHill WS";
            Controls.Add(groupLnbSupply);
            DarkTheme.ApplyDialog(this);     // again: the new group has to get the dark colours too

            // the buttons keep their distance to the group above them and the space under them
            _button_gap = btnSave.Top - groupFreqOffsets.Bottom;
            _bottom_margin = ClientSize.Height - btnSave.Bottom;
            ArrangeBelowGroups();

            // the final font and scale of the dialog are known when it is loaded: the size of the group and everything under it is set again
            Load += (sender, e) => ArrangeBelowGroups();
        }

        private int _button_gap;
        private int _bottom_margin;

        // the LNB group as wide as the other groups and as high as its content, the buttons and the end of the dialog under it
        private void ArrangeBelowGroups()
        {
            groupLnbSupply.SizeToContent(groupFreqOffsets.Width);
            groupLnbSupply.Location = new System.Drawing.Point(groupFreqOffsets.Left, groupFreqOffsets.Bottom + 6);

            int top = groupLnbSupply.Bottom + _button_gap;
            btnSave.Top = top;
            btnCancel.Top = top;
            btnBroadcastListener.Top = top;
            ClientSize = new System.Drawing.Size(ClientSize.Width, btnSave.Bottom + _bottom_margin);
        }

        private void EnableSecondPicoTunerFields()
        {
            txtSecondUDPIP.Enabled = chkSecondPicoTuner.Checked;
            txtSecondUDPBasePort.Enabled = chkSecondPicoTuner.Checked;
        }

        private void chkSecondPicoTuner_CheckedChanged(object sender, EventArgs e)
        {
            EnableSecondPicoTunerFields();
        }

        // the ports this PC listens on for a PicoTuner: status and the TS of its two receivers
        private static int[] ListenPorts(int base_port)
        {
            return new int[] { base_port + 1, base_port + 41, base_port + 42 };
        }

        // null if the two PicoTuners can be used together, otherwise what is wrong
        private static string CheckSecondPicoTuner(string first_ip, int first_base_port, string second_ip, int second_base_port)
        {
            if (!IPAddress.TryParse(first_ip, out IPAddress first) || !IPAddress.TryParse(second_ip, out IPAddress second))
                return "The IP address of a PicoTuner is not valid.";

            if (first.Equals(second))
                return "The two PicoTuners need different IP addresses.";

            if (ListenPorts(first_base_port).Concat(ListenPorts(second_base_port)).Any(port => port < 1 || port > 65535))
                return "A base port is out of range.";

            if (ListenPorts(first_base_port).Intersect(ListenPorts(second_base_port)).Any())
                return "The base ports of the two PicoTuners overlap. Use for example 9900 and 9910.";

            return null;
        }

        private TextBox[] FreqOffsetBoxes()
        {
            return new TextBox[] { txtTuner1FreqOffset, txtTuner2FreqOffset, txtTuner3FreqOffset, txtTuner4FreqOffset };
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            int wsport = 0;
            int baseport = 0;

            int udpbaseport = 0;

            if (!int.TryParse(txtWHWSPort.Text, out wsport))
            {
                MessageBox.Show("WinterHill WS Port is not valid.");
                return;
            }

            if (!int.TryParse(txtWHWSBaseUdp.Text, out baseport))
            {
                MessageBox.Show("WinterHill WS Base Port is not valid");
                return;
            }

            if (!int.TryParse(txtWHWSReceivers.Text, out int receivers) || receivers < WinterHillSettings.MinReceivers || receivers > WinterHillSettings.MaxReceivers)
            {
                MessageBox.Show("The number of receivers has to be between " + WinterHillSettings.MinReceivers + " and " + WinterHillSettings.MaxReceivers + ".");
                return;
            }

            if (!int.TryParse(txtUDPBasePort.Text, out udpbaseport))
            {
                MessageBox.Show("WinterHill UDP Base Port is not valid");
                return;
            }

            string ts_address = txtWHWSTsAddress.Text.Trim();
            // IPAddress.TryParse also accepts short forms like "10" or "1.2.3", so ask for four parts explicitly
            if (ts_address.Length > 0 && !(ts_address.Split('.').Length == 4
                && IPAddress.TryParse(ts_address, out IPAddress ts_ip)
                && ts_ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork))
            {
                MessageBox.Show("Invalid TS Address (empty = Auto, or an IPv4 address like 192.168.0.10 or 230.0.0.10)");
                return;
            }

            int second_base_port = _settings.WinterHillUdpBasePort2;

            // the fields of the second PicoTuner are only checked while it is used
            if (chkSecondPicoTuner.Checked)
            {
                if (!int.TryParse(txtSecondUDPBasePort.Text, out second_base_port))
                {
                    MessageBox.Show("UDP Base Port of the second PicoTuner is not valid");
                    return;
                }

                string problem = CheckSecondPicoTuner(txtUDPIP.Text.Trim(), udpbaseport, txtSecondUDPIP.Text.Trim(), second_base_port);
                if (problem != null)
                {
                    MessageBox.Show(problem);
                    return;
                }
            }

            TextBox[] offset_boxes = FreqOffsetBoxes();
            uint[] offsets = new uint[offset_boxes.Length];

            for (int tuner = 0; tuner < offset_boxes.Length; tuner++)
            {
                if (!uint.TryParse(offset_boxes[tuner].Text, out offsets[tuner]))
                {
                    MessageBox.Show("Freq Offset of tuner " + (tuner + 1) + " is not valid.");
                    return;
                }
            }

            for (int tuner = 0; tuner < offsets.Length; tuner++)
                _settings.DefaultOffset[tuner] = offsets[tuner];

            // the dialog has the offsets of tuner 1 to 4: the tuners 5 to 12 of a virtual WinterHill (#355) use the one of tuner 1
            for (int tuner = offsets.Length; tuner < _settings.DefaultOffset.Length; tuner++)
                _settings.DefaultOffset[tuner] = offsets[0];

            _settings.WinterHillWSHost = txtWHWSIp.Text;
            _settings.WinterHillWSPort = wsport;
            _settings.WinterHillWSUdpBasePort = baseport;
            _settings.WinterHillWSReceivers = receivers;
            _settings.TS_Address = ts_address;

            _settings.WinterHillUdpBasePort = udpbaseport;
            _settings.WinterHillUdpHost = txtUDPIP.Text;
            _settings.SecondPicoTuner = chkSecondPicoTuner.Checked;
            _settings.WinterHillUdpHost2 = txtSecondUDPIP.Text.Trim();
            _settings.WinterHillUdpBasePort2 = second_base_port;
            _settings.DefaultInterface = (byte)comboDefaultInterface.SelectedIndex;
            _settings.LnbSupply = groupLnbSupply.Supply;
            _settings.LnbSupplyOutput = groupLnbSupply.Output;
            _settings.LnbSupplyDisplay = groupLnbSupply.ShowOnDisplay;
            _settings.LnbSupplyBoard = groupLnbSupply.BoardSerial;

            DialogResult = DialogResult.OK;
            Close();
        }

        private void comboDefaultInterface_SelectedIndexChanged(object sender, EventArgs e)
        {
           
        }

        private void btnBroadcastListener_Click(object sender, EventArgs e)
        {
            PicoWHBroadcastListenerForm picoWHBroadcastListenerForm = new PicoWHBroadcastListenerForm();
            picoWHBroadcastListenerForm.Show();
        }
    }
}
