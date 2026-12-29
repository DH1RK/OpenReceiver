using opentuner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace opentuner.MediaSources.Mixed
{
    // The tuner table (#516): which inputs are used, in which order, whether they are there, and their settings.
    // The result is DialogResult.OK with Rows; "Continue without" sets SkipMissing, the table is then not to be saved.
    public class InputTableForm : Form
    {
        private readonly List<InputRow> _rows;
        private readonly Dictionary<string, InputState> _states;
        private readonly Func<string, InputState> _check;
        private readonly Action<string, Action> _settings;      // type, called when its dialog was closed
        private readonly HashSet<string> _connected;       // inputs this OpenReceiver holds now: they are not checked again

        private readonly TableLayoutPanel _table = new TableLayoutPanel();
        private readonly Label _message = new Label();

        public List<InputRow> Rows => _rows;
        public bool SkipMissing { get; private set; }
        public Dictionary<string, InputState> States => _states;

        // states: what is known already (inputs not in it are shown as not checked); missing: the check at start found
        // a used input missing
        public InputTableForm(List<InputRow> rows, Dictionary<string, InputState> states, HashSet<string> connected,
                              Func<string, InputState> check, Action<string, Action> settings, bool missing)
        {
            _rows = InputTable.Complete(rows);
            _states = states;
            _connected = connected;
            _check = check;
            _settings = settings;

            Text = "Tuner Table";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var root = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(12) };
            Controls.Add(root);

            root.Controls.Add(Note(missing
                ? "An input of the table is missing. Go on without it, check again, or change the table."
                : "Tick the inputs to use. Their order gives the tuner numbers, at most 12 tuners together."));

            _table.AutoSize = true;
            _table.ColumnCount = 6;
            root.Controls.Add(_table);

            _message.AutoSize = true;
            _message.ForeColor = Color.Orange;
            _message.Margin = new Padding(3, 8, 3, 3);
            root.Controls.Add(_message);

            root.Controls.Add(Note("OpenReceiver restarts after saving: the inputs run in many threads and can only be set up at start."));

            var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
            buttons.Controls.Add(Button("Scan all", (s, e) => CheckInputs(_rows)));
            if (missing)
            {
                buttons.Controls.Add(Button("Check again", (s, e) => CheckInputs(_rows.Where(r => r.Used))));
                buttons.Controls.Add(Button("Continue without", (s, e) =>
                {
                    SkipMissing = true;
                    DialogResult = DialogResult.OK;
                }));
            }
            buttons.Controls.Add(Button("Save and restart", (s, e) =>
            {
                if (InputTable.Refusal(_rows) == null)
                    DialogResult = DialogResult.OK;
            }));
            var cancel = Button("Cancel", null);
            cancel.DialogResult = DialogResult.Cancel;
            buttons.Controls.Add(cancel);
            CancelButton = cancel;
            root.Controls.Add(buttons);

            Fill();
            DarkTheme.ApplyDialog(this);
        }

        private static Label Note(string text) => new Label { Text = text, AutoSize = true, MaximumSize = new Size(900, 0), Margin = new Padding(3, 3, 3, 8) };

        private static FlexButton Button(string text, EventHandler click)
        {
            var button = new FlexButton { Text = text, AutoSize = true, MinimumSize = new Size(120, 30), Margin = new Padding(3) };
            if (click != null)
                button.Click += click;
            return button;
        }

        // what OpenReceiver holds is there; USB is looked at all the same, boards can be added
        private bool CanCheck(string type) => !_connected.Contains(type) || type == InputTable.Usb;

        private void CheckInputs(IEnumerable<InputRow> rows)
        {
            Cursor = Cursors.WaitCursor;
            _message.Text = "Checking ...";
            _message.Refresh();
            foreach (InputRow row in rows.ToList())
            {
                if (CanCheck(row.Type))
                    _states[row.Type] = _check(row.Type);
            }
            Cursor = Cursors.Default;
            Fill();
        }

        private void Fill()
        {
            _table.SuspendLayout();
            foreach (Control control in _table.Controls.Cast<Control>().ToList())
                control.Dispose();
            _table.Controls.Clear();
            _table.RowCount = 0;

            foreach (string head in new[] { "Input", "Device", "State", "Tuners", "Order", "" })
                _table.Controls.Add(new Label { Text = head, AutoSize = true, Margin = new Padding(3, 3, 12, 6) });

            int number = 0;
            for (int i = 0; i < _rows.Count; i++)
            {
                InputRow row = _rows[i];
                _states.TryGetValue(row.Type, out InputState state);
                bool connected = _connected.Contains(row.Type);

                var used = new FlexCheckBox { Text = InputTable.Title(row.Type), Checked = row.Used, AutoSize = true, Margin = new Padding(3, 6, 12, 3) };
                used.CheckedChanged += (s, e) => { row.Used = used.Checked; BeginInvoke((Action)Fill); };
                _table.Controls.Add(used);

                _table.Controls.Add(Cell(state?.Device ?? (connected ? "in use" : "-"), ForeColor));
                string text = connected ? (state != null && state.Note.Length > 0 ? "connected, " + state.Note : "connected") : state == null ? "not checked" : state.Found ? "found" : "missing: " + state.Note;
                _table.Controls.Add(Cell(text, state != null && !state.Found && row.Used ? Color.OrangeRed : ForeColor));

                string tuners = "-";
                if (row.Used && state != null && state.Tuners > 0)
                {
                    int count = Math.Min(state.Tuners, 12 - number);
                    tuners = count <= 0 ? "none left" : (number + 1) + (count > 1 ? " - " + (number + count) : "");
                    number += Math.Max(0, count);
                }
                _table.Controls.Add(Cell(tuners, ForeColor));

                int at = i;
                var order = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
                var up = new FlexButton { Text = "▲", Size = new Size(34, 28), Enabled = i > 0 };
                var down = new FlexButton { Text = "▼", Size = new Size(34, 28), Enabled = i < _rows.Count - 1 };
                up.Click += (s, e) => MoveRow(at, -1);
                down.Click += (s, e) => MoveRow(at, 1);
                order.Controls.Add(up);
                order.Controls.Add(down);
                _table.Controls.Add(order);

                var settings = Button("Settings...", (s, e) =>
                {
                    _settings(row.Type, () =>
                    {
                        if (IsDisposed)
                            return;
                        if (CanCheck(row.Type))
                            _states[row.Type] = _check(row.Type);
                        BeginInvoke((Action)Fill);
                    });
                });
                _table.Controls.Add(settings);
            }

            _message.Text = InputTable.Refusal(_rows) ?? "";
            _table.ResumeLayout();
            DarkTheme.ApplyDialog(this);
        }

        private static Label Cell(string text, Color color) =>
            new Label { Text = text, AutoSize = true, MaximumSize = new Size(300, 0), ForeColor = color, Margin = new Padding(3, 8, 12, 3) };

        private void MoveRow(int index, int step)
        {
            InputRow row = _rows[index];
            _rows.RemoveAt(index);
            _rows.Insert(index + step, row);
            BeginInvoke((Action)Fill);
        }
    }
}
