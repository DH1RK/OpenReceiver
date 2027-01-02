// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 DH1RK
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Flyleaf.FFmpeg;
using Serilog;
using static Flyleaf.FFmpeg.Raw;

namespace opentuner.MediaSources.WbSdr.Avm
{
    // Picture and sound of AVM as a transport stream (H.264 and AAC), so that the players, the recorder and the UDP stream take
    // it like any other signal (#556). Both streams are always there: a still picture or silence fills what the sender leaves out.
    // Used by one thread only.
    internal sealed unsafe class AvmTsWriter : IDisposable
    {
        private const int AudioRate = 48000;
        private const double MaxLagSeconds = 1.5;       // a stream this far behind the other one is filled up
        private const double ResyncSeconds = 4;         // both this far behind the clock: signal gap, the time jumps

        private readonly Action<byte[]> _output;
        // one clock for all writers: a new one (new picture size) goes on in time, the player would stop at a jump back
        private static readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly avio_alloc_context_write_packet _write;

        private AVFormatContext* _format;
        private AVIOContext* _io;
        private AVCodecContext* _video, _audio, _opus, _codec2;
        private AVStream* _video_stream, _audio_stream;
        private AVPacket* _packet;
        private AVFrame* _picture, _sound, _decoded;

        private double _video_time, _audio_time;        // seconds, the end of what is written
        private readonly float[] _pending = new float[8192];    // sound not yet a whole AAC frame
        private int _pending_count;
        private byte[] _y, _u, _v;
        private bool _first_picture = true;

        public int Width { get; private set; }
        public int Height { get; private set; }

        // width and height: of the pictures that will come; until the first one a black picture stands in
        public AvmTsWriter(int width, int height, double fps, string station, Action<byte[]> output)
        {
            _output = output;
            _write = Write;
            Width = width;
            Height = height;

            _y = new byte[width * height];
            _u = new byte[width * height / 4];
            _v = new byte[width * height / 4];
            Array.Fill(_u, (byte)128);
            Array.Fill(_v, (byte)128);

            AVFormatContext* format = null;
            fixed (byte* name = "mpegts\0"u8)
                Check(avformat_alloc_output_context2(&format, null, name, null), "mpegts");
            _format = format;

            const int BufferSize = 188 * 64;
            _io = avio_alloc_context((byte*)av_malloc(BufferSize), BufferSize, 1, null, null, _write, null);
            _format->pb = _io;

            _video = OpenEncoder("libx264", out _video_stream, context =>
            {
                context->width = width;
                context->height = height;
                context->pix_fmt = AVPixelFormat.YUV420P;
                context->time_base = new AVRational { Num = 1, Den = 90000 };
                context->framerate = new AVRational { Num = (int)Math.Round(Math.Max(1, fps)), Den = 1 };
                context->gop_size = (int)Math.Max(2, Math.Round(fps * 2));
                context->max_b_frames = 0;
                av_opt_set(context->priv_data, "preset", "veryfast", 0);
                av_opt_set(context->priv_data, "tune", "zerolatency", 0);
                av_opt_set(context->priv_data, "crf", "18", 0);
            });

            _audio = OpenEncoder("aac", out _audio_stream, context =>
            {
                context->sample_fmt = AVSampleFormat.Fltp;
                context->sample_rate = AudioRate;
                context->time_base = new AVRational { Num = 1, Den = AudioRate };
                context->bit_rate = 64000;
                av_channel_layout_default(&context->ch_layout, 1);
            });

            // the names of the service table: the callsign instead of FFmpeg's "Service01"
            fixed (byte* key = "service_name\0"u8, value = System.Text.Encoding.UTF8.GetBytes((string.IsNullOrEmpty(station) ? "AVM" : station) + "\0"))
                av_dict_set(&_format->metadata, key, value, 0);
            fixed (byte* key = "service_provider\0"u8, value = "AVM\0"u8)
                av_dict_set(&_format->metadata, key, value, 0);
            Check(avformat_write_header(_format, null), "TS header");

            _packet = av_packet_alloc();
            _decoded = av_frame_alloc();

            _picture = av_frame_alloc();
            _picture->width = width;
            _picture->height = height;
            _picture->format = (int)AVPixelFormat.YUV420P;
            Check(av_frame_get_buffer(_picture, 0), "picture");

            _sound = av_frame_alloc();
            _sound->nb_samples = _audio->frame_size;
            _sound->format = (int)AVSampleFormat.Fltp;
            _sound->sample_rate = AudioRate;
            av_channel_layout_default(&_sound->ch_layout, 1);
            Check(av_frame_get_buffer(_sound, 0), "sound");

            _video_time = _audio_time = _clock.Elapsed.TotalSeconds;
        }

