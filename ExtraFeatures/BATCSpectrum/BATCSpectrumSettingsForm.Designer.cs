namespace opentuner.ExtraFeatures.BATCSpectrum
{
    partial class BATCSpectrumSettingsForm
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.groupTuningMode = new opentuner.Utilities.CustomGroupBox();
            this.labelThresholdUnit = new System.Windows.Forms.Label();
            this.thresholdValue = new System.Windows.Forms.NumericUpDown();
            this.labelThreshold = new System.Windows.Forms.Label();
            this.btnCancel = new opentuner.FlexButton();
            this.btnSave = new opentuner.FlexButton();
            this.textModeHelp = new System.Windows.Forms.TextBox();
            this.groupOverpowerLayout = new opentuner.Utilities.CustomGroupBox();
            this.overPowerIndicatorLayout = new opentuner.FlexComboBox();
            this.groupTimer = new opentuner.Utilities.CustomGroupBox();
            this.labelTimedTime = new System.Windows.Forms.Label();
            this.labelHoldTime = new System.Windows.Forms.Label();
            this.labelTimedSeconds = new System.Windows.Forms.Label();
            this.autoTuneTimeValue = new System.Windows.Forms.NumericUpDown();
            this.autoHoldTimeValue = new System.Windows.Forms.NumericUpDown();
            this.labelHoldSeconds = new System.Windows.Forms.Label();
            this.groupTuningMode.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.thresholdValue)).BeginInit();
            this.groupOverpowerLayout.SuspendLayout();
            this.groupTimer.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.autoTuneTimeValue)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.autoHoldTimeValue)).BeginInit();
            this.SuspendLayout();
            // 
            // groupTuningMode
            // 
            this.groupTuningMode.Controls.Add(this.labelThresholdUnit);
            this.groupTuningMode.Controls.Add(this.thresholdValue);
            this.groupTuningMode.Controls.Add(this.labelThreshold);
            this.groupTuningMode.Location = new System.Drawing.Point(15, 15);
            this.groupTuningMode.Name = "groupTuningMode";
            this.groupTuningMode.Size = new System.Drawing.Size(304, 181);
            this.groupTuningMode.TabIndex = 4;
            this.groupTuningMode.TabStop = false;
            this.groupTuningMode.Text = "Tuning Mode";
            // 
            // labelThresholdUnit
            // 
            this.labelThresholdUnit.AutoSize = true;
            this.labelThresholdUnit.Font = new System.Drawing.Font("Segoe UI Semibold", 10F);
            this.labelThresholdUnit.Location = new System.Drawing.Point(175, 145);
            this.labelThresholdUnit.Name = "labelThresholdUnit";
            this.labelThresholdUnit.Size = new System.Drawing.Size(113, 16);
            this.labelThresholdUnit.TabIndex = 12;
            this.labelThresholdUnit.Text = "dB below Beacon";
            // 
            // thresholdValue
            // 
            this.thresholdValue.DecimalPlaces = 1;
            this.thresholdValue.Increment = new decimal(new int[] {
            1,
            0,
            0,
            65536});
            this.thresholdValue.Location = new System.Drawing.Point(80, 145);
            this.thresholdValue.Maximum = new decimal(new int[] {
            0,
            0,
            0,
            65536});
            this.thresholdValue.Minimum = new decimal(new int[] {
            150,
            0,
            0,
            -2147418112});
            this.thresholdValue.Name = "thresholdValue";
            this.thresholdValue.Size = new System.Drawing.Size(89, 20);
            this.thresholdValue.TabIndex = 11;
            this.thresholdValue.Value = new decimal(new int[] {
            60,
            0,
            0,
            -2147418112});
            // 
            // labelThreshold
            // 
            this.labelThreshold.AutoSize = true;
            this.labelThreshold.Font = new System.Drawing.Font("Segoe UI Semibold", 10F);
            this.labelThreshold.Location = new System.Drawing.Point(6, 145);
            this.labelThreshold.Name = "labelThreshold";
            this.labelThreshold.Size = new System.Drawing.Size(68, 16);
            this.labelThreshold.TabIndex = 10;
            this.labelThreshold.Text = "Threshold";
            // 
            // btnCancel
            // 
            this.btnCancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.btnCancel.Location = new System.Drawing.Point(111, 365);
            this.btnCancel.Margin = new System.Windows.Forms.Padding(4);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(100, 28);
            this.btnCancel.TabIndex = 3;
            this.btnCancel.Text = "Cancel";
            this.btnCancel.UseVisualStyleBackColor = true;
            this.btnCancel.Click += new System.EventHandler(this.btnCancel_Click);
            // 
            // btnSave
            // 
            this.btnSave.Location = new System.Drawing.Point(219, 365);
            this.btnSave.Margin = new System.Windows.Forms.Padding(4);
            this.btnSave.Name = "btnSave";
            this.btnSave.Size = new System.Drawing.Size(100, 28);
            this.btnSave.TabIndex = 2;
            this.btnSave.Text = "Save";
            this.btnSave.UseVisualStyleBackColor = true;
            this.btnSave.Click += new System.EventHandler(this.btnSave_Click);
            // 
            // textModeHelp
            // 
            this.textModeHelp.BackColor = System.Drawing.SystemColors.Window;
            this.textModeHelp.Font = new System.Drawing.Font("Segoe UI Semibold", 9F);
            this.textModeHelp.Location = new System.Drawing.Point(335, 15);
            this.textModeHelp.Multiline = true;
            this.textModeHelp.Name = "textModeHelp";
            this.textModeHelp.ReadOnly = true;
            this.textModeHelp.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.textModeHelp.Size = new System.Drawing.Size(345, 378);
            this.textModeHelp.TabIndex = 7;
            this.textModeHelp.TabStop = false;
            // 
            // groupOverpowerLayout
            // 
            this.groupOverpowerLayout.Controls.Add(this.overPowerIndicatorLayout);
            this.groupOverpowerLayout.Location = new System.Drawing.Point(15, 298);
            this.groupOverpowerLayout.Name = "groupOverpowerLayout";
            this.groupOverpowerLayout.Size = new System.Drawing.Size(304, 60);
            this.groupOverpowerLayout.TabIndex = 5;
            this.groupOverpowerLayout.TabStop = false;
            this.groupOverpowerLayout.Text = "Overpower Indicator (layout, marked above -0.7 dBb)";
            // 
            // overPowerIndicatorLayout
            // 
            this.overPowerIndicatorLayout.Font = new System.Drawing.Font("Segoe UI Semibold", 10F);
            this.overPowerIndicatorLayout.FormattingEnabled = true;
            this.overPowerIndicatorLayout.Items.AddRange(new object[] {
            "classic",
            "classic + line",
            "box from top to line",
            "box from line to bottom",
            "line"});
            this.overPowerIndicatorLayout.Location = new System.Drawing.Point(9, 25);
            this.overPowerIndicatorLayout.Name = "overPowerIndicatorLayout";
            this.overPowerIndicatorLayout.Size = new System.Drawing.Size(162, 21);
            this.overPowerIndicatorLayout.TabIndex = 0;
            //
            // groupTimer
            // 
            this.groupTimer.Controls.Add(this.labelTimedTime);
            this.groupTimer.Controls.Add(this.labelHoldTime);
            this.groupTimer.Controls.Add(this.labelTimedSeconds);
            this.groupTimer.Controls.Add(this.autoTuneTimeValue);
            this.groupTimer.Controls.Add(this.autoHoldTimeValue);
            this.groupTimer.Controls.Add(this.labelHoldSeconds);
            this.groupTimer.Location = new System.Drawing.Point(15, 202);
            this.groupTimer.Name = "groupTimer";
            this.groupTimer.Size = new System.Drawing.Size(304, 90);
            this.groupTimer.TabIndex = 6;
            this.groupTimer.TabStop = false;
            this.groupTimer.Text = "Timer";
            // 
            // labelTimedTime
            // 
            this.labelTimedTime.AutoSize = true;
            this.labelTimedTime.Font = new System.Drawing.Font("Segoe UI Semibold", 10F);
            this.labelTimedTime.Location = new System.Drawing.Point(6, 55);
            this.labelTimedTime.Name = "labelTimedTime";
            this.labelTimedTime.Size = new System.Drawing.Size(46, 16);
            this.labelTimedTime.TabIndex = 9;
            this.labelTimedTime.Text = "Timed";
            // 
            // labelHoldTime
            // 
            this.labelHoldTime.AutoSize = true;
            this.labelHoldTime.Font = new System.Drawing.Font("Segoe UI Semibold", 10F);
            this.labelHoldTime.Location = new System.Drawing.Point(8, 25);
            this.labelHoldTime.Name = "labelHoldTime";
            this.labelHoldTime.Size = new System.Drawing.Size(70, 16);
            this.labelHoldTime.TabIndex = 8;
            this.labelHoldTime.Text = "Hold Time";
            // 
            // labelTimedSeconds
            // 
            this.labelTimedSeconds.AutoSize = true;
            this.labelTimedSeconds.Font = new System.Drawing.Font("Segoe UI Semibold", 10F);
            this.labelTimedSeconds.Location = new System.Drawing.Point(177, 55);
            this.labelTimedSeconds.Name = "labelTimedSeconds";
            this.labelTimedSeconds.Size = new System.Drawing.Size(61, 16);
            this.labelTimedSeconds.TabIndex = 7;
            this.labelTimedSeconds.Text = "Seconds";
            // 
            // autoTuneTimeValue
            // 
            this.autoTuneTimeValue.Location = new System.Drawing.Point(82, 55);
            this.autoTuneTimeValue.Maximum = new decimal(new int[] {
            600,
            0,
            0,
            0});
            this.autoTuneTimeValue.Minimum = new decimal(new int[] {
            5,
            0,
            0,
            0});
            this.autoTuneTimeValue.Name = "autoTuneTimeValue";
            this.autoTuneTimeValue.Size = new System.Drawing.Size(89, 20);
            this.autoTuneTimeValue.TabIndex = 6;
            this.autoTuneTimeValue.Value = new decimal(new int[] {
            30,
            0,
            0,
            0});
            // 
            // autoHoldTimeValue
            // 
            this.autoHoldTimeValue.Location = new System.Drawing.Point(82, 25);
            this.autoHoldTimeValue.Maximum = new decimal(new int[] {
            60,
            0,
            0,
            0});
            this.autoHoldTimeValue.Name = "autoHoldTimeValue";
            this.autoHoldTimeValue.Size = new System.Drawing.Size(89, 20);
            this.autoHoldTimeValue.TabIndex = 5;
            this.autoHoldTimeValue.Value = new decimal(new int[] {
            5,
            0,
            0,
            0});
            // 
            // labelHoldSeconds
            // 
            this.labelHoldSeconds.AutoSize = true;
            this.labelHoldSeconds.Font = new System.Drawing.Font("Segoe UI Semibold", 10F);
            this.labelHoldSeconds.Location = new System.Drawing.Point(177, 25);
            this.labelHoldSeconds.Name = "labelHoldSeconds";
            this.labelHoldSeconds.Size = new System.Drawing.Size(61, 16);
            this.labelHoldSeconds.TabIndex = 4;
            this.labelHoldSeconds.Text = "Seconds";
            // 
            // BATCSpectrumSettingsForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(695, 403);
            this.ControlBox = false;
            this.Controls.Add(this.textModeHelp);
            this.Controls.Add(this.groupTimer);
            this.Controls.Add(this.groupOverpowerLayout);
            this.Controls.Add(this.groupTuningMode);
            this.Controls.Add(this.btnCancel);
            this.Controls.Add(this.btnSave);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "BATCSpectrumSettingsForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "BATC spectrum settings";
            this.groupTuningMode.ResumeLayout(false);
            this.groupTuningMode.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.thresholdValue)).EndInit();
            this.groupOverpowerLayout.ResumeLayout(false);
            this.groupTimer.ResumeLayout(false);
            this.groupTimer.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.autoTuneTimeValue)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.autoHoldTimeValue)).EndInit();
            this.ResumeLayout(false);

        }

        #endregion

        private opentuner.Utilities.CustomGroupBox groupTuningMode;
        private opentuner.FlexButton btnCancel;
        private opentuner.FlexButton btnSave;
        private System.Windows.Forms.TextBox textModeHelp;
        private opentuner.Utilities.CustomGroupBox groupOverpowerLayout;
        private opentuner.FlexComboBox overPowerIndicatorLayout;
        private opentuner.Utilities.CustomGroupBox groupTimer;
        private System.Windows.Forms.Label labelHoldSeconds;
        private System.Windows.Forms.NumericUpDown autoHoldTimeValue;
        private System.Windows.Forms.Label labelTimedSeconds;
        private System.Windows.Forms.NumericUpDown autoTuneTimeValue;
        private System.Windows.Forms.Label labelHoldTime;
        private System.Windows.Forms.Label labelTimedTime;
        private System.Windows.Forms.Label labelThreshold;
        private System.Windows.Forms.Label labelThresholdUnit;
        private System.Windows.Forms.NumericUpDown thresholdValue;
    }
}