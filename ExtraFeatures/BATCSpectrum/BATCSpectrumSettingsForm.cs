using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using opentuner.Utilities;

namespace opentuner.ExtraFeatures.BATCSpectrum
{
    public partial class BATCSpectrumSettingsForm : Form
    {

        private readonly BATCSpectrumSettings spectrumSettings;

        private readonly Func<double> sourceLnbLo;

        public BATCSpectrumSettingsForm(BATCSpectrumSettings _spectrumSettings, Func<double> _sourceLnbLo = null)
        {
            spectrumSettings = _spectrumSettings;
            sourceLnbLo = _sourceLnbLo;
            InitializeComponent();
            ShrinkTuningGroup();
            BuildSourceGroup();
            DarkTheme.ApplyDialog(this);
            LayoutSourceGroup();


            thresholdValue.Value = Math.Max(thresholdValue.Minimum, Math.Min(thresholdValue.Maximum, Convert.ToDecimal(spectrumSettings.threshold)));
            autoHoldTimeValue.Value = Math.Max(autoHoldTimeValue.Minimum, Math.Min(autoHoldTimeValue.Maximum, spectrumSettings.autoHoldTimeValue));
            autoTuneTimeValue.Value = Math.Max(autoTuneTimeValue.Minimum, Math.Min(autoTuneTimeValue.Maximum, spectrumSettings.autoTuneTimeValue));

            overPowerIndicatorLayout.SelectedIndex = Math.Max(0, Math.Min(spectrumSettings.overPowerIndicatorLayout, overPowerIndicatorLayout.Items.Count - 1));

            checkUseIio.Checked = spectrumSettings.IsIioEnabled();
            checkUseBridge.Checked = spectrumSettings.IsBridgeEnabled();
            FillStartList(spectrumSettings.spectrumSetup);
            FillFallbackList(BATCSpectrumSettings.IsKnownSetup(spectrumSettings.spectrumFallback) ? spectrumSettings.spectrumFallback : NoFallback);
            UpdateSetupSections();
            txtView.Text = spectrumSettings.spectrumViewMhz.ToString("0.######", CultureInfo.InvariantCulture);
            txtLnbLo.Text = spectrumSettings.spectrumLnbLoMhz.ToString("0.######", CultureInfo.InvariantCulture);
            txtIioUri.Text = spectrumSettings.iioUri;
            txtIioGain.Text = spectrumSettings.iioGainDb.ToString("0.#", CultureInfo.InvariantCulture);
            txtIioAverage.Text = spectrumSettings.iioAverageSeconds.ToString("0.##", CultureInfo.InvariantCulture);
            txtIioSmooth.Text = spectrumSettings.iioSmoothBins.ToString(CultureInfo.InvariantCulture);
            txtIioBlocks.Text = spectrumSettings.iioBlocksPerSecond.ToString("0.#", CultureInfo.InvariantCulture);
            checkIioDbb.Checked = spectrumSettings.iioShowDbb;
            checkBridgeDbb.Checked = spectrumSettings.bridgeShowDbb;
            checkBridgeRaster.Checked = spectrumSettings.bridgeBatcRaster;
            UpdateCentreInfo();
            txtSpectrumUrl.Text = spectrumSettings.spectrumUrl;
            txtRange.Text = spectrumSettings.rangeDb.ToString("0.#", CultureInfo.InvariantCulture);
            txtRangeIio.Text = spectrumSettings.RangeFor(SpectrumSetup.IioDevice).ToString("0.#", CultureInfo.InvariantCulture);
            txtRangeBridge.Text = spectrumSettings.RangeFor(SpectrumSetup.OtherBridge).ToString("0.#", CultureInfo.InvariantCulture);
            txtRangeRx.Text = spectrumSettings.RangeFor(SpectrumSetup.Receiver).ToString("0.#", CultureInfo.InvariantCulture);
            checkFixed.Checked = spectrumSettings.rangeFixed;
            checkFixedIio.Checked = spectrumSettings.rangeIioFixed;
            checkFixedRx.Checked = spectrumSettings.rangeRxFixed;
            checkFixedBridge.Checked = spectrumSettings.rangeBridgeFixed;
            UpdateSetupSections();
        }

