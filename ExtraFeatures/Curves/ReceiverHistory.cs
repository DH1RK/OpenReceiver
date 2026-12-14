using System;
using System.Collections.Generic;
using opentuner.MediaSources;

namespace opentuner.ExtraFeatures.Curves
{
    // The values of one tuner over one second. NaN = not known in that second (not locked, or the source does not report it; the level needs no lock).
    public class CurveSample
    {
        public long Second;     // of Environment.TickCount64
        public double Mer = double.NaN, Margin = double.NaN, Level = double.NaN, Snr = double.NaN;
        public double AdcPeak = double.NaN, Lost = double.NaN;    // of the SDR, also without a lock; Lost: samples of that second
        public double Ber = double.NaN, Noise = double.NaN, Iterations = double.NaN, Errors = double.NaN;
    }

    // Keeps the last 15 minutes of every tuner, one sample per second (#340). It is fed with every status of the source, whether
    // the curves are on screen or not, so the Expert tab shows the past as soon as it is opened.
    public class ReceiverHistory
    {
        public const int Seconds = 15 * 60;
        private const int MaxBridged = 2;   // a source that reports about once a second may skip a second: not a dropout

        // collected by the main window, shown by the Expert tab
        public static readonly ReceiverHistory Shared = new ReceiverHistory();

        // the time window, the same choice for all tuners while the program runs
        public static readonly string[] WindowNames = { "30 s", "1 min", "5 min", "15 min" };
        public static readonly int[] WindowSeconds = { 30, 60, 300, Seconds };
        public static int Window = 1;

        private class Tuner
        {
            public readonly CurveSample[] Ring = new CurveSample[Seconds];
            public long Second = -1;        // the second being collected
            public bool Locked;             // locked in every status of that second
            public double MerSum, MarginSum, LevelSum, SnrSum, BerSum, NoiseSum, IterationsSum;
            public int MerCount, MarginCount, LevelCount, SnrCount, BerCount, NoiseCount, IterationsCount;
            public double Errors;           // highest of the second
            public double NewIterations = double.NaN, NewErrors = double.NaN;    // of the status being processed
            public string LevelUnit = "dB";
            public double AdcPeak;
            public long LostNow = -1, LostBefore = -1;
            public OTSourceData Latest;
            public long LatestSecond;
            public string Resolution = "";  // as the media player reported it last
        }

        private readonly Dictionary<int, Tuner> _tuners = new Dictionary<int, Tuner>();
        private readonly object _lock = new object();

        public void Add(int tuner_nr, OTSourceData data)
        {
            long now = Environment.TickCount64 / 1000;

            lock (_lock)
            {
                Tuner tuner = TunerFor(tuner_nr);
                data.video_resolution = tuner.Resolution;
                tuner.Latest = data;
                tuner.LatestSecond = now;

                if (now != tuner.Second)
                {
                    if (tuner.Second >= 0)
                        Commit(tuner, now);
                    tuner.Second = now;
                    tuner.Locked = true;
                    tuner.MerSum = tuner.MarginSum = tuner.LevelSum = tuner.SnrSum = tuner.BerSum = tuner.NoiseSum = tuner.IterationsSum = 0;
                    tuner.MerCount = tuner.MarginCount = tuner.LevelCount = tuner.SnrCount = tuner.BerCount = tuner.NoiseCount = tuner.IterationsCount = 0;
                    tuner.Errors = double.NaN;
                    tuner.AdcPeak = double.NaN;
                }

                Sum(tuner.NewIterations, ref tuner.IterationsSum, ref tuner.IterationsCount);
                if (!double.IsNaN(tuner.NewErrors))
                    tuner.Errors = double.IsNaN(tuner.Errors) ? tuner.NewErrors : Math.Max(tuner.Errors, tuner.NewErrors);
                tuner.NewIterations = tuner.NewErrors = double.NaN;

                tuner.LevelUnit = data.input_level_unit;
                tuner.LostNow = data.lost_samples;
                if (!double.IsNaN(data.adc_peak))
                    tuner.AdcPeak = double.IsNaN(tuner.AdcPeak) ? data.adc_peak : Math.Max(tuner.AdcPeak, data.adc_peak);
                tuner.Locked &= data.demod_locked;
                Sum(data.input_level, ref tuner.LevelSum, ref tuner.LevelCount);   // known without a lock too
                if (data.demod_locked)
                {
                    Sum(data.mer, ref tuner.MerSum, ref tuner.MerCount);
                    Sum(data.db_margin, ref tuner.MarginSum, ref tuner.MarginCount);
                    Sum(data.carrier_snr, ref tuner.SnrSum, ref tuner.SnrCount);
                    Sum(data.noise, ref tuner.NoiseSum, ref tuner.NoiseCount);
                    Sum(data.ber, ref tuner.BerSum, ref tuner.BerCount);
                }
            }
        }