        private delegate void Setup(AVCodecContext* context);

        private AVCodecContext* OpenEncoder(string name, out AVStream* stream, Setup setup)
        {
            AVCodec* codec = avcodec_find_encoder_by_name(name);
            if (codec == null)
                throw new InvalidOperationException("FFmpeg has no encoder " + name);

            AVCodecContext* context = avcodec_alloc_context3(codec);
            setup(context);
            Check(avcodec_open2(context, codec, null), name);

            stream = avformat_new_stream(_format, null);
            stream->time_base = context->time_base;
            Check(avcodec_parameters_from_context(stream->codecpar, context), name);
            return context;
        }

        private static void Check(int result, string what)
        {
            if (result < 0)
                throw new InvalidOperationException("FFmpeg failed (" + result + "): " + what);
        }

        // called by FFmpeg: an exception must not leave it
        private int Write(void* opaque, byte* buffer, int size)
        {
            try
            {
                var data = new byte[size];
                Marshal.Copy((IntPtr)buffer, data, 0, size);
                _output(data);
            }
            catch (Exception ex)
            {
                Log.Warning("AVM: TS output failed: " + ex.Message);
            }
            return size;
        }

        // a decoded picture of the sender
        public void Picture(byte[] y, byte[] u, byte[] v, double fps)
        {
            Buffer.BlockCopy(y, 0, _y, 0, _y.Length);
            Buffer.BlockCopy(u, 0, _u, 0, _u.Length);
            Buffer.BlockCopy(v, 0, _v, 0, _v.Length);
            Resync();
            WritePicture(1.0 / Math.Max(1, fps));
        }

        // an audio packet of the sender; codec2: Codec2 3200, else Opus
        public void Sound(byte[] data, bool codec2)
        {
            AVCodecContext* decoder = codec2 ? _codec2 : _opus;
            if (decoder == null)
            {
                decoder = OpenDecoder(codec2);
                if (codec2) _codec2 = decoder; else _opus = decoder;
            }

            // a Codec2 packet can hold several frames of 8 bytes
            int step = codec2 ? 8 : data.Length;
            for (int offset = 0; step > 0 && offset + step <= data.Length; offset += step)
            {
                Check(av_new_packet(_packet, step), "audio packet");
                Marshal.Copy(data, offset, (IntPtr)_packet->data, step);
                int sent = avcodec_send_packet(decoder, _packet);
                av_packet_unref(_packet);
                if (sent < 0)
                    continue;

                while (avcodec_receive_frame(decoder, _decoded) >= 0)
                {
                    Resync();
                    AddSamples(_decoded);
                }
            }
        }

        private static AVCodecContext* OpenDecoder(bool codec2)
        {
            AVCodec* codec = avcodec_find_decoder(codec2 ? AVCodecID.Codec2 : AVCodecID.Opus);
            if (codec == null)
                throw new InvalidOperationException("FFmpeg has no decoder for " + (codec2 ? "Codec2" : "Opus"));

            AVCodecContext* context = avcodec_alloc_context3(codec);
            context->sample_rate = codec2 ? 8000 : AudioRate;
            av_channel_layout_default(&context->ch_layout, 1);
            if (codec2)
            {
                // version 0.8, mode 0 (3200 bit/s), no flags
                context->extradata = (byte*)av_mallocz(4 + AV_INPUT_BUFFER_PADDING_SIZE);
                context->extradata[1] = 8;
                context->extradata_size = 4;
            }
            Check(avcodec_open2(context, codec, null), codec2 ? "Codec2" : "Opus");
            return context;
        }

