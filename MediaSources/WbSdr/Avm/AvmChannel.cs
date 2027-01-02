// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 DH1RK
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Serilog;

namespace opentuner.MediaSources.WbSdr.Avm
{
    // The AVM settings a tuner can choose from, as in AVM itself
    internal static class AvmModes
    {
        // all choices, in the order of OpenTransmitter; the lists show them all and grey out what a mode cannot do
        public static readonly string[] Modes = { "A", "B", "C", "D", "SH", "VU", "S" };
        public static readonly int[] AllWidths = { 10, 20, 40, 80, 160, 250 };
        public static readonly string[] AllModulations = { "QPSK", "8PSK", "16PSK", "16QAM", "32QAM" };

        public static int[] Widths(string mode) =>
            mode == "S" || mode == "SH" ? new[] { 10, 20, 40 }
            : mode == "VU" ? new[] { 80, 160, 250 }
            : new[] { 10, 20, 40, 80, 160, 250 };

        public static string[] Modulations(string mode) =>
            mode == "S" ? new[] { "QPSK", "8PSK" }
            : mode == "SH" ? new[] { "QPSK", "8PSK", "16PSK" }
            : new[] { "QPSK", "16QAM", "32QAM" };

        // a combination that exists
        public static (string mode, int width, string modulation) Valid(string mode, int width, string modulation)
        {
            if (!Modes.Contains(mode)) mode = "S";
            if (!Widths(mode).Contains(width)) width = Widths(mode).OrderBy(w => Math.Abs(w - width)).First();
            if (!Modulations(mode).Contains(modulation)) modulation = "QPSK";
            return (mode, width, modulation);
        }

        public static int TapRate(int width) => width > 160 ? 800000 : 500000;
    }

    // One tuner in AVM mode: the samples of its IQ channel go into AVM's receiver, what it decodes becomes a transport stream.
    internal sealed class AvmChannel : IDisposable
    {
        private const int LockSeconds = 5;      // no block for that long: no lock
        private const int PictureWaitMs = 3000; // so long the stream waits for the picture size, then it is sound only
        private long _waiting_since;

        public readonly string Mode;
        public string Modulation { get; private set; }     // what is received: AVM may find another one than set
        public readonly int Width;

        private readonly int _tuner;
        private readonly IntPtr _receiver;
        private readonly Func<bool> _playing;
        private readonly Action<byte[]> _output;
        private readonly int _block_size;
        private byte[] _block;                      // the block being put together, filled by AVM's thread
        private int _block_filled;

        private IntPtr _rx, _deframer, _wavelet;
        private AvmNative.Callbacks _callbacks;     // keeps the delegates alive
        private AvmTsWriter _writer;
        private Thread _input, _decode;
        private readonly BlockingCollection<byte[]> _blocks = new BlockingCollection<byte[]>(64);
        private volatile bool _stop;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _last_block_ms = long.MinValue / 2;

        private int _picture_width, _picture_height;
        private double _fps = 10;
        private byte[] _y, _u, _v;
        private bool _codec2;

        public string Station { get; private set; } = "";
        public double Mer { get; private set; }
        public double CarrierOffsetHz { get; private set; }
        public double TapOffsetHz { get; set; }             // how far the IQ channel is beside the tuned frequency (Auto)
        public long BlocksOk => Interlocked.Read(ref _blocks_ok);
        public long BlocksBad => Interlocked.Read(ref _blocks_bad);
        private long _blocks_ok, _blocks_bad;
        public double Ber { get; private set; } = double.NaN;
        public double LinkBitRate { get; private set; }     // bit/s
        public string AudioCodec { get; private set; } = "";
        public string VideoSize { get; private set; } = "";
        public double FramesPerSecond => _picture_width > 0 ? _fps : 0;
        public string Message { get; private set; } = "";
        public bool Locked => _clock.ElapsedMilliseconds - Interlocked.Read(ref _last_block_ms) < LockSeconds * 1000;

        // the points of the last block, or null: kept until the next ones come, the plot is cleared without points
        private byte[,] _points;
        public byte[,] Constellation => _points;

        // the good blocks of each second, for the bit rate chart of TS Info
        private const int RateSeconds = 600;
        private readonly int[] _blocks_in_second = new int[RateSeconds];
        private long _newest_second = -1, _first_second = -1;

        private void CountSecond()
        {
            lock (_blocks_in_second)
            {
                long now = _clock.ElapsedMilliseconds / 1000;
                Advance(now);
                if (_first_second < 0)
                    _first_second = now;
                _blocks_in_second[now % RateSeconds]++;
            }
        }

