using System;
using System.Drawing;
using System.Windows.Forms;

namespace opentuner.ExtraFeatures.BATCSpectrum
{
    // The "Auto" menu of the tuner bar (#337): three actions, each with its own box for the beacon. A click on a box only
    // switches it and leaves the menu open, a click on the action runs it and closes the menu. Below them three
    // actions without a box: sort the received stations to the first tuners, stop all, and remove all notches.
    internal sealed class AutoMenu : Control
    {
        private const int RowHeight = 26, MenuWidth = 340, BoxWidth = 90, Rows = 6, BoxRows = 3;

        private readonly BATCSpectrum _spectrum;
        private int _hover_row = -1;
        private bool _hover_box;
        private Action _close;

        private AutoMenu(BATCSpectrum spectrum)
        {
            _spectrum = spectrum;
            DoubleBuffered = true;
            Font = new Font("Segoe UI Semibold", 9F);
            float factor = DeviceDpi / 96f;
            Size = new Size((int)(MenuWidth * factor), (int)(Rows * RowHeight * factor));
        }

        public static void Show(BATCSpectrum spectrum, Control owner, Point at)
        {
            var menu = new AutoMenu(spectrum);
            var host = new ToolStripControlHost(menu) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = menu.Size };
            var drop_down = new ToolStripDropDown { Padding = Padding.Empty, BackColor = Color.FromArgb(48, 48, 48) };
            drop_down.Items.Add(host);
            menu._close = drop_down.Close;
            drop_down.Closed += (s, e) => owner.BeginInvoke(new MethodInvoker(drop_down.Dispose));
            drop_down.Show(owner, at);
        }

        private int Scaled(int value) => (int)(value * DeviceDpi / 96f);

        private bool BeaconOf(int row) => row == 0 ? _spectrum.FillBeacon : row == 1 ? _spectrum.NewBeacon : _spectrum.ScanBeacon;

        private string TextOf(int row)
        {
            switch (row)
            {
                case 0:
                    return "Fill from left (once)";
                case 1:
                    return "New stations get a tuner";
                case 3:
                    return "Sort from left";
                case 4:
                    return "Stop all";
                case 5:
                    return "Remove all notches (" + _spectrum.NotchCount + ")";
                default:
                    int tuner = _spectrum.ScanTuner >= 0 ? _spectrum.ScanTuner : _spectrum.NextScanTuner();
                    return "Timed: tuner " + (tuner + 1) + " scans";
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Color.FromArgb(48, 48, 48));

            for (int row = 0; row < Rows; row++)
            {
                var area = new Rectangle(0, row * Scaled(RowHeight), Width, Scaled(RowHeight));
                var box = new Rectangle(Width - Scaled(BoxWidth), area.Y, Scaled(BoxWidth), area.Height);
                if (row == _hover_row)
                {
                    using (var back = new SolidBrush(Color.FromArgb(95, 105, 115)))
                        g.FillRectangle(back, row >= BoxRows ? area : _hover_box ? box : new Rectangle(0, area.Y, box.X, area.Height));
                }

                bool on = row == 1 ? _spectrum.AutoNew : row == 2 && _spectrum.ScanTuner >= 0;
                if (on)
                    g.FillEllipse(Brushes.Orange, Scaled(8), area.Y + area.Height / 2 - Scaled(4), Scaled(8), Scaled(8));
                TextRenderer.DrawText(g, TextOf(row), Font, new Rectangle(Scaled(22), area.Y, box.X - Scaled(22), area.Height),
                    row == 5 && _spectrum.NotchCount == 0 ? Color.Gray : Color.White, TextFormatFlags.VerticalCenter);
                if (row >= BoxRows)
                {
                    if (row == BoxRows)
                        g.DrawLine(Pens.Gray, Scaled(8), area.Y, Width - Scaled(8), area.Y);
                    continue;
                }

                var check = new Rectangle(box.X + Scaled(6), area.Y + area.Height / 2 - Scaled(7), Scaled(14), Scaled(14));
                g.DrawRectangle(Pens.Silver, check);
                if (BeaconOf(row))
                {
                    using (var pen = new Pen(Color.Orange, 2f))
                        g.DrawLines(pen, new[] { new Point(check.X + 3, check.Y + check.Height / 2), new Point(check.X + check.Width / 2 - 1, check.Bottom - 3), new Point(check.Right - 2, check.Y + 3) });
                }
                TextRenderer.DrawText(g, "Beacon", Font, new Rectangle(check.Right + Scaled(6), area.Y, box.Right - check.Right - Scaled(6), area.Height),
                    Color.Silver, TextFormatFlags.VerticalCenter);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int row = e.Y / Scaled(RowHeight);
            bool box = e.X >= Width - Scaled(BoxWidth);
            if (row != _hover_row || box != _hover_box)
            {
                _hover_row = row;
                _hover_box = box;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int row = e.Y / Scaled(RowHeight);
            if (row < 0 || row >= Rows)
                return;

            if (row < BoxRows && e.X >= Width - Scaled(BoxWidth))
            {
                if (row == 0)
                    _spectrum.FillBeacon = !_spectrum.FillBeacon;
                else if (row == 1)
                    _spectrum.NewBeacon = !_spectrum.NewBeacon;
                else
                    _spectrum.ScanBeacon = !_spectrum.ScanBeacon;
                Invalidate();
                return;
            }

            _close();
            if (row == 0)
                _spectrum.FillFromLeft(_spectrum.FillBeacon);
            else if (row == 1)
                _spectrum.AutoNew = !_spectrum.AutoNew;
            else if (row == 2)
                _spectrum.ToggleScan();
            else if (row == 3)
                _spectrum.SortFromLeft();
            else if (row == 4)
                _spectrum.StopAll();
            else
                _spectrum.RemoveAllNotches();
        }
    }
}
