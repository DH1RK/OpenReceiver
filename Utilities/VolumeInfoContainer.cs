using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Serilog;

namespace opentuner.Utilities
{
    public class VolumeInfoContainer : PictureBox
    {
        private int _last_volume = 0;
        private static readonly Font _percent_font = new Font("Segoe UI Semibold", 7);
        private Timer _timer;

        // a click or a drag in the bar asks for this level (#510)
        public event Action<int> VolumeChosen;
        private bool _mouse_over;

        public VolumeInfoContainer()
        {
            BackColor = Color.Black;
            Dock = DockStyle.Right;
            Width = 25;
            Visible = false;

            _timer = new Timer();
            _timer.Tick += _timer_Tick;
            _timer.Interval = 1500;
        }

        // half transparent over the video (#525)
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= OverlayWindow.WS_EX_LAYERED;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            OverlayWindow.Apply(this);
        }

        private void _timer_Tick(object sender, EventArgs e)
        {
            _timer.Stop();
            Visible = false;
        }

        // under the mouse the bar stays
        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _mouse_over = true;
            _timer.Stop();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _mouse_over = false;
            _timer.Stop();
            _timer.Start();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Choose(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = Cursors.Hand;
            Choose(e);
        }

        // the level at this height, the reverse of the drawing in OnPaint
        private void Choose(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || Height <= 7)
                return;

            int volume = (int)Math.Round((Height - 3 - e.Y) * 200.0 / (Height - 7));
            volume = Math.Max(0, Math.Min(VolumeSteps.Maximum, volume));
            if (volume != _last_volume)
                VolumeChosen?.Invoke(volume);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            // Do not call base.OnPaintBackground(pevent) to prevent clearing the background
        }

        public void UpdateVolume(int volume)
        {
            _last_volume = volume;
            Invalidate();

            Visible = true;
            _timer.Stop();
            if (!_mouse_over)
                _timer.Start();
        }

        protected override void OnPaint(PaintEventArgs pe)
        {
            base.OnPaint(pe);

            pe.Graphics.FillRectangle(Brushes.Black, 0, 0, Width, Height);
            pe.Graphics.DrawRectangle(Pens.White, 1, 1, Width-2, Height-2);

            int bar_size = (int)((Height - 7) * (_last_volume / 200.0));

            Rectangle barRect = new Rectangle(4, Height - 3 - bar_size, Width - 7, bar_size);
            pe.Graphics.FillRectangle(Brushes.White, barRect);
            // the percentage sits on top of the bar and moves with it; with a (nearly) full bar there is no room above it, then
            // it stands inside the bar in black
            string text = _last_volume.ToString() + "%";
            float text_height = pe.Graphics.MeasureString(text, _percent_font).Height;
            float bar_top = Height - 3 - bar_size;
            float text_y = bar_top - text_height;

            if (text_y >= 2)
            {
                pe.Graphics.DrawString(text, _percent_font, Brushes.White, new PointF(0, text_y));
            }
            else
            {
                pe.Graphics.DrawString(text, _percent_font, Brushes.Black, new PointF(0, bar_top + 1));
            }
        }
    }


}
