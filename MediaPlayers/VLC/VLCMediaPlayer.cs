using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LibVLCSharp.Shared;
using Serilog;

namespace opentuner.MediaPlayers.VLC
{
    public class VLCMediaPlayer : OTMediaPlayer
    {
        LibVLC libVLC = new LibVLC("--aout=directsound");
        Media media;
        TSStreamMediaInput media_input;
        LibVLCSharp.WinForms.VideoView videoView;

        MediaPlayer _mediaplayer;

        int player_volume;
        private Task _stopping = Task.CompletedTask;    // the players being stopped in the background

        // Every player draws into a field of its own inside the video view (#402): LibVLC can hang in Stop() and then keeps
        // its windows with the last picture. Hiding the field takes them off the screen, a new player gets a new one.
        private System.Windows.Forms.Panel _surface;

        public override event EventHandler<MediaStatus> onVideoOut;

        int _id = 0;

        CircularBuffer ts_data_queue;
        public VLCMediaPlayer(LibVLCSharp.WinForms.VideoView VideoView)
        {
            libVLC.Log += LibVLC_Log;
            videoView = VideoView;
        }

        // The warnings and errors of LibVLC in our log (#412): a message that repeats (only its numbers differ) is written once
        // in 10 s, with the number of the ones left out.
        private readonly Dictionary<string, (DateTime Written, int Skipped)> _vlc_messages = new Dictionary<string, (DateTime, int)>();

        private void LibVLC_Log(object sender, LogEventArgs e)
        {
            if (e.Level != LogLevel.Warning && e.Level != LogLevel.Error)
                return;

            string text = e.Module + ": " + e.Message;
            string key = System.Text.RegularExpressions.Regex.Replace(text, "[0-9]+", "#");
            int skipped = 0;
            lock (_vlc_messages)        // called by the threads of LibVLC
            {
                DateTime now = DateTime.UtcNow;
                if (_vlc_messages.TryGetValue(key, out var seen))
                {
                    if ((now - seen.Written).TotalSeconds < 10)
                    {
                        _vlc_messages[key] = (seen.Written, seen.Skipped + 1);
                        return;
                    }
                    skipped = seen.Skipped;
                }
                else if (_vlc_messages.Count >= 200)
                    _vlc_messages.Clear();

                _vlc_messages[key] = (now, 0);
            }

            Log.Information("VLC: tuner " + (_id + 1) + " " + (e.Level == LogLevel.Error ? "error " : "warning ") + text
                + (skipped > 0 ? " (" + skipped + " more like it before)" : ""));
        }

        public override string GetName()
        {
            return "VLC";
        }

        // update mediaplayer reference invoking if required
        private delegate void updateMediaPlayerDelegate(MediaPlayer newPlayer, bool play);

        private void updateVideoPlayer(MediaPlayer newPlayer, bool play)
        {
            if (videoView.InvokeRequired)
            {
                updateMediaPlayerDelegate ump = new updateMediaPlayerDelegate(updateVideoPlayer);

                videoView.Invoke(ump, new object[] { newPlayer, play });
            }
            else
            {
                videoView.MediaPlayer = newPlayer;

                if (play)
                {
                    // disabled, so that the mouse goes through to the video view
                    _surface = new System.Windows.Forms.Panel { Dock = System.Windows.Forms.DockStyle.Fill, BackColor = System.Drawing.Color.Black, Enabled = false };
                    videoView.Controls.Add(_surface);
                    _surface.BringToFront();
                    videoView.MediaPlayer.Hwnd = _surface.Handle;

                    Thread.Sleep(10);
                    Log.Information("HWND: " + videoView.MediaPlayer.Hwnd.ToString());
                    videoView.MediaPlayer.Play(media);
                }
            }
        }




        private void MediaPlayer_EncounteredError(object sender, EventArgs e)
        {
            Log.Information("VLC: Error: " + libVLC.LastLibVLCError);
        }

        private void MediaPlayer_Playing(object sender, EventArgs e)
        {
            Log.Information("VLC: Playing ");
        }

        private void MediaPlayer_Stopped(object sender, EventArgs e)
        {
            Log.Information("VLC: Stopped");
        }
        

