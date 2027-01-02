using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Drawing;
using System.Windows.Forms;
using opentuner.MediaPlayers;
using opentuner.Utilities;

namespace opentuner.MediaSources
{
    // behind the number of a tuner: nothing (SDR, or one kind only), a square (MiniTiouner / PicoTuner on USB in a mix),
    // an octagon (WinterHill, PicoTuner on Ethernet, Longmynd)
    public enum TunerShape { None, Square, Octagon }

    public abstract class OTSource
    {
        public delegate void VideoChangeCallback(int video_number, bool start);
        public delegate void SourceDataChange(int video_nr, OTSourceData properties, string description);
        public abstract event SourceDataChange OnSourceData;


        // Request the Source Name (eg. Minitiouner)
        public abstract string GetName();

        // Request Device Name (eg. FTDI, Picotuner, etc)
        public abstract string GetDeviceName();

        // Hardware details for the "Hardware Info" window (label / value), null if the source has none.
        public virtual List<KeyValuePair<string, string>> GetHardwareInfo() { return null; }

        // Request Source Description (can also include some info regarding its current settings)
        public abstract string GetDescription();

        public abstract string GetMoreInfoLink();

        // Shows a Source specific setting screen. Called when user clicks "Settings" in source selection screen.
        public abstract void ShowSettings();

        // Screen position where a source that shows several settings dialogs next to each other puts the first one (#217),
        // set by the main form before ShowSettings; null = centred on the screen.
        public System.Drawing.Point? SettingsDialogAnchor { get; set; }

        // The main menu of a connected source (#337): the text of the entry that calls ShowSettings (null = "Source Settings")
        // and of a second entry for settings of its own (null = no such entry), which calls ShowSetup.
        public virtual string ConnectedSettingsText => null;
        public virtual string ConnectedSetupText => null;
        public virtual void ShowSetup() { }
        // ... and a third entry for the settings of the tuners
        public virtual string ConnectedTunerSetupText => null;
        public virtual void ShowTunerSetup() { }
        // the number of video fields chosen in the tuner bar stays (#337)
        public virtual bool VideoGridLocked => false;

        // Like ShowSettings, but `closed` is called when the user is done: ShowSettings of most sources returns only after
        // its (modal) dialog was closed, a source with several dialogs (MiniTiouner boards) overrides this.
        public virtual void ShowSettings(Action closed)
        {
            ShowSettings();
            closed?.Invoke();
        }

        // Optional extra tabs next to "Properties" (tab title, panel), e.g. "Expert" and "Frequency".
        // The default is none.
        public virtual List<KeyValuePair<string, Control>> GetExtraTabs() { return new List<KeyValuePair<string, Control>>(); }

        public abstract void SetFrequency(int device, uint frequency, uint symbol_rate, bool offset_included);

        // A signal clicked in the BATC spectrum (frequency incl. LNB offset, symbol rate estimated from its width).
        // Sources can retry with other rates if that estimate does not lock; the default just tunes.
        public virtual void SetFrequencyFromSpectrum(int device, uint frequency, uint symbol_rate)
        {
            SetFrequency(device, frequency, symbol_rate, true);
        }
        public abstract long GetFrequency(int device, bool offset_included);

        // A tuner was set by hand in the controls of the source itself (the Special tab: frequency entry, symbol rate, memory), not by a
        // click in the spectrum: global tuner number (0 = first), frequency incl. LNB offset in kHz and symbol rate in kS. The BATC
        // spectrum marks it at once, but only inside its own frequency range (QO-100).
        public static event Action<int, uint, uint> TunedByUser;

        protected static void RaiseTunedByUser(int tuner, uint frequency_khz, uint symbol_rate)
        {
            TunedByUser?.Invoke(tuner, frequency_khz, symbol_rate);
        }

        // A tuner was stopped by hand (Stop TS button, the S key, the menu of the video): global tuner number (0 = first). The BATC
        // spectrum takes the mark of that tuner away.
        public static event Action<int> TunerStopped;

