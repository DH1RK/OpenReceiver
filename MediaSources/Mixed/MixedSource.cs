using opentuner.MediaPlayers;
using opentuner.MediaSources.Longmynd;
using opentuner.MediaSources.Minitiouner;
using opentuner.MediaSources.WbSdr;
using opentuner.MediaSources.WinterHill;
using opentuner.Utilities;
using Serilog;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace opentuner.MediaSources.Mixed
{
    // Mixed tuners (#408, #516): the inputs of the tuner table presented as one source - the WB SDR receiver, MiniTiouner /
    // PicoTuner boards on USB and the receivers of a WinterHill or PicoTuner on Ethernet. Their order in the table gives
    // the tuner numbers. The automatics go by the tuner number as always. Every call with a tuner number is passed to the
    // part it belongs to with the number inside that part.
    //
    // The tabs stay those of one source: "Properties", "Expert", "TS Info" and "Special" show the pages of the part (and
    // board) of the tuner that was selected last; "Monitor" is the SDR's.
    public class MixedSource : OTSource
    {
        private const int MaxTuners = MinitiounerMultiSource.MaxTuners;

        private Control _parent;

        // one input with its tuners; First is a global tuner number
        private class Part
        {
            public OTSource Source;
            public int First, Count;
            public Panel Properties;
        }
        private readonly List<Part> _inputs = new List<Part>();     // in the order of the table
        private readonly List<Part> _parts = new List<Part>();      // those which could be started

        // one owner of pages: a part, or a board of the USB hardware
        private class Owner
        {
            public int First, Count;
            public Control Properties;
            public List<KeyValuePair<string, Control>> Tabs;
        }
        private readonly List<Owner> _owners = new List<Owner>();
        private readonly List<List<(Owner Owner, Control Page)>> _hosts = new List<List<(Owner, Control)>>();

        public override event SourceDataChange OnSourceData;

        public MixedSource(IEnumerable<OTSource> sources)
        {
            foreach (OTSource source in sources)
            {
                var part = new Part { Source = source };
                _inputs.Add(part);
                // the MiniTiouner boards give their data with the number in the description already
                bool numbered = source is MinitiounerMultiSource;
                source.OnSourceData += (nr, data, description) => OnSourceData?.Invoke(nr + part.First, data, numbered ? description : "Tuner " + (nr + part.First + 1));
                source.StationTextButtonPressed += nr => RaiseStationTextButton(nr + part.First);
                source.StationTextDeletePressed += nr => RaiseStationTextDelete(nr + part.First);
            }
        }

        private WbSdrSource Sdr => _inputs.Select(p => p.Source).OfType<WbSdrSource>().FirstOrDefault();
        private Part SdrPart => _parts.FirstOrDefault(p => p.Source is WbSdrSource);

        public bool HasSdr => Sdr != null;

        // the USB hardware if it could be started, else null
        public MinitiounerMultiSource Usb => _parts.Select(p => p.Source).OfType<MinitiounerMultiSource>().FirstOrDefault();

        // the part which gives the mix its name and settings: the SDR, else the first one which could be started
        private OTSource Lead => (OTSource)Sdr ?? (_parts.Count > 0 ? _parts[0].Source : _inputs[0].Source);

        public double SpectrumLnbLoMHz => Sdr != null ? Sdr.LnbLoMHz : (GetFrequency(0, true) - GetFrequency(0, false)) / 1000.0;

        // ---- start / stop -------------------------------------------------------------------------------------------

        public override int Initialize(VideoChangeCallback VideoChangeCB, Control Parent)
        {
            _parent = Parent;
            _parts.Clear();

            // At most 12 tuners together: the boards and receivers get theirs first, the SDR takes what is left (it keeps
            // at least one). Their numbers follow the table, whatever could be started.
            int reserved = HasSdr ? 1 : 0;
            int planned = 0;
            var plan = new Dictionary<Part, int>();
            foreach (Part part in _inputs.Where(p => !(p.Source is WbSdrSource)))
            {
                int limit = MaxTuners - reserved - planned;
                int count = 0;
                if (part.Source is MinitiounerMultiSource usb)
                {
                    count = MinitiounerMultiSource.PlanTuners(limit);
                    usb.TunerLimit = limit;
                }
                else if (part.Source is WinterHillSource network)
                    count = network.PlanReceivers(limit);
                else if (part.Source is LongmyndSource)
                    count = System.Math.Min(1, System.Math.Max(0, limit));
                plan[part] = count;
                planned += count;
            }

            // what every part will have, so that each one knows its numbers before the ones in front of it are started
            foreach (Part part in _inputs)
            {
                if (part.Source is WbSdrSource sdr)
                {
                    sdr.HardwarePlaces = System.Math.Max(0, sdr.TunerCountSetting - (MaxTuners - planned));
                    plan[part] = sdr.TunerCountSetting - sdr.HardwarePlaces;
                }
            }

            // The boards on USB are started first: they are tuners, and the SDR or the WinterHill would otherwise take one
            // of them for the LNB supply.
            var order = _inputs.OrderBy(p => p.Source is MinitiounerMultiSource ? 0 : 1).ToList();
            var started = new HashSet<Part>();
            foreach (Part part in order)
            {
                // in front of it: what was started counts as it is, the others as planned
                part.First = _inputs.TakeWhile(p => p != part).Sum(p => started.Contains(p) ? p.Count : plan[p]);
                if (plan[part] <= 0)
                {
                    Log.Warning("Mixed tuners: no tuners for " + part.Source.GetName());
                    started.Add(part);
                    continue;
                }

                if (part.Source is WbSdrSource sdr)
                    sdr.FirstNumber = part.First;
                else if (part.Source is MinitiounerMultiSource usb)
                    usb.FirstNumber = part.First;
                else if (part.Source is WinterHillSource network)
                    network.FirstNumber = part.First;
                else if (part.Source is LongmyndSource longmynd)
                    longmynd.FirstNumber = part.First;

                Start(part, VideoChangeCB, Parent);
                started.Add(part);
                if (part.Count == 0)
                {
                    Log.Warning("Mixed tuners: " + part.Source.GetName() + " could not be started, the mix goes on without it");
                    part.Source.Close();
                }
            }
            _parts.Sort((x, y) => x.First.CompareTo(y.First));

            // an input in front of the USB boards which failed leaves a gap in the numbers: the connect is given up
            int number = 0;
            foreach (Part part in _parts)
            {
                if (part.First != number)
                {
                    Log.Error("Mixed tuners: tuner " + (number + 1) + " is missing, take the input which failed out of the tuner table");
                    MessageBox.Show("One input of the tuner table could not be started.\n\nTake it out of the table and try again.", "OpenReceiver");
                    return -1;
                }
                number += part.Count;
            }

            if (_parts.Count == 0)
                return -1;

            Log.Information("Mixed tuners: " + string.Join(", ", _parts.Select(p => p.Source.GetName() + " tuner " + (p.First + 1) + " to " + (p.First + p.Count))));
            return number;
        }

        // starts one part on its own "Properties" page; its number of tuners, 0 if it could not be started
        private int Start(Part part, VideoChangeCallback callback, Control parent)
        {
            part.Properties = NewPage();
            parent.Controls.Add(part.Properties);
            part.Count = System.Math.Max(0, part.Source.Initialize(Shifted(callback, part.First), part.Properties));
            if (part.Count > 0)
                _parts.Add(part);
            else
                parent.Controls.Remove(part.Properties);
            return part.Count;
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
            foreach (Part part in _inputs)
            {
                part.Source.Close();

                // the sources can be used again on their own
                if (part.Source is MinitiounerMultiSource usb)
                {
                    usb.TunerLimit = MaxTuners;
                    usb.FirstNumber = 0;
                }
                else if (part.Source is WinterHillSource network)
                {
                    network.TunerLimit = MaxTuners;
                    network.FirstNumber = 0;
                }
                else if (part.Source is LongmyndSource longmynd)
                    longmynd.FirstNumber = 0;
            }
        }

        public override bool DeviceConnected => _parts.Any(p => p.Source.DeviceConnected);

        // ---- tabs ---------------------------------------------------------------------------------------------------

        public override List<KeyValuePair<string, Control>> GetExtraTabs()
        {
            _owners.Clear();
            _hosts.Clear();
            foreach (Part part in _parts)
            {
                if (!(part.Source is MinitiounerMultiSource usb))
                {
                    _owners.Add(new Owner { First = part.First, Count = part.Count, Properties = part.Properties, Tabs = part.Source.GetExtraTabs() });
                    continue;
                }
                foreach (var board in usb.BoardPages())
                {
                    if (board.Properties != null)
                        _parent.Controls.Add(board.Properties);
                    _owners.Add(new Owner { First = part.First + board.Offset, Count = board.Count, Properties = board.Properties ?? part.Properties, Tabs = board.Tabs });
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
            foreach (Part part in _parts)
                part.Source.SetTunerHighlight(Has(part, device) ? device - part.First : -1, color);
        }

        public override string GetPropertiesTabTitle(int device) => Resolve(device, out var part, out int local) && part.GetPropertiesTabTitle(local) != null ? "Properties" : null;

        public override string GetSpecialTabTitle(int device) => Resolve(device, out var part, out int local) && part.GetSpecialTabTitle(local) != null ? "Special" : null;

        // ---- routing by tuner number --------------------------------------------------------------------------------

        private static bool Has(Part part, int device) => device >= part.First && device < part.First + part.Count;

        // the boards on USB have a square among other inputs, every other input has its own shape
        public override TunerShape ShapeOf(int device)
        {
            if (!Resolve(device, out var source, out int local))
                return TunerShape.None;
            return source is MinitiounerMultiSource ? TunerShape.Square : source.ShapeOf(local);
        }

        private bool Resolve(int device, out OTSource source, out int local)
        {
            Part part = _parts.FirstOrDefault(p => Has(p, device));
            source = part?.Source;
            local = part == null ? 0 : device - part.First;
            return part != null;
        }

        public override int GetVideoSourceCount() => _parts.Sum(p => p.Count);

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

        public override bool TryGetRxMode(int device, out int mode, out string avm_mode, out int width, out string modulation)
        {
            if (Resolve(device, out var part, out int local))
                return part.TryGetRxMode(local, out mode, out avm_mode, out width, out modulation);

            return base.TryGetRxMode(device, out mode, out avm_mode, out width, out modulation);
        }

        public override void SetRxMode(int device, int mode, string avm_mode, int width, string modulation)
        {
            if (Resolve(device, out var part, out int local))
                part.SetRxMode(local, mode, avm_mode, width, modulation);
        }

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
            foreach (Part part in _parts)
                part.Source.ConfigureVideoPlayers(MediaPlayers.Skip(part.First).Take(part.Count).ToList());
        }

        public override void ConfigureTSRecorders(List<TSRecorder> TSRecorders)
        {
            foreach (Part part in _parts)
                part.Source.ConfigureTSRecorders(TSRecorders.Skip(part.First).Take(part.Count).ToList());
        }

        public override void ConfigureTSStreamers(List<TSUdpStreamer> TSStreamers)
        {
            foreach (Part part in _parts)
                part.Source.ConfigureTSStreamers(TSStreamers.Skip(part.First).Take(part.Count).ToList());
        }

        public override void ConfigureMediaPath(string MediaPath)
        {
            foreach (Part part in _parts)
                part.Source.ConfigureMediaPath(MediaPath);
        }

        public override void OverrideDefaultMuted(bool Override)
        {
            foreach (Part part in _parts)
                part.Source.OverrideDefaultMuted(Override);
        }

        public override void UpdateFrequencyPresets(List<StoredFrequency> FrequencyPresets)
        {
            foreach (Part part in _parts)
                part.Source.UpdateFrequencyPresets(FrequencyPresets);
        }

        // ---- names and settings: those of the leading part, the others are reached through the tuner table -----------

        public override string GetName() => Lead.GetName();

        public override string GetDeviceName() => string.Join(" + ", _parts.Select(p => p.Source.GetDeviceName()));

        public override string GetDescription() => Lead.GetDescription();

        public override string GetMoreInfoLink() => Lead.GetMoreInfoLink();

        public override List<KeyValuePair<string, string>> GetHardwareInfo()
        {
            var info = _parts.SelectMany(p => p.Source.GetHardwareInfo() ?? new List<KeyValuePair<string, string>>()).ToList();
            return info.Count > 0 ? info : null;
        }

        public override void ShowSettings() => Lead.ShowSettings();

        public override string ConnectedSettingsText => Lead.ConnectedSettingsText;
        public override string ConnectedSetupText => Lead.ConnectedSetupText;
        public override void ShowSetup() => Lead.ShowSetup();
        public override string ConnectedTunerSetupText => Lead.ConnectedTunerSetupText;
        public override void ShowTunerSetup() => Lead.ShowTunerSetup();
        public override bool VideoGridLocked => Lead.VideoGridLocked;
        public override bool VideoGridByColumns => Lead.VideoGridByColumns;
        public override bool VideoLayoutChoice => Lead.VideoLayoutChoice;
    }
}
