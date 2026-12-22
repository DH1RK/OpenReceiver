using opentuner.Utilities;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace opentuner.ExtraFeatures.Statistics
{
    // The window "Statistics" (#465): rankings and pie charts about the chosen period and every transmission in it, the newest on top.
    public sealed class StatisticsForm : Form
    {
        private static readonly (string text, TimeSpan span)[] Periods =
        {
            ("1 h", TimeSpan.FromHours(1)), ("24 h", TimeSpan.FromHours(TransmissionLog.KeepHours))
        };

        // heading, width, value for the table, key for sorting
        private sealed class Column
        {
            public string Heading;
            public int Width;
            public Func<Transmission, string> Text;
            public Func<Transmission, IComparable> Key;
            public bool Right;
        }

        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        private static readonly Column[] Columns =
        {
            new Column { Heading = "Time", Width = 95, Text = t => t.Started.ToString("dd.MM. HH:mm", Invariant), Key = t => t.Started },
            new Column { Heading = "Station", Width = 95, Text = t => t.Name, Key = t => t.Name },
            new Column { Heading = "Provider", Width = 150, Text = t => t.Provider, Key = t => t.Provider },
            new Column { Heading = "Video", Width = 60, Text = t => MediaStatus.CodecDisplayName(t.VideoCodec), Key = t => t.VideoCodec },
            new Column { Heading = "Resolution", Width = 85, Text = t => t.Resolution, Key = t => t.Resolution },
            new Column { Heading = "Audio", Width = 60, Text = t => t.AudioCodec, Key = t => t.AudioCodec },
            new Column { Heading = "MER", Width = 45, Right = true, Text = t => t.Samples > 0 ? t.Mer.ToString("0.0", Invariant) : "", Key = t => t.Mer },
            new Column { Heading = "D", Width = 40, Right = true, Text = t => t.Samples > 0 ? t.Margin.ToString("0.0", Invariant) : "", Key = t => t.Margin },
            new Column { Heading = "dBb", Width = 50, Right = true, Text = t => t.Dbb?.ToString("0.0", Invariant) ?? "", Key = t => t.Dbb ?? double.MinValue },
            new Column { Heading = "dBb peak", Width = 70, Right = true, Text = t => t.DbbPeak?.ToString("0.0", Invariant) ?? "", Key = t => t.DbbPeak ?? double.MinValue },
            new Column { Heading = "MHz", Width = 85, Right = true, Text = t => (t.FrequencyKHz / 1000.0).ToString("0.000", Invariant), Key = t => t.FrequencyKHz },
            new Column { Heading = "kS", Width = 50, Right = true, Text = t => t.SymbolRate > 0 ? t.SymbolRate.ToString(Invariant) : "", Key = t => t.SymbolRate },
            new Column { Heading = "MODCOD", Width = 90, Text = t => t.Modcod, Key = t => t.Modcod },
            new Column { Heading = "Duration", Width = 75, Right = true, Text = t => Time(t.Duration), Key = t => t.Duration },
            new Column { Heading = "Payload", Width = 120, Text = t => t.PayloadSamples > 0
                ? "video " + Percent(t.VideoShare) + ", audio " + Percent(t.AudioShare) + ", null " + Percent(t.NullShare) + ", other " + Percent(t.OtherShare) : "",
                Key = t => t.Usage ?? -1 },
            new Column { Heading = "Efficiency", Width = 80, Text = t => t.Usage is double u ? (t.Rating + " " + Percent(u)).Trim() : "", Key = t => t.Usage ?? -1 }
        };

        private readonly Label _summary = new Label { AutoSize = true, ForeColor = Color.Silver };
        private readonly TextBox _filter = new TextBox { Width = 220, PlaceholderText = "Filter: station, codec, frequency ..." };
        private readonly List<FlexButton> _period_buttons = new List<FlexButton>();
        private readonly OverviewPanel _overview = new OverviewPanel { Dock = DockStyle.Top, Height = 150 };
        private readonly DataGridView _grid = new DataGridView();
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 5000 };
        private List<Transmission> _shown = new List<Transmission>();
        private int _period = 1;            // 24 h
        private int _sort_column;           // Time
        private bool _sort_descending = true;

        public StatisticsForm()
        {
            Text = "OpenReceiver - Statistics";
            ShowInTaskbar = false;
            MinimumSize = new Size(640, 320);
            ClientSize = new Size(1340, 620);
            Font = new Font("Segoe UI Semibold", 9.5f);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(6, 6, 6, 0), WrapContents = false };
            for (int i = 0; i < Periods.Length; i++)
            {
                int chosen = i;
                var button = new FlexButton { Text = Periods[i].text, Width = 64, Height = 28 };
                button.Click += (s, e) => { _period = chosen; Fill(); };
                _period_buttons.Add(button);
                bar.Controls.Add(button);
            }
            _filter.Margin = new Padding(12, 4, 6, 0);
            _filter.TextChanged += (s, e) => Fill();
            bar.Controls.Add(_filter);
            _summary.Margin = new Padding(12, 7, 0, 0);
            bar.Controls.Add(_summary);

            _grid.Dock = DockStyle.Fill;
            _grid.VirtualMode = true;
            _grid.ReadOnly = true;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersVisible = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.BorderStyle = BorderStyle.None;
            _grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            _grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            _grid.ColumnHeadersHeight = 28;
            _grid.EnableHeadersVisualStyles = false;
            _grid.BackgroundColor = DarkTheme.Frame;
            _grid.GridColor = Color.FromArgb(80, 88, 96);
            _grid.DefaultCellStyle.BackColor = DarkTheme.Frame;
            _grid.DefaultCellStyle.ForeColor = Color.White;
            _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(90, 100, 108);
            _grid.DefaultCellStyle.SelectionForeColor = Color.White;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(63, 70, 76);
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.Silver;
            _grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Color.FromArgb(63, 70, 76);
            foreach (Column column in Columns)
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = column.Heading, Width = column.Width, SortMode = DataGridViewColumnSortMode.Programmatic };
                if (column.Right)
                    c.DefaultCellStyle.Alignment = c.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
                if (column.Heading == "Provider")
                {
                    c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;   // what is left over
                    c.MinimumWidth = column.Width;
                }
                _grid.Columns.Add(c);
            }
            _grid.CellValueNeeded += (s, e) =>
            {
                if (e.RowIndex < _shown.Count)
                    e.Value = Columns[e.ColumnIndex].Text(_shown[e.RowIndex]);
            };
            _grid.CellFormatting += (s, e) =>
            {
                if (e.RowIndex >= _shown.Count)
                    return;
                if (Columns[e.ColumnIndex].Heading == "Efficiency")
                    e.CellStyle.ForeColor = e.CellStyle.SelectionForeColor = RatingColor(_shown[e.RowIndex].Rating);
                else if (TransmissionLog.OnAir(_shown[e.RowIndex]))
                    e.CellStyle.ForeColor = Color.LightGreen;
            };
            _grid.CellPainting += PaintPayload;
            _grid.CellToolTipTextNeeded += (s, e) =>
            {
                if (e.RowIndex >= 0 && e.RowIndex < _shown.Count && e.ColumnIndex >= 0 && Columns[e.ColumnIndex].Heading == "Payload")
                    e.ToolTipText = Columns[e.ColumnIndex].Text(_shown[e.RowIndex]);
            };
            _grid.ColumnHeaderMouseClick += (s, e) =>
            {
                _sort_descending = e.ColumnIndex == _sort_column ? !_sort_descending : false;
                _sort_column = e.ColumnIndex;
                Fill();
            };

            DarkTheme.DarkScrollBars(_grid);
            foreach (Control c in _grid.Controls)
                DarkTheme.DarkScrollBars(c);

            var note = new Label
            {
                Dock = DockStyle.Bottom, Height = 22, ForeColor = Color.Silver, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0),
                Text = "Only what your tuners have received, kept for 24 hours. Payload: video blue, audio orange, other green, null packets grey. Efficiency: TS usage without null packets, A from 90 %, B from 75 %, C from 50 %."
            };

            Controls.Add(_grid);
            Controls.Add(_overview);
            Controls.Add(bar);
            Controls.Add(note);

            HandleCreated += (s, e) => DarkTheme.ApplyTitleBar(this);
            BackColor = DarkTheme.Frame;
            ForeColor = Color.White;
            _filter.BackColor = Color.FromArgb(63, 70, 76);
            _filter.ForeColor = Color.White;
            _filter.BorderStyle = BorderStyle.FixedSingle;

            _timer.Tick += (s, e) => Fill();
            _timer.Start();
            Fill();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _timer.Dispose();
            base.Dispose(disposing);
        }

        private static string Time(TimeSpan d) => d.TotalHours >= 1 ? (int)d.TotalHours + d.ToString("\\:mm\\:ss") : d.ToString("m\\:ss");

        private void Fill()
        {
            List<Transmission> all = TransmissionLog.Shared.All();
            TimeSpan span = Periods[_period].span;
            List<Transmission> period = span == TimeSpan.MaxValue ? all : all.Where(t => DateTime.Now - t.Ended <= span).ToList();

            string filter = _filter.Text.Trim();
            IEnumerable<Transmission> matching = filter.Length == 0 ? period
                : period.Where(t => Columns.Any(c => (c.Text(t) ?? "").Contains(filter, StringComparison.OrdinalIgnoreCase)));
            Func<Transmission, IComparable> key = Columns[_sort_column].Key;
            _shown = (_sort_descending ? matching.OrderByDescending(key) : matching.OrderBy(key)).ToList();

            for (int i = 0; i < _period_buttons.Count; i++)
                _period_buttons[i].Active = i == _period;
            for (int i = 0; i < Columns.Length; i++)
                _grid.Columns[i].HeaderCell.SortGlyphDirection = i != _sort_column ? SortOrder.None : _sort_descending ? SortOrder.Descending : SortOrder.Ascending;

            _summary.Text = all.Count(TransmissionLog.OnAir) + " on air  -  " + _shown.Count + " transmissions shown, " + all.Count + " in total";
            _overview.Show(_shown);

            int first = _grid.FirstDisplayedScrollingRowIndex;
            _grid.RowCount = _shown.Count;
            if (first > 0 && first < _shown.Count)
                _grid.FirstDisplayedScrollingRowIndex = first;
            _grid.Invalidate();
        }

        private static string Percent(double value) => value.ToString("0", Invariant) + " %";

        private static Color RatingColor(string rating) =>
            rating == "A" ? Color.LightGreen : rating == "B" ? Color.Gold : rating == "C" ? Color.Orange : Color.Silver;

        // video, audio, other, null packets
        private static readonly Color[] PayloadColors =
        {
            Color.FromArgb(51, 140, 237), Color.FromArgb(231, 102, 36), Color.FromArgb(0, 168, 136), Color.FromArgb(120, 124, 130)
        };

        // the payload snapshot as one bar
        private void PaintPayload(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _shown.Count || e.ColumnIndex < 0 || Columns[e.ColumnIndex].Heading != "Payload")
                return;

            e.Paint(e.CellBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.SelectionBackground | DataGridViewPaintParts.Border);
            Transmission t = _shown[e.RowIndex];
            if (t.PayloadSamples > 0)
            {
                double[] shares = { t.VideoShare, t.AudioShare, t.OtherShare, t.NullShare };
                var bar = new Rectangle(e.CellBounds.X + 4, e.CellBounds.Y + e.CellBounds.Height / 2 - 5, e.CellBounds.Width - 8, 10);
                double sum = 0;
                for (int i = 0; i < shares.Length; i++)
                {
                    int from = bar.X + (int)Math.Round(bar.Width * sum / 100);
                    sum += shares[i];
                    int to = bar.X + (int)Math.Round(bar.Width * sum / 100);
                    using (var brush = new SolidBrush(PayloadColors[i]))
                        e.Graphics.FillRectangle(brush, from, bar.Y, Math.Max(0, to - from - (i < shares.Length - 1 ? 1 : 0)), bar.Height);
                }
            }
            e.Handled = true;
        }

        // the values by how often they are there, the most frequent first
        private static List<(string value, int count)> Ranking(IEnumerable<string> values) =>
            values.Where(v => !string.IsNullOrWhiteSpace(v)).GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
                .Select(g => (g.Key, g.Count())).OrderByDescending(r => r.Item2).ThenBy(r => r.Item1).ToList();

        // above the list: top stations (a click: the top ten), top five channels and three pie charts
        private sealed class OverviewPanel : Control
        {
            private static readonly Color[] Slices =
            {
                Color.FromArgb(51, 140, 237), Color.FromArgb(231, 102, 36), Color.FromArgb(0, 168, 136), Color.FromArgb(210, 142, 5)
            };

            private List<(string value, int count)> _stations = new List<(string, int)>(), _channels = new List<(string, int)>();
            private List<(string value, int count)>[] _pies = { new List<(string, int)>(), new List<(string, int)>(), new List<(string, int)>() };
            private static readonly string[] PieTitles = { "Symbol rate (kS)", "Video codec", "Resolution" };
            private Rectangle _stations_box;
            private readonly ContextMenuStrip _top_ten = new ContextMenuStrip();

            public OverviewPanel()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
            }

            public void Show(List<Transmission> list)
            {
                _stations = Ranking(list.Select(t => t.Name));
                // a channel: the frequency on a raster of 250 kHz
                _channels = Ranking(list.Select(t => (Math.Round(t.FrequencyKHz / 250.0) * 0.25).ToString("0.00", Invariant)));
                _pies = new[]
                {
                    Ranking(list.Select(t => t.SymbolRate > 0 ? t.SymbolRate.ToString(Invariant) : "")),
                    Ranking(list.Select(t => MediaStatus.CodecDisplayName(t.VideoCodec))),
                    Ranking(list.Select(t => t.Resolution))
                };
                Invalidate();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                    _top_ten.Dispose();
                base.Dispose(disposing);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                Cursor = _stations_box.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (e.Button != MouseButtons.Left || !_stations_box.Contains(e.Location) || _stations.Count == 0)
                    return;

                _top_ten.Items.Clear();
                for (int i = 0; i < Math.Min(10, _stations.Count); i++)
                    _top_ten.Items.Add((i + 1) + ".  " + _stations[i].value + "  -  " + _stations[i].count);
                DarkTheme.ApplyMenu(_top_ten);
                _top_ten.Show(this, new Point(_stations_box.X, _stations_box.Bottom));
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                // two lists and three pies: the pies get a bit more room
                int unit = (Width - 6) / 100;
                int[] widths = { 17 * unit, 20 * unit, 21 * unit, 21 * unit, Width - 6 - 79 * unit };
                for (int i = 0, x = 6; i < widths.Length; x += widths[i], i++)
                {
                    var box = new Rectangle(x, 4, widths[i] - 6, Height - 10);
                    using (var back = new SolidBrush(Color.FromArgb(63, 70, 76)))
                        g.FillRectangle(back, box);
                    if (i == 0)
                    {
                        _stations_box = box;
                        PaintList(g, box, "Top stations (click: ten)", _stations);
                    }
                    else if (i == 1)
                        PaintList(g, box, "Top five channels (MHz)", _channels);
                    else
                        PaintPie(g, box, PieTitles[i - 2], _pies[i - 2]);
                }
            }

            private const TextFormatFlags TextLeft = TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;

            private void PaintList(Graphics g, Rectangle box, string title, List<(string value, int count)> ranking)
            {
                TextRenderer.DrawText(g, title, Font, new Rectangle(box.X + 6, box.Y + 4, box.Width - 8, 18), Color.Silver, TextLeft);
                int name_width = box.Width * 46 / 100;
                for (int i = 0; i < Math.Min(5, ranking.Count); i++)
                {
                    int y = box.Y + 26 + i * 22;
                    TextRenderer.DrawText(g, ranking[i].value, Font, new Rectangle(box.X + 6, y, name_width, 18), Color.White, TextLeft);
                    int room = Math.Max(1, box.Width - name_width - 50);
                    using (var bar = new SolidBrush(Slices[0]))
                        g.FillRectangle(bar, box.X + 8 + name_width, y + 6, Math.Max(2, room * ranking[i].count / ranking[0].count), 7);
                    TextRenderer.DrawText(g, ranking[i].count.ToString(Invariant), Font, new Rectangle(box.Right - 42, y, 36, 18), Color.Orange,
                        TextFormatFlags.Right | TextFormatFlags.NoPrefix);
                }
            }

            private void PaintPie(Graphics g, Rectangle box, string title, List<(string value, int count)> ranking)
            {
                TextRenderer.DrawText(g, title, Font, new Rectangle(box.X + 6, box.Y + 4, box.Width - 8, 18), Color.Silver, TextLeft);
                int total = ranking.Sum(r => r.count);
                if (total == 0)
                    return;

                // the three most frequent, everything else together
                List<(string value, int count)> slices = ranking.Count <= 4 ? ranking : ranking.Take(3).Append(("other", ranking.Skip(3).Sum(r => r.count))).ToList();
                int size = Math.Max(10, Math.Min(box.Height - 34, box.Width * 45 / 100));
                var circle = new Rectangle(box.X + 8, box.Y + 26 + (box.Height - 34 - size) / 2, size, size);
                float start = -90;
                using (var gap = new Pen(Color.FromArgb(63, 70, 76), 2))
                    for (int i = 0; i < slices.Count; i++)
                    {
                        float sweep = 360f * slices[i].count / total;
                        using (var brush = new SolidBrush(Slices[i]))
                            g.FillPie(brush, circle, start, sweep);
                        if (slices.Count > 1)
                            g.DrawPie(gap, circle, start, sweep);
                        start += sweep;

                        int y = box.Y + 30 + i * 22, x = circle.Right + 10;
                        using (var brush = new SolidBrush(Slices[i]))
                            g.FillRectangle(brush, x, y + 4, 9, 9);
                        TextRenderer.DrawText(g, slices[i].value + "  " + Percent(100.0 * slices[i].count / total), Font,
                            new Rectangle(x + 13, y, Math.Max(1, box.Right - x - 15), 18), Color.White, TextLeft);
                    }
            }
        }
    }
}
