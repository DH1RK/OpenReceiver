using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace opentuner
{
    // The video area (#337): a grid of one field, two rows (2 videos), 2 x 2 (3 and 4), 3 x 2 (5 and 6), 4 x 2 (7 and 8),
    // 3 x 3 (9) or 4 x 3 (10 to 12). "Show large" puts that video over the whole width with the others below it (from eight videos on
    // in two rows), "only this stream" shows it alone. The fields are moved and hidden, what is
    // in them stays, so the players go on running.
    public partial class MainForm
    {
        private TableLayoutPanel _big_grid;
        private readonly List<Panel> _big_cells = new List<Panel>();

        // which tuners have a field right now, by position; how many is chosen in the tuner bar (or follows the reception)
        internal static readonly int[] GridSizes = { 1, 2, 3, 4, 6, 8, 9, 12 };
        private const int GridShrinkSeconds = 20;     // larger at once, smaller only after this time
        private readonly List<int> _grid_tuners = new List<int>();
        private readonly DateTime[] _chosen_at = new DateTime[12];
        private DateTime? _smaller_since;

        // more tuners receive than fields are chosen: the bar shows the next size in red, after a short time it is taken
        private const int GridGrowSeconds = 5;
        private int _grid_accepted;     // the receiving tuners at the last click: so many do not enlarge the grid again
        private DateTime? _grow_since;
        private int _grid_offer;        // the size that is shown in red, 0 = none

        // The spectrum in a field of the grid (place 3, the arrow of the spectrum): it takes the place of the last field, so one tuner less has a video
        private const int SpectrumField = -2;
        private Panel _spectrum_cell;
        private int SpectrumExtra => _spectrum_cell != null ? 1 : 0;

        // how many tuners the spectrum's automatics may use
        private int GridTunerLimit()
        {
            return videoSource?.VideoGridLocked == true && _settings.video_grid_fields > 0 ? Math.Max(1, _settings.video_grid_fields - SpectrumExtra) : int.MaxValue;
        }

        private void GrowVideoGrid(int receiving, int count)
        {
            int choice = _settings.video_grid_fields;
            _grid_accepted = Math.Min(_grid_accepted, receiving);

            int offer = 0;
            int extra = SpectrumExtra;
            if (choice > 0 && videoSource?.VideoGridLocked != true && receiving > Math.Max(choice - extra, _grid_accepted))
                offer = Math.Min(GridSizes.FirstOrDefault(size => size >= receiving + extra), count + extra);
            _grid_offer = offer > choice ? offer : 0;

            if (_grid_offer == 0)
                _grow_since = null;
            else if ((DateTime.Now - (_grow_since ??= DateTime.Now)).TotalSeconds >= GridGrowSeconds)
            {
                Serilog.Log.Information("Video grid: " + receiving + " tuners receive, enlarged to " + _grid_offer + " fields");
                _settings.video_grid_fields = _grid_offer;
                _grid_offer = 0;
                _grow_since = null;
            }
        }

        // a click on a button of the tuner bar
        private void SetGridFields(int fields)
        {
            _settings.video_grid_fields = fields;
            _grid_accepted = Enumerable.Range(0, _big_cells.Count).Count(TunerReceives);
            UpdateVideoGrid(true);
        }

        private bool TunerReceives(int tuner)
        {
            return (tuner < _tuner_locked.Length && _tuner_locked[tuner]) || (batc_spectrum != null && !batc_spectrum.TunerFree(tuner));
        }

        // Looks twice a second (and after a choice) which tuners get a field. Not in the large views.
        private void UpdateVideoGrid(bool now = false)
        {
            if (_big_grid == null || batc_spectrum == null || _large_video >= 0 || _fullscreen_form != null)
                return;

            int count = _big_cells.Count;
            var receiving = Enumerable.Range(0, count).Where(TunerReceives).ToList();
            GrowVideoGrid(receiving.Count, count);
            int choice = _settings.video_grid_fields;

            // the spectrum field counts in the size of the grid: one video less
            int extra = SpectrumExtra;
            int wanted = choice > 0 ? choice - extra : GridSizes.FirstOrDefault(size => size >= receiving.Count + extra) - extra;
            wanted = Math.Min(wanted <= 0 && choice > 0 ? 1 : wanted <= 0 ? count : wanted, count);

            // smaller only when it has been enough for a while (a choice by hand counts at once)
            if (wanted < _grid_tuners.Count && choice == 0 && !now)
            {
                _smaller_since ??= DateTime.Now;
                if ((DateTime.Now - _smaller_since.Value).TotalSeconds < GridShrinkSeconds)
                    wanted = _grid_tuners.Count;
            }
            else
                _smaller_since = null;

            var before = _grid_tuners.ToList();
            if (wanted != _grid_tuners.Count)
            {
                // the receiving ones first (the last chosen of them if there are too many), then those that had a field, then by number
                var members = Enumerable.Range(0, count)
                    .OrderByDescending(i => i == _selected_tuner && (choice > 0 || receiving.Contains(i)))
                    .ThenByDescending(receiving.Contains)
                    .ThenByDescending(i => _chosen_at[i])
                    .ThenByDescending(_grid_tuners.Contains)
                    .ThenBy(i => i)
                    .Take(wanted).OrderBy(i => i).ToList();
                _grid_tuners.Clear();
                _grid_tuners.AddRange(members);
                _smaller_since = null;
            }
            else
            {
                // the same size: whoever misses takes the field of a free tuner, the chosen one also that of the one chosen longest ago
                var missing = receiving.Where(i => !_grid_tuners.Contains(i)).ToList();
                if (_selected_tuner >= 0 && _selected_tuner < count && !_grid_tuners.Contains(_selected_tuner)
                    && (choice > 0 || receiving.Contains(_selected_tuner)))
                {
                    missing.Remove(_selected_tuner);
                    missing.Insert(0, _selected_tuner);
                }

                foreach (int tuner in missing)
                {
                    int place = _grid_tuners.FindIndex(i => i != _selected_tuner && !receiving.Contains(i));
                    if (place < 0 && tuner == _selected_tuner)
                        place = _grid_tuners.IndexOf(_grid_tuners.OrderBy(i => _chosen_at[i]).First());
                    if (place >= 0)
                        _grid_tuners[place] = tuner;
                }
            }

            if (!before.SequenceEqual(_grid_tuners))
                ArrangeBigGrid();
        }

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

            _grid_tuners.Clear();
            _grid_tuners.AddRange(Enumerable.Range(0, amount));
            _smaller_since = null;

            splitContainer4.Panel1.Controls.Add(_big_grid);
            ArrangeBigGrid();
            _big_grid.SizeChanged += (s, e) => FitLargeVideo();
        }

        private void RemoveBigGrid()
        {
            if (_big_grid == null)
                return;

            if (_spectrum_cell != null)
            {
                // the spectrum must not go with the grid: back below the videos
                splitContainer2.Panel2.Controls.Add(spectrum);
                spectrum.Dock = DockStyle.Fill;
                _spectrum_cell = null;
                _spectrum_place = 0;
                _settings.spectrum_place = 0;
                if (batc_spectrum != null)
                    batc_spectrum.Place = 0;
            }

            _big_grid.Dispose();
            _big_grid = null;
            _big_cells.Clear();
            _grid_tuners.Clear();
            Array.Clear(video_panels, 0, video_panels.Length);
        }

        private void ArrangeBigGrid()
        {
            var shown = _grid_tuners.ToList();
            if (_large_video >= 0 && !shown.Contains(_large_video))
                shown.Add(_large_video);

            if (_spectrum_cell != null && !_large_only)
                shown.Add(SpectrumField);

            int count = shown.Count;
            bool large = _large_video >= 0 && !_large_only;
            int columns = count <= 2 ? 1 : count <= 4 ? 2 : count <= 6 ? 3 : count <= 8 ? 4 : count == 9 ? 3 : 4;
            int rows = (count + columns - 1) / columns;
            if (large)
            {
                int below_rows = count >= 8 ? 2 : 1;
                columns = Math.Max(1, (count - 1 + below_rows - 1) / below_rows);
                rows = 1 + below_rows;
            }
            else if (_large_only)
            {
                columns = 1;
                rows = 1;
            }
            else if (count >= 2 && videoSource?.VideoLayoutChoice == true && _settings.video_layout != 0)
            {
                // the user chose: side by side (one row up to 4 fields, then two or three rows) or one below the other (one column up to 3, then two or three)
                if (_settings.video_layout == 1)
                {
                    rows = count <= 4 ? 1 : count <= 8 ? 2 : 3;
                    columns = (count + rows - 1) / rows;
                }
                else
                {
                    columns = count <= 3 ? 1 : count <= 8 ? 2 : 3;
                    rows = (count + columns - 1) / columns;
                }
            }

            _big_grid.SuspendLayout();
            try
            {
                for (int i = 0; i < _big_cells.Count; i++)
                {
                    _big_grid.SetColumnSpan(_big_cells[i], 1);
                    _big_cells[i].Visible = _large_only ? i == _large_video : shown.Contains(i);
                }
                if (_spectrum_cell != null)
                {
                    _big_grid.SetColumnSpan(_spectrum_cell, 1);
                    _spectrum_cell.Visible = shown.Contains(SpectrumField);
                }

                _big_grid.ColumnStyles.Clear();
                _big_grid.RowStyles.Clear();
                _big_grid.ColumnCount = columns;
                _big_grid.RowCount = rows;
                for (int i = 0; i < columns; i++)
                    _big_grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
                for (int i = 0; i < rows; i++)
                    _big_grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / rows));

                int place = 0;
                foreach (int tuner in shown)
                {
                    Panel cell = tuner == SpectrumField ? _spectrum_cell : _big_cells[tuner];
                    if (_large_video < 0)
                    {
                        // a source can number its videos down the columns (1 and 2 on the left)
                        bool by_columns = count > 2 && videoSource?.VideoGridByColumns == true;
                        _big_grid.SetCellPosition(cell, by_columns ? new TableLayoutPanelCellPosition(place / rows, place % rows)
                            : new TableLayoutPanelCellPosition(place % columns, place / columns));
                        place++;
                    }
                    else if (tuner == _large_video)
                    {
                        _big_grid.SetCellPosition(cell, new TableLayoutPanelCellPosition(0, 0));
                        _big_grid.SetColumnSpan(cell, columns);
                    }
                    else if (large)
                    {
                        _big_grid.SetCellPosition(cell, new TableLayoutPanelCellPosition(place % columns, 1 + place / columns));
                        place++;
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