        private void Advance(long now)
        {
            for (long second = Math.Max(_newest_second + 1, now - RateSeconds + 1); second <= now; second++)
                _blocks_in_second[second % RateSeconds] = 0;
            _newest_second = Math.Max(_newest_second, now);
        }

        // received kbit/s of the last complete seconds, the newest last; NaN before the first block
        public double[] BitRates(int seconds)
        {
            var rates = new double[seconds];
            lock (_blocks_in_second)
            {
                long now = _clock.ElapsedMilliseconds / 1000;
                Advance(now);
                for (int i = 0; i < seconds; i++)
                {
                    long second = now - seconds + i;
                    rates[i] = _first_second < 0 || second < _first_second || second <= now - RateSeconds
                        ? double.NaN : _blocks_in_second[second % RateSeconds] * _block_size * 8 / 1000.0;
                }
            }
            return rates;
        }

        public AvmChannel(IntPtr receiver, int tuner, string mode, int width, string modulation, Func<bool> playing, Action<byte[]> output)
        {
            _receiver = receiver;
            _tuner = tuner;
            Mode = mode;
            Width = width;
            Modulation = modulation;
            _playing = playing;
            _output = output;
            _block_size = width > 200 ? 2048 : 1024;
            _block = new byte[_block_size];
        }

        // false: why says what is wrong. The samples come with Push, or by StartInput from the tuner's IQ channel.
        public bool Start(out string why)
        {
            if (!AvmNative.TryLoad(out why))
                return false;

            _callbacks = new AvmNative.Callbacks { data = OnData, log = OnLine, done = user => { } };
            var arguments = new[]
            {
                "--mode", Mode, "--occupancy", Width.ToString(CultureInfo.InvariantCulture), "--modulation", Modulation.ToLowerInvariant(),
                "--sample-rate", AvmModes.TapRate(Width).ToString(CultureInfo.InvariantCulture),
                "--fragment-size", _block_size.ToString(CultureInfo.InvariantCulture), "--auto-modulation", "--no-output-pacing",
            };
            var argv = arguments.Select(Marshal.StringToHGlobalAnsi).ToArray();
            try
            {
                _rx = AvmNative.avm_rx_create(argv.Length, argv, ref _callbacks);
            }
            finally
            {
                foreach (var argument in argv)
                    Marshal.FreeHGlobal(argument);
            }

            if (_rx == IntPtr.Zero)
            {
                why = "AVM does not accept " + Mode + " " + Width + " kHz " + Modulation;
                return false;
            }

            _deframer = AvmNative.df_create(_block_size);
            AvmConstellation.SwitchOn();
            LinkBitRate = AvmNative.avm_link_bitrate(Mode, Width, Modulation.ToLowerInvariant(), "ldpc", _block_size, 0);
            _decode = new Thread(Decode) { IsBackground = true, Name = "AVM decode " + _tuner };
            _decode.Start();
            return true;
        }

        public void StartInput()
        {
            _input = new Thread(Input) { IsBackground = true, Name = "AVM IQ " + _tuner };
            _input.Start();
        }

        public void Push(float[] samples, int count) => AvmNative.avm_rx_push(_rx, samples, (UIntPtr)(count * 2 * sizeof(float)));

        // dB the carrier's plateau stands over the noise floor in the spectrum, as the SDR library measures it with DVB; NaN: not yet
        public double CarrierSnr { get; private set; } = double.NaN;

        private const int SnrSize = 2048, SnrFrames = 64;
        private readonly double[] _snr_re = new double[SnrSize], _snr_im = new double[SnrSize], _snr_power = new double[SnrSize];
        private int _snr_filled, _snr_frames;
        private long _snr_at;

