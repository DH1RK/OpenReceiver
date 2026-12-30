using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace opentuner
{
    public partial class settingsForm : Form
    {

        MainSettings _settings;
        public settingsForm(ref MainSettings settings, ISet<string> command_line = null)
        {
            InitializeComponent();
            DarkTheme.ApplyDialog(this);

            _settings = settings;
            BuildMainSettings();
            MarkCommandLine(command_line);

            // load settings
            comboDefaultSource.SelectedIndex = _settings.default_source;
            checkConnectAtStart.Checked = _settings.connect_at_start;
            checkNoSave.Checked = _settings.no_save_on_exit;
            checkDiscardNotches.Checked = _settings.discard_notches_at_start;
            checkLockWindow.Checked = _settings.gui_window_locked;
            checkStreamDeck.Checked = _settings.streamdeck_enabled;
            checkDjConsole.Checked = _settings.dj_console_enabled;
            comboLastHeard.SelectedIndex = Math.Max(0, Math.Min(MainForm.HeardPlaces.Length - 1, _settings.last_heard_place - 1));
            txtStreamDeckPort.Text = _settings.streamdeck_port.ToString();

            comboFfmpegLatency.SelectedIndex = Math.Max(0, Math.Min(2, _settings.ffmpeg_latency));
            sliderFfmpegMinBuffer.Minimum = 1;      // in tenths of a second: 0.1 to 5 s
            sliderFfmpegMinBuffer.Maximum = 50;
            // one step (0.1 s) per notch of the mouse wheel, also without a click first (the wheel goes to the focused control)
            sliderFfmpegMinBuffer.MouseEnter += (s, e) => sliderFfmpegMinBuffer.Focus();
            sliderFfmpegMinBuffer.MouseWheel += (s, e) =>
            {
                if (e is HandledMouseEventArgs handled)
                    handled.Handled = true;

                if (e.Delta != 0)
                    sliderFfmpegMinBuffer.Value = Math.Max(sliderFfmpegMinBuffer.Minimum, Math.Min(sliderFfmpegMinBuffer.Maximum, sliderFfmpegMinBuffer.Value + (e.Delta > 0 ? 1 : -1)));
            };
            _custom_buffer_tenths = Math.Max(1, Math.Min(50, (int)Math.Round(_settings.ffmpeg_min_buffer_s * 10)));
            _latency_ready = true;
            ShowLatencyBuffer();
            new ToolTip { AutoPopDelay = 30000 }.SetToolTip(comboFfmpegLatency,
                "Latency of the built-in FFMPEG player (takes effect after restart).\n" +
                "Normal: buffer of 1.5 s, as before.\n" +
                "Low: buffer of 0.3 s and small frame queues. Less delay, but a weak signal with lost packets can stutter.\n" +
                "Custom: like Low, but with the buffer from the slider below (0.1 to 5 s).");


            txtSnapshotPath.Text = MediaFolders.Full(_settings.media_path, "Screenshots");
            txtVideoPath.Text = MediaFolders.Full(_settings.media_video_path, "Videos");

            checkBoxMuted.Checked = _settings.mute_at_startup;
            checkStationText.Checked = _settings.station_text_auto;
            txtStationTextSeconds.Text = _settings.station_text_seconds.ToString();
            txtStationTextFont.Text = _settings.station_text_font.ToString();
            txtVideoStateFont.Text = _settings.video_state_font.ToString();
            txtOverlayOpacity.Text = _settings.overlay_opacity.ToString();

            txtFfmpegPath.Text = _settings.ffmpeg_path;
            txtLibmpvPath.Text = _settings.libmpv_path;

            BuildPlayerChoice();
            BuildUdpTargets();
        }

        private FlexCheckBox checkConnectAtStart;
        private FlexCheckBox checkNoSave;
        private FlexCheckBox checkLockWindow;
        private FlexCheckBox checkDiscardNotches;
        private FlexCheckBox checkStreamDeck;
        private TextBox txtStreamDeckPort;
        private FlexCheckBox checkDjConsole;
        private FlexCheckBox checkStationText;
        private TextBox txtStationTextSeconds;
        private TextBox txtStationTextFont;
        private TextBox txtVideoStateFont;
        private TextBox txtOverlayOpacity;

        private FlexComboBox comboLastHeard;    // place of the list of the stations heard last (#417)

        // "Main Settings": everything about how OpenReceiver starts and what it keeps, in one frame at the top (the frame "Media
        // Source" with the default source and the frame "Open Tuner Settings" are merged into it).
        private void BuildMainSettings()
        {
            groupBox2.Text = "Main Settings (Mute: after restart; a command line option wins over these)";
            groupBox2.Location = new Point(16, 15);
            groupBox2.Size = new Size(892, 256);

            label18.Text = "Default source:";
            label18.Location = new Point(24, 40);
            groupBox2.Controls.Add(label18);
            comboDefaultSource.Location = new Point(140, 36);
            groupBox2.Controls.Add(comboDefaultSource);
            groupBox5.Visible = false;
            // the tuner table says what is used (#516)
            label18.Visible = false;
            comboDefaultSource.Visible = false;

            checkBoxMuted.Text = "Mute at startup";
            checkBoxMuted.Location = new Point(420, 38);

            checkConnectAtStart = new FlexCheckBox { Text = "Connect the source at start", AutoSize = true, Location = new Point(24, 74) };
            checkNoSave = new FlexCheckBox { Text = "Do not save settings when closing", AutoSize = true, Location = new Point(300, 74) };
            checkLockWindow = new FlexCheckBox { Text = "Lock window size and position", AutoSize = true, Location = new Point(620, 74) };
            groupBox2.Controls.Add(checkConnectAtStart);
            groupBox2.Controls.Add(checkNoSave);
            groupBox2.Controls.Add(checkLockWindow);

            // under "Lock window size and position"
            comboLastHeard = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(710, 107), Width = 170 };
            comboLastHeard.Items.AddRange(MainForm.HeardPlaces);
            groupBox2.Controls.Add(new Label { Text = "Last heard:", AutoSize = true, Location = new Point(620, 111) });
            groupBox2.Controls.Add(comboLastHeard);

            checkStreamDeck = new FlexCheckBox { Text = "Stream Deck plugin (restart needed), port:", AutoSize = true, Location = new Point(24, 110) };
            txtStreamDeckPort = new TextBox { Location = new Point(340, 108), Width = 70, MaxLength = 5 };
            groupBox2.Controls.Add(checkStreamDeck);
            groupBox2.Controls.Add(txtStreamDeckPort);
            checkDjConsole = new FlexCheckBox { Text = "DJ console DJ2GO2", AutoSize = true, Location = new Point(430, 110) };
            groupBox2.Controls.Add(checkDjConsole);

            checkStationText = new FlexCheckBox { Text = "Show station text (TELE) at once", AutoSize = true, Location = new Point(24, 146) };
            txtStationTextSeconds = new TextBox { Location = new Point(475, 144), Width = 50, MaxLength = 4 };
            txtStationTextFont = new TextBox { Location = new Point(775, 144), Width = 40, MaxLength = 2 };
            groupBox2.Controls.Add(checkStationText);
            groupBox2.Controls.Add(new Label { Text = "hide after (s, 0 = stays):", AutoSize = true, Location = new Point(316, 147) });
            groupBox2.Controls.Add(txtStationTextSeconds);
            groupBox2.Controls.Add(new Label { Text = "text size (8 to 24):", AutoSize = true, Location = new Point(636, 147) });
            groupBox2.Controls.Add(txtStationTextFont);

            txtVideoStateFont = new TextBox { Location = new Point(475, 180), Width = 40, MaxLength = 2 };
            groupBox2.Controls.Add(new Label { Text = "Stream state at the top right of the video (OK / TS errors), text size (8 to 24):", AutoSize = true, Location = new Point(24, 183) });
            groupBox2.Controls.Add(txtVideoStateFont);
            txtVideoStateFont.Left = 640;

            txtOverlayOpacity = new TextBox { Location = new Point(640, 216), Width = 40, MaxLength = 3 };
            groupBox2.Controls.Add(new Label { Text = "Info line and volume bar over the video, opacity in % (30 to 100):", AutoSize = true, Location = new Point(24, 219) });
            groupBox2.Controls.Add(txtOverlayOpacity);

            checkDiscardNotches = new FlexCheckBox { Text = "Discard notches at start", AutoSize = true, Location = new Point(695, 182) };
            groupBox2.Controls.Add(checkDiscardNotches);

            // these fields are added after DarkTheme.ApplyDialog, so they get the dark style here
            foreach (TextBox box in new[] { txtStreamDeckPort, txtStationTextSeconds, txtStationTextFont, txtVideoStateFont, txtOverlayOpacity })
            {
                box.BackColor = DarkTheme.Input;
                box.ForeColor = Color.White;
                box.BorderStyle = BorderStyle.FixedSingle;
            }

            var tips = new ToolTip { AutoPopDelay = 30000 };
            tips.SetToolTip(checkDiscardNotches, "All notches of the spectrum are deleted when OpenReceiver starts. The blacklist is not affected.");
            tips.SetToolTip(checkStationText, "A station can send a text with its picture (programme guide). Ticked: a new text appears over the video on its own. " +
                                              "Else it waits for a click on TELE or the key T.");
            tips.SetToolTip(checkStreamDeck, "Switches on a server on 127.0.0.1 (this PC only) for the OpenReceiver plugin of the Stream Deck software. " +
                                             "Read at the start of OpenReceiver. If the port is used by another program the server does not start (see the log).");
            tips.SetToolTip(checkDjConsole, "Controls OpenReceiver with a Numark DJ2GO2 Touch (USB MIDI), read at the start of OpenReceiver. " +
                                            "The pads choose the active tuner (1 to 8); a long press is the second function of a button.");
            tips.SetToolTip(checkConnectAtStart, "Connects the selected source right after the start (command line: --autoconnect).");
            tips.SetToolTip(checkNoSave, "What changes while OpenReceiver runs (window, tuner values, ...) is not saved when it closes (command line: --nosave). " +
                                         "The Save button of this dialog still saves.");
            tips.SetToolTip(checkLockWindow, "The window opens with the size and position it has when you tick this option and press Save. " +
                                             "Changes made during a session are not saved. Place the window first, then tick it.");

            // the frames below move down by what the main frame needs more
            int shift = groupBox2.Bottom + 7 - groupBox3.Top;
            foreach (Control c in new Control[] { groupBox3, groupBox1, groupBox4, btnSave, btnCancel })
                c.Top += shift;
            ClientSize = new Size(ClientSize.Width, ClientSize.Height + shift);
        }

        // What the command line gave for this start is orange; the value shown is the one in the settings (it is saved with the
        // other changes), the command line wins for this start.
        private void MarkCommandLine(ISet<string> command_line)
        {
            if (command_line == null || command_line.Count == 0)
                return;

            var tips = new ToolTip { AutoPopDelay = 30000 };
            var marks = new (string key, Control control, string option)[]
            {
                ("defaultsource", label18, "--defaultsource"), ("autoconnect", checkConnectAtStart, "--autoconnect"),
                ("nosave", checkNoSave, "--nosave"), ("window", checkLockWindow, "--windowwidth / --windowheight / --windowx / --windowy")
            };

            foreach (var mark in marks)
            {
                if (!command_line.Contains(mark.key))
                    continue;

                mark.control.ForeColor = MainForm.CommandLineColor;
                tips.SetToolTip(mark.control, "Command line option " + mark.option + " is active for this start and wins over this setting.");
            }
        }

        private void button3_Click(object sender, EventArgs e)
        {
            this.DialogResult = DialogResult.Cancel;
            Close();
        }

        private void button2_Click(object sender, EventArgs e)
        {
            // save
            if (!SaveUdpTargets())
                return;

            SavePlayerChoice();

            _settings.ffmpeg_latency = comboFfmpegLatency.SelectedIndex;
            _settings.ffmpeg_min_buffer_s = _custom_buffer_tenths / 10.0;     // 0.1 to 5 s in steps of 0.1 s

            _settings.media_path = MediaFolders.Store(txtSnapshotPath.Text, "Screenshots");
            _settings.media_video_path = MediaFolders.Store(txtVideoPath.Text, "Videos");

            _settings.default_source = comboDefaultSource.SelectedIndex;
            _settings.connect_at_start = checkConnectAtStart.Checked;
            _settings.no_save_on_exit = checkNoSave.Checked;
            _settings.discard_notches_at_start = checkDiscardNotches.Checked;
            _settings.gui_window_locked = checkLockWindow.Checked;
            _settings.streamdeck_enabled = checkStreamDeck.Checked;
            _settings.dj_console_enabled = checkDjConsole.Checked;
            _settings.last_heard_place = comboLastHeard.SelectedIndex + 1;
            if (int.TryParse(txtStreamDeckPort.Text, out int streamdeck_port) && streamdeck_port >= 1024 && streamdeck_port <= 65535)
                _settings.streamdeck_port = streamdeck_port;
            _settings.status_page_enabled = _status_page.Checked;
            _settings.status_page_callsign = _status_page_callsign.Text.Trim();
            if (int.TryParse(_status_page_port.Text, out int status_port) && status_port >= 1024 && status_port <= 65535)
                _settings.status_page_port = status_port;

            _settings.mute_at_startup = checkBoxMuted.Checked;
            _settings.station_text_auto = checkStationText.Checked;
            if (int.TryParse(txtStationTextSeconds.Text, out int text_seconds) && text_seconds >= 0)
                _settings.station_text_seconds = text_seconds;
            if (int.TryParse(txtStationTextFont.Text, out int text_font) && text_font >= 8 && text_font <= 24)
                _settings.station_text_font = text_font;
            if (int.TryParse(txtVideoStateFont.Text, out int state_font) && state_font >= 8 && state_font <= 24)
                _settings.video_state_font = state_font;
            if (int.TryParse(txtOverlayOpacity.Text, out int opacity) && opacity >= opentuner.Utilities.OverlayWindow.MinOpacity && opacity <= 100)
                _settings.overlay_opacity = opacity;

            // Both also only take effect on the next app start (see Program.cs - read once via
            // early_settings, before Engine.Start()/first libmpv P/Invoke call).
            _settings.ffmpeg_path = txtFfmpegPath.Text;
            _settings.libmpv_path = txtLibmpvPath.Text;
            Program.UseLibmpvPath(_settings.libmpv_path);     // for an MPV player of the next connect

            this.DialogResult = DialogResult.OK;
            Close();
        }

        private void comboFfmpegLatency_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_latency_ready)
                ShowLatencyBuffer();
        }

        // The slider shows the buffer of the chosen latency: Normal 1.5 s, Low 0.3 s (switched off), Custom the stored value of the user.
        private int _custom_buffer_tenths = 3;
        private bool _latency_ready = false;
        private bool _setting_buffer_slider = false;

        private void ShowLatencyBuffer()
        {
            int index = comboFfmpegLatency.SelectedIndex;
            _setting_buffer_slider = true;
            sliderFfmpegMinBuffer.Value = index == 0 ? 15 : index == 1 ? 3 : _custom_buffer_tenths;
            _setting_buffer_slider = false;
            sliderFfmpegMinBuffer_ValueChanged(null, EventArgs.Empty);
            sliderFfmpegMinBuffer.Enabled = index == 2;
        }

        private void sliderFfmpegMinBuffer_ValueChanged(object sender, EventArgs e)
        {
            if (!_setting_buffer_slider && _latency_ready && comboFfmpegLatency.SelectedIndex == 2)
                _custom_buffer_tenths = sliderFfmpegMinBuffer.Value;

            labelFfmpegMinBufferValue.Text = (sliderFfmpegMinBuffer.Value / 10.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s";
        }

        private void button1_Click(object sender, EventArgs e)
        {
            FolderBrowserDialog fbd = new FolderBrowserDialog();
            fbd.SelectedPath = txtSnapshotPath.Text;

            if (fbd.ShowDialog() == DialogResult.OK )
            {
                txtSnapshotPath.Text = fbd.SelectedPath + "\\";
            }
        }

        private void btnBrowseFolder1_Click(object sender, EventArgs e)
        {
            FolderBrowserDialog fbd = new FolderBrowserDialog();
            fbd.SelectedPath = txtVideoPath.Text;

            if (fbd.ShowDialog() == DialogResult.OK)
            {
                txtVideoPath.Text = fbd.SelectedPath + "\\";
            }
        }

        private void btnBrowseFfmpegPath_Click(object sender, EventArgs e)
        {
            FolderBrowserDialog fbd = new FolderBrowserDialog();
            fbd.SelectedPath = txtFfmpegPath.Text;

            if (fbd.ShowDialog() == DialogResult.OK)
            {
                txtFfmpegPath.Text = fbd.SelectedPath + "\\";
            }
        }

        private void btnBrowseLibmpvPath_Click(object sender, EventArgs e)
        {
            FolderBrowserDialog fbd = new FolderBrowserDialog();
            fbd.SelectedPath = txtLibmpvPath.Text;

            if (fbd.ShowDialog() == DialogResult.OK)
            {
                txtLibmpvPath.Text = fbd.SelectedPath + "\\";
            }
        }
    }
}