        private void AddSamples(AVFrame* frame)
        {
            int factor = AudioRate / Math.Max(1, frame->sample_rate);
            var format = (AVSampleFormat)frame->format;
            byte* data = (byte*)frame->data[0];
            float previous = _previous;

            for (int n = 0; n < frame->nb_samples; n++)
            {
                float sample = format == AVSampleFormat.S16 || format == AVSampleFormat.S16p ? ((short*)data)[n] / 32768f : ((float*)data)[n];
                for (int k = 1; k <= factor; k++)   // 8 kHz to 48 kHz: straight lines between the samples
                    AddSample(previous + (sample - previous) * k / factor);
                previous = sample;
            }
            _previous = previous;
        }

        private float _previous;

        private void AddSample(float sample)
        {
            _pending[_pending_count++] = sample;
            if (_pending_count < _sound->nb_samples)
                return;

            Check(av_frame_make_writable(_sound), "sound");
            float* target = (float*)_sound->data[0];
            for (int i = 0; i < _pending_count; i++)
                target[i] = _pending[i];
            _sound->pts = (long)Math.Round(_audio_time * AudioRate);
            _audio_time += _pending_count / (double)AudioRate;
            _pending_count = 0;
            Encode(_audio, _audio_stream, _sound);
        }

        private void WritePicture(double duration)
        {
            Check(av_frame_make_writable(_picture), "picture");
            Plane(_y, (byte*)_picture->data[0], _picture->linesize[0], Width, Height);
            Plane(_u, (byte*)_picture->data[1], _picture->linesize[1], Width / 2, Height / 2);
            Plane(_v, (byte*)_picture->data[2], _picture->linesize[2], Width / 2, Height / 2);
            _picture->pts = (long)Math.Round(_video_time * 90000);
            _picture->pict_type = _first_picture ? AVPictureType.I : AVPictureType.None;
            _first_picture = false;
            _video_time += duration;
            Encode(_video, _video_stream, _picture);
        }

        private static void Plane(byte[] source, byte* target, int stride, int width, int height)
        {
            for (int row = 0; row < height; row++)
                Marshal.Copy(source, row * width, (IntPtr)(target + row * stride), width);
        }

        private void Encode(AVCodecContext* encoder, AVStream* stream, AVFrame* frame)
        {
            Check(avcodec_send_frame(encoder, frame), "encode");
            while (avcodec_receive_packet(encoder, _packet) >= 0)
            {
                _packet->stream_index = stream->index;
                av_packet_rescale_ts(_packet, encoder->time_base, stream->time_base);
                av_write_frame(_format, _packet);
                av_packet_unref(_packet);
            }
            avio_flush(_io);
        }

        // after a gap in the signal both streams continue at the time of the clock
        private void Resync()
        {
            double now = _clock.Elapsed.TotalSeconds;
            if (now - Math.Max(_video_time, _audio_time) > ResyncSeconds)
                _video_time = _audio_time = now - 0.5;
        }

        // called after each block: the stream that has nothing is filled up to the other one
        public void Fill()
        {
            while (_video_time < _audio_time - MaxLagSeconds)
                WritePicture(0.5);
            while (_audio_time < _video_time - MaxLagSeconds)
            {
                for (int i = 0; i < _sound->nb_samples; i++)
                    AddSample(0);
            }
        }

        public void Dispose()
        {
            AVCodecContext* video = _video, audio = _audio, opus = _opus, codec2 = _codec2;
            AVPacket* packet = _packet;
            AVFrame* picture = _picture, sound = _sound, decoded = _decoded;

            if (video != null) avcodec_free_context(&video);
            if (audio != null) avcodec_free_context(&audio);
            if (opus != null) avcodec_free_context(&opus);
            if (codec2 != null) avcodec_free_context(&codec2);
            if (packet != null) av_packet_free(&packet);
            if (picture != null) av_frame_free(&picture);
            if (sound != null) av_frame_free(&sound);
            if (decoded != null) av_frame_free(&decoded);
            if (_format != null) avformat_free_context(_format);
            if (_io != null)
            {
                AVIOContext* io = _io;
                av_freep(&io->buffer);
                avio_context_free(&io);
            }
            _video = _audio = _opus = _codec2 = null;
            _packet = null;
            _picture = _sound = _decoded = null;
            _format = null;
            _io = null;
        }
    }
}
