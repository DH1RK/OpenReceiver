using System;
using System.Globalization;

namespace opentuner.MediaPlayers
{
    // The level control of the received stations (ALC, #357): a normaliser brings every station to one level, a limiter keeps the loud ones under a ceiling.
    // The FFMPEG player puts them into its audio filter chain: dynaudnorm (normaliser) - volume (the slider) - alimiter (limiter).
    public static class AudioAlc
    {
        public static bool On { get; private set; }
        public static int TargetDb { get; private set; } = -6;        // the peak the normaliser works to (dBFS)
        public static int BoostDb { get; private set; } = 12;         // how far it may raise a quiet station
        public static int CeilingDb { get; private set; } = -1;       // the limiter (dBFS)

        public const int MinTargetDb = -24, MaxTargetDb = 0, MinBoostDb = 0, MaxBoostDb = 30, MinCeilingDb = -12, MaxCeilingDb = 0;

        public static void Configure(bool on, int target_db, int boost_db, int ceiling_db)
        {
            On = on;
            TargetDb = Math.Max(MinTargetDb, Math.Min(MaxTargetDb, target_db));
            BoostDb = Math.Max(MinBoostDb, Math.Min(MaxBoostDb, boost_db));
            CeilingDb = Math.Max(MinCeilingDb, Math.Min(MaxCeilingDb, ceiling_db));
        }

        private static string Linear(double db, string format = "0.####") => Math.Pow(10.0, db / 20.0).ToString(format, CultureInfo.InvariantCulture);

        // the normaliser only raises quiet stations: without a boost it is left out (the limiter alone handles the loud ones, without any delay).
        // Short frames (100 ms) and a small window (3 frames) keep its delay low, a live stream must not wait for it.
        public static bool UseNormaliser => BoostDb > 0;
        public static string NormaliserArgs => "f=100:g=3:p=" + NormaliserPeak + ":m=" + NormaliserGain + ":s=0";

        // limit = the ceiling, no automatic make-up level. Off: the limit is 1.0 (0 dBFS), the filter lets everything through.
        public static string LimiterArgs => "limit=" + (On ? Linear(CeilingDb) : "1") + ":level=0:attack=5:release=60";
        public static string LimiterLimit => On ? Linear(CeilingDb) : "1";

        // the values of the normaliser that can change while it runs: off = no gain at all (m=1)
        public static string NormaliserPeak => Linear(TargetDb);
        public static string NormaliserGain => On ? Linear(BoostDb, "0.###") : "1";

        // changes when the values of the chain change
        public static string Signature => On + "|" + TargetDb + "|" + BoostDb + "|" + CeilingDb;
    }
}