        public override void Initialize(CircularBuffer TSDataQueue)
        {
            ts_data_queue = TSDataQueue;

            _mediaplayer = new MediaPlayer(libVLC);
            _mediaplayer.Stopped += MediaPlayer_Stopped;
            _mediaplayer.Playing += MediaPlayer_Playing;
            _mediaplayer.EncounteredError += MediaPlayer_EncounteredError;
            _mediaplayer.Vout += MediaPlayer_Vout;

            _mediaplayer.EnableMouseInput = false;
            _mediaplayer.EnableKeyInput = false;

            _mediaplayer.SetMarqueeInt(VideoMarqueeOption.Size, 20);
            _mediaplayer.SetMarqueeInt(VideoMarqueeOption.X, 10);
            _mediaplayer.SetMarqueeInt(VideoMarqueeOption.Y, 10);

            media_input = new TSStreamMediaInput(ts_data_queue);
            media = new Media(libVLC, media_input);

            MediaConfiguration media_config = new MediaConfiguration();
            media_config.EnableHardwareDecoding = false;
            media.AddOption(media_config);

        }

        // LibVLC's own CodecDescription() returns a verbose human-readable string (e.g.
        // "MPEG-H Part2/HEVC (H.265)"), unlike the short codec names FFMPEG/MPV report (e.g.
        // "hevc") - decode the raw FourCC into its 4-char mnemonic instead, for consistency
        // across all three media player backends.
        private static string FourCCToShortName(uint fourcc)
        {
            char[] chars = new char[4];
            for (int i = 0; i < 4; i++)
            {
                chars[i] = (char)((fourcc >> (8 * i)) & 0xFF);
            }
            return new string(chars).Trim().ToUpperInvariant();
        }

        private void MediaPlayer_Vout(object sender, MediaPlayerVoutEventArgs e)
        {
            if (videoView.MediaPlayer == null)
                return;

            // volume changes only take affect when media is playing
            videoView.MediaPlayer.Volume = player_volume;

            MediaStatus media_status = ReadMediaStatus();
            Log.Information("VLC : size at Vout " + media_status.VideoWidth + " x " + media_status.VideoHeight);

            if (onVideoOut != null)
            {
                onVideoOut(this, media_status);
            }

            if (media_status.VideoWidth == 0 || media_status.VideoHeight == 0)
                ReportSizeWhenKnown(media);
        }

        private MediaStatus ReadMediaStatus()
        {
            MediaStatus media_status = new MediaStatus();

            foreach (var track in media.Tracks)
            {
                switch (track.TrackType)
                {
                    case TrackType.Audio:
                        media_status.AudioChannels = track.Data.Audio.Channels;
                        media_status.AudioCodec = FourCCToShortName(track.Codec);
                        media_status.AudioRate = track.Data.Audio.Rate;
                        break;
                    case TrackType.Video:
                        media_status.VideoCodec = FourCCToShortName(track.Codec);
                        media_status.VideoWidth = track.Data.Video.Width;
                        media_status.VideoHeight = track.Data.Video.Height;
                        break;
                }
            }

            // the track of a stream that is read from a callback often has no size, the video output knows it
            if ((media_status.VideoWidth == 0 || media_status.VideoHeight == 0) && videoView.MediaPlayer != null)
            {
                uint width = 0, height = 0;
                if (videoView.MediaPlayer.Size(0, ref width, ref height))
                {
                    media_status.VideoWidth = width;
                    media_status.VideoHeight = height;
                }
            }

            return media_status;
        }

        // The size is not known yet at the Vout event (0 x 0): ask again until it is there and report once more.
        // Stops when this media is replaced or the player is gone.
        private void ReportSizeWhenKnown(Media started_media)
        {
            Task.Run(() =>
            {
                try
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    while (watch.ElapsedMilliseconds < 15000)
                    {
                        System.Threading.Thread.Sleep(250);

                        if (videoView.MediaPlayer == null || !ReferenceEquals(started_media, media))
                            return;

                        MediaStatus media_status = ReadMediaStatus();
                        if (media_status.VideoWidth > 0 && media_status.VideoHeight > 0)
                        {
                            Log.Information("VLC : size known after " + watch.ElapsedMilliseconds + " ms: " + media_status.VideoWidth + " x " + media_status.VideoHeight);
                            onVideoOut?.Invoke(this, media_status);
                            return;
                        }
                    }

                    Log.Information("VLC : size still unknown after 15 s");
                }
                catch (Exception ex)
                {
                    Log.Information("VLC : size check ended: " + ex.Message);
                }
            });
        }

