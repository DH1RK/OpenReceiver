using System;
using System.Drawing;
using System.Linq;

namespace opentuner.ExtraFeatures.BATCSpectrum
{
    // Stepping through the signals of the spectrum without the mouse (DJ console, #512): a frame marks the signal, BrowseTune
    // tunes a receiver to it like a click. The beacon is left out.
    public partial class BATCSpectrum
    {
        private double _browse_frequency;       // MHz of the marked signal, 0 = none
        private long _browse_until;             // the frame goes away again
        private const int BrowseShownMs = 10000;

        public void BrowseStep(int direction)
        {
            lock (list_lock)
            {
                var signals = sigs.signalsData.Where(s => !(s.frequency < 10492.8 && s.sr >= 1.0f)).OrderBy(s => s.frequency).ToList();
                if (signals.Count == 0)
                    return;

                // the next one in that direction, at the end of the list on from the other end
                int index = direction > 0
                    ? signals.FindIndex(s => s.frequency > _browse_frequency + 0.05)
                    : signals.FindLastIndex(s => s.frequency < _browse_frequency - 0.05);
                var next = index >= 0 ? signals[index] : signals[direction > 0 ? 0 : signals.Count - 1];

                _browse_frequency = next.frequency;
                _browse_until = Environment.TickCount64 + BrowseShownMs;
            }
        }

        public void BrowseTune(int rx)
        {
            if (rx < 0 || rx >= _tuners || Environment.TickCount64 > _browse_until)
                return;

            lock (list_lock)
            {
                int index = BrowsedSignal();
                if (index >= 0)
                    TuneToSignal(rx, sigs.signalsData.ElementAt(index));
            }
        }

        // index of the marked signal in signalsData, -1 if it is gone; with list_lock held
        private int BrowsedSignal()
        {
            int index = 0;
            foreach (var s in sigs.signalsData)
            {
                if (Math.Abs(s.frequency - _browse_frequency) <= 0.05)
                    return index;
                index++;
            }
            return -1;
        }

        // called while drawing, with list_lock held
        private void DrawBrowseMark()
        {
            if (Environment.TickCount64 > _browse_until)
                return;

            int index = BrowsedSignal();
            if (index < 0)
                return;
            var signal = sigs.signalsData.ElementAt(index);

            float scale = _spectrum.Width / 922f;
            using (var pen = new Pen(Color.White, 2))
                tmp.DrawRectangle(pen, signal.fft_start * scale - 2, 2, (signal.fft_stop - signal.fft_start) * scale + 4, height - 8);
        }
    }
}
