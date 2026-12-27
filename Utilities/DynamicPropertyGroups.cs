using LibVLCSharp.Shared;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using System.Windows.Forms;
using System.Xml.Linq;
using System.Drawing;
using static System.Windows.Forms.VisualStyles.VisualStyleElement.Header;
using Vortice.Direct2D1.Effects;
using Newtonsoft.Json.Linq;
using static opentuner.Utilities.DynamicPropertyMediaControls;

namespace opentuner.Utilities
{

    public class DynamicPropertyGroup
    {

        private delegate void UpdateTitleDelegate(CustomGroupBox group_box, Object obj);
        public delegate void SliderChanged(string key, int value);


        private Control _parent;

        //private GroupBox _groupBox;
        private CustomGroupBox _groupBox;
        private List<DynamicPropertyInterface> _items = new List<DynamicPropertyInterface>();

        public event SliderChanged OnSlidersChanged;
        public event ButtonPressedCallback OnMediaButtonPressed;

        private int _id = 0;
        private int _widest_title = 0;      // of the compact titles

        public void setID(int id)
        {
            _id = id;
            _groupBox.Tag = id;
        }

        public int getID()
        {
            return _id;
        }

        // Moves this group below the groups already brought to the front (all groups are Dock=Top).
        public void BringToFront()
        {
            _groupBox.BringToFront();
        }

        // colour of the border, Color.Empty for the normal one (tuner selected by a click on its video)
        internal Control Box => _groupBox;

        public void SetHighlight(System.Drawing.Color color)
        {
            _groupBox.HighlightColor = color;
        }

        public DynamicPropertyGroup(string GroupTitle, Control Parent)
        {
            _parent = Parent;


            // groupbox
            _groupBox = new CustomGroupBox();
            _groupBox.Dock = DockStyle.Top;
            _groupBox.AutoSize = true; 
            _groupBox.Text = GroupTitle;
            _groupBox.Font = new System.Drawing.Font("Segoe UI Semibold", 10F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));


            Parent.Controls.Add(_groupBox);
            Parent.Resize += _groupBox_Resize;

        }


        private void _groupBox_Resize(object sender, EventArgs e)
        {
            //_big_num_label.Top = 8;
            //_big_num_label.Left = _groupBox.Width - _big_num_label.Width ;
        }

        private void UpdateTitle(CustomGroupBox group_box, Object obj)
        {
            if (group_box == null)
                return;

            if (group_box.InvokeRequired)
            {
                UpdateTitleDelegate ulb = new UpdateTitleDelegate(UpdateTitle);
                try
                {
                    group_box.Invoke(ulb, new object[] { group_box, obj });
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException || ex is System.ComponentModel.InvalidAsynchronousStateException)
                {
                }
            }
            else
            {
                group_box.Text = obj.ToString();
            }
        }

        /*
        private void UpdateBigLabel(Label Lbl, Object obj)
        {
            if (Lbl == null)
                return;

            if (Lbl.InvokeRequired)
            {
                UpdateLabelDelegate ulb = new UpdateLabelDelegate(UpdateBigLabel);
                if (Lbl != null)
                {
                    Lbl?.Invoke(ulb, new object[] { Lbl, obj });
                }
            }
            else
            {
                Lbl.Text = obj.ToString();
            }
        }
        */


        public void UpdateBigLabel(string Text)
        {
            //UpdateBigLabel(_big_num_label, Text);
            _groupBox.db_margin = Text;
        }

        public void UpdateTitle(string Title)
        {
            UpdateTitle(_groupBox, Title);
        }

        // The title column is only as wide as the longest title of the plain items (plus a little), not half of the group:
        // the values start closer to their titles and long values get more room. Call after adding the items.
        // AlignWith: a group above or below whose values should start in the same column (when its titles are wider)
        public void UseCompactTitles(DynamicPropertyGroup AlignWith = null)
        {
            var items = _items.OfType<DynamicPropertyItem>().ToList();
            if (items.Count == 0)
                return;

            int widest = AlignWith?._widest_title ?? 0;
            foreach (var item in items)
                widest = Math.Max(widest, TextRenderer.MeasureText(item.TitleText, _groupBox.Font).Width);
            _widest_title = widest;

            foreach (var item in items)
                item.SetCompactTitleWidth(widest + 4);
            foreach (var slider in _items.OfType<DynamicPropertySlider>())
                slider.SetCompactTitleWidth(widest + 4);
        }

        // The whole group folds away by a click on its title; "toggled" gets the new state.
        public void MakeFoldable(bool open, Action<bool> toggled)
        {
            _groupBox.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _groupBox.FoldOpen = open;
            foreach (Control control in _groupBox.Controls)
                control.Visible = open;
            _groupBox.TitleClicked += () =>
            {
                bool now = _groupBox.FoldOpen != true;
                _groupBox.FoldOpen = now;
                foreach (Control control in _groupBox.Controls)
                    control.Visible = now;
                toggled?.Invoke(now);
            };
        }