        // the LDPC values of a DVB-S2 status, given before Add() of the same status
        public void SetLdpc(int tuner_nr, double iterations, double errors)
        {
            lock (_lock)
            {
                Tuner tuner = TunerFor(tuner_nr);
                tuner.NewIterations = iterations;
                tuner.NewErrors = errors;
            }
        }

        private Tuner TunerFor(int tuner_nr)
        {
            if (!_tuners.TryGetValue(tuner_nr, out Tuner tuner))
                _tuners[tuner_nr] = tuner = new Tuner();
            return tuner;
        }

        public void SetResolution(int tuner_nr, string resolution)
        {
            lock (_lock)
                TunerFor(tuner_nr).Resolution = resolution;
        }

        // the last status of the tuner, null if the source has not reported for a few seconds
        public OTSourceData Latest(int tuner_nr)
        {
            lock (_lock)
            {
                if (!_tuners.TryGetValue(tuner_nr, out Tuner tuner) || Environment.TickCount64 / 1000 - tuner.LatestSecond > 3)
                    return null;
                return tuner.Latest;
            }
        }

        private static void Sum(double value, ref double sum, ref int count)
        {
            if (double.IsNaN(value))
                return;
            sum += value;
            count++;
        }

        private static void Commit(Tuner tuner, long now)
        {
            var sample = new CurveSample { AdcPeak = tuner.AdcPeak };
            if (tuner.LostNow >= 0)
            {
                if (tuner.LostBefore >= 0)
                    sample.Lost = Math.Max(0, tuner.LostNow - tuner.LostBefore);
                tuner.LostBefore = tuner.LostNow;
            }
            if (tuner.LevelCount > 0) sample.Level = tuner.LevelSum / tuner.LevelCount;
            if (tuner.Locked)
            {
                if (tuner.MerCount > 0) sample.Mer = tuner.MerSum / tuner.MerCount;
                if (tuner.MarginCount > 0) sample.Margin = tuner.MarginSum / tuner.MarginCount;
                if (tuner.SnrCount > 0) sample.Snr = tuner.SnrSum / tuner.SnrCount;
                if (tuner.IterationsCount > 0) sample.Iterations = tuner.IterationsSum / tuner.IterationsCount;
                sample.Errors = tuner.Errors;
                if (tuner.NoiseCount > 0) sample.Noise = tuner.NoiseSum / tuner.NoiseCount;
                if (tuner.BerCount > 0) sample.Ber = tuner.BerSum / tuner.BerCount;
            }

            long skipped = now - tuner.Second - 1;
            long last = tuner.Second + (skipped <= MaxBridged ? skipped : 0);
            for (long second = tuner.Second; second <= last; second++)
                tuner.Ring[second % Seconds] = new CurveSample
                {
                    Second = second, Mer = sample.Mer, Margin = sample.Margin, Level = sample.Level, Snr = sample.Snr, AdcPeak = sample.AdcPeak, Ber = sample.Ber, Noise = sample.Noise, Iterations = sample.Iterations, Errors = sample.Errors,
                    // lost samples are counted once only
                    Lost = second == tuner.Second || double.IsNaN(sample.Lost) ? sample.Lost : 0
                };
        }

        // The last "seconds" complete seconds, oldest first; null where there is nothing.
        public CurveSample[] Get(int tuner_nr, int seconds)
        {
            var result = new CurveSample[seconds];
            long now = Environment.TickCount64 / 1000;

            lock (_lock)
            {
                if (!_tuners.TryGetValue(tuner_nr, out Tuner tuner))
                    return result;

                for (int i = 0; i < seconds; i++)
                {
                    long second = now - seconds + i;
                    if (second < 0)
                        continue;
                    CurveSample sample = tuner.Ring[second % Seconds];
                    if (sample != null && sample.Second == second)
                        result[i] = sample;
                }
            }
            return result;
        }

        // dB or dBm, as the source of the tuner reports its level
        public string LevelUnit(int tuner_nr)
        {
            lock (_lock)
                return _tuners.TryGetValue(tuner_nr, out Tuner tuner) ? tuner.LevelUnit : "dB";
        }
    }
}
