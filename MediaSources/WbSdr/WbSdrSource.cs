// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 DH1RK
// Additional attribution term under section 7(b) of the GNU GPL v3: see ADDITIONAL-TERMS.md in this folder.
// Parts follow the WinterHill source of OpenReceiver, those keep the copyright of their authors.

using opentuner.MediaPlayers;
using opentuner.Utilities;
using Serilog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace opentuner.MediaSources.WbSdr
{
    // The WB SDR-Receiver (#323): a PlutoSDR compatible radio captures the whole wideband transponder and ot_sdr.dll splits the
    // capture into several receivers. Each of them is a tuner like those of the other sources.
    public partial class WbSdrSource : OTSource
    {
        public const int MaxTuners = WbSdrSettings.MaxTuners;
        public int Tuners { get; private set; }       // 1 .. 12: taken from the settings when connecting

        // Mixed tuners (#408, MixedSource): hardware tuners take places of the tuners of the SDR. Both are set before the connect.
        internal int FirstNumber;               // global number (0 = first) of the first tuner of the SDR
        internal int HardwarePlaces;            // tuners of the settings which hardware tuners take
        internal int TunerCountSetting => _settings.TunerCount;
        internal WbSdrRadioProfile RadioProfile => _settings.GetProfile();    // for the tuner table (#516)
        internal string RadioAddress => (_settings.SdrAddress ?? "").Trim();
        // tuner table: the places the hardware tuners had among the tuners of the settings are given up once
        internal void GiveUpPlaces(int places)
        {
            _settings.TunerCount = Math.Max(1, _settings.TunerCount - places);
            _settings.HardwareTuners = 0;
            _settingsManager.SaveSettings(_settings);
        }
        internal int HardwarePosition => _settings.HardwareTuners;          // 0 none, 1 the first numbers, 2 the last ones
        internal int HardwareWanted => Math.Min(_settings.HardwareTunerCount, _settings.TunerCount - 1);
        internal double LnbLoMHz => _settings.LnbOffset / 1000.0;

        internal class CaptureMode
        {
            public string Name;
            public double SampleRate;
            public int Bits;
        }

        private readonly WbSdrSettings _settings;
        private readonly SettingsManager<WbSdrSettings> _settingsManager;

        public override event SourceDataChange OnSourceData;

        private IntPtr _receiver = IntPtr.Zero;
        public override bool DeviceConnected => _receiver != IntPtr.Zero;

        private VideoChangeCallback _videoChangeCB;

        private TSThread[] _ts_threads;
        private readonly TSParserThread[] _ts_parsers = new TSParserThread[MaxTuners];     // for the TS Info tab

        public override TSAnalyzer GetTsAnalyzer(int device) => device >= 0 && device < MaxTuners ? _ts_parsers[device]?.Analyzer : null;
        private readonly int[] _null_percent = new int[MaxTuners];                        // share of null packets in the TS in percent, from the parser (#336)
        private CircularBuffer[] _received_ts;      // from the library to the TS thread
        private CircularBuffer[] _player_ts;        // from the TS thread to the media player
        private Thread[] _reader_threads;
        private volatile bool _reading;

        private readonly OTMediaPlayer[] _media_player = new OTMediaPlayer[MaxTuners];
        private readonly TSRecorder[] _recorders = new TSRecorder[MaxTuners];
        private readonly TSUdpStreamer[] _streamer = new TSUdpStreamer[MaxTuners];
        private bool _videoPlayersReady;
        private string _media_path;

        private readonly uint[] _frequency = new uint[MaxTuners];      // kHz, satellite frequency (incl. the LNB oscillator)
        private readonly uint[] _symbol_rate = new uint[MaxTuners];    // kS, 0 = tuner off
        private readonly bool[] _playing = new bool[MaxTuners];
        private readonly object _receiver_lock = new object();     // the spectrum is read from another thread while the receiver is closed (#334)

        public WbSdrSource()
        {
            _settingsManager = new SettingsManager<WbSdrSettings>(opentuner.MediaSources.Minitiouner.BoardTable.SettingsName("wbsdr_settings"));
            _settings = _settingsManager.LoadSettings(new WbSdrSettings());
            _settings.Normalize();
            Tuners = _settings.TunerCount;
        }

        public override string GetName()
        {
            return "WB SDR-Receiver";
        }

        public override string GetDescription()
        {
            return Tuners + " tuners from one SDR (receive only):" + Environment.NewLine +
                "PlutoSky, LibreSDR, PlutoSDR, RTL-SDR, SDRplay, Airspy, HackRF" + Environment.NewLine + Environment.NewLine +
                "WB SDR-Receiver by DH1RK - https://github.com/DH1RK/OpenReceiver" + Environment.NewLine +
                // the two lines below are required by OnAir (ADDITIONAL-TERMS.md of OnAir), keep them unchanged
                "Based on OnAir by Kristijonas Adomaitis - https://on-air.dev" + Environment.NewLine +
                "OnAir contributors: https://github.com/adswill/OnAir-SDR/blob/main/CONTRIBUTORS.md" + Environment.NewLine + Environment.NewLine +
                "Thank you to Kristijonas Adomaitis and to all OnAir contributors!" + Environment.NewLine;
        }

        public override string GetMoreInfoLink()
        {
            return "https://github.com/DH1RK/ot-sdr-core";
        }

        public override string GetDeviceName()
        {
            return _settings.GetProfile().Name.Split(',')[0] + " " + _settings.SdrAddress;
        }

        // connected: the live window of the SDR (it has a button for the settings), else the settings
        public override void ShowSettings()
        {
            if (_receiver != IntPtr.Zero)
                ShowLive();
            else
                ShowSettingsDialog();
        }

        public override string ConnectedSettingsText => "WB SDR Live";
        public override string ConnectedSetupText => "WB SDR Settings";
        public override string ConnectedTunerSetupText => "WB SDR Tuner Settings";
        public override bool VideoGridLocked => _settings.LockVideoGrid;

        public override void ShowTunerSetup()
        {
            ShowTunerSettingsDialog(null);
        }

        // the owner of the dialogs, they are centred on it: the active window (the application, or its tuner table, #516),
        // else the main window
        private static System.Windows.Forms.IWin32Window MainWindow() => Form.ActiveForm ?? Application.OpenForms.OfType<MainForm>().FirstOrDefault();

        private void ShowTunerSettingsDialog(System.Windows.Forms.IWin32Window owner)
        {
            using (var tunerForm = new WbSdrTunerSettingsForm(_settings))
            {
                if (tunerForm.ShowDialog(owner ?? MainWindow()) == DialogResult.OK)
                    _settingsManager.SaveSettings(_settings);
            }
        }

        public override void ShowSetup()
        {
            ShowSettingsDialog();
        }

        // While connected the window stands where WB SDR Live stands (top right of the tuner properties) and remembers
        // where it was moved to; before that it is centred on the screen.
        // the radio, address, rate and width the receiver was opened with: a change of them applies at the next connect only
        private string _opened_with;

        private string SettingsOfRadio()
        {
            WbSdrRadioProfile profile = _settings.GetProfile();
            return profile.Id + "|" + _settings.SdrAddress.Trim() + "|" + _settings.SampleRateMsps.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "|"
                + profile.WidthFor(_settings.SampleBits).Bits + "|" + _settings.LnbOffset + "|" + _settings.LnbSupply + "|" + _settings.LnbSupplyOutput + "|" + _settings.LnbSupplyBoard + "|" + _settings.LnbSupplyDisplay;
        }

        // The LNB supply of a MiniTiouner board (settings): on before the SDR starts, off again when the source is closed
        private readonly LnbSupplyBoard _lnb_supply = new LnbSupplyBoard();
        internal string LnbSupplyText { get; private set; } = "-";

        private void SwitchLnbSupply()
        {
            if (_settings.LnbSupply == LnbSupplyBoard.Off)
            {
                LnbSupplyText = "-";
                return;
            }

            string volt = _settings.LnbSupply == LnbSupplyBoard.Volt18 ? "18 V" : "13 V";
            string output = "LNB-" + (_settings.LnbSupplyOutput == 1 ? "B" : "A");
            string failed = _lnb_supply.Open(_settings.LnbSupplyBoard, _settings.LnbSupplyOutput, _settings.LnbSupply, _settings.LnbSupplyDisplay, _settings.GetProfile().Name);
            LnbSupplyText = failed == null ? volt + " on " + output : "not on: " + failed;
            if (failed != null)
                Log.Warning("WB SDR: LNB supply (" + volt + ", " + output + ") " + LnbSupplyText);
        }

        private void ShowSettingsDialog()
        {
            using (var settingsForm = new WbSdrSettingsForm(_settings, ShowTunerSettingsDialog))
            {
                // the dialogs of the WB SDR open in the middle of the application, not of the screen
                bool changed = settingsForm.ShowDialog(MainWindow()) == DialogResult.OK;

                if (changed)
                    _settingsManager.SaveSettings(_settings);

                if (changed && _receiver != IntPtr.Zero)
                    ApplySpectrumServer();

                if (changed && _receiver != IntPtr.Zero && _opened_with != null && _opened_with != SettingsOfRadio())
                    MessageBox.Show("The new radio settings (SDR, address, sample rate, width) apply the next time you connect. The receiver keeps running with the old ones until then.",
                        "WB SDR-Receiver", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        // Changes the gain of the radio while the receiver runs (#325): in dB, -1 = the AGC of the radio. false: the radio refused it.
        internal bool SetGain(int gain)
        {
            lock (_receiver_lock)
            {
                if (_receiver == IntPtr.Zero)
                    return false;

                int result = OtSdrNative.ots_set_gain(_receiver, gain >= 0 ? gain : -1);
                if (result != OtSdrNative.Ok)
                {
                    Log.Warning("WB SDR: the gain " + gain + " was refused (" + result + ")");
                    return false;
                }
            }

            _settings.Gain = gain;
            _settingsManager.SaveSettings(_settings);
            Log.Information("WB SDR: gain " + (gain >= 0 ? gain + " dB" : "automatic"));
            return true;
        }

        // what the capture runs with: the sample rate and width of the settings (#365)
        private CaptureMode Capture
        {
            get
            {
                WbSdrRadioProfile profile = _settings.GetProfile();
                return new CaptureMode
                {
                    Name = _settings.SampleRateMsps.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " MS/s, " + profile.WidthFor(_settings.SampleBits).Name,
                    SampleRate = _settings.SampleRateMsps * 1e6,
                    Bits = _settings.SampleBits,
                };
            }
        }

        public override int Initialize(VideoChangeCallback VideoChangeCB, Control Parent)
        {
            _videoChangeCB = VideoChangeCB;
            _parent = Parent;
            Tuners = _settings.TunerCount - HardwarePlaces;

            if (!OtSdrNative.TryLoad(out string why) || !OpenReceiver(out why))
            {
                Log.Error("WB SDR: " + why);
                MessageBox.Show(why, GetName(), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return -1;
            }

            // the spectrum display can take the spectrum of the receiver (#334); rate and centre are those of the capture
            double sample_rate_mhz = Capture.SampleRate / 1e6;
            _opened_rate_mhz = sample_rate_mhz;
            SpectrumSetup.ReceiverFeedFactory = setup =>
            {
                // the centre is the one of the window now: it may have been moved since the receiver was opened
                double center_if_mhz = ((double)_settings.CenterFrequency - _settings.LnbOffset) / 1000.0;
                _spectrum_feed = new WbSdrSpectrumFeed(GetSpectrum, sample_rate_mhz, center_if_mhz, setup.LnbLoMHz, setup.IioAverageSeconds, setup.IioSmoothBins,
                                                      _settings.CompensateFilterDroop && _settings.GetProfile().Library == "pluto");
                return _spectrum_feed;
            };

            ApplySpectrumServer();

            // the window of the capture for the spectrum display (#365): shown when the radio takes less than the whole band, the user can move it.
            // A PlutoSky / LibreSDR over the network takes the whole band: nothing to show, nothing to move.
            SpectrumSetup.ReceiverWindow = () => _settings.GetProfile().Id == "plutonet" && Capture.SampleRate >= 9e6 ? null :
                new SpectrumSetup.ReceiverWindowInfo { CenterMHz = _settings.CenterFrequency / 1000.0, WidthMHz = Capture.SampleRate / 1e6 };
            SpectrumSetup.MoveReceiverWindow = centre_mhz => MoveWindow(centre_mhz);
            SpectrumSetup.ReceiverInfo = () => (Capture.SampleRate / 1e6).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " MS/s, "
                                              + (_radio_sample_bits > 0 ? _radio_sample_bits : (_settings.SampleBits > 0 ? _settings.SampleBits : 16)) + " bit";

            _ts_threads = new TSThread[Tuners];
            _received_ts = new CircularBuffer[Tuners];
            _player_ts = new CircularBuffer[Tuners];
            _reader_threads = new Thread[Tuners];
            _reading = true;

            for (int c = 0; c < Tuners; c++)
            {
                int tuner = c;

                _playing[c] = false;
                _received_ts[c] = new CircularBuffer(GlobalDefines.CircularBufferStartingCapacity);
                _player_ts[c] = new CircularBuffer(GlobalDefines.CircularBufferStartingCapacity);

                _ts_threads[c] = new TSThread(_player_ts[c], () => _received_ts[tuner].Clear(),
                    (ref byte[] data, ref uint data_read) => ReadTS(tuner, data, ref data_read), "WB SDR TS" + c);
                new Thread(_ts_threads[c].worker_thread) { IsBackground = true }.Start();
                ApplyPidFilter(c);

                // TS parser for the TS Info tab (the service name itself comes from the receiver library)
                _ts_parsers[c] = new TSParserThread(ts_status =>
                {
                    _tsinfo_views[tuner]?.SetService(ts_status.ServiceName, ts_status.ServiceProvider);
                    _null_percent[tuner] = (int)ts_status.NullPacketsPerc;
                }, "tuner " + (FirstNumber + tuner + 1));
                _ts_threads[c].RegisterTSConsumer(_ts_parsers[c].parser_ts_data_queue);
                new Thread(_ts_parsers[c].worker_thread) { IsBackground = true }.Start();
            }

            BuildSourceProperties();

            for (int c = 0; c < Tuners; c++)
            {
                Tune(c, _settings.DefaultFrequency[c], _settings.DefaultSR[c]);

                int tuner = c;
                _reader_threads[c] = new Thread(() => ReaderThread(tuner)) { IsBackground = true, Name = "WB SDR reader " + c };
                _reader_threads[c].Start();
            }

            StartStatusTimer();

            return Tuners;
        }

        private bool OpenReceiver(out string why)
        {
            why = null;
            CaptureMode capture = Capture;

            // where the radio is: a PlutoSDR by its IP address, the others as the driver of the library takes it (device number, host:port)
            WbSdrRadioProfile profile = _settings.GetProfile();
            string address = _settings.SdrAddress.Trim();
            var uri = new byte[128];
            byte[] text = Encoding.ASCII.GetBytes(profile.Library == "pluto" ? "ip:" + address : address);
            Array.Copy(text, uri, Math.Min(text.Length, uri.Length - 1));
            var radio = new byte[16];
            byte[] kind = Encoding.ASCII.GetBytes(profile.Library);
            Array.Copy(kind, radio, Math.Min(kind.Length, radio.Length - 1));

            var config = new OtSdrNative.Config
            {
                sample_rate = capture.SampleRate,
                center_freq = _settings.CenterFrequency * 1000.0,
                lnb_lo = _settings.LnbOffset * 1000.0,
                gain_db = _settings.Gain,
                sample_bits = capture.Bits,
                use_gpu = _settings.UseGpu ? 1 : 0,
                uri = uri,
                radio = radio,
            };

            _opened_with = profile.Id + "|" + _settings.SdrAddress.Trim() + "|" + _settings.SampleRateMsps.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "|" + capture.Bits + "|" + _settings.LnbOffset
                + "|" + _settings.LnbSupply + "|" + _settings.LnbSupplyOutput + "|" + _settings.LnbSupplyBoard;
            Log.Information("WB SDR: opening " + profile.Name + " " + _settings.SdrAddress + ", " + capture.Name + ", centre " + _settings.CenterFrequency +
                            " kHz, LNB oscillator " + _settings.LnbOffset + " kHz, gain " + _settings.Gain);

            SwitchLnbSupply();

            var error = new byte[512];
            _receiver = OtSdrNative.ots_create(ref config, error, error.Length);

            if (_receiver != IntPtr.Zero)
                return true;

            _lnb_supply.Close();

            why = "The SDR at " + _settings.SdrAddress + " could not be opened: " + OtSdrNative.Text(error);
            return false;
        }

        // Fetches the transport stream of one tuner from the library. It is only passed on while the video of the tuner runs.
        private void ReaderThread(int tuner)
        {
            var buffer = new byte[188 * 20];

            while (_reading)
            {
                int length = OtSdrNative.ots_read_ts(_receiver, tuner, buffer, buffer.Length, 100);

                if (length < 0)     // the tuner is off, or in AVM mode
                {
                    Thread.Sleep(100);
                    continue;
                }

                if (length == 0 || !_playing[tuner])
                    continue;

                for (int c = 0; c < length; c++)
                    _received_ts[tuner].Enqueue(buffer[c]);

                _ts_threads[tuner].NewDataPresent();
            }
        }

        private byte ReadTS(int tuner, byte[] data, ref uint data_read)
        {
            // Never read more than the caller's buffer holds, so the caller can detect leftover data (more_data)
            int read = Math.Min(_received_ts[tuner].Count, data.Length);

            for (int c = 0; c < read; c++)
                data[c] = _received_ts[tuner].Dequeue();

            data_read = (uint)read;
            return 0;
        }

        public override void SetFrequency(int device, uint frequency, uint symbol_rate, bool offset_included)
        {
            // the tuner state belongs to the UI thread, which also reads the status
            if (_parent != null && _parent.InvokeRequired)
            {
                _parent.BeginInvoke(new Action(() => SetFrequency(device, frequency, symbol_rate, offset_included)));
                return;
            }

            Tune(device, offset_included ? frequency : frequency + _settings.LnbOffset, symbol_rate);
        }

        // frequency: kHz incl. the LNB oscillator, symbol_rate: kS, 0 switches the tuner off
        private void Tune(int device, uint frequency, uint symbol_rate)
        {
            if (_receiver == IntPtr.Zero || device < 0 || device >= Tuners)
                return;

            Log.Information("WB SDR: tuner " + (FirstNumber + device + 1) + " to " + frequency + " kHz, " + symbol_rate + " kS");
            _last_service_name[device] = _last_service_provider[device] = "";      // of the station before

            // the video and the service name still belong to the old signal
            SignalLost(device);

            _frequency[device] = frequency;
            _symbol_rate[device] = symbol_rate;
            RememberTune(device, frequency, symbol_rate);
            ShowRequested(device);

            // a signal outside the window: the window moves to it (as little as needed), the tuners that then lose their signal are set off (#365)
            // (the automatic tuning does not move it: it only takes signals that are inside)
            if (symbol_rate > 0 && !SpectrumSetup.AutoTuning && !Fits(frequency, symbol_rate, _settings.CenterFrequency, Capture.SampleRate / 1000.0))
                MoveWindowTo(frequency, symbol_rate);

            if (!IsAvm(device))
                OtSdrNative.ots_set_standard(_receiver, device, StandardHint(device, frequency));
            int result = SetChannel(device);
            _refused[device] = null;

            if (result != OtSdrNative.Ok)
            {
                _refused[device] = result == OtSdrNative.ErrorWindow ? "Outside the capture" : "Not possible";
                Log.Warning("WB SDR: tuner " + (FirstNumber + device + 1) + " refused (" + result + "): " + _refused[device]);
                StopAvm(device);
                OtSdrNative.ots_set_channel(_receiver, device, 0, 0);   // the old channel would keep running
            }

            UpdateTuner(device);
        }

        // the tuner is set off by the correction of the reference (ppm of the tuner frequency); the displayed frequency stays the nominal one
        private int SetChannel(int device)
        {
            double correction_hz = _settings.FreqCorrectionPpm * ((double)_frequency[device] - _settings.LnbOffset) / 1000.0;
            double frequency_hz = _frequency[device] * 1000.0 + correction_hz;

            StopAvm(device);
            _auto_since[device] = DateTime.UtcNow;
            if (IsAvm(device) && _symbol_rate[device] > 0)
                return StartAvm(device, frequency_hz);

            return OtSdrNative.ots_set_channel(_receiver, device, frequency_hz, _symbol_rate[device] * 1000.0);
        }

        // ---- AVM (#556): the tuner takes the samples of its channel from the library and receives them with AVM
        private const int AvmMode = 3;
        private readonly Avm.AvmChannel[] _avm = new Avm.AvmChannel[MaxTuners];

        private bool IsAvm(int device) => _settings.DvbMode != null && _settings.DvbMode.Length > device && _settings.DvbMode[device] == AvmMode;

        private int StartAvm(int device, double frequency_hz)
        {
            var (mode, width, modulation) = Avm.AvmModes.Valid(_settings.AvmMode[device], _settings.AvmWidth[device], _settings.AvmModulation[device]);
            int result = OtSdrNative.ots_set_iq_channel(_receiver, device, frequency_hz, Avm.AvmModes.TapRate(width));
            if (result != OtSdrNative.Ok)
                return result;

            var channel = new Avm.AvmChannel(_receiver, device, mode, width, modulation, () => _playing[device], data => AvmOutput(device, data));

            if (!channel.Start(out string why))
            {
                Log.Warning("WB SDR: tuner " + (FirstNumber + device + 1) + ": " + why);
                channel.Dispose();
                return OtSdrNative.ErrorReceiver;
            }

            Log.Information("WB SDR: tuner " + (FirstNumber + device + 1) + " AVM " + mode + " " + width + " kHz " + modulation);
            channel.StartInput();
            _avm[device] = channel;
            return OtSdrNative.Ok;
        }

        // the transport stream AVM's picture and sound became, on the thread of the channel
        private void AvmOutput(int device, byte[] data)
        {
            if (!_playing[device])
                return;

            foreach (byte value in data)
                _received_ts[device].Enqueue(value);
            _ts_threads[device].NewDataPresent();
        }

        // ---- RX mode Auto: a narrow signal without DVB is tried with AVM too, by turns with DVB
        private const int AutoDvbSeconds = 8;           // so long DVB is searched first
        private const int AutoLostSeconds = 20;         // AVM found and then gone for so long: DVB again
        private const uint AutoMaxSymbolRate = 250;     // kS: AVM is not wider than 250 kHz
        private readonly Avm.AvmSearch[] _avm_search = new Avm.AvmSearch[MaxTuners];
        private readonly DateTime[] _auto_since = new DateTime[MaxTuners];     // DVB was set up, or AVM last had a lock

        private bool IsAuto(int device) => _settings.DvbMode == null || _settings.DvbMode.Length <= device || _settings.DvbMode[device] == 0;

        private void StartAvmSearch(int device)
        {
            if (!Avm.AvmNative.TryLoad(out _))
                return;

            double correction_hz = _settings.FreqCorrectionPpm * ((double)_frequency[device] - _settings.LnbOffset) / 1000.0;
            _avm_search[device] = new Avm.AvmSearch(_receiver, device, _frequency[device] * 1000.0 + correction_hz,
                                                    () => _playing[device], data => AvmOutput(device, data));
        }

        private void StopAvm(int device)
        {
            _avm_search[device]?.Dispose();
            _avm_search[device] = null;
            _avm[device]?.Dispose();
            _avm[device] = null;
        }

        private WbSdrSpectrumFeed _spectrum_feed;
        private WbSdrSpectrumServer _spectrum_server;
        private double _opened_rate_mhz;

        // the spectrum for other programs on this PC (#543), independent of what the spectrum display shows: started, stopped or
        // moved to another port as the settings say, at connect and at OK in the settings while connected
        private void ApplySpectrumServer()
        {
            _spectrum_server?.Stop();
            _spectrum_server = null;
            if (!_settings.ServeSpectrum)
                return;

            double sample_rate_mhz = _opened_rate_mhz;     // the settings may already say another rate for the next connect
            var defaults = new SpectrumSetup();
            double lnb_lo_mhz = _settings.LnbOffset / 1000.0;
            double center_if_mhz = ((double)_settings.CenterFrequency - _settings.LnbOffset) / 1000.0;
            // the outer 5 % of a capture on each side fall off in the filter of the radio: not seen rather than free
            var feed = new WbSdrSpectrumFeed(GetSpectrum, sample_rate_mhz, center_if_mhz, lnb_lo_mhz, defaults.IioAverageSeconds, defaults.IioSmoothBins,
                                             _settings.CompensateFilterDroop && _settings.GetProfile().Library == "pluto", sample_rate_mhz * 0.45, true);
            _spectrum_server = new WbSdrSpectrumServer(feed);
            _spectrum_server.Start(_settings.SpectrumServerPort);
        }

        // the whole signal (with its roll-off) lies inside the window: the same rule as in the library
        private static bool Fits(double frequency_khz, double symbol_rate_ks, double center_khz, double rate_khz)
        {
            return Math.Abs(frequency_khz - center_khz) + symbol_rate_ks * 1.35 / 2 <= rate_khz / 2;
        }

        // the window moves just so far that the signal fits in
        private void MoveWindowTo(uint frequency, uint symbol_rate)
        {
            double half = Capture.SampleRate / 2000.0;
            double signal_half = symbol_rate * 1.35 / 2 + 10;     // 10 kHz of room: the centre is a whole kHz and the signal must not be at the very edge
            double centre = _settings.CenterFrequency;
            double target = frequency + signal_half > centre + half ? frequency + signal_half - half : frequency - signal_half + half;
            // the centre lies on a multiple of 250 kHz (the grid of the 125 kS channels): rounded in the direction of the move, so the signal still fits
            target = target > centre ? Math.Ceiling(target / 250.0) * 250.0 : Math.Floor(target / 250.0) * 250.0;
            MoveWindow(target / 1000.0);
        }

        // Moves the window of the capture so that its centre is at this satellite frequency (MHz), as far as the band allows. The tuners whose
        // signal is still inside keep running (they lock again), the others are set off and come back when the window covers them again.
        // false: the window did not move.
        internal bool MoveWindow(double centre_mhz)
        {
            if (_parent != null && _parent.InvokeRequired)
            {
                bool moved = false;
                _parent.Invoke(new Action(() => moved = MoveWindow(centre_mhz)));
                return moved;
            }

            double rate_khz = Capture.SampleRate / 1000.0;
            double centre_khz = Math.Round(centre_mhz * 4.0) * 250.0;      // always on the 250 kHz grid
            centre_khz = Math.Max(10490500, Math.Min(10499500, centre_khz));      // the centre stays in the band, the window may reach over its edge
            if ((uint)centre_khz == _settings.CenterFrequency)
                return false;

            lock (_receiver_lock)
            {
                if (_receiver == IntPtr.Zero)
                    return false;

                int off = OtSdrNative.ots_set_center(_receiver, centre_khz * 1000.0);
                if (off < 0)
                {
                    Log.Warning("WB SDR: the window could not be moved to " + centre_khz + " kHz (" + off + ")");
                    return false;
                }
                Log.Information("WB SDR: window moved to " + centre_khz + " kHz, " + off + " tuner(s) lost their signal");
            }

            _settings.CenterFrequency = (uint)centre_khz;
            _settingsManager.SaveSettings(_settings);
            _spectrum_feed?.SetCenter((centre_khz - _settings.LnbOffset) / 1000.0);
            _spectrum_server?.SetCenter((centre_khz - _settings.LnbOffset) / 1000.0);

            for (int c = 0; c < Tuners; c++)
            {
                if (_symbol_rate[c] == 0)
                    continue;

                if (Fits(_frequency[c], _symbol_rate[c], centre_khz, rate_khz))
                {
                    if (_refused[c] != null && SetChannel(c) == OtSdrNative.Ok)
                        _refused[c] = null;     // it is covered again
                }
                else
                {
                    // the signal is not inside the window any more: the tuner stops, its picture goes and the mark in the spectrum too
                    _refused[c] = "Outside the capture";
                    SignalLost(c);
                    SpectrumSetup.ClearTunerMark?.Invoke(FirstNumber + c);
                }

                UpdateTuner(c);
            }

            return true;
        }

        // The standard the receiver searches: Auto looks for both, except in the wideband range of QO-100 (10491 to 10499.5 MHz) where only DVB-S2 is sent
        private int StandardHint(int device, uint frequency)
        {
            int mode = _settings.DvbMode != null && _settings.DvbMode.Length > device ? _settings.DvbMode[device] : 0;
            if (mode == 1 || mode == 2)
                return mode;

            return frequency >= 10491000 && frequency <= 10499500 ? 2 : 0;
        }

        public override long GetFrequency(int device, bool offset_included)
        {
            return (long)_frequency[device] - (offset_included ? 0 : (long)_settings.LnbOffset);
        }

        public override uint GetSymbolRate(int device)
        {
            return device >= 0 && device < Tuners ? _symbol_rate[device] : 0;
        }

        public override void StopTuner(int device)
        {
            if (!CanStopTuner(device))
                return;

            _tuner_properties[device].FlashStopButton("media_controls_" + device);
            Tune(device, _frequency[device], 0);
            RaiseTunerStopped(FirstNumber + device);
        }

        public override bool CanStopTuner(int device)
        {
            return _receiver != IntPtr.Zero && device >= 0 && device < Tuners;
        }

        public override void Close()
        {
            Log.Information("Closing WB SDR-Receiver Source");

            _settingsManager.SaveSettings(_settings);
            StopStatusTimer();

            for (int c = 0; c < Tuners; c++)      // before the library is closed: they read from it
                StopAvm(c);
            Avm.AvmConstellation.SwitchOff();
            CloseDetails();

            _reading = false;
            if (_reader_threads != null)
            {
                foreach (Thread reader in _reader_threads)
                    reader?.Join(1000);
            }

            for (int c = 0; c < Tuners; c++)
                _ts_parsers[c]?.Stop();

            if (_ts_threads != null)
            {
                foreach (TSThread ts_thread in _ts_threads)
                {
                    bool stopped = false;
                    ts_thread?.Stop(ref stopped);
                }
            }

            SpectrumSetup.ReceiverFeedFactory = null;
            SpectrumSetup.ReceiverWindow = null;
            SpectrumSetup.MoveReceiverWindow = null;
            SpectrumSetup.ReceiverInfo = null;
            _spectrum_feed = null;
            _spectrum_server?.Stop();
            _spectrum_server = null;

            if (_live_form != null && !_live_form.IsDisposed)
                _live_form.Close();

            lock (_receiver_lock)
            {
                if (_receiver != IntPtr.Zero)
                {
                    IntPtr receiver = _receiver;
                    _receiver = IntPtr.Zero;
                    OtSdrNative.ots_destroy(receiver);
                }
            }

            _lnb_supply.Close();
        }

        // The spectrum of the whole capture for the spectrum display (#334): the same samples as the tuners, no second connection to the radio.
        // Returns the number of bins, 0 while there is none (also when the receiver is closed).
        private int GetSpectrum(float[] db)
        {
            lock (_receiver_lock)
            {
                if (_receiver == IntPtr.Zero)
                    return 0;
                return OtSdrNative.ots_get_spectrum(_receiver, db, db.Length, out _);
            }
        }

        public override void ConfigureMediaPath(string MediaPath)
        {
            _media_path = MediaPath;
        }

        public override void ConfigureTSRecorders(List<TSRecorder> TSRecorders)
        {
            for (int c = 0; c < TSRecorders.Count && c < Tuners; c++)
                _recorders[c] = TSRecorders[c];
        }

        public override void ConfigureTSStreamers(List<TSUdpStreamer> TSStreamers)
        {
            for (int c = 0; c < TSStreamers.Count && c < Tuners; c++)
            {
                _streamer[c] = TSStreamers[c];

                // a steady UDP stream is on from the start
                if (_streamer[c].stream)
                    _tuner_properties[c]?.UpdateStreamButtonColor("media_controls_" + c, CommonFunctions.UdpActiveColor);
            }
        }

        public override void ConfigureVideoPlayers(List<OTMediaPlayer> MediaPlayers)
        {
            for (int c = 0; c < MediaPlayers.Count && c < Tuners; c++)
            {
                _media_player[c] = MediaPlayers[c];
                _media_player[c].onVideoOut += WbSdrSource_onVideoOut;
                ApplyAudio(c);
            }

            _videoPlayersReady = true;
        }

        private void ApplyAudio(int tuner)
        {
            _media_player[tuner].SetVolume(_settings.DefaultMuted[tuner] ? 0 : (int)_settings.DefaultVolume[tuner]);
            _media_player[tuner].SetBalance(_settings.DefaultBalance[tuner]);
            _tuner_properties[tuner]?.SetBalanceSupported("balance_slider_" + tuner, _media_player[tuner].SupportsBalance,
                _media_player[tuner].GetName() + " can't set the audio balance");
        }

        private void WbSdrSource_onVideoOut(object sender, MediaStatus e)
        {
            int tuner = ((OTMediaPlayer)sender).getID() - FirstNumber;

            ApplyAudio(tuner);
            UpdateMediaProperties(tuner, e);
        }

        public override void StartStreaming(int device)
        {
            _ts_threads?[device]?.start_ts();
        }

        public override void StopStreaming(int device)
        {
            _ts_threads?[device]?.stop_ts();
        }

        public override int GetVideoSourceCount()
        {
            return Tuners;
        }

        public override CircularBuffer GetVideoDataQueue(int device)
        {
            return _player_ts[device];
        }

        public override void RegisterTSConsumer(int device, CircularBuffer ts_buffer_queue)
        {
            _ts_threads[device].RegisterTSConsumer(ts_buffer_queue);
        }
    }
}
