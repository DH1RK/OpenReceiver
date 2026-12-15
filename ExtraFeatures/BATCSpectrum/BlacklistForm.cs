using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace opentuner.ExtraFeatures.BATCSpectrum
{
    // The overview of the blacklist ("BL" in the tuner bar): the stations that are not shown and not tuned by the automatics. A right click on a name
    // removes it, names are added from the right click menu of a tuner (or here, "*" stands for any text: TEST* hides every name that starts with TEST).
    internal sealed class BlacklistForm : Form
    {
        private readonly Func<List<string>> _names;
        private readonly Action<string> _add;
        private readonly Action<string> _remove;
        private readonly ListBox _list;
        private readonly TextBox _new_name;

        public BlacklistForm(Func<List<string>> names, Action<string> add, Action<string> remove)
        {
            _names = names;
            _add = add;
            _remove = remove;

            Text = "Blacklist (BL)";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Font = new Font("Segoe UI", 9F);
            ClientSize = new Size(380, 380);

            var note = new Label
            {
                Left = 12, Top = 10, Width = 356, Height = 52, AutoSize = false,
                Text = "These stations are not shown and get no tuner from the automatics. Right click a name: remove it from the list. "
                    + "Add a station with the right click menu of its tuner."
            };
            _list = new ListBox { Left = 12, Top = 68, Width = 356, Height = 240, IntegralHeight = false };
            _new_name = new TextBox { Left = 12, Top = 318, Width = 250 };
            var add_button = new Button { Text = "Add name", Left = 270, Top = 316, Width = 98, Height = 26 };
            var close = new Button { Text = "Close", Left = 284, Top = 346, Width = 84, Height = 26, DialogResult = DialogResult.Cancel };

            var menu = new ContextMenuStrip();
            var remove_item = new ToolStripMenuItem("Remove from BL");
            menu.Items.Add(remove_item);
            _list.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Right)
                    return;
                int index = _list.IndexFromPoint(e.Location);
                if (index >= 0)
                {
                    _list.SelectedIndex = index;
                    menu.Show(_list, e.Location);
                }
            };
            remove_item.Click += (s, e) => RemoveSelected();
            _list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
            add_button.Click += (s, e) => AddName();
            _new_name.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddName(); } };

            Controls.AddRange(new Control[] { note, _list, _new_name, add_button, close });
            CancelButton = close;
            DarkTheme.ApplyDialog(this);
            Fill();
        }

        private void Fill()
        {
            _list.Items.Clear();
            foreach (string name in _names())
                _list.Items.Add(name);
        }

        private void RemoveSelected()
        {
            if (_list.SelectedItem is string name)
            {
                _remove(name);
                Fill();
            }
        }

        private void AddName()
        {
            if (_new_name.Text.Trim().Length == 0)
                return;
            _add(_new_name.Text);
            _new_name.Text = "";
            Fill();
        }
    }
}