        // ---- the source of the spectrum (#215) ----------------------------------------------------------------------
        private CustomGroupBox groupSource;
        private Label headingGeneral, headingIio, headingBridge;
        private Label labelSource, labelFallback, labelView, labelLnbLo, labelCentreInfo, labelUrl, labelRange, labelRangeIio, labelRangeBridge;
        private Label labelIioUri, labelIioGain, labelIioAverage, labelIioSmooth, labelIioBlocks;
        private FlexComboBox comboSource, comboFallback;
        private FlexCheckBox checkIioDbb, checkBridgeDbb, checkBridgeRaster, checkUseIio, checkUseBridge;
        private TextBox txtView, txtLnbLo, txtSpectrumUrl, txtRange, txtRangeIio, txtRangeBridge, txtRangeRx;
        private Label labelRangeRow, labelFixedRow, labelRangeRx;
        private FlexCheckBox checkFixed, checkFixedIio, checkFixedRx, checkFixedBridge;
        private TextBox txtIioUri, txtIioGain, txtIioAverage, txtIioSmooth, txtIioBlocks;

        // The lists offer the BATC server and the sources that are ticked "Use" (#242); the numbers of the setups are 0, 2 and 3 (1 is free, #220)
        private readonly List<int> startSetups = new List<int>();         // the setup of every entry of the start list

        private bool IsSetupUsed(int setup)
        {
            return setup == SpectrumSetup.IioDevice ? checkUseIio.Checked : setup == SpectrumSetup.OtherBridge ? checkUseBridge.Checked : true;
        }

        private int SelectedStart => comboSource.SelectedIndex >= 0 && comboSource.SelectedIndex < startSetups.Count ? startSetups[comboSource.SelectedIndex] : SpectrumSetup.Default;

        // `keep` is the start to select again if it is still offered, else the BATC server
        private void FillStartList(int keep)
        {
            startSetups.Clear();
            comboSource.Items.Clear();
            foreach (int setup in new[] { SpectrumSetup.Default, SpectrumSetup.Receiver, SpectrumSetup.OtherBridge, SpectrumSetup.IioDevice })
            {
                if (!IsSetupUsed(setup))
                    continue;
                startSetups.Add(setup);
                comboSource.Items.Add(SetupName(setup));
            }
            comboSource.SelectedIndex = Math.Max(0, startSetups.IndexOf(keep));
        }

        // a source was ticked or unticked: the lists follow, the start and the fallback stay if they are still offered
        private void UsedSourcesChanged()
        {
            int start = SelectedStart;
            int fallback = SelectedFallback;
            FillStartList(start);
            FillFallbackList(fallback);
            UpdateSetupSections();
        }

        private const int NoFallback = -1;
        private readonly List<int> fallbackSetups = new List<int>();      // the setup of every entry of the fallback list (NoFallback = "None")

        private static string SetupName(int setup)
        {
            return setup == SpectrumSetup.OtherBridge ? "RPi bridge (URL)" : setup == SpectrumSetup.IioDevice ? "Separate RX: ADI Pluto (libiio)"
                : setup == SpectrumSetup.Receiver ? "Receiver (WB SDR source: RX and spectrum)" : "Default (BATC server)";
        }

        // The fallback list offers None and every setup except the one chosen as start (#235); `keep` is the fallback to select again if it is still offered.
        private void FillFallbackList(int keep)
        {
            int start = SelectedStart;
            fallbackSetups.Clear();
            comboFallback.Items.Clear();
            fallbackSetups.Add(NoFallback);
            comboFallback.Items.Add("None");
            foreach (int setup in new[] { SpectrumSetup.Default, SpectrumSetup.Receiver, SpectrumSetup.OtherBridge, SpectrumSetup.IioDevice })
            {
                if (setup == start || !IsSetupUsed(setup))
                    continue;
                fallbackSetups.Add(setup);
                comboFallback.Items.Add(SetupName(setup));
            }
            comboFallback.SelectedIndex = Math.Max(0, fallbackSetups.IndexOf(keep));
        }

        private int SelectedFallback => comboFallback.SelectedIndex >= 0 && comboFallback.SelectedIndex < fallbackSetups.Count ? fallbackSetups[comboFallback.SelectedIndex] : NoFallback;

