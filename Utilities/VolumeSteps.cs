using System;

namespace opentuner.Utilities
{
    // The steps of the volume (0 to 200, shown as %) for the mouse wheel on the video and on the Volume slider of the Properties (#254):
    // 1 % up to 20 %, above that 5 %. A loud station is already loud at 10 %, so the low end needs fine steps. Whatever the volume is
    // (a value set by the slider or by a Stream Deck step of 3), the next step lands on the scale: 22 -> 25, 21 -> 20.
    public static class VolumeSteps
    {
        public const int FineLimit = 20;
        public const int Maximum = 200;

        // on the dB scale (AUD, #357) one step is 2 dB: that many percent of the slider, up to 100 % (the end of the scale)
        public const int DbStep = 2;

        private static int DbStepPercent() => Math.Max(1, (int)Math.Round(DbStep * 100.0 / opentuner.MediaPlayers.AudioCurve.RangeDb));

        public static int Up(int volume)
        {
            if (opentuner.MediaPlayers.AudioCurve.DbScale)
            {
                int step = DbStepPercent();
                return volume >= 100 ? Math.Min(Maximum, volume) : Math.Min(100, (volume / step + 1) * step);
            }

            int next = volume < FineLimit ? volume + 1 : (volume / 5 + 1) * 5;
            return Math.Min(Maximum, next);
        }

        public static int Down(int volume)
        {
            if (opentuner.MediaPlayers.AudioCurve.DbScale)
            {
                int step = DbStepPercent();
                return Math.Max(0, volume > 100 ? 100 : ((volume - 1) / step) * step);
            }

            int next = volume <= FineLimit ? volume - 1 : ((volume - 1) / 5) * 5;
            return Math.Max(0, next);
        }
    }
}
