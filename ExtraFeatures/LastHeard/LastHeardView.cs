using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace opentuner.ExtraFeatures.LastHeard
{
    // The table of the stations heard last (#417): time, station, provider, codecs, duration of the last transmission.
    public sealed class LastHeardView : Control
    {
        private readonly Timer _timer = new Timer { Interval = 1000 };

        public LastHeardView()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Font = new Font("Segoe UI Semibold", 10F);
            BackColor = Color.FromArgb(48, 48, 48);
            _timer.Tick += (s, e) => Invalidate();
            _timer.Start();
        }

        // below the Properties the list can be folded to its title (triangle before it)
        private bool _collapsible, _collapsed;
        public event Action CollapsedChanged;
        public event Action StatisticsRequested;    // the button right in the title (#465)

        private Rectangle StatisticsButton
        {
            get
            {
                int w = TextRenderer.MeasureText("Statistics", Font).Width + 8;
                return new Rectangle(Math.Max(0, Width - w - 4), 3, w, RowHeight);
            }
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Collapsed => _collapsible && _collapsed;

        public void MakeCollapsible(bool collapsed)
        {
            _collapsible = true;
            _collapsed = collapsed;
            Invalidate();
        }

        private int RowHeight => Font.Height + 4;

        // the height of the title, the headings and the ten rows
        public int FullHeight => Collapsed ? RowHeight + 8 : RowHeight * (LastHeardList.Count + 2) + 8;

        public int FullWidth => _widths != null ? 8 + _widths.Sum()
            : TextRenderer.MeasureText("00:00  DM2CFL - Hartmut Berlin  PlutoDVB2-0.5.16  H.265  AAC+  0:00:00", Font).Width;

        private const int Columns = 6, MinColumn = 20;
        private static readonly string[] Headings = { "Time", "Station", "Provider", "Video", "Audio", "TX" };
        private int[] _widths;                  // set by dragging in the headings, null = automatic
        private int _drag = -1, _drag_start, _drag_width;
        public event Action ColumnWidthsChanged;

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int[] ColumnWidths
        {
            get => _widths == null ? null : (int[])_widths.Clone();
            set
            {
                _widths = value != null && value.Length == Columns ? value.Select(v => Math.Max(MinColumn, v)).ToArray() : null;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int column = e.Button == MouseButtons.Left ? BorderAt(e.Location) : -1;
            if (column < 0)
                return;
            _drag = column;
            _drag_start = e.X;
            _drag_width = (_widths ?? ShownWidths())[column];
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_drag >= 0 && e.Button == MouseButtons.Left)
            {
                _drag = -1;
                if (_widths != null)
                    ColumnWidthsChanged?.Invoke();
                return;
            }
            if (e.Button == MouseButtons.Left && StatisticsButton.Contains(e.Location))
            {
                StatisticsRequested?.Invoke();
                return;
            }
            if (_collapsible && e.Button == MouseButtons.Left && e.Y < 4 + RowHeight)
            {
                _collapsed = !_collapsed;
                Invalidate();
                CollapsedChanged?.Invoke();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_drag >= 0)
            {
                // the first real movement takes over the widths as they are
                if (_widths == null && e.X == _drag_start)
                    return;
                _widths ??= ShownWidths();
                _widths[_drag] = Math.Max(MinColumn, _drag_width + e.X - _drag_start);
                Invalidate();
                return;
            }
            Cursor = BorderAt(e.Location) >= 0 ? Cursors.VSplit
                : StatisticsButton.Contains(e.Location) || (_collapsible && e.Y < 4 + RowHeight) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);

            int row = RowHeight;
            int[] x, w;
            ColumnLayout(out x, out w);
            const TextFormatFlags left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            const TextFormatFlags right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;

            int title_x = 4;
            if (_collapsible)
            {
                int size = row / 2, tx = 6, middle = 4 + row / 2;
                Point[] triangle = _collapsed
                    ? new[] { new Point(tx + 2, middle - size / 2), new Point(tx + 2 + size * 2 / 3, middle), new Point(tx + 2, middle + size / 2) }
                    : new[] { new Point(tx, middle - size / 3), new Point(tx + size, middle - size / 3), new Point(tx + size / 2, middle + size / 3) };
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.FillPolygon(Brushes.Orange, triangle);
                title_x = tx + size + 4;
            }
            TextRenderer.DrawText(g, "Last heard", Font, new Rectangle(title_x, 4, Width - title_x - 4, row), Color.Orange, left);
            Rectangle button = StatisticsButton;
            using (var back = new SolidBrush(Color.FromArgb(63, 70, 76)))
                g.FillRectangle(back, button);
            TextRenderer.DrawText(g, "Statistics", Font, button, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (Collapsed)
                return;

            int y = 4 + row;
            for (int i = 0; i < Columns; i++)
                if (w[i] > 0)
                    TextRenderer.DrawText(g, Headings[i], Font, new Rectangle(x[i], y, w[i], row), Color.Silver, i == Columns - 1 ? right : left);
            using (var line = new Pen(Color.FromArgb(95, 105, 115)))
            {
                g.DrawLine(line, 4, y + row, Width - 4, y + row);
                // where a column can be dragged wider or narrower
                for (int i = 0; i < Columns - 1; i++)
                    if (w[i] > 0)
                        g.DrawLine(line, x[i] + w[i] - 3, y + 3, x[i] + w[i] - 3, y + row - 3);
            }

            foreach (HeardStation station in LastHeardList.Shared.Stations())
            {
                y += row;
                bool on_air = LastHeardList.OnAir(station);
                Color colour = on_air ? Color.LightGreen : Color.White;
                string time = on_air ? "now" : station.Seen.Date == DateTime.Today
                    ? station.Seen.ToString("HH:mm", CultureInfo.InvariantCulture) : station.Seen.ToString("dd.MM.", CultureInfo.InvariantCulture);
                TimeSpan d = station.Duration;
                string duration = d.TotalHours >= 1 ? (int)d.TotalHours + d.ToString("\\:mm\\:ss") : d.ToString("m\\:ss");

                string[] cells = { time, station.Name, station.Provider ?? "", station.VideoCodec ?? "", station.AudioCodec ?? "", duration };
                for (int i = 0; i < Columns; i++)
                {
                    if (w[i] <= 0)
                        continue;
                    // station and provider keep a little distance to the next column
                    int text_width = i == 1 || i == 2 ? Math.Max(1, w[i] - 4) : w[i];
                    TextRenderer.DrawText(g, cells[i], Font, new Rectangle(x[i], y, text_width, row),
                        i == 2 && !on_air ? Color.Silver : colour, i == Columns - 1 ? right : left);
                }
            }
        }

        // where the columns stand: the widths set by hand, otherwise as far as there is room
        private void ColumnLayout(out int[] x, out int[] w)
        {
            x = new int[Columns];
            w = new int[Columns];
            if (_widths != null)
            {
                for (int i = 0, at = 4; i < Columns; at += _widths[i], i++)
                {
                    x[i] = at;
                    w[i] = _widths[i];
                }
                return;
            }

            int time_width = TextRenderer.MeasureText("00:00", Font).Width + 8;
            int duration_width = TextRenderer.MeasureText("0:00:00", Font).Width + 8;
            int video_width = TextRenderer.MeasureText("H.265", Font).Width + 8;
            int audio_width = TextRenderer.MeasureText("AAC+", Font).Width + 8;

            // a narrow list: time and station always, then the duration, the others only as far as there is room
            int station_min = TextRenderer.MeasureText("00000000000000", Font).Width;
            int provider_min = TextRenderer.MeasureText("0000000000", Font).Width;
            int space = Math.Max(0, Width - time_width - 8);
            bool show_duration = space >= duration_width + station_min * 2 / 3;
            if (show_duration)
                space -= duration_width;
            int extra = space - station_min;
            bool show_provider = show_duration && extra >= provider_min;
            if (show_provider)
                extra -= provider_min;
            bool show_video = show_provider && extra >= video_width + 4;
            if (show_video)
                extra -= video_width + 4;
            bool show_audio = show_video && extra >= audio_width;
            if (show_audio)
                extra -= audio_width;

            int name_width = show_provider ? station_min + extra / 3 : space;
            int provider_width = show_provider ? provider_min + extra - extra / 3 : 0;
            int provider_x = 4 + time_width + name_width;
            int video_x = provider_x + provider_width + 4;
            int audio_x = video_x + video_width;
            if (!show_duration)
                duration_width = 0;
            if (!show_video)
                video_width = 0;
            if (!show_audio)
                audio_width = 0;

            w[0] = time_width;
            w[1] = name_width;
            w[2] = provider_width;
            w[3] = show_video ? video_width : 0;
            w[4] = show_audio ? audio_width : 0;
            w[5] = show_duration ? duration_width : 0;
            x[0] = 4;
            x[1] = 4 + time_width;
            x[2] = provider_x;
            x[3] = video_x;
            x[4] = audio_x;
            x[5] = Width - 4 - w[5];
        }

        // the widths as they are shown now, as the start for dragging: nothing moves, a hidden column gets its least width
        private int[] ShownWidths()
        {
            int[] x, w;
            ColumnLayout(out x, out w);
            var widths = new int[Columns];
            for (int i = 0; i < Columns; i++)
            {
                if (w[i] <= 0)
                {
                    widths[i] = TextRenderer.MeasureText(i == 2 ? "0000000000" : i == 3 ? "H.265" : i == 4 ? "AAC+" : "0:00:00", Font).Width + 8;
                    continue;
                }
                int next = i + 1;
                while (next < Columns && w[next] <= 0)
                    next++;
                widths[i] = Math.Max(MinColumn, next < Columns ? x[next] - x[i] : w[i]);
            }
            return widths;
        }

        // the column whose right border is at this place of the headings, -1 = none
        private int BorderAt(Point p)
        {
            if (Collapsed || p.Y < 4 + RowHeight || p.Y > 4 + 2 * RowHeight)
                return -1;
            int[] x, w;
            ColumnLayout(out x, out w);
            for (int i = Columns - 1; i >= 0; i--)
                if (w[i] > 0 && Math.Abs(p.X - (x[i] + w[i])) <= 4)
                    return i;
            return -1;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