        // The section of a source is active while it is ticked "Use" (#242). The headings stay as they are (not greyed out), so it
        // is clear which "Use" belongs to which section.
        private void UpdateSetupSections()
        {
            bool use_iio = checkUseIio.Checked;
            bool use_bridge = checkUseBridge.Checked;

            foreach (Control c in new Control[] { labelIioUri, txtIioUri, labelIioGain, txtIioGain, checkIioDbb, labelView, txtView, labelLnbLo, txtLnbLo,
                                                  labelCentreInfo, labelIioAverage, txtIioAverage, labelIioSmooth, txtIioSmooth, labelIioBlocks, txtIioBlocks, labelRangeIio, checkFixedIio })
                c.Enabled = use_iio;

            foreach (Control c in new Control[] { labelUrl, txtSpectrumUrl, checkBridgeDbb, checkBridgeRaster, labelRangeBridge, checkFixedBridge })
                c.Enabled = use_bridge;

            // a range counts only with a fixed height
            txtRange.Enabled = checkFixed.Checked;
            txtRangeRx.Enabled = checkFixedRx.Checked;
            txtRangeIio.Enabled = use_iio && checkFixedIio.Checked;
            txtRangeBridge.Enabled = use_bridge && checkFixedBridge.Checked;
        }

        private void BuildSourceGroup()
        {
            groupSource = new CustomGroupBox { Text = "Spectrum source (right click on the source name in the spectrum: for this session)", Size = new Size(665, 168) };

            // what a part of the settings is for: every source, or one of them
            headingGeneral = new Label { Text = "General (every source)", AutoSize = true };
            headingIio = new Label { Text = "Separate RX: ADI Pluto (libiio)", AutoSize = true };
            headingBridge = new Label { Text = "RPi bridge (URL)", AutoSize = true };

            // general
            labelSource = new Label { Text = "Spectrum at start:", AutoSize = true };
            comboSource = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
            // the start and the fallback list are filled by FillStartList / FillFallbackList (the used sources)
            checkUseIio = new FlexCheckBox { Text = "Use", AutoSize = true };
            checkUseBridge = new FlexCheckBox { Text = "Use", AutoSize = true };
            checkUseIio.CheckedChanged += (s, e) => UsedSourcesChanged();
            checkUseBridge.CheckedChanged += (s, e) => UsedSourcesChanged();
            labelFallback = new Label { Text = "Fallback:", AutoSize = true };
            comboFallback = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
            // the fallback list is filled by FillFallbackList (without the setup of the start)
            comboSource.SelectedIndexChanged += (s, e) =>
            {
                FillFallbackList(SelectedFallback);
                UpdateSetupSections();
            };
            comboFallback.SelectedIndexChanged += (s, e) => UpdateSetupSections();
            labelRangeRow = new Label { Text = "Range (dB):", AutoSize = true };
            labelFixedRow = new Label { Text = "Fixed height:", AutoSize = true };
            labelRange = new Label { Text = "BATC", AutoSize = true };
            labelRangeRx = new Label { Text = "WB SDR", AutoSize = true };
            txtRangeRx = new TextBox { Width = 50, MaxLength = 5 };
            checkFixed = new FlexCheckBox { AutoSize = true };
            checkFixedIio = new FlexCheckBox { AutoSize = true };
            checkFixedRx = new FlexCheckBox { AutoSize = true };
            checkFixedBridge = new FlexCheckBox { AutoSize = true };
            foreach (var check in new[] { checkFixed, checkFixedIio, checkFixedRx, checkFixedBridge })
                check.CheckedChanged += (s, e) => UpdateSetupSections();
            txtRange = new TextBox { Width = 50, MaxLength = 5 };
            labelRangeIio = new Label { Text = "ADI Pluto", AutoSize = true };
            txtRangeIio = new TextBox { Width = 50, MaxLength = 5 };
            labelRangeBridge = new Label { Text = "RPi bridge", AutoSize = true };
            txtRangeBridge = new TextBox { Width = 50, MaxLength = 5 };

            // ADI Pluto (libiio)
            labelIioUri = new Label { Text = "libiio address:", AutoSize = true };
            txtIioUri = new TextBox { Width = 130 };
            labelIioGain = new Label { Text = "Gain (dB):", AutoSize = true };
            txtIioGain = new TextBox { Width = 50, MaxLength = 6 };
            checkIioDbb = new FlexCheckBox { Text = "Show dBb", AutoSize = true };
            checkBridgeDbb = new FlexCheckBox { Text = "Show dBb and overpower", AutoSize = true };
            checkBridgeRaster = new FlexCheckBox { Text = "Same frequency raster as the BATC server", AutoSize = true };
            labelView = new Label { Text = "View centre, RF (MHz):", AutoSize = true };
            txtView = new TextBox { Width = 50, MaxLength = 10 };
            labelLnbLo = new Label { Text = "LNB LO (MHz, 0 = source):", AutoSize = true };
            txtLnbLo = new TextBox { Width = 50, MaxLength = 10 };
            labelCentreInfo = new Label { AutoSize = false, ForeColor = Color.Silver };
            labelIioAverage = new Label { Text = "Average (s):", AutoSize = true };
            txtIioAverage = new TextBox { Width = 50, MaxLength = 6 };
            labelIioSmooth = new Label { Text = "Smoothing (0 to 5):", AutoSize = true };
            txtIioSmooth = new TextBox { Width = 30, MaxLength = 1 };
            labelIioBlocks = new Label { Text = "Blocks/s:", AutoSize = true };
            txtIioBlocks = new TextBox { Width = 40, MaxLength = 4 };

            // other bridge
            labelUrl = new Label { Text = "URL:", AutoSize = true };
            txtSpectrumUrl = new TextBox { Width = 440 };

            var tips = new ToolTip { AutoPopDelay = 30000 };
            tips.SetToolTip(comboSource, "Where the QO-100 spectrum comes from when OpenReceiver starts: the BATC server, a bridge on a Raspberry Pi (URL, e.g. an RTL-SDR scan), the spectrum of the WB SDR receiver (the radio that receives, only with the WB SDR source) " +
                                         "or a separate RX: an ADI Pluto read over libiio (for the sources with hardware tuners, MiniTiouner, PicoTuner, Longmynd, WinterHill). The ADI Pluto shows the dBb (switch in its section) and the overpower, " +
                                         "the RPi bridge only if switched on in its section.");
            tips.SetToolTip(comboFallback, "The setup OpenReceiver switches to when the first one gives no spectrum for 15 seconds, e.g. the spectrum of the WB SDR receiver or a separate RX if the BATC server is down. " +
                                           "It does not switch back by itself (right click on the source name in the spectrum).");
            tips.SetToolTip(txtRange, "With \"Fixed height\": the range of the spectrum in dB above the noise floor (5 to 60, default 15). A larger value makes the signals lower, " +
                                      "the floor stays where it is. Every source has its own value.");
            foreach (var check in new[] { checkFixed, checkFixedIio, checkFixedRx, checkFixedBridge })
                tips.SetToolTip(check, "Off: the height of the spectrum follows the strongest signal (the default). On: the height is fixed by \"Range (dB)\", " +
                                       "so it does not move when a strong narrow signal comes and goes.");
            var other_range_tip = "Range (dB) of this source, used with \"Fixed height\". The signals of a source stand at another height (noise floor, " +
                                  "antenna, LNB), so every source has its own value; the one of the source that is shown is used (also after a switch to the fallback). " +
                                  "Defaults: BATC server 15, ADI Pluto and WB SDR 16.4, RPi bridge 17.";
            tips.SetToolTip(txtRangeIio, other_range_tip);
            tips.SetToolTip(txtRangeBridge, other_range_tip);
            tips.SetToolTip(txtRangeRx, other_range_tip);
            tips.SetToolTip(txtView, "QO-100 frequency (RF, MHz, decimals allowed) in the middle of the view of the ADI Pluto: its receiver LO is this value minus the LNB LO. " +
                                     "10496 covers about 10491.6 to 10500 MHz. 0 = 10495.");
            tips.SetToolTip(txtLnbLo, "LNB LO in MHz. 0 = the Freq Offset of tuner 1 in the Source Settings of the connected source (MiniTiouner, Longmynd, WinterHill), " +
                                      "9360 if no source is connected. Enter it here if the ADI Pluto is on another LNB.");
            tips.SetToolTip(txtIioUri, "libiio address of the Pluto with the ADI firmware: replace <pluto-ip> by its IP address, e.g. ip:192.168.6.1 (the address of its USB network or LAN), or enter usb:... " +
                                       "It is read with libiio 1.0 (libiio\\libiio1.dll next to OpenReceiver.exe). The receiver is set when the source starts: 16 MS/s, 16 MHz bandwidth, " +
                                       "LO = view centre minus LNB LO, manual gain. Nothing is restored when OpenReceiver ends.");
            tips.SetToolTip(txtIioGain, "Hardware gain of the receiver in dB, manual (-1 to 73). The LNB amplifies a lot, so the gain of the Pluto mainly moves the level up or down; " +
                                        "20 dB is a good start. Keep it constant: the levels (dBb) only stay comparable with a fixed gain.");
            tips.SetToolTip(checkIioDbb, "Show the level of the signals relative to the beacon (dBb) at the signals. The ADI receiver is linear and sees the whole beacon. " +
                                         "The overpower indicator works with this source (a signal above the beacon minus 0.71 dB). " +
                                         "Above about 10496 MHz the dBb are up to about 1.5 dB higher than in the BATC web spectrum, " +
                                         "which shows too little there (measured, #286).");
            tips.SetToolTip(txtIioAverage, "Time constant of the average of the spectrum in seconds (0 to 10, decimals allowed; 0 = off). The device is read many times a second and every " +
                                           "block goes into the average, so a short time already gives a calm curve; a longer time calms it more but makes it slower.");
            tips.SetToolTip(txtIioSmooth, "Smoothing over the neighbouring frequencies: 0 = off, 1 = [1 2 1], 2 = [1 4 6 4 1] (about half the ripple of 1), 3 to 5 = more. Narrow signals " +
                                          "(33 KS, 66 KS) lose a little height with more smoothing.");
            tips.SetToolTip(txtIioBlocks, "How often the device is read, blocks per second (2 to 60). Every block is 4 ms of signal and 262 KB over the link, so 30 blocks are about 8 MB/s. " +
                                          "More blocks give a calmer curve with the same average time, but load the USB or network link of the Pluto.");
            tips.SetToolTip(txtSpectrumUrl, "WebSocket of a bridge on another machine (ws:// or wss://), replace <rpi-ip> by the name or IP address of the machine, e.g. ws://raspberrypi:8096/wb/fft.");
            tips.SetToolTip(checkBridgeDbb, "Show the level of the signals relative to the beacon (dBb) and mark overpower. Only right if the bridge sees the whole beacon, " +
                                            "its receiver is linear and it delivers the same scale as the BATC server.");
            tips.SetToolTip(checkBridgeRaster, "On: the bridge delivers its 922 values like the BATC server (the bins 51 to 972 of a 1024 point FFT at 10 MS/s around 10495 MHz). " +
                                               "Off: they are spread over 10490.5 to 10499.5 MHz, like the formula of the BATC web page. " +
                                               "Switch it on if the frequencies of this bridge read about 10 kHz higher than with the BATC server.");

            tips.SetToolTip(checkUseIio, "Use an ADI Pluto as a spectrum source: its settings are active, and it is offered at start, as fallback and in the right click menu.");
            tips.SetToolTip(checkUseBridge, "Use a bridge on another machine as a spectrum source: its settings are active, and it is offered at start, as fallback and in the right click menu.");

            foreach (Control c in new Control[] { headingGeneral, headingIio, headingBridge, checkUseIio, checkUseBridge,
                                                  labelSource, comboSource, labelFallback, comboFallback, labelRange, txtRange, labelRangeIio, txtRangeIio, labelRangeBridge, txtRangeBridge,
                                                  labelRangeRx, txtRangeRx, labelRangeRow, labelFixedRow, checkFixed, checkFixedIio, checkFixedRx, checkFixedBridge,
                                                  labelIioUri, txtIioUri, labelIioGain, txtIioGain, checkIioDbb,
                                                  labelView, txtView, labelLnbLo, txtLnbLo, labelCentreInfo,
                                                  labelIioAverage, txtIioAverage, labelIioSmooth, txtIioSmooth, labelIioBlocks, txtIioBlocks,
                                                  labelUrl, txtSpectrumUrl, checkBridgeDbb, checkBridgeRaster })
                groupSource.Controls.Add(c);
            Controls.Add(groupSource);

            foreach (var box in new[] { txtView, txtLnbLo })
                box.TextChanged += (s, e) => UpdateCentreInfo();
        }

