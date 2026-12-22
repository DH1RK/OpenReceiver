using System;

namespace opentuner.ExtraFeatures.BATCSpectrum
{
    public partial class BATCSpectrum
    {
        // The level of the signal at this frequency relative to the beacon (dBb), null without one there or with a
        // spectrum that shows no dBb (#465).
        public double? LevelAt(long frequency_khz)
        {
            if (setup == null || !setup.ShowDbb || sigs == null)
                return null;

            double mhz = frequency_khz / 1000.0;
            lock (list_lock)
            {
                foreach (signal.Sig s in sigs.signalsData)
                {
                    if (!float.IsNaN(s.dbb) && Math.Abs(s.frequency - mhz) < Math.Max(SameStationMHz, s.sr / 2))
                        return s.dbb;
                }
            }
            return null;
        }
    }
}
