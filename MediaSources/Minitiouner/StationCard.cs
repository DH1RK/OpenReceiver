using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using opentuner.ExtraFeatures.Curves;
using opentuner.Utilities;

namespace opentuner.MediaSources.Minitiouner
{
    // The head of a tuner's group on the "Expert" tab (#340): the constellation top right, left of it the station, what is
    // tuned and the values in two columns. Fed once a second with the last status of the source (ReceiverHistory).
    public class StationCard : Control
    {
        public const int ConstellationSize = 146;
        private const int Edge = 8;
        private const int TopEdge = 4;
        private const int TitleHeight = 22;
        private const int LineHeight = 17;
        private const int MostValues = 6;
        private const int ScopeDown = 10;
        private const int ArrowWidth = 18;
        private const string NoStation = "No Station";
        // a single line: without it the label wraps at the hyphen of "D-Margin", and measuring with an ellipsis is too narrow
        private const TextFormatFlags Measure = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        private const TextFormatFlags Flags = Measure | TextFormatFlags.EndEllipsis;

        private readonly Font _title_font = new Font("Segoe UI Semibold", 11f);
        private readonly Font _text_font = new Font("Segoe UI Semibold", 9f);

        private readonly string _level_name;
        private string _title = NoStation;
        private string _tuned = "";         // frequency and symbol rate
        private string _received = "";      // MODCOD and state
        private (string Label, string Value)[] _values = new (string, string)[0];
        private readonly ConstellationControl _constellation;

        private bool _expanded = true;

        // unfolded: the whole block; folded away: only the line with the station name
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Expanded
        {
            get => _expanded;
            set
            {
                _expanded = value;
                _constellation.Visible = value;
                Height = value ? ExpandedHeight : TopEdge + TitleHeight + 4;
                Invalidate();
            }
        }

        // room for the title, two lines of what is tuned and all values, so the group does not jump
        private static int ExpandedHeight => TopEdge + TitleHeight + 2 * LineHeight + 4 + MostValues * LineHeight + 6;

        // the user clicked the line with the arrow
        public event Action ArrowClicked;

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left && e.Y < TopEdge + TitleHeight)
                ArrowClicked?.Invoke();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = e.Y < TopEdge + TitleHeight ? Cursors.Hand : Cursors.Default;
        }

        public StationCard(ConstellationControl constellation, string level_name)
        {
            _level_name = level_name;
            _constellation = constellation;     // first: setting the height below already calls OnResize
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(30, 30, 30);
            ForeColor = Color.White;
            Height = ExpandedHeight;

            constellation.SetBounds(0, TopEdge, ConstellationSize, ConstellationSize);
            Controls.Add(constellation);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // its vertical axis at three quarters of the width: above the gap between the last two of four gauges
            int x = Math.Min(Width * 3 / 4 - ConstellationSize / 2, Width - ConstellationSize);
            _constellation.Location = new Point(Math.Max(0, x), TopEdge + ScopeDown);
        }

        // data: the last status of the tuner, null when there is none
        public void Show(OTSourceData data)
        {
            string title = NoStation;
            string tuned = "";
            string received = "";
            var values = new List<(string, string)>();

            if (data != null)
            {
                bool locked = data.demod_locked;

                if (locked && !string.IsNullOrWhiteSpace(data.service_name))
                    title = data.service_name;

                var parts = new List<string>();
                if (data.frequency > 0)
                    parts.Add((data.frequency / 1000.0).ToString("N3") + " MHz");
                if (data.symbol_rate > 0)
                    parts.Add(data.symbol_rate + " kS");
                tuned = string.Join("   ", parts);

                parts.Clear();
                if (locked && !string.IsNullOrWhiteSpace(data.modcode))
                    parts.Add(data.modcode);
                if (!string.IsNullOrWhiteSpace(data.demode_state))
                    parts.Add(data.demode_state);
                received = string.Join("   ", parts);

                values.Add(("MER:", locked ? data.mer.ToString("N1") + " dB" : "-"));
                values.Add(("D-Margin:", locked ? data.db_margin.ToString("N1") + " dB" : "-"));
                if (!double.IsNaN(data.input_level))
                    values.Add((_level_name + ":", data.input_level.ToString("N1") + " " + data.input_level_unit));
                if (locked && !double.IsNaN(data.carrier_snr))
                    values.Add(("Carrier SNR:", data.carrier_snr.ToString("N1") + " dB"));

                string video = locked ? (MediaStatus.CodecDisplayName(data.video_codec) + "  " + data.video_resolution).Trim() : "";
                values.Add(("Video:", video.Length > 0 ? video : "-"));
                values.Add(("Audio:", locked && !string.IsNullOrEmpty(data.audio_codec) ? data.audio_codec : "-"));
            }

            _title = title;
            _tuned = tuned;
            _received = received;
            _values = values.ToArray();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);

            // the values start in one column, behind the longest label there can be
            int column = 0;
            foreach (string label in new[] { "D-Margin:", "Carrier SNR:", _level_name + ":" })
                column = Math.Max(column, MeasureWidth(g, label));
            column += 12;

            // the text has the same distance to the left side as the constellation to the right one; on a narrow panel it
            // gives way, so that the longest value still fits beside the constellation
            int room = _constellation.Left - Edge;
            int margin = Width - _constellation.Right;
            int left = Math.Max(Edge, Math.Min(margin, room - column - MeasureWidth(g, "H.264  1920 x 1080")));
            int width = Math.Max(0, room - left);

            int y = TopEdge;
            left = Math.Max(left, ArrowWidth);
            // the arrow at the left edge, where the arrows of the status headers are
            TextRenderer.DrawText(g, _expanded ? "\u25BC" : "\u25B6", _text_font, new Rectangle(0, TopEdge, ArrowWidth, TitleHeight),
                                  _expanded ? Color.White : Color.Orange, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            if (!_expanded)
            {
                // says what is folded away; the constellation is gone, so the line has the whole width
                TextRenderer.DrawText(g, _title + "   (Details/Constellation)", _title_font,
                                      new Rectangle(left, y, Math.Max(0, Width - left - Edge), TitleHeight), ForeColor, Flags);
                return;
            }
            TextRenderer.DrawText(g, _title, _title_font, new Rectangle(left, y, width, TitleHeight), ForeColor, Flags);
            y += TitleHeight;
            foreach (string text in new[] { _tuned, _received })
            {
                TextRenderer.DrawText(g, text, _text_font, new Rectangle(left, y, width, LineHeight), Color.Silver, Flags);
                y += LineHeight;
            }
            y += 4;

            foreach (var (label, value) in _values)
            {
                TextRenderer.DrawText(g, label, _text_font, new Rectangle(left, y, column, LineHeight), ForeColor, Flags);
                TextRenderer.DrawText(g, value, _text_font, new Rectangle(left + column, y, Math.Max(0, width - column), LineHeight), ForeColor, Flags);
                y += LineHeight;
            }
        }

        private int MeasureWidth(Graphics g, string text)
        {
            return TextRenderer.MeasureText(g, text, _text_font, new Size(int.MaxValue, int.MaxValue), Measure).Width;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _title_font.Dispose();
                _text_font.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