        // Placed by what is there after the dark theme has changed the fonts (and with them the size of every control): below the
        // groups of the tuning, in sections (general, ADI Pluto, other bridge) one after the other by the real width of the labels.
        // The help text is cut to the height of the left column (it scrolls).
        private void LayoutSourceGroup()
        {
            // the headings: bold and orange like the labels in the spectrum, set after the theme
            foreach (var heading in new[] { headingGeneral, headingIio, headingBridge })
            {
                heading.Font = new Font(heading.Font, FontStyle.Bold);
                heading.ForeColor = Color.Orange;
            }

            int LabelWidth(Label l) => TextRenderer.MeasureText(l.Text, l.Font).Width + 6;
            int column = 16 + Math.Max(LabelWidth(labelSource), Math.Max(LabelWidth(labelView), Math.Max(LabelWidth(labelIioUri), Math.Max(LabelWidth(labelUrl), Math.Max(LabelWidth(labelRangeRow), Math.Max(LabelWidth(labelFixedRow), LabelWidth(labelIioAverage))))))) + 8;
            int row_height = txtIioUri.Height + 8;
            int heading_height = headingGeneral.Height + 4;
            int gap = 6;

            // 20 px wider than the designer made it: the help text grows with the window and so does the group below
            ClientSize = new Size(ClientSize.Width + 20, ClientSize.Height);
            textModeHelp.Width += 20;
            textModeHelp.Height = groupOverpowerLayout.Bottom - textModeHelp.Top;
            groupSource.Location = new Point(groupOverpowerLayout.Left, groupOverpowerLayout.Bottom + 12);
            groupSource.Width = textModeHelp.Right - groupOverpowerLayout.Left;

            int y = 28;

            // general: valid for every source
            headingGeneral.Location = new Point(16, y);
            y += heading_height;
            labelSource.Location = new Point(16, y + 3);
            comboSource.Location = new Point(column, y);
            labelFallback.Location = new Point(comboSource.Right + 24, y + 3);
            comboFallback.Location = new Point(labelFallback.Left + LabelWidth(labelFallback) + 4, y);
            y += row_height;
            // the range: a column for every source, its name, the value and "Fixed height"
            var ranges = new (Label name, TextBox value, FlexCheckBox fix)[] { (labelRange, txtRange, checkFixed),
                (labelRangeRx, txtRangeRx, checkFixedRx), (labelRangeIio, txtRangeIio, checkFixedIio), (labelRangeBridge, txtRangeBridge, checkFixedBridge) };
            int name_height = labelRange.Height + 4;
            labelRangeRow.Location = new Point(16, y + name_height + 3);
            labelFixedRow.Location = new Point(16, y + name_height + row_height + 1);
            for (int i = 0; i < ranges.Length; i++)
            {
                int x = column + i * 110;
                ranges[i].name.Location = new Point(x, y);
                ranges[i].value.Location = new Point(x, y + name_height);
                ranges[i].fix.Location = new Point(x, y + name_height + row_height);
            }
            y += name_height + 2 * row_height + gap;

            // ADI Pluto (libiio): the device, the view, the smoothing
            headingIio.Location = new Point(16, y);
            checkUseIio.Location = new Point(16 + LabelWidth(headingIio) + 16, y - 2);
            y += heading_height;
            labelIioUri.Location = new Point(16, y + 3);
            txtIioUri.Location = new Point(column, y);
            labelIioGain.Location = new Point(txtIioUri.Right + 24, y + 3);
            txtIioGain.Location = new Point(labelIioGain.Left + LabelWidth(labelIioGain) + 4, y);
            checkIioDbb.Location = new Point(txtIioGain.Right + 24, y + 2);
            y += row_height;
            labelView.Location = new Point(16, y + 3);
            txtView.Location = new Point(column, y);
            labelLnbLo.Location = new Point(txtView.Right + 24, y + 3);
            txtLnbLo.Location = new Point(labelLnbLo.Left + LabelWidth(labelLnbLo) + 4, y);
            y += row_height;
            // the information: what the receiver LO is and what it depends on
            labelCentreInfo.Location = new Point(16, y);
            labelCentreInfo.Size = new Size(groupSource.Width - 32, TextRenderer.MeasureText("X", labelCentreInfo.Font).Height * 2 + 6);
            y = labelCentreInfo.Bottom + gap;
            labelIioAverage.Location = new Point(16, y + 3);
            txtIioAverage.Location = new Point(column, y);
            labelIioSmooth.Location = new Point(txtIioAverage.Right + 24, y + 3);
            txtIioSmooth.Location = new Point(labelIioSmooth.Left + LabelWidth(labelIioSmooth) + 4, y);
            labelIioBlocks.Location = new Point(txtIioSmooth.Right + 24, y + 3);
            txtIioBlocks.Location = new Point(labelIioBlocks.Left + LabelWidth(labelIioBlocks) + 4, y);
            y += row_height + gap;

            // other bridge
            headingBridge.Location = new Point(16, y);
            checkUseBridge.Location = new Point(16 + LabelWidth(headingBridge) + 16, y - 2);
            y += heading_height;
            labelUrl.Location = new Point(16, y + 3);
            txtSpectrumUrl.Location = new Point(column, y);
            y += row_height;
            checkBridgeDbb.Location = new Point(column, y + 2);
            y += row_height;
            checkBridgeRaster.Location = new Point(column, y + 2);
            y += row_height;

            groupSource.Height = y + 8;

            // below the new group
            btnCancel.Top = btnSave.Top = groupSource.Bottom + 12;
            ClientSize = new Size(ClientSize.Width, btnSave.Bottom + 14);
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            // the source of the spectrum, checked first
            string spectrum_url = txtSpectrumUrl.Text.Trim();
            bool spectrum_url_set = BATCSpectrumSettings.UrlIsSet(spectrum_url);      // false for empty and for the placeholder <rpi-ip> (also the old <raspberry-pi>)
            if (spectrum_url_set && (!Uri.TryCreate(spectrum_url, UriKind.Absolute, out Uri spectrum_uri) || (spectrum_uri.Scheme != "ws" && spectrum_uri.Scheme != "wss")))
            {
                MessageBox.Show("The URL of the RPi bridge is invalid. It must start with ws:// or wss://");
                return;
            }
            int spectrum_start = SelectedStart;
            int spectrum_fallback = SelectedFallback;      // -1 = none
            if ((spectrum_start == SpectrumSetup.OtherBridge || spectrum_fallback == SpectrumSetup.OtherBridge) && !spectrum_url_set)
            {
                MessageBox.Show("The setup 'RPi bridge' needs the address of the bridge: replace <rpi-ip> in the URL by its name or IP address");
                return;
            }
            if (!ParseNumber(txtView.Text, out double view_mhz) || (view_mhz != 0 && (view_mhz < 10400 || view_mhz > 10600)))
            {
                MessageBox.Show("The view centre (QO-100 frequency, RF) must be 0 (10495 MHz) or between 10400 and 10600 MHz");
                return;
            }
            if (!ParseNumber(txtLnbLo.Text, out double lnb_lo_mhz) || (lnb_lo_mhz != 0 && (lnb_lo_mhz < 5000 || lnb_lo_mhz > 12000)))
            {
                MessageBox.Show("The LNB LO must be 0 (from the source) or between 5000 and 12000 MHz");
                return;
            }
            string iio_uri = txtIioUri.Text.Trim();
            bool iio_uri_set = BATCSpectrumSettings.IioUriIsSet(iio_uri);      // false for empty and for the placeholder ip:<pluto-ip>
            if ((spectrum_start == SpectrumSetup.IioDevice || spectrum_fallback == SpectrumSetup.IioDevice) && !iio_uri_set)
            {
                MessageBox.Show("The setup 'ADI Pluto' needs the libiio address of the device: replace <pluto-ip> in the address by its IP address, e.g. ip:192.168.6.1");
                return;
            }
            if (iio_uri_set && iio_uri.IndexOf(':') < 0)
            {
                MessageBox.Show("The address of the ADI Pluto is a libiio address, e.g. ip:192.168.6.1 or usb:...");
                return;
            }
            if (!ParseNumber(txtIioGain.Text, out double iio_gain) || iio_gain < -1 || iio_gain > 73)
            {
                MessageBox.Show("The gain of the ADI Pluto must be between -1 and 73 dB");
                return;
            }
            if (!ParseNumber(txtIioAverage.Text, out double iio_average) || iio_average < 0 || iio_average > 10)
            {
                MessageBox.Show("The average of the ADI Pluto must be between 0 and 10 s");
                return;
            }
            if (!int.TryParse(txtIioSmooth.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int iio_smooth) || iio_smooth < 0 || iio_smooth > 5)
            {
                MessageBox.Show("The smoothing of the ADI Pluto must be a whole number from 0 to 5");
                return;
            }
            if (!ParseNumber(txtIioBlocks.Text, out double iio_blocks) || iio_blocks < 2 || iio_blocks > 60)
            {
                MessageBox.Show("The blocks per second of the ADI Pluto must be between 2 and 60");
                return;
            }
            if (!ParseNumber(txtRange.Text, out double range_db) || range_db < 5 || range_db > 60)
            {
                MessageBox.Show("The spectrum range must be between 5 and 60 dB");
                return;
            }
            if (!ParseNumber(txtRangeIio.Text, out double range_iio_db) || range_iio_db < 5 || range_iio_db > 60)
            {
                MessageBox.Show("The range of the ADI Pluto must be between 5 and 60 dB");
                return;
            }
            if (!ParseNumber(txtRangeRx.Text, out double range_rx_db) || range_rx_db < 5 || range_rx_db > 60)
            {
                MessageBox.Show("The range of the WB SDR spectrum must be between 5 and 60 dB");
                return;
            }
            if (!ParseNumber(txtRangeBridge.Text, out double range_bridge_db) || range_bridge_db < 5 || range_bridge_db > 60)
            {
                MessageBox.Show("The range of the RPi bridge must be between 5 and 60 dB");
                return;
            }

            spectrumSettings.useIio = checkUseIio.Checked;
            spectrumSettings.useBridge = checkUseBridge.Checked;
            spectrumSettings.spectrumSetup = spectrum_start;
            spectrumSettings.spectrumFallback = spectrum_fallback;
            spectrumSettings.spectrumUrl = spectrum_url;
            spectrumSettings.spectrumViewMhz = view_mhz;
            spectrumSettings.spectrumLnbLoMhz = lnb_lo_mhz;
            spectrumSettings.iioUri = iio_uri;
            spectrumSettings.iioGainDb = iio_gain;
            spectrumSettings.iioAverageSeconds = iio_average;
            spectrumSettings.iioSmoothBins = iio_smooth;
            spectrumSettings.iioBlocksPerSecond = iio_blocks;
            spectrumSettings.iioShowDbb = checkIioDbb.Checked;
            spectrumSettings.bridgeShowDbb = checkBridgeDbb.Checked;
            spectrumSettings.rangeDb = range_db;
            spectrumSettings.rangeIioDb = range_iio_db;
            spectrumSettings.rangeBridgeDb = range_bridge_db;
            spectrumSettings.rangeRxDb = range_rx_db;
            spectrumSettings.rangeFixed = checkFixed.Checked;
            spectrumSettings.rangeIioFixed = checkFixedIio.Checked;
            spectrumSettings.rangeRxFixed = checkFixedRx.Checked;
            spectrumSettings.rangeBridgeFixed = checkFixedBridge.Checked;

            // (the tuning mode of every tuner is not set here any more: the tuners are chosen with Dyn and Auto of the menu bar and the menu of the spectrum)
            spectrumSettings.threshold = Convert.ToSingle(thresholdValue.Value);
            spectrumSettings.autoHoldTimeValue = Convert.ToInt32(autoHoldTimeValue.Value);
            spectrumSettings.autoTuneTimeValue = Convert.ToInt32(autoTuneTimeValue.Value);

            spectrumSettings.overPowerIndicatorLayout = overPowerIndicatorLayout.SelectedIndex;

            DialogResult = DialogResult.OK;
            Close();
        }

