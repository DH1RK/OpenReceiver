using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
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

        public int FullWidth => TextRenderer.MeasureText("00:00  DM2CFL - Hartmut Berlin  PlutoDVB2-0.5.16  H.265  AAC+  0:00:00", Font).Width;

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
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
            Cursor = _collapsible && e.Y < 4 + RowHeight ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);

            int row = RowHeight;
            int time_width = TextRenderer.MeasureText("00:00", Font).Width + 8;
            int duration_width = TextRenderer.MeasureText("0:00:00", Font).Width + 8;
            int video_width = TextRenderer.MeasureText("H.265", Font).Width + 8;
            int audio_width = TextRenderer.MeasureText("AAC+", Font).Width + 8;
            int rest = Math.Max(0, Width - time_width - video_width - audio_width - duration_width - 8);
            int name_width = Math.Max(0, rest * 11 / 20 - TextRenderer.MeasureText("000000", Font).Width);     // the provider takes what is left
            int provider_width = rest - name_width;
            int provider_x = 4 + time_width + name_width;
            int video_x = provider_x + provider_width + 4;
            int audio_x = video_x + video_width;
            const TextFormatFlags left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            const TextFormatFlags right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;

            int title_x = 4;
            if (_collapsible)
            {
                int size = row / 2, x = 6, middle = 4 + row / 2;
                Point[] triangle = _collapsed
                    ? new[] { new Point(x + 2, middle - size / 2), new Point(x + 2 + size * 2 / 3, middle), new Point(x + 2, middle + size / 2) }
                    : new[] { new Point(x, middle - size / 3), new Point(x + size, middle - size / 3), new Point(x + size / 2, middle + size / 3) };
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.FillPolygon(Brushes.Orange, triangle);
                title_x = x + size + 4;
            }
            TextRenderer.DrawText(g, "Last heard", Font, new Rectangle(title_x, 4, Width - title_x - 4, row), Color.Orange, left);
            if (Collapsed)
                return;

            int y = 4 + row;
            TextRenderer.DrawText(g, "Time", Font, new Rectangle(4, y, time_width, row), Color.Silver, left);
            TextRenderer.DrawText(g, "Station", Font, new Rectangle(4 + time_width, y, name_width, row), Color.Silver, left);
            TextRenderer.DrawText(g, "Provider", Font, new Rectangle(provider_x, y, provider_width, row), Color.Silver, left);
            TextRenderer.DrawText(g, "Video", Font, new Rectangle(video_x, y, video_width, row), Color.Silver, left);
            TextRenderer.DrawText(g, "Audio", Font, new Rectangle(audio_x, y, audio_width, row), Color.Silver, left);
            TextRenderer.DrawText(g, "TX", Font, new Rectangle(Width - 4 - duration_width, y, duration_width, row), Color.Silver, right);
            using (var line = new Pen(Color.FromArgb(95, 105, 115)))
                g.DrawLine(line, 4, y + row, Width - 4, y + row);

            foreach (HeardStation station in LastHeardList.Shared.Stations())
            {
                y += row;
                bool on_air = LastHeardList.OnAir(station);
                Color colour = on_air ? Color.LightGreen : Color.White;
                string time = on_air ? "now" : station.Seen.Date == DateTime.Today
                    ? station.Seen.ToString("HH:mm", CultureInfo.InvariantCulture) : station.Seen.ToString("dd.MM.", CultureInfo.InvariantCulture);
                TimeSpan d = station.Duration;
                string duration = d.TotalHours >= 1 ? (int)d.TotalHours + d.ToString("\\:mm\\:ss") : d.ToString("m\\:ss");

                TextRenderer.DrawText(g, time, Font, new Rectangle(4, y, time_width, row), colour, left);
                TextRenderer.DrawText(g, station.Name, Font, new Rectangle(4 + time_width, y, name_width, row), colour, left);
                TextRenderer.DrawText(g, station.Provider ?? "", Font, new Rectangle(provider_x, y, provider_width, row), on_air ? colour : Color.Silver, left);
                TextRenderer.DrawText(g, station.VideoCodec ?? "", Font, new Rectangle(video_x, y, video_width, row), colour, left);
                TextRenderer.DrawText(g, station.AudioCodec ?? "", Font, new Rectangle(audio_x, y, audio_width, row), colour, left);
                TextRenderer.DrawText(g, duration, Font, new Rectangle(Width - 4 - duration_width, y, duration_width, row), colour, right);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
