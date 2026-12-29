using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using static System.Windows.Forms.VisualStyles.VisualStyleElement.Header;
using Serilog;

namespace opentuner.Utilities
{
    public class DynamicPropertySlider : DynamicPropertyInterface
    {
        public delegate void SliderChanged(string key, int value);

        //private const int ItemHeight = 20;
        private opentuner.MediaSources.Minitiouner.SpectrumSlider _trackBar;

        private int _min;
        private int _max;

        public event SliderChanged OnSliderChanged;

        // volume slider at 0 = muted: the mouse wheel switches on again instead of counting up from 0 (#489)
        public Action WheelAtZero;

        protected GroupBox _parent;
        protected string _key;
        protected string _title;
        protected string _value;
        protected Label _titleLabel;
        private Label _valueLabel;          // the setting, behind the slider
        
        public override string Key
        {
            get { return _key; }
            set { _key = value; }
        }

        public override string LastValue => _value;

        // true: the slider is an audio balance (-100 left .. 0 centre .. +100 right, #257) and not a volume (0 .. 200 %)
        private readonly bool _balance;

        public DynamicPropertySlider(GroupBox Group, string Key, string Title, int Min, int Max, bool Balance = false)
        {
            _min = Min;
            _max = Max;
            _balance = Balance;

            InitComponents(Group, Key, Title);
        }

        // A balance slider of a player that can't pan (VLC): greyed out, the tooltip says why.
        public void SetSupported(bool supported, string reason)
        {
            if (_trackBar == null)
                return;

            // the video-out event comes from a player thread
            if (_trackBar.InvokeRequired)
            {
                try { _trackBar.BeginInvoke(new Action(() => SetSupported(supported, reason))); }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException) { }
                return;
            }

            // not used: in the middle (C), not at a value of an earlier player
            if (!supported && _balance)
                _trackBar.Value = 0;

            _trackBar.Enabled = supported;
            // the labels of the dark design are white (DarkTheme.WhiteLabels), the Volume label stays as it is
            _titleLabel.ForeColor = _valueLabel.ForeColor = supported ? Color.White : Color.Gray;
            if (_toolTip == null)
                _toolTip = new ToolTip();
            _toolTip.SetToolTip(_trackBar, supported ? "" : reason);
            _toolTip.SetToolTip(_titleLabel, supported ? "" : reason);
        }

        private ToolTip _toolTip;

        // The setting behind the slider. The L or R of a balance off centre is red, like the letter in the info line.
        private class SideValueLabel : Label
        {
            protected override void OnPaint(PaintEventArgs e)
            {
                if (!Text.StartsWith("L ") && !Text.StartsWith("R "))
                {
                    base.OnPaint(e);
                    return;
                }

                const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping;
                int split = TextRenderer.MeasureText(e.Graphics, Text.Substring(0, 1), Font, Size.Empty, TextFormatFlags.NoPadding).Width + 4;

                var state = e.Graphics.Save();
                e.Graphics.SetClip(new Rectangle(0, 0, split, Height));
                TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Color.IndianRed, flags);
                e.Graphics.Restore(state);

