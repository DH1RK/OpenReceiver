using opentuner.SettingsManagement;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace opentuner
{
    public class MainSettings : GenericSettings
    {
        [Group("Settings 1")]
        [FriendlyName("Media Path")]
        public string media_path = "";
        public string media_video_path = "";

        // Folder containing the ffmpeg shared-library DLLs (avcodec-XX.dll etc.) used by
        // FlyleafLib/FFmpeg.AutoGen for playback. Kept user-configurable rather than pinning a
        // bundled copy in the repo, since the ffmpeg version has to match the referenced
        // FFmpeg.AutoGen NuGet package. Defaults to the setup this migration was built/tested
        // against - if that folder doesn't exist on a given machine, Program.cs falls back to
        // the bundled "ffmpeg\" folder and points at SETUP.md. Read once at startup (see
        // Program.cs) - changing it via Settings only takes effect on the next app start.
        public string ffmpeg_path = "";

        // Folder of another libmpv-2.dll (used by the MPV player option). Empty (the default) or a
        // folder without it: the one next to OpenReceiver.exe. Read once at startup (see Program.cs) -
        // changing it via Settings only takes effect on the next app start.
        public string libmpv_path = "";

        // settings of older releases (#424): the former default folders of the development PC become empty, and the
        // folders for snapshots and videos are stored relative to the program
        public void Upgrade()
        {
            if (ffmpeg_path == @"D:\Video\ffmpeg-9.0.1-full_build-shared\bin\" || ffmpeg_path == @"D:\Video\ffmpeg-9.0.2-full_build-shared\bin\")
                ffmpeg_path = "";
            if (libmpv_path == @"D:\Video\mpv-dev-x86_64-20260903\")
                libmpv_path = "";
            media_path = MediaFolders.Store(media_path, "Screenshots");
            media_video_path = MediaFolders.Store(media_video_path, "Videos");
        }

        [Group("Settings 2")]
        public bool enable_spectrum_checkbox = true;
        public bool enable_chatform_checkbox = true;
        public bool enable_mqtt_checkbox = false;
        // Grays the "MQTT" checkbox out entirely (Enabled, not just Checked) - for users who only
        // want OpenReceiver as receive software and never touch MQTT status publishing.
        public bool show_mqtt_feature = true;
        public bool enable_quicktune_checkbox = false;

        public int default_source = 0;
        public bool mute_at_startup = true;
        public System.Collections.Generic.List<opentuner.MediaSources.Mixed.InputRow> inputs;   // the tuner table (#516), null = not set up yet

        // The station's text over its video (#341): show a new text at once, hide it again after this time (0 = it stays),
        // and the size of the letters
        public bool station_text_auto = false;
        public int station_text_seconds = 10;
        public int station_text_font = 11;

        // the size of the letters of the stream state at the top right of every video (#385)
        public int video_state_font = 11;
        // info line and volume bar over the video: how opaque, in percent (30 to 100, #525)
        public int overlay_opacity = 75;

        // set by the command line option --autoconnect for this start only
        public bool auto_connect = false;

        // "Connect the source at start" in the Main Settings
        public bool connect_at_start = false;

        // "Do not save settings when closing" (the command line option is --nosave)
        public bool no_save_on_exit = false;

        // "Discard notches at start" (#485): every start begins without notches
        public bool discard_notches_at_start = false;

        // "Lock window size and position": the window size, position and state are not overwritten when OpenReceiver closes
        public bool gui_window_locked = false;

        public bool hide_properties = false; // can also be toggled with CTRL-P
        public bool hide_ExtraTool = false;  // can also be toggled with CTRL-E
        public bool[] show_video_info = { true, true, true, true };

        // the blocks of the "Expert" tab (#340) the user folded the other way than at the start, as "tuner: block":
        // the status details start folded away, the station block starts unfolded
        public System.Collections.Generic.List<string> expert_open_status = new System.Collections.Generic.List<string>();

        // player per video: 0 = VLC, 1 = FFMPEG, 2 = MPV (the default of a new installation)
        public int[] mediaplayer_preferences = { 2, 2, 2, 2 };

        // Latency of the built-in FFMPEG player (#128): 0 = Normal (buffer 1.5 s, as before), 1 = Low, 2 = Custom (buffer from
        // ffmpeg_min_buffer_s). Read when the player is created, so it takes effect after a restart.
        public int ffmpeg_latency = 0;
        public double ffmpeg_min_buffer_s = 0.3;
        public bool[] mediaplayer_windowed = { false, false, false, false };
        public string[] streamer_udp_hosts = { "127.0.0.1", "127.0.0.1", "127.0.0.1", "127.0.0.1" };
        public int[] streamer_udp_ports = { 5000, 5001, 5002, 5003 };
        // one output for all tuners (#386): every tuner has the same target and only one streams at a time, the last one switched on
        public bool streamer_udp_exclusive = false;

        // Steady UDP stream per player: the stream is on from the start and stays on when the signal is lost or the
        // tuner is stopped (Stop TS); data is sent only while a signal is received. Switch it off by hand with the UDP
        // button, the U key or a click on the U in the info line.
        public bool[] streamer_udp_steady = { false, false, false, false };

        // loaded on startup and updated on exit
        public int gui_window_width = -1;
        public int gui_window_height = -1;
        public int gui_window_x = -1;
        public int gui_window_y = -1;
        public int gui_window_state = 0;
        public int gui_main_splitter_position = 520;
        // where the spectrum is: 0 below the videos, 1 left under the properties, 2 in a window of its own (arrow at its top right)
        public int spectrum_place = 0;
        // list of the stations heard last (#417): 1 bottom of the Properties, 2 right of the spectrum, 3 own window
        public int last_heard_place = 1;
        public bool last_heard_collapsed = false;   // below the Properties only the title is shown
        public int last_heard_window_x = -1;
        public int last_heard_window_y = -1;
        public int last_heard_window_width = 0;
        public int last_heard_window_height = 0;
        // the window "Statistics" (#465)
        public int statistics_window_x = -1;
        public int statistics_window_y = -1;
        public int statistics_window_width = 0;
        public int statistics_window_height = 0;
        public int[] last_heard_columns = null;     // column widths set by hand (#432), null = automatic
        public int spectrum_left_height = 280;
        // the window of its own: where it was and how large (-1 = not placed yet), 0 normal / 2 maximised
        public int spectrum_window_x = -1;
        public int spectrum_window_y = -1;
        public int spectrum_window_width = -1;
        public int spectrum_window_height = -1;
        public int spectrum_window_state = 0;
        // the own windows of the videos, one entry per tuner: x, y, width, height, 1 = maximised; null = not placed yet
        public int[][] video_window_places = new int[12][];
        // Stream Deck plugin (#88): WebSocket server on 127.0.0.1 for the plugin, off by default. Read once at startup.
        public bool streamdeck_enabled = false;
        public int streamdeck_port = 8765;
        // Numark DJ2GO2 Touch as control console (#512), off by default. Read once at startup.
        public bool dj_console_enabled = false;
        // the info line of the streaming tuner as a web page on 127.0.0.1 for OBS (#504), off by default
        public bool status_page_enabled = false;
        public int status_page_port = 8785;
        // /status?own shows the tuner which receives this station (the own signal)
        public string status_page_callsign = "";

        // fixed UDP outputs for OBS / vMix (#520): the mode, the targets, which are in use and the tuner that feeds each (-1 = none)
        public bool udp_output_list = false;
        public string[] udp_output_hosts = new string[0];
        public int[] udp_output_ports = new int[0];
        public bool[] udp_output_on = new bool[0];
        public int[] udp_output_tuner = new int[0];

        public int gui_spectrum_height = 0;     // height of the BATC spectrum panel in px, 0 = automatic (by screen height)

        // A source can have up to twelve videos (#337): the lists per video of an older file are filled up.
        public void FillVideoLists()
        {
            show_video_info = Fill(show_video_info, i => true);
            mediaplayer_preferences = Fill(mediaplayer_preferences, i => mediaplayer_preferences != null && mediaplayer_preferences.Length > 0 ? mediaplayer_preferences[0] : 2);
            mediaplayer_windowed = Fill(mediaplayer_windowed, i => false);
            streamer_udp_hosts = Fill(streamer_udp_hosts, i => "127.0.0.1");
            streamer_udp_ports = Fill(streamer_udp_ports, i => 5000 + i);
            streamer_udp_steady = Fill(streamer_udp_steady, i => false);
            udp_output_hosts = Fill(udp_output_hosts, i => "127.0.0.1");
            udp_output_ports = Fill(udp_output_ports, i => 5000 + i);
            udp_output_on = Fill(udp_output_on, i => i < 4);
            udp_output_tuner = Fill(udp_output_tuner, i => -1);
        }

        private const int MaxVideos = 12;

        // video fields above four videos (#337): 2, 4, 6, 8, 9 or 12, 0 = as many as tuners receive
        public int video_grid_fields = 0;

        // how the video fields lie, a preference (tuner bar button of a source that offers it): 0 automatic, 1 side by side, 2 one below the other
        public int video_layout = 0;

        public int audio_all_volume = 100;          // the volume slider for all tuners, beside the loudspeaker

        private static T[] Fill<T>(T[] values, System.Func<int, T> missing)
        {
            var filled = new T[System.Math.Max(MaxVideos, values?.Length ?? 0)];
            for (int i = 0; i < filled.Length; i++)
                filled[i] = values != null && i < values.Length ? values[i] : missing(i);
            return filled;
        }
    }
}
