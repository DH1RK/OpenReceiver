using System;
using System.Linq;
using System.Windows.Forms;

namespace opentuner.ExtraFeatures.BATCWebchat
{
    public partial class WebChatSettngsForm : Form
    {
        WebChatSettings _settings;
        public WebChatSettngsForm(ref WebChatSettings Settings)
        {
            InitializeComponent();
            AddAlertSoundRow();
            DarkTheme.ApplyDialog(this);

            _settings = Settings;
            numChatFontSize.Value = _settings.chat_font_size;
            txtSigReportTemplate.Text = WebChatSettings.UpgradeSigReport(_settings.sigreport_template);
            txtNick.Text = _settings.nickname;
            checkAutoStart.Checked = _settings.gui_autostart;
            checkAutoLogin.Checked = _settings.gui_autologin;

            comboTranslateLanguage.DisplayMember = "Key";
            comboTranslateLanguage.ValueMember = "Value";
            foreach (var language in ChatTranslator.Languages)
                comboTranslateLanguage.Items.Add(language);
            comboTranslateLanguage.SelectedIndex = Math.Max(0, Array.FindIndex(ChatTranslator.Languages, l => l.Value == _settings.translate_language));
            // the default (user directory) when empty
            txtTranslateKeyFile.Text = ChatTranslator.KeyFilePath(_settings.translate_azure_key_file);
            UpdateKeyFileState();

            _alert_volume.Value = Math.Max(0, Math.Min(100, _settings.alert_volume));
            _alert_file.Text = _settings.alert_sound_file;

            TextBox[] keyword_boxes = KeywordBoxes();
            for (int i = 0; i < keyword_boxes.Length; i++)
                keyword_boxes[i].Text = _settings.alert_keywords != null && i < _settings.alert_keywords.Length ? _settings.alert_keywords[i] : "";
        }

        private readonly opentuner.MediaSources.Minitiouner.SpectrumSlider _alert_volume = new opentuner.MediaSources.Minitiouner.SpectrumSlider { Minimum = 0, Maximum = 100 };
        private readonly TextBox _alert_file = new TextBox();

        // two rows under the keywords: the volume of the alert with Test, and an own WAV file. The window grows by the rows.
        private void AddAlertSoundRow()
        {
            int unit = txtAlertKeyword1.Height;
            int top = txtAlertKeyword6.Bottom + unit / 2;
            int left = txtAlertKeyword1.Left;
            int field = left + unit * 6;

            var volume_label = new Label { Text = "Alert volume:", AutoSize = true, Location = new System.Drawing.Point(left, top + 3) };
            _alert_volume.SetBounds(field, top, unit * 12, opentuner.MediaSources.Minitiouner.SpectrumSlider.StandardHeight);
            var value = new Label { AutoSize = true, Location = new System.Drawing.Point(_alert_volume.Right + 6, top + 3) };
            var test = new Button { Text = "Test", Location = new System.Drawing.Point(_alert_volume.Right + unit * 3, top), Size = new System.Drawing.Size(unit * 4, unit + 4) };
            _alert_volume.ValueChanged += (s, e) => value.Text = _alert_volume.Value + " %";
            value.Text = _alert_volume.Value + " %";

            int second = top + unit + unit / 2 + 4;
            var file_label = new Label { Text = "Own WAV file:", AutoSize = true, Location = new System.Drawing.Point(left, second + 3) };
            _alert_file.SetBounds(field, second, unit * 24, unit);
            var browse = new Button { Text = "Browse...", Location = new System.Drawing.Point(_alert_file.Right + 6, second - 1), Size = new System.Drawing.Size(unit * 4, unit + 4) };

            browse.Click += (s, e) =>
            {
                using (var dialog = new OpenFileDialog { Title = "Sound of the keyword alert", Filter = "WAV files (*.wav)|*.wav" })
                {
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                        _alert_file.Text = dialog.FileName;
                }
            };
            test.Click += (s, e) => opentuner.Utilities.AlertSound.Play(_alert_file.Text.Trim(), _alert_volume.Value);
            groupBox4.Controls.AddRange(new Control[] { volume_label, _alert_volume, value, test, file_label, _alert_file, browse });

            int grow = Math.Max(0, second + unit * 2 - groupBox4.Height);
            groupBox4.Height += grow;
            btnSave.Top = btnCancel.Top = groupBox4.Bottom + unit / 2;
            ClientSize = new System.Drawing.Size(ClientSize.Width, btnSave.Bottom + unit / 2);
        }

        // the ten keyword fields (two rows) of the keyword alert (#259)
        private TextBox[] KeywordBoxes()
        {
            return new[] { txtAlertKeyword1, txtAlertKeyword2, txtAlertKeyword3, txtAlertKeyword4, txtAlertKeyword5,
                txtAlertKeyword6, txtAlertKeyword7, txtAlertKeyword8, txtAlertKeyword9, txtAlertKeyword10 };
        }

        private void txtTranslateKeyFile_TextChanged(object sender, EventArgs e)
        {
            UpdateKeyFileState();
        }

        private void btnTranslateKeyBrowse_Click(object sender, EventArgs e)
        {
            string current = ChatTranslator.KeyFilePath(txtTranslateKeyFile.Text);

            using (var dialog = new OpenFileDialog { Title = "File with the Azure Translator key", CheckFileExists = false, FileName = current })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    txtTranslateKeyFile.Text = dialog.FileName;
            }
        }

        // only says whether the file exists and has a line, never shows the key
        private void UpdateKeyFileState()
        {
            string path = ChatTranslator.KeyFilePath(txtTranslateKeyFile.Text);

            if (!System.IO.File.Exists(path))
            {
                labelTranslateKeyState.ForeColor = System.Drawing.Color.Firebrick;
                labelTranslateKeyState.Text = "File not found";
            }
            else if (ChatTranslator.ReadKey(path).Length == 0)
            {
                labelTranslateKeyState.ForeColor = System.Drawing.Color.Firebrick;
                labelTranslateKeyState.Text = "File found, but it is empty";
            }
            else
            {
                labelTranslateKeyState.ForeColor = System.Drawing.Color.SeaGreen;
                labelTranslateKeyState.Text = "Key file found";
            }
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            _settings.chat_font_size = (int)numChatFontSize.Value;
            _settings.sigreport_template = txtSigReportTemplate.Text;
            _settings.nickname = txtNick.Text;
            _settings.gui_autostart = checkAutoStart.Checked;
            _settings.gui_autologin = checkAutoLogin.Checked;
            _settings.translate_language = ChatTranslator.Languages[Math.Max(0, comboTranslateLanguage.SelectedIndex)].Value;
            _settings.translate_azure_key_file = txtTranslateKeyFile.Text.Trim();

            // the keywords without empty ones, at most WebChatSettings.KeywordCount
            _settings.alert_keywords = KeywordBoxes().Select(box => box.Text.Trim()).Where(keyword => keyword.Length > 0).Take(WebChatSettings.KeywordCount).ToArray();

            _settings.alert_volume = _alert_volume.Value;
            _settings.alert_sound_file = _alert_file.Text.Trim();

            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
