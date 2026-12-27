using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Flyleaf.FFmpeg;
using Serilog;
using static Flyleaf.FFmpeg.Raw;

namespace opentuner.Transport
{
    // LipSync measurement (#480): decodes the TS a second time and looks for the LipSync test signal of OpenTransmitter. Every
    // 2 s it has a flash (top half white) and a beep at the same instant, both count 0..7 (three fields below, pitch of the
    // beep 1000 Hz + 200 Hz per step). The offset is the time stamp of the beep minus that of the flash.
    internal sealed unsafe class LipSyncMeter : IDisposable
    {
        private const int Steps = 8;
        private const double FirstPitch = 1000, PitchStep = 200;
        private const double PairSeconds = 8;       // the counter repeats after 16 s
        private const int Kept = 10;                // pairs the reading is taken from
        private const int MinPairs = 3;             // a normal programme can make a pair by chance, but not several that agree
        private const double AgreeMs = 100;
        private const long SignalMs = 8000;         // no pair for that long: no test signal
        private const int QueueSize = 4 * 1024 * 1024;

        private readonly CircularBuffer _queue = new CircularBuffer(QueueSize);
        private readonly Av1StreamAdapter _adapter;
        private readonly Thread _thread;
        private readonly string _name;
        private volatile bool _stop, _finished;

        // results, read by the UI thread
        private readonly object _lock = new object();
        private readonly Queue<double> _offsets = new Queue<double>();
        private long _last_pair_ms;

        // picture
        private readonly List<(double time, int step)> _flashes = new List<(double, int)>();
        private bool _lit = true;

        // sound
        private readonly List<(double time, int step)> _beeps = new List<(double, int)>();
        private readonly List<float> _samples = new List<float>();
        private double _samples_time;               // time stamp of _samples[0]
        private int _rate;
        private readonly List<(double time, double amplitude, double purity)> _run = new List<(double, double, double)>();
        private int _run_step = -1;

        public long Created { get; } = Environment.TickCount64;
        public bool Finished => _finished;
        public long LastPairMs { get { lock (_lock) return _last_pair_ms; } }