        protected static void RaiseTunerStopped(int tuner)
        {
            TunerStopped?.Invoke(tuner);
        }

        // what lies behind the number of this tuner (video, spectrum, tiles): it tells the kind of input apart (#408, #516)
        public virtual TunerShape ShapeOf(int device) { return TunerShape.None; }

        // Symbol rate (kS) the tuner is set to, 0 if the source does not know it.
        public virtual uint GetSymbolRate(int device) { return 0; }

        // Title of the extra tab with the symbol rate buttons and the fine tuning of that tuner ("Special"), null if the
        // source has none.
        public virtual string GetSpecialTabTitle(int device) { return null; }

        // true: with four streams the video fields are filled by columns (1 top left, 2 bottom left, 3 top right, 4 bottom right),
        // otherwise by rows (1 top left, 2 top right, 3 bottom left, 4 bottom right)
        public virtual bool VideoGridByColumns { get { return false; } }

        // true: the user can choose how the video fields lie (tuner bar button, MainSettings.video_layout): automatic, side by side, one below the other
        public virtual bool VideoLayoutChoice { get { return false; } }


        // Title of the "Properties" tab of that tuner, null if the source has only the one page
        public virtual string GetPropertiesTabTitle(int device) { return null; }

        // The tuner selected by a click on its video: the groups of that tuner in the tabs get this border colour, those of
        // the other tuners the normal one. device -1 = none.
        public virtual void SetTunerHighlight(int device, Color color) { }

        public abstract int GetVolume(int device);
        public abstract void UpdateVolume(int device, int volume_delta);
        public abstract void ToggleMute(int device);

        // Audio balance of that tuner, -100 (left ear) .. 0 (centre) .. +100 (right ear), see AudioBalance (#257). A source without
        // this keeps the centre.
        public virtual int GetBalance(int device) { return 0; }

        // Whether the player of that tuner can set a balance (FFMPEG and MPV can, VLC can't): the slider is greyed out and the keys do nothing otherwise.
        public virtual bool SupportsBalance(int device) { return false; }

        // What a tuner receives: 0 DVB automatic, 1 DVB-S, 2 DVB-S2, 3 AVM with its mode, width (kHz) and modulation (#556).
        // false: the source has no such choice (only the SDR receiver can do AVM).
        public virtual bool TryGetRxMode(int device, out int mode, out string avm_mode, out int width, out string modulation)
        {
            mode = 0; avm_mode = modulation = ""; width = 0;
            return false;
        }

        public virtual void SetRxMode(int device, int mode, string avm_mode, int width, string modulation) { }
        public virtual void SetBalance(int device, int balance) { }

        // Whether that tuner's audio is muted, null if the source can't mute it with ToggleMute (no menu entry then).
        public virtual bool? IsMuted(int device) { return null; }

        // The volume a muted tuner gets on unmute, without switching its sound on (the volume slider for all tuners).
        public virtual void SetMutedVolume(int device, int volume) { }

        // The last tune of every tuner (frequency in kHz incl. the LNB offset, symbol rate in kS), for Retune().
        private readonly Dictionary<int, (uint frequency, uint symbol_rate)> _last_tune = new Dictionary<int, (uint, uint)>();

        protected void RememberTune(int device, uint frequency, uint symbol_rate)
        {
            if (symbol_rate > 0)     // 0 is a stop, the last signal stays
            {
                _last_tune[device] = (frequency, symbol_rate);
                _stopped.Remove(device);
            }
            else
                _stopped.Add(device);
        }

        // Tuners stopped by the user and not tuned since.
        private readonly HashSet<int> _stopped = new HashSet<int>();

        protected void RememberStop(int device) => _stopped.Add(device);

        // The station the tuner stands on: its last tune, unless it was stopped since (#438).
        public virtual bool TryGetStation(int device, out uint frequency, out uint symbol_rate)
        {
            return TryGetLastTune(device, out frequency, out symbol_rate) && !_stopped.Contains(device);
        }

