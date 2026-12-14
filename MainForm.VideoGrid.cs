using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace opentuner
{
    // The video area for more than four videos (#337): a grid of 3 x 2 (5 and 6 videos), 4 x 2 (7 and 8), 3 x 3 (9) or
    // 4 x 3 (10 to 12). "Show large" puts that video over the whole width with the others below it (from eight videos on
    // in two rows), "only this stream" shows it alone. The fields are moved and hidden, what is
    // in them stays, so the players go on running. Up to four videos use the splitters of the main window.
    public partial class MainForm
    {
        private TableLayoutPanel _big_grid;
        private readonly List<Panel> _big_cells = new List<Panel>();

        private void BuildBigGrid(int amount)
        {
            _big_grid = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = splitContainer3.BackColor, Margin = Padding.Empty };

            Array.Clear(video_panels, 0, video_panels.Length);
            for (int i = 0; i < amount; i++)
            {
                var cell = new Panel { Dock = DockStyle.Fill, Margin = new Padding(1), BackColor = splitContainer4.Panel1.BackColor };
                _big_cells.Add(cell);
                _big_grid.Controls.Add(cell);
                video_panels[i] = cell;
            }

            splitContainer4.Panel1.Controls.Add(_big_grid);
            ArrangeBigGrid();
            _big_grid.SizeChanged += (s, e) => FitLargeVideo();
        }

        private void RemoveBigGrid()
        {
            if (_big_grid == null)
                return;

            _big_grid.Dispose();
            _big_grid = null;
            _big_cells.Clear();
            Array.Clear(video_panels, 0, video_panels.Length);
        }

        private void ArrangeBigGrid()
        {
            int count = _big_cells.Count;
            bool large = _large_video >= 0 && !_large_only;
            int columns = count <= 6 ? 3 : count <= 8 ? 4 : count == 9 ? 3 : 4;
            int rows = (count + columns - 1) / columns;
            if (large)
            {
                int below_rows = count >= 8 ? 2 : 1;
                columns = (count - 1 + below_rows - 1) / below_rows;
                rows = 1 + below_rows;
            }
            else if (_large_only)
            {
                columns = 1;
                rows = 1;
            }

            _big_grid.SuspendLayout();
            try
            {
                foreach (Panel cell in _big_cells)
                    _big_grid.SetColumnSpan(cell, 1);

                _big_grid.ColumnStyles.Clear();
                _big_grid.RowStyles.Clear();
                _big_grid.ColumnCount = columns;
                _big_grid.RowCount = rows;
                for (int i = 0; i < columns; i++)
                    _big_grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
                for (int i = 0; i < rows; i++)
                    _big_grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / rows));

                int below = 0;
                for (int i = 0; i < count; i++)
                {
                    Panel cell = _big_cells[i];
                    cell.Visible = !_large_only || i == _large_video;

                    if (_large_video < 0)
                        _big_grid.SetCellPosition(cell, new TableLayoutPanelCellPosition(i % columns, i / columns));
                    else if (i == _large_video)
                    {
                        _big_grid.SetCellPosition(cell, new TableLayoutPanelCellPosition(0, 0));
                        _big_grid.SetColumnSpan(cell, columns);
                    }
                    else if (large)
                    {
                        _big_grid.SetCellPosition(cell, new TableLayoutPanelCellPosition(below % columns, 1 + below / columns));
                        below++;
                    }
                }
            }
            finally
            {
                _big_grid.ResumeLayout(true);
            }

            FitLargeVideo();
        }

        // as FitLargeVideo: the row of the large video is as high as the video needs at the full width
        private void FitLargeInBigGrid()
        {
            if (_large_video < 0 || _large_only || _big_grid.Width <= 0 || _big_grid.RowStyles.Count < 2)
                return;

            double ratio = 9.0 / 16.0;
            if (_video_sizes.TryGetValue(_large_video, out Size size) && size.Width > 0 && size.Height > 0)
                ratio = (double)size.Height / size.Width;

            int info_line = _large_video < info_display.Count && info_display[_large_video] != null && info_display[_large_video].Visible
                ? info_display[_large_video].Height : 0;

            int wanted = (int)Math.Round(_big_grid.Width * ratio) + info_line;
            // the rows below keep at least a fifth of the area, two rows a third
            int below_rows = _big_grid.RowStyles.Count - 1;
            int smallest_below = below_rows > 1 ? _big_grid.Height / 3 : _big_grid.Height / 5;
            int height = Math.Max(1, Math.Min(wanted, _big_grid.Height - smallest_below));

            _big_grid.RowStyles[0] = new RowStyle(SizeType.Absolute, height);
            for (int i = 1; i <= below_rows; i++)
                _big_grid.RowStyles[i] = new RowStyle(SizeType.Percent, 100f / below_rows);
        }
    }
}
