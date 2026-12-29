using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace opentuner.ExtraFeatures.BATCSpectrum
{
    // The automatic of the "Auto" menu (#337), each action with its own choice for the beacon:
    // fill the tuners once from left to right, give every new station a free tuner (and free it again when the station is gone), or let one
    // tuner scan the stations.
    // A tuner that was tuned by hand is left alone until it is stopped.
    public partial class BATCSpectrum
    {
        private readonly bool[] _held = new bool[MaxTuners];    // tuned by hand
        private bool _auto_new;
        private int _scan_tuner = -1;                           // the tuner that scans, -1 = none
        private DateTime _scan_since = DateTime.MinValue;
        private List<signal.Sig> _last_stations = new List<signal.Sig>();   // of the last second: a station has to stand twice

        public bool AutoNew
        {
            get => _auto_new;
            set
            {
                _auto_new = value;
                _last_stations.Clear();
                if (value)
                    _dead.Clear();      // switched on again: every station gets its tries again
                debug("Spectrum: new stations get a tuner: " + (value ? "on" : "off"));
            }
        }

        public int ScanTuner => _scan_tuner;

        public bool FillBeacon
        {
            get => spectrumSettings.autoFillBeacon;
            set { spectrumSettings.autoFillBeacon = value; SaveAutoSettings(); }
        }

        public bool NewBeacon
        {
            get => spectrumSettings.autoNewBeacon;
            set { spectrumSettings.autoNewBeacon = value; SaveAutoSettings(); }
        }

        public bool ScanBeacon
        {
            get => spectrumSettings.autoScanBeacon;
            set { spectrumSettings.autoScanBeacon = value; SaveAutoSettings(); }
        }

        private void SaveAutoSettings()
        {
            if (!spectrumSettingsManager.SaveSettings(spectrumSettings))
                debug("BATC spectrum: the settings could not be saved");
        }

        public Action<int> StopTunerRequested;      // stops a tuner of the source (set by MainForm)
        public Func<int, bool> TunerPinned;         // recording or UDP stream: such a tuner is not moved (set by MainForm)
        public Func<int> TunerLimit;                // with a locked video grid: no more tuners than fields (set by MainForm)

        // "Sort from left": the stations that are received move to the first tuners, in the order of the spectrum; the
        // tuners that become free are stopped. Nothing new is taken.
        public void SortFromLeft()
        {
            var movable = Enumerable.Range(0, Math.Min(_tuners, tuner_state.Length)).Where(rx => TunerPinned?.Invoke(rx) != true).ToList();
            var stations = movable.Where(rx => !tuner_state[rx].stopped && MarkerShown(rx))
                .OrderBy(rx => rx_blocks[rx, 0])
                .Select(rx => new { From = rx, Freq = tuner_state[rx].frequency, Sr = tuner_state[rx].sr,
                    Centre = rx_blocks[rx, 0], Width = rx_blocks[rx, 1], Held = _held[rx] })
                .ToList();
            var targets = movable.Take(stations.Count).ToList();
            int selected = SelectedTuner, select = -1;
            _scan_tuner = -1;

            for (int i = 0; i < stations.Count; i++)
            {
                int rx = targets[i];
                var station = stations[i];
                if (station.From == selected)
                    select = rx;
                _held[rx] = station.Held;
                if (station.From == rx)
                    continue;

                debug("Spectrum: tuner " + (station.From + 1) + " -> tuner " + (rx + 1));
                rx_blocks[rx, 0] = station.Centre;
                rx_blocks[rx, 1] = station.Width;
                _seen_at[rx] = DateTime.MinValue;
                SetTunerState(rx, station.Freq, station.Sr);
                OnSignalSelected?.Invoke(rx, Convert.ToUInt32(station.Freq * 1000), Convert.ToUInt32(station.Sr * 1000.0));
            }

            foreach (int rx in stations.Select(s => s.From).Where(rx => !targets.Contains(rx)))
                StopByProgram(rx);

            if (select >= 0)
                OnTunerSelected?.Invoke(select);
        }

        // "Stop all": every tuner stops, and no automatic takes one again
        public void StopAll()
        {
            AutoNew = false;
            _scan_tuner = -1;
            SaveAutoSettings();

            for (int rx = 0; rx < _tuners; rx++)
                StopByProgram(rx);
        }

        // the marks have the shape of the kind of input behind the number (#408, #516)
        public Func<int, opentuner.MediaSources.TunerShape> ShapeOf;

        // the tuner the scan would get: the selected one, else the first free one
        public int NextScanTuner()
        {
            if (SelectedTuner >= 0 && SelectedTuner < _tuners)
                return SelectedTuner;

            int free = Enumerable.Range(0, _tuners).FirstOrDefault(rx => TunerFree(rx) && !_held[rx]);
            return free;
        }

        public void ToggleScan()
        {
            if (_scan_tuner >= 0)
            {
                debug("Spectrum: scan off");
                _scan_tuner = -1;
                return;
            }

            _scan_tuner = NextScanTuner();
            _held[_scan_tuner] = false;
            _scan_since = DateTime.MinValue;
            debug("Spectrum: tuner " + (_scan_tuner + 1) + " scans");
        }

        // ---- a stop by the user (#445) ----

        private const int StopSeconds = 10;     // so long no automatic takes the tuner or its station: player and demodulator end
        private readonly DateTime[] _blocked_until = new DateTime[MaxTuners];
        // the stations stopped by hand (MHz) and until when no automatic tunes one; a stop is a pause, not a notch
        private readonly Dictionary<double, (float Sr, DateTime Until)> _stopped_stations = new Dictionary<double, (float Sr, DateTime Until)>();
        private bool _stopping_itself;      // the spectrum asked for the stop, not the user

        // stops a tuner for a reason of the program (station gone, notch, blacklist, "Stop all" ...): nothing is blocked
        private void StopByProgram(int rx)
        {
            _stopping_itself = true;
            try
            {
                StopTunerRequested?.Invoke(rx);
            }
            finally
            {
                _stopping_itself = false;
            }
        }

        private void NoteStopByUser(int rx)
        {
            TunerState state = tuner_state[rx];
            if (_stopping_itself || state.stopped || state.frequency <= 0)
                return;

            _blocked_until[rx] = DateTime.Now.AddSeconds(StopSeconds);
            _stopped_stations[state.frequency] = (state.sr, _blocked_until[rx]);
            debug("Spectrum: tuner " + (rx + 1) + " stopped by hand, " + state.frequency.ToString("0.000", CultureInfo.InvariantCulture)
                + " MHz is left alone for " + StopSeconds + " s");
        }

        private static bool SameStation(double mhz, float sr, double other_mhz) => Math.Abs(mhz - other_mhz) < Math.Max(SameStationMHz, sr / 2);

        // a station that is tuned again (by hand) is a station like the others
        private void ForgetStopped(double mhz, float sr)
        {
            foreach (double stopped in _stopped_stations.Keys.Where(k => SameStation(mhz, sr, k)).ToList())
                _stopped_stations.Remove(stopped);
        }

        private bool StoppedByUser(signal.Sig s) =>
            _stopped_stations.Any(k => DateTime.Now < k.Value.Until && SameStation(s.frequency, s.sr, k.Key));

        // tuned by hand: the automatic leaves the tuner alone until it is stopped
        public void HoldByHand(int rx)
        {
            if (rx < 0 || rx >= _held.Length)
                return;

            _held[rx] = true;
            if (rx == _scan_tuner)
                _scan_tuner = -1;
        }

        public bool IsHeld(int rx) => rx >= 0 && rx < _held.Length && _held[rx];

        // A station was dragged onto this tuner (#438): it stays in the hand that had it, the automatic's or the user's.
        // The scanning tuner is taken over like by any tune by hand.
        public void TakeOver(int rx, bool held)
        {
            if (rx < 0 || rx >= _held.Length)
                return;

            if (held || rx == _scan_tuner)
                HoldByHand(rx);
            else
                _held[rx] = false;
        }

        // the stations the automatic looks at, from left to right
        private List<signal.Sig> Stations(List<signal.Sig> signals, bool with_beacon)
        {
            return signals.Where(Labelled).Where(s => with_beacon || !signal.IsBeacon(s.frequency)).Where(s => !OutsideReceiverWindow(s)).OrderBy(s => s.fft_centre).ToList();
        }

        private const double SameStationMHz = 0.06;

        // a station is taken while a tuner (other than the scanning one) has it
        private bool Taken(signal.Sig s)
        {
            for (int rx = 0; rx < _tuners && rx < tuner_state.Length; rx++)
            {
                // the measured centre of a narrow or weak signal jumps: the frequency counts as well
                if (rx != _scan_tuner && MarkerShown(rx) && (Covers(s, rx_blocks[rx, 0])
                    || Math.Abs(tuner_state[rx].frequency - s.frequency) < Math.Max(SameStationMHz, s.sr / 2)))
                    return true;
            }
            return false;
        }

        // the automatic of the last run is switched on again at the start (not "Fill from left", that is only once)
        private void RestoreAutoMode()
        {
            _auto_new = spectrumSettings.autoNewOn;
            _scan_tuner = spectrumSettings.autoScanTuner >= 0 && spectrumSettings.autoScanTuner < _tuners ? spectrumSettings.autoScanTuner : -1;
            if (_auto_new || _scan_tuner >= 0)
                debug("Spectrum: automatic of the last run: " + (_auto_new ? "new stations" : "") + (_scan_tuner >= 0 ? " scan on tuner " + (_scan_tuner + 1) : ""));
        }

        // a change of the automatic is stored (checked once a second)
        private void RememberAutoMode()
        {
            if (spectrumSettings.autoNewOn != _auto_new || spectrumSettings.autoScanTuner != _scan_tuner)
            {
                spectrumSettings.autoNewOn = _auto_new;
                spectrumSettings.autoScanTuner = _scan_tuner;
                SaveAutoSettings();
            }
        }

        // once a second, after HoldStep
        private void AutoMenuStep()
        {
            RememberAutoMode();

            if (QuickTuneActive || DateTime.Now < autotune_start)
                return;

            List<signal.Sig> signals = CurrentSignals();
            FollowNotchStep(signals);
            DeadStationStep(signals);
            GoneStationStep(signals);
            NewStationStep(signals);
            ScanStep(signals);
        }

        private const int GoneSeconds = 30;     // a station that is away so long frees its tuner
        private readonly DateTime[] _gone_since = new DateTime[MaxTuners];  // MinValue = the station is there

        // "New stations get a tuner" also gives tuners back: without a lock and without a signal at its frequency a tuner
        // is stopped. Running ones are not moved. Not those tuned by hand, scanning, recording or streaming.
        private void GoneStationStep(List<signal.Sig> signals)
        {
            DateTime now = DateTime.Now;

            for (int rx = 0; rx < _tuners && rx < tuner_state.Length; rx++)
            {
                TunerState state = tuner_state[rx];
                // no signal at all: the spectrum is missing, not the station
                bool gone = _auto_new && signals.Count > 0 && !state.stopped && state.frequency > 0 && !_held[rx] && rx != _scan_tuner
                    && TunerPinned?.Invoke(rx) != true && !TunerLocked(rx)
                    && !signals.Any(s => Covers(s, rx_blocks[rx, 0]) || Math.Abs(state.frequency - s.frequency) < Math.Max(SameStationMHz, s.sr / 2));

                if (!gone)
                    _gone_since[rx] = DateTime.MinValue;
                else if (_gone_since[rx] == DateTime.MinValue)
                    _gone_since[rx] = now;
                else if ((now - _gone_since[rx]).TotalSeconds > GoneSeconds)
                {
                    _gone_since[rx] = DateTime.MinValue;
                    debug("Spectrum: station " + state.frequency.ToString("0.000", CultureInfo.InvariantCulture) + " MHz gone, tuner " + (rx + 1) + " is free");
                    StopByProgram(rx);
                }
            }
        }

        private void NewStationStep(List<signal.Sig> signals)
        {
            if (!_auto_new)
                return;

            List<signal.Sig> stations = Stations(signals, NewBeacon);
            List<signal.Sig> before = _last_stations;
            _last_stations = stations;

            if (Enumerable.Range(0, _tuners).Count(i => !TunerFree(i)) >= (TunerLimit?.Invoke() ?? _tuners))
                return;

            foreach (signal.Sig s in stations)
            {
                // seen a second ago with the same symbol rate: not a blip and not a half measured one
                if (Taken(s) || Dead(s) || StoppedByUser(s) || !before.Any(o => Covers(s, o.fft_centre) && Math.Abs(o.sr - s.sr) < 0.0005f))
                    continue;

                int rx = Enumerable.Range(0, _tuners).Cast<int?>().FirstOrDefault(i => i != _scan_tuner && !_held[i.Value]
                    && TunerFree(i.Value) && DateTime.Now >= _blocked_until[i.Value]) ?? -1;
                if (rx < 0)
                    return;     // all taken: nothing is taken away

                debug("Spectrum: new station " + s.frequency.ToString("0.000", CultureInfo.InvariantCulture) + " MHz to tuner " + (rx + 1));
                TuneToSignal(rx, s);
                _auto_since[rx] = DateTime.Now;
                return;         // one tuner per second
            }
        }

        private void ScanStep(List<signal.Sig> signals)
        {
            int rx = _scan_tuner;
            if (rx < 0 || rx >= _tuners)
                return;

            TunerState state = tuner_state[rx];
            double seconds = (DateTime.Now - _scan_since).TotalSeconds;
            bool there = rx_blocks[rx, 0] > 0 && signals.Any(s => Covers(s, rx_blocks[rx, 0]));
            if (seconds < spectrumSettings.autoTuneTimeValue && (there || seconds < 5))
                return;

            // the next station to the right that no other tuner has, after the last one the first again
            List<signal.Sig> open = Stations(signals, ScanBeacon).Where(s => !Taken(s) && !StoppedByUser(s)).ToList();
            if (open.Count == 0)
                return;

            signal.Sig next = open.FirstOrDefault(s => s.frequency > state.frequency + 0.02);
            if (next.frequency <= 0)
                next = open[0];

            _scan_since = DateTime.Now;
            if (there && !state.stopped && Math.Abs(next.frequency - state.frequency) < 0.02)
                return;         // the only one, it is on it already

            TuneToSignal(rx, next);
        }
    }
}
