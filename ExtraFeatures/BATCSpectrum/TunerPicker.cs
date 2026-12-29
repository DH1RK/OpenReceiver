using opentuner.MediaSources.Minitiouner;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace opentuner.ExtraFeatures.BATCSpectrum
{
    // The field of the tuners (#337): one tile per tuner, arranged like the video grid. A click chooses the tuner,
    // the middle button opens its tuning mode.
    internal sealed class TunerPicker : Control
    {
        public struct Tile
        {
            public bool Free, Locked, Selected;
            public opentuner.MediaSources.TunerShape Shape;    // the kind of input (#408, #516)
            public string Line1, Line2;
            public string Mark;      // "H" tuned by hand, "S" scanning
        }

        private const int TileWidth = 130, TileHeight = 46, TitleHeight = 24;

        private readonly List<Tile> _tiles;
        private readonly string _title;
        private readonly int _columns;
        private int _hover = -1;

        private event Action<int> Chosen;
        private Action<int> _right_chosen;  // right click on a tile, null = like a left click
        // further actions below the tiles
        private readonly List<(string Text, Action Run)> _extras = new List<(string Text, Action Run)>();

        private TunerPicker(string title, List<Tile> tiles)
        {
            _title = title;
            _tiles = tiles;
            int count = tiles.Count;
            _columns = count <= 2 ? 2 : count <= 6 ? 3 : count <= 8 ? 4 : count == 9 ? 3 : 4;
            DoubleBuffered = true;
            Font = new Font("Segoe UI Semibold", 9F);
            float factor = DeviceDpi / 96f;
            Size = new Size((int)(_columns * TileWidth * factor), (int)((TitleHeight + (count + _columns - 1) / _columns * TileHeight) * factor));
        }

        public static void Show(Control owner, Point at, string title, List<Tile> tiles, Action<int> chosen,
            string extra = null, Action extra_chosen = null, Action<int> right_chosen = null, string extra2 = null, Action extra2_chosen = null)
        {
            var picker = new TunerPicker(title, tiles);
            if (extra != null)
                picker._extras.Add((extra, extra_chosen));
            if (extra2 != null)
                picker._extras.Add((extra2, extra2_chosen));
            picker.Height += picker._extras.Count * (int)(TitleHeight * picker.DeviceDpi / 96f);
            var host = new ToolStripControlHost(picker) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = picker.Size };
            var drop_down = new ToolStripDropDown { Padding = Padding.Empty, BackColor = Color.FromArgb(48, 48, 48) };
            drop_down.Items.Add(host);

            for (int i = 0; i < picker._extras.Count; i++)
            {
                var (text, run) = picker._extras[i];
                picker._extras[i] = (text, () => { drop_down.Close(); run(); });
            }
            picker.Chosen += rx => { drop_down.Close(); chosen(rx); };
            if (right_chosen != null)
                picker._right_chosen = rx => { drop_down.Close(); right_chosen(rx); };
            drop_down.Closed += (s, e) => owner.BeginInvoke(new MethodInvoker(drop_down.Dispose));
            drop_down.Show(owner, at);
        }

        private Rectangle TileArea(int tuner)
        {
            float factor = DeviceDpi / 96f;
            return new Rectangle((int)(tuner % _columns * TileWidth * factor), (int)((TitleHeight + tuner / _columns * TileHeight) * factor),
                (int)(TileWidth * factor), (int)(TileHeight * factor));
        }

        private Rectangle ExtraArea(int extra)
        {
            int height = (int)(TitleHeight * DeviceDpi / 96f);
            return new Rectangle(0, Height - (_extras.Count - extra) * height, Width, height);
        }

        private int ExtraAt(Point point)
        {
            for (int i = 0; i < _extras.Count; i++)
            {
                if (ExtraArea(i).Contains(point))
                    return i;
            }
            return -1;
        }

        private int TileAt(Point point)
        {
            for (int i = 0; i < _tiles.Count; i++)
            {
                if (TileArea(i).Contains(point))
                    return i;
            }
            return -1;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Color.FromArgb(48, 48, 48));
            TextRenderer.DrawText(g, _title, Font, new Point(6, 4), Color.Orange);
            for (int i = 0; i < _extras.Count; i++)
            {
                Rectangle button = ExtraArea(i);
                button.Inflate(-2, -2);
                using (var back = new SolidBrush(_hover == _tiles.Count + i ? Color.FromArgb(95, 105, 115) : Color.FromArgb(63, 70, 76)))
                    g.FillRectangle(back, button);
                TextRenderer.DrawText(g, _extras[i].Text, Font, button, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            for (int i = 0; i < _tiles.Count; i++)
            {
                Tile tile = _tiles[i];
                Rectangle area = TileArea(i);
                area.Inflate(-2, -2);
                Color color = TunerMarker.ColorOf(i);

                using (var back = new SolidBrush(i == _hover ? Color.FromArgb(95, 105, 115) : Color.FromArgb(63, 70, 76)))
                    g.FillRectangle(back, area);
                var stripe = new Rectangle(area.X, area.Y, 24, area.Height);
                if (tile.Shape != opentuner.MediaSources.TunerShape.None)
                    TunerMarker.DrawSymbol(g, i, stripe, tile.Shape);
                else
                    TunerMarker.DrawStripe(g, stripe, tile.Free ? Color.Gray : color, opentuner.MediaSources.TunerShape.None);
                if (tile.Selected)
                {
                    using (var frame = new Pen(Color.White, 2f))
                        g.DrawRectangle(frame, area);
                }

                TextRenderer.DrawText(g, (i + 1).ToString(), Font, new Rectangle(area.X, area.Y, 24, area.Height), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                Color text = tile.Free ? Color.Silver : Color.White;
                var line = new Rectangle(area.X + 28, area.Y + 3, area.Width - 30, area.Height / 2 - 2);
                TextRenderer.DrawText(g, tile.Line1, Font, line, text, TextFormatFlags.EndEllipsis);
                line.Y += area.Height / 2 - 2;
                TextRenderer.DrawText(g, tile.Line2, Font, line, Color.Silver, TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, tile.Mark, Font, line, Color.Orange, TextFormatFlags.Right);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int extra = ExtraAt(e.Location);
            int tile = extra >= 0 ? _tiles.Count + extra : TileAt(e.Location);
            if (tile != _hover)
            {
                _hover = tile;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int extra = ExtraAt(e.Location);
            if (extra >= 0)
            {
                _extras[extra].Run();
                return;
            }
            int tile = TileAt(e.Location);
            if (tile < 0)
                return;

            if (e.Button == MouseButtons.Right && _right_chosen != null)
                _right_chosen(tile);
            else if (e.Button != MouseButtons.Middle)
                Chosen?.Invoke(tile);
        }
    }
}
