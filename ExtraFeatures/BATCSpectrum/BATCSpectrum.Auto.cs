using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace opentuner.ExtraFeatures.BATCSpectrum
{
    // The automatic of the "Auto" menu (more than four tuners, #337), each action with its own choice for the beacon:
    // fill the tuners once from left to right, give every new station a free tuner, or let one tuner scan the stations.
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

        // tuned by hand: the automatic leaves the tuner alone until it is stopped
        public void HoldByHand(int rx)
        {
            if (rx < 0 || rx >= _held.Length)
                return;

            _held[rx] = true;
            if (rx == _scan_tuner)
                _scan_tuner = -1;
        }

        // the stations the automatic looks at, from left to right
        private List<signal.Sig> Stations(List<signal.Sig> signals, bool with_beacon)
        {
            return signals.Where(Labelled).Where(s => with_beacon || !signal.IsBeacon(s.frequency)).OrderBy(s => s.fft_centre).ToList();
        }

        // a station is taken while a tuner (other than the scanning one) has it
        private bool Taken(signal.Sig s)
        {
            for (int rx = 0; rx < _tuners && rx < tuner_state.Length; rx++)
            {
                if (rx != _scan_tuner && MarkerShown(rx) && Covers(s, rx_blocks[rx, 0]))
                    return true;
            }
            return false;
        }

        // once a second, after HoldStep
        private void AutoMenuStep()
        {
            if (!SlotMode || QuickTuneActive || DateTime.Now < autotune_start)
                return;

            List<signal.Sig> signals = CurrentSignals();
            NewStationStep(signals);
            ScanStep(signals);
        }

        private void NewStationStep(List<signal.Sig> signals)
        {
            if (!_auto_new)
                return;

            List<signal.Sig> stations = Stations(signals, NewBeacon);
            List<signal.Sig> before = _last_stations;
            _last_stations = stations;

            foreach (signal.Sig s in stations)
            {
                // seen a second ago with the same symbol rate: not a blip and not a half measured one
                if (Taken(s) || !before.Any(o => Covers(s, o.fft_centre) && Math.Abs(o.sr - s.sr) < 0.0005f))
                    continue;

                int rx = Enumerable.Range(0, _tuners).Cast<int?>().FirstOrDefault(i => i != _scan_tuner && !_held[i.Value]
                    && spectrumSettings.tuneMode[i.Value] == BATCSpectrumSettings.ModeManual && TunerFree(i.Value)) ?? -1;
                if (rx < 0)
                    return;     // all taken: nothing is taken away

                debug("Spectrum: new station " + s.frequency.ToString("0.000", CultureInfo.InvariantCulture) + " MHz to tuner " + (rx + 1));
                TuneToSignal(rx, s);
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
            List<signal.Sig> open = Stations(signals, ScanBeacon).Where(s => !Taken(s)).ToList();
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