        // an own control below the items, as wide as the group
        public void AddControl(Control control)
        {
            int bottom = 22;
            foreach (Control other in _groupBox.Controls)
                bottom = Math.Max(bottom, other.Bottom);
            control.Location = new System.Drawing.Point(5, bottom + 2);
            control.Width = Math.Max(60, _groupBox.Width - 10);
            control.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _groupBox.Controls.Add(control);
        }

        // A foldable block: what is added after this belongs to it and is hidden while it is closed (orange arrow, as on
        // the Expert tab). Only as the last block of a group.
        public void AddFold(string Title, bool Open, Action<bool> Toggled)
        {
            var header = new Label { Text = Title, AutoSize = false, Height = 22, Left = 5, Width = 160, Cursor = Cursors.Hand,
                                     Padding = new Padding(16, 0, 0, 0), TextAlign = System.Drawing.ContentAlignment.MiddleLeft };
            Control last = _groupBox.Controls.Count > 0 ? _groupBox.Controls[_groupBox.Controls.Count - 1] : null;
            header.Top = last != null ? last.Top + last.Height + 5 : 25;
            header.Paint += (s, e) => TextRenderer.DrawText(e.Graphics, Open ? "\u25BC" : "\u25B6", header.Font,
                new System.Drawing.Rectangle(0, 0, 18, header.Height), Open ? System.Drawing.Color.White : System.Drawing.Color.Orange,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

            _groupBox.AutoSizeMode = AutoSizeMode.GrowAndShrink;    // shrinks again when the block is closed
            _groupBox.Controls.Add(header);
            _groupBox.ControlAdded += (s, e) => e.Control.Visible = Open;
            header.Click += (s, e) =>
            {
                Open = !Open;
                for (int i = _groupBox.Controls.IndexOf(header) + 1; i < _groupBox.Controls.Count; i++)
                    _groupBox.Controls[i].Visible = Open;
                header.Invalidate();
                Toggled?.Invoke(Open);
            };
        }

        public void AddItem(string Key, string Name)
        {
            _items.Add(new DynamicPropertyItem(_groupBox, Key, Name));
        }

        public void AddItem(string Key, string Name, Color color)
        {
            _items.Add(new DynamicPropertyItem(_groupBox, Key, Name, color));
        }

        public void AddItem(string Key, string Name, ContextMenuStrip MenuStrip)
        {
            var item = new DynamicPropertyItem(_groupBox, Key, Name, Color.Bisque);
            item.ContextMenu = MenuStrip;
            _items.Add(item);
        }

        // two values in one row, each updated under its own key; the menu belongs to the first one
        public void AddPair(string Key, string SecondKey, string Name, ContextMenuStrip MenuStrip = null)
        {
            var item = new DynamicPropertyItem(_groupBox, Key, Name, MenuStrip != null ? Color.Bisque : Color.Transparent);
            if (MenuStrip != null)
                item.ContextMenu = MenuStrip;
            item.AddSecondValue(SecondKey);
            _items.Add(item);
        }

        // the row whose second value has this key, or null
        private DynamicPropertyItem SecondOf(string Key)
        {
            return _items.OfType<DynamicPropertyItem>().FirstOrDefault(item => item.SecondKey == Key);
        }

        private string _mediaControlsKey;      // for the mouse wheel on the volume slider of a muted tuner

        public void AddSlider(string Key, string Name, int min, int max)
        {
            var item = new DynamicPropertySlider(_groupBox, Key, Name, min, max);
            item.OnSliderChanged += Item_OnSliderChanged;
            item.WheelAtZero = () =>
            {
                if (_mediaControlsKey != null)
                    ButtonPressedCallback(_mediaControlsKey, 0);     // the Mute button: unmute
            };
            _items.Add(item);
        }

        // Audio balance slider (#257): -100 (left ear) .. 0 (centre) .. +100 (right ear), the title shows C, L 40, R 100
        public void AddBalanceSlider(string Key, string Name)
        {
            var item = new DynamicPropertySlider(_groupBox, Key, Name, -100, 100, true);
            item.OnSliderChanged += Item_OnSliderChanged;
            _items.Add(item);
        }

        // Grey out the balance slider (and say why in the tooltip) when the player can't pan
        public void SetBalanceSupported(string Key, bool supported, string reason)
        {
            for (int c = 0; c < _items.Count; c++)
            {
                if (_items[c].Key == Key)
                {
                    (_items[c] as DynamicPropertySlider)?.SetSupported(supported, reason);
                    break;
                }
            }
        }

        void ButtonPressedCallback(string key, int function) // 0 = mute, 1 snapshot, 2 = record
        {
            OnMediaButtonPressed?.Invoke(key, function);
        }

        // showStopTS: pass false for sources whose tuner can't be stopped (see OTSource.StopTuner).
        public void AddMediaControls(string Key, string Name, bool showStopTS = true)
        {
            var item = new DynamicPropertyMediaControls(_groupBox, Key, Name, ButtonPressedCallback, showStopTS);
            _mediaControlsKey = Key;
            _items.Add(item);
        }

        private void Item_OnSliderChanged(string key, int value)
        {
            OnSlidersChanged?.Invoke(key, value);
        }

        public void UpdateColor(string Key, Color Col)
        {
            // this can probably be done more efficient, but will do for now
            for (int c = 0; c < _items.Count; c++)
            {
                if (_items[c].Key == Key)
                {
                    _items[c].UpdateColor(Col);
                    break;
                }
            }

        }

        // Shows the value of the item with this key in this text colour (not its title). Only for plain items.
        public void SetValueTextColor(string Key, Color Col)
        {
            for (int c = 0; c < _items.Count; c++)
            {
                if (_items[c].Key == Key)
                {
                    (_items[c] as DynamicPropertyItem)?.SetValueTextColor(Col);
                    break;
                }
            }
        }

        // Shows the value of the item with this key in bold (not its title). Only for plain items.
        public void SetValueBold(string Key)
        {
            for (int c = 0; c < _items.Count; c++)
            {
                if (_items[c].Key == Key)
                {
                    (_items[c] as DynamicPropertyItem)?.SetValueBold();
                    break;
                }
            }
        }

        public void UpdateValue(string Key, string Value)
        {
            var second = SecondOf(Key);
            if (second != null)
            {
                second.UpdateSecondValue(Value);
                return;
            }

            // this can probably be done more efficient, but will do for now
            for (int c = 0; c < _items.Count; c++)
            {
                if (_items[c].Key == Key)
                {
                    _items[c].UpdateValue(Value);
                    break;
                }
            }
        }

        // Text colour of the value of the item with this key while running, Color.Empty = the normal colour
        public void UpdateValueTextColor(string Key, Color Col)
        {
            for (int c = 0; c < _items.Count; c++)
            {
                if (_items[c].Key == Key)
                {
                    _items[c].UpdateValueTextColor(Col);
                    break;
                }
            }
        }

        public void UpdateMuteButtonColor(string Key, Color Col)
        {
            // this can probably be done more efficient, but will do for now
            for (int c = 0; c < _items.Count; c++)
            {
                if (_items[c].Key == Key)
                {
                    _items[c].UpdateMuteButtonColor(Col);
                    break;
                }
            }
        }

        public void UpdateTeleButton(string Key, TeleState state)
        {
            for (int c = 0; c < _items.Count; c++)
            {
                if (_items[c].Key == Key)
                {
                    (_items[c] as DynamicPropertyMediaControls)?.SetTele(state);
                    break;
                }
            }
        }

        public void UpdateRecordButtonColor(string Key, Color Col)
        {
            // this can probably be done more efficient, but will do for now
            for (int c = 0; c < _items.Count; c++)
            {
                if (_items[c].Key == Key)
                {
                    _items[c].UpdateRecordButtonColor(Col);
                    break;
                }
            }
        }

        public void SetSnapshotTooltip(string Key, string path)
        {
            for (int c = 0; c < _items.Count; c++)
            {
                if (_items[c].Key == Key)
                {
                    (_items[c] as DynamicPropertyMediaControls)?.SetSnapshotTooltip(path);
                    break;
                }
            }
        }

        public void SetRecordTooltip(string Key, string path)
        {
            for (int c = 0; c < _items.Count; c++)
            {
                if (_items[c].Key == Key)
                {
                    (_items[c] as DynamicPropertyMediaControls)?.SetRecordTooltip(path);
                    break;
                }
            }
        }

        public void ShowNotice(string Key, string text)
        {
            for (int c = 0; c < _items.Count; c++)
            {
                if (_items[c].Key == Key)
                {
                    _items[c].ShowNotice(text);
                    break;
                }
            }
        }

        public void FlashStopButton(string Key)
        {
            for (int c = 0; c < _items.Count; c++)
            {
                if (_items[c].Key == Key)
                {
                    _items[c].FlashStopButton();
                    break;
                }
            }
        }

        public void UpdateStreamButtonColor(string Key, Color Col)
        {
            // this can probably be done more efficient, but will do for now
            for (int c = 0; c < _items.Count; c++)
            {
                if (_items[c].Key == Key)
                {
                    _items[c].UpdateStreamButtonColor(Col);
                    break;
                }
            }
        }

        public string GetValue(string key)
        {
            foreach (var item in _items)
            {
                if (item.Key == key)
                {
                    return item.LastValue;
                }
            }

            var second = SecondOf(key);
            if (second != null)
                return second.SecondValue;

            return ""; 
        }

        public Dictionary<string, string> GetAll()
        {
            Dictionary<string, string> data = new Dictionary<string, string>();

            foreach (var item in _items)
            {
                data.Add(item.Key, item.LastValue);
                if (item is DynamicPropertyItem pair && pair.SecondKey != null)
                    data.Add(pair.SecondKey, pair.SecondValue);
            }

            return data;
        }
    }
}