        // What the receiver LO of the ADI Pluto is and what it depends on, shown for safety (it is written to the device)
        private void UpdateCentreInfo()
        {
            if (labelCentreInfo == null || txtView == null)
                return;

            ParseNumber(txtView.Text, out double view);
            ParseNumber(txtLnbLo.Text, out double lo_setting);

            double lo;
            string lo_origin;
            double from_source = 0;
            try { from_source = sourceLnbLo != null ? sourceLnbLo() : 0; } catch (Exception) { }
            if (lo_setting > 0) { lo = lo_setting; lo_origin = "this field"; }
            else if (from_source > 1000) { lo = from_source; lo_origin = "Source Settings, Freq Offset of tuner 1"; }
            else { lo = 9360; lo_origin = "default 9360, no source connected"; }

            string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            if (view <= 0)
                view = 10495;
            labelCentreInfo.Text = "Receiver LO of the ADI Pluto (IF): " + F(view - lo) + " MHz = view " + F(view) + " - LNB LO " + F(lo) + " (" + lo_origin + "). It covers about "
                                   + F(view - 4.4) + " to " + F(view + 4.0) + " MHz (RF). It is set when the source starts.";
        }

        // a number with a point or a comma
        private static bool ParseNumber(string text, out double value)
        {
            return double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        // Dyn and Auto of the menu bar and the menu of the spectrum choose the tuners (#337); there is no tuning mode per tuner any more.
        // What stays of the group is the threshold; the groups below move up.
        private void ShrinkTuningGroup()
        {
            groupTuningMode.Text = "Auto tuning";
            foreach (Control c in new Control[] { labelThreshold, thresholdValue, labelThresholdUnit })
                c.Top = 26;
            groupTuningMode.Height = 62;

            int moved = groupTimer.Top - (groupTuningMode.Bottom + 6);
            groupTimer.Top -= moved;
            groupOverpowerLayout.Top -= moved;
            ClientSize = new Size(ClientSize.Width, ClientSize.Height - moved);

            textModeHelp.Text = "Auto tuning: Dyn and Auto in the menu bar choose which signals the tuners take; the right click in the spectrum sets a tuner or a notch.\r\n\r\n" +
                                "Threshold: only signals of at least this level (dBb, relative to the beacon) are used by the automatic.\r\n\r\n" +
                                "Hold time: how long a tuner waits for its signal to come back before it takes another one.\r\n\r\n" +
                                "Timed interval: after this time on the same signal the automatic may go on to the next one.";
        }
    }
}