        public override void SnapShot(string FileName)
        {
            videoView.MediaPlayer.TakeSnapshot(0, FileName, 0, 0);
        }


        public override void Close()
        {
            // a player still stopping reads from the input: then both stay until the process ends
            if (!_stopping.Wait(3000))
            {
                Log.Warning("VLC: tuner " + (_id + 1) + " is still stopping");
                return;
            }

            if (media_input != null)
                media_input.Dispose();
            if (media != null)
                media.Dispose();
        }

        private System.Windows.Forms.Panel HideSurface()
        {
            if (videoView.InvokeRequired)
                return (System.Windows.Forms.Panel)videoView.Invoke(new Func<System.Windows.Forms.Panel>(HideSurface));

            System.Windows.Forms.Panel surface = _surface;
            _surface = null;
            if (surface != null)
                surface.Visible = false;
            return surface;
        }

        // only once its player is released: the windows of LibVLC in it belong to that player
        private void DisposeSurface(System.Windows.Forms.Panel surface)
        {
            if (surface == null || videoView.IsDisposed || !videoView.IsHandleCreated)
                return;
            videoView.BeginInvoke(new Action(surface.Dispose));
        }

        private async void WarnWhenStuck(Task stopping)
        {
            if (await Task.WhenAny(stopping, Task.Delay(5000)) != stopping)
                Log.Warning("VLC: tuner " + (_id + 1) + " does not stop, the player of LibVLC hangs (its picture is hidden)");
        }

        public override void Stop()
        {
            media_input.end = true;

            Log.Information("VLC: Stop Command");

            MediaPlayer player = _mediaplayer;
            _mediaplayer = null;

            // first away from the video view, then stopped on a thread of its own (#395): stopping waits for the video output of
            // LibVLC, which needs the UI thread; with Stop on the UI thread both waited for each other for ever
            updateVideoPlayer(null, false);

            System.Windows.Forms.Panel surface = HideSurface();

            if (player == null)
                return;

            player.Stopped -= MediaPlayer_Stopped;
            player.Playing -= MediaPlayer_Playing;
            player.EncounteredError -= MediaPlayer_EncounteredError;
            player.Vout -= MediaPlayer_Vout;

            Media old_media = media;
            TSStreamMediaInput old_input = media_input;
            Task previous = _stopping;
            _stopping = Task.Run(async () =>
            {
                await Task.WhenAny(previous, Task.Delay(3000));     // one that hangs must not hold up all later ones
                try
                {
                    var watch = Stopwatch.StartNew();
                    player.Stop();
                    player.Dispose();
                    Log.Information("VLC: stopped and released after " + watch.ElapsedMilliseconds + " ms");
                    DisposeSurface(surface);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "VLC: releasing the player failed");
                }
                GC.KeepAlive(old_media);        // in use until the player is gone
                GC.KeepAlive(old_input);
            });
            WarnWhenStuck(_stopping);
        }

        public override void Play()
        {
            ts_data_queue.Clear();

            media_input.ts_sync = false;
            media_input.end = false;

            Stop();

            Log.Information("VLC: Play Command");

            _mediaplayer = new MediaPlayer(libVLC);
            _mediaplayer.Stopped += MediaPlayer_Stopped;
            _mediaplayer.Playing += MediaPlayer_Playing;
            _mediaplayer.EncounteredError += MediaPlayer_EncounteredError;
            _mediaplayer.Vout += MediaPlayer_Vout;

            _mediaplayer.EnableMouseInput = false;
            _mediaplayer.EnableKeyInput = false;

            _mediaplayer.SetMarqueeInt(VideoMarqueeOption.Size, 20);
            _mediaplayer.SetMarqueeInt(VideoMarqueeOption.X, 10);
            _mediaplayer.SetMarqueeInt(VideoMarqueeOption.Y, 10);

            media_input = new TSStreamMediaInput(ts_data_queue);
            media = new Media(libVLC, media_input);

            MediaConfiguration mediaConfig1 = new MediaConfiguration();
            mediaConfig1.EnableHardwareDecoding = false;
            media.AddOption(mediaConfig1);

            updateVideoPlayer(_mediaplayer, true);
        }

        public override void SetVolume(int Volume)
        {
            player_volume = Volume;

            if (videoView.MediaPlayer != null)
            {
                videoView.MediaPlayer.Volume = player_volume;
            }

        }

        public override int GetVolume()
        {
            return player_volume;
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
}