        // once a second the spectrum of a few frames of the IQ channel
        private void MeasureCarrier(float[] samples, int count)
        {
            for (int n = 0; n < count && _clock.ElapsedMilliseconds >= _snr_at; n++)
            {
                double window = 0.5 - 0.5 * Math.Cos(2 * Math.PI * _snr_filled / SnrSize);
                _snr_re[_snr_filled] = samples[2 * n] * window;
                _snr_im[_snr_filled] = samples[2 * n + 1] * window;
                if (++_snr_filled < SnrSize)
                    continue;

                _snr_filled = 0;
                AvmSearch.Fft(_snr_re, _snr_im);
                for (int k = 0; k < SnrSize; k++)
                    _snr_power[k] += _snr_re[k] * _snr_re[k] + _snr_im[k] * _snr_im[k];
                if (++_snr_frames < SnrFrames)
                    continue;

                // the signal is in the middle of the IQ channel, the noise is read beside it but inside the channel's filter
                double rate = AvmModes.TapRate(Width), bin = rate / SnrSize, width = Width * 1000.0;
                var inside = new System.Collections.Generic.List<double>();
                var beside = new System.Collections.Generic.List<double>();
                for (int k = 0; k < SnrSize; k++)
                {
                    double frequency = (k < SnrSize / 2 ? k : k - SnrSize) * bin;
                    if (Math.Abs(frequency - CarrierOffsetHz) < 0.3 * width)
                        inside.Add(_snr_power[k]);
                    else if (Math.Abs(frequency) > 0.75 * width && Math.Abs(frequency) < 0.4 * rate)
                        beside.Add(_snr_power[k]);
                }
                inside.Sort();
                beside.Sort();
                if (inside.Count > 0 && beside.Count > 0 && beside[beside.Count / 4] > 0)
                {
                    CarrierSnr = 10 * Math.Log10(inside[inside.Count / 2] / beside[beside.Count / 4]);
                    Log.Debug("AVM tuner " + (_tuner + 1) + " carrier SNR " + CarrierSnr.ToString("N1") + " dB: signal "
                              + (10 * Math.Log10(inside[inside.Count / 2])).ToString("N1") + ", noise beside "
                              + (10 * Math.Log10(beside[beside.Count / 4])).ToString("N1") + " (highest beside "
                              + (10 * Math.Log10(beside[beside.Count - 1])).ToString("N1") + ")");
                }

                Array.Clear(_snr_power, 0, SnrSize);
                _snr_frames = 0;
                _snr_at = _clock.ElapsedMilliseconds + 1000;
            }
        }

        private void Input()
        {
            var samples = new float[2 * 16384];
            while (!_stop)
            {
                int count = OtSdrNative.ots_read_iq(_receiver, _tuner, samples, samples.Length / 2, 100);
                if (count < 0)
                    Thread.Sleep(50);
                else if (count > 0)
                {
                    Push(samples, count);
                    MeasureCarrier(samples, count);
                }
            }
        }

        // on a thread of AVM: only take the block
        private void OnData(IntPtr user, IntPtr data, UIntPtr bytes)
        {
            try
            {
                // AVM hands the stream on in pieces of any size: put the blocks together again
                int size = (int)bytes;
                for (int offset = 0; offset < size && !_stop;)
                {
                    int part = Math.Min(size - offset, _block_size - _block_filled);
                    Marshal.Copy(data + offset, _block, _block_filled, part);
                    offset += part;
                    _block_filled += part;
                    if (_block_filled < _block_size)
                        break;

                    Interlocked.Exchange(ref _last_block_ms, _clock.ElapsedMilliseconds);
                    Interlocked.Increment(ref _blocks_ok);
                    CountSecond();
                    _blocks.TryAdd(_block);
                    _block = new byte[_block_size];
                    _block_filled = 0;
                }
            }
            catch (Exception ex)
            {
                Log.Warning("AVM: " + ex.Message);
            }
        }

        private void OnLine(IntPtr user, IntPtr line)
        {
            string text = Marshal.PtrToStringAnsi(line) ?? "";
            if (text.StartsWith("[spectrum]") || text.StartsWith("[waterfall]"))
                return;
            if (text.StartsWith("[constellation] "))
            {
                Interlocked.Exchange(ref _points, AvmConstellation.Parse(text.Substring(16)));
                return;
            }

            // "Fragment seq=3: OK  CFO=+12.0Hz  BER=0.0000  EVM=4.1% ...", "CRC MISMATCH" instead of OK for a bad block
            if (text.StartsWith("Fragment seq") && text.Contains("CRC MISMATCH") && Locked)
                Interlocked.Increment(ref _blocks_bad);
            Match changed = Regex.Match(text, @"^Auto modulation: now (\w+)");
            if (changed.Success)
            {
                Modulation = changed.Groups[1].Value.ToUpperInvariant();
                LinkBitRate = AvmNative.avm_link_bitrate(Mode, Width, changed.Groups[1].Value.ToLowerInvariant(), "ldpc", _block_size, 0);
            }
            Match ber = Regex.Match(text, @"OK\s.*BER=([\d.]+)");
            if (ber.Success)
                Ber = double.Parse(ber.Groups[1].Value, CultureInfo.InvariantCulture);
            Match match = Regex.Match(text, @"OK\s+CFO=([+-]?[\d.]+)Hz.*EVM=([\d.]+)%");
            if (match.Success)
            {
                CarrierOffsetHz = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                double evm = double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                if (evm > 0)
                    Mer = -20 * Math.Log10(evm / 100);
            }
            if (!text.StartsWith("Fragment: FAILED"))
                Log.Debug("AVM tuner " + (_tuner + 1) + ": " + text);
        }

