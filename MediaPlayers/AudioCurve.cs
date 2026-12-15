using System;
using System.Globalization;

namespace opentuner.MediaPlayers
{
    // The volume scale of the players (#357). Until now the slider (0 to 100 %) was linear in the amplitude: 1 % is -40 dB, 25 % -12 dB, so the
    // quarter at the bottom had 28 dB and the three quarters above only 12 dB. With the dB scale the slider runs evenly in dB: 100 % is
    // MaxLevelDb, every step of the slider is RangeDb / 100 dB lower, 0 is silence. Off = the old linear scale (the default).
    public static class AudioCurve
    {
        public static bool DbScale { get; private set; }
        public static int RangeDb { get; private set; } = 50;
        public static int MaxLevelDb { get; private set; } = 0;

        public const int MinRangeDb = 20, MaxRangeDb = 80, MinMaxLevelDb = -30, MaxMaxLevelDb = 12;

        public static void Configure(bool db_scale, int range_db, int max_level_db)
        {
            DbScale = db_scale;
            RangeDb = Math.Max(MinRangeDb, Math.Min(MaxRangeDb, range_db));
            MaxLevelDb = Math.Max(MinMaxLevelDb, Math.Min(MaxMaxLevelDb, max_level_db));
        }

        // the level of a slider position in dB (negative infinity for 0)
        public static double Db(int percent)
        {
            if (percent <= 0)
                return double.NegativeInfinity;
            // above 100 % only the linear scale goes on (up to 200 %)
            if (DbScale)
                percent = Math.Min(percent, 100);
            return DbScale ? MaxLevelDb - RangeDb * (1.0 - percent / 100.0) : 20.0 * Math.Log10(percent / 100.0);
        }

        // the factor for the samples (1 = as they are)
        public static double Gain(int percent)
        {
            if (percent <= 0)
                return 0;
            return Math.Pow(10.0, Db(percent) / 20.0);
        }

        public static string Text(int percent)
        {
            double db = Db(percent);
            return double.IsNegativeInfinity(db) ? "off" : db.ToString("0.0", CultureInfo.InvariantCulture) + " dB";
        }
    }
}
