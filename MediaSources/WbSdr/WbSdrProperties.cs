// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 DH1RK
// Additional attribution term under section 7(b) of the GNU GPL v3: see ADDITIONAL-TERMS.md in this folder.
// Parts follow the WinterHill source of OpenReceiver, those keep the copyright of their authors.

using opentuner.MediaPlayers;
using opentuner.MediaSources.Minitiouner;
using opentuner.Utilities;
using Serilog;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace opentuner.MediaSources.WbSdr
{
    // Properties and TS Info tabs, status and media controls of the WB SDR-Receiver
    public partial class WbSdrSource
    {
        private Control _parent;

        private DynamicPropertyGroup _source_properties;
        private readonly DynamicPropertyGroup[] _tuner_properties = new DynamicPropertyGroup[MaxTuners];
        private ContextMenuStrip _contextMenu;
        private List<TunerControlForm> _tuner_forms;
        private List<StoredFrequency> _frequency_presets;

        // "TS Info" tab next to "Properties" (MainForm adds it via GetExtraTabs)
        private Panel _tsinfo_panel;
        private readonly TsInfoTunerView[] _tsinfo_views = new TsInfoTunerView[MaxTuners];

        // "Expert" tab (#336): constellation, MER gauge and the error counts of the receiver, two tuners per page
        private Panel _expert_panel;
        private readonly Panel[] _expert_pages = new Panel[MaxTuners / 2];
        private readonly ExpertTunerView[] _expert_views = new ExpertTunerView[MaxTuners];
        private readonly ulong[] _blocks_bad_before = new ulong[MaxTuners];
        private readonly float[] _constellation_buffer = new float[2 * 128];

        // "Special" tab (#336): frequency and symbol rate by digits, the symbol rate buttons and the memories, two tuners per page like the others
        private Panel _special_panel;
        private readonly Panel[] _special_pages = new Panel[MaxTuners / 2];
        private readonly FrequencyTunerView[] _frequency_views = new FrequencyTunerView[MaxTuners];

        // Two tuners per page, 1 and 2 or 3 and 4, the pair of the tuner that was selected last (click on its video). The video
        // fields lie side by side in the grid, in rows.
        private const int TunersPerPage = 2;
        private readonly Panel[] _property_pages = new Panel[MaxTuners / TunersPerPage];
        private readonly Panel[] _tsinfo_pages = new Panel[MaxTuners / TunersPerPage];

        private System.Windows.Forms.Timer _status_timer;
        private readonly DateTime[] _offset_logged = new DateTime[MaxTuners];     // when the carrier offset of a tuner was last written to the log (#325)
        private const int StatusIntervalMs = 250;
        private const int UnlockedPolls = 6;    // the video only stops after this many status polls without a lock

        private readonly string[] _refused = new string[MaxTuners];        // why the library did not take the tuner, else null
        private readonly string[] _reception_logged = new string[MaxTuners];
        private const double LeastHeaderMerDb = -4;     // QPSK 1/4, the most robust one, needs -2.4 dB
        private readonly int[] _unlocked_polls = new int[MaxTuners];

        private readonly string[] _last_service_name = Enumerable.Repeat("", MaxTuners).ToArray();
        private readonly string[] _last_service_provider = Enumerable.Repeat("", MaxTuners).ToArray();
        private readonly string[] _guide_station = new string[MaxTuners];     // whose station text the parser reads
        private readonly string[] _last_mer = Enumerable.Repeat("", MaxTuners).ToArray();
        private readonly string[] _last_margin = Enumerable.Repeat("", MaxTuners).ToArray();
        private readonly string[] _last_video_codec = Enumerable.Repeat("", MaxTuners).ToArray();
        private readonly string[] _last_audio_codec = Enumerable.Repeat("", MaxTuners).ToArray();

        public override bool VideoLayoutChoice { get { return true; } }

        public override bool VideoGridByColumns { get { return false; } }   // 1 2 3 on the top row, 4 5 6 below (#365)

        public override List<KeyValuePair<string, Control>> GetExtraTabs()
        {
            var tabs = new List<KeyValuePair<string, Control>>();

            if (_expert_panel != null)
                tabs.Add(new KeyValuePair<string, Control>("Expert", _expert_panel));

            if (_tsinfo_panel != null)
                tabs.Add(new KeyValuePair<string, Control>("TS Info", _tsinfo_panel));

            if (_special_panel != null)
                tabs.Add(new KeyValuePair<string, Control>("Special", _special_panel));

            if (_monitor_panel != null)
                tabs.Add(new KeyValuePair<string, Control>("Monitor", _monitor_panel));

            return tabs;
        }

        public override string GetSpecialTabTitle(int device)
        {
            return _special_panel != null ? "Special" : null;
        }

        public override string GetPropertiesTabTitle(int device)
        {
            return "Properties";
        }

        // With more than four tuners the tabs show two of them: the chosen one on top, the one chosen before it below.
        // Up to four they are shown in pairs (1-2, 3-4).
        private bool LastTwoTabs => Tuners > 4;
        private int PageCount => LastTwoTabs ? 1 : (Tuners + 1) / TunersPerPage;
        private int PageOf(int tuner) => LastTwoTabs ? 0 : tuner / TunersPerPage;
        private readonly int[] _shown_tuners = { 0, 1 };

        private void ShowLastTuner(int tuner)
        {
            if (!LastTwoTabs || tuner == _shown_tuners[0])
                return;

            _shown_tuners[1] = _shown_tuners[0];
            _shown_tuners[0] = tuner;
            ArrangeShownTuners();
        }

        private void ArrangeShownTuners()
        {
            if (!LastTwoTabs)
                return;

            for (int c = 0; c < Tuners; c++)
            {
                bool shown = c == _shown_tuners[0] || c == _shown_tuners[1];
                foreach (Control box in BoxesOf(c))
                    box.Visible = shown;
            }

            // docked to the top: the control with the highest index is on top
            foreach (int tuner in new[] { _shown_tuners[1], _shown_tuners[0] })
            {
                foreach (Control box in BoxesOf(tuner))
                    box.Parent?.Controls.SetChildIndex(box, box.Parent.Controls.Count - 1);
            }

            // the chosen tuner is seen at once, also in a tab that was scrolled down
            foreach (Panel page in new[] { _property_pages[0], _tsinfo_pages[0], _expert_pages[0], _special_pages[0] })
            {
                if (page != null)
                    page.AutoScrollPosition = Point.Empty;
            }
        }

        private IEnumerable<Control> BoxesOf(int tuner)
        {
            return new[] { _tuner_properties[tuner]?.Box, _tsinfo_views[tuner]?.Box, _expert_views[tuner]?.Box, _frequency_views[tuner]?.Box }
                .Where(box => box != null);
        }

        public override void SetTunerHighlight(int device, Color color)
        {
            if (device >= 0)
            {
                ShowLastTuner(device);
                ShowTunerPair(PageOf(device));
            }

            for (int c = 0; c < Tuners; c++)
            {
                Color tuner_color = c == device ? color : Color.Empty;
                _tuner_properties[c]?.SetHighlight(tuner_color);
                _tsinfo_views[c]?.SetHighlight(tuner_color);
                _frequency_views[c]?.SetHighlight(tuner_color);
                _expert_views[c]?.SetHighlight(tuner_color);
            }
        }

        private void ShowTunerPair(int pair)
        {
            for (int i = 0; i < _property_pages.Length; i++)
            {
                if (_property_pages[i] != null)
                    _property_pages[i].Visible = i == pair;
                if (_tsinfo_pages[i] != null)
                    _tsinfo_pages[i].Visible = i == pair;
                if (_special_pages[i] != null)
                    _special_pages[i].Visible = i == pair;
                if (_expert_pages[i] != null)
                    _expert_pages[i].Visible = i == pair;
            }
        }

        private static Panel NewPairPanel()
        {
            var panel = new Panel();
            panel.Dock = DockStyle.Fill;
            panel.AutoScroll = true;
            DarkTheme.DarkScrollBars(panel);
            return panel;
        }

        private void BuildSourceProperties()
        {
            _contextMenu = new ContextMenuStrip();
            _contextMenu.Opening += contextMenu_Opening;

            // the pages of the tuner pairs fill the panel, the group of the SDR docks above them (added after them)
            for (int page = 0; page < PageCount; page++)
            {
                _property_pages[page] = NewPairPanel();
                _parent.Controls.Add(_property_pages[page]);
            }

            for (int c = Tuners - 1; c >= 0; c--)
            {
                var group = new DynamicPropertyGroup("Tuner " + (FirstNumber + c + 1), _property_pages[PageOf(c)]);
                _tuner_properties[c] = group;
                group.setID(c);     // set this before creating any items
                group.OnSlidersChanged += OnSlidersChanged;
                group.OnMediaButtonPressed += OnMediaButtonPressed;
                group.AddItem("demodstate", "Demod State", Color.PaleVioletRed);
                group.AddPair("mer", "ber", "MER / BER");
                group.AddItem("cn_needed", "C/N needed");
                group.AddItem("rf_input_level", "RF Input Level");
                group.AddItem("frequency", "Requested Freq", _contextMenu);
                group.AddItem("carrier_offset", "Carrier Offset");
                group.AddPair("symbol_rate", "measured_sr", "SR / Measured", _contextMenu);
                group.AddPair("modcod", "roll_off", "Modcod / Roll-off");
                group.AddItem("signal_note", "GSE / S2X Info");
                group.AddItem("service_name", "Service Name");
                group.SetValueBold("service_name");
                group.SetValueTextColor("service_name", Color.Orange);
                group.AddItem("service_name_provider", "Provider");
                group.AddPair("bitrate", "null_packets", "Bitrate / Null");
                group.AddItem("errors", "TS Errors");
                group.AddPair("video_codec", "video_resolution", "Codec / Resolution");
                group.AddItem("audio_info", "Audio Info");
                group.AddBalanceSlider("balance_slider_" + c, "Balance");
                group.AddSlider("volume_slider_" + c, "Volume", 0, 200);
                group.AddMediaControls("media_controls_" + c, "Media Controls");
                group.UseCompactTitles();

                // setting the sliders changes the settings, so they are restored afterwards
                uint volume = _settings.DefaultVolume[c];
                bool muted = _settings.DefaultMuted[c];
                _previous_volume[c] = (int)volume;
                group.UpdateValue("balance_slider_" + c, _settings.DefaultBalance[c].ToString());
                group.UpdateValue("volume_slider_" + c, muted ? "0" : volume.ToString());
                _settings.DefaultVolume[c] = volume;
                _settings.DefaultMuted[c] = muted;
                group.UpdateMuteButtonColor("media_controls_" + c, muted ? Color.PaleVioletRed : Color.Transparent);
            }

            // "TS Info" tab: the view stacks itself by the order of creation: first tuner on top
            _tsinfo_panel = new Panel();
            _tsinfo_panel.Dock = DockStyle.Fill;
            for (int page = 0; page < PageCount; page++)
            {
                _tsinfo_pages[page] = NewPairPanel();
                _tsinfo_panel.Controls.Add(_tsinfo_pages[page]);
            }
            for (int c = 0; c < Tuners; c++)
            {
                int tuner = c;
                _tsinfo_views[c] = new TsInfoTunerView("Tuner " + (FirstNumber + c + 1), _tsinfo_pages[PageOf(c)], () => _ts_parsers[tuner]);
            }

            // "Expert" tab, built like the TS Info tab (the views stack by the order of creation: the first tuner on top)
            _expert_panel = new Panel();
            _expert_panel.Dock = DockStyle.Fill;
            for (int page = 0; page < PageCount; page++)
            {
                _expert_pages[page] = NewPairPanel();
                _expert_panel.Controls.Add(_expert_pages[page]);
            }
            for (int c = 0; c < Tuners; c++)
            {
                _expert_views[c] = new ExpertTunerView("Tuner " + (FirstNumber + c + 1), _expert_pages[PageOf(c)], false, true) { HistoryTuner = FirstNumber + c };
                _expert_views[c].AddStatusLeds(
                    ("LOCK", "Locked and decoding"),
                    ("HEADER", "Partly locked: the signal is found, not decoding yet"),
                    ("PILOTS", "The signal has pilots (DVB-S2)"),
                    ("VCM/ACM", "Variable or adaptive coding and modulation"),
                    ("INVERTED", "The spectrum of the signal is inverted (information, not an error)"),
                    ("GRAPHICS CARD", "The error correction runs on the graphics card"),
                    ("TS ERROR", "The transport stream lost packets (continuity counter)"),
                    ("ADC OVERLOAD", "The converter of the SDR reaches full scale: lower the gain"),
                    ("SAMPLES LOST", "Samples of the SDR got lost on the way to the PC"),
                    ("SHORT FRAMES", "DVB-S2 frames of 16200 instead of 64800 bits (information, not an error)"));
            }

            // "Special" tab, built like the TS Info tab
            _special_panel = new Panel();
            _special_panel.Dock = DockStyle.Fill;
            for (int page = 0; page < PageCount; page++)
            {
                _special_pages[page] = NewPairPanel();
                _special_panel.Controls.Add(_special_pages[page]);
            }
            for (int c = 0; c < Tuners; c++)      // the view stacks itself by the order of creation: first tuner on top
            {
                int tuner = c;
                var view = new FrequencyTunerView("Tuner " + (FirstNumber + c + 1), _special_pages[PageOf(c)], false, true, true, true, false, true);
                view.FrequencySelected += frequency => TuneByDigits(tuner, frequency, 0);
                view.SymbolRateSelected += rate => TuneByDigits(tuner, 0, rate);
                view.MemoryRecall += slot => RecallMemory(tuner, slot);
                view.MemoryStore += slot => StoreMemory(tuner, slot);
                view.DvbModeSelected += mode => SetDvbMode(tuner, mode);
                view.AvmSelected += (mode, width, modulation) => SetRxMode(tuner, AvmMode, mode, width, modulation);
                view.EnableAvm(_settings.AvmMode[c], _settings.AvmWidth[c], _settings.AvmModulation[c]);
                view.SetDvbMode((byte)(_settings.DvbMode != null && _settings.DvbMode.Length > c ? _settings.DvbMode[c] : 0));
                view.PidChoiceChanged += (auto, video, audio) => { if (SetPidChoice(tuner, auto, video, audio)) RestartVideo(tuner); };
                view.PidMemoryStore += (slot, video, audio) => StorePidMemory(slot, video, audio);
                view.PidMemoryRecall += slot => { if (RecallPidMemory(tuner, slot)) RestartVideo(tuner); };
                view.TrimChanged += (capture, correction) => SetFrequencyCorrection(correction);
                view.SetTrim(0, _settings.FreqCorrectionPpm);
                _frequency_views[c] = view;
                view.SetRequestedFrequency(_settings.DefaultFrequency[c] - Math.Min(_settings.DefaultFrequency[c], _settings.LnbOffset), _settings.LnbOffset);
                view.SetRequestedRate(_settings.DefaultSR[c]);
            }
            ShowMemories();
            ShowPidChoices();
            ShowPidMemories();
            ArrangeShownTuners();

            BuildMonitorTab();
            ShowTunerPair(0);

            _tuner_forms = new List<TunerControlForm>();
            for (int c = 0; c < Tuners; c++)
            {
                var tunerControl = new TunerControlForm(c, 0, 0, _settings.LnbOffset, this);
                tunerControl.OnTunerChange += TunerControl_OnTunerChange;
                _tuner_forms.Add(tunerControl);
            }
        }

        // The Special tab: frequency (kHz, without the LNB oscillator) or symbol rate (kS) typed in or picked, 0 = keep the one of the tuner
        private void TuneByDigits(int tuner, uint frequency, uint symbol_rate)
        {
            uint satellite = frequency > 0 ? frequency + _settings.LnbOffset : _frequency[tuner];
            uint rate = symbol_rate > 0 ? symbol_rate : (_symbol_rate[tuner] > 0 ? _symbol_rate[tuner] : 333);

            // the same again (a click on the active rate button, Enter in an unchanged field): tuning would start the channel from scratch and lose the lock
            if (satellite == _frequency[tuner] && rate == _symbol_rate[tuner])
                return;

            SetFrequency(tuner, satellite, rate, true);
            RaiseTunedByUser(FirstNumber + tuner, satellite, rate);
        }

        private static bool active_level(OtSdrNative.ChannelStatus status)
        {
            return status.active != 0 && status.level_dbfs > -199;
        }

        // What the Expert tab shows: the receiver reports no chip registers, so the view without them is used (as with Longmynd)
        private readonly ulong[] _cc_before = new ulong[MaxTuners];     // for the lamps of the Expert tab (#340)
        private readonly ulong[] _lost_before = new ulong[MaxTuners];
        private readonly ulong[] _cc_at_lock = new ulong[MaxTuners];      // the counters when the tuner was last without a lock
        private readonly ulong[] _lost_at_lock = new ulong[MaxTuners];
        private const int UnlockedLogSeconds = 5;
        private readonly DateTime[] _unlocked_log_at = new DateTime[MaxTuners];
        private readonly ulong[] _unlocked_log_lost = new ulong[MaxTuners];

        private void UpdateExpert(int c, OtSdrNative.ChannelStatus status, bool locked, bool header, double cn_needed)
        {
            bool seen = locked || header;
            bool dvbs2 = seen && status.standard >= 2;
            bool dvbs = seen && status.standard == 1;

            // the symbols as signed bytes, unit mean power at 50
            byte[,] constellation = null;
            if (seen)
            {
                int points = OtSdrNative.ots_get_constellation(_receiver, c, _constellation_buffer, _constellation_buffer.Length / 2);
                if (points > 0)
                {
                    constellation = new byte[points, 2];
                    for (int n = 0; n < points; n++)
                    {
                        constellation[n, 0] = unchecked((byte)(sbyte)Math.Max(-127, Math.Min(127, Math.Round(_constellation_buffer[n * 2] * 50))));
                        constellation[n, 1] = unchecked((byte)(sbyte)Math.Max(-127, Math.Min(127, Math.Round(_constellation_buffer[n * 2 + 1] * 50))));
                    }
                }
            }

            // frames that could not be decoded since the last poll: the bar of the LDPC errors
            ulong bad_now = status.blocks_bad;
            uint bad_new = (uint)Math.Min(65535UL, bad_now >= _blocks_bad_before[c] ? bad_now - _blocks_bad_before[c] : 0);
            _blocks_bad_before[c] = bad_now;

            string errors = dvbs
                ? "Reed-Solomon:  corrected " + status.rs_corrected.ToString("N0") + ",  failed " + status.rs_failed.ToString("N0")
                : "BCH:  fixed or clean " + status.bch_ok.ToString("N0") + ",  bad " + status.bch_bad.ToString("N0");

            // the RF gauge shows the level at the input of the radio (the same as RF Input Level, not calibrated: dB and not dBm), no AGC2 and no LNA
            bool level_known = active_level(status) && _radio_gain > -999;
            double level = level_known ? status.level_dbfs - _radio_gain + FilterDroopDb(c) : 0;
            _expert_views[c].UpdateBasic(dvbs2, dvbs, level, level_known, seen ? status.mer_db : 0, cn_needed, constellation,
                                         locked ? status.lock_seconds * 1000.0 : -1, status.pre_fec_ber > 0 ? (uint)Math.Min(10000, status.pre_fec_ber * 10000) : 0,
                                         bad_new, errors, ushort.MaxValue, "-", level_known ? level.ToString("0.0") + " dB" : null,
                                         locked && dvbs2 ? (int)Math.Round(status.ldpc_iter_avg) : -1, locked ? status.carrier_snr_db : double.NaN);

            ExpertTunerView view = _expert_views[c];
            view.SetStatusLed(0, locked ? Color.LimeGreen : (Color?)null);
            view.SetStatusLed(1, !locked && status.active != 0 && status.state == 1 ? Color.Orange : (Color?)null);
            view.SetStatusLed(2, locked && dvbs2 && status.pilots != 0 ? Color.DodgerBlue : (Color?)null);
            view.SetStatusLed(3, locked && status.vcm != 0 ? Color.DodgerBlue : (Color?)null);
            view.SetStatusLed(4, locked && status.inverted != 0 ? Color.DodgerBlue : (Color?)null);
            view.SetStatusLed(5, locked && status.on_gpu != 0 ? Color.DodgerBlue : (Color?)null);
            view.SetStatusLed(6, locked && status.ts_cc_errors > _cc_before[c] ? Color.Red : (Color?)null, true);
            _cc_before[c] = status.ts_cc_errors;
            view.SetStatusLed(7, DateTime.UtcNow < _overload_until ? Color.Red : (Color?)null);
            view.SetStatusLed(8, status.lost_samples > _lost_before[c] ? Color.Red : (Color?)null, true);
            _lost_before[c] = status.lost_samples;
            view.SetStatusLed(9, locked && dvbs2 && status.frame_size == 2 ? Color.DodgerBlue : (Color?)null);
        }

        // The Expert tab with AVM (#556): constellation, MER and margin as with DVB; the counters are those of AVM's blocks.
        private void UpdateAvmExpert(int c, Avm.AvmChannel avm, OtSdrNative.ChannelStatus status, bool locked, double cn_needed)
        {
            ulong bad_now = (ulong)avm.BlocksBad;
            uint bad_new = (uint)Math.Min(65535UL, bad_now >= _blocks_bad_before[c] ? bad_now - _blocks_bad_before[c] : 0);
            _blocks_bad_before[c] = bad_now;

            bool level_known = status.level_dbfs > -199 && _radio_gain > -999;
            double level = level_known ? status.level_dbfs - _radio_gain + FilterDroopDb(c) : 0;
            uint ber = locked && avm.Ber > 0 ? (uint)Math.Min(10000, avm.Ber * 10000) : 0;

            ExpertTunerView view = _expert_views[c];
            view.UpdateBasic(locked, false, level, level_known, locked ? avm.Mer : 0, cn_needed, locked ? avm.Constellation : null,
                             -1, ber, bad_new, "Blocks:  good " + avm.BlocksOk.ToString("N0") + ",  bad " + avm.BlocksBad.ToString("N0"),
                             ushort.MaxValue, "-", level_known ? level.ToString("0.0") + " dB" : null,
                             // in the place of Viterbi: the errors in front of AVM's correction (it reports no LDPC iterations)
                             carrier_snr: locked ? avm.CarrierSnr : double.NaN,
                             verror_text: "BER (AVM):  " + (locked && !double.IsNaN(avm.Ber) ? (avm.Ber * 100).ToString("N2") + " %" : "-"));

            view.SetStatusLed(0, locked ? Color.LimeGreen : (Color?)null);
            foreach (int led in new[] { 1, 2, 3, 4, 5, 6, 9 })
                view.SetStatusLed(led, null);
            view.SetStatusLed(7, DateTime.UtcNow < _overload_until ? Color.Red : (Color?)null);
            view.SetStatusLed(8, status.lost_samples > _lost_before[c] ? Color.Red : (Color?)null, true);
            _lost_before[c] = status.lost_samples;
        }

        // DVB mode of one tuner (Auto, DVB-S only, DVB-S2 only): remembered, and the tuner starts again with it
        private void SetDvbMode(int tuner, byte mode)
        {
            if (_settings.DvbMode == null || _settings.DvbMode.Length < Tuners)
                _settings.DvbMode = new int[Tuners];

            if (_settings.DvbMode[tuner] == mode)
                return;

            _settings.DvbMode[tuner] = mode;
            _settingsManager.SaveSettings(_settings);
            Log.Information("WB SDR: RX mode tuner " + (FirstNumber + tuner + 1) + ": " + (mode == 1 ? "DVB-S" : mode == 2 ? "DVB-S2" : mode == AvmMode ? "AVM" : "Auto"));

            // the channel is set up again with it
            if (_symbol_rate[tuner] > 0)
                Tune(tuner, _frequency[tuner], _symbol_rate[tuner]);
        }

        // the video menu and the AVM row of the Special tab (#556)
        public override bool TryGetRxMode(int device, out int mode, out string avm_mode, out int width, out string modulation)
        {
            bool known = device >= 0 && device < Tuners;
            mode = known ? _settings.DvbMode[device] : 0;
            avm_mode = known ? _settings.AvmMode[device] : "S";
            width = known ? _settings.AvmWidth[device] : 40;
            modulation = known ? _settings.AvmModulation[device] : "QPSK";
            return known && _receiver != IntPtr.Zero;
        }

        public override void SetRxMode(int device, int mode, string avm_mode, int width, string modulation)
        {
            if (device < 0 || device >= Tuners)
                return;

            (avm_mode, width, modulation) = Avm.AvmModes.Valid(avm_mode, width, modulation);
            bool changed = _settings.AvmMode[device] != avm_mode || _settings.AvmWidth[device] != width || _settings.AvmModulation[device] != modulation;
            _settings.AvmMode[device] = avm_mode;
            _settings.AvmWidth[device] = width;
            _settings.AvmModulation[device] = modulation;
            _frequency_views[device]?.SetDvbMode((byte)mode);
            _frequency_views[device]?.SetAvm(avm_mode, width, modulation);

            if (_settings.DvbMode[device] != mode)
                SetDvbMode(device, (byte)mode);
            else if (changed && mode == AvmMode)
            {
                _settingsManager.SaveSettings(_settings);
                if (_symbol_rate[device] > 0)
                    Tune(device, _frequency[device], _symbol_rate[device]);
            }
        }

        private void UpdateAvmTuner(int c, Avm.AvmChannel avm, OtSdrNative.ChannelStatus status)
        {
            bool locked = avm.Locked;
            _locked_now[c] = locked;

            if (locked)
            {
                _unlocked_polls[c] = 0;
                if (!_playing[c])
                {
                    Log.Information("WB SDR: playing tuner " + (FirstNumber + c + 1) + " (AVM)");
                    _playing[c] = true;
                    _videoChangeCB?.Invoke(c + 1, true);
                }
            }
            else if (_playing[c] && ++_unlocked_polls[c] >= UnlockedPolls)
                SignalLost(c);

            string state = locked ? "Lock AVM" : "Hunting AVM";
            bool single_carrier = avm.Mode == "S" || avm.Mode == "SH";
            string modcod = avm.Mode + " " + avm.Width + " kHz " + avm.Modulation;
            double mer = locked ? avm.Mer : 0;
            string service = locked ? avm.Station : "";
            string video = avm.VideoSize.Length > 0 ? "Wavelet" : "";
            string bit_rate = (avm.LinkBitRate / 1000.0).ToString("0.0") + " kbit/s";

            _last_service_name[c] = service;
            // OpenTransmitter names itself in the AVM text message ("TX: ..."): the provider, as with DVB
            string provider = locked && avm.Message.StartsWith("TX: ", StringComparison.Ordinal) ? avm.Message.Substring(4).Trim() : "";
            _last_service_provider[c] = provider;
            _last_mer[c] = locked ? mer.ToString("0.0", CultureInfo.InvariantCulture) : "";
            _mer_locked[c] = locked;
            _mer_now[c] = mer;
            double needed = locked ? Avm.AvmThresholds.NeededMer(avm.Mode, avm.Width, avm.Modulation) : double.NaN;
            double margin = double.IsNaN(needed) ? 0 : mer - needed;
            _last_margin[c] = double.IsNaN(needed) ? "" : margin.ToString("0.0", CultureInfo.InvariantCulture);
            _last_video_codec[c] = locked ? video : "";
            _last_audio_codec[c] = locked ? avm.AudioCodec : "";

            string input_level = "-";
            if (status.level_dbfs > -199 && _radio_gain > -999)
            {
                double total = status.level_dbfs - _radio_gain + FilterDroopDb(c);
                input_level = total.ToString("0.0") + " dB  |  " + (total - 10.0 * Math.Log10(avm.Width / 1000.0)).ToString("0.0") + " dB/MHz";
            }

            // the Special tab: the carrier beside the tuned frequency; the scale is much finer than with DVB
            if (_frequency_views[c] != null)
            {
                int scale_hz = Math.Max(1000, avm.Width * 50);
                double local_khz = _frequency[c] > _settings.LnbOffset ? _frequency[c] - _settings.LnbOffset : 0;
                _frequency_views[c].UpdateAvm(locked, locked ? (int)Math.Round(avm.TapOffsetHz + avm.CarrierOffsetHz) : 0, -scale_hz, scale_hz, _frequency[c], local_khz);
            }

            DynamicPropertyGroup group = _tuner_properties[c];
            group.UpdateValue("demodstate", state);
            group.UpdateColor("demodstate", locked ? Color.PaleGreen : Color.PaleVioletRed);
            group.UpdateValue("mer", locked ? mer.ToString("N1") + " dB" : "-");
            group.UpdateValue("ber", locked && !double.IsNaN(avm.Ber) ? (avm.Ber * 100).ToString("0.000") + " %" : "-");
            group.UpdateValue("cn_needed", double.IsNaN(needed) ? "-" : needed.ToString("N1") + " dB [D " + margin.ToString("N1") + "]");
            group.UpdateBigLabel(double.IsNaN(needed) ? "" : "D" + margin.ToString("N1"));
            group.UpdateValue("rf_input_level", input_level);
            group.UpdateValue("frequency", _frequency[c].ToString("#,##0") + "  (" + GetFrequency(c, false).ToString("#,##0") + ") kHz");
            group.UpdateValue("carrier_offset", locked ? ((avm.TapOffsetHz + avm.CarrierOffsetHz) / 1000.0).ToString("N2") + " kHz" : "-");
            group.UpdateValue("symbol_rate", "AVM " + avm.Width + " kHz");
            group.UpdateValue("measured_sr", single_carrier ? (avm.Width / 1.25).ToString("0.#") + " KS" : "OFDM");
            group.UpdateValue("modcod", locked ? "AVM " + avm.Mode + " " + avm.Modulation + " LDPC 1/2" : "-");
            group.UpdateValue("roll_off", locked && single_carrier ? "0.25" : "-");
            group.UpdateValue("signal_note", locked && avm.Message.Length > 0 && provider.Length == 0 ? avm.Message : "-");
            group.UpdateValue("service_name", service);
            group.UpdateValue("service_name_provider", provider);
            group.UpdateValue("bitrate", locked ? bit_rate : "-");
            group.UpdateValue("null_packets", "-");
            group.UpdateValue("errors", locked ? avm.BlocksBad + " bad / " + avm.BlocksOk + " good blocks" : "-");
            group.UpdateValue("video_codec", locked ? video : "");
            group.UpdateValue("video_resolution", locked && video.Length > 0 ? avm.VideoSize + ", " + avm.FramesPerSecond.ToString("0.#") + " fps" : "");
            group.UpdateValue("audio_info", !locked || avm.AudioCodec.Length == 0 ? ""
                : avm.AudioCodec == "Codec2" ? "Codec2 3200, 8000 Hz, 1 CH" : "Opus, 48000 Hz, 1 CH");

            _tsinfo_views[c]?.SetLink(avm.LinkBitRate / 1000.0, avm.BitRates);
            if (_expert_views[c] != null)
                UpdateAvmExpert(c, avm, status, locked, needed);

            var source_data = new OTSourceData();
            source_data.avm = true;
            source_data.fec_manual = !IsAuto(c);
            source_data.pid_manual = _settings.PidAuto != null && _settings.PidAuto.Length > c && !_settings.PidAuto[c];
            source_data.video_number = c;
            source_data.frequency = _frequency[c];
            source_data.symbol_rate = (int)_symbol_rate[c];
            source_data.demod_locked = locked;
            source_data.demode_state = state;
            source_data.mer = mer;
            source_data.db_margin = margin;
            source_data.service_name = service;
            source_data.modcode = modcod;
            source_data.video_codec = _last_video_codec[c];
            source_data.audio_codec = _last_audio_codec[c];
            if (status.level_dbfs > -199 && _radio_gain > -999)
                source_data.input_level = status.level_dbfs - _radio_gain + FilterDroopDb(c);
            if (locked && !double.IsNaN(avm.Ber))
                source_data.ber = avm.Ber * 100;
            source_data.adc_peak = _radio_peak > -199 ? _radio_peak : double.NaN;
            source_data.lost_samples = _radio_lost;
            source_data.sample_warning = _settings.WarnMissingSamples ? _sample_warning : "";
            if (_media_player[c] != null)
            {
                source_data.volume = _media_player[c].GetVolume();
                source_data.balance = _media_player[c].GetBalance();
            }

            OnSourceData?.Invoke(c, source_data, "Tuner " + (FirstNumber + c + 1));
        }

        // ---- PID choice and PID memories (Special tab) ----
        // The choice of one tuner goes to the PID filter in front of its media player (the recorder, the UDP stream and the analysis keep the whole stream).
        private void ApplyPidFilter(int tuner)
        {
            TsPidFilter filter = _ts_threads?[tuner]?.PlayerFilter;
            if (filter == null)
                return;

            filter.Learn = true;   // PAT and PMTs are read in the automatic mode too

            if (_settings.PidAuto == null || _settings.PidAuto.Length <= tuner || _settings.PidAuto[tuner])
                filter.SetAutomatic();
            else
                filter.SetManual(PidAt(_settings.VideoPid, tuner), PidAt(_settings.AudioPid, tuner));
        }

        private static int PidAt(int[] pids, int tuner)
        {
            return pids != null && pids.Length > tuner ? pids[tuner] : 0;
        }

        // The video and audio PIDs the analysis found in the stream of each tuner (set about once a second by UpdateFoundPids).
        private readonly HashSet<int>[] _found_pid_sets = Enumerable.Range(0, MaxTuners).Select(i => new HashSet<int>()).ToArray();
        private readonly long[] _pid_scan_ticks = new long[MaxTuners];

        private HashSet<int> PidsReachingPlayer(int tuner, bool auto, int video_pid, int audio_pid)
        {
            if (auto)
                return new HashSet<int>(_found_pid_sets[tuner]);

            var pids = new HashSet<int>();
            if (video_pid > 0) pids.Add(video_pid);
            if (audio_pid > 0) pids.Add(audio_pid);
            return pids;
        }

        // A new PID choice: remembered, applied to the filter. true if what reaches the media player changes by it, so that the video has to start again.
        private bool SetPidChoice(int tuner, bool auto, int video_pid, int audio_pid)
        {
            bool old_auto = _settings.PidAuto == null || _settings.PidAuto.Length <= tuner || _settings.PidAuto[tuner];
            bool changes_stream = !PidsReachingPlayer(tuner, old_auto, PidAt(_settings.VideoPid, tuner), PidAt(_settings.AudioPid, tuner))
                .SetEquals(PidsReachingPlayer(tuner, auto, video_pid, audio_pid));

            if (_settings.PidAuto == null || _settings.PidAuto.Length < Tuners)
                _settings.PidAuto = Enumerable.Repeat(true, MaxTuners).ToArray();
            if (_settings.VideoPid == null || _settings.VideoPid.Length < Tuners)
                _settings.VideoPid = new int[MaxTuners];
            if (_settings.AudioPid == null || _settings.AudioPid.Length < Tuners)
                _settings.AudioPid = new int[MaxTuners];

            _settings.PidAuto[tuner] = auto;
            _settings.VideoPid[tuner] = video_pid;
            _settings.AudioPid[tuner] = audio_pid;
            Log.Information("WB SDR: PID choice tuner " + (FirstNumber + tuner + 1) + ": " + (auto ? "automatic" : "video " + video_pid + ", audio " + audio_pid) + (changes_stream ? "" : " (the stream stays as it is)"));
            _settingsManager.SaveSettings(_settings);
            ApplyPidFilter(tuner);
            return changes_stream;
        }

        // the video is stopped and starts again with the next status poll while the tuner is locked (the recorder and the UDP stream go on)
        private void RestartVideo(int tuner)
        {
            if (!_playing[tuner])
                return;

            _playing[tuner] = false;
            _videoChangeCB?.Invoke(tuner + 1, false);
        }

        private void ShowPidChoices()
        {
            for (int tuner = 0; tuner < Tuners; tuner++)
            {
                bool auto = _settings.PidAuto == null || _settings.PidAuto.Length <= tuner || _settings.PidAuto[tuner];
                _frequency_views[tuner]?.SetPidChoice(auto, PidAt(_settings.VideoPid, tuner), PidAt(_settings.AudioPid, tuner));
            }
        }

        private PidSlot PidMemoryAt(int slot)
        {
            if (_settings.PidMemory == null || slot < 0 || slot >= _settings.PidMemory.Length || slot >= WbSdrSettings.MemorySlots)
                return null;

            PidSlot memory = _settings.PidMemory[slot];
            return memory != null && memory.Used ? memory : null;
        }

        private string PidMemoryText(int slot)
        {
            PidSlot memory = PidMemoryAt(slot);
            return memory == null ? "empty" : "video PID " + memory.VideoPid + ", audio PID " + memory.AudioPid;
        }

        private void ShowPidMemories()
        {
            for (int tuner = 0; tuner < Tuners; tuner++)
                for (int slot = 0; slot < WbSdrSettings.MemorySlots; slot++)
                    _frequency_views[tuner]?.SetPidMemory(slot, PidMemoryAt(slot) != null, PidMemoryText(slot));
        }

        private void StorePidMemory(int slot, int video_pid, int audio_pid)
        {
            if (slot < 0 || slot >= WbSdrSettings.MemorySlots)
                return;

            if (_settings.PidMemory == null || _settings.PidMemory.Length < WbSdrSettings.MemorySlots)
            {
                var memory = new PidSlot[WbSdrSettings.MemorySlots];
                if (_settings.PidMemory != null)
                    Array.Copy(_settings.PidMemory, memory, _settings.PidMemory.Length);
                _settings.PidMemory = memory;
            }

            _settings.PidMemory[slot] = new PidSlot { Used = true, VideoPid = video_pid, AudioPid = audio_pid };
            Log.Information("WB SDR: PID memory P" + (slot + 1) + " stored: " + PidMemoryText(slot));
            _settingsManager.SaveSettings(_settings);
            ShowPidMemories();
        }

        // switches the tuner to the manual PID choice with the PIDs of the memory, false if the memory is empty or what reaches the player does not change
        private bool RecallPidMemory(int tuner, int slot)
        {
            PidSlot memory = PidMemoryAt(slot);
            if (memory == null)
                return false;

            Log.Information("WB SDR: PID memory P" + (slot + 1) + " recalled to tuner " + (FirstNumber + tuner + 1) + ": " + PidMemoryText(slot));
            bool changes_stream = SetPidChoice(tuner, false, memory.VideoPid, memory.AudioPid);
            ShowPidChoices();
            return changes_stream;
        }

        // the video and audio PIDs of the stream for the PID row of the Special tab, about once a second
        private void UpdateFoundPids(int tuner)
        {
            long now = Environment.TickCount64;
            if (now - _pid_scan_ticks[tuner] < 1000 || _ts_parsers[tuner] == null)
                return;

            _pid_scan_ticks[tuner] = now;

            var video = new List<int>();
            var audio = new List<int>();
            foreach (TSPidInfo pid in _ts_parsers[tuner].Analyzer.Get().Pids ?? new TSPidInfo[0])
            {
                if (pid.Category == 1)
                    video.Add(pid.Pid);
                else if (pid.Category == 2)
                    audio.Add(pid.Pid);
            }

            _found_pid_sets[tuner] = new HashSet<int>(video.Concat(audio));
            _frequency_views[tuner]?.SetFoundPids(video, audio);
        }

        // The correction of the reference in ppm (all tuners share the radio): every active tuner is tuned again, the sliders of the other tuners follow
        private void SetFrequencyCorrection(double ppm)
        {
            if (Math.Abs(ppm - _settings.FreqCorrectionPpm) < 0.001)
                return;

            _settings.FreqCorrectionPpm = ppm;
            _settingsManager.SaveSettings(_settings);
            Log.Information("WB SDR: frequency correction " + ppm.ToString("0.0", CultureInfo.InvariantCulture) + " ppm");

            for (int c = 0; c < Tuners; c++)
            {
                _frequency_views[c]?.SetTrim(0, ppm);
                if (_symbol_rate[c] > 0)
                    Tune(c, _frequency[c], _symbol_rate[c]);
            }
        }

        // what the Special tab shows of the tuner: called with every tuning (any thread)
        private void ShowRequested(int tuner)
        {
            var view = _frequency_views[tuner];
            if (view == null)
                return;

            uint lo = _frequency[tuner] > _settings.LnbOffset ? _frequency[tuner] - _settings.LnbOffset : 0;
            view.SetRequestedFrequency(lo, _settings.LnbOffset);
            view.SetRequestedRate(_symbol_rate[tuner]);
        }

        // ---- Memories M1 .. M7 of the Special tab ----
        private string MemoryText(int slot)
        {
            var memory = _settings.Memory != null && slot >= 0 && slot < _settings.Memory.Length ? _settings.Memory[slot] : null;
            if (memory == null || !memory.Used)
                return "empty";
            return ((memory.Frequency + memory.Offset) / 1000.0).ToString("0.000", CultureInfo.InvariantCulture) + " MHz, " + memory.SymbolRate + " kS";
        }

        private void ShowMemories()
        {
            for (int c = 0; c < Tuners; c++)
                for (int slot = 0; slot < WbSdrSettings.MemorySlots; slot++)
                    _frequency_views[c]?.SetMemory(slot, MemoryText(slot) != "empty", MemoryText(slot));
        }

        private void StoreMemory(int tuner, int slot)
        {
            if (slot < 0 || slot >= WbSdrSettings.MemorySlots || _symbol_rate[tuner] == 0)
                return;

            if (_settings.Memory == null || _settings.Memory.Length < WbSdrSettings.MemorySlots)
            {
                var memory = new MemorySlot[WbSdrSettings.MemorySlots];
                if (_settings.Memory != null)
                    Array.Copy(_settings.Memory, memory, _settings.Memory.Length);
                _settings.Memory = memory;
            }

            _settings.Memory[slot] = new MemorySlot
            {
                Used = true,
                Frequency = _frequency[tuner] - Math.Min(_frequency[tuner], _settings.LnbOffset),
                Offset = _settings.LnbOffset,
                SymbolRate = _symbol_rate[tuner]
            };

            Log.Information("WB SDR: memory M" + (slot + 1) + " stored from tuner " + (FirstNumber + tuner + 1) + ": " + MemoryText(slot));
            _settingsManager.SaveSettings(_settings);
            ShowMemories();
        }

        // the LNB oscillator of the source is the same for all tuners: the memory is tuned by the satellite frequency it was stored with
        private void RecallMemory(int tuner, int slot)
        {
            var memory = _settings.Memory != null && slot >= 0 && slot < _settings.Memory.Length ? _settings.Memory[slot] : null;
            if (memory == null || !memory.Used)
                return;

            Log.Information("WB SDR: memory M" + (slot + 1) + " recalled to tuner " + (FirstNumber + tuner + 1) + ": " + MemoryText(slot));
            uint satellite = memory.Frequency + memory.Offset;
            SetFrequency(tuner, satellite, memory.SymbolRate, true);
            RaiseTunedByUser(FirstNumber + tuner, satellite, memory.SymbolRate);
        }

        // frequency without the LNB oscillator, from the Tuner Control window
        private void TunerControl_OnTunerChange(int id, uint frequency)
        {
            // an unused tuner has no symbol rate yet
            uint symbol_rate = _symbol_rate[id] > 0 ? _symbol_rate[id] : 333;
            SetFrequency(id, frequency, symbol_rate, false);
            RaiseTunedByUser(FirstNumber + id, frequency + _settings.LnbOffset, symbol_rate);
        }

        private void contextMenu_Opening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            var menu = (ContextMenuStrip)sender;
            int tuner = (int)menu.SourceControl.Tag;
            menu.Items.Clear();

            switch (menu.SourceControl.Name)
            {
                case "symbol_rate":
                    foreach (uint rate in new uint[] { 2000, 1500, 1000, 500, 333, 250, 125, 66 })
                    {
                        uint new_rate = rate;
                        AddMenuItem(menu, rate.ToString(), () =>
                        {
                            Tune(tuner, _frequency[tuner], new_rate);
                            RaiseTunedByUser(FirstNumber + tuner, _frequency[tuner], new_rate);
                        });
                    }
                    break;

                case "frequency":
                    AddMenuItem(menu, "Tuner Control", () =>
                        _tuner_forms[tuner].ShowTuner(_frequency[tuner] - _settings.LnbOffset, _symbol_rate[tuner], _settings.LnbOffset));

                    if (_frequency_presets != null && _frequency_presets.Count > 0)
                    {
                        menu.Items.Add(new ToolStripSeparator());

                        foreach (StoredFrequency preset in _frequency_presets)
                        {
                            StoredFrequency chosen = preset;
                            AddMenuItem(menu, chosen.Name + " (" + chosen.Frequency + ")", () =>
                            {
                                Tune(tuner, chosen.Frequency, chosen.SymbolRate);
                                RaiseTunedByUser(FirstNumber + tuner, chosen.Frequency, chosen.SymbolRate);
                            });
                        }
                    }
                    break;
            }

            e.Cancel = menu.Items.Count == 0;
        }

        private static void AddMenuItem(ContextMenuStrip menu, string text, Action action)
        {
            var item = new ToolStripMenuItem(text);
            item.Click += (sender, e) => action();
            menu.Items.Add(item);
        }

        private void StartStatusTimer()
        {
            _status_timer = new System.Windows.Forms.Timer { Interval = StatusIntervalMs };
            _status_timer.Tick += statusTimer_Tick;
            _status_timer.Start();
        }

        private void StopStatusTimer()
        {
            _status_timer?.Stop();
            _status_timer?.Dispose();
            _status_timer = null;
        }

        private void statusTimer_Tick(object sender, EventArgs e)
        {
            // still setting up
            if (!_videoPlayersReady || _receiver == IntPtr.Zero)
                return;

            try
            {
                UpdateRadio();

                for (int c = 0; c < Tuners; c++)
                    UpdateTuner(c);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "WB SDR: status");
            }
        }

        private void UpdateRadio()
        {
            var radio = new OtSdrNative.RadioStatus();
            if (OtSdrNative.ots_get_radio_status(_receiver, ref radio) != OtSdrNative.Ok)
                return;

            double half_width_khz = radio.sample_rate / 2000.0;
            string note = OtSdrNative.Text(radio.note);
            bool receiving = radio.receiving == 1;
            bool automatic = _settings.Gain < 0;

            // the level of the input (#325): the largest sample of the last second in dB below full scale. The converter is overloaded when
            // samples reach full scale: that is shown for a few seconds after the last one, a clipped signal does not decode.
            if (radio.clipped_samples > _clipped_before)
                _overload_until = DateTime.UtcNow.AddSeconds(3);
            _clipped_before = radio.clipped_samples;
            bool overload = DateTime.UtcNow < _overload_until;
            bool high = radio.peak_dbfs > -3;
            bool low = radio.peak_dbfs <= -40 && radio.peak_dbfs > -199;

            string level = "-";
            if (radio.peak_dbfs > -199)
            {
                level = radio.peak_dbfs.ToString("0.0") + " dBFS";
                if (overload)
                    level += " - OVERLOAD, " + radio.clipped_samples.ToString("N0") + " clipped";
                else if (high)
                    level += " - high, lower the gain";
                else if (low)
                    level += " - low, raise the gain";
            }
            Color level_color = overload ? Color.PaleVioletRed : high ? Color.Orange : low ? Color.Khaki : Color.PaleGreen;
            _radio_gain = radio.gain_db;
            _radio_sample_bits = radio.sample_bits;
            _radio_peak = radio.peak_dbfs;
            _radio_lost = (long)radio.lost_samples;
            string gain = radio.gain_db > -999 ? radio.gain_db.ToString("0") + " dB" : "-";
            string capture = (radio.sample_rate / 1e6).ToString("0.#") + " MS/s, " + radio.sample_bits + " bit";

            // what the radio does not do of what was asked: fewer samples than the rate (the link is too slow: the spectrum and the decoding suffer) or
            // another width than chosen (the firmware does not offer 8 bit)
            string trouble = "";
            if (receiving && !double.IsNaN(_rate_msps) && radio.sample_rate > 0 && _rate_msps < radio.sample_rate / 1e6 * 0.92)
                trouble = "only " + _rate_msps.ToString("0.0") + " of " + (radio.sample_rate / 1e6).ToString("0.#") + " MS/s arrive - the link is too slow, samples are missing: lower the sample rate";
            else if (_settings.SampleBits == 8 && radio.sample_bits == 16 && _settings.GetProfile().Library == "pluto")
                trouble = "8 bit is not offered by the firmware, running with 16 bit";
            bool missing = trouble.StartsWith("only", StringComparison.Ordinal);
            if (trouble != _last_trouble)
            {
                _last_trouble = trouble;
                if (trouble.Length > 0)
                    Log.Warning("WB SDR: " + trouble);
            }

            // the line of the Properties
            string line = (radio.sample_rate / 1e6).ToString("0.#") + " MS/s | " + gain + (automatic ? " AGC" : "") + " | " + (radio.peak_dbfs > -199 ? radio.peak_dbfs.ToString("0") + " dBFS" : "-");
            if (overload)
                line += " | OVERLOAD";
            else if (!receiving)
                line += " | no samples";
            else if (missing)
                line += " | SAMPLES MISSING";
            else if (trouble.Length > 0)
                line += " | 16 bit";
            _source_properties.UpdateValue("sdr_line", line);
            MeasureSampleRate(radio);
            UpdateSampleWarning(radio, receiving);
            UpdateMonitor(radio);
            _source_properties.UpdateColor("sdr_line", !receiving || overload || missing ? Color.PaleVioletRed : high || trouble.Length > 0 ? Color.Orange : Color.PaleGreen);

            if (_live_form != null && !_live_form.IsDisposed)
            {
                _live_form.ShowStatus(new WbSdrLiveInfo
                {
                    Address = _settings.SdrAddress,
                    Capture = capture,
                    Range = ((_settings.CenterFrequency - half_width_khz) / 1000.0).ToString("N1") + " - " + ((_settings.CenterFrequency + half_width_khz) / 1000.0).ToString("N1") + " MHz",
                    State = note.Length > 0 ? note : !receiving ? "No samples" : trouble.Length > 0 ? trouble : "Receiving",
                    StateColor = !receiving || missing ? Color.PaleVioletRed : trouble.Length > 0 ? Color.Orange : Color.PaleGreen,
                    Gain = gain + (automatic ? " (AGC)" : " (manual)"),
                    Level = level,
                    LevelColor = level_color,
                    Lost = radio.lost_samples.ToString("N0"),
                    GainMin = (int)Math.Round(radio.gain_min_db),
                    GainMax = (int)Math.Round(radio.gain_max_db),
                    Automatic = automatic,
                    MerValid = (bool[])_mer_locked.Clone(),
                    Mer = (double[])_mer_now.Clone(),
                    ManualGain = _settings.Gain >= 0 ? _settings.Gain : (radio.gain_db > -999 ? (int)Math.Round(radio.gain_db) : 28)
                });
            }
        }

        private ulong _rate_samples;                    // start of the measurement of the sample rate
        private long _rate_since;
        private double _rate_msps = double.NaN;
        private string _last_trouble = "";

        // the rate the samples really arrive with, over 2 s
        private void MeasureSampleRate(OtSdrNative.RadioStatus radio)
        {
            long now = Environment.TickCount64;
            if (now - _rate_since < 2000)
                return;

            if (_rate_since > 0 && radio.samples >= _rate_samples)
                _rate_msps = (radio.samples - _rate_samples) / ((now - _rate_since) / 1000.0) / 1e6;
            _rate_since = now;
            _rate_samples = radio.samples;
        }

        // Missing samples cost every tuner its lock again and again, so they are shown where one looks (#447): after a few
        // seconds of it, and until nothing has been missing for a while, so that the warning does not blink.
        private const int SampleWarningAfterSeconds = 3, SampleWarningHoldSeconds = 10;
        private DateTime _missing_since, _missing_last;
        private ulong _lost_seen;
        private string _sample_warning = "";

        private void UpdateSampleWarning(OtSdrNative.RadioStatus radio, bool receiving)
        {
            DateTime now = DateTime.UtcNow;
            double wanted = radio.sample_rate / 1e6;
            bool lost = radio.lost_samples > _lost_seen;
            _lost_seen = radio.lost_samples;
            // the rate is measured over 2 s: a little below the nominal one is the jitter of that measurement
            bool slow = !double.IsNaN(_rate_msps) && wanted > 0 && _rate_msps < wanted * 0.97;

            if (receiving && (slow || lost))
            {
                if ((now - _missing_last).TotalSeconds > SampleWarningHoldSeconds)
                    _missing_since = now;
                _missing_last = now;
            }

            bool show = receiving && (now - _missing_last).TotalSeconds <= SampleWarningHoldSeconds
                && (_missing_last - _missing_since).TotalSeconds >= SampleWarningAfterSeconds;
            string text = !show ? "" : "SAMPLES MISSING: " + _rate_msps.ToString("0.0") + " of " + wanted.ToString("0.#")
                + " MS/s arrive - lower the sample bits or the sample rate";
            if (show != (_sample_warning.Length > 0))
                Log.Warning("WB SDR: " + (show ? text : "all samples arrive again"));
            _sample_warning = text;
        }

        private void CloseDetails()
        {
            CloseMonitor();
            _rate_since = 0;
            _rate_msps = double.NaN;
        }

        private readonly bool[] _mer_locked = new bool[MaxTuners];     // for the trace of the live window (#325)
        private readonly double[] _mer_now = new double[MaxTuners];
        // The receive filter of the radio lowers the level towards the edge of the window of the capture (#348, measured with the beacon): the
        // level of a channel is raised by the loss at the distance of its frequency from the centre. For the Pluto radios (AD936x) only.
        private double FilterDroopDb(int c)
        {
            if (!_settings.CompensateFilterDroop || _settings.GetProfile().Library != "pluto")
                return 0;
            return Ad936xDroop.LossDb(((double)_frequency[c] - _settings.CenterFrequency) / 1000.0, Capture.SampleRate / 1e6);
        }

        private int _radio_sample_bits;             // the width the radio really runs with (it may have fallen back from 8 to 16 bit), for the label of the spectrum
        private double _radio_gain = -1000;         // the gain of the radio now, for the level of the tuners (#336)
        private double _radio_peak = -200;          // and the ADC peak and the lost samples, for the curves (#340)
        private long _radio_lost = -1;
        private ulong _clipped_before;
        private DateTime _overload_until = DateTime.MinValue;

        // the window with the state of the SDR and the gain (#325), one at a time
        private WbSdrLiveForm _live_form;

        private void ShowLive()
        {
            if (_parent == null || _receiver == IntPtr.Zero)
                return;

            if (_live_form != null && !_live_form.IsDisposed)
            {
                _live_form.Activate();
                return;
            }

            _live_form = new WbSdrLiveForm(SetGain, FirstNumber, Tuners, _settings.GetProfile().AllowAutomaticGain);
            _live_form.FormClosed += (sender, e) => _live_form = null;
            _live_form.FormClosing += (sender, e) =>
            {
                _settings.LiveOffsetX = _live_form.OffsetToAnchor.X;
                _settings.LiveOffsetY = _live_form.OffsetToAnchor.Y;
                _settingsManager.SaveSettings(_settings);
            };
            _live_form.Show(_parent.FindForm());
            _live_form.Place(_parent.PointToScreen(new Point(_parent.Width, 50)), _settings.LiveOffsetX, _settings.LiveOffsetY);
            UpdateRadio();
        }

        // The receiver searches the carrier beyond the channel: when the signal of a tuner ends (or on an empty channel) it can lock
        // on the next one, seen 500 kHz away with 333 kS. Normal offsets are a few kHz; narrow signals get 50 kHz for the LNB drift.
        private bool IsNeighbourLock(int c, double carrier_offset_hz) =>
            _symbol_rate[c] > 0 && Math.Abs(carrier_offset_hz) > Math.Max(_symbol_rate[c] * 1000.0 / 2, 50000);

        private readonly DateTime[] _search_restarted = new DateTime[MaxTuners];
        private readonly DateTime[] _neighbour_logged = new DateTime[MaxTuners];

        private void RestartSearch(int c, double carrier_offset_hz)
        {
            SignalLost(c);      // no picture of the neighbour
            DateTime now = DateTime.UtcNow;
            if (_refused[c] != null || (now - _search_restarted[c]).TotalSeconds < 2)
                return;
            _search_restarted[c] = now;
            if ((now - _neighbour_logged[c]).TotalSeconds >= 60)
            {
                _neighbour_logged[c] = now;
                Log.Information("WB SDR: tuner " + (FirstNumber + c + 1) + " locked " + (carrier_offset_hz / 1000.0).ToString("N0") + " kHz off " + _frequency[c] + " kHz (a neighbouring signal), searching again");
            }
            SetChannel(c);      // a new channel in the receiver: the search starts at the tuned frequency
        }

        private void UpdateTuner(int c)
        {
            if (!_videoPlayersReady || _receiver == IntPtr.Zero)
                return;

            var status = new OtSdrNative.ChannelStatus();
            if (OtSdrNative.ots_get_channel_status(_receiver, c, ref status) != OtSdrNative.Ok)
                return;

            // the Special tab: "AVM" and its row follow what is received; what Auto found is also what "AVM" takes over
            Avm.AvmChannel received = _avm[c] != null && _avm[c].Locked ? _avm[c] : null;
            if (received != null && IsAuto(c))
            {
                _settings.AvmMode[c] = received.Mode;
                _settings.AvmWidth[c] = received.Width;
                _settings.AvmModulation[c] = received.Modulation;
            }
            _frequency_views[c]?.ShowAvm(received != null, received?.Mode ?? _settings.AvmMode[c], received?.Width ?? _settings.AvmWidth[c],
                                         received?.Modulation ?? _settings.AvmModulation[c]);

            if (_avm[c] == null)
                _tsinfo_views[c]?.SetLink(double.NaN, null);

            if (_avm_search[c] is Avm.AvmSearch search)
            {
                if (!search.Finished)
                {
                    _tuner_properties[c].UpdateValue("demodstate", "Searching AVM");
                    return;
                }

                Avm.AvmChannel winner = search.TakeWinner();
                _avm_search[c] = null;
                if (winner == null)
                {
                    SetChannel(c);      // DVB again
                    return;
                }
                _avm[c] = winner;
                _auto_since[c] = DateTime.UtcNow;
            }

            if (_avm[c] is Avm.AvmChannel avm)
            {
                if (avm.Locked)
                    _auto_since[c] = DateTime.UtcNow;
                else if (IsAuto(c) && (DateTime.UtcNow - _auto_since[c]).TotalSeconds > AutoLostSeconds)
                {
                    SignalLost(c);
                    SetChannel(c);
                    return;
                }

                UpdateAvmTuner(c, avm, status);
                return;
            }

            bool active = status.active != 0;
            bool locked = active && status.state == 2;

            // a lock far off the tuned frequency is the signal of a neighbouring channel (#388): no lock, and the search starts anew
            if (locked && IsNeighbourLock(c, status.carrier_offset_hz))
            {
                locked = false;
                status.state = 0;
                RestartSearch(c, status.carrier_offset_hz);
            }

            _locked_now[c] = locked;
            _on_gpu[c] = status.on_gpu != 0;

            if (locked)
            {
                _unlocked_polls[c] = 0;
                if (!_playing[c])
                {
                    Log.Information("WB SDR: playing tuner " + (FirstNumber + c + 1));
                    _playing[c] = true;
                    _videoChangeCB?.Invoke(c + 1, true);
                }
            }
            else if (_playing[c] && ++_unlocked_polls[c] >= UnlockedPolls)
            {
                SignalLost(c);
            }

            string modulation = OtSdrNative.Text(status.modulation);
            string code_rate = OtSdrNative.Text(status.code_rate);
            // The frame header is read but nothing decodes yet: what is known of the signal is shown (#446). Not the values
            // of a neighbouring signal (#388).
            // The library also reports a header state on noise or a gone signal, with a MER far below any MODCOD.
            bool header = active && !locked && status.state == 1 && modulation.Length > 0 && status.mer_db != 0 && status.mer_db > LeastHeaderMerDb
                && !IsNeighbourLock(c, status.carrier_offset_hz);
            bool seen = locked || header;
            string modcod = seen ? (modulation + " " + code_rate).Trim() : "";
            string service = locked ? OtSdrNative.Text(status.service) : "";
            string provider = locked ? OtSdrNative.Text(status.provider) : "";
            // The library drops both with every PAT when a sender gives PAT and SDT different transport stream ids (#418, #419):
            // while the tuner stays locked (Tune and a lost lock empty them) the last ones are kept.
            if (locked && service.Length == 0)
                service = _last_service_name[c];
            if (locked && provider.Length == 0)
                provider = _last_service_provider[c];
            string standard = status.standard == 1 ? "DVB-S" : status.standard == 3 ? "DVB-S2X" : "DVB-S2";

            string state;
            if (_refused[c] != null)
                state = _refused[c];
            else if (!active)
                state = "Off";
            else if (locked)
                state = "Lock " + standard;
            else
                state = header ? "Header" : "Hunting";

            // every change of the reception, to follow a sender that changes its symbol rate or FEC
            string reception = active ? state + ", " + _symbol_rate[c] + " kS, " + (modulation + " " + code_rate).Trim() : state;
            if (reception != _reception_logged[c])
            {
                _reception_logged[c] = reception;
                Log.Debug("WB SDR: tuner " + (FirstNumber + c + 1) + " " + _frequency[c] + " kHz: " + reception + " (MER " + status.mer_db.ToString("N1") + " dB, measured SR "
                    + status.measured_symbol_rate.ToString("N0") + ", offset " + status.carrier_offset_hz.ToString("N0") + " Hz)");
            }

            // A tuner which does not lock (#500): does its receiver keep up? Information, so that --debuglevel 2 has it.
            if (!active || locked)
                _unlocked_log_at[c] = DateTime.MinValue;
            else if (_unlocked_log_at[c] == DateTime.MinValue)
            {
                _unlocked_log_at[c] = DateTime.UtcNow;
                _unlocked_log_lost[c] = status.lost_samples;
            }
            else if ((DateTime.UtcNow - _unlocked_log_at[c]).TotalSeconds >= UnlockedLogSeconds)
            {
                Log.Information("WB SDR: tuner " + (FirstNumber + c + 1) + " " + _frequency[c] + " kHz " + _symbol_rate[c] + " kS not locked (" + state
                    + "): dropped samples +" + (status.lost_samples >= _unlocked_log_lost[c] ? status.lost_samples - _unlocked_log_lost[c] : status.lost_samples).ToString("N0")
                    + " (total " + status.lost_samples.ToString("N0") + "), radio total " + _radio_lost.ToString("N0") + ", level " + status.level_dbfs.ToString("N1") + " dBFS");
                _unlocked_log_at[c] = DateTime.UtcNow;
                _unlocked_log_lost[c] = status.lost_samples;
            }

            double mer = seen ? status.mer_db : 0;
            double needed = seen ? CnNeededDb(status.standard, modcod) : double.NaN;
            double margin = double.IsNaN(needed) ? 0 : mer - needed;

            DynamicPropertyGroup group = _tuner_properties[c];
            group.UpdateValue("demodstate", state);
            group.UpdateColor("demodstate", locked ? Color.PaleGreen : Color.PaleVioletRed);
            group.UpdateValue("mer", seen ? mer.ToString("N1") + " dB" : "-");
            group.UpdateValue("cn_needed", double.IsNaN(needed) ? "-" : needed.ToString("N1") + " dB [D " + margin.ToString("N1") + "]");
            group.UpdateValue("frequency", _frequency[c].ToString("#,##0") + "  (" + GetFrequency(c, false).ToString("#,##0") + ") kHz");
            group.UpdateValue("carrier_offset", seen ? (status.carrier_offset_hz / 1000.0).ToString("N1") + " kHz" : "-");
            if (locked && (DateTime.UtcNow - _offset_logged[c]).TotalSeconds >= 5)
            {
                // for the calibration of the frequency (#325): where the carrier is, in Hz
                _offset_logged[c] = DateTime.UtcNow;
                Log.Debug("WB SDR: tuner " + (FirstNumber + c + 1) + " carrier offset " + status.carrier_offset_hz.ToString("N0") + " Hz at " + _frequency[c] + " kHz, " + _symbol_rate[c] + " kS, MER " + mer.ToString("N1") + " dB, measured SR (raw) " + status.measured_symbol_rate.ToString("N1"));
            }
            group.UpdateValue("symbol_rate", _symbol_rate[c] > 0 ? _symbol_rate[c] + " KS" : "-");
            // measured by the receiver from the spectrum of the signal (#336), with a lock or a frame header
            group.UpdateValue("measured_sr", seen && status.measured_symbol_rate > 0 ? (status.measured_symbol_rate / 1000.0).ToString("N1") + " KS" : "-");
            group.UpdateValue("null_packets", locked ? _null_percent[c] + "%" : "-");
            // the power of the channel at the converter less the gain of the radio: the level at the input of the radio in dB (no
            // correction for LNB and cable yet), the bit error rate before the error correction
            // and the same per MHz of symbol rate: signals of different symbol rates are then comparable (equally high in the spectrum, equal value)
            string input_level = "-";
            if (active && status.level_dbfs > -199 && _radio_gain > -999 && _symbol_rate[c] > 0)
            {
                double total = status.level_dbfs - _radio_gain + FilterDroopDb(c);
                double per_mhz = total - 10.0 * Math.Log10(_symbol_rate[c] / 1000.0);
                input_level = total.ToString("0.0") + " dB  |  " + per_mhz.ToString("0.0") + " dB/MHz";
            }
            group.UpdateValue("rf_input_level", input_level);

            if (locked)
                UpdateFoundPids(c);

            // Auto, narrow, and DVB finds neither a lock nor a frame header: try AVM
            if (!IsAuto(c) || locked || header || !active || _refused[c] != null || _symbol_rate[c] > AutoMaxSymbolRate)
            {
                if (locked || header)
                    _auto_since[c] = DateTime.UtcNow;
            }
            else if ((DateTime.UtcNow - _auto_since[c]).TotalSeconds > AutoDvbSeconds)
            {
                SignalLost(c);
                StartAvmSearch(c);
            }

            // the Expert tab: constellation, MER and the counters of the receiver
            if (_expert_views[c] != null)
                UpdateExpert(c, status, locked, header, needed);

            // the Special tab: the carrier offset, frequency found, derotator and the trace. The range is only the scale of the bar and the trace.
            if (_frequency_views[c] != null)
            {
                uint rate = _symbol_rate[c];
                int scale_hz = (int)Math.Max(10000, rate * 1000.0 * 0.02);
                byte demod_standard = !locked ? (byte)0 : status.standard == 1 ? stv0910.DEMOD_S : stv0910.DEMOD_S2;
                double local_khz = _frequency[c] > _settings.LnbOffset ? _frequency[c] - _settings.LnbOffset : 0;
                _frequency_views[c].Update(demod_standard, (int)Math.Round(status.carrier_offset_hz), -scale_hz, scale_hz, (uint)Math.Max(0, status.measured_symbol_rate),
                    _frequency[c], local_khz, locked || status.carrier_snr_db > 6 ? (ushort)20 : (ushort)200);
            }
            group.UpdateValue("ber", locked && status.pre_fec_ber >= 0 ? (status.pre_fec_ber * 100).ToString("0.00") + " %" : "-");
            group.UpdateValue("modcod", modcod);
            group.UpdateValue("roll_off", seen ? RollOffText(status) : "-");
            // the note also without a lock: it says why there is no picture
            string note = active ? SignalNote(status, locked) : "";
            group.UpdateValue("signal_note", note.Length > 0 ? note : "-");
            group.UpdateValue("service_name", service);
            group.UpdateValue("service_name_provider", provider);
            group.UpdateValue("bitrate", locked ? (status.bitrate / 1000.0).ToString("0") + " kbit/s" : "-");
            // the errors of the current reception: the library counts since the start of the tuner
            if (!locked || status.ts_cc_errors < _cc_at_lock[c] || status.lost_samples < _lost_at_lock[c])
            {
                _cc_at_lock[c] = locked ? 0 : status.ts_cc_errors;
                _lost_at_lock[c] = locked ? 0 : status.lost_samples;
            }
            group.UpdateValue("errors", locked ? (status.ts_cc_errors - _cc_at_lock[c]).ToString("N0") + " CC, " + (status.lost_samples - _lost_at_lock[c]).ToString("N0") + " lost samples" : "-");
            group.UpdateBigLabel(double.IsNaN(needed) ? "" : "D" + margin.ToString("N1"));

            TSAnalysis analysis = _ts_parsers[c] != null ? _ts_parsers[c].Analyzer.Get() : default(TSAnalysis);

            // AV1 in the TS: codec and size come from the TS analysis, the media player may not have the stream (yet) (issue #305)
            if (locked && analysis.Av1Width > 0)
            {
                group.UpdateValue("video_codec", MediaStatus.VideoCodecText("", analysis));
                group.UpdateValueTextColor("video_codec", MediaStatus.VideoCodecColor(analysis.Av1Label));
                group.UpdateValue("video_resolution", MediaStatus.VideoResolutionText("", analysis));
            }

            _tsinfo_views[c]?.SetService(service, provider);
            // the bit rate the signal can carry, the dashed line of TS Info (medium frames of DVB-S2X: unknown); there is no chip
            _tsinfo_views[c]?.SetSignal(!locked || status.frame_size == 3 ? double.NaN
                : ExpectedBitrate.Get(status.standard >= 2, modcod, _symbol_rate[c], status.frame_size == 2, status.pilots != 0) / 1000.0, double.NaN);

            _last_service_name[c] = service;
            _last_service_provider[c] = provider;
            _last_mer[c] = locked ? mer.ToString("0.0", CultureInfo.InvariantCulture) : "";
            _mer_locked[c] = locked;
            _mer_now[c] = mer;
            _last_margin[c] = !locked || double.IsNaN(needed) ? "" : margin.ToString("0.0", CultureInfo.InvariantCulture);

            var source_data = new OTSourceData();
            // the name comes from the SDR library, the station text from the TS read here: a new name must not get the text of
            // the station before (#521)
            if (service.Length > 0 && service != _guide_station[c])
            {
                _guide_station[c] = service;
                _ts_parsers[c]?.ResetGuide();
            }
            Minitiouner.MinitiounerSource.FillTsHealth(source_data, _ts_parsers[c], _ts_threads?[c]);
            source_data.video_number = c;
            source_data.frequency = _frequency[c];
            source_data.symbol_rate = (int)_symbol_rate[c];
            source_data.demod_locked = locked;
            // the red "M" and "P" of the info line: the "Special" tab of the tuner is not on its defaults
            source_data.fec_manual = _settings.DvbMode != null && _settings.DvbMode.Length > c && _settings.DvbMode[c] != 0;
            source_data.pid_manual = _settings.PidAuto != null && _settings.PidAuto.Length > c && !_settings.PidAuto[c];
            source_data.demode_state = state;
            source_data.mer = mer;
            source_data.db_margin = margin;
            source_data.service_name = service;
            source_data.modcode = modcod;
            source_data.video_codec = _last_video_codec[c];
            source_data.audio_codec = _last_audio_codec[c];
            source_data.video_codec_label = _ts_parsers[c] != null ? _ts_parsers[c].Analyzer.Av1Label : 0;
            source_data.guide = _ts_parsers[c]?.Guide;
            if (active && status.level_dbfs > -199 && _radio_gain > -999)
                source_data.input_level = status.level_dbfs - _radio_gain + FilterDroopDb(c);
            if (active && locked)
                source_data.carrier_snr = status.carrier_snr_db > 0 ? status.carrier_snr_db : double.NaN;   // 0: no usable measurement
            if (active && locked && status.pre_fec_ber >= 0)
                source_data.ber = status.pre_fec_ber * 100;
            source_data.adc_peak = _radio_peak > -199 ? _radio_peak : double.NaN;
            source_data.lost_samples = _radio_lost;
            source_data.sample_warning = _settings.WarnMissingSamples ? _sample_warning : "";

            if (_media_player[c] != null)
            {
                source_data.volume = _media_player[c].GetVolume();
                source_data.balance = _media_player[c].GetBalance();
            }

            OnSourceData?.Invoke(c, source_data, "Tuner " + (FirstNumber + c + 1));
        }

        // Frame and carrier details in one line, only what applies to the signal (#336). "?" behind the roll-off: assumed, not measured.
        // "?" = assumed, not measured or signalled
        private static string RollOffText(OtSdrNative.ChannelStatus status)
        {
            return status.roll_off > 0 ? status.roll_off.ToString("0.00", CultureInfo.InvariantCulture) + (status.roll_off_source == 0 ? "?" : "") : "-";
        }

        // The note of the receiver, and the rare things that have no lamp: medium frames (DVB-S2X) and the stream number
        // of a multistream signal
        private static string SignalNote(OtSdrNative.ChannelStatus status, bool locked)
        {
            var parts = new List<string>();
            string note = OtSdrNative.Text(status.signal_note);
            if (note.Length > 0)
                parts.Add(note);
            if (locked && status.standard >= 2 && status.frame_size == 3)
                parts.Add("medium frames");
            if (locked && status.isi >= 0)
                parts.Add("ISI " + status.isi);
            return string.Join(", ", parts);
        }

        // Stops the video of the tuner and what depends on it
        private void SignalLost(int c)
        {
            _unlocked_polls[c] = 0;

            if (!_playing[c])
                return;

            Log.Information("WB SDR: stopping tuner " + (FirstNumber + c + 1));

            _playing[c] = false;
            _videoChangeCB?.Invoke(c + 1, false);
            _tuner_properties[c].UpdateBigLabel("");

            // codecs and size belong to the lost signal. Only here, not on a short loss of the lock: the player keeps running then
            // and does not report them again.
            _last_video_codec[c] = "";
            _last_audio_codec[c] = "";
            _tuner_properties[c].UpdateValue("video_codec", "");
            _tuner_properties[c].UpdateValueTextColor("video_codec", Color.Empty);
            _tuner_properties[c].UpdateValue("video_resolution", "");
            _tuner_properties[c].UpdateValue("audio_info", "");

            if (_recorders[c] != null && _recorders[c].record)
            {
                _recorders[c].record = false;
                _tuner_properties[c].UpdateRecordButtonColor("media_controls_" + c, Color.Transparent);
            }
            if (_streamer[c] != null && _streamer[c].stream && !_streamer[c].steady)
            {
                _streamer[c].stream = false;
                _tuner_properties[c].UpdateStreamButtonColor("media_controls_" + c, Color.Transparent);
            }
        }

        // C/N in dB the received MODCOD needs (threshold tables in lookups.cs), NaN if it is not in them
        private static double CnNeededDb(int standard, string modcod)
        {
            Dictionary<uint, string> names = standard == 1 ? lookups.modcod_lookup_dvbs : lookups.modcod_lookup_dvbs2;
            Dictionary<uint, double> thresholds = standard == 1 ? lookups.modcod_lookup_dvbs_threshold : lookups.modcod_lookup_dvbs2_threshold;

            foreach (KeyValuePair<uint, string> entry in names)
            {
                if (entry.Key != 0 && entry.Value == modcod && thresholds.TryGetValue(entry.Key, out double needed))
                    return needed;
            }

            return double.NaN;
        }

        private void UpdateMediaProperties(int tuner, MediaStatus media_status)
        {
            DynamicPropertyGroup group = _tuner_properties[tuner];

            group.UpdateTitle("Tuner " + (FirstNumber + tuner + 1) + " - " + _media_player[tuner].GetName());
            if (_avm[tuner] != null)
                return;     // the player gets OR's conversion (H.264, AAC): UpdateAvmTuner shows what AVM really sends
            group.UpdateValue("video_codec", MediaStatus.CodecDisplayName(media_status.VideoCodec));
            group.UpdateValueTextColor("video_codec", MediaStatus.VideoCodecColor(_ts_parsers[tuner] != null ? _ts_parsers[tuner].Analyzer.Av1Label : 0));
            group.UpdateValue("video_resolution", media_status.ResolutionText());

            TSAnalysis analysis = _ts_parsers[tuner] != null ? _ts_parsers[tuner].Analyzer.Get() : default(TSAnalysis);
            group.UpdateValue("audio_info", media_status.AudioInfoText(analysis));

            _last_audio_codec[tuner] = media_status.AudioCodecText(analysis);
            _last_video_codec[tuner] = media_status.VideoCodec;
        }

        public override Dictionary<string, string> GetSignalData(int device)
        {
            var data = new Dictionary<string, string>();

            data.Add("ServiceName", _last_service_name[device]);
            data.Add("ServiceProvider", _last_service_provider[device]);
            data.Add("dbMargin", _last_margin[device]);
            data.Add("Mer", _last_mer[device]);
            // AVM has no symbol rate: the signal report says mode, width and modulation in its place (#556)
            data.Add("SR", _avm[device] is Avm.AvmChannel avm ? "AVM " + avm.Mode + " " + avm.Width + " kHz " + avm.Modulation
                                                             : _symbol_rate[device].ToString());
            data.Add("VideoCodec", _last_video_codec[device]);
            data.Add("AudioCodec", _last_audio_codec[device]);
            data.Add("Frequency", (_frequency[device] / 1000.0).ToString("F3", CultureInfo.InvariantCulture));

            return data;
        }

        public override void UpdateFrequencyPresets(List<StoredFrequency> FrequencyPresets)
        {
            _frequency_presets = FrequencyPresets;
        }

        // ---- media controls and audio ----

        private readonly int[] _previous_volume = new int[MaxTuners];      // what Unmute goes back to

        private void OnMediaButtonPressed(string key, int function)
        {
            if (!int.TryParse(key.Substring(key.LastIndexOf('_') + 1), out int tuner) || tuner < 0 || tuner >= Tuners)
                return;

            MediaControlsHandler(tuner, function);
        }

        private void MediaControlsHandler(int tuner, int function)
        {
            DynamicPropertyGroup group = _tuner_properties[tuner];
            string controls = "media_controls_" + tuner;

            switch (function)
            {
                case 5: // TELE: the station's text (#341)
                    RaiseStationTextButton(tuner);
                    break;
                case 6: // right click on TELE: the text is deleted
                    RaiseStationTextDelete(tuner);
                    break;
                case 0: // mute
                    if (_media_player[tuner] == null)
                        return;

                    if (!_settings.DefaultMuted[tuner])
                    {
                        int volume = _media_player[tuner].GetVolume();
                        _previous_volume[tuner] = volume;
                        group.UpdateValue("volume_slider_" + tuner, "0");
                        _media_player[tuner].SetVolume(0);
                        _settings.DefaultVolume[tuner] = (uint)Math.Max(0, volume);
                        _settings.DefaultMuted[tuner] = true;
                        group.UpdateMuteButtonColor(controls, Color.PaleVioletRed);
                    }
                    else
                    {
                        _media_player[tuner].SetVolume(_previous_volume[tuner]);
                        group.UpdateValue("volume_slider_" + tuner, _previous_volume[tuner].ToString());
                        _settings.DefaultMuted[tuner] = false;
                        group.UpdateMuteButtonColor(controls, Color.Transparent);
                    }
                    break;

                case 1: // snapshot
                    if (_playing[tuner])
                        _media_player[tuner].SnapShot(_media_path + CommonFunctions.GenerateTimestampFilename() + ".png");
                    else
                        Log.Error("Can't do snapshot, not locked to a signal");
                    break;

                case 2: // record
                    if (_recorders[tuner].record)
                    {
                        _recorders[tuner].record = false;
                        group.UpdateRecordButtonColor(controls, Color.Transparent);
                    }
                    else if (_playing[tuner])
                    {
                        _recorders[tuner].record = true;
                        group.UpdateRecordButtonColor(controls, CommonFunctions.RecordActiveColor);
                    }
                    else
                    {
                        Log.Error("Can't record, not locked to a signal");
                    }
                    break;

                case 3: // udp stream
                    if (_streamer[tuner].stream)
                    {
                        _streamer[tuner].stream = false;
                        group.UpdateStreamButtonColor(controls, Color.Transparent);
                    }
                    else if (_playing[tuner])
                    {
                        _streamer[tuner].stream = true;
                        group.UpdateStreamButtonColor(controls, CommonFunctions.UdpActiveColor);
                    }
                    else
                    {
                        Log.Error("Can't stream, not locked to a signal");
                    }
                    break;

                case 4: // stop TS
                    StopTuner(tuner);
                    break;
            }
        }

        private void OnSlidersChanged(string key, int value)
        {
            if (!int.TryParse(key.Substring(key.LastIndexOf('_') + 1), out int tuner) || tuner < 0 || tuner >= Tuners)
                return;

            if (key.StartsWith("volume_slider_"))
            {
                _settings.DefaultMuted[tuner] = value == 0;     // volume 0 is a mute, the Mute button follows
                _settings.DefaultVolume[tuner] = (uint)value;
                _media_player[tuner]?.SetVolume(value);
                _tuner_properties[tuner].UpdateMuteButtonColor("media_controls_" + tuner, value == 0 ? Color.PaleVioletRed : Color.Transparent);
            }
            else if (key.StartsWith("balance_slider_"))
            {
                _settings.DefaultBalance[tuner] = value;
                _media_player[tuner]?.SetBalance(value);
            }
        }

        public override void OverrideDefaultMuted(bool Override)
        {
            if (!Override)
                return;

            for (int c = 0; c < Tuners; c++)
            {
                uint volume = _settings.DefaultVolume[c];
                _previous_volume[c] = (int)volume;
                _tuner_properties[c].UpdateValue("volume_slider_" + c, "0");     // side effect: sets DefaultVolume to 0
                _tuner_properties[c].UpdateMuteButtonColor("media_controls_" + c, Color.PaleVioletRed);
                _settings.DefaultMuted[c] = true;
                _settings.DefaultVolume[c] = volume;
            }
        }

        private bool HasPlayer(int device)
        {
            return device >= 0 && device < Tuners && _media_player[device] != null;
        }

        public override int GetVolume(int device)
        {
            return HasPlayer(device) ? _media_player[device].GetVolume() : -1;
        }

        public override void UpdateVolume(int device, int volume_delta)
        {
            if (!HasPlayer(device))
                return;

            int volume = Math.Max(0, Math.Min(200, _media_player[device].GetVolume() + volume_delta));
            _media_player[device].SetVolume(volume);
            _tuner_properties[device]?.UpdateValue("volume_slider_" + device, volume.ToString());
        }

        public override void ToggleMute(int device)
        {
            if (HasPlayer(device))
                MediaControlsHandler(device, 0);
        }

        public override void SetMutedVolume(int device, int volume)
        {
            if (device < 0 || device >= Tuners)
                return;

            _previous_volume[device] = volume;
            _settings.DefaultVolume[device] = (uint)volume;
        }

        public override bool? IsMuted(int device)
        {
            return HasPlayer(device) ? _settings.DefaultMuted[device] : (bool?)null;
        }

        public override int GetBalance(int device)
        {
            return device >= 0 && device < Tuners ? _settings.DefaultBalance[device] : 0;
        }

        public override bool SupportsBalance(int device)
        {
            return HasPlayer(device) && _media_player[device].SupportsBalance;
        }

        public override void SetStationTextState(int device, opentuner.Utilities.TeleState state)
        {
            if (device >= 0 && device < Tuners)
                _tuner_properties[device]?.UpdateTeleButton("media_controls_" + device, state);
        }

        // Audio balance (#257): the slider in the Properties follows and sets the player and the setting.
        public override void SetBalance(int device, int balance)
        {
            if (device < 0 || device >= Tuners)
                return;

            _tuner_properties[device]?.UpdateValue("balance_slider_" + device, AudioBalance.Clamp(balance).ToString());
        }

        private bool HasStreamer(int device)
        {
            return device >= 0 && device < Tuners && _streamer[device] != null;
        }

        public override void ToggleUdpStream(int device)
        {
            if (HasStreamer(device))
                MediaControlsHandler(device, 3);
        }

        public override bool? IsUdpStreaming(int device)
        {
            return HasStreamer(device) ? _streamer[device].stream : (bool?)null;
        }

        public override bool? IsSteadyStream(int device)
        {
            return HasStreamer(device) ? _streamer[device].steady : (bool?)null;
        }

        public override void SetSteadyStream(int device, bool steady)
        {
            if (!HasStreamer(device))
                return;

            _streamer[device].steady = steady;
            if (steady && !_streamer[device].stream)
                ToggleUdpStream(device);
        }

        public override void ToggleRecording(int device)
        {
            if (device >= 0 && device < Tuners && _recorders[device] != null)
                MediaControlsHandler(device, 2);
        }

        public override bool? IsRecording(int device)
        {
            return device >= 0 && device < Tuners && _recorders[device] != null ? _recorders[device].record : (bool?)null;
        }
    }
}
