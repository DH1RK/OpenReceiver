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

        private readonly TextBox textSdrAddress = new TextBox();
        private readonly NumericUpDown numericLnbOffset = NewNumber(0, 30000000);
        private readonly NumericUpDown numericCenterFrequency = NewNumber(70000, 30000000);
        private readonly ComboBox comboCaptureMode = new ComboBox();
        private readonly CheckBox checkUseGpu = new CheckBox();
        private readonly ComboBox comboTunerCount = new ComboBox();
        private readonly Label[] labelTuner = new Label[WbSdrSource.MaxTuners];
        private readonly Control[] lineTuner = new Control[WbSdrSource.MaxTuners];
        private readonly NumericUpDown[] numericTunerFrequency = new NumericUpDown[WbSdrSource.MaxTuners];
        private readonly NumericUpDown[] numericTunerSymbolRate = new NumericUpDown[WbSdrSource.MaxTuners];

        public WbSdrSettingsForm(WbSdrSettings settings)
        {
            _settings = settings;

            Text = "WB SDR-Receiver Settings";
            Font = new Font("Segoe UI Semibold", 10F);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            AutoScaleMode = AutoScaleMode.Dpi;

            var layout = new TableLayoutPanel();
            layout.ColumnCount = 2;
            layout.AutoSize = true;
            layout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            layout.Padding = new Padding(10);

            textSdrAddress.Width = 200;
            textSdrAddress.Text = _settings.SdrAddress;
            AddRow(layout, "SDR IP address", textSdrAddress);

            numericLnbOffset.Value = Limit(numericLnbOffset, _settings.LnbOffset);
            AddRow(layout, "LNB oscillator (kHz)", numericLnbOffset);

            numericCenterFrequency.Value = Limit(numericCenterFrequency, _settings.CenterFrequency);
            AddRow(layout, "Capture centre (kHz)", numericCenterFrequency);

            comboCaptureMode.DropDownStyle = ComboBoxStyle.DropDownList;
            comboCaptureMode.Width = 200;
            foreach (WbSdrSource.CaptureMode mode in WbSdrSource.CaptureModes)
                comboCaptureMode.Items.Add(mode.Name);
            comboCaptureMode.SelectedIndex = Math.Max(0, Math.Min(WbSdrSource.CaptureModes.Length - 1, _settings.CaptureMode));
            AddRow(layout, "Capture", comboCaptureMode);


            checkUseGpu.Text = "Error correction on the graphics card";
            checkUseGpu.AutoSize = true;
            checkUseGpu.Checked = _settings.UseGpu;
            AddRow(layout, "", checkUseGpu);

            comboTunerCount.DropDownStyle = ComboBoxStyle.DropDownList;
            comboTunerCount.Width = 200;
            for (int count = 1; count <= WbSdrSource.MaxTuners; count++)
                comboTunerCount.Items.Add(count.ToString());
            comboTunerCount.SelectedIndex = _settings.TunerCount - 1;
            AddRow(layout, "Tuners (from the next connect)", comboTunerCount);

            // one line per tuner, all of them: the window keeps its size, the tuners that are not used are greyed out
            for (int tuner = 0; tuner < WbSdrSource.MaxTuners; tuner++)
            {
                numericTunerFrequency[tuner] = new MHzNumber { Minimum = 70, Maximum = 30000, Width = 110 };
                numericTunerFrequency[tuner].Value = Limit(numericTunerFrequency[tuner], _settings.DefaultFrequency[tuner] / 1000m);

                numericTunerSymbolRate[tuner] = NewNumber(0, 8000);
                numericTunerSymbolRate[tuner].Width = 80;
                numericTunerSymbolRate[tuner].Value = Limit(numericTunerSymbolRate[tuner], _settings.DefaultSR[tuner]);

                var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
                line.Controls.Add(numericTunerFrequency[tuner]);
                line.Controls.Add(NewUnit("MHz"));
                line.Controls.Add(numericTunerSymbolRate[tuner]);
                line.Controls.Add(NewUnit(tuner == 0 ? "kS (0 = off)" : "kS"));
                lineTuner[tuner] = line;
                labelTuner[tuner] = AddRow(layout, "Tuner " + (tuner + 1), line);
            }
            comboTunerCount.SelectedIndexChanged += (sender, e) => ShowUsedTuners();
            ShowUsedTuners();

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
            layout.SetColumnSpan(buttons, 2);

            Controls.Add(layout);
            AcceptButton = buttonOk;
            CancelButton = buttonCancel;

            DarkTheme.ApplyDialog(this);
        }

        // instead of the centre of the screen: at the anchor plus the offset, kept inside the screen (the size is known on load)
        public void PlaceAt(Point anchor, int offsetX, int offsetY)
        {
            StartPosition = FormStartPosition.Manual;
            Load += (sender, e) =>
            {
                var screen = Screen.FromPoint(anchor).WorkingArea;
                int x = Math.Max(screen.Left, Math.Min(anchor.X + offsetX, screen.Right - Width));
                int y = Math.Max(screen.Top, Math.Min(anchor.Y + offsetY, screen.Bottom - Height));
                Location = new Point(x, y);
            };
        }

        private void ShowUsedTuners()
        {
            for (int tuner = 0; tuner < WbSdrSource.MaxTuners; tuner++)
                labelTuner[tuner].Enabled = lineTuner[tuner].Enabled = tuner <= comboTunerCount.SelectedIndex;
        }

        private static Label NewUnit(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 3, 12, 0) };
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

        private void buttonOk_Click(object sender, EventArgs e)
        {
            _settings.SdrAddress = textSdrAddress.Text.Trim();
            _settings.LnbOffset = (uint)numericLnbOffset.Value;
            _settings.CenterFrequency = (uint)numericCenterFrequency.Value;
            _settings.CaptureMode = comboCaptureMode.SelectedIndex;
            _settings.UseGpu = checkUseGpu.Checked;

            _settings.TunerCount = comboTunerCount.SelectedIndex + 1;

            for (int tuner = 0; tuner < WbSdrSource.MaxTuners; tuner++)
            {
                _settings.DefaultFrequency[tuner] = (uint)Math.Round(numericTunerFrequency[tuner].Value * 1000m);
                _settings.DefaultSR[tuner] = (uint)numericTunerSymbolRate[tuner].Value;
            }
        }
    }
}
