using opentuner.MediaSources;
using opentuner.Utilities;
using Serilog;
using System;
using System.Collections.Generic;
using System.Linq;

namespace opentuner.ExtraFeatures.LastHeard
{
    public class HeardStation
    {
        public string Name = "";
        public string Provider = "";
        public string VideoCodec = "";
        public string AudioCodec = "";
        public DateTime Started;    // of the last transmission
        public DateTime Seen;       // the last time it was received

        public TimeSpan Duration => Seen > Started ? Seen - Started : TimeSpan.Zero;
    }

    // The stations heard last (#417): every station once, with the last transmission of it. A station is heard while a tuner
    // has a lock on it and knows its service name; it is taken into the list a few seconds after the name was first seen on that
    // frequency, so the name of the station before is not taken over after a new tune. Some stations send their name only now
    // and then or take turns between names: that does not start the wait again. Kept over a restart.
    public class LastHeardList
    {
        public const int Count = 10;
        private const int ConfirmSeconds = 3;       // so long after the name was first seen
        private const int SameTransmissionSeconds = 30;     // a shorter drop goes on with the same transmission
        private const int OnAirSeconds = 5;
        private const int SaveEverySeconds = 30;

        public static readonly LastHeardList Shared = new LastHeardList();

        // what a tuner has received since it has its lock on a frequency
        private class Reception
        {
            public long Frequency;
            public DateTime Locked;     // the last time with a lock
            public readonly Dictionary<string, DateTime> Names = new Dictionary<string, DateTime>();     // first seen
        }

        private readonly object _lock = new object();
        private readonly Dictionary<int, Reception> _receptions = new Dictionary<int, Reception>();
        private SettingsManager<List<HeardStation>> _file;
        private List<HeardStation> _stations = new List<HeardStation>();
        private bool _changed;
        private DateTime _saved = DateTime.Now;

        public void Load()
        {
            lock (_lock)
            {
                if (_file != null)
                    return;
                _file = new SettingsManager<List<HeardStation>>("last_heard");
                _stations = _file.LoadSettings(new List<HeardStation>()) ?? new List<HeardStation>();
                _stations.RemoveAll(s => s == null || string.IsNullOrWhiteSpace(s.Name));
            }
        }

        public void Add(int tuner, OTSourceData data, string provider, double? dbb, TSAnalyzer ts)
        {
            string name = (data.service_name ?? "").Trim();
            DateTime now = DateTime.Now;

            lock (_lock)
            {
                if (!data.demod_locked)
                    return;     // a short drop keeps what was seen, see below

                if (!_receptions.TryGetValue(tuner, out Reception reception) || Math.Abs(reception.Frequency - data.frequency) > 100
                    || (now - reception.Locked).TotalSeconds > OnAirSeconds)
                    _receptions[tuner] = reception = new Reception { Frequency = data.frequency };
                reception.Locked = now;

                if (name.Length == 0 || name == "-")
                    return;
                if (!reception.Names.TryGetValue(name, out DateTime first))
                {
                    reception.Names[name] = first = now;
                    Log.Information("Last heard: tuner " + (tuner + 1) + " receives \"" + name + "\"");
                }
                if ((now - first).TotalSeconds < ConfirmSeconds)
                    return;

                // every transmission, for the window "Statistics" (#465)
                opentuner.ExtraFeatures.Statistics.TransmissionLog.Shared.Add(name, provider, data, dbb, ts, first, now);

                HeardStation station = _stations.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
                if (station == null)
                    _stations.Add(station = new HeardStation { Name = name, Started = first });
                else if ((now - station.Seen).TotalSeconds > SameTransmissionSeconds)
                    station.Started = now;
                station.Name = name;
                if (!string.IsNullOrWhiteSpace(provider) && provider.Trim() != "-")
                    station.Provider = provider.Trim();     // it can come later than the name
                station.Seen = now;
                if (!string.IsNullOrEmpty(data.video_codec))
                    station.VideoCodec = data.video_codec;      // the player reports them a moment later
                if (!string.IsNullOrEmpty(data.audio_codec))
                    station.AudioCodec = data.audio_codec;
                _changed = true;

                if (_stations.Count > Count)
                    _stations = _stations.OrderByDescending(s => s.Seen).Take(Count).ToList();
            }
        }

        public static bool OnAir(HeardStation station) => (DateTime.Now - station.Seen).TotalSeconds <= OnAirSeconds;

        // those on the air first, the newest transmission on top, then the others by the time they were heard
        public List<HeardStation> Stations()
        {
            lock (_lock)
            {
                return _stations.OrderByDescending(OnAir).ThenByDescending(s => OnAir(s) ? s.Started : s.Seen)
                    .Select(s => new HeardStation { Name = s.Name, Provider = s.Provider, VideoCodec = s.VideoCodec, AudioCodec = s.AudioCodec, Started = s.Started, Seen = s.Seen }).ToList();
            }
        }

        public void Clear()
        {
            lock (_lock)
            {
                _stations.Clear();
                _receptions.Clear();
                _changed = true;
            }
            Save();
        }

        public void SaveNowAndThen()
        {
            if (_changed && (DateTime.Now - _saved).TotalSeconds >= SaveEverySeconds)
                Save();
        }

        public void Save()
        {
            lock (_lock)
            {
                if (_file == null || !_changed)
                    return;
                _file.SaveSettings(_stations);
                _changed = false;
                _saved = DateTime.Now;
            }
        }
    }
}
