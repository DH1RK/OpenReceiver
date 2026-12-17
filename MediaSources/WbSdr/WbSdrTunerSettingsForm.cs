// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 DH1RK
// Additional attribution term under section 7(b) of the GNU GPL v3: see ADDITIONAL-TERMS.md in this folder.

using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace opentuner.MediaSources.WbSdr
{
    // Tuner Settings of the WB SDR-Receiver: how many tuners, what they start with and the video grid. Changed only with OK;
    // the lock of the grid takes effect at once, the rest with the next connect.
    internal class WbSdrTunerSettingsForm : Form
    {
        private readonly WbSdrSettings _settings;

        private readonly ComboBox comboTunerCount = new ComboBox();
        private readonly ComboBox comboHardware = new ComboBox();
        private readonly ComboBox comboHardwareCount = new ComboBox();
        private readonly CheckBox checkLockGrid = new CheckBox();
        private readonly Control[][] tunerRow = new Control[WbSdrSource.MaxTuners][];
        private readonly NumericUpDown[] numericTunerFrequency = new NumericUpDown[WbSdrSource.MaxTuners];
        private readonly NumericUpDown[] numericTunerSymbolRate = new NumericUpDown[WbSdrSource.MaxTuners];

        public WbSdrTunerSettingsForm(WbSdrSettings settings)
        {
            _settings = settings;

            Text = "WB SDR-Receiver Tuner Settings";
            Font = new Font("Segoe UI Semibold", 10F);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            AutoScaleMode = AutoScaleMode.Dpi;

            // columns: tuner, frequency, "MHz", symbol rate, "kS"
            var layout = new TableLayoutPanel { ColumnCount = 5, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10) };

            comboTunerCount.DropDownStyle = ComboBoxStyle.DropDownList;
            comboTunerCount.Width = 80;
            int most = Math.Min(WbSdrSource.MaxTuners, _settings.GetProfile().MaxTuners);      // what fits into the window of the SDR (#365)
            for (int count = 1; count <= most; count++)
                comboTunerCount.Items.Add(count.ToString());
            comboTunerCount.SelectedIndex = Math.Max(0, Math.Min(most, _settings.TunerCount) - 1);
            AddWide(layout, NewLabel("Tuners (from the next connect)"), 3);
            AddWide(layout, comboTunerCount, 2);

            checkLockGrid.Text = "Lock the video grid size";
            checkLockGrid.AutoSize = true;
            checkLockGrid.Checked = _settings.LockVideoGrid;
            AddWide(layout, checkLockGrid, 5);
            new ToolTip { AutoPopDelay = 30000 }.SetToolTip(checkLockGrid,
                "For more than four tuners. Ticked: a number of video fields chosen in the tuner bar stays, and the automatics\n" +
                "take no more tuners than that. Not ticked: the grid grows after 5 s when more tuners receive.");

            // MiniTiouner / PicoTuner in the places of SDR tuners (#408)
            comboHardware.DropDownStyle = ComboBoxStyle.DropDownList;
            comboHardware.Width = 150;
            comboHardware.Items.AddRange(new object[] { "none", "first numbers", "last numbers" });
            comboHardware.SelectedIndex = _settings.HardwareTuners;
            AddWide(layout, NewLabel("MiniTiouner / PicoTuner get the"), 3);
            AddWide(layout, comboHardware, 2);
            comboHardwareCount.DropDownStyle = ComboBoxStyle.DropDownList;
            comboHardwareCount.Width = 80;
            for (int count = 1; count < WbSdrSource.MaxTuners; count++)
                comboHardwareCount.Items.Add(count.ToString());
            comboHardwareCount.SelectedIndex = _settings.HardwareTunerCount - 1;
            AddWide(layout, NewLabel("Number of MiniTiouner / PicoTuner tuners"), 3);
            AddWide(layout, comboHardwareCount, 2);
            comboHardwareCount.Enabled = comboHardware.SelectedIndex > 0;
            comboHardware.SelectedIndexChanged += (sender, e) => comboHardwareCount.Enabled = comboHardware.SelectedIndex > 0;
            new ToolTip { AutoPopDelay = 30000 }.SetToolTip(comboHardware,
                "The boards of Hardware Info replace SDR tuners (the number of tuners above stays), from the next connect\n" +
                "on. The automatics fill the tuners in the order of their numbers, tuner 1 first. Only whole boards count:\n" +
                "what is not connected stays with the SDR. The start frequencies below are those of the SDR tuners.");

            Label head = NewLabel("At connect:");
            head.Margin = new Padding(3, 10, 3, 2);
            layout.Controls.Add(head);
            Label frequencyHead = NewLabel("Start frequency");
            frequencyHead.Margin = new Padding(3, 10, 3, 2);
            AddWide(layout, frequencyHead, 2);
            Label rateHead = NewLabel("Symbol rate (0 = off)");
            rateHead.Margin = new Padding(3, 10, 3, 2);
            AddWide(layout, rateHead, 2);

            // one line per tuner, all of them: the window keeps its size, the tuners that are not used are greyed out
            for (int tuner = 0; tuner < WbSdrSource.MaxTuners; tuner++)
            {
                numericTunerFrequency[tuner] = new MHzNumber { Minimum = 70, Maximum = 30000, Width = 110, Anchor = AnchorStyles.Left };
                numericTunerFrequency[tuner].Value = Limit(numericTunerFrequency[tuner], _settings.DefaultFrequency[tuner] / 1000m);

                numericTunerSymbolRate[tuner] = new NumericUpDown { Minimum = 0, Maximum = 8000, Width = 80, Anchor = AnchorStyles.Left };
                numericTunerSymbolRate[tuner].Value = Limit(numericTunerSymbolRate[tuner], _settings.DefaultSR[tuner]);

                tunerRow[tuner] = new Control[] { NewLabel("SDR tuner " + (tuner + 1)), numericTunerFrequency[tuner], NewLabel("MHz"),
                    numericTunerSymbolRate[tuner], NewLabel("kS") };
                layout.Controls.AddRange(tunerRow[tuner]);
            }
            comboTunerCount.SelectedIndexChanged += (sender, e) => ShowUsedTuners();
            ShowUsedTuners();

            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right };
            var buttonCancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            var buttonOk = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
            buttonOk.Click += buttonOk_Click;
            buttons.Controls.Add(buttonCancel);
            buttons.Controls.Add(buttonOk);
            AddWide(layout, buttons, 5);

            Controls.Add(layout);
            AcceptButton = buttonOk;
            CancelButton = buttonCancel;

            DarkTheme.ApplyDialog(this);
        }

        private static Label NewLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left };
        }

        private static void AddWide(TableLayoutPanel layout, Control control, int columns)
        {
            layout.Controls.Add(control);
            layout.SetColumnSpan(control, columns);
        }

        private void ShowUsedTuners()
        {
            for (int tuner = 0; tuner < WbSdrSource.MaxTuners; tuner++)
            {
                foreach (Control control in tunerRow[tuner])
                    control.Enabled = tuner <= comboTunerCount.SelectedIndex;
            }
        }

        // A frequency in MHz with three decimals, shown with a point; a point or a comma can be typed.
        private sealed class MHzNumber : NumericUpDown
        {
            public MHzNumber()
            {
                DecimalPlaces = 3;
                Increment = 0.001m;
            }

            protected override void UpdateEditText()
            {
                ChangingText = true;
                Text = Value.ToString("0.000", CultureInfo.InvariantCulture);
            }

            protected override void ValidateEditText()
            {
                UserEdit = false;
                if (decimal.TryParse((Text ?? "").Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value))
                    Value = Math.Max(Minimum, Math.Min(Maximum, value));
                UpdateEditText();
            }
        }

        private static decimal Limit(NumericUpDown control, decimal value)
        {
            return Math.Max(control.Minimum, Math.Min(control.Maximum, value));
        }

        private void buttonOk_Click(object sender, EventArgs e)
        {
            _settings.TunerCount = comboTunerCount.SelectedIndex + 1;
            _settings.LockVideoGrid = checkLockGrid.Checked;
            _settings.HardwareTuners = comboHardware.SelectedIndex;
            _settings.HardwareTunerCount = comboHardwareCount.SelectedIndex + 1;

            for (int tuner = 0; tuner < WbSdrSource.MaxTuners; tuner++)
            {
                _settings.DefaultFrequency[tuner] = (uint)Math.Round(numericTunerFrequency[tuner].Value * 1000m);
                _settings.DefaultSR[tuner] = (uint)numericTunerSymbolRate[tuner].Value;
            }
        }
    }
}
