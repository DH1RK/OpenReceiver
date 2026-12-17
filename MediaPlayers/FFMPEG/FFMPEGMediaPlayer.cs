using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FlyleafLib;
using FlyleafLib.Controls.WinForms;
using FlyleafLib.MediaPlayer;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Serilog;
using LibVLCSharp.Shared;

namespace opentuner.MediaPlayers.FFMPEG
{
   
    public class FFMPEGMediaPlayer : OTMediaPlayer
    {
        private int player_volume = 0;

        public override event EventHandler<MediaStatus> onVideoOut;

        public Player player { get; set; }
        public Config config { get; set; }

        FlyleafHost media_player;

        MediaStream media_stream;

        CircularBuffer ts_data_queue;

        int _id = 0;

        // latency: 0 = Normal (as before), 1 = Low, 2 = Custom (like Low, with the buffer min_buffer_s), see #128
        public FFMPEGMediaPlayer( FlyleafHost MediaPlayer, int latency = 0, double min_buffer_s = 0.3 )
        {
            media_player = MediaPlayer;

            config = new Config();
            config.Video.BackColor = System.Windows.Media.Colors.Black;
            config.Demuxer.AllowTimeouts = false;
            // teletext or other subtitles of a station must not appear over the picture on their own (#342)
            config.Subtitles.Enabled = false;
            
            config.Player.MinBufferDuration = TimeSpan.FromSeconds(1.5).Ticks;
            config.Decoder.MaxAudioFrames = 40;
            // a weak or disturbed DATV signal loses TS packets: show the damaged pictures (with errors, like VLC and MPV
            // do) instead of dropping them, otherwise a stream such as the QO-100 beacon with lost packets stays black
            config.Decoder.ShowCorrupted = true;
            //config.Decoder.VideoThreads = 2;
            config.Demuxer.BufferDuration = TimeSpan.FromSeconds(10).Ticks;
            //config.Player.ThreadPriority = ThreadPriority.Highest;
            //config.Demuxer.AllowFindStreamInfo = false;

            // Low and Custom: smaller buffer and frame queues for less delay, e.g. a full duplex QSO. A weak signal with lost
            // packets can stutter. probesize / analyzeduration only limit the analysis at the start (see below).
            if (latency >= 1)
            {
                double buffer_s = latency == 2 ? Math.Max(0.1, Math.Min(5.0, min_buffer_s)) : 0.3;
                config.Player.MinBufferDuration = TimeSpan.FromSeconds(buffer_s).Ticks;
                config.Demuxer.BufferDuration = TimeSpan.FromSeconds(2).Ticks;
                config.Demuxer.FormatOpt["probesize"] = (1 * (long)1024 * 1024).ToString();
                // 3 s is only the limit: FFmpeg ends the analysis as soon as every stream is known. 0.5 s was shorter than the gap to
                // the next VPS/SPS/PPS (key frame every 0.8 s at GOP 20, 25 fps), so a start in the middle of a GOP often ended with
                // audio but no video size (0 x 0)
                config.Demuxer.FormatOpt["analyzeduration"] = (3000 * (long)1000).ToString();
                config.Decoder.MaxAudioFrames = 7;
                config.Decoder.MaxVideoFrames = 3;
                Log.Information("FFMPEG latency " + (latency == 2 ? "Custom" : "Low") + ", buffer " + buffer_s.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture) + " s");
            }

            //config.Player.KeyBindings.Remove(KeyBindingAction.FullScreen);

            // the dB scale of the volume and the ALC (#357) are audio filters
            if (AudioCurve.DbScale || AudioAlc.On)
            {
                _chain_normaliser = AudioAlc.On && AudioAlc.UseNormaliser;
                _chain_built = true;
                _alc_applied = AudioAlc.Signature;
                config.Audio.Filters = BuildFilters(player_volume);
            }

            player = new Player(config);
            
            media_player.Player = player;
            player.OpenCompleted += Player_OpenCompleted;
            player.PlaybackStopped += Player_PlaybackStopped;

            
            //player.BufferingStarted += Player_BufferingStarted;
            //player.PropertyChanged += Player_PropertyChanged;

            media_player.Enabled = true;
        }

