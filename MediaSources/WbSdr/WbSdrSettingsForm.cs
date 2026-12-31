// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 DH1RK
// Additional attribution term under section 7(b) of the GNU GPL v3: see ADDITIONAL-TERMS.md in this folder.

using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace opentuner.MediaSources.WbSdr
{
    // Source Settings of the WB SDR-Receiver. The settings are only changed with OK, they take effect with the next connect.
    internal class WbSdrSettingsForm : Form
    {
        private readonly WbSdrSettings _settings;
        private readonly Action<Form> _showTunerSettings;

        private readonly ComboBox comboRadio = new ComboBox();
        private readonly TextBox textSdrAddress = new TextBox();
        private Label labelSdrAddress;
        private readonly Label labelTunerLimit = new Label();
        private readonly NumericUpDown numericLnbOffset = NewNumber(0, 30000000);
        private readonly NumericUpDown numericCenterFrequency = NewNumber(70000, 30000000);
        private readonly ComboBox comboStartChannel = new ComboBox();
        private readonly opentuner.MediaSources.Minitiouner.SpectrumSlider trackSampleRate = new opentuner.MediaSources.Minitiouner.SpectrumSlider();
        private readonly NumericUpDown numericSampleRate = new NumericUpDown();
        private readonly Label labelRateInfo = new Label();
        private readonly LnbSupplyGroup groupLnbSupply;
        private bool _syncingRate;
        private const double RateStep = 0.5;
        private const double MinRate = 2;
        private readonly ComboBox comboSampleWidth = new ComboBox();
        private WbSdrRadioProfile _profile;
        private readonly CheckBox checkUseGpu = new FlexCheckBox();
        private readonly CheckBox checkCompensateDroop = new FlexCheckBox();
        private readonly CheckBox checkWarnMissing = new FlexCheckBox();
        private readonly CheckBox checkServeSpectrum = new FlexCheckBox();
        private readonly NumericUpDown numericSpectrumPort = new NumericUpDown();

        public WbSdrSettingsForm(WbSdrSettings settings, Action<Form> showTunerSettings)
        {
            _settings = settings;
            _showTunerSettings = showTunerSettings;

            Text = "WB SDR-Receiver Settings";
            Font = new Font("Segoe UI Semibold", 10F);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            AutoScaleMode = AutoScaleMode.Dpi;

            // one group per purpose: the radio, the window it captures, the LNB supply and the tuners
            var layout = new TableLayoutPanel();
            layout.ColumnCount = 1;
            layout.AutoSize = true;
            layout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            layout.Padding = new Padding(10);

            TableLayoutPanel radioLayout = NewGroup(layout, "SDR");
            TableLayoutPanel captureLayout = NewGroup(layout, "Capture window");

            _profile = _settings.GetProfile();

            comboRadio.DropDownStyle = ComboBoxStyle.DropDownList;
            comboRadio.Width = 300;
            foreach (WbSdrRadioProfile profile in WbSdrRadioProfile.All)
                comboRadio.Items.Add(profile);
            comboRadio.SelectedItem = _profile;
            AddRow(radioLayout, "SDR", comboRadio);

            textSdrAddress.Width = 200;
            textSdrAddress.Text = _settings.SdrAddress;
            labelSdrAddress = AddRow(radioLayout, _profile.AddressLabel, textSdrAddress);

            numericLnbOffset.Value = Limit(numericLnbOffset, _settings.LnbOffset);
            AddRow(captureLayout, "LNB oscillator (kHz)", numericLnbOffset);

            numericCenterFrequency.Value = Limit(numericCenterFrequency, _settings.CenterFrequency);
            numericCenterFrequency.Increment = 250;
            AddRow(captureLayout, "Capture centre (kHz, steps of 250)", numericCenterFrequency);

            // the window starts on a channel of the bandplan (C4 in the lower part, C22 for the 333 kS signals, ...); it can be moved in the spectrum later
            comboStartChannel.DropDownStyle = ComboBoxStyle.DropDownList;
            comboStartChannel.Width = 200;
            comboStartChannel.DropDownWidth = 260;
            comboStartChannel.Items.Add("(keep the centre)");
            foreach (var channel in opentuner.ExtraFeatures.BATCSpectrum.BandplanChannels.All())
                comboStartChannel.Items.Add(new StartChannel { Name = channel.Key, Mhz = channel.Value });
            comboStartChannel.SelectedIndex = 0;
            comboStartChannel.SelectedIndexChanged += (sender, e) =>
            {
                if (comboStartChannel.SelectedItem is StartChannel channel)
                    numericCenterFrequency.Value = Limit(numericCenterFrequency, (decimal)Math.Round(channel.Mhz * 1000.0));
            };
            AddRow(captureLayout, "Window start (channel)", comboStartChannel);

            // the sample rate (= the width of the window) as a slider in steps of 0.5 MS/s and as a number that may be typed
            trackSampleRate.Width = 220;
            trackSampleRate.AutoSize = false;
            trackSampleRate.Height = opentuner.MediaSources.Minitiouner.SpectrumSlider.StandardHeight;
            trackSampleRate.TickStyle = TickStyle.BottomRight;
            trackSampleRate.SmallChange = 1;        // one position = 0.5 MS/s, with the keys, a click in the bar and the mouse wheel
            trackSampleRate.LargeChange = 1;
            trackSampleRate.MouseWheel += (sender, e) =>
            {
                // the wheel moves by one step of 0.5 MS/s (the default is three)
                if (e is HandledMouseEventArgs handled)
                    handled.Handled = true;
                int next = trackSampleRate.Value + (e.Delta > 0 ? 1 : -1);
                trackSampleRate.Value = Math.Max(trackSampleRate.Minimum, Math.Min(trackSampleRate.Maximum, next));
            };
            numericSampleRate.Width = 80;
            numericSampleRate.DecimalPlaces = 2;
            numericSampleRate.Increment = (decimal)RateStep;
            numericSampleRate.MouseWheel += (sender, e) =>
            {
                // one step of 0.5 MS/s per notch (the box takes three by default)
                if (e is HandledMouseEventArgs handled)
                    handled.Handled = true;
                decimal next = numericSampleRate.Value + (e.Delta > 0 ? numericSampleRate.Increment : -numericSampleRate.Increment);
                numericSampleRate.Value = Math.Max(numericSampleRate.Minimum, Math.Min(numericSampleRate.Maximum, next));
            };
            numericSampleRate.Minimum = (decimal)MinRate;
            var ratePanel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Padding.Empty };
            ratePanel.Controls.Add(trackSampleRate);
            ratePanel.Controls.Add(numericSampleRate);
            AddRow(captureLayout, "Sample rate (MS/s)", ratePanel);

            labelRateInfo.AutoSize = true;
            labelRateInfo.Margin = new Padding(-100, 3, 3, 3);     // 100 px further to the left, under the label column
            AddRow(captureLayout, "", labelRateInfo);

            comboSampleWidth.DropDownStyle = ComboBoxStyle.DropDownList;
            comboSampleWidth.Width = 260;
            AddRow(captureLayout, "Sample width", comboSampleWidth);

            labelTunerLimit.AutoSize = true;
            AddRow(captureLayout, "", labelTunerLimit);

            trackSampleRate.ValueChanged += (sender, e) =>
            {
                if (_syncingRate)
                    return;
                _syncingRate = true;
                numericSampleRate.Value = Math.Min(numericSampleRate.Maximum, (decimal)(trackSampleRate.Value * RateStep));
                _syncingRate = false;
                ShowRateInfo();
            };
            numericSampleRate.ValueChanged += (sender, e) =>
            {
                if (!_syncingRate)
                {
                    _syncingRate = true;
                    trackSampleRate.Value = Math.Max(trackSampleRate.Minimum, Math.Min(trackSampleRate.Maximum, (int)Math.Round((double)numericSampleRate.Value / RateStep)));
                    _syncingRate = false;
                }
                ShowRateInfo();
            };
            comboSampleWidth.SelectedIndexChanged += (sender, e) => ShowRateInfo();

            ShowProfile(_settings.SampleRateMsps, _settings.SampleBits);
            comboRadio.SelectedIndexChanged += comboRadio_SelectedIndexChanged;

            checkUseGpu.Text = "Error correction on the graphics card";
            checkUseGpu.AutoSize = true;
            checkUseGpu.Checked = _settings.UseGpu;
            AddRow(radioLayout, "", checkUseGpu);

            checkCompensateDroop.Text = "Correct the level drop of the radio filter at the window edge (Pluto)";
            checkCompensateDroop.AutoSize = true;
            checkCompensateDroop.Checked = _settings.CompensateFilterDroop;
            AddRow(radioLayout, "", checkCompensateDroop);

            checkWarnMissing.Text = "Warn in the spectrum when samples are missing";
            checkWarnMissing.AutoSize = true;
            checkWarnMissing.Checked = _settings.WarnMissingSamples;
            AddRow(radioLayout, "", checkWarnMissing);

            checkServeSpectrum.Text = "Serve the spectrum to programs on this PC (OpenTransmitter)";
            checkServeSpectrum.AutoSize = true;
            checkServeSpectrum.Checked = _settings.ServeSpectrum;
            AddRow(radioLayout, "", checkServeSpectrum);

            numericSpectrumPort.Minimum = 1024;
            numericSpectrumPort.Maximum = 65535;
            numericSpectrumPort.Value = Math.Max(1024, Math.Min(65535, _settings.SpectrumServerPort));
            AddRow(radioLayout, "Spectrum port", numericSpectrumPort);

            // the LNB supply of a MiniTiouner board (an SDR cannot power the LNB)
            groupLnbSupply = new LnbSupplyGroup(_settings.LnbSupply, _settings.LnbSupplyOutput, _settings.LnbSupplyBoard, _settings.LnbSupplyDisplay, LabelColumnWidth);
            groupLnbSupply.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            layout.Controls.Add(groupLnbSupply);

            // the tuners have a window of their own
            TableLayoutPanel tunersLayout = NewGroup(layout, "Tuners");
            var buttonTuners = new Button { Text = "Tuner Settings...", AutoSize = true };
            buttonTuners.Click += (sender, e) => _showTunerSettings(this);
            AddRow(tunersLayout, "Gain, tuner count and more", buttonTuners);

            var buttons = new FlowLayoutPanel();
            buttons.AutoSize = true;
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.Anchor = AnchorStyles.Right;

            var buttonCancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            var buttonOk = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
            buttonOk.Click += buttonOk_Click;
            buttons.Controls.Add(buttonCancel);
            buttons.Controls.Add(buttonOk);
            layout.Controls.Add(buttons);

            Controls.Add(layout);
            AcceptButton = buttonOk;
            CancelButton = buttonCancel;

            DarkTheme.ApplyDialog(this);
        }

        // a group with a table of rows inside; the group is added to the layout of the dialog
        private static TableLayoutPanel NewGroup(TableLayoutPanel layout, string title)
        {
            // all groups as wide as the widest, the labels in a column of the same width, the first row below the title
            var group = new opentuner.Utilities.CustomGroupBox { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 0, 8), Anchor = AnchorStyles.Left | AnchorStyles.Right };
            var rows = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(LabelLeft, 22) };
            rows.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, LabelColumnWidth));
            rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            group.Controls.Add(rows);
            layout.Controls.Add(group);
            return rows;
        }

        private const int LabelLeft = 21;           // the labels start 24 px from the edge of the group (21 + the margin of 3)
        private const int LabelColumnWidth = 250;   // fits the longest label, "Capture centre (kHz, steps of 250)"

        private static NumericUpDown NewNumber(int minimum, int maximum)
        {
            return new NumericUpDown { Minimum = minimum, Maximum = maximum, Width = 120 };
        }

        private static decimal Limit(NumericUpDown control, decimal value)
        {
            return Math.Max(control.Minimum, Math.Min(control.Maximum, value));
        }

        private static Label AddRow(TableLayoutPanel layout, string label, Control control)
        {
            var labelCaption = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left };
            control.Anchor = AnchorStyles.Left;
            layout.Controls.Add(labelCaption);
            layout.Controls.Add(control);
            return labelCaption;
        }

        private class StartChannel
        {
            public string Name;
            public double Mhz;
            public override string ToString() { return Name + "   " + Mhz.ToString("0.###", CultureInfo.CurrentCulture) + " MHz"; }
        }

        private static string RateText(double rate)
        {
            return rate.ToString("0.###", CultureInfo.CurrentCulture);
        }

        // the choices of the radio: the rate and the width with the value to start from, the number of tuners that fit
        private void ShowProfile(double rate, int bits)
        {
            labelSdrAddress.Text = _profile.AddressLabel;

            _syncingRate = true;
            numericSampleRate.Maximum = (decimal)_profile.MaxRate;
            numericSampleRate.Value = Math.Max(numericSampleRate.Minimum, Math.Min(numericSampleRate.Maximum, (decimal)rate));
            trackSampleRate.Minimum = (int)Math.Round(MinRate / RateStep);
            trackSampleRate.Maximum = Math.Max(trackSampleRate.Minimum + 1, (int)Math.Round(_profile.MaxRate / RateStep));
            trackSampleRate.TickFrequency = 2;
            trackSampleRate.Value = Math.Max(trackSampleRate.Minimum, Math.Min(trackSampleRate.Maximum, (int)Math.Round(rate / RateStep)));
            _syncingRate = false;

            comboSampleWidth.Items.Clear();
            foreach (WbSdrRadioProfile.Width width in _profile.Widths)
                comboSampleWidth.Items.Add(width.Name);
            comboSampleWidth.SelectedItem = _profile.WidthFor(bits).Name;

            labelTunerLimit.Text = "Up to " + _profile.MaxTuners + " tuners fit into the window of this SDR";
            ShowRateInfo();
        }

        // the window and the data rate of the choice; orange and red where the radio is expected to lose samples (the limits are to be measured)
        private void ShowRateInfo()
        {
            double rate = (double)numericSampleRate.Value;
            int index = Math.Max(0, comboSampleWidth.SelectedIndex);
            int bits = _profile.Library.StartsWith("rtl", StringComparison.Ordinal) ? 8 : _profile.Widths[Math.Min(index, _profile.Widths.Length - 1)].Bits;
            string text = "Window " + RateText(rate) + " MHz, " + (rate * 2 * bits).ToString("0") + " Mbit/s";
            Color color = Color.PaleGreen;
            if (rate > _profile.RedAbove)
            {
                text += " - not expected to work with this SDR";
                color = Color.IndianRed;
            }
            else if (rate > _profile.OrangeAbove)
            {
                text += " - samples may be lost";
                color = Color.Orange;
            }
            labelRateInfo.Text = text;
            labelRateInfo.ForeColor = color;
        }

        // another radio: its own address and the values it starts with (the address is kept when it was typed by hand)
        private void comboRadio_SelectedIndexChanged(object sender, EventArgs e)
        {
            var next = comboRadio.SelectedItem as WbSdrRadioProfile;
            if (next == null || next == _profile)
                return;

            // (a kind of address of its own, such as the number of an RTL-SDR instead of an IP address, always starts with the default)
            string typed = textSdrAddress.Text.Trim();
            bool keep = typed.Length > 0 && typed != _profile.DefaultAddress && next.AddressLabel == _profile.AddressLabel;
            _profile = next;
            if (!keep)
                textSdrAddress.Text = _profile.DefaultAddress;
            ShowProfile(_profile.DefaultRate, _profile.Widths[0].Bits);
        }

        private bool ReadSampleRate(out double rate)
        {
            rate = (double)numericSampleRate.Value;
            return rate > 0;
        }

        private void buttonOk_Click(object sender, EventArgs e)
        {
            if (!ReadSampleRate(out double rate) || rate > _profile.MaxRate)
            {
                MessageBox.Show(this, "The sample rate of this SDR is at most " + RateText(_profile.MaxRate) + " MS/s.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;
                return;
            }

            if (_settings.Radio != _profile.Id)
                _settings.Gain = _profile.DefaultGain;     // another radio: its own gain to start from
            _settings.Radio = _profile.Id;
            _settings.SampleRateMsps = rate;
            _settings.SampleBits = _profile.Widths[Math.Max(0, comboSampleWidth.SelectedIndex)].Bits;
            _settings.TunerCount = Math.Min(_settings.TunerCount, _profile.MaxTuners);
            _settings.SdrAddress = textSdrAddress.Text.Trim();
            _settings.LnbOffset = (uint)numericLnbOffset.Value;
            _settings.CenterFrequency = (uint)(Math.Round((double)numericCenterFrequency.Value / 250.0) * 250);
            _settings.UseGpu = checkUseGpu.Checked;
            _settings.CompensateFilterDroop = checkCompensateDroop.Checked;
            _settings.WarnMissingSamples = checkWarnMissing.Checked;
            _settings.ServeSpectrum = checkServeSpectrum.Checked;
            _settings.SpectrumServerPort = (int)numericSpectrumPort.Value;
            _settings.LnbSupply = groupLnbSupply.Supply;
            _settings.LnbSupplyOutput = groupLnbSupply.Output;
            _settings.LnbSupplyDisplay = groupLnbSupply.ShowOnDisplay;
            _settings.LnbSupplyBoard = groupLnbSupply.BoardSerial;
        }
    }
}
