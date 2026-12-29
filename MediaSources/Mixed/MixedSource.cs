using opentuner.MediaPlayers;
using opentuner.MediaSources.Minitiouner;
using opentuner.MediaSources.WbSdr;
using opentuner.Utilities;
using Serilog;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace opentuner.MediaSources.Mixed
{
    // Mixed tuners (#408): the WB SDR receiver with MiniTiouner / PicoTuner tuners in some of its places, presented as one
    // source. The hardware tuners have the first or the last tuner numbers (WB SDR tuner settings); the automatics go by the
    // tuner number as always, so that also decides whether they are filled first or last. Every call with a tuner number is passed to the part it belongs to with the number inside that part.
    //
    // The tabs stay those of one source: "Properties", "Expert", "TS Info" and "Special" show the pages of the part (and
    // board) of the tuner that was selected last; "Monitor" is the SDR's.
    public class MixedSource : OTSource
    {
        private readonly WbSdrSource _sdr;
        private readonly MinitiounerMultiSource _hardware;
        private int _sdr_first, _sdr_count, _hardware_first, _hardware_count;
        private Control _parent;

        // one owner of pages: the SDR, or a hardware board; First .. are global tuner numbers
        private class Owner
        {
            public int First, Count;
            public Control Properties;
            public List<KeyValuePair<string, Control>> Tabs;
        }
        private readonly List<Owner> _owners = new List<Owner>();
        private readonly List<List<(Owner Owner, Control Page)>> _hosts = new List<List<(Owner, Control)>>();
        private Panel _sdr_properties, _hardware_properties;

        public override event SourceDataChange OnSourceData;

        public MixedSource(WbSdrSource sdr, MinitiounerMultiSource hardware)
        {
            _sdr = sdr;
            _hardware = hardware;
            _sdr.OnSourceData += (nr, data, description) => OnSourceData?.Invoke(nr + _sdr_first, data, "Tuner " + (nr + _sdr_first + 1));
            _sdr.StationTextButtonPressed += nr => RaiseStationTextButton(nr + _sdr_first);
            _sdr.StationTextDeletePressed += nr => RaiseStationTextDelete(nr + _sdr_first);
            _hardware.OnSourceData += (nr, data, description) => OnSourceData?.Invoke(nr + _hardware_first, data, description);
            _hardware.StationTextButtonPressed += nr => RaiseStationTextButton(nr + _hardware_first);
            _hardware.StationTextDeletePressed += nr => RaiseStationTextDelete(nr + _hardware_first);
        }

        public double SpectrumLnbLoMHz => _sdr.LnbLoMHz;

        // ---- start / stop -------------------------------------------------------------------------------------------

        public override int Initialize(VideoChangeCallback VideoChangeCB, Control Parent)
        {
            _parent = Parent;
            int total = _sdr.TunerCountSetting;
            int wanted = _sdr.HardwareWanted;
            bool first = _sdr.HardwarePosition == 1;
            int planned = MinitiounerMultiSource.PlanTuners(wanted);
            _hardware_count = 0;

            _sdr_properties = NewPage();
            _hardware_properties = NewPage();
            Parent.Controls.Add(_sdr_properties);
            Parent.Controls.Add(_hardware_properties);

            if (planned > 0)
            {
                _hardware.TunerLimit = wanted;
                _hardware.FirstNumber = _hardware_first = first ? 0 : total - planned;
                _hardware_count = System.Math.Max(0, _hardware.Initialize(Shifted(VideoChangeCB, _hardware_first), _hardware_properties));
            }

            if (_hardware_count == 0)
            {
                Log.Warning("Mixed tuners: no MiniTiouner board or PicoTuner could be started, all " + total + " tuners are the SDR's");
                MessageBox.Show("No MiniTiouner board or PicoTuner could be started.\n\nAll tuners are those of the SDR.", "OpenReceiver");
                _sdr_first = 0;
                _sdr.HardwarePlaces = 0;
            }
            else
            {
                _sdr_first = first ? _hardware_count : 0;
                _sdr.HardwarePlaces = first ? _hardware_count : planned;
            }
            _sdr.FirstNumber = _sdr_first;

            int sdr_count = _sdr.Initialize(Shifted(VideoChangeCB, _sdr_first), _sdr_properties);
            if (sdr_count < 0)
                return sdr_count;
            _sdr_count = sdr_count;

            Log.Information("Mixed tuners: SDR tuner " + (_sdr_first + 1) + " to " + (_sdr_first + _sdr_count)
                + (_hardware_count > 0 ? ", hardware tuner " + (_hardware_first + 1) + " to " + (_hardware_first + _hardware_count) : ""));
            return _sdr_count + _hardware_count;
        }

        private static Panel NewPage()
        {
            var panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            DarkTheme.DarkScrollBars(panel);
            return panel;
        }

        // "video_number" of the callbacks is 1-based and local to the part
        private static VideoChangeCallback Shifted(VideoChangeCallback callback, int offset)
        {
            return (video_number, start) => callback?.Invoke(video_number + offset, start);
        }

        public override void Close()
        {
            _sdr.Close();
            _hardware.Close();
        }

        public override bool DeviceConnected => _sdr.DeviceConnected || (_hardware_count > 0 && _hardware.DeviceConnected);

        // ---- tabs ---------------------------------------------------------------------------------------------------

        public override List<KeyValuePair<string, Control>> GetExtraTabs()
        {
            _owners.Clear();
            _hosts.Clear();
            _owners.Add(new Owner { First = _sdr_first, Count = _sdr_count, Properties = _sdr_properties, Tabs = _sdr.GetExtraTabs() });
            if (_hardware_count > 0)
            {
                foreach (var board in _hardware.BoardPages())
                {
                    if (board.Properties != null)
                        _parent.Controls.Add(board.Properties);
                    _owners.Add(new Owner { First = _hardware_first + board.Offset, Count = board.Count, Properties = board.Properties ?? _hardware_properties, Tabs = board.Tabs });
                }
            }
            _hosts.Add(_owners.Select(o => (o, o.Properties)).ToList());

            var tabs = new List<KeyValuePair<string, Control>>();
            foreach (string title in _owners.SelectMany(o => o.Tabs.Select(t => t.Key)).Distinct().ToList())
            {
                var host = new Panel { Dock = DockStyle.Fill };
                var pages = new List<(Owner, Control)>();
                foreach (Owner owner in _owners)
                {
                    foreach (var tab in owner.Tabs.Where(t => t.Key == title))
                    {
                        tab.Value.Dock = DockStyle.Fill;
                        host.Controls.Add(tab.Value);
                        pages.Add((owner, tab.Value));
                    }
                }
                _hosts.Add(pages);
                tabs.Add(new KeyValuePair<string, Control>(title, host));
            }

            // one page per tab; a tab only some parts have keeps the one it shows
            foreach (var pages in _hosts)
            {
                for (int i = 0; i < pages.Count; i++)
                    pages[i].Page.Visible = i == 0;
            }
            Show(OwnerOf(0));
            return tabs;
        }

        private Owner OwnerOf(int device) => _owners.FirstOrDefault(o => device >= o.First && device < o.First + o.Count);

        // every tab shows the page of this owner; a tab it has no page in keeps what it shows
        private void Show(Owner owner)
        {
            if (owner == null)
                return;

            foreach (var pages in _hosts)
            {
                Control own = pages.FirstOrDefault(p => p.Owner == owner).Page;
                if (own == null)
                    continue;
                foreach (var page in pages)
                    page.Page.Visible = page.Page == own;
            }
        }

        public override void SetTunerHighlight(int device, Color color)
        {
            if (device >= 0)
                Show(OwnerOf(device));
            _sdr.SetTunerHighlight(device >= _sdr_first && device < _sdr_first + _sdr_count ? device - _sdr_first : -1, color);
            if (_hardware_count > 0)
                _hardware.SetTunerHighlight(IsHardwareTuner(device) ? device - _hardware_first : -1, color);
        }

        public override string GetPropertiesTabTitle(int device) => Resolve(device, out var part, out int local) && part.GetPropertiesTabTitle(local) != null ? "Properties" : null;

        public override string GetSpecialTabTitle(int device) => Resolve(device, out var part, out int local) && part.GetSpecialTabTitle(local) != null ? "Special" : null;

        // ---- routing by tuner number --------------------------------------------------------------------------------

        public override bool IsHardwareTuner(int device) => device >= _hardware_first && device < _hardware_first + _hardware_count;

        private bool Resolve(int device, out OTSource part, out int local)
        {
            if (IsHardwareTuner(device))
            {
                part = _hardware;
                local = device - _hardware_first;
                return true;
            }
            part = _sdr;
            local = device - _sdr_first;
            return local >= 0 && local < _sdr_count;
        }

        public override int GetVideoSourceCount() => _sdr_count + _hardware_count;

        public override void SetFrequency(int device, uint frequency, uint symbol_rate, bool offset_included)
        {
            if (Resolve(device, out var part, out int local))
                part.SetFrequency(local, frequency, symbol_rate, offset_included);
        }

        public override void SetFrequencyFromSpectrum(int device, uint frequency, uint symbol_rate)
        {
            if (Resolve(device, out var part, out int local))
                part.SetFrequencyFromSpectrum(local, frequency, symbol_rate);
        }

        public override long GetFrequency(int device, bool offset_included) => Resolve(device, out var part, out int local) ? part.GetFrequency(local, offset_included) : 0;

        public override uint GetSymbolRate(int device) => Resolve(device, out var part, out int local) ? part.GetSymbolRate(local) : 0;

        public override int GetVolume(int device) => Resolve(device, out var part, out int local) ? part.GetVolume(local) : -1;

        public override void UpdateVolume(int device, int volume_delta)
        {
            if (Resolve(device, out var part, out int local))
                part.UpdateVolume(local, volume_delta);
        }

        public override void ToggleMute(int device)
        {
            if (Resolve(device, out var part, out int local))
                part.ToggleMute(local);
        }

        public override bool? IsMuted(int device) => Resolve(device, out var part, out int local) ? part.IsMuted(local) : null;

        public override void SetMutedVolume(int device, int volume)
        {
            if (Resolve(device, out var part, out int local))
                part.SetMutedVolume(local, volume);
        }

        public override int GetBalance(int device) => Resolve(device, out var part, out int local) ? part.GetBalance(local) : 0;

        public override bool SupportsBalance(int device) => Resolve(device, out var part, out int local) && part.SupportsBalance(local);

        public override void SetBalance(int device, int balance)
        {
            if (Resolve(device, out var part, out int local))
                part.SetBalance(local, balance);
        }

        public override bool TryGetLastTune(int device, out uint frequency, out uint symbol_rate)
        {
            frequency = symbol_rate = 0;
            return Resolve(device, out var part, out int local) && part.TryGetLastTune(local, out frequency, out symbol_rate);
        }

        public override bool TryGetStation(int device, out uint frequency, out uint symbol_rate)
        {
            frequency = symbol_rate = 0;
            return Resolve(device, out var part, out int local) && part.TryGetStation(local, out frequency, out symbol_rate);
        }

        public override void Retune(int device)
        {
            if (Resolve(device, out var part, out int local))
                part.Retune(local);
        }

        public override bool? IsUdpStreaming(int device) => Resolve(device, out var part, out int local) ? part.IsUdpStreaming(local) : null;

        public override void ToggleUdpStream(int device)
        {
            if (Resolve(device, out var part, out int local))
                part.ToggleUdpStream(local);
        }

        public override bool? IsSteadyStream(int device) => Resolve(device, out var part, out int local) ? part.IsSteadyStream(local) : null;

        public override void SetSteadyStream(int device, bool steady)
        {
            if (Resolve(device, out var part, out int local))
                part.SetSteadyStream(local, steady);
        }

        public override TSAnalyzer GetTsAnalyzer(int device) => Resolve(device, out var part, out int local) ? part.GetTsAnalyzer(local) : null;

        public override bool? IsRecording(int device) => Resolve(device, out var part, out int local) ? part.IsRecording(local) : null;

        public override void ToggleRecording(int device)
        {
            if (Resolve(device, out var part, out int local))
                part.ToggleRecording(local);
        }

        public override void SetStationTextState(int device, TeleState state)
        {
            if (Resolve(device, out var part, out int local))
                part.SetStationTextState(local, state);
        }

        public override Dictionary<string, string> GetSignalData(int device) => Resolve(device, out var part, out int local) ? part.GetSignalData(local) : new Dictionary<string, string>();

        public override void StartStreaming(int device)
        {
            if (Resolve(device, out var part, out int local))
                part.StartStreaming(local);
        }

        public override void StopStreaming(int device)
        {
            if (Resolve(device, out var part, out int local))
                part.StopStreaming(local);
        }

        public override void StopTuner(int device)
        {
            if (Resolve(device, out var part, out int local))
                part.StopTuner(local);
        }

        public override bool CanStopTuner(int device) => Resolve(device, out var part, out int local) && part.CanStopTuner(local);

        public override CircularBuffer GetVideoDataQueue(int device) => Resolve(device, out var part, out int local) ? part.GetVideoDataQueue(local) : null;

        public override void RegisterTSConsumer(int device, CircularBuffer ts_buffer_queue)
        {
            if (Resolve(device, out var part, out int local))
                part.RegisterTSConsumer(local, ts_buffer_queue);
        }

        // ---- lists of players, recorders and streamers: every part takes its share ----------------------------------

        public override void ConfigureVideoPlayers(List<OTMediaPlayer> MediaPlayers)
        {
            _sdr.ConfigureVideoPlayers(MediaPlayers.Skip(_sdr_first).Take(_sdr_count).ToList());
            if (_hardware_count > 0)
                _hardware.ConfigureVideoPlayers(MediaPlayers.Skip(_hardware_first).Take(_hardware_count).ToList());
        }

        public override void ConfigureTSRecorders(List<TSRecorder> TSRecorders)
        {
            _sdr.ConfigureTSRecorders(TSRecorders.Skip(_sdr_first).Take(_sdr_count).ToList());
            if (_hardware_count > 0)
                _hardware.ConfigureTSRecorders(TSRecorders.Skip(_hardware_first).Take(_hardware_count).ToList());
        }

        public override void ConfigureTSStreamers(List<TSUdpStreamer> TSStreamers)
        {
            _sdr.ConfigureTSStreamers(TSStreamers.Skip(_sdr_first).Take(_sdr_count).ToList());
            if (_hardware_count > 0)
                _hardware.ConfigureTSStreamers(TSStreamers.Skip(_hardware_first).Take(_hardware_count).ToList());
        }

        public override void ConfigureMediaPath(string MediaPath)
        {
            _sdr.ConfigureMediaPath(MediaPath);
            if (_hardware_count > 0)
                _hardware.ConfigureMediaPath(MediaPath);
        }

        public override void OverrideDefaultMuted(bool Override)
        {
            _sdr.OverrideDefaultMuted(Override);
            if (_hardware_count > 0)
                _hardware.OverrideDefaultMuted(Override);
        }

        public override void UpdateFrequencyPresets(List<StoredFrequency> FrequencyPresets)
        {
            _sdr.UpdateFrequencyPresets(FrequencyPresets);
            if (_hardware_count > 0)
                _hardware.UpdateFrequencyPresets(FrequencyPresets);
        }

        // ---- names and settings: those of the SDR --------------------------------------------------------------------

        public override string GetName() => _sdr.GetName();

        public override string GetDeviceName() => _hardware_count > 0 ? _sdr.GetDeviceName() + " + " + _hardware.GetDeviceName() : _sdr.GetDeviceName();

        public override string GetDescription() => _sdr.GetDescription();

        public override string GetMoreInfoLink() => _sdr.GetMoreInfoLink();

        public override List<KeyValuePair<string, string>> GetHardwareInfo()
        {
            var info = new List<KeyValuePair<string, string>>(_sdr.GetHardwareInfo() ?? new List<KeyValuePair<string, string>>());
            if (_hardware_count > 0)
                info.AddRange(_hardware.GetHardwareInfo() ?? new List<KeyValuePair<string, string>>());
            return info.Count > 0 ? info : null;
        }

        public override void ShowSettings() => _sdr.ShowSettings();

        public override string ConnectedSettingsText => _sdr.ConnectedSettingsText;
        public override string ConnectedSetupText => _sdr.ConnectedSetupText;
        public override void ShowSetup() => _sdr.ShowSetup();
        public override string ConnectedTunerSetupText => _sdr.ConnectedTunerSetupText;
        public override void ShowTunerSetup() => _sdr.ShowTunerSetup();
        public override bool VideoGridLocked => _sdr.VideoGridLocked;
        public override bool VideoGridByColumns => _sdr.VideoGridByColumns;
        public override bool VideoLayoutChoice => _sdr.VideoLayoutChoice;
    }
}