        public LipSyncMeter(string name)
        {
            _name = name;
            _adapter = new Av1StreamAdapter(_queue);
            _thread = new Thread(Work) { IsBackground = true, Name = "LipSync " + name, Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }

        // one TS packet, from the TS parser thread; dropped while the decoder is behind (Enqueue must not meet a full buffer)
        public void Push(byte[] packet)
        {
            if (!_stop && _queue.Count + packet.Length <= QueueSize)
                _queue.Enqueue(packet);
        }

        public void Dispose()
        {
            _stop = true;
        }

        // the offsets of the last pairs in ms, sorted; positive = the sound is late. Empty without the test signal: fewer than
        // MinPairs, or less than half of the pairs near their median.
        public double[] Offsets()
        {
            lock (_lock)
            {
                if (_offsets.Count == 0 || Environment.TickCount64 - _last_pair_ms > SignalMs)
                    return Array.Empty<double>();
                var sorted = _offsets.OrderBy(x => x).ToArray();
                var near = sorted.Where(x => Math.Abs(x - sorted[sorted.Length / 2]) <= AgreeMs).ToArray();
                return near.Length >= MinPairs && near.Length * 2 > sorted.Length ? near : Array.Empty<double>();
            }
        }

        // called by FFmpeg: an exception must not leave it, that would end the program
        private int Read(void* opaque, byte* buffer, int size)
        {
            try
            {
                return Fill(buffer, size);
            }
            catch (Exception ex)
            {
                Log.Warning(_name + ": LipSync measurement failed: " + ex.Message);
                return AVERROR_EOF;
            }
        }

        private int Fill(byte* buffer, int size)
        {
            var data = new byte[size];
            while (!_stop)
            {
                int n = _adapter.Read(data, 0, size, () => _stop);
                if (n < 0)      // no AV1: the transport stream as it is
                {
                    n = Math.Min(size, _queue.Count);
                    for (int i = 0; i < n; i++)
                        data[i] = _queue.Dequeue();
                }
                if (n > 0)
                {
                    Marshal.Copy(data, 0, (IntPtr)buffer, n);
                    return n;
                }
                Thread.Sleep(10);
            }
            return AVERROR_EOF;
        }

        private void Work()
        {
            AVFormatContext* format = null;
            AVIOContext* io = null;
            AVCodecContext* video = null, audio = null;
            AVPacket* packet = null;
            AVFrame* frame = null;
            avio_alloc_context_read_packet read = Read;
            try
            {
                const int BufferSize = 32 * 1024;
                io = avio_alloc_context((byte*)av_malloc(BufferSize), BufferSize, 0, null, read, null, null);
                format = avformat_alloc_context();
                format->pb = io;
                format->probesize = 2 * 1024 * 1024;
                format->max_analyze_duration = 3 * 1000000;
                if (avformat_open_input(&format, (byte*)null, null, null) < 0 || avformat_find_stream_info(format, null) < 0)
                    return;

                AVCodec* codec = null;
                int video_index = av_find_best_stream(format, AVMediaType.Video, -1, -1, &codec, 0);
                if (video_index >= 0)
                    video = Open(codec, format->streams[video_index]);
                int audio_index = av_find_best_stream(format, AVMediaType.Audio, -1, -1, &codec, 0);
                if (audio_index >= 0)
                    audio = Open(codec, format->streams[audio_index]);
                if (video == null || audio == null)
                {
                    Log.Information(_name + ": LipSync, no video or no audio that can be decoded");
                    return;
                }

                packet = av_packet_alloc();
                frame = av_frame_alloc();
                while (!_stop && av_read_frame(format, packet) >= 0)
                {
                    AVCodecContext* decoder = packet->stream_index == video_index ? video : packet->stream_index == audio_index ? audio : null;
                    if (decoder != null && avcodec_send_packet(decoder, packet) >= 0)
                    {
                        AVRational time_base = format->streams[packet->stream_index]->time_base;
                        while (!_stop && avcodec_receive_frame(decoder, frame) >= 0)
                        {
                            if (frame->best_effort_timestamp == long.MinValue)     // AV_NOPTS_VALUE
                                continue;
                            double time = frame->best_effort_timestamp * (double)time_base.Num / time_base.Den;
                            if (decoder == video)
                                Picture(frame, time);
                            else
                                Sound(frame, time);
                        }
                    }
                    av_packet_unref(packet);
                }
            }
            catch (Exception ex)
            {
                Log.Warning(_name + ": LipSync measurement failed: " + ex.Message);
            }
            finally
            {
                if (packet != null) av_packet_free(&packet);
                if (frame != null) av_frame_free(&frame);
                if (video != null) avcodec_free_context(&video);
                if (audio != null) avcodec_free_context(&audio);
                if (format != null) avformat_close_input(&format);
                if (io != null)
                {
                    av_freep(&io->buffer);
                    avio_context_free(&io);
                }
                GC.KeepAlive(read);
                _finished = true;
            }
        }

        private static AVCodecContext* Open(AVCodec* codec, AVStream* stream)
        {
            if (codec == null)
                return null;
            AVCodecContext* context = avcodec_alloc_context3(codec);
            if (avcodec_parameters_to_context(context, stream->codecpar) < 0 || avcodec_open2(context, codec, null) < 0)
            {
                avcodec_free_context(&context);
                return null;
            }
            return context;
        }

        // mean brightness (0..255) of a part of the picture, given as fractions of its size
        private static double Brightness(AVFrame* frame, bool deep, double x0, double x1, double y0, double y1)
        {
            const int Points = 12;
            long sum = 0;
            byte* luma = (byte*)frame->data[0];
            for (int row = 0; row < Points; row++)
            {
                byte* line = luma + (long)(int)((y0 + (y1 - y0) * (row + 0.5) / Points) * frame->height) * frame->linesize[0];
                for (int column = 0; column < Points; column++)
                {
                    int x = (int)((x0 + (x1 - x0) * (column + 0.5) / Points) * frame->width);
                    sum += deep ? ((ushort*)line)[x] >> 2 : line[x];
                }
            }
            return sum / (double)(Points * Points);
        }

        private void Picture(AVFrame* frame, double time)
        {
            bool deep = ((AVPixelFormat)frame->format).ToString().Contains("10");     // 10 bit: two bytes per sample
            // a flash: the top half white, the strip between the counter fields and the running time stays black
            bool lit = Brightness(frame, deep, 0, 1, 0, 0.4) > 128 && Brightness(frame, deep, 0, 1, 0.865, 0.885) < 80;
            if (lit && !_lit)
            {
                int step = 0;
                if (Brightness(frame, deep, 0.21, 0.29, 0.78, 0.84) > 128) step += 4;
                if (Brightness(frame, deep, 0.46, 0.54, 0.78, 0.84) > 128) step += 2;
                if (Brightness(frame, deep, 0.71, 0.79, 0.78, 0.84) > 128) step += 1;
                Match(time, step, _flashes, _beeps, flash: true);
            }
            _lit = lit;
        }

        // the first channel of a frame as float
        private static float Sample(AVFrame* frame, AVSampleFormat format, int i)
        {
            byte* data = (byte*)frame->data[0];
            int channels = frame->ch_layout.nb_channels;
            switch (format)
            {
                case AVSampleFormat.Fltp: return ((float*)data)[i];
                case AVSampleFormat.Flt: return ((float*)data)[i * channels];
                case AVSampleFormat.S16p: return ((short*)data)[i] / 32768f;
                case AVSampleFormat.S16: return ((short*)data)[i * channels] / 32768f;
                case AVSampleFormat.S32p: return ((int*)data)[i] / 2147483648f;
                case AVSampleFormat.S32: return ((int*)data)[i * channels] / 2147483648f;
                default: return 0;
            }
        }

        private void Sound(AVFrame* frame, double time)
        {
            // a new start after a gap or another sample rate
            if (frame->sample_rate != _rate || Math.Abs(time - (_samples_time + _samples.Count / (double)Math.Max(1, _rate))) > 0.1)
            {
                _rate = frame->sample_rate;
                _samples.Clear();
                _samples_time = time;
                _run.Clear();
            }

            var format = (AVSampleFormat)frame->format;
            for (int i = 0; i < frame->nb_samples; i++)
                _samples.Add(Sample(frame, format, i));

            int size = _rate / 50, hop = _rate / 200;       // 20 ms windows, 5 ms apart
            if (hop <= 0)
                return;
            int at = 0;
            for (; at + size <= _samples.Count; at += hop)
                Window(at, size, _samples_time + (at + size / 2) / (double)_rate);
            _samples.RemoveRange(0, at);
            _samples_time += at / (double)_rate;
        }

        // Goertzel: which of the eight pitches is in this window, how loud and how pure
        private void Window(int start, int size, double time)
        {
            double energy = 0, best_power = 0;
            int best = 0;
            for (int i = start; i < start + size; i++)
                energy += _samples[i] * _samples[i];

            for (int step = 0; step < Steps; step++)
            {
                double c = 2 * Math.Cos(2 * Math.PI * (FirstPitch + PitchStep * step) / _rate), s1 = 0, s2 = 0;
                for (int i = start; i < start + size; i++)
                {
                    double s0 = _samples[i] + c * s1 - s2;
                    s2 = s1;
                    s1 = s0;
                }
                double power = (s1 * s1 + s2 * s2 - c * s1 * s2) / (size / 2.0 * (size / 2.0));     // amplitude squared
                if (power > best_power)
                {
                    best_power = power;
                    best = step;
                }
            }

            double amplitude = Math.Sqrt(best_power);
            double purity = energy > 0 ? best_power / (2 * energy / size) : 0;
            bool tone = amplitude > 0.01 && purity > 0.25;

            if (_run.Count > 0 && (!tone || best != _run_step || _run.Count >= 60))
                EndRun();
            if (tone)
            {
                _run_step = best;
                _run.Add((time, amplitude, purity));
            }
        }

        // a beep: at least 50 ms of a pure tone; it starts where half of its amplitude is reached
        private void EndRun()
        {
            var pure = _run.Where(w => w.purity > 0.4).Select(w => w.amplitude).OrderBy(a => a).ToList();
            if (pure.Count >= 10)
            {
                double half = pure[pure.Count / 2] / 2;
                double onset = _run.First(w => w.amplitude >= half).time;
                if (_beeps.Count == 0 || Math.Abs(onset - _beeps[_beeps.Count - 1].time) > 1)
                    Match(onset, _run_step, _beeps, _flashes, flash: false);
            }
            _run.Clear();
        }

        // pairs a flash or a beep with its counterpart of the same count; what finds none waits for it
        private void Match(double time, int step, List<(double time, int step)> own, List<(double time, int step)> others, bool flash)
        {
            others.RemoveAll(o => Math.Abs(time - o.time) > 2 * PairSeconds);
            own.RemoveAll(o => Math.Abs(time - o.time) > 2 * PairSeconds);

            int found = -1;
            for (int i = 0; i < others.Count; i++)
                if (others[i].step == step && Math.Abs(others[i].time - time) < PairSeconds
                    && (found < 0 || Math.Abs(others[i].time - time) < Math.Abs(others[found].time - time)))
                    found = i;

            if (found < 0)
            {
                own.Add((time, step));
                return;
            }

            double offset = (flash ? others[found].time - time : time - others[found].time) * 1000;
            others.RemoveAt(found);
            lock (_lock)
            {
                if (Environment.TickCount64 - _last_pair_ms > SignalMs)
                    _offsets.Clear();
                _offsets.Enqueue(offset);
                while (_offsets.Count > Kept)
                    _offsets.Dequeue();
                _last_pair_ms = Environment.TickCount64;
            }
        }
    }
}
