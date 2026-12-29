using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace opentuner.Utilities
{
    // The number of the tuner in a coloured circle at the top left of its video, in the colours of the marks in the BATC spectrum (#365).
    // Like the station text it is a sibling of the video control and lies in front of it. It is a layered window with its own alpha
    // channel, so the edge of the circle is smooth without a frame or a background; mouse clicks go through to the video.
    public sealed class TunerNumberBadge : Control
    {
        private const int Margin_ = 3;
        private const float DiameterAt96 = 18f;     // the circle
        private const float DigitsAt96 = 10f;       // pixels: smaller than the text of the info line (12 pt)
        private const float SquareAt96 = 3f;        // how far the shape behind a number stands out around the circle
        private static readonly Color ShapeColor = Color.FromArgb(72, 72, 72);
        private const int WM_NCHITTEST = 0x0084;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int ULW_ALPHA = 2;
        private static readonly IntPtr HTTRANSPARENT = new IntPtr(-1);

        private readonly Control _video;
        private readonly int _tuner;
        private bool _wanted = true;
        private bool _drawn;
        private readonly opentuner.MediaSources.TunerShape _shape;     // the kind of input (#408, #516)

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int CX, CY; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, IntPtr pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);

        public TunerNumberBadge(Control video, int tuner, opentuner.MediaSources.TunerShape shape = opentuner.MediaSources.TunerShape.None)
        {
            _shape = shape;
            _video = video;
            _tuner = tuner;
            SetStyle(ControlStyles.Selectable, false);
            Visible = false;

            _video.SizeChanged += (s, e) => Place();
            _video.LocationChanged += (s, e) => Place();
            _video.VisibleChanged += (s, e) => Place();
            // full screen, large view, own window: the views move the video, the badge goes with it
            _video.ParentChanged += (s, e) => Attach();
            Attach();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED;
                return cp;
            }
        }

        private void Attach()
        {
            Parent = _video.Parent;
            Place();
        }

        // false: no badge (a single tuner has no need for a number)
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Wanted
        {
            get { return _wanted; }
            set
            {
                if (_wanted == value)
                    return;
                _wanted = value;
                Place();
            }
        }

        public void Place()
        {
            float factor = DeviceDpi / 96f;
            int size = (int)Math.Ceiling((DiameterAt96 + (_shape != opentuner.MediaSources.TunerShape.None ? 2 * SquareAt96 : 0)) * factor);
            bool show = _wanted && _video.Visible && _video.Width > 3 * size && _video.Height > 3 * size;

            if (show)
            {
                Bounds = new Rectangle(_video.Left + Margin_, _video.Top + OverlayWindow.TopInset(_video) + Margin_, size, size);
                if (Visible && IsHandleCreated)
                    Render();
            }

            if (Visible != show)
            {
                try
                {
                    Visible = show;
                    if (show)
                        Render();
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    // the system does not give a layered child window: no number, but the program runs on
                    _wanted = false;
                    Serilog.Log.Warning(ex, "The number badge of tuner {Tuner} could not be created", _tuner + 1);
                }
            }
            if (show)
                BringToFront();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _drawn = false;
            if (Visible)
                Render();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible && IsHandleCreated && !_drawn)
                Render();
        }

        // a layered window shows nothing until it is given a picture
        private void Render()
        {
            if (!IsHandleCreated || Width <= 0 || Height <= 0)
                return;

            float factor = DeviceDpi / 96f;
            using (var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    var circle = new RectangleF(0, 0, Width, Height);
                    if (_shape != opentuner.MediaSources.TunerShape.None)
                    {
                        using (var back = new SolidBrush(ShapeColor))
                            TunerMarker.FillShape(g, _shape, back, circle);
                        circle.Inflate(-SquareAt96 * factor, -SquareAt96 * factor);
                    }
                    using (var disc = new SolidBrush(TunerMarker.ColorOf(_tuner)))
                        g.FillEllipse(disc, circle);

                    // the digits as a path, the middle of their outline in the middle of the circle (as in the spectrum)
                    using (var font = new Font("Segoe UI Semibold", DigitsAt96 * factor, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var digits = new GraphicsPath())
                    {
                        digits.AddString((_tuner + 1).ToString(), font.FontFamily, (int)font.Style, font.Size, PointF.Empty, StringFormat.GenericTypographic);
                        RectangleF outline = digits.GetBounds();
                        using (var move = new Matrix())
                        {
                            move.Translate(Width / 2f - (outline.X + outline.Width / 2f), Height / 2f - (outline.Y + outline.Height / 2f));
                            digits.Transform(move);
                        }
                        g.FillPath(Brushes.White, digits);
                    }
                }

                IntPtr screen_dc = GetDC(IntPtr.Zero);
                IntPtr memory_dc = CreateCompatibleDC(screen_dc);
                IntPtr hbitmap = bitmap.GetHbitmap(Color.FromArgb(0));
                IntPtr old = SelectObject(memory_dc, hbitmap);
                try
                {
                    var size = new SIZE { CX = Width, CY = Height };
                    var source = new POINT();
                    var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };   // AC_SRC_OVER, AC_SRC_ALPHA
                    _drawn = UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, ref size, memory_dc, ref source, 0, ref blend, ULW_ALPHA);
                }
                finally
                {
                    SelectObject(memory_dc, old);
                    DeleteObject(hbitmap);
                    DeleteDC(memory_dc);
                    ReleaseDC(IntPtr.Zero, screen_dc);
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // the picture comes from UpdateLayeredWindow
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST)
            {
                m.Result = HTTRANSPARENT;
                return;
            }
            base.WndProc(ref m);
        }
    }
}
