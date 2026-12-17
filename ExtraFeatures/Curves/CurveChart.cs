using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using opentuner.MediaSources.Minitiouner;

namespace opentuner.ExtraFeatures.Curves
{
    // One curve over time: what it shows and how it is drawn (the look of the instruments of the Expert tab). A gap means: not
    // locked (or not known) in that time.
    internal class CurveChart
    {
        private string _title, _unit;
        private double _min_span;
        private Color _color;
        private bool _from_zero;
        private string _format;
        private Func<CurveSample, double> _value;

        private static CurveChart One(string title, string unit, double min_span, Color color, Func<CurveSample, double> value)
        {
            return new CurveChart { _title = title, _unit = unit, _min_span = min_span, _color = color, _value = value };
        }

        public static CurveChart Mer() => One("MER", " dB", 2, Color.SteelBlue, s => s.Mer);
        public static CurveChart Margin() => One("D-Margin", " dB", 2, Color.Green, s => s.Margin);
        public static CurveChart Level(string name, string unit) => One(name, " " + unit, 3, Color.Navy, s => s.Level);
        public static CurveChart Snr() => One("Carrier SNR", " dB", 3, Color.Purple, s => s.Snr);
        public static CurveChart Noise() => One("Noise", " %", 2, Color.DimGray, s => s.Noise);
        public static CurveChart Ber()
        {
            CurveChart chart = One("BER", " %", 1, Color.SaddleBrown, s => s.Ber);
            chart._from_zero = true;
            chart._format = "0.00";
            return chart;
        }

        // a value of the caller, handed over in CurveSample.Level
        public static CurveChart Value(string title, string unit, double min_span, Color color) => One(title, unit, min_span, color, s => s.Level);

        public static CurveChart AdcPeak() => One("ADC peak", " dBFS", 6, Color.Chocolate, s => s.AdcPeak);

        public static CurveChart Lost()
        {
            return Count("Lost samples", Color.Red, s => s.Lost);
        }

        public static CurveChart Iterations() => Count("LDPC Iterations", Color.DarkGoldenrod, s => s.Iterations);
        public static CurveChart Errors(string title) => Count(title, Color.Firebrick, s => s.Errors);

        // a whole number, the scale starts at zero
        private static CurveChart Count(string title, Color color, Func<CurveSample, double> value)
        {
            CurveChart chart = One(title, "", 10, color, value);
            chart._from_zero = true;
            return chart;
        }

        public bool HasValues(CurveSample[] samples)
        {
            foreach (CurveSample sample in samples)
            {
                if (sample != null && !double.IsNaN(_value(sample)))
                    return true;
            }
            return false;
        }

        // title and values in the first line of "area", the plot below it
        public void Draw(Graphics g, Font font, Rectangle area, CurveSample[] samples)
        {
            var plot = new RectangleF(area.X, area.Y + 16, area.Width - 1, area.Height - 17);
            using (var back = new SolidBrush(SystemColors.Control))
                g.FillRectangle(back, plot);

            double min = double.MaxValue, max = double.MinValue;
            foreach (CurveSample sample in samples)
            {
                if (sample == null)
                    continue;
                double v = _value(sample);
                if (double.IsNaN(v))
                    continue;
                min = Math.Min(min, v);
                max = Math.Max(max, v);
            }

            string current = "-", extremes = "";
            if (min <= max)
            {
                // the value of the newest second that has one (the last ones may still be open), then smallest and largest
                double now = double.NaN;
                for (int i = samples.Length - 1; i >= Math.Max(0, samples.Length - 3) && double.IsNaN(now); i--)
                {
                    if (samples[i] != null)
                        now = _value(samples[i]);
                }
                string format = _format ?? (_from_zero ? "0" : "0.0");
                current = double.IsNaN(now) ? "-" : now.ToString(format) + _unit;
                extremes = "  (" + min.ToString(format) + " - " + max.ToString(format) + ")";
            }

            using (var brush = new SolidBrush(InstrumentLook.Text))
            using (var right = new StringFormat { Alignment = StringAlignment.Far })
            {
                g.DrawString(_title, font, brush, area.X, area.Y);
                // smallest and largest are left out where the line is too narrow
                string range = current + extremes;
                if (g.MeasureString(_title, font).Width + g.MeasureString(range, font).Width > area.Width)
                    range = current;
                g.DrawString(range, font, brush, new RectangleF(area.X, area.Y, area.Width, 15), right);
            }

            using (var grid = new Pen(Color.FromArgb(200, 200, 200)))
            {
                for (int i = 0; i <= 2; i++)
                    g.DrawLine(grid, plot.Left, plot.Top + plot.Height * i / 2f, plot.Right, plot.Top + plot.Height * i / 2f);
                for (int i = 0; i <= 6; i++)
                    g.DrawLine(grid, plot.Left + plot.Width * i / 6f, plot.Top, plot.Left + plot.Width * i / 6f, plot.Bottom);
            }

            if (min > max)
                return;

            double span = _from_zero ? Math.Max(_min_span, max * 1.1) : Math.Max(_min_span, (max - min) * 1.2);
            double low = _from_zero ? 0 : (min + max - span) / 2;

            int count = samples.Length;
            float ToX(int i) => plot.Left + plot.Width * i / Math.Max(1, count - 1);
            float ToY(double v) => (float)(plot.Bottom - 1 - (v - low) / span * (plot.Height - 2));

            g.SmoothingMode = SmoothingMode.AntiAlias;
            // more samples than pixels: per pixel column the smallest and the largest value, so a short drop or peak stays visible
            using (var pen = new Pen(_color, 1.3f))
            {
                var points = new List<PointF>();
                int column = int.MinValue;
                double column_min = 0, column_max = 0;

                void CloseColumn()
                {
                    if (column == int.MinValue)
                        return;
                    points.Add(new PointF(column, ToY(column_min)));
                    if (column_max != column_min)
                        points.Add(new PointF(column, ToY(column_max)));
                    column = int.MinValue;
                }

                void CloseRun()
                {
                    CloseColumn();
                    if (points.Count > 1)
                        g.DrawLines(pen, points.ToArray());
                    else if (points.Count == 1)
                    {
                        using (var dot = new SolidBrush(_color))
                            g.FillEllipse(dot, points[0].X - 1.5f, points[0].Y - 1.5f, 3, 3);
                    }
                    points.Clear();
                }

                for (int i = 0; i < count; i++)
                {
                    double v = samples[i] != null ? _value(samples[i]) : double.NaN;
                    if (double.IsNaN(v))
                    {
                        CloseRun();
                        continue;
                    }

                    int x = (int)ToX(i);
                    if (x != column)
                    {
                        CloseColumn();
                        column = x;
                        column_min = column_max = v;
                    }
                    else
                    {
                        column_min = Math.Min(column_min, v);
                        column_max = Math.Max(column_max, v);
                    }
                }
                CloseRun();
            }
            g.SmoothingMode = SmoothingMode.Default;
        }
    }
}
