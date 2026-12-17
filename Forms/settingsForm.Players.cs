using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using opentuner.Utilities;

namespace opentuner
{
    // The choice of the media players (#383): one player for all tuners, or a routing matrix with the players as rows and the
    // tuners as columns (one player per tuner), and for every tuner whether its video has a window of its own.
    public partial class settingsForm
    {
        private const int PlayerTuners = 12;
        private const int PlayerMpv = 2;
        private const int MatrixLeft = 92, MatrixPitch = 30;

        // the rows of the matrix: the value in the settings (0 VLC, 1 FFMPEG, 2 MPV) and the name
        private static readonly (int player, string name)[] PlayerRows = { (1, "FFMPEG"), (2, "MPV"), (0, "VLC") };

        private RadioButton _players_one, _players_each;
        private readonly Panel[] _player_column = new Panel[PlayerTuners];
        private readonly RadioButton[,] _player_cell = new RadioButton[PlayerTuners, 3];     // tuner, player value
        private readonly CheckBox[] _player_window = new CheckBox[PlayerTuners];
        private bool _players_loading;

        private void BuildPlayerChoice()
        {
            _players_loading = true;
            foreach (Control old in new Control[] { label7, label8, label2, label1, comboMediaPlayer2, comboMediaPlayer3, comboMediaPlayer4,
                                                    checkWindowed1, checkWindowed2, checkWindowed3, checkWindowed4 })
                old.Visible = false;

            var tips = new ToolTip { AutoPopDelay = 30000 };
            _players_one = new RadioButton { Text = "One player for all tuners:", AutoSize = true, Location = new Point(14, 90) };
            comboMediaPlayer1.Location = new Point(232, 89);
            comboMediaPlayer1.Width = 158;
            _players_each = new RadioButton { Text = "A player for each tuner:", AutoSize = true, Location = new Point(14, 122) };
            groupBox3.Controls.Add(_players_one);
            groupBox3.Controls.Add(_players_each);

            groupBox3.Controls.Add(new Label { Text = "Tuner", AutoSize = true, Location = new Point(14, 150) });
            for (int row = 0; row < PlayerRows.Length; row++)
                groupBox3.Controls.Add(new Label { Text = PlayerRows[row].name, AutoSize = true, Location = new Point(14, 174 + row * 26) });
            var window_label = new Label { Text = "Window", AutoSize = true, Location = new Point(14, 260) };
            groupBox3.Controls.Add(window_label);
            tips.SetToolTip(window_label, "The video of this tuner in a window of its own.");

            int[] players = _settings.mediaplayer_preferences;
            for (int tuner = 0; tuner < PlayerTuners; tuner++)
                if (players[tuner] < 0 || players[tuner] > PlayerMpv)
                    players[tuner] = 1;
            for (int tuner = 0; tuner < PlayerTuners; tuner++)
            {
                int x = MatrixLeft + tuner * MatrixPitch;
                groupBox3.Controls.Add(new Label { Text = (tuner + 1).ToString(), Location = new Point(x - 4, 150), Size = new Size(MatrixPitch - 2, 18), TextAlign = ContentAlignment.TopCenter });

                // one panel per tuner: its radio buttons are one group, so a tuner has exactly one player
                var column = new Panel { Location = new Point(x, 170), Size = new Size(MatrixPitch - 6, PlayerRows.Length * 26) };
                for (int row = 0; row < PlayerRows.Length; row++)
                {
                    int player = PlayerRows[row].player;
                    var cell = new RadioButton { Location = new Point(4, 3 + row * 26), Size = new Size(16, 18) };
                    cell.Checked = players[tuner] == player;
                    cell.CheckedChanged += (s, e) => PlayerCellChosen((RadioButton)s, player);
                    column.Controls.Add(cell);
                    _player_cell[tuner, player] = cell;
                }
                for (int row = 0; row < PlayerRows.Length; row++)
                    tips.SetToolTip(column.Controls[row], "Tuner " + (tuner + 1) + ": " + PlayerRows[row].name);
                _player_column[tuner] = column;
                groupBox3.Controls.Add(column);

                _player_window[tuner] = new CheckBox { Location = new Point(x + 4, 260), Size = new Size(16, 18), Checked = _settings.mediaplayer_windowed[tuner] };
                tips.SetToolTip(_player_window[tuner], "Tuner " + (tuner + 1) + ": own window");
                groupBox3.Controls.Add(_player_window[tuner]);
            }

            bool one = players.Take(PlayerTuners).All(p => p == players[0]);
            comboMediaPlayer1.SelectedIndex = players[0];
            _players_one.Checked = one;
            _players_each.Checked = !one;
            ShowPlayerChoice();

            _players_one.CheckedChanged += (s, e) => ShowPlayerChoice();
            int previous = comboMediaPlayer1.SelectedIndex;
            comboMediaPlayer1.SelectedIndexChanged += (s, e) =>
            {
                if (_players_loading)
                    return;
                if (comboMediaPlayer1.SelectedIndex == PlayerMpv && !LibmpvFound())
                {
                    comboMediaPlayer1.SelectedIndex = previous;
                    return;
                }
                previous = comboMediaPlayer1.SelectedIndex;
                ShowPlayerChoice();
            };
            _players_loading = false;
        }

        // with one player for all the matrix shows it, greyed out
        private void ShowPlayerChoice()
        {
            bool one = _players_one.Checked;
            comboMediaPlayer1.Enabled = one;
            _players_loading = true;
            for (int tuner = 0; tuner < PlayerTuners; tuner++)
            {
                if (one && comboMediaPlayer1.SelectedIndex >= 0)
                    _player_cell[tuner, comboMediaPlayer1.SelectedIndex].Checked = true;
                _player_column[tuner].Enabled = !one;
            }
            _players_loading = false;
        }

        private void PlayerCellChosen(RadioButton cell, int player)
        {
            if (_players_loading || !cell.Checked || player != PlayerMpv || LibmpvFound())
                return;

            // without libmpv: back to FFMPEG
            ((RadioButton)cell.Parent.Controls[0]).Checked = true;
        }

        // MPV needs libmpv-2.dll: asks for its folder if it is not there
        private bool LibmpvFound()
        {
            if (PlaybackPathsSetupForm.LibmpvPathValid(txtLibmpvPath.Text))
                return true;

            using (var setup = new PlaybackPathsSetupForm(txtFfmpegPath.Text, txtLibmpvPath.Text, false, true))
            {
                if (setup.ShowDialog(this) != DialogResult.OK || !PlaybackPathsSetupForm.LibmpvPathValid(setup.LibmpvPath))
                    return false;
                txtLibmpvPath.Text = setup.LibmpvPath;
                return true;
            }
        }

        private void SavePlayerChoice()
        {
            for (int tuner = 0; tuner < PlayerTuners; tuner++)
            {
                _settings.mediaplayer_preferences[tuner] = _players_one.Checked
                    ? comboMediaPlayer1.SelectedIndex
                    : PlayerRows.Select(r => r.player).First(p => _player_cell[tuner, p].Checked);
                _settings.mediaplayer_windowed[tuner] = _player_window[tuner].Checked;
            }
        }
    }
}
