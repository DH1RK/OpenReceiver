using System;
using System.Drawing;
using System.Windows.Forms;
using opentuner.MediaSources;

namespace opentuner.Utilities
{
    // The state of the stream at the top right of its video (#385): "OK" in green, else the TS errors of the last seconds in
    // yellow (lost packets, scrambled, audio PTS jumps) or red (bad packets, lost sync, overflow, audio missing or off). Only while the tuner is locked, in the size of the settings.
    // A small opaque field, so Windows draws the text as sharp as in the info line; mouse clicks go through to the video while it says "OK" and
    // there is no earlier fault to read. The hover text stays as long as the mouse is on the field and does not change while it is read.
    public sealed class VideoStateOverlay : Control
    {
        private const int Margin_ = 3;
        private const int WM_NCHITTEST = 0x0084;
        private static readonly IntPtr HTTRANSPARENT = new IntPtr(-1);

        private readonly Control _video;
        private readonly MainSettings _settings;
        private string _text = "";
        private string _explanation = "";     // of the faults shown now, else of the last ones ("" = none since the lock)
        private string _lastFault = "";
        private bool _hover;
        private readonly ToolTip _tips = new ToolTip { ShowAlways = true };
        private Color _color = Color.LimeGreen;
        private int _font_size;

        public VideoStateOverlay(Control video, MainSettings settings)
        {
            _video = video;
            _settings = settings;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = Color.Black;
            Visible = false;

            _video.SizeChanged += (s, e) => Place();
            _video.LocationChanged += (s, e) => Place();
            _video.VisibleChanged += (s, e) => Place();
            // full screen, large view, own window: the views move the video, the state goes with it
            _video.ParentChanged += (s, e) => Attach();
            Attach();
        }

        private void Attach()
        {
            Parent = _video.Parent;
            Place();
        }

        public Func<string> PlayerFault;     // why the player shows nothing any more (#410), "" while all is well

        // the data of the tuner, several times a second (UI thread)
        public void UpdateData(OTSourceData data)
        {
            string text = "";
            string explanation = "";
            Color color = Color.LimeGreen;

            if (data.demod_locked)
            {
                var counts = new TSHealthCounts
                {
                    Continuity = data.ts_cc_errors,
                    Transport = data.ts_tei_errors,
                    Sync = data.ts_sync_losses,
                    Overflow = data.ts_buffer_overflows,
                    Scrambled = data.ts_scrambled,
                    AudioContinuity = data.ts_audio_cc_errors,
                    AudioPtsJumps = data.ts_audio_pts_jumps,
                    AudioGaps = data.ts_audio_gaps,
                    AudioState = data.ts_audio_state
                };
                text = TSHealth.Describe(counts);
                explanation = TSHealth.Explain(counts);

                if (data.ts_tei_errors > 0 || data.ts_sync_losses > 0 || data.ts_buffer_overflows > 0 || !string.IsNullOrEmpty(data.ts_audio_state))
                    color = Color.OrangeRed;
                else if (text.Length > 0)
                    color = Color.Gold;
                else
                    text = "OK";

                string fault = PlayerFault?.Invoke();
                if (!string.IsNullOrEmpty(fault))
                {
                    text = text == "OK" ? "PLAYER" : "PLAYER " + text;
                    explanation = explanation.Length > 0 ? fault + "\n" + explanation : fault;
                    color = Color.OrangeRed;
                }
            }

            // a fault stays readable after the field says "OK" again, until the tuner loses its lock
            if (!data.demod_locked)
                _lastFault = "";
            else if (explanation.Length > 0)
                _lastFault = "Last fault " + DateTime.Now.ToString("HH:mm:ss") + ":\n" + explanation;
            _explanation = explanation.Length > 0 ? explanation : _lastFault;

            int font_size = Math.Max(8, Math.Min(24, _settings.video_state_font));
            if (text == _text && color == _color && font_size == _font_size)
                return;

            _text = text;
            _color = color;
            _font_size = font_size;
            Place();
        }

        private Font TextFont() => new Font("Segoe UI Semibold", _font_size);

        public void Place()
        {
            bool show = _text.Length > 0 && _video.Visible;
            Size size = Size.Empty;
            if (show)
            {
                using (Font font = TextFont())
                    size = TextRenderer.MeasureText(_text, font);
                show = _video.Width > 2 * size.Width && _video.Height > 3 * size.Height;
            }

            if (show)
            {
                // while it is read the field does not shrink ("OK" is narrower), else it would slip away from the mouse
                int width = _hover ? Math.Max(size.Width, Width) : size.Width;
                Bounds = new Rectangle(_video.Right - width - Margin_, _video.Top + OverlayWindow.TopInset(_video) + Margin_, width, size.Height);
            }
            if (Visible != show)
                Visible = show;
            if (show)
            {
                BringToFront();
                Invalidate();
            }
        }

        // shown by hand: without a time limit, below the field and ending at its right edge, so that it does not cover the mouse
        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (_hover || _explanation.Length == 0)
                return;

            _hover = true;
            int width = TextRenderer.MeasureText(_explanation, SystemFonts.StatusFont).Width + 12;
            _tips.Show(_explanation, this, Math.Min(0, Width - width), Height + 4);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            HideTip();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
                HideTip();
        }

        private void HideTip()
        {
            if (!_hover)
                return;

            _hover = false;
            _tips.Hide(this);
            Place();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (Font font = TextFont())
                TextRenderer.DrawText(e.Graphics, _text, font, ClientRectangle, _color, BackColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST && _explanation.Length == 0)     // with something to read the mouse stays here
            {
                m.Result = HTTRANSPARENT;
                return;
            }
            base.WndProc(ref m);
        }
    }
}
