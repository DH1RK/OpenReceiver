namespace opentuner.MediaSources
{
    public class OTSourceData
    {
        public int video_number = 0;
        public bool demod_locked = false;
        public string demode_state = "";
        public double db_margin = 0.0;
        public bool avm = false;                // AVM (#556): no margin, and the width stands in the modcode instead of a symbol rate
        public double mer = 0.0;
        public long frequency = 0;
        public int symbol_rate = 0;
        public string service_name = "";
        public string modcode = "";
        public string video_codec = "";   // as the media player reports it, see MediaStatus.CodecDisplayName
        public int video_codec_label = 0; // how the PMT labels an AV1 video, see TSAnalysis.Av1Label: 1 = correct (green), 2 = without the AV01 descriptor (orange)
        public string audio_codec = "";   // see MediaStatus.AudioCodecText
        public int volume = 0;
        public int balance = 0;   // audio balance, -100 left .. 0 centre .. +100 right (#257)
        public bool streaming = false;
        public bool streaming_steady = false;   // the UDP stream is a steady one (stays on without a signal): the "U" of the info line is green
        public bool recording = false;
        public bool pid_manual = false;         // the PID choice of the tuner is manual (only the typed in video/audio PID reach the player): the red "P" of the info line
        public bool fec_manual = false;        // FEC mode Manual, or DVB mode not Auto: the red "M" of the info line (does not fit every stream)

        // TS errors over the last few seconds (issue #19), see TSHealth
        // title and text of the station's programme guide (#341), null without one
        public GuideText guide = null;

        public uint ts_cc_errors = 0;
        public uint ts_tei_errors = 0;
        public uint ts_sync_losses = 0;
        public uint ts_scrambled = 0;
        public uint ts_audio_cc_errors = 0;     // audio faults (#384)
        public uint ts_audio_pts_jumps = 0;
        public uint ts_audio_gaps = 0;
        public string ts_audio_state = "";
        public uint ts_buffer_overflows = 0;

        // for the curves over time (#340), NaN where a source does not report it
        public double input_level = double.NaN;
        public string input_level_unit = "dB";
        public double carrier_snr = double.NaN;
        public double ber = double.NaN;         // %
        public double noise = double.NaN;       // % of the signal amplitude, of the demodulator chip
        public double adc_peak = double.NaN;    // dBFS, of the SDR
        public long lost_samples = -1;          // of the SDR since the start
        public string sample_warning = null;    // samples of the SDR go missing (#447): the text, "" = all arrive, null = not an SDR
        public string video_resolution = "";     // "1280 x 720", filled in by ReceiverHistory
    }
}
