using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace opentuner.ExtraFeatures.BATCSpectrum
{
    // What the letters and the automatics leave out (#337):
    // - a notched channel (right click on its bar in the bandplan), stored in the settings,
    // - for this session, a station that the automatic gave a tuner and that never locked.
    public partial class BATCSpectrum
    {
        private const int DeadSeconds = 30;             // without any lock: the automatic gives the tuner up
        private const int DeadForgetSeconds = 60;       // gone from the spectrum so long: it is a new one again

        private readonly DateTime[] _auto_since = new DateTime[MaxTuners];      // when the automatic tuned, MinValue = not waiting
        private const int RetrySeconds = 60;            // the one further try of the automatic comes so long after the first
        private sealed class DeadStation
        {
            public DateTime Seen, Failed;
            public int Failures;                        // 1: a retry is still to come, 2: given up
        }
        private readonly Dictionary<double, DeadStation> _dead = new Dictionary<double, DeadStation>();   // by MHz

        private static double ChannelMHz(XElement channel, string name) =>
            double.Parse(channel.Element(name).Value, CultureInfo.InvariantCulture);

        private static double ChannelWidthMHz(XElement channel) => ChannelMHz(channel, "sr") * 1.35 / 1000.0;

        private BATCSpectrumSettings.Notch NotchOf(XElement channel)
        {
            double mhz = ChannelMHz(channel, "x-freq"), width = ChannelWidthMHz(channel);
            return spectrumSettings.notches.FirstOrDefault(n => Math.Abs(n.MHz - mhz) < 0.001 && Math.Abs(n.WidthMHz - width) < 0.001);
        }

        // In a notched channel: the frequency lies in it and the rate is not much above that of the channel (a wide signal
        // over a narrow notch stays). Narrow signals are measured roughly, so both have some room. A notch on a signal of its
        // own leaves out only what fits into it: the stations of the channels next to it stay.
        private static bool NotchCovers(BATCSpectrumSettings.Notch n, double mhz, double sr_msps) => n.Free
            ? Math.Abs(mhz - n.MHz) <= n.WidthMHz / 2 && sr_msps * 1.35 <= n.WidthMHz
            : Math.Abs(mhz - n.MHz) <= Math.Max(n.WidthMHz / 2, 0.04) && sr_msps * 1.35 <= Math.Max(n.WidthMHz * 2.5, 0.18);

        private bool Notched(double mhz, double sr_msps) => spectrumSettings.notches.Any(n => NotchCovers(n, mhz, sr_msps));

        private bool Notched(signal.Sig s) => Notched(s.frequency, s.sr);

        private string NotchText(int n) => NotchOf(indexedbandplan[n]) == null ? "Notch channel" : "Remove notch";

        private void ToggleNotch(int n)
        {
            XElement channel = indexedbandplan[n];
            ToggleNotch(NotchOf(channel), ChannelMHz(channel, "x-freq"), ChannelWidthMHz(channel));
        }

        private void ToggleNotch(BATCSpectrumSettings.Notch notch, double mhz, double width_mhz, bool free = false)
        {
            if (notch != null)
            {
                spectrumSettings.notches.Remove(notch);
                debug("Spectrum: notch removed at " + notch.MHz.ToString("0.000", CultureInfo.InvariantCulture) + " MHz");
            }
            else
            {
                notch = new BATCSpectrumSettings.Notch { MHz = mhz, WidthMHz = width_mhz, Free = free, SetMHz = free ? mhz : 0 };
                spectrumSettings.notches.Add(notch);
                debug("Spectrum: " + (free ? "signal" : "channel") + " notched at " + notch.MHz.ToString("0.000", CultureInfo.InvariantCulture)
                    + " MHz, " + (notch.WidthMHz * 1000).ToString("0") + " kHz wide");

                // every tuner on it is stopped and free for others (not one that records or streams)
                for (int rx = 0; rx < _tuners && rx < tuner_state.Length; rx++)
                {
                    TunerState state = tuner_state[rx];
                    if (!state.stopped && state.frequency > 0 && Notched(state.frequency, state.sr) && TunerPinned?.Invoke(rx) != true)
                        StopByProgram(rx);
                }
            }
            SaveAutoSettings();
        }

        // set at the start of the program from the main settings (#485)
        public static bool DiscardNotchesAtStart;

        public int NotchCount => spectrumSettings.notches.Count;

        public void RemoveAllNotches()
        {
            if (spectrumSettings.notches.Count == 0)
                return;

            debug("Spectrum: all " + spectrumSettings.notches.Count + " notches removed");
            spectrumSettings.notches.Clear();
            SaveAutoSettings();
        }

        // the bandplan channel of a frequency and rate, -1 if there is none
        private int ChannelAt(double mhz, double sr_msps)
        {
            if (indexedbandplan == null)
                return -1;

            return Enumerable.Range(0, indexedbandplan.Count)
                .Where(i => Math.Abs(ChannelMHz(indexedbandplan[i], "x-freq") - mhz) <= Math.Max(ChannelWidthMHz(indexedbandplan[i]) / 2, 0.04))
                .OrderBy(i => Math.Abs(ChannelMHz(indexedbandplan[i], "sr") / 1000.0 - sr_msps))
                .ThenBy(i => Math.Abs(ChannelMHz(indexedbandplan[i], "x-freq") - mhz))
                .Cast<int?>().FirstOrDefault() ?? -1;
        }

        // the notch that covers this frequency and rate, else its channel (without a channel: the signal itself)
        private void ToggleNotchAt(double mhz, double sr_msps)
        {
            BATCSpectrumSettings.Notch notch = spectrumSettings.notches.FirstOrDefault(n => NotchCovers(n, mhz, sr_msps));
            int channel = ChannelAt(mhz, sr_msps);

            if (notch == null && channel >= 0)
                ToggleNotch(channel);
            else
                ToggleNotch(notch, mhz, Math.Max(0.045, sr_msps * 1.35));
        }

        // An interfering carrier, also between two channels: twice its width around it, so that it may wander a bit
        private const double LeastFreeNotchMHz = 0.09;

        private void NotchSignal(signal.Sig s) => ToggleNotch(null, s.frequency, Math.Max(LeastFreeNotchMHz, s.sr * 1.35 * 2), true);

        // the notch on a signal at this place of the spectrum, null = none (also while the signal is away)
        private BATCSpectrumSettings.Notch FreeNotchAt(double mhz) =>
            spectrumSettings.notches.FirstOrDefault(n => n.Free && Math.Abs(mhz - n.MHz) <= n.WidthMHz / 2);

        // ---- a notch on a signal follows its carrier (#469) ----

        private const int FollowSeconds = 60;           // so often
        private const double FollowLeastMHz = 0.01;     // less is the noise of the measurement (one value of the spectrum is about 10 kHz)
        private const int ArrowMinutes = 5;             // without a further move the arrow goes

        private DateTime _followed;
        // the last move of a notch: its direction (-1 down, 1 up) and when
        private readonly Dictionary<BATCSpectrumSettings.Notch, (int direction, DateTime moved)> _drift =
            new Dictionary<BATCSpectrumSettings.Notch, (int, DateTime)>();

        // once a second: every FollowSeconds each notch on a signal moves to the narrow carrier inside it, the nearest one.
        // Without one, or with a wider station there (NotchCovers), it stays where it is.
        private void FollowNotchStep(List<signal.Sig> signals)
        {
            if ((DateTime.Now - _followed).TotalSeconds < FollowSeconds)
                return;
            _followed = DateTime.Now;

            bool moved = false;
            foreach (BATCSpectrumSettings.Notch notch in spectrumSettings.notches.Where(n => n.Free))
            {
                signal.Sig carrier = signals.Where(s => NotchCovers(notch, s.frequency, s.sr))
                    .OrderBy(s => Math.Abs(s.frequency - notch.MHz)).FirstOrDefault();
                if (carrier.frequency <= 0 || Math.Abs(carrier.frequency - notch.MHz) <= FollowLeastMHz)
                    continue;

                if (notch.SetMHz <= 0)
                    notch.SetMHz = notch.MHz;
                _drift[notch] = (carrier.frequency > notch.MHz ? 1 : -1, DateTime.Now);
                debug("Spectrum: notch follows its carrier from " + notch.MHz.ToString("0.000", CultureInfo.InvariantCulture)
                    + " to " + carrier.frequency.ToString("0.000", CultureInfo.InvariantCulture) + " MHz");
                notch.MHz = carrier.frequency;
                moved = true;
            }
            if (moved)
                SaveAutoSettings();
        }

        // in the veil, above its red edge: the direction of the last move and how far the notch is from where it was set
        private void DrawDrift(BATCSpectrumSettings.Notch notch, float middle, float bottom)
        {
            if (!_drift.TryGetValue(notch, out var drift) || (DateTime.Now - drift.moved).TotalMinutes >= ArrowMinutes)
                return;

            double khz = (notch.MHz - notch.SetMHz) * 1000.0;
            string text = (drift.direction > 0 ? "\u25BA " : "\u25C4 ") + khz.ToString("+0;-0;0", CultureInfo.InvariantCulture) + " kHz";
            using (var font = new Font("Segoe UI Semibold", 8f))
            {
                SizeF size = tmp.MeasureString(text, font);
                tmp.DrawString(text, font, Brushes.White, middle - size.Width / 2, bottom - size.Height);
            }
        }

        // for the menu and the key N of a video: null = the tuner has no frequency, else whether its channel is notched
        public bool? TunerNotched(int rx)
        {
            if (rx < 0 || rx >= tuner_state.Length || tuner_state[rx].frequency <= 0)
                return null;

            return Notched(tuner_state[rx].frequency, tuner_state[rx].sr);
        }

        public void ToggleNotchOfTuner(int rx)
        {
            if (TunerNotched(rx) != null)
                ToggleNotchAt(tuner_state[rx].frequency, tuner_state[rx].sr);
        }

        // ---- the blacklist: stations by name (testing, traffic that nobody wants on a tuner) ----

        private readonly object _black_lock = new object();     // the zones (spectrumSettings.blacklistZones) are used by several threads

        // the same test as for a notch: the frequency lies in the zone and the rate is not much above that of the zone
        private static bool InZone(BATCSpectrumSettings.BlackZone z, double mhz, double sr_msps) =>
            Math.Abs(mhz - z.MHz) <= Math.Max(z.WidthMHz / 2, 0.04) && sr_msps * 1.35 <= Math.Max(z.WidthMHz * 2.5, 0.18);

        // zones of names that are not on the list any more are dropped (the stations may show again)
        private void DropOldZones()
        {
            lock (_black_lock)
                spectrumSettings.blacklistZones.RemoveAll(z => !spectrumSettings.blacklist.Any(pattern => NameMatches(pattern, z.Name)));
        }

        public int BlacklistCount => spectrumSettings.blacklist.Count;

        // the list is used or not (the "BL" button of the tuner bar); the names and the remembered channels stay
        public bool BlacklistOn
        {
            get => spectrumSettings.blacklistOn;
            set
            {
                if (spectrumSettings.blacklistOn == value)
                    return;
                spectrumSettings.blacklistOn = value;
                debug("Spectrum: blacklist " + (value ? "on" : "off"));
                SaveAutoSettings();
            }
        }

        public List<string> Blacklist
        {
            get => spectrumSettings.blacklist.ToList();
            set
            {
                spectrumSettings.blacklist = value.Select(n => n.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                DropOldZones();
                SaveAutoSettings();
            }
        }

        // the name of the station on a tuner (service name of the stream, else what the spectrum knows), null if there is none
        public string TunerStationName(int rx)
        {
            if (rx < 0 || rx >= tuner_state.Length || TunerFree(rx))
                return null;
            if (!string.IsNullOrWhiteSpace(_tuner_name[rx]))
                return _tuner_name[rx].Trim();
            string name = NameOf(CurrentSignals().FirstOrDefault(s => Covers(s, rx_blocks[rx, 0])));
            return name.Length > 0 ? name : null;
        }

        // "Add to blacklist" on a tuner: its station is no longer shown or tuned by the automatics, the tuner stops
        public void AddTunerToBlacklist(int rx)
        {
            string name = TunerStationName(rx);
            if (name == null)
                return;

            TunerState state = tuner_state[rx];
            double mhz = state.frequency;
            float sr = state.sr;
            AddToBlacklist(name);
            debug("Spectrum: \"" + name + "\" added to the blacklist");
            if (TunerPinned?.Invoke(rx) != true)
                StopByProgram(rx);
            CheckBlacklistedName(name, mhz, sr);
        }

        public void AddToBlacklist(string name)
        {
            name = name?.Trim();
            if (string.IsNullOrEmpty(name) || spectrumSettings.blacklist.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                return;
            spectrumSettings.blacklist.Add(name);
            SaveAutoSettings();
        }

        public void RemoveFromBlacklist(string name)
        {
            if (spectrumSettings.blacklist.RemoveAll(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) > 0)
            {
                DropOldZones();     // the remembered channels belong to names that are not known any more: the stations may show again
                SaveAutoSettings();
            }
        }

        private static bool NameMatches(string pattern, string name)
        {
            if (string.IsNullOrWhiteSpace(pattern) || string.IsNullOrWhiteSpace(name))
                return false;
            string regex = "^" + System.Text.RegularExpressions.Regex.Escape(pattern.Trim()).Replace("\\*", ".*") + "$";
            return System.Text.RegularExpressions.Regex.IsMatch(name.Trim(), regex, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        private bool NameBlacklisted(string name) => spectrumSettings.blacklistOn && spectrumSettings.blacklist.Any(pattern => NameMatches(pattern, name));

        // a signal with a name of the list, or in a channel where such a name was read (the name is only known while a tuner decodes it: afterwards
        // the signal must not be tuned again, the channel is left out like a notch)
        private bool Blacklisted(signal.Sig s)
        {
            if (!spectrumSettings.blacklistOn || spectrumSettings.blacklist.Count == 0)
                return false;
            if (NameBlacklisted(s.callsign))
                return true;
            lock (_black_lock)
                return spectrumSettings.blacklistZones.Any(z => InZone(z, s.frequency, s.sr));
        }

        // a name that has been read (service name of a tuner): on the list, the frequency is remembered and the tuners of the automatic on it stop
        private void CheckBlacklistedName(string name, double freq_mhz, float sr)
        {
            if (spectrumSettings.blacklist.Count == 0 || !NameBlacklisted(name))
                return;

            double width = Math.Max(0.045, sr * 1.35);
            bool is_new;
            lock (_black_lock)
            {
                BATCSpectrumSettings.BlackZone zone = spectrumSettings.blacklistZones.FirstOrDefault(z => InZone(z, freq_mhz, sr));
                is_new = zone == null;
                if (is_new)
                    spectrumSettings.blacklistZones.Add(new BATCSpectrumSettings.BlackZone { Name = name, MHz = freq_mhz, WidthMHz = width });
                else if (width > zone.WidthMHz)
                    zone.WidthMHz = width;      // the rate of the station was not known before: the zone grows to it
            }

            if (is_new)
            {
                debug("Spectrum: \"" + name + "\" is on the blacklist (" + freq_mhz.ToString("0.000", CultureInfo.InvariantCulture) + " MHz, channel left out)");
                SaveAutoSettings();
            }
            for (int rx = 0; rx < _tuners && rx < tuner_state.Length; rx++)
            {
                TunerState state = tuner_state[rx];
                // a tuner that was set by hand stays, so does one that records or streams
                if (!state.stopped && state.frequency > 0 && Math.Abs(state.frequency - freq_mhz) < Math.Max(width / 2, 0.04)
                    && !_held[rx] && TunerPinned?.Invoke(rx) != true)
                    StopByProgram(rx);
            }
        }

        private DeadStation DeadEntry(signal.Sig s) =>
            _dead.FirstOrDefault(d => Math.Abs(d.Key - s.frequency) < Math.Max(SameStationMHz, s.sr / 2)).Value;

        // not to be taken by the automatic now: waiting for its retry, or given up
        private bool Dead(signal.Sig s)
        {
            DeadStation dead = DeadEntry(s);
            return dead != null && (dead.Failures > 1 || (DateTime.Now - dead.Failed).TotalSeconds < RetrySeconds);
        }

        // the colour of the letter of a free station: orange = the retry is to come, red = the retry failed too
        private Brush LetterBrush(signal.Sig s)
        {
            DeadStation dead = DeadEntry(s);
            return dead == null ? Brushes.White : dead.Failures > 1 ? Brushes.Red : Brushes.Orange;
        }

        // the automatic has tuned this tuner and waits for the lock
        private bool AutoTuning(int rx) => rx >= 0 && rx < _auto_since.Length && _auto_since[rx] != DateTime.MinValue && !TunerLocked(rx);

        // once a second: give up tuners of the automatic that never locked, forget dead stations that are gone
        private void DeadStationStep(List<signal.Sig> signals)
        {
            DateTime now = DateTime.Now;

            for (int rx = 0; rx < _tuners && rx < tuner_state.Length; rx++)
            {
                // a lock, by whoever tuned it, clears what was noted about this frequency
                if (!tuner_state[rx].stopped && TunerLocked(rx))
                {
                    double locked = tuner_state[rx].frequency;
                    foreach (double mhz in _dead.Keys.Where(k => Math.Abs(k - locked) < SameStationMHz).ToList())
                        _dead.Remove(mhz);
                }
                if (_auto_since[rx] == DateTime.MinValue)
                    continue;
                if (TunerLocked(rx) || _held[rx] || tuner_state[rx].stopped)
                    _auto_since[rx] = DateTime.MinValue;
                else if ((now - _auto_since[rx]).TotalSeconds > DeadSeconds)
                {
                    _auto_since[rx] = DateTime.MinValue;
                    double mhz = tuner_state[rx].frequency;
                    double known = _dead.Keys.FirstOrDefault(k => Math.Abs(k - mhz) < SameStationMHz);
                    if (known <= 0)
                        _dead[known = mhz] = new DeadStation();
                    DeadStation dead = _dead[known];
                    dead.Seen = dead.Failed = now;
                    dead.Failures++;
                    debug("Spectrum: tuner " + (rx + 1) + " never locked on " + mhz.ToString("0.000", CultureInfo.InvariantCulture) + " MHz, "
                        + (dead.Failures > 1 ? "given up" : "one more try in " + RetrySeconds + " s"));
                    StopByProgram(rx);
                }
            }

            foreach (double mhz in _dead.Keys.ToList())
            {
                if (signals.Any(s => Math.Abs(mhz - s.frequency) < Math.Max(SameStationMHz, s.sr / 2)))
                    _dead[mhz].Seen = now;
                else if ((now - _dead[mhz].Seen).TotalSeconds > DeadForgetSeconds)
                    _dead.Remove(mhz);
            }
        }

        // the notches on a signal: a red veil over its frequencies, down to the bandplan
        private void DrawFreeNotches()
        {
            double first = sigs.FrequencyAt(0, 922), last = sigs.FrequencyAt(921, 922);
            if (last <= first)
                return;

            float pixels_per_value = _spectrum.Width / 922f;
            using (var veil = new SolidBrush(Color.FromArgb(60, 230, 40, 40)))
            using (var edge = new SolidBrush(Color.FromArgb(230, 200, 40, 40)))
            {
                foreach (BATCSpectrumSettings.Notch notch in spectrumSettings.notches.Where(n => n.Free).ToList())
                {
                    float left = (float)((notch.MHz - notch.WidthMHz / 2 - first) / (last - first) * 921) * pixels_per_value;
                    float width = (float)(notch.WidthMHz / (last - first) * 921) * pixels_per_value;
                    tmp.FillRectangle(veil, left, 0, width, _spectrum.Height - bandplan_height);
                    tmp.FillRectangle(edge, left, _spectrum.Height - bandplan_height - 5, width, 5);
                    DrawDrift(notch, left + width / 2, _spectrum.Height - bandplan_height - 6);
                }
            }
        }

        // the notched channels in the bandplan, in red
        private void DrawNotches()
        {
            DrawFreeNotches();

            if (channels == null || indexedbandplan == null || spectrumSettings.notches.Count == 0)
                return;

            using (var fill = new SolidBrush(Color.FromArgb(230, 200, 40, 40)))
            {
                for (int i = 0; i < indexedbandplan.Count && i < channels.Length; i++)
                {
                    if (NotchOf(indexedbandplan[i]) != null)
                        tmp.FillRectangle(fill, channels[i].X + (int)Math.Round(RasterShiftPixels), channels[i].Y + height - bandplan_height, channels[i].Width, channels[i].Height);
                }
            }
        }
    }
}
