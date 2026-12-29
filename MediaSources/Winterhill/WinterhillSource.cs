using System.Net;
using opentuner.MediaPlayers;
using opentuner.MediaSources.WbSdr;
using opentuner.Utilities;
using Serilog;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace opentuner.MediaSources.WinterHill
{
    public partial class WinterHillSource : OTSource
    {
        private WinterHillSettings _settings;
        private SettingsManager<WinterHillSettings> _settingsManager;

        public override TunerShape ShapeOf(int device) => TunerShape.Octagon;

        public override event SourceDataChange OnSourceData;

        private bool _connected = false;
        public override bool DeviceConnected => _connected;

        private VideoChangeCallback VideoChangeCB;

        Thread[] ts_thread_t = null;
        TSThread[] ts_threads;
        // most receivers one WinterHill source can have: 4 for a real WinterHill or PicoTuner, up to 12 for a virtual WinterHill (#355)
        private const int MaxReceivers = WinterHillSettings.MaxReceivers;

        private TSParserThread[] _ts_parsers = new TSParserThread[MaxReceivers];    // for the TS Info tab, one per receiver
        private readonly string[] _guide_station = new string[MaxReceivers];        // whose station text the parser reads

        // todo: fix double buffer read
        private CircularBuffer[] udp_buffer; // = new CircularBuffer(GlobalDefines.CircularBufferStartingCapacity);
        public CircularBuffer[] ts_data_queue; // = new CircularBuffer(GlobalDefines.CircularBufferStartingCapacity);

        private OTMediaPlayer[] _media_player = new OTMediaPlayer[MaxReceivers];
        private TSRecorder[] _recorders = new TSRecorder[MaxReceivers];
        private TSUdpStreamer[] _streamer = new TSUdpStreamer[MaxReceivers];
        private List<TunerControlForm> _tuner_forms;

        private int ts_devices = 4;

        UDPClient[] udp_clients;

        private string _MediaPath;
        private string _TsAddress = "";      // where the TS shall go: the settings, otherwise detected

        private int[] _current_frequency = new int[MaxReceivers];
        private int[] _current_offset = new int[MaxReceivers];
        private int[] _current_sr = new int[MaxReceivers];

        private string[] last_service_name = EmptyStrings();
        private string[] last_service_provider = EmptyStrings();
        private string[] last_dbm = EmptyStrings();
        private string[] last_mer = EmptyStrings();
        private string[] last_video_codec = EmptyStrings();
        private string[] last_audio_codec = EmptyStrings();
        private uint[] _requested_sr = new uint[MaxReceivers];          // kS, what OpenReceiver asked for (shown without a lock)
        private bool[] _was_locked = new bool[MaxReceivers];

        private int[] demodstate = new int[MaxReceivers];

        private bool[] playing = new bool[MaxReceivers];

        private static string[] EmptyStrings()
        {
            string[] strings = new string[MaxReceivers];
            for (int c = 0; c < strings.Length; c++)
                strings[c] = "";
            return strings;
        }

        bool _videoPlayersReady = false;

        int hw_device = 1;

        public WinterHillSource()
        {
            // settings
            _settings = new WinterHillSettings();
            _settingsManager = new SettingsManager<WinterHillSettings>(opentuner.MediaSources.Minitiouner.BoardTable.SettingsName("winterhill_settings"));
            _settings = _settingsManager.LoadSettings(_settings);
            _settings.Normalize();
        }


        // Mixed tuners (#516): global number (0 = first) of the first receiver and the most receivers it may have
        internal int FirstNumber;
        internal int TunerLimit = MaxReceivers;

        private int _interface;             // 1 = WebSocket, 2 = PicoTuner on Ethernet, 0 = not chosen yet

        // for the tuner table (#516): interface of the settings (0 = not chosen), where it is and its receivers
        internal (int Kind, string Host, int Port, int Receivers) Target => _settings.DefaultInterface == 2
            ? (2, _settings.WinterHillUdpHost, 0, (_settings.SecondPicoTuner ? 2 : 1) * ReceiversPerPicoTuner)
            : (_settings.DefaultInterface, _settings.WinterHillWSHost, _settings.WinterHillWSPort, _settings.WinterHillWSReceivers);

        // the interface of the settings, else asked for; false: cancelled
        private bool ChooseInterface()
        {
            _interface = _settings.DefaultInterface;
            if (_interface != 0)
                return true;

            ChooseWinterHillHardwareInterfaceForm chooseInterfaceForm = new ChooseWinterHillHardwareInterfaceForm();
            if (chooseInterfaceForm.ShowDialog(Form.ActiveForm) != DialogResult.OK)
                return false;

            _interface = chooseInterfaceForm.comboHardwareInterface.SelectedIndex + 1;
            return true;
        }

        // The number of receivers a start will give (mixed tuners: the other parts need it for their numbers), at most
        // "limit"; a PicoTuner is used as a whole.
        internal int PlanReceivers(int limit)
        {
            if (!ChooseInterface())
                return 0;

            int receivers = _interface == 1 ? _settings.WinterHillWSReceivers
                          : (_settings.SecondPicoTuner ? 2 : 1) * ReceiversPerPicoTuner;
            if (receivers > limit)
                receivers = _interface == 1 ? Math.Max(0, limit) : Math.Max(0, limit) / ReceiversPerPicoTuner * ReceiversPerPicoTuner;

            TunerLimit = receivers;
            _planned = true;
            return receivers;
        }
        private bool _planned;              // PlanReceivers chose the interface for the next start

        public override int Initialize(VideoChangeCallback VideoChangeCB, Control Parent)
        {
            _parent = Parent;

            int udp_port = _settings.WinterHillWSUdpBasePort;

            if (!_planned && !ChooseInterface())
                return -1;
            _planned = false;
            int defaultInterface = _interface;

            for (int c = 0; c < MaxReceivers; c++)
                _current_offset[c] = (int)_settings.DefaultOffset[c];

            // TS address of the websocket variant: the one of the settings, otherwise the first IPv4 address of this PC (#428).
            // A PicoTuner on Ethernet sends the TS to whoever tuned it, it has no address to set.
            _TsAddress = defaultInterface == 1 ? (_settings.TS_Address ?? "").Trim() : "";
            _ts_address_set = _TsAddress.Length > 0;

            if (!_ts_address_set)
            {
                List<string> detected_ips = CommonFunctions.determineIP();

                if (detected_ips.Count > 0)
                    _TsAddress = detected_ips[0];

                if (detected_ips.Count > 1)
                {
                    for (int c = 0; c < detected_ips.Count; c++)
                    {
                        Log.Warning(detected_ips[c]);
                    }
                    Log.Warning("Multiple IP's detected, using " + _TsAddress);
                }
            }

            // connect interface
            switch (defaultInterface)
            {
                case 1: // websockets
                    SwitchLnbSupply();
                    connectWebsockets();
                    udp_port = _settings.WinterHillWSUdpBasePort;
                    ts_devices = Math.Min(_settings.WinterHillWSReceivers, TunerLimit);
                    hw_device = 1;

                    break;
                case 2: // udp pico wh, one or two devices (#301)
                    ts_devices = Math.Min(_settings.SecondPicoTuner ? 2 * ReceiversPerPicoTuner : ReceiversPerPicoTuner, TunerLimit);
                    hw_device = 2;

                    ConnectWinterHillUDP();

                    for (int plug = 0; plug < ts_devices; plug++)
                        UDPSetVoltage(plug, LnbVoltages(plug / ReceiversPerPicoTuner)[plug % ReceiversPerPicoTuner]);
                    break;
            }

            // A virtual WinterHill with more than 4 receivers (#355) is not tuned all at once at the start: every receiver is
            // a decoder on the Raspberry Pi, and the receivers 2 and up depend on the window of receiver 1. They are tuned one by one.
            bool tune_at_start = !(hw_device == 1 && ts_devices > 4);

            for (int c = 0; tune_at_start && c < ts_devices; c++)
                SetFrequency(c, _settings.DefaultFrequency[c], _settings.DefaultSR[c], true);

            // open udp ts ports
            udp_clients = new UDPClient[MaxReceivers];
            ts_threads = new TSThread[MaxReceivers];
            ts_thread_t = new Thread[MaxReceivers];
            ts_data_queue = new CircularBuffer[MaxReceivers];
            udp_buffer = new CircularBuffer[MaxReceivers];

            for (int c = 0; c < ts_devices; c++)
            {
                // every PicoTuner has its own base port, the websocket variant one for all receivers
                int port = hw_device == 2
                    ? UdpBasePort(c / ReceiversPerPicoTuner) + 41 + c % ReceiversPerPicoTuner
                    : udp_port + 41 + c;

                Log.Information("TS UDP Ports: " + port.ToString());

                udp_buffer[c] = new CircularBuffer(GlobalDefines.CircularBufferStartingCapacity);
                ts_data_queue[c] = new CircularBuffer(GlobalDefines.CircularBufferStartingCapacity);

                // a multicast address is joined
                if (IPAddress.TryParse(_TsAddress, out IPAddress ts_ip) && CommonFunctions.IsMulticast(ts_ip))
                {
                    Log.Information("WinterHill: joining multicast group " + _TsAddress);
                    udp_clients[c] = new UDPClient(port, c, ts_ip);
                }
                else
                {
                    udp_clients[c] = new UDPClient(port, c);
                }
                udp_clients[c].ConnectionStatusChanged += WinterHillSource_ConnectionStatusChanged;
                udp_clients[c].DataReceived += WinterHillSource_DataReceived;
                udp_clients[c].Connect();

                int ts_id = c;
                FlushTS flush_ts = () => udp_buffer[ts_id].Clear();
                ReadTS read_ts = (ref byte[] data, ref uint dataRead) => ReadTSGeneric(ts_id, ref data, ref dataRead);

                ts_threads[c] = new TSThread(ts_data_queue[c], flush_ts, read_ts, "WH TS" + c.ToString());
                ts_thread_t[c] = new Thread(ts_threads[c].worker_thread);
                ts_thread_t[c].IsBackground = true;
                ts_thread_t[c].Start();

                // TS parser for the TS Info tab (the service name itself comes from the WinterHill status)
                int receiver = c;
                _ts_parsers[c] = new TSParserThread(ts_status => _tsinfo_views[receiver]?.SetService(ts_status.ServiceName, ts_status.ServiceProvider), "receiver " + (receiver + 1));
                ts_threads[c].RegisterTSConsumer(_ts_parsers[c].parser_ts_data_queue);
                Thread ts_parser_t = new Thread(_ts_parsers[c].worker_thread);
                ts_parser_t.IsBackground = true;
                ts_parser_t.Start();
            }

            BuildSourceProperties();

            this.VideoChangeCB = VideoChangeCB;
            StartDiagnostics();

            return ts_devices;
        }

        byte ReadTSGeneric(int id, ref byte[] data, ref uint dataRead)
        {
            // Never read more than the caller's buffer holds, so the caller can detect leftover data (more_data)
            int read = Math.Min(udp_buffer[id].Count, data.Length);
            uint written = 0;

            for (int c = 0; c < read; c++)
            {
                data[c] = udp_buffer[id].Dequeue();
                written += 1;
            }

            dataRead = written;

            return 0;
        }

        private void WinterHillSource_DataReceived(object sender, byte[] e)
        {
            int device = ((UDPClient)sender).getID();

            DiagPacket(device, e.Length);

            if (!playing[device])
                return;

            for (int c = 0; c < e.Length; c++)
            {
                udp_buffer[device].Enqueue(e[c]);
            }
            ts_threads[device].NewDataPresent();
        }

        private void WinterHillSource_ConnectionStatusChanged(object sender, bool connection_status)
        {
            Log.Information("Connection Status " + ((UDPClient)sender).getID() + " : " + (connection_status ? "Connected" : "Disconnected"));
        }

        // The LNB supply of a MiniTiouner board (settings), WebSocket variant: on before the receivers are tuned, off again when the source is closed.
        // An SDR or a virtual WinterHill cannot power the LNB; the PicoTuner variant supplies its LNB itself.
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
            string failed = _lnb_supply.Open(_settings.LnbSupplyBoard, _settings.LnbSupplyOutput, _settings.LnbSupply, _settings.LnbSupplyDisplay, _settings.WinterHillWSHost, "WinterHill WS", "Ch1.." + Math.Min(_settings.WinterHillWSReceivers, TunerLimit));
            LnbSupplyText = failed == null ? volt + " on " + output : "not on: " + failed;
            if (failed != null)
                Log.Warning("WinterHill: LNB supply (" + volt + ", " + output + ") " + LnbSupplyText);
        }

        public override void Close()
        {
            Log.Information("Closing WinterHill Source");
            StopDiagnostics();

            int defaultInterface = _interface;
            _interface = 0;
            _settingsManager.SaveSettings(_settings);

            switch (defaultInterface)
            {
                case 1: // websockets
                    DisconnectWebsockets();
                    _lnb_supply.Close();
                    break;
                case 2: // udp pico wh
                    DisconnectWinterHillUDP();
                    break;
            }
            for (int c = 0; c < _ts_parsers.Length; c++)
                _ts_parsers[c]?.Stop();

            if (ts_threads != null)
            {
                // Thread.Abort() doesn't exist on modern .NET (throws PlatformNotSupportedException)
                // - stop each TSThread cooperatively via its own Stop() instead.
                for (int c = 0; c < ts_threads.Length; c++)
                {
                    bool stopped = false;
                    ts_threads[c]?.Stop(ref stopped);
                }
            }

            if (udp_clients != null)
            {
                for (int c = 0; c < udp_clients.Length; c++)
                {
                    udp_clients[c]?.Disconnect();
                }

            }
            //UDPClient[] udp_clients;
        }

        public override void ConfigureMediaPath(string MediaPath)
        {
            _MediaPath = MediaPath;
        }

        public override void ConfigureTSRecorders(List<TSRecorder> TSRecorders)
        {
            for (int c = 0; c  < TSRecorders.Count; c++)
            {
                _recorders[c] = TSRecorders[c];
            }
        }

        public override void ConfigureTSStreamers(List<TSUdpStreamer> TSStreamers)
        {
            for (int c = 0; c < TSStreamers.Count; c++)
            {
                _streamer[c] = TSStreamers[c];

                // a steady UDP stream is on from the start
                if (_streamer[c].stream)
                    _tuner_properties[c]?.UpdateStreamButtonColor("media_controls_" + c.ToString(), opentuner.Utilities.CommonFunctions.UdpActiveColor);
            }
        }

        public override void ConfigureVideoPlayers(List<OTMediaPlayer> MediaPlayers)
        {
            for (int c = 0; c < ts_devices; c++)
            {
                _media_player[c] = MediaPlayers[c];
                _media_player[c].onVideoOut += WinterHillSource_onVideoOut;
                if (_settings.DefaultMuted[c])
                {
                    _media_player[c].SetVolume(0);
                }
                else
                {
                    _media_player[c].SetVolume((int)_settings.DefaultVolume[c]);
                }
                _media_player[c].SetBalance(_settings.DefaultBalance[c]);
                _tuner_properties[c]?.SetBalanceSupported("balance_slider_" + c.ToString(), _media_player[c].SupportsBalance, _media_player[c].GetName() + " can't set the audio balance");
            }

            _videoPlayersReady = true;
        }

        private void WinterHillSource_onVideoOut(object sender, MediaStatus e)
        {
            int video_id = ((OTMediaPlayer)sender).getID() - FirstNumber;

            preMute[video_id] = (int)_settings.DefaultVolume[video_id];
            muted[video_id] = _settings.DefaultMuted[video_id];
            if (muted[video_id] == true)
            {
                _media_player[video_id].SetVolume(0);
            }
            else
            {
                _media_player[video_id].SetVolume(preMute[video_id]);
            }
            _media_player[video_id].SetBalance(_settings.DefaultBalance[video_id]);
            _tuner_properties[video_id]?.SetBalanceSupported("balance_slider_" + video_id.ToString(), _media_player[video_id].SupportsBalance, _media_player[video_id].GetName() + " can't set the audio balance");

            UpdateMediaProperties(video_id, e);
        }

        public override string GetDescription()
        {
            return "WinterHill Client, Compatible with:" +
            Environment.NewLine + Environment.NewLine +
            "ZR6TG - WH Variant (websocket)" + Environment.NewLine +
            "G4EWJ - PicoTuner WH (Ethernet), one or two" + Environment.NewLine;

        }

        public override string GetDeviceName()
        {
            switch (hw_device)
            {
                case 1: return "WinterHill (ZR6TG Variant)";
                case 2: return (ts_devices > ReceiversPerPicoTuner ? "2 x " : "") + "PicoTuner (G4EWJ Ethernet WH)";
            }

            return "Unknown";
        }

        public override long GetFrequency(int device, bool offset_included)
        {
            return _current_frequency[device] + (offset_included ? _current_offset[device] : 0);
        }

        public override string GetName()
        {
            return "WinterHill Variant";
        }

        public override void OverrideDefaultMuted(bool Override)
        {
            if (Override)
            {
                for (int i = 0; i < ts_devices; i++)
                {
                    preMute[i] = (int)_settings.DefaultVolume[i];                           // save DefaultVolume in preMute
                    _tuner_properties[i].UpdateValue("volume_slider_" + i.ToString(), "0"); // side effect: will set DefaultVolume to 0
                    _tuner_properties[i].UpdateMuteButtonColor("media_controls_" + i.ToString(), Color.PaleVioletRed);
                    muted[i] = _settings.DefaultMuted[i] = true;
                    _settings.DefaultVolume[i] = (uint)preMute[i];                          // restore DefaultVolume
                }
            }
        }

        public override CircularBuffer GetVideoDataQueue(int device)
        {
            return ts_data_queue[device];
        }

        public override int GetVideoSourceCount()
        {
            return ts_devices;
        }

        public override void RegisterTSConsumer(int device, CircularBuffer ts_buffer_queue)
        {
            ts_threads[device].RegisterTSConsumer(ts_buffer_queue);
        }

        public void SetRFPort(int device, int port)
        {
            Log.Information("Set Device: {Device},{Port}", device, port);
            _settings.RFPort[device] = (uint)port;

            SetFrequency(device, (uint)_current_frequency[device], (uint)_current_sr[device], false);
        }


        public override void SetFrequency(int device, uint frequency, uint symbol_rate, bool offset_included)
        {
            Log.Information("SetFrequency: " + device.ToString() + "," + frequency.ToString() + "," + symbol_rate.ToString() + "," + offset_included.ToString());

            // the service name still belongs to the old signal (#206)
            if (device >= 0 && device < MaxReceivers)
            {
                RememberTune(device, offset_included ? frequency : frequency + (uint)_current_offset[device], symbol_rate);
                _requested_sr[device] = symbol_rate;
                _tuner_properties?[device]?.UpdateValue("service_name", "");
                _tuner_properties?[device]?.UpdateValue("service_name_provider", "");
                _tsinfo_views?[device]?.SetService("", "");
                last_service_name[device] = "";
                last_service_provider[device] = "";
            }


            if (offset_included)
            {
                switch (hw_device)
                {
                    case 1: WSSetFrequency(device, (int)frequency, (int)symbol_rate);
                        break;
                    case 2: UDPSetFrequency(device, (int)frequency, (int)symbol_rate);
                        break;
                }

            }
            else
            {
                switch (hw_device)
                {
                    case 1:  WSSetFrequency(device, (int)frequency + (int)_current_offset[device], (int)symbol_rate);
                        break;
                    case 2: UDPSetFrequency(device, (int)frequency + (int)_current_offset[device], (int)symbol_rate);
                        break;
                }
            }

        }

        public override void ShowSettings()
        {
            WinterHillSettingsForm settingsForm = new WinterHillSettingsForm(_settings);

            if (settingsForm.ShowDialog(Form.ActiveForm) == DialogResult.OK)
            {
                _settingsManager.SaveSettings(_settings);
            }

        }

        public override void StartStreaming(int device)
        {
            if (ts_threads != null)
            {
                if (ts_threads[device] != null)
                {
                    ts_threads[device].start_ts();
                }
            }
        }

        // "Stop TS" and "Stop all" (#355): only the virtual WinterHill (WebSocket) understands S<n>, the receiver then
        // reports Idle and the existing handling stops the player, recording and UDP stream like after a lost signal.
        public override void StopTuner(int device)
        {
            if (!CanStopTuner(device))
                return;

            Log.Information("Stop receiver: " + device.ToString());
            WSStopReceiver(device);
            RememberStop(device);

            // the mark of the tuner is taken from the BATC spectrum
            RaiseTunerStopped(FirstNumber + device);
            _tuner_properties?[device]?.FlashStopButton("media_controls_" + device.ToString());
        }

        public override bool CanStopTuner(int device)
        {
            return hw_device == 1 && controlWS != null && device >= 0 && device < ts_devices;
        }

        public override void StopStreaming(int device)
        {
            if (ts_threads != null)
            {
                if (ts_threads[device] != null)
                {
                    ts_threads[device].stop_ts();
                }
            }
        }

        public override string GetMoreInfoLink()
        {
            return "https://www.zr6tg.co.za/opentuner-winterhill-source/";
        }
    }
}
