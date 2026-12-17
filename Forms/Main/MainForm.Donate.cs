using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace opentuner
{
    // "Donate" as a small button in the title bar, above BL / AUD (#407). The title bar belongs to Windows, so the button is a
    // window of its own without a frame that lies over it and follows the main window. The support link of the start page opens
    // the same page.
    public partial class MainForm
    {
        private const string DonateUrl = "https://paypal.me/dh1rk";

        private DonateButtonWindow _donate_window;

        private void BuildDonateMenu()
        {
            _donate_window = new DonateButtonWindow();
            _donate_window.Clicked += OpenDonatePage;
            Shown += (s, e) =>
            {
                _donate_window.Owner = this;
                PlaceDonateButton();
                var timer = new System.Windows.Forms.Timer { Interval = 500 };     // the tuner bar moves BL and AUD
                timer.Tick += (s2, e2) => PlaceDonateButton();
                timer.Start();
                FormClosed += (s2, e2) => { timer.Dispose(); _donate_window.Dispose(); };
            };
            Move += (s, e) => PlaceDonateButton();
            Resize += (s, e) => PlaceDonateButton();
        }

        private void PlaceDonateButton()
        {
            if (_donate_window == null || _donate_window.IsDisposed || _donate_window.Owner == null || !IsHandleCreated)
                return;

            // the caption buttons give the height and the right limit; without a title bar (full screen) there is no button
            bool show = Visible && WindowState != FormWindowState.Minimized && FormBorderStyle != FormBorderStyle.None
                && DwmGetWindowAttribute(Handle, DWMWA_CAPTION_BUTTON_BOUNDS, out RECT found, Marshal.SizeOf<RECT>()) == 0
                && found.Bottom > found.Top
;
            if (show)
            {
                GetWindowRect(Handle, out RECT window);
                DwmGetWindowAttribute(Handle, DWMWA_CAPTION_BUTTON_BOUNDS, out RECT buttons, Marshal.SizeOf<RECT>());

                int height = Math.Max(16, buttons.Bottom - buttons.Top - 6);
                int width = _donate_window.WidthFor(height);
                int limit = window.Left + buttons.Left - 8;

                // the right edge of AUD when the tuner bar is there, but never over the caption buttons
                TunerBar bar = _tuner_bar_panel != null && _tuner_bar_panel.Visible ? _tuner_bar_row : _tuner_bar;
                int right = limit;
                if (bar != null && bar.Visible && bar.IsHandleCreated)
                    right = Math.Min(limit, bar.PointToScreen(new Point(bar.Width, 0)).X);

                int left = right - width;
                int title_end = window.Left + TextRenderer.MeasureText(Text, SystemFonts.CaptionFont).Width + 50;
                show = left > title_end;
                if (show)
                {
                    var bounds = new Rectangle(left, window.Top + buttons.Top + 3, width, height);
                    if (_donate_window.Bounds != bounds)
                        _donate_window.Bounds = bounds;
                }
            }

            if (_donate_window.Visible != show)
                _donate_window.Visible = show;
        }

        private static void OpenDonatePage()
        {
            opentuner.Utilities.CommonFunctions.OpenUrl(DonateUrl);
        }

        private const int DWMWA_CAPTION_BUTTON_BOUNDS = 5;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    }

    // The button itself: it never takes the focus from the main window.
    internal sealed class DonateButtonWindow : Form
    {
        private const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
        private const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
        private const string Caption = "\u2665 Boost your Karma";

        private readonly ToolTip _tip = new ToolTip { ShowAlways = true };
        private Font _font;
        private bool _hover;

        public event Action Clicked;

        public DonateButtonWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            MinimumSize = new Size(1, 1);
            BackColor = DarkTheme.Frame;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            ResizeRedraw = true;
            _tip.SetToolTip(this, "Donate: support the development (opens PayPal in the browser)");
        }

        private Font FontFor(int height)
        {
            float size = Math.Max(10, height * 0.62f);
            if (_font == null || _font.Size != size)
            {
                _font?.Dispose();
                _font = new Font("Segoe UI Semibold", size, GraphicsUnit.Pixel);
            }
            return _font;
        }

        public int WidthFor(int height) => TextRenderer.MeasureText(Caption, FontFor(height)).Width + 14;

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                return p;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)MA_NOACTIVATE;
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var back = new SolidBrush(_hover ? Color.FromArgb(63, 70, 76) : BackColor))
                e.Graphics.FillRectangle(back, ClientRectangle);
            TextRenderer.DrawText(e.Graphics, Caption, FontFor(Height), ClientRectangle, Color.FromArgb(100, 180, 255),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left)
                Clicked?.Invoke();
        }
    }
}
