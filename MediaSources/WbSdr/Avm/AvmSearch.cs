// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 DH1RK
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Serilog;

namespace opentuner.MediaSources.WbSdr.Avm
{
    // RX mode Auto on a narrow signal without DVB (#556): AVM does not say mode and modulation in its signal. The width is
    // measured from the spectrum, then every receiver that fits it gets the same samples; the first one that decodes a block
    // (its CRC holds) has found the signal. The bandwidth alone never decides anything.
    internal sealed class AvmSearch : IDisposable
    {
        private const int MeasureRate = 800000;     // wide enough for the widest signal
        private const int FftSize = 4096;
        private const int MeasureFrames = 100;      // about half a second
        private const int SearchMs = 15000;

        private readonly IntPtr _receiver;
        private readonly int _tuner;
        private readonly double _frequency_hz;
        private readonly Func<bool> _playing;
        private readonly Action<byte[]> _output;
        private readonly Thread _thread;
        private volatile bool _stop, _finished;
        private AvmChannel _winner;

        public bool Finished => _finished;

        public AvmSearch(IntPtr receiver, int tuner, double frequency_hz, Func<bool> playing, Action<byte[]> output)
        {
            _receiver = receiver;
            _tuner = tuner;
            _frequency_hz = frequency_hz;
            _playing = playing;
            _output = output;
            _thread = new Thread(Work) { IsBackground = true, Name = "AVM search " + tuner };
            _thread.Start();
        }

        // the receiver which found the signal, running; null: nothing found. Only after Finished, the caller owns it then.
        public AvmChannel TakeWinner()
        {
            AvmChannel winner = _winner;
            _winner = null;
            return winner;
        }

