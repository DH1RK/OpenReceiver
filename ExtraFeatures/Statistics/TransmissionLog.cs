using opentuner.MediaSources;
using Serilog;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace opentuner.ExtraFeatures.Statistics
{
    // One transmission of a station, as long as a tuner received it (#465).
    public class Transmission
    {
        public DateTime Started;
        public DateTime Ended;          // the last time it was received
        public string Name = "";
        public string Provider = "";
        public long FrequencyKHz;
        public int SymbolRate;          // kS
        public string Modcod = "";
        public string VideoCodec = "";
        public string Resolution = "";
        public string AudioCodec = "";
        public double Mer;              // dB, average
        public double Margin;           // dB above the need of its MODCOD, average
        public double? Dbb;             // level relative to the beacon, average; null without a spectrum that shows it
        public double? DbbPeak;

        // payload snapshot: shares of the TS packets in %, average
        public double VideoShare, AudioShare, NullShare, OtherShare;
        public int PayloadSamples;

        [System.Text.Json.Serialization.JsonIgnore]
        public double? Usage => PayloadSamples > 0 ? 100 - NullShare : (double?)null;     // all packets but the null packets

        // A from 90 % usage, B from 75 %, C from 50 %, below that none
        [System.Text.Json.Serialization.JsonIgnore]
        public string Rating => Usage is double u ? u >= 90 ? "A" : u >= 75 ? "B" : u >= 50 ? "C" : "" : "";

        public int Samples;             // behind the averages of MER and margin
        public int DbbSamples;

        [System.Text.Json.Serialization.JsonIgnore]
        public TimeSpan Duration => Ended > Started ? Ended - Started : TimeSpan.Zero;

        public Transmission Copy() => (Transmission)MemberwiseClone();
    }

    // The transmissions the tuners have received in the last 24 hours, kept in settings\\transmissions.jsonl (one line per transmission,
    // old ones are removed when the file is read). A transmission goes into the file when the station was away for a while, and when OpenReceiver ends.
    public class TransmissionLog
    {
        private const int SameTransmissionSeconds = 30;     // as in the list "Last heard"
        private const int OnAirSeconds = 5;
        private const long SameFrequencyKHz = 100;
        public const int KeepHours = 24;                    // older transmissions are dropped

        public static readonly TransmissionLog Shared = new TransmissionLog();

        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { IncludeFields = true };

        private readonly object _lock = new object();
        private readonly List<Transmission> _open = new List<Transmission>();
        private List<Transmission> _closed;     // the file, read when it is asked for the first time

        private static string FilePath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings",
            opentuner.MediaSources.Minitiouner.BoardTable.SettingsName("transmissions") + ".jsonl");

        // a station with a lock and a confirmed name, about once or twice a second
        public void Add(string name, string provider, OTSourceData data, double? dbb, TSAnalyzer ts, DateTime first, DateTime now)
        {
            lock (_lock)
            {
                Transmission t = _open.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)
                    && Math.Abs(o.FrequencyKHz - data.frequency) <= SameFrequencyKHz);
                if (t != null && (now - t.Ended).TotalSeconds > SameTransmissionSeconds)
                {
                    Close(t);
                    t = null;
                    first = now;
                }
                if (t == null)
                    _open.Add(t = new Transmission { Name = name, Started = first, FrequencyKHz = data.frequency });

                t.Ended = now;

                // the analysis covers the last seconds, so only once the station has filled them
                if (ts != null && (now - t.Started).TotalSeconds >= TSAnalyzer.StatWindowSeconds)
                {
                    TSAnalysis a = ts.Get();
                    if (a.Total > 0)
                    {
                        int n = ++t.PayloadSamples;
                        t.VideoShare += (100.0 * a.Video / a.Total - t.VideoShare) / n;
                        t.AudioShare += (100.0 * a.Audio / a.Total - t.AudioShare) / n;
                        t.NullShare += (100.0 * a.Null / a.Total - t.NullShare) / n;
                        t.OtherShare += (100.0 * a.Overhead / a.Total - t.OtherShare) / n;
                    }
                }
                if (!string.IsNullOrWhiteSpace(provider) && provider.Trim() != "-")
                    t.Provider = provider.Trim();
                if (data.symbol_rate > 0)
                    t.SymbolRate = data.symbol_rate;
                if (!string.IsNullOrWhiteSpace(data.modcode) && data.modcode.Trim() != "-")
                    t.Modcod = data.modcode.Trim();
                if (!string.IsNullOrEmpty(data.video_codec))
                    t.VideoCodec = data.video_codec;
                if (!string.IsNullOrEmpty(data.video_resolution))
                    t.Resolution = data.video_resolution;
                if (!string.IsNullOrEmpty(data.audio_codec))
                    t.AudioCodec = data.audio_codec;

                if (data.mer > 0 && !double.IsNaN(data.mer))
                {
                    t.Samples++;
                    t.Mer += (data.mer - t.Mer) / t.Samples;
                    t.Margin += (data.db_margin - t.Margin) / t.Samples;
                }
                if (dbb.HasValue)
                {
                    t.DbbSamples++;
                    t.Dbb = (t.Dbb ?? 0) + (dbb.Value - (t.Dbb ?? 0)) / t.DbbSamples;
                    t.DbbPeak = t.DbbPeak.HasValue ? Math.Max(t.DbbPeak.Value, dbb.Value) : dbb.Value;
                }
            }
        }

        public static bool OnAir(Transmission t) => (DateTime.Now - t.Ended).TotalSeconds <= OnAirSeconds;

        // writes what has ended, all = everything (OpenReceiver ends)
        public void Save(bool all = false)
        {
            lock (_lock)
            {
                foreach (Transmission t in _open.Where(o => all || (DateTime.Now - o.Ended).TotalSeconds > SameTransmissionSeconds).ToList())
                    Close(t);
            }
        }

        private void Close(Transmission t)
        {
            _open.Remove(t);
            _closed?.Add(t);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.AppendAllText(FilePath, JsonSerializer.Serialize(t, Json) + Environment.NewLine);
            }
            catch (Exception ex)
            {
                Log.Warning("Statistics: the transmission of {Name} could not be written: {Message}", t.Name, ex.Message);
            }
        }

        // the log of the last 24 hours, the running transmissions included (copies)
        public List<Transmission> All()
        {
            lock (_lock)
            {
                if (_closed == null)
                    _closed = Read();
                DateTime oldest = DateTime.Now.AddHours(-KeepHours);
                return _closed.Concat(_open).Where(t => t.Ended >= oldest).Select(t => t.Copy()).ToList();
            }
        }

        private static List<Transmission> Read()
        {
            var list = new List<Transmission>();
            try
            {
                if (!File.Exists(FilePath))
                    return list;

                int broken = 0;
                foreach (string line in File.ReadLines(FilePath))
                {
                    try
                    {
                        Transmission t = JsonSerializer.Deserialize<Transmission>(line, Json);
                        if (t != null && !string.IsNullOrWhiteSpace(t.Name))
                            list.Add(t);
                    }
                    catch (JsonException)
                    {
                        broken++;       // e.g. a line cut off by a crash
                    }
                }
                if (list.RemoveAll(t => t.Ended < DateTime.Now.AddHours(-KeepHours)) > 0)
                    File.WriteAllLines(FilePath, list.Select(t => JsonSerializer.Serialize(t, Json)));
                if (broken > 0)
                    Log.Warning("Statistics: {Count} lines of the log could not be read", broken);
            }
            catch (Exception ex)
            {
                Log.Warning("Statistics: the log could not be read: {Message}", ex.Message);
            }
            return list;
        }
    }
}
