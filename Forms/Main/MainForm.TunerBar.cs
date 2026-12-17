using opentuner.MediaSources.Minitiouner;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace opentuner
{
    // With the spectrum (#337) the menu bar shows all tuners in a line: number and name. A click selects the tuner
    // (the tabs and its video), a click on a free one offers the signals, the middle button opens its tuning mode. "Auto"
    // at the end fills the tuners with the signals from left to right.
    public partial class MainForm
    {
        private TunerBar _tuner_bar;
        private ToolStripControlHost _tuner_bar_item;
        private System.Windows.Forms.Timer _tuner_bar_timer;
        private int _tuner_bar_height;      // taken once from the other entries: the bar must not make the menu bar higher
        private TunerBar _tuner_bar_row;    // the same bar in a second row under the menu bar: for when the menu bar has no room (properties hidden, small window)
        private Panel _tuner_bar_panel;
        private int _tuner_bar_trim;        // what the menu bar adds in front of the bar (the padding of its entries): taken off again, so that the first tuner starts where the video area starts

        private void BuildTunerBar()
        {
            _tuner_bar = new TunerBar();
            _tuner_bar.TunerClicked += (tuner, button, at) => TunerBarClicked(_tuner_bar, tuner, button, at);
            _tuner_bar.AutoClicked += at => TunerBarAutoClicked(_tuner_bar, at);
            _tuner_bar.GridClicked += fields => { SetGridFields(fields); UpdateTunerBar(); };
            _tuner_bar.LayoutClicked += TunerBarLayoutClicked;
            _tuner_bar.BlacklistClicked += TunerBarBlacklistClicked;
            _tuner_bar.BlacklistToggled += TunerBarBlacklistToggled;
            _tuner_bar.AudioClicked += TunerBarAudioClicked;
            _tuner_bar_item = new ToolStripControlHost(_tuner_bar) { AutoSize = false, Available = false, Padding = Padding.Empty, Margin = Padding.Empty };
            menuStrip1.Items.Add(_tuner_bar_item);

            _tuner_bar_row = new TunerBar();
            _tuner_bar_row.TunerClicked += (tuner, button, at) => TunerBarClicked(_tuner_bar_row, tuner, button, at);
            _tuner_bar_row.AutoClicked += at => TunerBarAutoClicked(_tuner_bar_row, at);
            _tuner_bar_row.GridClicked += fields => { SetGridFields(fields); UpdateTunerBar(); };
            _tuner_bar_row.LayoutClicked += TunerBarLayoutClicked;
            _tuner_bar_row.BlacklistClicked += TunerBarBlacklistClicked;
            _tuner_bar_row.BlacklistToggled += TunerBarBlacklistToggled;
            _tuner_bar_row.AudioClicked += TunerBarAudioClicked;
            _tuner_bar_panel = new Panel { Dock = DockStyle.Top, Height = 0, Visible = false, BackColor = Color.FromArgb(48, 48, 48), Padding = Padding.Empty };
            _tuner_bar_row.Location = Point.Empty;
            _tuner_bar_panel.Controls.Add(_tuner_bar_row);
            Controls.Add(_tuner_bar_panel);

            _tuner_bar_timer = new System.Windows.Forms.Timer { Interval = 500 };
            _tuner_bar_timer.Tick += (s, e) => UpdateTunerBar();
            _tuner_bar_timer.Start();
        }

        // where the video area starts, in the coordinates of this window (0 with the properties hidden)
        private int VideoLeft()
        {
            if (_big_grid == null || !_big_grid.IsHandleCreated)
                return 0;
            return Math.Max(0, PointToClient(_big_grid.PointToScreen(Point.Empty)).X);
        }

        private void UpdateTunerBar()
        {
            UpdateVideoGrid();

            bool wanted = batc_spectrum != null && source_connected;
            if (!wanted)
            {
                _tuner_bar_item.Available = false;
                _tuner_bar_panel.Visible = false;
                return;
            }

            var tiles = batc_spectrum.TunerTiles();
            bool auto_on = batc_spectrum.AutoNew || batc_spectrum.ScanTuner >= 0;

            if (_tuner_bar_height == 0)
            {
                var visible = menuStrip1.Items.Cast<ToolStripItem>().Where(i => i != _tuner_bar_item && i.Available).ToList();
                int tallest = visible.Count == 0 ? 22 : visible.Max(i => i.Height);
                _tuner_bar_height = Math.Max(18, tallest - 2);
            }

            // the menu bar: the entries before the bar, the ones after it (Donate ...), and the room that is left
            int index = menuStrip1.Items.IndexOf(_tuner_bar_item);
            int before = 0, after = 0;
            foreach (ToolStripItem item in menuStrip1.Items)
            {
                if (item == _tuner_bar_item || !item.Available)
                    continue;
                int w = item.Width + item.Margin.Horizontal;
                if (menuStrip1.Items.IndexOf(item) < index && item.Alignment != ToolStripItemAlignment.Right) before += w; else after += w;
            }

            int video_left = VideoLeft();
            int lead = Math.Max(0, video_left - menuStrip1.Padding.Left - before + _tuner_bar_trim);
            int width = menuStrip1.ClientSize.Width - menuStrip1.Padding.Horizontal - before - after - lead - 16;
            bool layout_choice = videoSource?.VideoLayoutChoice == true;
            int layout = layout_choice ? _settings.video_layout : 0;
            int scan = batc_spectrum.ScanTuner;
            string auto_text = batc_spectrum.AutoNew && scan >= 0 ? "Auto: New+S" + (scan + 1) : batc_spectrum.AutoNew ? "Auto: New" : scan >= 0 ? "Auto: Scan " + (scan + 1) : "Auto";
            _tuner_bar.AutoText = auto_text;
            _tuner_bar_row.AutoText = auto_text;
            _tuner_bar.AudioDbScale = _settings.audio_db_scale || _settings.audio_alc_on;
            _tuner_bar_row.AudioDbScale = _settings.audio_db_scale || _settings.audio_alc_on;
            _tuner_bar.BlacklistCount = batc_spectrum.BlacklistCount;
            _tuner_bar_row.BlacklistCount = batc_spectrum.BlacklistCount;
            _tuner_bar.BlacklistOn = batc_spectrum.BlacklistOn;
            _tuner_bar_row.BlacklistOn = batc_spectrum.BlacklistOn;
            _tuner_bar.GridExtra = SpectrumExtra;
            _tuner_bar_row.GridExtra = SpectrumExtra;
            _tuner_bar.SetLayout(layout_choice, layout);
            _tuner_bar_row.SetLayout(layout_choice, layout);
            bool in_menu = width >= TunerBar.PreferredWidth(tiles.Count, layout_choice);

            if (in_menu)
            {
                _tuner_bar_panel.Visible = false;
                _tuner_bar_item.Margin = new Padding(lead, 0, 0, 0);
                _tuner_bar_item.Available = true;
                var size = new Size(width, _tuner_bar_height);
                _tuner_bar.Size = size;
                _tuner_bar_item.Size = size;

                // the first tuner starts where the video area starts: what the menu bar still adds is measured and taken into the lead
                menuStrip1.PerformLayout();
                int error = video_left - _tuner_bar_item.Bounds.Left;
                if (error != 0 && Math.Abs(error) < 200)
                {
                    _tuner_bar_trim += error;
                    _tuner_bar_item.Margin = new Padding(Math.Max(0, lead + error), 0, 0, 0);
                    _tuner_bar_item.Size = new Size(Math.Max(100, width - error), _tuner_bar_height);
                    _tuner_bar.Size = _tuner_bar_item.Size;
                }
                _tuner_bar.ShowTuners(tiles, auto_on, _settings.video_grid_fields, _grid_offer, _grid_tuners);
            }
            else
            {
                // not enough room in the menu bar: a second row under it, from the video area to the right edge (the whole width without the properties)
                _tuner_bar_item.Available = false;
                _tuner_bar_row.Location = new Point(0, 2);       // flush left
                _tuner_bar_row.Size = new Size(Math.Max(100, ClientSize.Width - 4), _tuner_bar_height);
                _tuner_bar_panel.Height = _tuner_bar_height + 4;
                // the menu bar docks first, the bar row right under it (a control that was added later docks above the earlier ones)
                if (Controls.GetChildIndex(_tuner_bar_panel) > Controls.GetChildIndex(menuStrip1))
                    Controls.SetChildIndex(_tuner_bar_panel, Controls.GetChildIndex(menuStrip1));
                _tuner_bar_panel.Visible = true;
                _tuner_bar_row.ShowTuners(tiles, auto_on, _settings.video_grid_fields, _grid_offer, _grid_tuners);
            }
        }

        // bar: the one that was clicked (menu bar or second row); a menu opens there, the other one is hidden (#426)
        private void TunerBarClicked(TunerBar bar, int tuner, MouseButtons button, Point at)
        {
            if (batc_spectrum == null)
                return;

            if (button == MouseButtons.Middle)
                return;

            SelectTuner(tuner);
            if (button == MouseButtons.Right || batc_spectrum.TunerFree(tuner))
                batc_spectrum.ShowSignalMenu(tuner, bar, at);
            UpdateTunerBar();
        }

        // the layout button: automatic, side by side, one below the other, in turn (only a source that offers it)
        private void TunerBarLayoutClicked()
        {
            if (videoSource == null || !videoSource.VideoLayoutChoice)
                return;

            _settings.video_layout = (_settings.video_layout + 1) % 3;
            if (_big_grid != null && _large_video < 0)
                ArrangeBigGrid();
            UpdateTunerBar();
        }

        // "AUD": the volume scale of the players; a change is set on every player at once
        private void TunerBarAudioClicked()
        {
            using (var form = new AudioForm(_settings, () =>
            {
                if (_mediaPlayers != null)
                    foreach (var player in _mediaPlayers)
                        player?.ReapplyVolume();
            }, SetAllVolumes))
                form.ShowDialog(this);

            // stored at once, not only when the program ends
            if (!_settings.no_save_on_exit)
                _settingsManager.SaveSettings(_settings);
            UpdateTunerBar();
        }

        // every tuner's volume slider to one value (the base value of the dB scale): the sources keep it and show it in their slider
        private void SetAllVolumes(int volume)
        {
            if (videoSource == null)
                return;

            int count = videoSource.GetVideoSourceCount();
            for (int tuner = 0; tuner < count; tuner++)
            {
                int current = videoSource.GetVolume(tuner);
                if (current < 0)
                    continue;      // no player
                if (videoSource.IsMuted(tuner) == true)
                {
                    // a muted tuner stays muted, only the volume for the unmute changes
                    if (volume > 0)
                        videoSource.SetMutedVolume(tuner, volume);
                    continue;
                }
                if (current != volume)
                    videoSource.UpdateVolume(tuner, volume - current);
                if (volume_display.Count > tuner)
                    volume_display[tuner].UpdateVolume(videoSource.GetVolume(tuner));
                if (tuner < info_display.Count && info_display[tuner] != null)
                    info_display[tuner].SetVolume(videoSource.GetVolume(tuner));
            }
            Serilog.Log.Information("Audio: all tuners set to " + volume + " %");
        }

        // "BL", left click: the blacklist on or off
        private void TunerBarBlacklistToggled()
        {
            if (batc_spectrum == null)
                return;

            batc_spectrum.BlacklistOn = !batc_spectrum.BlacklistOn;
            UpdateTunerBar();
        }

        // "BL", right click: the names of stations that are not shown and not tuned by the automatics
        private void TunerBarBlacklistClicked()
        {
            if (batc_spectrum == null)
                return;

            using (var form = new ExtraFeatures.BATCSpectrum.BlacklistForm(() => batc_spectrum.Blacklist, batc_spectrum.AddToBlacklist, batc_spectrum.RemoveFromBlacklist))
                form.ShowDialog(this);
            UpdateTunerBar();
        }

        private void TunerBarAutoClicked(TunerBar bar, Point at)
        {
            if (batc_spectrum != null)
                ExtraFeatures.BATCSpectrum.AutoMenu.Show(batc_spectrum, bar, at);
        }
    }

    internal sealed class TunerBar : Control
    {
        private const int NameLength = 9;          // no callsign is longer; the full text is in the hover text
        private const int AudWidth = 48;           // "AUD": the volume scale, right of "BL"
        private const int BlWidth = 48;           // "BL 12": the blacklist, behind "Auto"
        private const int AutoWidth = 100;        // "Auto: New+S4" fits
        private const int GridButtonWidth = 28, GridDynWidth = 36, Gap = 8;
        private const int MaxTileWidth = 120;      // number, 9 characters and the mark

        private static readonly int GridWidth = GridDynWidth + MainForm.GridSizes.Length * GridButtonWidth + 2 * Gap;
        private const int LayoutWidth = 36;

        private bool _layout_wanted;        // the source lets the user choose how the video fields lie
        private int _layout;                // 0 automatic, 1 side by side, 2 one below the other
        private int Extra => _layout_wanted ? LayoutWidth : 0;

        public event Action LayoutClicked;

        public string AutoText = "Auto";    // "Auto" and the automatic that runs: "Auto: New", "Auto: Scan 3", "Auto: New+S3"

        public int BlacklistCount;       // names on the blacklist
        public bool BlacklistOn = true;  // the list is used (left click), blue only with names and on
        public event Action BlacklistClicked;    // right click: the list to edit
        public event Action BlacklistToggled;    // left click: on / off
        public event Action AudioClicked;
        public bool AudioDbScale;        // the dB scale for the volume or the ALC is on (AUD lights up)

        public int GridExtra;           // 1: the spectrum has a field of the grid

        public void SetLayout(bool wanted, int layout)
        {
            if (_layout_wanted == wanted && _layout == layout)
                return;
            _layout_wanted = wanted;
            _layout = layout;
            _shown = "";
            Invalidate();
        }

        private int _grid_choice;                                   // 0 = dynamic
        private int _grid_offer;                                    // shown in red: the grid grows to it, 0 = none
        private HashSet<int> _grid_shown = new HashSet<int>();      // the tuners with a video field

        public event Action<int> GridClicked;

        // the width that shows the tuners (about 100 px each), the sizes of the grid and "Auto"
        public static int PreferredWidth(int tuners, bool layout_button = false) => tuners * 100 + GridWidth + AutoWidth + BlWidth + AudWidth + (layout_button ? LayoutWidth : 0);

        private List<ExtraFeatures.BATCSpectrum.TunerPicker.Tile> _tiles = new List<ExtraFeatures.BATCSpectrum.TunerPicker.Tile>();
        private string _shown = "";

        public event Action<int, MouseButtons, Point> TunerClicked;
        public event Action<Point> AutoClicked;

        private readonly ToolTip _name_tip = new ToolTip { ShowAlways = true };
        private string _name_tip_text = "";

        // the full text of a tile that shows only a part of it
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string text = "";
            for (int i = 0; i < _tiles.Count; i++)
            {
                if (Area(i).Contains(e.Location) && !_tiles[i].Free && _tiles[i].Line1.Length > NameLength)
                    text = _tiles[i].Line1;
            }
            if (text == _name_tip_text)
                return;

            _name_tip_text = text;
            _name_tip.SetToolTip(this, text);
        }

        public TunerBar()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;        // a new width draws the whole bar again (parts of the old one stayed otherwise)
            Font = new Font("Segoe UI Semibold", 9F);
        }

        private bool _auto_on;      // an automatic is running

        public void ShowTuners(List<ExtraFeatures.BATCSpectrum.TunerPicker.Tile> tiles, bool auto_on, int grid_choice, int grid_offer, IEnumerable<int> grid_shown)
        {
            _tiles = tiles;
            _auto_on = auto_on;
            _grid_choice = grid_choice;
            _grid_offer = grid_offer;
            _grid_shown = new HashSet<int>(grid_shown);
            string shown = AudioDbScale + "|" + BlacklistCount + "|" + BlacklistOn + "|" + AutoText + "|" + GridExtra + "|" + auto_on + "|" + grid_choice + "|" + grid_offer + "|" + string.Join(",", _grid_shown) + "|" + string.Join("|", tiles.Select(t => t.Line1 + t.Free + t.Selected + t.Locked + t.Mark));
            if (shown != _shown)
            {
                _shown = shown;
                Invalidate();
            }
        }

        private Rectangle Area(int tuner)
        {
            float width = Math.Min(MaxTileWidth * DeviceDpi / 96f, (Width - AudWidth - BlWidth - AutoWidth - GridWidth - Extra) / (float)Math.Max(1, _tiles.Count));
            return new Rectangle((int)(tuner * width), 0, (int)width - 2, Height);
        }

        // button 0 is "Dyn", then the sizes
        private Rectangle GridButton(int button)
        {
            int left = Width - AudWidth - BlWidth - AutoWidth - Extra - GridWidth + Gap;
            return button == 0 ? new Rectangle(left, 0, GridDynWidth - 2, Height)
                : new Rectangle(left + GridDynWidth + (button - 1) * GridButtonWidth, 0, GridButtonWidth - 2, Height);
        }

        private Rectangle LayoutButton()
        {
            return new Rectangle(Width - AudWidth - BlWidth - AutoWidth - LayoutWidth + 2, 0, LayoutWidth - 4, Height);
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
                TunerMarker.DrawStripe(g, new Rectangle(area.X, area.Y, 20, area.Height), tile.Free ? Color.Gray : TunerMarker.ColorOf(i), tile.Hardware);
                // a line under the name: this tuner has a video field
                if (_grid_shown.Contains(i))
                {
                    using (var line = new SolidBrush(TunerMarker.ColorOf(i)))
                        g.FillRectangle(line, area.X + 20, area.Bottom - 3, area.Width - 20, 3);
                }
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
                TextRenderer.DrawText(g, name, Font, new Rectangle(area.X + 21, area.Y, area.Width - (string.IsNullOrEmpty(tile.Mark) ? 22 : 36), area.Height),
                    tile.Free ? Color.Silver : Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }

            // the number of video fields: "Dyn" follows the reception
            for (int b = 0; b <= MainForm.GridSizes.Length; b++)
            {
                Rectangle button = GridButton(b);
                int fields = b == 0 ? 0 : MainForm.GridSizes[b - 1];
                bool possible = fields <= _tiles.Count + GridExtra;
                bool chosen = fields == _grid_choice;
                bool offer = fields > 0 && fields == _grid_offer;
                // the glossy face of the Flex buttons: blue when chosen, red for the size the grid offers
                DrawFlex(g, button, chosen && !offer, offer ? Color.Red : Color.Empty);
                if (_grid_choice == 0 && fields == _grid_shown.Count + GridExtra)
                    g.DrawRectangle(Pens.Orange, button.X, button.Y, button.Width - 1, button.Height - 1);
                TextRenderer.DrawText(g, b == 0 ? "Dyn" : fields.ToString(), Font, button,
                    possible || chosen ? Color.White : Color.Gray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            if (_layout_wanted)
            {
                // the layout of the video fields: automatic (a grid), side by side, one below the other
                Rectangle button = LayoutButton();
                DrawFlex(g, button, _layout != 0, Color.Empty);
                Color ink = Color.White;
                int w = 18, h = 12, x = button.X + (button.Width - w) / 2, y = button.Y + (button.Height - h) / 2;
                using (var pen = new Pen(ink, 1f))
                {
                    if (_layout == 1)           // three fields side by side
                    {
                        for (int i = 0; i < 3; i++)
                            g.DrawRectangle(pen, x + i * 6, y, 5, h);
                    }
                    else if (_layout == 2)      // three fields one below the other
                    {
                        for (int i = 0; i < 3; i++)
                            g.DrawRectangle(pen, x + 1, y + i * 5 - 1 + 1, w - 3, 3);
                    }
                    else                        // a grid of four
                    {
                        g.DrawRectangle(pen, x, y, 8, 5);
                        g.DrawRectangle(pen, x + 10, y, 8, 5);
                        g.DrawRectangle(pen, x, y + 7, 8, 5);
                        g.DrawRectangle(pen, x + 10, y + 7, 8, 5);
                    }
                }
            }

            var aud = new Rectangle(Width - AudWidth + 2, 0, AudWidth - 3, Height - 1);
            DrawFlex(g, aud, AudioDbScale, Color.Empty);
            TextRenderer.DrawText(g, "AUD", Font, aud, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            var black = new Rectangle(Width - AudWidth - BlWidth + 2, 0, BlWidth - 3, Height - 1);
            DrawFlex(g, black, BlacklistCount > 0 && BlacklistOn, Color.Empty);
            TextRenderer.DrawText(g, BlacklistCount > 0 ? "BL " + BlacklistCount : "BL", Font, black, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            var auto = new Rectangle(Width - AudWidth - BlWidth - AutoWidth, 0, AutoWidth - 1, Height - 1);
            DrawFlex(g, auto, _auto_on, Color.Empty);
            TextRenderer.DrawText(g, AutoText, Font, auto, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        // a button of the bar in the style of the buttons of the properties (dark glossy, blue when active)
        private static void DrawFlex(Graphics g, Rectangle button, bool active, Color face)
        {
            var mode = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            FlexButton.DrawFace(g, new RectangleF(button.X + 0.5f, button.Y + 0.5f, button.Width - 1f, button.Height - 1f), active, true, 0, face);
            g.SmoothingMode = mode;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.X >= Width - AudWidth + 2)
            {
                AudioClicked?.Invoke();
                return;
            }

            if (e.X >= Width - AudWidth - BlWidth + 2)
            {
                if (e.Button == MouseButtons.Right)
                    BlacklistClicked?.Invoke();
                else if (e.Button == MouseButtons.Left)
                    BlacklistToggled?.Invoke();
                return;
            }

            if (e.X >= Width - AudWidth - BlWidth - AutoWidth)
            {
                AutoClicked?.Invoke(new Point(Width - AudWidth - BlWidth - AutoWidth, Height));
                return;
            }

            if (_layout_wanted && LayoutButton().Contains(e.Location))
            {
                LayoutClicked?.Invoke();
                return;
            }

            for (int b = 0; b <= MainForm.GridSizes.Length; b++)
            {
                int fields = b == 0 ? 0 : MainForm.GridSizes[b - 1];
                if (GridButton(b).Contains(e.Location))
                {
                    if (fields <= _tiles.Count + GridExtra)
                        GridClicked?.Invoke(fields);
                    return;
                }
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