        private void Work()
        {
            var candidates = new List<AvmChannel>();
            try
            {
                if (OtSdrNative.ots_set_iq_channel(_receiver, _tuner, _frequency_hz, MeasureRate) != OtSdrNative.Ok)
                    return;

                var samples = new float[2 * FftSize * MeasureFrames];
                if (!Read(samples) || !Measure(samples, MeasureRate, out int width, out double offset))
                    return;

                int rate = AvmModes.TapRate(width);
                if (OtSdrNative.ots_set_iq_channel(_receiver, _tuner, _frequency_hz + offset, rate) != OtSdrNative.Ok)
                    return;

                foreach (string mode in AvmModes.Modes.Where(m => AvmModes.Widths(m).Contains(width)))
                {
                    // the OFDM modes and SH find the modulation themselves, S does not
                    foreach (string modulation in mode == "S" ? AvmModes.Modulations(mode) : new[] { "QPSK" })
                    {
                        var candidate = new AvmChannel(_receiver, _tuner, mode, width, modulation, _playing, _output) { TapOffsetHz = offset };
                        if (candidate.Start(out string why))
                            candidates.Add(candidate);
                        else
                        {
                            candidate.Dispose();
                            Log.Debug("AVM search tuner " + (_tuner + 1) + ": " + why);
                        }
                    }
                }
                Log.Information("AVM search tuner " + (_tuner + 1) + ": signal about " + width + " kHz wide, " + offset.ToString("N0") +
                                " Hz beside, trying " + candidates.Count + " receivers");

                var clock = Stopwatch.StartNew();
                var chunk = new float[2 * 8192];
                while (!_stop && candidates.Count > 0 && clock.ElapsedMilliseconds < SearchMs)
                {
                    int count = OtSdrNative.ots_read_iq(_receiver, _tuner, chunk, chunk.Length / 2, 100);
                    if (count < 0)
                        break;
                    if (count == 0)
                        continue;

                    foreach (AvmChannel candidate in candidates)
                        candidate.Push(chunk, count);

                    AvmChannel found = candidates.FirstOrDefault(c => c.Locked);
                    if (found != null)
                    {
                        Log.Information("AVM search tuner " + (_tuner + 1) + ": found " + found.Mode + " " + found.Width + " kHz " +
                                        found.Modulation + " after " + (clock.ElapsedMilliseconds / 1000.0).ToString("N1") + " s");
                        candidates.Remove(found);
                        found.StartInput();
                        _winner = found;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "AVM search failed");
            }
            finally
            {
                foreach (AvmChannel candidate in candidates)
                    candidate.Dispose();
                _finished = true;
            }
        }

        private bool Read(float[] samples)
        {
            var chunk = new float[2 * 8192];
            int have = 0;
            var clock = Stopwatch.StartNew();
            while (!_stop && have < samples.Length && clock.ElapsedMilliseconds < 5000)
            {
                int count = OtSdrNative.ots_read_iq(_receiver, _tuner, chunk, Math.Min(chunk.Length, samples.Length - have) / 2, 100);
                if (count < 0)
                    return false;
                Array.Copy(chunk, 0, samples, have, count * 2);
                have += count * 2;
            }
            return have == samples.Length;
        }

        // The signal near the middle of the samples: its width as one of AVM's, and how far its middle is beside. false: none.
        private static bool Measure(float[] samples, double rate, out int width, out double offset)
        {
            width = 0;
            offset = 0;

            var power = new double[FftSize];
            var re = new double[FftSize];
            var im = new double[FftSize];
            for (int frame = 0; frame < MeasureFrames; frame++)
            {
                for (int n = 0; n < FftSize; n++)
                {
                    double window = 0.5 - 0.5 * Math.Cos(2 * Math.PI * n / FftSize);
                    re[n] = samples[2 * (frame * FftSize + n)] * window;
                    im[n] = samples[2 * (frame * FftSize + n) + 1] * window;
                }
                Fft(re, im);
                for (int n = 0; n < FftSize; n++)       // the negative frequencies first
                {
                    int k = (n + FftSize / 2) % FftSize;
                    power[n] += re[k] * re[k] + im[k] * im[k];
                }
            }

            var db = new double[FftSize];
            for (int n = 0; n < FftSize; n++)
            {
                double sum = 0;
                int used = 0;
                for (int k = Math.Max(0, n - 2); k <= Math.Min(FftSize - 1, n + 2); k++, used++)
                    sum += power[k];
                db[n] = 10 * Math.Log10(sum / used + 1e-30);
            }

            int centre = FftSize / 2;
            double floor = db.Skip(FftSize / 10).Take(FftSize * 8 / 10).OrderBy(x => x).ElementAt(FftSize * 8 / 100);
            int near = (int)(FftSize * 0.05);           // +-40 kHz: where the tuner was set to
            int peak = Enumerable.Range(centre - near, 2 * near).OrderByDescending(n => db[n]).First();
            if (db[peak] - floor < 6)
                return false;

            double threshold = floor + Math.Max(3, (db[peak] - floor) / 2);
            const int Gap = 10;                         // notches up to 2 kHz belong to the signal
            int left = peak, right = peak;
            for (int n = peak - 1; n >= 0 && left - n <= Gap; n--)
                if (db[n] > threshold)
                    left = n;
            for (int n = peak + 1; n < FftSize && n - right <= Gap; n++)
                if (db[n] > threshold)
                    right = n;

            double bin = rate / FftSize;
            double occupied = (right - left + 1) * bin / 1000.0;
            offset = ((left + right) / 2.0 - centre) * bin;
            width = AvmModes.AllWidths.OrderBy(w => Math.Abs(Math.Log(occupied / w))).First();
            return true;
        }

        internal static void Fft(double[] re, double[] im)
        {
            int size = re.Length;
            for (int i = 1, j = 0; i < size; i++)
            {
                int bit = size >> 1;
                for (; (j & bit) != 0; bit >>= 1)
                    j ^= bit;
                j ^= bit;
                if (i < j)
                {
                    (re[i], re[j]) = (re[j], re[i]);
                    (im[i], im[j]) = (im[j], im[i]);
                }
            }
            for (int length = 2; length <= size; length <<= 1)
            {
                double angle = -2 * Math.PI / length;
                double step_re = Math.Cos(angle), step_im = Math.Sin(angle);
                for (int start = 0; start < size; start += length)
                {
                    double w_re = 1, w_im = 0;
                    for (int k = 0; k < length / 2; k++)
                    {
                        int a = start + k, b = a + length / 2;
                        double v_re = re[b] * w_re - im[b] * w_im;
                        double v_im = re[b] * w_im + im[b] * w_re;
                        re[b] = re[a] - v_re;
                        im[b] = im[a] - v_im;
                        re[a] += v_re;
                        im[a] += v_im;
                        (w_re, w_im) = (w_re * step_re - w_im * step_im, w_re * step_im + w_im * step_re);
                    }
                }
            }
        }

        public void Dispose()
        {
            _stop = true;
            _thread.Join(10000);
            _winner?.Dispose();
            _winner = null;
        }
    }
}
