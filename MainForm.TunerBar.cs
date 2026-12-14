using opentuner.MediaSources.Minitiouner;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace opentuner
{
    // With more than four tuners (#337) the menu bar shows them all in a line: number and name. A click selects the tuner
    // (the tabs and its video), a click on a free one offers the signals, the middle button opens its tuning mode. "Auto"
    // at the end fills the tuners with the signals from left to right.
    public partial class MainForm
    {
        private TunerBar _tuner_bar;
        private ToolStripControlHost _tuner_bar_item;
        private System.Windows.Forms.Timer _tuner_bar_timer;
        private int _tuner_bar_height;      // taken once from the other entries: the bar must not make the menu bar higher

        private void BuildTunerBar()
        {
            _tuner_bar = new TunerBar();
            _tuner_bar.TunerClicked += TunerBarClicked;
            _tuner_bar.AutoClicked += TunerBarAutoClicked;
            _tuner_bar_item = new ToolStripControlHost(_tuner_bar) { AutoSize = false, Available = false, Padding = Padding.Empty, Margin = Padding.Empty };
            menuStrip1.Items.Add(_tuner_bar_item);

            _tuner_bar_timer = new System.Windows.Forms.Timer { Interval = 500 };
            _tuner_bar_timer.Tick += (s, e) => UpdateTunerBar();
            _tuner_bar_timer.Start();
        }

        private void UpdateTunerBar()
        {
            bool wanted = batc_spectrum != null && batc_spectrum.SlotMode;
            if (!wanted)
            {
                _tuner_bar_item.Available = false;
                return;
            }

            // what the other entries leave of the menu bar
            int others = menuStrip1.Items.Cast<ToolStripItem>().Where(i => i != _tuner_bar_item && i.Available).Sum(i => i.Width + i.Margin.Horizontal);
            int width = menuStrip1.ClientSize.Width - others - menuStrip1.Padding.Horizontal - 16;
            _tuner_bar_item.Available = width > 200;
            if (!_tuner_bar_item.Available)
                return;

            if (_tuner_bar_height == 0)
            {
                int tallest = menuStrip1.Items.Cast<ToolStripItem>().Where(i => i != _tuner_bar_item && i.Available).Max(i => i.Height);
                _tuner_bar_height = Math.Max(18, tallest - 2);
            }

            var size = new Size(width, _tuner_bar_height);
            _tuner_bar.Size = size;
            _tuner_bar_item.Size = size;
            _tuner_bar.ShowTuners(batc_spectrum.TunerTiles(), batc_spectrum.AutoNew || batc_spectrum.ScanTuner >= 0);
        }

        private void TunerBarClicked(int tuner, MouseButtons button, Point at)
        {
            if (batc_spectrum == null)
                return;

            if (button == MouseButtons.Middle)
            {
                batc_spectrum.ShowTuneMode(tuner, _tuner_bar.PointToScreen(at));
                return;
            }

            SelectTuner(tuner);
            if (button == MouseButtons.Right || batc_spectrum.TunerFree(tuner))
                batc_spectrum.ShowSignalMenu(tuner, _tuner_bar, at);
            UpdateTunerBar();
        }

        private void TunerBarAutoClicked(Point at)
        {
            if (batc_spectrum != null)
                ExtraFeatures.BATCSpectrum.AutoMenu.Show(batc_spectrum, _tuner_bar, at);
        }
    }

    internal sealed class TunerBar : Control
    {
        private const int NameLength = 10;
        private const int AutoWidth = 52;

        private List<ExtraFeatures.BATCSpectrum.TunerPicker.Tile> _tiles = new List<ExtraFeatures.BATCSpectrum.TunerPicker.Tile>();
        private string _shown = "";

        public event Action<int, MouseButtons, Point> TunerClicked;
        public event Action<Point> AutoClicked;

        public TunerBar()
        {
            DoubleBuffered = true;
            Font = new Font("Segoe UI Semibold", 9F);
        }

        private bool _auto_on;      // an automatic is running

        public void ShowTuners(List<ExtraFeatures.BATCSpectrum.TunerPicker.Tile> tiles, bool auto_on)
        {
            _tiles = tiles;
            _auto_on = auto_on;
            string shown = auto_on + "|" + string.Join("|", tiles.Select(t => t.Line1 + t.Free + t.Selected + t.Locked + t.Mark));
            if (shown != _shown)
            {
                _shown = shown;
                Invalidate();
            }
        }

        private Rectangle Area(int tuner)
        {
            float width = (Width - AutoWidth) / (float)Math.Max(1, _tiles.Count);
            return new Rectangle((int)(tuner * width), 0, (int)width - 2, Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Color.FromArgb(48, 48, 48));

            for (int i = 0; i < _tiles.Count; i++)
            {
                var tile = _tiles[i];
                Rectangle area = Area(i);
                using (var back = new SolidBrush(Color.FromArgb(63, 70, 76)))
                    g.FillRectangle(back, area);
                using (var stripe = new SolidBrush(tile.Free ? Color.Gray : TunerMarker.ColorOf(i)))
                    g.FillRectangle(stripe, area.X, area.Y, 20, area.Height);
                if (tile.Selected)
                {
                    using (var frame = new Pen(Color.White, 2f))
                        g.DrawRectangle(frame, area.X + 1, area.Y + 1, area.Width - 2, area.Height - 2);
                }

                TextRenderer.DrawText(g, (i + 1).ToString(), Font, new Rectangle(area.X, area.Y, 20, area.Height), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                string name = tile.Free ? "-" : tile.Line1.Length > NameLength ? tile.Line1.Substring(0, NameLength) : tile.Line1;
                TextRenderer.DrawText(g, tile.Mark, Font, new Rectangle(area.Right - 16, area.Y, 14, area.Height), Color.Orange,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, name, Font, new Rectangle(area.X + 22, area.Y, area.Width - 38, area.Height),
                    tile.Free ? Color.Silver : Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }

            var auto = new Rectangle(Width - AutoWidth, 0, AutoWidth - 1, Height - 1);
            using (var back = new SolidBrush(_auto_on ? Color.Orange : Color.FromArgb(63, 70, 76)))
                g.FillRectangle(back, auto);
            g.DrawRectangle(Pens.Gray, auto);
            TextRenderer.DrawText(g, "Auto", Font, auto, _auto_on ? Color.Black : Color.Orange, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.X >= Width - AutoWidth)
            {
                AutoClicked?.Invoke(new Point(Width - AutoWidth, Height));
                return;
            }

            for (int i = 0; i < _tiles.Count; i++)
            {
                if (Area(i).Contains(e.Location))
                {
                    TunerClicked?.Invoke(i, e.Button, new Point(Area(i).X, Height));
                    return;
                }
            }
        }
    }
}
