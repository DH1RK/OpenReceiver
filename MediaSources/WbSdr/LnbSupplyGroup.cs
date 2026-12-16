using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using opentuner.MediaSources.Minitiouner;
using opentuner.Utilities;

namespace opentuner.MediaSources.WbSdr
{
    // The group "LNB supply" of the source settings of the WB SDR-Receiver and of the WinterHill: an SDR or a virtual WinterHill cannot power
    // the LNB, a MiniTiouner board can (13 V vertical, 18 V horizontal on its LNB-A or LNB-B output). Only the supply pins of the board are used.
    internal class LnbSupplyGroup : CustomGroupBox
    {
        private readonly ComboBox comboSupply = new FlexComboBox();
        private readonly ComboBox comboOutput = new FlexComboBox();
        private readonly ComboBox comboBoard = new FlexComboBox();
        private readonly CheckBox checkDisplay = new FlexCheckBox();
        private readonly List<MiniTiounerBoard> _boards;
        private readonly TableLayoutPanel _layout = new TableLayoutPanel();

        private const int BoxWidth = 206;      // as long as the box of the IP address of the WinterHill WS

        // 0 off, 1 13 V (vertical), 2 18 V (horizontal)
        public int Supply { get { return comboSupply.SelectedIndex; } }

        // 0 LNB-A, 1 LNB-B of the board
        public int Output { get { return comboOutput.SelectedIndex; } }

        // chip serial of the chosen board, empty: the first one
        public string BoardSerial
        {
            get
            {
                int board = comboBoard.SelectedIndex - 1;
                return board >= 0 && board < _boards.Count ? _boards[board].ChipSerials[0] : "";
            }
        }

        // the state also on the Digole display of the board
        public bool ShowOnDisplay { get { return checkDisplay.Checked; } }

        public LnbSupplyGroup(int supply, int output, string board_serial, bool show_on_display, int label_width = 167)
        {
            Text = "LNB supply (MiniTiouner board)";

            var layout = _layout;
            layout.ColumnCount = 2;
            layout.AutoSize = true;
            layout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            layout.Location = new Point(21, 22);        // the labels start 24 px from the edge (21 + the margin of 3), below the title, like in the other groups
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, label_width));     // 167: the boxes start at x = 191, like in the other groups of the WinterHill dialog
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var labelHint = new Label
            {
                Text = "An SDR or a virtual WinterHill cannot power the LNB, a MiniTiouner board can.",
                AutoSize = true,
                MaximumSize = new Size(420, 0),     // wraps
                Margin = new Padding(3, 3, 3, 2),
            };
            layout.Controls.Add(labelHint);
            layout.SetColumnSpan(labelHint, 2);

            comboSupply.DropDownStyle = ComboBoxStyle.DropDownList;
            comboSupply.Items.AddRange(new object[] { "Off", "13 V (vertical)", "18 V (horizontal)" });
            comboSupply.SelectedIndex = Math.Max(0, Math.Min(2, supply));
            comboSupply.Width = BoxWidth;
            AddRow(layout, "LNB supply", comboSupply);

            comboOutput.DropDownStyle = ComboBoxStyle.DropDownList;
            comboOutput.Items.AddRange(new object[] { "LNB-A", "LNB-B" });
            comboOutput.SelectedIndex = output == 1 ? 1 : 0;
            comboOutput.Width = BoxWidth;
            AddRow(layout, "LNB output", comboOutput);

            _boards = LnbSupplyBoard.Boards();
            comboBoard.DropDownStyle = ComboBoxStyle.DropDownList;
            comboBoard.Items.Add("The first board");
            foreach (var board in _boards)
                comboBoard.Items.Add(board.Name);
            int chosen = _boards.FindIndex(b => b.MatchesSerial(board_serial));
            comboBoard.SelectedIndex = chosen >= 0 ? chosen + 1 : 0;
            comboBoard.Width = BoxWidth;
            AddRow(layout, "MiniTiouner board", comboBoard);

            checkDisplay.Text = "Show it on the Digole display";
            checkDisplay.AutoSize = true;
            checkDisplay.Checked = show_on_display;
            AddRow(layout, "", checkDisplay);

            // output, board and display only matter while the supply is on
            comboSupply.SelectedIndexChanged += (sender, e) => EnableDetails();
            EnableDetails();

            Controls.Add(layout);

            SizeToContent(0);

            // the font and the scale of the dialog are only known later: the height follows the content
            layout.SizeChanged += (sender, e) => SizeToContent(Width);
        }

        // The size from the content: the title above, a little space below, at least `min_width` wide. To be called again when the
        // dialog is laid out for its final font and scale.
        public void SizeToContent(int min_width)
        {
            Size content = _layout.GetPreferredSize(Size.Empty);
            Size = new Size(Math.Max(min_width, _layout.Left + content.Width + 12), _layout.Top + content.Height + 10);
        }

        private void EnableDetails()
        {
            comboOutput.Enabled = comboBoard.Enabled = checkDisplay.Enabled = comboSupply.SelectedIndex > 0;
        }

        private static void AddRow(TableLayoutPanel layout, string label, Control control)
        {
            var labelCaption = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left };
            control.Anchor = AnchorStyles.Left;
            layout.Controls.Add(labelCaption);
            layout.Controls.Add(control);
        }
    }
}