        public virtual bool TryGetLastTune(int device, out uint frequency, out uint symbol_rate)
        {
            bool known = _last_tune.TryGetValue(device, out var tune);
            frequency = tune.frequency;
            symbol_rate = tune.symbol_rate;
            return known;
        }

        // Tunes the tuner once more to its own frequency and symbol rate, also after a stop.
        public virtual void Retune(int device)
        {
            if (TryGetLastTune(device, out uint frequency, out uint symbol_rate))
                SetFrequency(device, frequency, symbol_rate, true);
        }

        // Whether that tuner's UDP stream is on, null if the source can't switch it with ToggleUdpStream (no menu entry then).
        public virtual bool? IsUdpStreaming(int device) { return null; }

        // Same as the UDP button of the tuner's Properties group (right click menu and the U key of the video).
        public virtual void ToggleUdpStream(int device) { }

        // Whether that tuner's UDP stream is a steady one (stays on when the signal is lost or the tuner is stopped), null if
        // the source has no UDP stream to make steady (no menu entry then). Same as "Steady stream" in the Main Settings.
        public virtual bool? IsSteadyStream(int device) { return null; }

        // Switches the steady stream on (the UDP stream is switched on too) or off (the UDP stream stays as it is).
        public virtual void SetSteadyStream(int device, bool steady) { }

        // Whether that tuner's TS recording is on, null if the source can't switch it with ToggleRecording (no menu entry then).
        public virtual bool? IsRecording(int device) { return null; }

        // the TS packets of the tuner sorted by kind (for the statistics, #465), null if the source has none
        public virtual TSAnalyzer GetTsAnalyzer(int device) { return null; }

        // Same as the REC button of the tuner's Properties group (right click menu and the Shift+R key of the video).
        public virtual void ToggleRecording(int device) { }

        public abstract Dictionary<string, string> GetSignalData(int device);

        public abstract void StartStreaming(int device);
        public abstract void StopStreaming(int device);

        // Stops that tuner's demodulator (issue #9 "Stop TS") - a new signal has to be tuned in
        // afterwards, like at startup. Only MiniTiouner/PicoTuner implement this so far; a no-op
        // default lets MainForm call it on every source without a type check.
        public virtual void StopTuner(int device) { }

        // Whether that tuner can be stopped with StopTuner (it has a "Stop TS" button); the other sources: false.
        public virtual bool CanStopTuner(int device) { return false; }

        // The button "TELE" of the tuner's Properties group (#341): MainForm shows or hides the station's text and tells the
        // source the state for the colour of the button.
        public event Action<int> StationTextButtonPressed;
        protected void RaiseStationTextButton(int device) { StationTextButtonPressed?.Invoke(device); }
        public event Action<int> StationTextDeletePressed;      // right click on that button
        protected void RaiseStationTextDelete(int device) { StationTextDeletePressed?.Invoke(device); }
        public virtual void SetStationTextState(int device, TeleState state) { }
        public abstract int GetVideoSourceCount();
        public abstract CircularBuffer GetVideoDataQueue(int device);
        public abstract void RegisterTSConsumer(int device, CircularBuffer ts_buffer_queue);

        public abstract void Close();

        // initialize returns how many video players it need
        public abstract int Initialize(VideoChangeCallback VideoChangeCB, Control Parent);

        public abstract void ConfigureVideoPlayers(List<OTMediaPlayer> MediaPlayers);

        public abstract void ConfigureTSRecorders(List<TSRecorder> TSRecorders);

        public abstract void ConfigureTSStreamers(List<TSUdpStreamer> TSStreamers);

        public abstract void ConfigureMediaPath(string MediaPath);
        public abstract bool DeviceConnected { get; }

        //public abstract byte SelectHardwareInterface(int hardware_interface);

        public abstract void OverrideDefaultMuted(bool Override);

        public abstract void UpdateFrequencyPresets(List<StoredFrequency> FrequencyPresets);

    }
}
