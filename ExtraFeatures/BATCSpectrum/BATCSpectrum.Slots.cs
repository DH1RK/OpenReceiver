using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace opentuner.ExtraFeatures.BATCSpectrum
{
    // The tuners in the spectrum (#337), the same for every number of them. A signal no tuner is on carries a letter (from left to
    // right), a received signal the number of its tuner. A left click takes the signal with the selected tuner, or the next free
    // one; a right click opens the field of the tuners; a click on the video field of a free tuner offers the signals.
    public partial class BATCSpectrum
    {
        private const int HoldSeconds = 15;         // so long a tuner keeps its signal after the carrier is gone (simplex QSO)
        private const int ReturnSeconds = 2;        // a signal that was away this long is one that came back

        private readonly DateTime[] _seen_at = new DateTime[MaxTuners];
        private Point? _mouse;
        private readonly string[] _tuner_name = new string[MaxTuners];     // the service name of what each tuner receives

        // the tuner that was chosen last (video, spectrum, tabs), -1 for none
        public int SelectedTuner { get; set; } = -1;

        public void SetTunerName(int rx, string name)
        {
            if (rx >= 0 && rx < _tuner_name.Length && !string.IsNullOrWhiteSpace(name))
                _tuner_name[rx] = name.Trim();
        }

        // free: stopped, never tuned, or without lock and signal for longer than the hold time
        public bool TunerFree(int rx)
        {
            if (rx < 0 || rx >= tuner_state.Length)
                return false;

            TunerState state = tuner_state[rx];
            if (state.stopped || rx_blocks[rx, 0] <= 0)
                return true;
            if (TunerLocked(rx))
                return false;

            DateTime last = _seen_at[rx] > state.changed ? _seen_at[rx] : state.changed;
            return (DateTime.Now - last).TotalSeconds > HoldSeconds;
        }

        private bool MarkerShown(int rx)
        {
            return rx_blocks[rx, 0] > 0 && !TunerFree(rx);
        }

        private List<signal.Sig> CurrentSignals()
        {
            try
            {
                return sigs.signalsData.ToList();
            }
            catch (Exception)
            {
                return new List<signal.Sig>();      // the list changed while it was copied
            }
        }

        private static bool Covers(signal.Sig s, double bin) => bin >= s.fft_start && bin <= s.fft_stop;

        private const int UnlockedSeconds = 5;      // without a lock so long, the tuner may take another symbol rate
        private const int SteadySeconds = 3;        // which the spectrum has shown so long
        private readonly DateTime[] _unlocked_since = new DateTime[MaxTuners];     // MinValue = locked
        private readonly float[] _other_sr = new float[MaxTuners];                 // the other rate the spectrum shows there
        private readonly DateTime[] _other_since = new DateTime[MaxTuners];

        // Once a second (the timer of the AutoTune): which tuners still have their signal. A signal that comes back within the
        // hold time with another symbol rate (the other station of a QSO) is taken over by the tuner that waits for it. So
        // is, after any break, a rate that stays while the tuner does not lock (#471).
        private void HoldStep()
        {
            DateTime now = DateTime.Now;
            List<signal.Sig> signals = CurrentSignals();

            for (int rx = 0; rx < _tuners && rx < tuner_state.Length; rx++)
            {
                TunerState state = tuner_state[rx];
                if (state.stopped || rx_blocks[rx, 0] <= 0)
                {
                    _unlocked_since[rx] = _other_since[rx] = DateTime.MinValue;
                    continue;
                }

                if (TunerLocked(rx))
                    _unlocked_since[rx] = DateTime.MinValue;
                else if (_unlocked_since[rx] == DateTime.MinValue)
                    _unlocked_since[rx] = now;

                signal.Sig on = signals.FirstOrDefault(s => Covers(s, rx_blocks[rx, 0]));
                if (on.frequency <= 0)
                {
                    if (TunerLocked(rx))
                        _seen_at[rx] = now;
                    _other_since[rx] = DateTime.MinValue;
                    continue;
                }

                // another rate, on this frequency (not a wide neighbour that reaches over it)
                bool other = Math.Abs(on.sr - state.sr) > 0.0005f && Math.Abs(on.frequency - state.frequency) < Math.Max(SameStationMHz, on.sr / 2);
                if (!other)
                    _other_since[rx] = DateTime.MinValue;
                else if (_other_since[rx] == DateTime.MinValue || Math.Abs(on.sr - _other_sr[rx]) > 0.0005f)
                {
                    _other_sr[rx] = on.sr;
                    _other_since[rx] = now;
                }

                bool came_back = _seen_at[rx] != DateTime.MinValue && (now - _seen_at[rx]).TotalSeconds >= ReturnSeconds
                    && (now - _seen_at[rx]).TotalSeconds <= HoldSeconds;
                _seen_at[rx] = now;

                if (came_back && !TunerLocked(rx)
                    && Math.Abs(on.sr - state.sr) > 0.0005f)
                {
                    debug("Spectrum: tuner " + (rx + 1) + " follows the returned signal with " + (on.sr * 1000).ToString("0") + " kS");
                    TuneToSignal(rx, on);
                }
                else if (other && _unlocked_since[rx] != DateTime.MinValue && (now - _unlocked_since[rx]).TotalSeconds >= UnlockedSeconds
                    && (now - _other_since[rx]).TotalSeconds >= SteadySeconds)
                {
                    debug("Spectrum: tuner " + (rx + 1) + " without a lock, the signal there has " + (on.sr * 1000).ToString("0") + " kS");
                    _unlocked_since[rx] = now;      // the new rate gets its time
                    _other_since[rx] = DateTime.MinValue;
                    TuneToSignal(rx, on);
                }
            }
        }

        // ---- what is under the mouse ----

        private signal.Sig SignalAt(int x)
        {
            double bin = x / (_spectrum.Width / 922f);
            return CurrentSignals().FirstOrDefault(s => Covers(s, bin));
        }

        // the tuner that shows its number on this signal, -1 if none
        private int BusyTunerOn(signal.Sig s)
        {
            for (int rx = 0; rx < _tuners && rx < tuner_state.Length; rx++)
            {
                if (MarkerShown(rx) && Covers(s, rx_blocks[rx, 0]))
                    return rx;
            }
            return -1;
        }

        // who takes this signal: a free tuner that already stands there, else the selected one if it is free, else the next free
        // one, else (all busy) the selected one
        private int NextTunerFor(signal.Sig s)
        {
            for (int rx = 0; rx < _tuners; rx++)
            {
                if (!tuner_state[rx].stopped && rx_blocks[rx, 0] > 0 && Covers(s, rx_blocks[rx, 0]))
                    return rx;
            }

            if (SelectedTuner >= 0 && SelectedTuner < _tuners && TunerFree(SelectedTuner))
                return SelectedTuner;

            // a free one: the scanning tuner and those held by hand last
            for (int rx = 0; rx < _tuners; rx++)
            {
                if (TunerFree(rx) && rx != _scan_tuner && !_held[rx])
                    return rx;
            }
            for (int rx = 0; rx < _tuners; rx++)
            {
                if (TunerFree(rx) && rx != _scan_tuner)
                    return rx;
            }

            return SelectedTuner >= 0 && SelectedTuner < _tuners ? SelectedTuner : 0;
        }

        private void SlotLeftClick(int x, int y)
        {
            signal.Sig s = SignalAt(x);
            if (s.frequency > 0)
            {
                int rx = BusyTunerOn(s);
                if (rx < 0)
                {
                    rx = NextTunerFor(s);
                    TuneToSignal(rx, s);
                    HoldByHand(rx);
                }
                OnTunerSelected?.Invoke(rx);
                return;
            }

            int marker = MarkerUnder(new Point(x, y));
            if (marker >= 0)
                OnTunerSelected?.Invoke(marker);
        }

        // ---- the field of the tuners and the signal list ----

        private TunerPicker.Tile TileOf(int rx, List<signal.Sig> signals)
        {
            TunerState state = tuner_state[rx];
            bool free = TunerFree(rx);
            var tile = new TunerPicker.Tile { Free = free, Locked = TunerLocked(rx), Selected = rx == SelectedTuner, Line1 = "free", Line2 = "",
                Shape = ShapeOf?.Invoke(rx) ?? opentuner.MediaSources.TunerShape.None };
            string frequency = state.frequency > 0 ? state.frequency.ToString("0.000", CultureInfo.InvariantCulture) : "";

            if (!free)
            {
                signal.Sig on = signals.FirstOrDefault(s => Covers(s, rx_blocks[rx, 0]));
                // the service name of the received stream, else what the spectrum knows of the signal, else the frequency
                tile.Line1 = !string.IsNullOrEmpty(_tuner_name[rx]) ? _tuner_name[rx]
                    : NameOf(on).Length == 0 ? frequency : NameOf(on);
                tile.Line2 = (state.sr * 1000).ToString("0") + " kS";
            }
            else if (!state.stopped && frequency.Length > 0)
                tile.Line2 = "at " + frequency;

            tile.Mark = rx == _scan_tuner ? "S" : _held[rx] ? "H" : "";

            string mode = TuneModeText(rx);
            if (mode.Length > 0)
                tile.Line2 = (tile.Line2 + "  " + mode).Trim();

            return tile;
        }

        private void ShowTunerPicker(int x, int y, string title, Action<int> chosen, string extra = null, Action extra_chosen = null,
            Action<int> right_chosen = null, string extra2 = null, Action extra2_chosen = null)
        {
            List<signal.Sig> signals = CurrentSignals();
            var tiles = Enumerable.Range(0, Math.Min(_tuners, tuner_state.Length)).Select(rx => TileOf(rx, signals)).ToList();
            TunerPicker.Show(_spectrum, new Point(x, y), title, tiles, chosen, extra, extra_chosen, right_chosen, extra2, extra2_chosen);
        }

        // right click in the signal area: the frequency under the mouse (of the signal if there is one) for the chosen tuner
        private void PickTunerForPoint(int x, int y)
        {
            float bin = x / (_spectrum.Width / 922f);
            double freq_mhz = sigs.FrequencyAt(bin, 922);
            uint signal_sr = 0;

            signal.Sig s = SignalAt(x);
            if (s.frequency > 0)
            {
                freq_mhz = s.frequency;
                signal_sr = Convert.ToUInt32(s.sr * 1000.0);
            }

            uint freq = Convert.ToUInt32(freq_mhz * 1000.0);    // kHz
            string title = freq_mhz.ToString("0.000", CultureInfo.InvariantCulture) + " MHz" + (signal_sr > 0 ? ", " + signal_sr + " kS" : "");

            // the entries below the tuners: a notch that is there is removed, else the channel or just this signal is notched
            BATCSpectrumSettings.Notch free_notch = FreeNotchAt(freq_mhz) ?? FreeNotchAt(sigs.FrequencyAt(bin, 922));
            string extra = null, extra2 = null;
            Action extra_action = null, extra2_action = null;
            if (free_notch != null)
            {
                extra = "Remove notch";
                extra_action = () => ToggleNotch(free_notch, free_notch.MHz, free_notch.WidthMHz);
            }
            else if (s.frequency > 0)
            {
                extra = Notched(s) ? "Remove notch" : "Notch channel";
                extra_action = () => ToggleNotchAt(s.frequency, s.sr);
                if (!Notched(s))
                {
                    extra2 = "Notch this signal";
                    extra2_action = () => NotchSignal(s);
                }
            }

            ShowTunerPicker(x, y, title, rx =>
            {
                debug("Spectrum right click - RX: " + rx + " Freq: " + freq + " SR: " + signal_sr);
                OnSpectrumRightClick?.Invoke(rx, freq, signal_sr);
                HoldByHand(rx);
            },
            extra, extra_action,
            rx =>
            {
                ClearTuner(rx);
                StopByProgram(rx);
            }, extra2, extra2_action);
        }

        // the open signal menu of a free tuner and the tuner whose menu was closed last, with the time (#491)
        private ContextMenuStrip _signal_menu;
        private int _signal_menu_rx = -1;
        private int _signal_menu_closed_rx = -1;
        private long _signal_menu_closed_at;

        // A click anywhere outside the signal menu closes it and still does what it does there. The menu alone does not notice
        // every such click, and while it is open the keys go to it (#491).
        private sealed class ClickOutside : IMessageFilter
        {
            public ContextMenuStrip Menu;

            public bool PreFilterMessage(ref Message m)
            {
                const int WM_NCLBUTTONDOWN = 0x00A1, WM_LBUTTONDOWN = 0x0201, WM_RBUTTONDOWN = 0x0204, WM_MBUTTONDOWN = 0x0207;
                if ((m.Msg == WM_LBUTTONDOWN || m.Msg == WM_RBUTTONDOWN || m.Msg == WM_MBUTTONDOWN || m.Msg == WM_NCLBUTTONDOWN)
                    && Menu.Visible && !Menu.Bounds.Contains(Cursor.Position))
                    Menu.Close();
                return false;
            }
        }

        // click on the video field of a free tuner: the signals of the spectrum, from left to right. Another click in that
        // field closes the menu again (#491).
        public void ShowSignalMenu(int rx, Control control, Point at)
        {
            if (rx < 0 || rx >= _tuners)
                return;

            if (_signal_menu != null && _signal_menu.Visible)
            {
                bool same = _signal_menu_rx == rx;
                _signal_menu.Close();
                if (same)
                    return;
            }
            else if (rx == _signal_menu_closed_rx && Environment.TickCount64 - _signal_menu_closed_at < 500)
            {
                _signal_menu_closed_rx = -1;
                return;     // this click has just closed it
            }

            var menu = new ContextMenuStrip();
            menu.Items.Add(new ToolStripLabel("Tuner " + (rx + 1) + ": choose a signal"));
            menu.Items.Add(new ToolStripSeparator());

            // first the received signals by the number of their tuner, below a line the new ones with the letters of the spectrum
            List<signal.Sig> signals = CurrentSignals().Where(Labelled).OrderBy(s => s.fft_centre).ToList();
            var received = signals.Where(s => BusyTunerOn(s) >= 0).OrderBy(BusyTunerOn).ToList();
            var fresh = signals.Where(s => BusyTunerOn(s) < 0).ToList();

            foreach (signal.Sig s in received)
                menu.Items.Add(SignalEntry(rx, s, (BusyTunerOn(s) + 1).ToString()));

            if (received.Count > 0 && fresh.Count > 0)
                menu.Items.Add(new ToolStripSeparator());

            char letter = 'A';
            foreach (signal.Sig s in fresh)
                menu.Items.Add(SignalEntry(rx, s, (letter++).ToString()));

            if (signals.Count == 0)
                menu.Items.Add(new ToolStripMenuItem("No signal in the spectrum") { Enabled = false });

            // the station on this tuner can go to the blacklist
            string station = TunerStationName(rx);
            if (station != null)
            {
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(new ToolStripMenuItem("Add \"" + station + "\" to the blacklist (BL)", null, (sender, e) => AddTunerToBlacklist(rx)));
            }

            var outside = new ClickOutside { Menu = menu };
            menu.Closed += (sender, e) =>
            {
                Application.RemoveMessageFilter(outside);
                // only a click can be the one that comes back to the field: not Esc or a chosen signal
                if (e.CloseReason != ToolStripDropDownCloseReason.Keyboard && e.CloseReason != ToolStripDropDownCloseReason.ItemClicked)
                {
                    _signal_menu_closed_rx = rx;
                    _signal_menu_closed_at = Environment.TickCount64;
                }
                _spectrum.BeginInvoke(new MethodInvoker(menu.Dispose));
            };
            _signal_menu = menu;
            _signal_menu_rx = rx;
            Application.AddMessageFilter(outside);
            menu.Show(control, at);
        }

        private ToolStripMenuItem SignalEntry(int rx, signal.Sig s, string key)
        {
            string text = key + "    " + s.frequency.ToString("0.000", CultureInfo.InvariantCulture) + " MHz    " + (s.sr * 1000).ToString("0") + " kS";
            if (NameOf(s).Length > 0)
                text += "    " + NameOf(s);

            return new ToolStripMenuItem(text, null, (sender, e) =>
            {
                TuneToSignal(rx, s);
                HoldByHand(rx);
                OnTunerSelected?.Invoke(rx);
            });
        }

        // ---- the tuner bar in the menu (MainForm.TunerBar.cs) ----

        internal List<TunerPicker.Tile> TunerTiles()
        {
            List<signal.Sig> signals = CurrentSignals();
            return Enumerable.Range(0, Math.Min(_tuners, tuner_state.Length)).Select(rx => TileOf(rx, signals)).ToList();
        }

        // the signals from left to right to the tuners 1, 2, 3 ...; a further tuner that stands on one of them counts as free
        public void FillFromLeft(bool with_beacon)
        {
            List<signal.Sig> signals = CurrentSignals().Where(Labelled).Where(s => with_beacon || !signal.IsBeacon(s.frequency)).Where(s => !OutsideReceiverWindow(s))
                .OrderBy(s => s.fft_centre).Take(Math.Min(Math.Min(_tuners, tuner_state.Length), TunerLimit?.Invoke() ?? _tuners)).ToList();
            if (signals.Count == 0)
                return;

            debug("Spectrum: " + signals.Count + " signals to the tuners from left to right" + (with_beacon ? "" : ", without the beacon"));
            for (int rx = 0; rx < signals.Count; rx++)
            {
                TunerState state = tuner_state[rx];
                bool there = !TunerFree(rx) && Covers(signals[rx], rx_blocks[rx, 0]) && Math.Abs(state.sr - signals[rx].sr) < 0.0005f;
                if (!there)
                    TuneToSignal(rx, signals[rx]);
            }

            // the other tuners that stand on one of these signals are stopped: the mark in the spectrum is cleared and the decoder of the source ends,
            // else its video goes on with the picture of the tuner that has the signal now (the frequency still tells after the mark is gone)
            for (int rx = signals.Count; rx < _tuners && rx < tuner_state.Length; rx++)
            {
                TunerState state = tuner_state[rx];
                bool on_signal = rx_blocks[rx, 0] > 0 && signals.Any(s => Covers(s, rx_blocks[rx, 0]));
                bool same_station = state.frequency > 0 && signals.Any(s => Math.Abs(state.frequency - s.frequency) < Math.Max(SameStationMHz, s.sr / 2));
                if (on_signal || same_station)
                {
                    ClearTuner(rx);
                    StopByProgram(rx);
                }
            }
        }

        // ---- drawing ----

        // The numbers and letters stand in the first row of the grid, under the frequencies at the top
        private const float FrequencyLabelBottom = 16f;

        private float TopRowCentre => Math.Max(height / 16f, FrequencyLabelBottom + TunerMarker.NumberDiameter / 2f);

        // the beacon always has a name: the one a receiver has read, else its known service name
        private const string BeaconServiceName = "A71A";

        private static string NameOf(signal.Sig s)
        {
            if (!string.IsNullOrWhiteSpace(s.callsign))
                return s.callsign.Trim();
            return signal.IsBeacon(s.frequency) ? BeaconServiceName : "";
        }

        // the level below the beacon; the beacon itself is the reference. Empty if levels are not shown
        private string LevelOf(signal.Sig s)
        {
            if (!setup.ShowDbb)
                return "";
            if (signal.IsBeacon(s.frequency))
                return "0dBb ref.";
            return float.IsNaN(s.dbb) ? "" : s.dbb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "dBb";
        }

        // a signal that gets a label (weaker ones are only drawn, unless a tuner is on them; notched and blacklisted ones are left out, also by the automatics)
        private bool Labelled(signal.Sig s)
        {
            return TunerOnSignal(s) >= 0 || (!Notched(s) && !Blacklisted(s) && (float.IsNaN(s.dbb) || s.dbb >= spectrumSettings.threshold));
        }

        // ---- the texts of the signals: at the bottom, in the last rows of the grid ----

        private struct SignalText
        {
            public signal.Sig Signal;
            public string[] Lines;          // symbol rate, level (if shown), frequency, callsign (may be empty)
            public float Centre, Width;
        }

        private void DrawSignalTexts(List<signal.Sig> signals)
        {
            float scale = _spectrum.Width / 922f;
            float bottom = _spectrum.Height - bandplan_height - 2;

            using (Font font = ScaledFont("Segoe UI Semibold", 10))
            using (var format = new StringFormat { Alignment = StringAlignment.Center })
            {
                float line_height = font.GetHeight(tmp);
                var texts = signals.Where(Labelled).OrderBy(s => s.fft_centre).Select(s =>
                {
                    // the callsign at the bottom, away from the noise line; without one the line stays empty, so the others stand level
                    string level = LevelOf(s);
                    var lines = new List<string> { (s.sr * 1000).ToString("#kS"), s.frequency.ToString("#.000"), NameOf(s) };
                    if (level.Length > 0)
                        lines.Insert(1, level);
                    return new SignalText { Signal = s, Lines = lines.ToArray(),
                        Centre = s.fft_centre * scale, Width = lines.Max(line => tmp.MeasureString(line, font).Width) };
                }).ToList();

                // all lines where there is room, else only symbol rate and callsign (or frequency), neighbours on two levels
                var placed = new List<RectangleF>();
                var crowded = new List<SignalText>();
                for (int i = 0; i < texts.Count; i++)
                {
                    SignalText text = texts[i];
                    bool overlaps = texts.Where((other, k) => k != i).Any(other => Math.Abs(other.Centre - text.Centre) < (other.Width + text.Width) / 2f - 4f);
                    if (overlaps)
                        crowded.Add(text);
                    else
                        placed.Add(DrawSignalText(text, text.Lines, bottom, font, format));
                }

                // stations with a callsign first: they get the lower level, a carrier without a name gives way
                foreach (SignalText text in crowded.OrderByDescending(t => NameOf(t.Signal).Length > 0))
                {
                    string name = text.Lines[text.Lines.Length - 1];
                    var lines = new[] { text.Lines[0], name.Length > 0 ? name : text.Lines[text.Lines.Length - 2] };
                    float width = lines.Max(line => tmp.MeasureString(line, font).Width);
                    var low = new RectangleF(text.Centre - width / 2f, bottom - 2 * line_height, width, 2 * line_height);
                    var high = new RectangleF(low.X, low.Y - 2 * line_height, width, low.Height);
                    Func<RectangleF, float> covered = area => placed.Sum(other => { RectangleF part = RectangleF.Intersect(area, other); return part.Width * part.Height; });
                    placed.Add(DrawSignalText(text, lines, covered(low) <= covered(high) ? bottom : bottom - 2 * line_height, font, format));
                }

                // under the mouse: everything
                Point? mouse = _mouse;
                if (mouse == null || mouse.Value.Y > _spectrum.Height - bandplan_height)
                    return;

                foreach (SignalText text in texts.Where(t => Covers(t.Signal, mouse.Value.X / scale)).Take(1))
                {
                    using (var back = new SolidBrush(Color.FromArgb(220, 30, 30, 30)))
                        tmp.FillRectangle(back, text.Centre - text.Width / 2f, bottom - text.Lines.Length * line_height, text.Width, text.Lines.Length * line_height);
                    DrawSignalText(text, text.Lines, bottom, font, format);
                }
            }
        }

        // the lines centred under the signal, standing on this y position; returns the area they take
        private RectangleF DrawSignalText(SignalText text, string[] lines, float bottom, Font font, StringFormat format)
        {
            float line_height = font.GetHeight(tmp);
            float top = bottom - lines.Length * line_height;
            float width = lines.Max(line => tmp.MeasureString(line, font).Width);
            float centre = Math.Max(width / 2f, Math.Min(_spectrum.Width - width / 2f, text.Centre));

            // the callsign in the colour of the first receiver tuned to this signal (#218), orange if there is none
            int tuner = TunerOnSignal(text.Signal);
            using (var name_brush = new SolidBrush(tuner >= 0 ? TunerMarker.NameColorOf(tuner) : Color.Orange))
            {
                for (int i = 0; i < lines.Length; i++)
                    tmp.DrawString(lines[i], font, i == lines.Length - 1 ? name_brush : Brushes.White, new PointF(centre, top + i * line_height), format);
            }
            return new RectangleF(centre - width / 2f, top, width, lines.Length * line_height);
        }

        // the letters of the free signals and, at the mouse, who takes the signal under it
        private void DrawFreeSignals(List<signal.Sig> signals)
        {
            float scale = _spectrum.Width / 922f;
            float spectrum_h = _spectrum.Height - bandplan_height;
            float diameter = TunerMarker.NumberDiameter;

            using (Font font = ScaledFont("Segoe UI Semibold", 10))
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (var fill = new SolidBrush(Color.FromArgb(220, 30, 30, 30)))
            using (var border = new Pen(Color.Gainsboro, 1.5f))
            {
                char letter = 'A';
                foreach (signal.Sig s in signals.Where(Labelled).OrderBy(s => s.fft_centre).ToList())
                {
                    if (BusyTunerOn(s) >= 0)
                        continue;

                    var circle = new RectangleF(s.fft_centre * scale - diameter / 2f, TopRowCentre - diameter / 2f, diameter, diameter);
                    tmp.FillEllipse(fill, circle);
                    tmp.DrawEllipse(border, circle);
                    tmp.DrawString((letter++).ToString(), font, LetterBrush(s), circle, format);
                }

                Point? mouse = _mouse;
                if (mouse == null || mouse.Value.Y > spectrum_h)
                    return;

                double bin = mouse.Value.X / scale;
                signal.Sig under = signals.FirstOrDefault(s => Covers(s, bin));
                if (under.frequency <= 0)
                    return;

                int busy = BusyTunerOn(under);
                string hint = busy >= 0 ? "Tuner " + (busy + 1) : "→ Tuner " + (NextTunerFor(under) + 1);
                SizeF size = tmp.MeasureString(hint, font);
                float left = Math.Min(mouse.Value.X + 14, _spectrum.Width - size.Width - 6);
                var box = new RectangleF(left, mouse.Value.Y + 14, size.Width + 6, size.Height + 2);
                tmp.FillRectangle(fill, box);
                tmp.DrawString(hint, font, Brushes.White, box, format);
            }
        }
    }
}