        private void Player_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            //Log.Information("FFMPEG : Player Property Changed: " + e.PropertyName);
        }

        private void Player_BufferingStarted(object sender, EventArgs e)
        {
            //Log.Information("FFMPEG : Buffering Started");
        }

        private void Player_PlaybackStopped(object sender, PlaybackStoppedArgs e)
        {
            MediaStream stream = media_stream;
            // our own Stop: the stream has its end mark already
            if (_stopped || stream == null || stream.end)
            {
                Log.Information("FFMPEG : Playback Stopped");
                return;
            }

            string reason = e.Success ? "end of the stream" : e.Error;
            Log.Warning("FFMPEG : tuner " + (_id + 1) + " ended the playback on its own: " + reason);
            Recover(stream, reason);
        }

        // The playback ended although the tuner still delivers (#410): play again, a few times at most, else nothing reads the
        // queue of the tuner any more and it only overflows.
        private const int MaxRestarts = 3;
        private const int StableSeconds = 60;       // after this long the playback counts as good again
        private int _restarts;
        private DateTime _started = DateTime.MinValue;
        private volatile string _fault = "";

        public override string Fault { get { return _fault; } }

        private void Recover(MediaStream stream, string reason)
        {
            Task.Delay(1000).ContinueWith(_ =>
            {
                if (media_player.IsDisposed || !media_player.IsHandleCreated)
                    return;

                media_player.BeginInvoke(new Action(() =>
                {
                    lock (_lifecycleLock)
                    {
                        // stopped or started again meanwhile
                        if (_stopped || stream.end || !ReferenceEquals(stream, media_stream) || player.IsPlaying)
                            return;

                        if ((DateTime.UtcNow - _started).TotalSeconds > StableSeconds)
                            _restarts = 0;

                        if (_restarts >= MaxRestarts)
                        {
                            _fault = "The FFMPEG player gave up after " + MaxRestarts + " restarts: " + reason
                                + "\nPress R over the video to try again, or use a tuner with another player.";
                            Log.Warning("FFMPEG : tuner " + (_id + 1) + " is not restarted any more: " + reason);
                            return;
                        }

                        _restarts++;
                        Log.Warning("FFMPEG : tuner " + (_id + 1) + " restarts the player (" + _restarts + " of " + MaxRestarts + ")");
                        PlayLocked();
                    }
                }));
            });
        }

        private void Player_OpenCompleted(object sender, OpenCompletedArgs e)
        {
            // A stopped open also ends with this event (a new Play follows quickly when the lock of a source flutters):
            // that is no video, the player must not report one
            if (!e.Success || media_stream == null || media_stream.end
                || (e.IOStream != null && !ReferenceEquals(e.IOStream, media_stream)))
            {
                // the open of the current stream failed
                MediaStream current = media_stream;
                if (!e.Success && !_stopped && current != null && !current.end && (e.IOStream == null || ReferenceEquals(e.IOStream, current)))
                {
                    Log.Warning("FFMPEG : tuner " + (_id + 1) + " could not open the stream: " + e.Error);
                    Recover(current, e.Error);
                    return;
                }

                Log.Information("FFMPEG : Open Completed of a stopped or old stream, ignored");
                return;
            }

            Log.Information("FFMPEG : Open Completed");

            SetVolume(player_volume);
            if (_balance != AudioBalance.Centre)
                ApplyBalance(true);

            MediaStatus media_status = ReadMediaStatus();
            Log.Information("FFMPEG : size at Open Completed " + media_status.VideoWidth + " x " + media_status.VideoHeight + ", video decoder \"" + media_status.VideoCodec + "\"");

            if (onVideoOut != null)
            {
                onVideoOut(this, media_status);
            }

            if (media_status.VideoWidth == 0 || media_status.VideoHeight == 0)
                ReportSizeWhenKnown(media_stream);
        }

        private MediaStatus ReadMediaStatus()
        {
            MediaStatus media_status = new MediaStatus();

            media_status.VideoCodec = player.Video.Codec;
            media_status.VideoWidth = Convert.ToUInt32(player.Video.Width);
            media_status.VideoHeight = Convert.ToUInt32(player.Video.Height);
            media_status.AudioCodec = player.Audio.Codec;
            media_status.AudioChannels = Convert.ToUInt32(player.Audio.Channels);
            media_status.AudioRate = Convert.ToUInt32(player.Audio.SampleRate);

            return media_status;
        }

        // The size of the picture is not known yet when the open is completed (0 x 0): ask again until it is there and
        // report once more. Stops when this stream is stopped or replaced (a service change plays a new one).
        private void ReportSizeWhenKnown(MediaStream stream)
        {
            Task.Run(() =>
            {
                try
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    while (watch.ElapsedMilliseconds < 15000)
                    {
                        Thread.Sleep(250);

                        if (stream == null || stream.end || !ReferenceEquals(stream, media_stream))
                            return;

                        MediaStatus media_status = ReadMediaStatus();
                        if (media_status.VideoWidth > 0 && media_status.VideoHeight > 0)
                        {
                            Log.Information("FFMPEG : size known after " + watch.ElapsedMilliseconds + " ms: " + media_status.VideoWidth + " x " + media_status.VideoHeight + ", video decoder \"" + media_status.VideoCodec + "\"");
                            onVideoOut?.Invoke(this, media_status);
                            return;
                        }
                    }

                    Log.Information("FFMPEG : size still unknown after 15 s");
                }
                catch (Exception ex)
                {
                    Log.Information("FFMPEG : size check ended: " + ex.Message);
                }
            });
        }

        public override void Initialize(CircularBuffer TSDataQueue)
        {
            Log.Information("FFMPEG: " + TSDataQueue.ToString());
           
            ts_data_queue = TSDataQueue;
            media_stream = new MediaStream(TSDataQueue);
            Log.Information("MediaStream: Open");
        }

        public override void Close()
        {
            // Release the stream first: MediaStream.Read waits for data until this is set, and the demuxer thread
            // that sits in it would keep player.Dispose() waiting when the carrier is gone (issue #34).
            if (media_stream != null)
                media_stream.end = true;

            _balance_timer?.Dispose();
            _balance_timer = null;

            if (player != null)
            {
                player.Dispose();
            }
            if (media_player != null)
            {
                media_player.Dispose();
            }
            if (media_stream != null)
            {
                media_stream.Dispose();
            }
        }

        // Play and Stop come from different threads (lock lost / locked again of a source, the user) and used to
        // overlap, a Stop takes 300 ms: one at a time. Every Play gets its own MediaStream and the old one stays "end"
        // for good, so a reader of the old stream that is still in Read cannot take data from the new one.
        private readonly object _lifecycleLock = new object();
        private bool _stopped = true;      // nothing to stop (Stop takes 300 ms, also when nothing is running)

        public override void Play()
        {
            lock (_lifecycleLock)
            {
                _restarts = 0;
                _fault = "";
                PlayLocked();
            }
        }

        private void PlayLocked()
        {
            Log.Information("FFMPEG: Playing");

            StopLocked();

            ts_data_queue.Clear();

            media_stream = new MediaStream(ts_data_queue);
            Log.Information("FFMPEG Play");
            _stopped = false;
            _started = DateTime.UtcNow;
            player.OpenAsync(media_stream);
            player.Play();
        }

        public override void Stop()
        {
            lock (_lifecycleLock)
            {
                Log.Information("FFMPEG Stop");
                _fault = "";
                StopLocked();
            }
        }

        private void StopLocked()
        {
            if (_stopped)
                return;

            _stopped = true;

            if (media_stream != null)
                media_stream.end = true;

            // also while the media is still being opened (IsPlaying is false then)
            player.Stop();
        }

        public override void SnapShot(string FileName)
        {
            player.TakeSnapshotToFile(FileName);
        }

        private const string VolumeFilterId = "otvol", NormaliserFilterId = "otnorm", LimiterFilterId = "otlim";

        private static string GainText(int volume) => AudioCurve.Gain(volume).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);

        // The chain is built once (a rebuild stops the decoder for a moment: the buffers run empty and the audio breaks) and stays;
        // switching the ALC or the scale off only changes the values: the limit 1.0 and a gain of 1 let everything through.
        // normaliser (only when it was needed), the volume, limiter
        private List<FlyleafLib.MediaFramework.MediaDecoder.Filter> BuildFilters(int volume)
        {
            var filters = new List<FlyleafLib.MediaFramework.MediaDecoder.Filter>();
            if (_chain_normaliser)
                filters.Add(new FlyleafLib.MediaFramework.MediaDecoder.Filter { Id = NormaliserFilterId, Name = "dynaudnorm", Args = AudioAlc.NormaliserArgs });
            filters.Add(new FlyleafLib.MediaFramework.MediaDecoder.Filter { Id = VolumeFilterId, Name = "volume", Args = "volume=" + GainText(volume) });
            filters.Add(new FlyleafLib.MediaFramework.MediaDecoder.Filter { Id = LimiterFilterId, Name = "alimiter", Args = AudioAlc.LimiterArgs });
            return filters;
        }

        private bool _chain_built;          // the filter chain exists in the player
        private bool _chain_normaliser;     // and has the normaliser in it
        private string _alc_applied = "";   // the ALC values the chain has now

        public override void SetVolume(int Volume)
        {
            player_volume = Volume;
            bool wanted = AudioCurve.DbScale || AudioAlc.On;
            if (!_chain_built && !wanted)
            {
                player.Audio.Volume = Volume;
                return;
            }

            try
            {
                bool need_normaliser = AudioAlc.On && AudioAlc.UseNormaliser;
                if (!_chain_built || (need_normaliser && !_chain_normaliser))
                {
                    _chain_normaliser = _chain_normaliser || need_normaliser;
                    config.Audio.Filters = BuildFilters(Volume);
                    config.Audio.ReloadFilters();
                    _chain_built = true;
                    _alc_applied = AudioAlc.Signature;
                    Log.Information("FFMPEG: audio filters built: " + (_chain_normaliser ? "normaliser (" + AudioAlc.NormaliserArgs + "), " : "") + "volume, limiter (" + AudioAlc.LimiterArgs + ")");
                }
                else if (_alc_applied != AudioAlc.Signature)
                {
                    // the values change while the chain runs (no break); when the filter does not take them the chain is built again
                    bool ok = config.Audio.UpdateFilter(LimiterFilterId, "limit", AudioAlc.LimiterLimit) == 0;
                    if (_chain_normaliser)
                        ok &= config.Audio.UpdateFilter(NormaliserFilterId, "m", AudioAlc.NormaliserGain) == 0
                            && config.Audio.UpdateFilter(NormaliserFilterId, "p", AudioAlc.NormaliserPeak) == 0;
                    if (!ok)
                    {
                        config.Audio.Filters = BuildFilters(Volume);
                        config.Audio.ReloadFilters();
                        Log.Information("FFMPEG: audio filters rebuilt (the values could not be changed while running)");
                    }
                    _alc_applied = AudioAlc.Signature;
                }

                player.Audio.Volume = 100;      // unity: the level comes from the filter
                int result = config.Audio.UpdateFilter(VolumeFilterId, "volume", GainText(Volume));
                if (result != 0 && !_filter_failed_logged)
                {
                    _filter_failed_logged = true;
                    Log.Warning("FFMPEG: the volume filter could not be changed (" + result + ")");
                }
            }
            catch (Exception ex)
            {
                if (!_filter_failed_logged)
                {
                    _filter_failed_logged = true;
                    Log.Warning(ex, "FFMPEG: the volume filter failed");
                }
                player.Audio.Volume = (int)Math.Round(Math.Min(150, AudioCurve.Gain(Volume) * 100));
            }
        }

        private bool _filter_failed_logged;

        // Audio balance (#257). FlyleafLib has only a volume, so the output matrix of its XAudio2 source voice is set (the field
        // "sourceVoice" of player.Audio, found by reflection). Flyleaf makes a new voice when it opens a stream or changes the
        // audio format, so the matrix is set again at "Open Completed" and by a timer that notices another voice.
        private int _balance = AudioBalance.Centre;
        private object _balance_voice;                    // the voice the matrix was set on last
        private System.Threading.Timer _balance_timer;
        private bool _balance_failed_logged;
        private static System.Reflection.FieldInfo _source_voice_field;
        private static System.Reflection.FieldInfo _mastering_voice_field;

        public override bool SupportsBalance { get { return true; } }

        public override void SetBalance(int Balance)
        {
            _balance = AudioBalance.Clamp(Balance);
            ApplyBalance(true);

            if (_balance_timer == null && _balance != AudioBalance.Centre)
                _balance_timer = new System.Threading.Timer(_ => ApplyBalance(false), null, 2000, 2000);
        }

        public override int GetBalance()
        {
            return _balance;
        }

        // force: set the matrix also on the voice it was set on before (the balance changed)
        private void ApplyBalance(bool force)
        {
            try
            {
                if (player == null)
                    return;

                if (_source_voice_field == null)
                {
                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
                    _source_voice_field = player.Audio.GetType().GetField("sourceVoice", flags);
                    _mastering_voice_field = player.Audio.GetType().GetField("masteringVoice", flags);
                }

                var voice = _source_voice_field?.GetValue(player.Audio) as Vortice.XAudio2.IXAudio2SourceVoice;
                var mastering = _mastering_voice_field?.GetValue(player.Audio) as Vortice.XAudio2.IXAudio2MasteringVoice;

                if (voice == null || mastering == null)
                {
                    // no audio yet: set when it starts
                    _balance_voice = null;
                    if (_source_voice_field == null && !_balance_failed_logged)
                    {
                        _balance_failed_logged = true;
                        Log.Warning("FFMPEG: audio balance not possible, FlyleafLib has no sourceVoice");
                    }
                    return;
                }

                if (!force && ReferenceEquals(voice, _balance_voice))
                    return;

                uint source_channels = voice.VoiceDetails.InputChannels;
                uint destination_channels = mastering.VoiceDetails.InputChannels;
                if (source_channels == 0 || destination_channels < 2)
                    return;

                voice.SetOutputMatrix(source_channels, destination_channels, AudioBalance.Matrix(_balance, (int)source_channels, (int)destination_channels));
                _balance_voice = voice;
                Log.Information("FFMPEG: audio balance " + AudioBalance.ToText(_balance) + " (" + source_channels + " -> " + destination_channels + " channels)");
            }
            catch (Exception ex)
            {
                if (!_balance_failed_logged)
                {
                    _balance_failed_logged = true;
                    Log.Warning("FFMPEG: audio balance failed: " + ex.Message);
                }
            }
        }

        public override int GetVolume()
        {
            return player_volume;
        }

        public override string GetName()
        {
            return "FFMPEG";
        }

        public override int getID()
        {
            return _id;
        }

        public override void Initialize(CircularBuffer TSDataQueue, int ID)
        {
            _id = ID;
            Initialize(TSDataQueue);
        }
    }

    public class MediaStream : Stream
    {
        CircularBuffer ts_data_queue;
        public bool ts_sync = false;
        public bool end = false;

        // AV1 in a transport stream is converted to Matroska for FFmpeg (#306), other streams are passed on unchanged
        private readonly opentuner.Transport.Av1StreamAdapter _av1;

        public MediaStream(CircularBuffer TSDataQueue)
        {
            ts_data_queue = TSDataQueue;
            _av1 = new opentuner.Transport.Av1StreamAdapter(TSDataQueue);
        }

        public override bool CanRead => throw new NotImplementedException();

        public override bool CanSeek { get { return false; } }

        public override bool CanWrite { get { return false; } }

        public override long Length { get { return 0; } }

        public override long Position { set { }  get { return 0; } }

        public override void Flush()
        {
            Log.Information("MediaStream: Flush");
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_av1 != null)
            {
                int n = _av1.Read(buffer, offset, count, () => end);
                if (n >= 0)
                    return n;
                if (_av1.PassThroughStarted)
                    ts_sync = true;
            }

            return ReadTransportStream(buffer, offset, count);
        }

        private int ReadTransportStream(byte[] buffer, int offset, int count)
        {
            //Log.Information("Buffer: Len: " + buffer.Length.ToString() + "," + offset.ToString() + "," + count.ToString());
        
            while (ts_data_queue.Count< 100000)
            {
                if (end == true)
                {
                    return 0;
                }
                // Sleep, not just spin: without it, a Release-JIT build can hoist the
                // Count read out of this loop (no lock/volatile on this side - Count is
                // otherwise only mutated under CircularBuffer's internal lock), so the
                // loop spins forever on a stale cached value and Read() never returns -
                // confirmed via log: "FFMPEG : Open Completed" then dead silence in the
                // Release build (2026-09-18), while the unoptimized Debug build worked.
                System.Threading.Thread.Sleep(1);
            }

            int queue_count = ts_data_queue.Count;   

            if (queue_count > 0)
            {
                byte raw_ts_data = 0;

                int buildLen = count-2;

                if (queue_count < buildLen)
                {
                    buildLen = queue_count;
                }

                int counter = 0;

                while (counter < buildLen)
                {
                    if (ts_data_queue.Count > 0)
                    {
                        raw_ts_data = ts_data_queue.Dequeue();

                        if (ts_sync == false && raw_ts_data != 0x47)
                        {
                            buildLen--;
                            continue;
                        }
                        else
                        {
                            ts_sync = true;
                            buffer[counter++] = raw_ts_data;
                        }
                    }
                    else
                    {
                        Log.Information("Warning: Trying to dequeue, but nothing available : ffmpeg: read : " + queue_count.ToString());
                    }
                }
                //Log.Information("Sent " + buildLen);
                return buildLen;
            }

            
            Log.Information("TS StreamInput: Shouldn't be here");
            return 0;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            
            Log.Information("MediaStream: Seeking " + offset.ToString() + "," + origin.ToString());

            return 0;
        }

        public override void SetLength(long value)
        {
            Log.Information("MediaStream: SetLength");
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Log.Information("MediaStream: Write");
        }
    }
}