                state = e.Graphics.Save();
                e.Graphics.SetClip(new Rectangle(split, 0, Math.Max(0, Width - split), Height));
                TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, flags);
                e.Graphics.Restore(state);
            }
        }

        private string ValueText()
        {
            if (!_balance)
                return _trackBar.Value + " %";

            // centre: "C", a side: "L 10 %"
            return opentuner.MediaPlayers.AudioBalance.ToText(_trackBar.Value) + (_trackBar.Value == 0 ? "" : " %");
        }

        // right of the slider, in the middle of its height
        private int _compact_title_width = 0;   // as in DynamicPropertyItem, so slider and values start in one column

        public void SetCompactTitleWidth(int width)
        {
            _compact_title_width = width;
            _parent_Resize(this, EventArgs.Empty);
        }

        private int TitleWidth()
        {
            int half = _parent.Width / 2 - 5;
            return _compact_title_width > 0 ? Math.Min(_compact_title_width, half) : half;
        }

        private void PlaceValueLabel()
        {
            _valueLabel.Left = _trackBar.Right + 4;
            _valueLabel.Width = Math.Max(10, _parent.Width - _valueLabel.Left - 2);
            _valueLabel.Top = _trackBar.Top;
        }

        protected void InitComponents(GroupBox Group, string Key, string Title)
        {
            _parent = Group;
            _key = Key;
            _title = Title;

            _parent.Resize += _parent_Resize;

            // create controls
            _titleLabel = new Label();
            //_titleLabel.BorderStyle = BorderStyle.FixedSingle;
            _titleLabel.AutoSize = false;
            _titleLabel.Width = _parent.Width / 2 - 5;
            //_titleLabel.Height = ItemHeight;

            using (Graphics g = _titleLabel.CreateGraphics())
            {
                SizeF textSize = g.MeasureString("Hyq", _titleLabel.Font);
                _titleLabel.Height = 2 + (int)Math.Ceiling(textSize.Height);
            }

            _titleLabel.Left = 5;
            _titleLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;

            if (_parent.Controls.Count == 0)
                _titleLabel.Top = _titleLabel.Height + 5;
            else
                _titleLabel.Top = _parent.Controls[_parent.Controls.Count - 1].Top + _parent.Controls[_parent.Controls.Count - 1].Height + 5;

            _trackBar = new opentuner.MediaSources.Minitiouner.SpectrumSlider();
            _trackBar.AutoSize = false;
            _trackBar.Top = _titleLabel.Top;
            _trackBar.Height = opentuner.MediaSources.Minitiouner.SpectrumSlider.StandardHeight;
            _titleLabel.Height = _trackBar.Height;   // the text stays in the middle of the slider
            _trackBar.Width = _parent.Width - _trackBar.Left - 5;
            _trackBar.Minimum = _min;
            _trackBar.Maximum = _max;

            _trackBar.Left = _titleLabel.Left + _titleLabel.Width + 5;
            _trackBar.Width = SliderWidth();
            _trackBar.Name = _key;

            if (_balance)
            {
                _trackBar.FillFromCentre = true;
                _trackBar.Value = 0;
            }

            // set initial value
            _titleLabel.Text = _title + " :";      // like the other rows
            _valueLabel = new SideValueLabel { AutoSize = false, Height = _trackBar.Height, TextAlign = System.Drawing.ContentAlignment.MiddleLeft, Text = ValueText() };
            PlaceValueLabel();
            _trackBar.ValueChanged += _trackBar_ValueChanged;
            _trackBar.MouseUp += _trackBar_MouseUp;
            _trackBar.MouseWheel += _trackBar_MouseWheel;


            _parent.Controls.Add(_titleLabel);
            _parent.Controls.Add(_valueLabel);      // before the slider: the next row is placed below the last control
            _parent.Controls.Add(_trackBar);
        }

        private void _trackBar_ValueChanged(object sender, EventArgs e)
        {
            OnSliderChanged?.Invoke(_key, _trackBar.Value);
            _valueLabel.Text = ValueText();
        }

        private int _wheel_rest;
        private bool _turned_to_zero;     // the wheel brought the volume to 0: turning on down must not switch it on again

        // One step of the volume scale per notch (#254), the same as the mouse wheel on the video: 1 % up to 20 %, then 5 %. The slider
        // moved SmallChange times the number of lines a notch scrolls in Windows before (6 % with the setting of 6 lines).
        private void _trackBar_MouseWheel(object sender, MouseEventArgs e)
        {
            if (e is HandledMouseEventArgs handled)
                handled.Handled = true;

            if (_balance)
            {
                // balance: 5 per notch
                _trackBar.Value += e.Delta > 0 ? 5 : e.Delta < 0 ? -5 : 0;
                return;
            }

            if (_trackBar.Value != 0)
                _turned_to_zero = false;

            // muted with the button: any movement switches on with the last volume (#489)
            if (_trackBar.Value == 0 && !_turned_to_zero && WheelAtZero != null)
            {
                _wheel_rest = 0;
                if (e.Delta != 0)
                    WheelAtZero();
                return;
            }

            int notches = VolumeSteps.Notches(ref _wheel_rest, e.Delta);
            if (notches == 0)
                return;

            _trackBar.Value = VolumeSteps.Turn(_trackBar.Value, notches);
            _turned_to_zero = _trackBar.Value == 0;
        }

        // Right click resets the volume slider to 100% (all three sources use this only for
        // volume, range 0-200) - quicker than dragging back after boosting or muting.
        private void _trackBar_MouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                // volume: 100 %, balance: centre
                _trackBar.Value = _balance ? 0 : Math.Max(_min, Math.Min(_max, 100));
            }
        }

        protected void _parent_Resize(object sender, EventArgs e)
        {
            _titleLabel.Width = TitleWidth();
            _trackBar.Left = _titleLabel.Left + _titleLabel.Width + 5;
            _trackBar.Width = SliderWidth();
            PlaceValueLabel();
        }

        // Volume and balance slider are 2/3 as long as the space to the right of the title (it was all of it, too long)
        private int SliderWidth()
        {
            int room = _parent.Width - _trackBar.Left - 5;
            return Math.Max(40, Math.Min(room * 2 / 3, room - 52));     // 52: "L 100 %" behind it
        }

        public override void UpdateValue(string Value)
        {
            int new_value = 0;

            _value = Value;

            if (Int32.TryParse(Value, out new_value))
            {
                //Log.Information("Update slider to " + new_value.ToString());
                _trackBar.Value = new_value;
            }
        }

        public override void UpdateColor(Color Col)
        {
            throw new NotImplementedException();
        }

        public override void UpdateMuteButtonColor(Color Col)
        {
            throw new NotImplementedException();
        }

        public override void UpdateRecordButtonColor(Color Col)
        {
            throw new NotImplementedException();
        }

        public override void UpdateStreamButtonColor(Color Col)
        {
            throw new NotImplementedException();
        }

        public override void ShowNotice(string text)
        {
            throw new NotImplementedException();
        }
    }
}
