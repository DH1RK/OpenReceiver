using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace opentuner
{
    // "Donate" (#407) and "Help" (#449) as small buttons in the title bar, above the right end of the tuner bar. The title bar belongs to Windows, so
    // each button is a window of its own without a frame that lies over it and follows the main window. The support link of the
    // start page opens the same page as the donate button.
    public partial class MainForm
    {
        private const string DonateUrl = "https://paypal.me/dh1rk";

        private const string WebsiteUrl = "https://www.dh1rk.de/openreceiver/";
        private const string VideoGuideUrl = "https://www.youtube.com";    // the start page until the video exists

        private TitleBarButtonWindow _donate_window;
        private TitleBarButtonWindow _help_window;
        private ContextMenuStrip _help_menu;

        private void BuildDonateMenu()
        {
            _donate_window = new TitleBarButtonWindow("\u2665 Boost your Karma", "Donate: support the development (opens PayPal in the browser)");
            _donate_window.Clicked += OpenDonatePage;
            _help_window = new TitleBarButtonWindow("Help", "Website and video guide");
            _help_window.Clicked += ShowHelpMenu;
            _help_menu = BuildHelpMenu();
            Shown += (s, e) =>
            {
                _donate_window.Owner = this;
                _help_window.Owner = this;
                PlaceDonateButton();
                var timer = new System.Windows.Forms.Timer { Interval = 500 };     // the tuner bar moves
                timer.Tick += (s2, e2) => PlaceDonateButton();
                timer.Start();
                FormClosed += (s2, e2) => { timer.Dispose(); _donate_window.Dispose(); _help_window.Dispose(); _help_menu.Dispose(); };
            };
            Move += (s, e) => PlaceDonateButton();
            Resize += (s, e) => PlaceDonateButton();
        }

        // Help stands at the right, the donate button left of it
        private void PlaceDonateButton()
        {
            if (_donate_window == null || _donate_window.IsDisposed || _donate_window.Owner == null || !IsHandleCreated)
                return;

            // the caption buttons give the height and the right limit; without a title bar (full screen) there is no button
            if (!(Visible && WindowState != FormWindowState.Minimized && FormBorderStyle != FormBorderStyle.None
                && DwmGetWindowAttribute(Handle, DWMWA_CAPTION_BUTTON_BOUNDS, out RECT buttons, Marshal.SizeOf<RECT>()) == 0
                && buttons.Bottom > buttons.Top))
            {
                PlaceTitleBarButton(_donate_window, Rectangle.Empty);
                PlaceTitleBarButton(_help_window, Rectangle.Empty);
                return;
            }

            GetWindowRect(Handle, out RECT window);

            int height = Math.Max(16, buttons.Bottom - buttons.Top - 6);
            int top = window.Top + buttons.Top + 3;
            int limit = window.Left + buttons.Left - 8;

            // the right edge of the tuner bar when it is there, but never over the caption buttons
            TunerBar bar = _tuner_bar_panel != null && _tuner_bar_panel.Visible ? _tuner_bar_row : _tuner_bar;
            int right = limit;
            if (bar != null && bar.Visible && bar.IsHandleCreated)
                right = Math.Min(limit, bar.PointToScreen(new Point(bar.Width, 0)).X);

            int title_end = window.Left + TextRenderer.MeasureText(Text, SystemFonts.CaptionFont).Width + 50;

            // a narrow window loses the donate button first, Help stays
            foreach (TitleBarButtonWindow button in new[] { _help_window, _donate_window })
            {
                int width = button.WidthFor(height);
                int left = right - width;
                PlaceTitleBarButton(button, left > title_end ? new Rectangle(left, top, width, height) : Rectangle.Empty);
                right = left - 4;
            }
        }

        private static void PlaceTitleBarButton(TitleBarButtonWindow button, Rectangle bounds)
        {
            bool show = !bounds.IsEmpty;
            if (show && button.Bounds != bounds)
                button.Bounds = bounds;
            if (button.Visible != show)
                button.Visible = show;
        }

        private ContextMenuStrip BuildHelpMenu()
        {
            var menu = new ContextMenuStrip { Font = new Font("Segoe UI Semibold", 10f), ShowImageMargin = false };
            menu.Items.Add("Website", null, (s, e) => opentuner.Utilities.CommonFunctions.OpenUrl(WebsiteUrl));
            menu.Items.Add("Video guide", null, (s, e) => opentuner.Utilities.CommonFunctions.OpenUrl(VideoGuideUrl));
            DarkTheme.ApplyMenu(menu);
            return menu;
        }

        private void ShowHelpMenu()
        {
            Activate();    // so that a click elsewhere closes the menu
            _help_menu.Show(new Point(_help_window.Left, _help_window.Bottom));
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
    internal sealed class TitleBarButtonWindow : Form
    {
        private const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
        private const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
        private readonly string _caption;
        private readonly ToolTip _tip = new ToolTip { ShowAlways = true };
        private Font _font;
        private bool _hover;

        public event Action Clicked;

        public TitleBarButtonWindow(string caption, string tip)
        {
            _caption = caption;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            MinimumSize = new Size(1, 1);
            BackColor = DarkTheme.Frame;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            ResizeRedraw = true;
            _tip.SetToolTip(this, tip);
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

        public int WidthFor(int height) => TextRenderer.MeasureText(_caption, FontFor(height)).Width + 14;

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
            TextRenderer.DrawText(e.Graphics, _caption, FontFor(Height), ClientRectangle, Color.FromArgb(100, 180, 255),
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
