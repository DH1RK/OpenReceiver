using System;
using System.Drawing;
using System.Windows.Forms;
using opentuner.MediaSources.Minitiouner;

namespace opentuner.ExtraFeatures.Curves
{
    // One chart over time on the Expert tab, in the look of the Noise trace (#340).
    internal class CurveBar : Control
    {
        private CurveChart _chart;
        private CurveSample[] _samples = new CurveSample[0];

        public CurveBar(CurveChart chart)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            _chart = chart;
            Height = 60;
        }

        public void SetData(CurveSample[] samples, CurveChart chart = null)
        {
            _samples = samples;
            if (chart != null)
                _chart = chart;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            InstrumentLook.FillBackground(e.Graphics, ClientRectangle);
            if (Width < 60)
                return;

            using (var font = new Font("Segoe UI Semibold", 8f))
                _chart.Draw(e.Graphics, font, new Rectangle(6, 2, Width - 12, Height - 5), _samples);
        }
    }
}