        private void Decode()
        {
            try
            {
                while (!_stop)
                {
                    if (!_blocks.TryTake(out byte[] block, 100))
                        continue;

                    // the player gets the stream from its start on
                    if (!_playing())
                    {
                        _writer?.Dispose();
                        _writer = null;
                    }

                    int events = AvmNative.df_push(_deframer, block, block.Length, _clock.Elapsed.TotalSeconds);
                    for (int i = 0; i < events; i++)
                    {
                        var data = new byte[AvmNative.df_event_len(_deframer, i)];
                        if (data.Length > 0)
                            AvmNative.df_event_data(_deframer, i, data);
                        Event(AvmNative.df_event_type(_deframer, i), data);
                    }
                    _writer?.Fill();
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "AVM: decoding stopped");
            }
        }

        private void Event(int type, byte[] data)
        {
            switch (type)
            {
                case AvmNative.EvStationId:
                    Station = Encoding.ASCII.GetString(data).Trim('\0', ' ');
                    break;
                case AvmNative.EvAudioConfig:
                    _codec2 = data.Length > 0 && data[0] == 1;
                    AudioCodec = _codec2 ? "Codec2" : "Opus";
                    break;
                case AvmNative.EvMessage:
                    if (data.Length > 4)
                        Message = Encoding.UTF8.GetString(data, 4, data.Length - 4).Trim('\0', ' ');
                    break;
                case AvmNative.EvAudioPacket:
                    Writer()?.Sound(data, _codec2);
                    break;
                case AvmNative.EvVideoConfig:
                    VideoConfig(data);
                    break;
                case AvmNative.EvVideoPacket:
                    if (_wavelet != IntPtr.Zero && AvmNative.wvt_decode(_wavelet, data, data.Length, _y, _u, _v) == 0)
                        Writer()?.Picture(_y, _u, _v, _fps);
                    break;
            }
        }

        private void VideoConfig(byte[] data)
        {
            if (data.Length < 6)
                return;

            int width = (data[0] << 8) | data[1];
            int height = (data[2] << 8) | data[3];
            _fps = Math.Max(0.5, ((data[4] << 8) | data[5]) / 1000.0);
            if (width == _picture_width && height == _picture_height)
                return;

            if (_wavelet != IntPtr.Zero)
                AvmNative.wvt_free(_wavelet);
            _wavelet = AvmNative.wvt_create_auto(width, height, 64, 0.996, 60, 1, 1, -1);   // as AVM's own player
            if (_wavelet == IntPtr.Zero)
                return;

            _picture_width = width;
            _picture_height = height;
            VideoSize = width + " x " + height;
            _y = new byte[width * height];
            _u = new byte[width * height / 4];
            _v = new byte[width * height / 4];
            Log.Information("AVM tuner " + (_tuner + 1) + ": picture " + width + "x" + height + ", " + _fps + " frames/s");

            // the stream starts again with the new size
            if (_writer != null && (_writer.Width != width || _writer.Height != height))
            {
                _writer.Dispose();
                _writer = null;
            }
        }

        private AvmTsWriter Writer()
        {
            if (!_playing())
                return _writer;

            // the picture says its size every 2 s, and the callsign comes on its own: wait for both a little, else the stream
            // would start twice or without its name
            if (_waiting_since == 0)
                _waiting_since = _clock.ElapsedMilliseconds;

            if (_writer == null && (_picture_width > 0 && Station.Length > 0 || _clock.ElapsedMilliseconds - _waiting_since > PictureWaitMs))
            {
                // sound only: a small black picture
                int width = _picture_width > 0 ? _picture_width : 256;
                int height = _picture_height > 0 ? _picture_height : 144;
                _writer = new AvmTsWriter(width, height, _fps, Station, _output);
            }
            return _writer;
        }

        public void Dispose()
        {
            _stop = true;
            _input?.Join(2000);
            if (_rx != IntPtr.Zero)
                AvmNative.avm_rx_destroy(_rx);     // stops AVM's threads: no more callbacks
            _decode?.Join(2000);
            _writer?.Dispose();
            if (_wavelet != IntPtr.Zero)
                AvmNative.wvt_free(_wavelet);
            if (_deframer != IntPtr.Zero)
                AvmNative.df_free(_deframer);
            _rx = _wavelet = _deframer = IntPtr.Zero;
            _writer = null;
        }
    }
}
