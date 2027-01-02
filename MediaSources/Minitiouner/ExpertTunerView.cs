using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using opentuner.ExtraFeatures.Curves;
using opentuner.Utilities;
using Serilog;

namespace opentuner.MediaSources.Minitiouner
{
    // One tuner's group on the "Expert" tab, top to bottom: I/Q constellation, four gauges (Carrier Lock,
    // SR Lock, RF Power, C/N MER), lock time and the DSTATUS / DSTATUS2 fields of the demodulator as LEDs.
    public class ExpertTunerView
    {
        private const int RawLogIntervalMs = 2000;
        private const double TmgLockThFall = 8; // TMGTHFALL as set in stv0910_regs_init (0x08): lock is lost below this level
        private const int TopPadding = 7; // was 20: everything sits 13 px higher, the group height stays as it was so the last row fits
        private const int FaultHoldMs = 1500; // DSTATUS2 fault bits are cleared by the read, so keep them visible for a moment

        private readonly string _title;
        private readonly CustomGroupBox _group;
        private readonly ConstellationControl _constellation = new ConstellationControl();
        private readonly StationCard _station;
        private readonly GaugeControl _carrier_gauge = new GaugeControl("Carrier Lock", 0, 100, 20, 2);
        private readonly GaugeControl _sr_gauge = new GaugeControl("SR Lock", 0, 60, 10, 2);
        private readonly GaugeControl _rf_gauge;
        private readonly GaugeControl _margin_gauge = new GaugeControl("D-Margin", -5, 15, 5, 5);
        private readonly GaugeControl _snr_gauge = new GaugeControl("Carrier SNR", 0, 30, 5, 5);

        // curves over time (#340), from the history the main window collects
        private readonly CurveBar _mer_curve = new CurveBar(CurveChart.Mer());
        private readonly CurveBar _margin_curve = new CurveBar(CurveChart.Margin());
        private readonly CurveBar _level_curve = new CurveBar(CurveChart.Level("RF Power", "dB"));
        private readonly CurveBar _snr_curve = new CurveBar(CurveChart.Snr());
        private readonly CurveBar _iterations_curve = new CurveBar(CurveChart.Iterations());
        private readonly CurveBar _noise_curve = new CurveBar(CurveChart.Noise());        // only with the chip registers, beside the RF Power
        private readonly CurveBar _errors_curve;
        private readonly CurveBar _ber_curve = new CurveBar(CurveChart.Ber());
        private readonly string _errors_title;
        private readonly bool _chip_registers;
        private readonly bool _two_rows;                // Longmynd: no noise, carrier SNR or iterations
        private string LevelName => _chip_registers ? "RF Power" : "Input Level";  // the same in gauge, values and curve
        private readonly CurveBar _adc_curve = new CurveBar(CurveChart.AdcPeak());     // third row: only with an SDR
        private readonly CurveBar _lost_curve = new CurveBar(CurveChart.Lost());
        private readonly FlexComboBox _window_box = new FlexComboBox();
        private readonly Timer _curve_timer = new Timer { Interval = 1000 };

        // the lamps of a source without chip registers, set by the source (AddStatusLeds, SetStatusLed)
        private readonly FlowLayoutPanel _status_leds = new FlowLayoutPanel();
        private readonly Label _status_header = new Label();
        private LedControl[] _leds = new LedControl[0];
        private long[] _led_until = new long[0];
        private readonly HashSet<Control> _collapsed = new HashSet<Control>();    // the status details that are folded away

        // the blocks of all tuners folded the other way than at the start, the list of the main settings (set by the main window)
        public static List<string> OpenSections = new List<string>();

        // number of the tuner in the program (0-based), which the history is kept under
        public int HistoryTuner { get; set; }
        private readonly GaugeControl _mer_gauge = new GaugeControl("C/N MER", -5, 25, 5, 5);   // -5 .. 25 dB: a strong signal (local generator) reads 15 dB and more, the pointer sat at the end stop

        private readonly Label _lock_time_label = new Label();
        private readonly Label _refresh_label = new Label();
        private readonly Label _verror_label = new Label();
        private readonly Label _agc_label = new Label();
        private readonly Label _lna_label = new Label();

        // DSTATUS
        private readonly LedControl _car_lock_led = new LedControl("CAR_LOCK");
        private readonly LedControl _tmg_quality_led = new LedControl("TMGLOCK_QUALITY");
        private readonly LedControl _lock_definitif_led = new LedControl("LOCK_DEFINITIF");
        private readonly LedControl _ovadc_led = new LedControl("OVADC_DETECT");
        // PDELSTATUS1 / PLHMODCOD / BCHERR
        private readonly LedControl _pkt_lock_led = new LedControl("PKTDELIN_LOCK");
        private readonly LedControl _first_lock_led = new LedControl("FIRST_LOCK");
        private readonly LedControl _bch_flag_led = new LedControl("BCH_ERROR_FLAG");
        private readonly LedControl _specinv_led = new LedControl("SPECINV_DEMOD");
        private readonly Label _bch_label = new Label();
        // DSTATUS2
        private readonly LedControl _delock_led = new LedControl("DEMOD_DELOCK");
        private readonly LedControl _cfr_led = new LedControl("CFR_OVERFLOW");
        private readonly LedControl _gamma_led = new LedControl("GAMMA_OVERUNDER");

        private readonly long[] _fault_until = new long[3]; // CFR, GAMMA, BCH_ERROR_FLAG
        private long _last_raw_log = 0;
        private double _last_cn_needed_db = double.NaN;

        // colour of the border, Color.Empty for the normal one (tuner selected by a click on its video)
        internal Control Box => _group;

        public void SetHighlight(Color color)
        {
            _group.HighlightColor = color;
        }

        public ExpertTunerView(string title, Control parent) : this(title, parent, true)
        {
        }

        // chip_registers = false: for a source without register access (Longmynd, WB SDR). Then the register lamps (DSTATUS,
        // DSTATUS2, PDELSTATUS), the Carrier Lock and SR Lock gauges, noise and refresh time are left out.
        public ExpertTunerView(string title, Control parent, bool chip_registers, bool snr_gauge = false)
        {
            _title = title;
            _chip_registers = chip_registers;
            _two_rows = !chip_registers && !snr_gauge;
            _rf_gauge = new GaugeControl(LevelName, -110, -10, 20, 2);
            // the WB SDR (the view with the SNR gauge) counts frames that could not be decoded, not the errors of the LDPCERR register
            _errors_title = snr_gauge ? "Bad Frames" : "LDPC Errors";
            _errors_curve = new CurveBar(CurveChart.Errors(_errors_title));

            _group = new CustomGroupBox();
            _group.Dock = DockStyle.Top;
            _group.Height = 760; // starting value, FitHeight() sets it from the content
            _group.Text = title;
            _group.Font = new Font("Segoe UI Semibold", 10F, FontStyle.Regular, GraphicsUnit.Point, (byte)0);
            _group.Padding = new Padding(8, TopPadding, 8, 8);

            // Docking is evaluated last-added first, so the controls are added bottom to top.
            var tips = new ToolTip();
            tips.ShowAlways = true;

            // added first, so they are at the bottom: the lamps of a source without registers

            _status_leds.Dock = DockStyle.Top;
            _status_leds.AutoSize = true;
            _status_leds.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _status_leds.Padding = new Padding(2, 2, 0, 0);
            InColumns(_status_leds);
            _status_leds.SizeChanged += (s, e) => FitHeight();
            _status_leds.Visible = false;
            _group.Controls.Add(_status_leds);
            _status_header.Dock = DockStyle.Top;
            _status_header.Height = 20;
            _status_header.Text = "STATUS";
            _status_header.Font = new Font(_group.Font, FontStyle.Bold);
            _status_header.TextAlign = ContentAlignment.BottomLeft;
            _status_header.Visible = false;
            _group.Controls.Add(_status_header);

            _bch_label.Dock = DockStyle.Top;
            _bch_label.Height = 26;
            _bch_label.Text = "BCHERR:  -";
            _bch_label.TextAlign = ContentAlignment.MiddleLeft;
            tips.SetToolTip(_bch_label, "BCHERR register (chip-wide, the same value for both tuners): ERRORFLAG = comparison flag between the counter and the corrected error number, COUNTER = degree of the BCH error location polynomial of the current output frame (max 10 for 2/3 and 5/6, 8 for 8/9 and 9/10, 12 otherwise)");
            _group.Controls.Add(_bch_label);

            if (chip_registers)
            {
            var stream = new FlowLayoutPanel();
            stream.Dock = DockStyle.Top;
            stream.AutoSize = true;
            stream.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            stream.SizeChanged += (s, e) => FitHeight();
            stream.Padding = new Padding(2, 2, 0, 0);
            InColumns(stream);
            AddLed(stream, tips, _pkt_lock_led, "PDELSTATUS1[1] PKTDELIN_LOCK: packet delineator locked");
            AddLed(stream, tips, _first_lock_led, "PDELSTATUS1[0] FIRST_LOCK: packet delineator locked and processing frames (functioning normally)");
            AddLed(stream, tips, _bch_flag_led, "PDELSTATUS1[3] BCH_ERROR_FLAG: a BCH error occurred in one of the previous frames (cleared by the read)");
            AddLed(stream, tips, _specinv_led, "PLHMODCOD[7] SPECINV_DEMOD: the demodulator found the spectrum inverted and corrects it (information, not an error)");
            _group.Controls.Add(stream);

            var stream_header = new Label();
            stream_header.Dock = DockStyle.Top;
            stream_header.Height = 20;
            stream_header.Text = "PDELSTATUS1 / PLHMODCOD / BCHERR";
            stream_header.Font = new Font(_group.Font, FontStyle.Bold);
            stream_header.TextAlign = ContentAlignment.BottomLeft;
            _group.Controls.Add(stream_header);
            MakeCollapsible(stream_header, stream, _bch_label);

            var status = new FlowLayoutPanel();
            status.Dock = DockStyle.Top;
            status.AutoSize = true;
            status.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            status.SizeChanged += (s, e) => FitHeight();
            status.Padding = new Padding(2, 2, 0, 0);
            InColumns(status);
            AddLed(status, tips, _car_lock_led, "DSTATUS[7] CAR_LOCK: carrier lock");
            AddLed(status, tips, _tmg_quality_led, "DSTATUS[6:5] TMGLOCK_QUALITY: 00 timing not locked, 01 in process of being locked, 1x locked");
            AddLed(status, tips, _lock_definitif_led, "DSTATUS[3] LOCK_DEFINITIF: demodulator locked - the official locking indicator");
            AddLed(status, tips, _ovadc_led, "DSTATUS[0] OVADC_DETECT: persistent ADC overflow (more than 1/16 of the samples)");
            AddLed(status, tips, _delock_led, "DSTATUS2[7] DEMOD_DELOCK: LOCK_DEFINITIF went through zero - the lock was lost since the last lock (cleared by a write at every new lock, stays orange while the lock is missing after a loss)");
            AddLed(status, tips, _cfr_led, "DSTATUS2[1] CFR_OVERFLOW: carrier frequency register reached the limit of CFRUP, CFRLOW or the tuner range (cleared by the read)");
            AddLed(status, tips, _gamma_led, "DSTATUS2[0] GAMMA_OVERUNDER: SFR reached the limit of SFRmin or SFRmax (cleared by the read)");
            _group.Controls.Add(status);

            var header = new Label();
            header.Dock = DockStyle.Top;
            header.Height = 20;
            header.Text = "DSTATUS / DSTATUS2";
            header.Font = new Font(_group.Font, FontStyle.Bold);
            header.TextAlign = ContentAlignment.BottomLeft;
            _group.Controls.Add(header);
            MakeCollapsible(header, status);
            }

            // VERROR (left half, DVB-S only), AGC2 and the LNA gain share one row; six columns so that the LNA sits centred under the noise bar (third of three)
            var verror_row = new TableLayoutPanel();
            verror_row.Dock = DockStyle.Top;
            verror_row.Height = 26;
            verror_row.RowCount = 1;
            verror_row.ColumnCount = 6;
            for (int col = 0; col < 6; col++)
                verror_row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 6f));
            verror_row.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            _verror_label.Dock = DockStyle.Fill;
            _verror_label.Margin = new Padding(0);
            _verror_label.Font = new Font("Segoe UI Semibold", 8f);
            _verror_label.Text = "VERROR (Viterbi):  -";
            _verror_label.TextAlign = ContentAlignment.MiddleLeft;
            _agc_label.Dock = DockStyle.Fill;
            _agc_label.Margin = new Padding(0);
            _agc_label.Font = new Font("Segoe UI Semibold", 8f);
            _agc_label.Text = "AGC2  -";
            _agc_label.TextAlign = ContentAlignment.MiddleLeft;
            tips.SetToolTip(_agc_label, "AGC2 = AGC2I, the gain of the demodulator's channel loop behind the Nyquist filter: 0x0000 minimum, 0xFFFF maximum amplification. " +
                                        "AGC2 climbs when little signal is left in the channel (weak signal or none).");
            _lna_label.Dock = DockStyle.Fill;
            _lna_label.Margin = new Padding(0);
            _lna_label.Font = new Font("Segoe UI Semibold", 8f);
            _lna_label.Text = "LNA  -";
            _lna_label.TextAlign = ContentAlignment.MiddleCenter;
            tips.SetToolTip(_lna_label, "LNA = gain of the NIM's own LNA, read back once a second. The RF Power level is calculated from AGC2, the symbol rate and the LNA gain.");
            verror_row.Controls.Add(_verror_label, 0, 0);
            verror_row.SetColumnSpan(_verror_label, 3);
            verror_row.Controls.Add(_agc_label, 3, 0);
            verror_row.Controls.Add(_lna_label, 4, 0);
            verror_row.SetColumnSpan(_lna_label, 2);
            _group.Controls.Add(verror_row);

            // Lock Time (left) and Refresh Time of the status polling (right, the same for both tuners) share one row
            var lock_row = new TableLayoutPanel();
            lock_row.Dock = DockStyle.Top;
            lock_row.Height = 26;
            lock_row.RowCount = 1;
            lock_row.ColumnCount = 2;
            for (int col = 0; col < 2; col++)
                lock_row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            lock_row.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            _lock_time_label.Dock = DockStyle.Fill;
            _lock_time_label.Margin = new Padding(0);
            _lock_time_label.Text = "Lock Time:  -";
            _lock_time_label.TextAlign = ContentAlignment.MiddleLeft;
            _refresh_label.Dock = DockStyle.Fill;
            _refresh_label.Margin = new Padding(0);
            _refresh_label.Text = "Refresh Time:  -";
            _refresh_label.TextAlign = ContentAlignment.MiddleLeft;
            foreach (var label in new Label[] { _lock_time_label, _refresh_label })
                label.Font = new Font("Segoe UI Semibold", 8f);
            lock_row.Controls.Add(_lock_time_label, 0, 0);
            if (chip_registers)
            {
                lock_row.Controls.Add(_refresh_label, 1, 0);
            }
            _group.Controls.Add(lock_row);

            AddCurves(tips);    // below the gauges

            var gauges = new TableLayoutPanel();
            gauges.Dock = DockStyle.Top;
            gauges.Height = 122;   // dials of about 80 px
            gauges.RowCount = 1;
            var all = chip_registers ? new GaugeControl[] { _carrier_gauge, _sr_gauge, _rf_gauge, _mer_gauge }
                    : snr_gauge ? new GaugeControl[] { _rf_gauge, _margin_gauge, _mer_gauge, _snr_gauge }
                    : new GaugeControl[] { _rf_gauge, _margin_gauge, _mer_gauge };
            int gauge_count = all.Length;
            gauges.ColumnCount = gauge_count;
            for (int c = 0; c < gauge_count; c++)
                gauges.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / gauge_count));
            gauges.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            for (int c = 0; c < all.Length; c++)
            {
                all[c].Dock = DockStyle.Fill;
                all[c].Margin = new Padding(2);
                gauges.Controls.Add(all[c], c, 0);
            }
            _group.Controls.Add(gauges);

            _sr_gauge.SetBand(0, TmgLockThFall, Color.Orange); // below TMGTHFALL the demodulator declares the timing lock lost

            // station, constellation and values
            _station = new StationCard(_constellation, LevelName) { Dock = DockStyle.Top };
            _group.Controls.Add(_station);
            string station_key = _title + ": Station";      // in the list: folded away, unfolded is the start
            _station.Expanded = !OpenSections.Contains(station_key);
            _station.SizeChanged += (s, e) => FitHeight();
            _station.ArrowClicked += () =>
            {
                _station.Expanded = !_station.Expanded;
                OpenSections.Remove(station_key);
                if (!_station.Expanded)
                    OpenSections.Add(station_key);
            };

            _group.SizeChanged += (s, e) => FitHeight(); // the LEDs wrap differently when the width changes

            parent.Controls.Add(_group);
            _group.BringToFront(); // stacks the groups top to bottom in creation order
            FitHeight();
        }

        private void AddCurves(ToolTip tips)
        {
            // Three curves side by side: the signal, the error correction, then what only one kind of source has
            int rows = _two_rows ? 2 : 3;
            var grid = new TableLayoutPanel { Dock = DockStyle.Top, Height = rows * 62, ColumnCount = 3, RowCount = rows };
            for (int i = 0; i < 3; i++)
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3f));
            for (int i = 0; i < rows; i++)
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 62f));
            grid.SizeChanged += (s, e) => FitHeight();
            var bars = _chip_registers ? new[] { _level_curve, _mer_curve, _margin_curve, _ber_curve, _iterations_curve, _errors_curve, _noise_curve }
                     : _two_rows ? new[] { _level_curve, _mer_curve, _margin_curve, _ber_curve, _errors_curve }
                     : new[] { _level_curve, _mer_curve, _margin_curve, _ber_curve, _iterations_curve, _errors_curve, _snr_curve, _adc_curve, _lost_curve };
            tips.SetToolTip(_ber_curve, _chip_registers || _two_rows
                ? "Bit error rate of the chip's BER meter, averaged per second"
                : "Bit error rate before the error correction (an estimate of the receiver), averaged per second");
            tips.SetToolTip(_noise_curve, "Noise amplitude relative to the signal amplitude (lower is better): NNOSPLHT (measured on PLHeader and pilots) in DVB-S2, NNOSDATAT (measured on the data) in DVB-S; 0x4000 = 100 % = noise as strong as the signal. The chip filters this value heavily, so it moves slowly");
            tips.SetToolTip(_iterations_curve, _chip_registers
                ? "STATUSITER: LDPC iterations of a frame (DVB-S2), averaged per second"
                : "LDPC iterations per frame (recent average): how hard the error correction works, a signal near its limit needs more");
            tips.SetToolTip(_errors_curve, _errors_title == "Bad Frames"
                ? "Frames that could not be decoded, the highest number of one status poll per second"
                : "LDPCERR: LDPC errors of the current output frame (chip-wide), the highest value per second");
            for (int i = 0; i < bars.Length; i++)
            {
                bars[i].Dock = DockStyle.Fill;
                bars[i].Margin = new Padding(i % 3 == 0 ? 0 : 1, 1, i % 3 == 2 ? 0 : 1, 1);
                grid.Controls.Add(bars[i], i % 3, i / 3);
            }
            _group.Controls.Add(grid);

            var header = new Panel { Dock = DockStyle.Top, Height = 28 };
            var title = new Label { Text = "OVER TIME (gap = no lock)", Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft, Font = new Font(_group.Font, FontStyle.Bold) };
            _window_box.DropDownStyle = ComboBoxStyle.DropDownList;
            _window_box.Items.AddRange(ReceiverHistory.WindowNames);
            _window_box.SelectedIndex = ReceiverHistory.Window;
            _window_box.Width = 80;
            _window_box.Dock = DockStyle.Right;
            _window_box.SelectedIndexChanged += (s, e) => { ReceiverHistory.Window = _window_box.SelectedIndex; UpdateCurves(); };
            tips.SetToolTip(_window_box, "Time window of the curves");
            header.Controls.Add(title);
            header.Controls.Add(_window_box);
            _group.Controls.Add(header);

            _curve_timer.Tick += (s, e) =>
            {
                if (!_group.Visible)
                    return;
                _station.Show(ReceiverHistory.Shared.Latest(HistoryTuner));
                UpdateCurves();
            };
            _curve_timer.Start();
            _group.Disposed += (s, e) => _curve_timer.Dispose();
        }

        private void UpdateCurves()
        {
            if (_window_box.SelectedIndex != ReceiverHistory.Window)
                _window_box.SelectedIndex = ReceiverHistory.Window;

            CurveSample[] samples = ReceiverHistory.Shared.Get(HistoryTuner, ReceiverHistory.WindowSeconds[ReceiverHistory.Window]);
            CurveChart level = CurveChart.Level(LevelName, ReceiverHistory.Shared.LevelUnit(HistoryTuner));
            _mer_curve.SetData(samples);
            _margin_curve.SetData(samples);
            _iterations_curve.SetData(samples);
            _errors_curve.SetData(samples);
            _ber_curve.SetData(samples);
            _noise_curve.SetData(samples);
            _level_curve.SetData(samples, level);
            _snr_curve.SetData(samples);

            // the values of the SDR (ADC peak, lost samples) are the same for all its tuners
            _adc_curve.SetData(samples);
            _lost_curve.SetData(samples);
        }

        // the lamps of a source without chip registers, like DSTATUS of the MiniTiouner; once, after the constructor
        public void AddStatusLeds(params (string Caption, string Tip)[] leds)
        {
            var tips = new ToolTip { ShowAlways = true };
            _leds = new LedControl[leds.Length];
            _led_until = new long[leds.Length];
            for (int i = 0; i < leds.Length; i++)
            {
                _leds[i] = new LedControl(leds[i].Caption);
                AddLed(_status_leds, tips, _leds[i], leds[i].Tip);
            }
            _status_header.Visible = true;
            MakeCollapsible(_status_header, _status_leds, _bch_label);
        }

        // The header gets an arrow and folds what belongs to it away, which is how it starts.
        private void MakeCollapsible(Label header, params Control[] content)
        {
            string key = _title + ": " + header.Text;
            bool open = OpenSections.Contains(key);

            void Apply()
            {
                foreach (Control control in content)
                {
                    control.Visible = open;
                    if (open)
                        _collapsed.Remove(control);
                    else
                        _collapsed.Add(control);
                }
                header.Invalidate();
                FitHeight();
            }

            // the arrow is painted, so that it keeps its colour: orange (as the station name) while something is folded away
            header.Padding = new Padding(18, 0, 0, 0);
            header.Paint += (s, e) => TextRenderer.DrawText(e.Graphics, open ? "\u25BC" : "\u25B6", header.Font,
                new Rectangle(0, 0, 18, header.Height), open ? Color.White : Color.Orange, TextFormatFlags.Left | TextFormatFlags.Bottom);
            header.Cursor = Cursors.Hand;
            header.Click += (s, e) =>
            {
                open = !open;
                OpenSections.Remove(key);
                if (open)
                    OpenSections.Add(key);
                Apply();
            };
            Apply();
        }

        // color null = off; hold: an event that is over at once stays visible for a moment
        public void SetStatusLed(int index, Color? color, bool hold = false)
        {
            if (index < 0 || index >= _leds.Length)
                return;

            long now = Environment.TickCount64;
            if (hold && color.HasValue)
                _led_until[index] = now + FaultHoldMs;
            else if (hold && now < _led_until[index])
                return;

            _leds[index].Set(color ?? LedControl.OffColor);
        }

        // Group height = frame (padding and title) + everything docked at the top, so nothing is cut off or left empty at the bottom.
        private void FitHeight()
        {
            // what the group takes for itself: its padding and the title line (the controls start below it)
            int frame = _group.Height - _group.DisplayRectangle.Height;

            // 6: air between the last row and the bottom line of the frame, which lies a few pixels above the edge
            int height = frame + 6;
            foreach (Control child in _group.Controls)
            {
                if (_leds.Length == 0 && (child == _status_leds || child == _status_header))
                    continue;   // not used by this source (Visible is also false on a tab that is not shown)
                if (_collapsed.Contains(child))
                    continue;
                if (child.Dock == DockStyle.Top)
                    height += child.Height;
            }

            if (_group.Height != height)
                _group.Height = height;
        }

        private const int LampColumns = 4;

        // The lamps of a block in four columns: each as wide as its longest caption, the rest of the width shared out
        private static void InColumns(FlowLayoutPanel panel)
        {
            panel.Layout += (s, e) =>
            {
                var lamps = new List<LedControl>();
                foreach (Control child in panel.Controls)
                    if (child is LedControl lamp)
                        lamps.Add(lamp);

                var widths = new int[LampColumns];
                int used = 0;
                for (int i = 0; i < lamps.Count; i++)
                    widths[i % LampColumns] = Math.Max(widths[i % LampColumns], lamps[i].PreferredWidth);
                foreach (int width in widths)
                    used += width;

                int spare = (int)Math.Floor((panel.ClientSize.Width - panel.Padding.Horizontal - used) / (double)LampColumns);
                for (int i = 0; i < lamps.Count; i++)
                {
                    int width = widths[i % LampColumns] + spare;
                    if (width > 0 && lamps[i].Width != width)
                        lamps[i].Width = width;
                }
            };
        }

        private static void AddLed(FlowLayoutPanel panel, ToolTip tips, LedControl led, string tip)
        {
            led.Margin = new Padding(0, 0, 0, 2);
            tips.SetToolTip(led, tip);
            panel.Controls.Add(led);
        }

        // demod_status: 2 = DVB-S2 locked, 3 = DVB-S locked (stv0910.DEMOD_S2 / DEMOD_S).
        // dstatus / dstatus2: the DSTATUS / DSTATUS2 registers. ldi: carrier lock indicator accumulator
        // (signed), tmglock: timing lock indicator accumulator (16 bit). constellation: 16 (I, Q) samples
        // or null. lock_time_ms: software-measured time to lock, -1 = not locked yet. cn_needed_db: C/N the
        // received MODCOD needs (NaN = unknown).
        // false while the demodulator is stopped (Stop TS) or not tuned yet: the RF Power gauge shows "-" (set before Update)
        public bool RfValid { get; set; } = true;

        public void Update(byte demod_status, double rf_dbm, double mer_db, byte dstatus, byte dstatus2, sbyte ldi, ushort tmglock,
                           uint symbol_rate, byte[,] constellation, double lock_time_ms, double cn_needed_db,
                           byte ldpc_iterations, byte ldpc_max_iterations, uint viterbi_error_rate,
                           byte pdelstatus1, bool spectrum_inverted, byte bcherr, uint ldpc_errors, uint refresh_ms, ushort noise, ushort agc2, string lna_text)
        {
            bool locked = demod_status == stv0910.DEMOD_S || demod_status == stv0910.DEMOD_S2;
            long now = Environment.TickCount64;

            // constellation and gauges
            _constellation.AddSamples(constellation, constellation != null);
            if (RfValid)
                _rf_gauge.SetValue(rf_dbm, rf_dbm.ToString("F2") + " dBm");
            else
                _rf_gauge.SetValue(-110, "-");   // demodulator stopped: no level (the needle sits at the bottom of the scale)

            // Carrier Lock and SR Lock show the lock indicators while the demodulator searches, too: first the timing
            // level (SR Lock) rises, then the carrier indicator, and only then it locks and the C/N is valid
            double carrier_percent = CarrierLockPercent(ldi);
            double timing_level = TimingLockLevel(tmglock);
            _carrier_gauge.SetValue(carrier_percent, carrier_percent.ToString("N0") + " %");
            _sr_gauge.SetValue(timing_level, timing_level.ToString("N1"));

            if (locked)
            {
                _mer_gauge.SetValue(mer_db, mer_db.ToString("N1") + " dB");
                if (!double.IsNaN(cn_needed_db))
                    _last_cn_needed_db = cn_needed_db; // kept while a dummy frame (MODCOD 0) is reported in between
                _mer_gauge.SetBand(-5, _last_cn_needed_db, Color.Orange); // scale below the C/N the current MODCOD needs
            }
            else
            {
                _mer_gauge.SetValue(-5, "-");
                _last_cn_needed_db = double.NaN;
                _mer_gauge.SetBand(double.NaN, double.NaN, Color.Orange);
            }


            SetText(_lock_time_label, "Lock Time:  " + LockTimeText(lock_time_ms));
            if (demod_status == stv0910.DEMOD_S2)
                ReceiverHistory.Shared.SetLdpc(HistoryTuner, ldpc_iterations, ldpc_errors);
            SetText(_refresh_label, "Refresh Time:  " + refresh_ms + " ms");

            // VERROR: error rate seen by the Viterbi decoder, DVB-S (not S2) only. viterbi_error_rate is in 1/100 %.
            SetText(_verror_label, demod_status == stv0910.DEMOD_S
                ? "VERROR (Viterbi):  " + (viterbi_error_rate / 100.0).ToString("N2") + " %"
                : "VERROR (Viterbi):  -   (DVB-S only)");

            SetText(_agc_label, "AGC2  " + agc2);
            SetText(_lna_label, "LNA  " + lna_text);

            // DSTATUS: green = set / good
            _car_lock_led.Set((dstatus & 0x80) != 0 ? Color.LimeGreen : LedControl.OffColor);

            int timing_quality = (dstatus >> 5) & 0x03; // 00 not locked, 01 locking, 1x locked
            _tmg_quality_led.Set(timing_quality >= 2 ? Color.LimeGreen : timing_quality == 1 ? Color.Orange : LedControl.OffColor,
                                 "TMGLOCK_QUALITY: " + (timing_quality >= 2 ? "locked" : timing_quality == 1 ? "locking" : "not locked"));

            _lock_definitif_led.Set((dstatus & 0x08) != 0 ? Color.LimeGreen : LedControl.OffColor);
            _ovadc_led.Set((dstatus & 0x01) != 0 ? Color.Red : LedControl.OffColor);

            // DSTATUS2: DEMOD_DELOCK stays set until a write (NimThread writes it at every new lock, orange = "lock lost since the last lock"), the
            // failure bits 3..0 are cleared by every read, so a hit is held visible for a moment
            _delock_led.Set((dstatus2 & 0x80) != 0 ? Color.Orange : LedControl.OffColor);
            SetFault(0, _cfr_led, (dstatus2 & 0x02) != 0, now);
            SetFault(1, _gamma_led, (dstatus2 & 0x01) != 0, now);

            // PDELSTATUS1: BCH_ERROR_FLAG is cleared by the read, so a hit is held visible for a moment
            _pkt_lock_led.Set((pdelstatus1 & 0x02) != 0 ? Color.LimeGreen : LedControl.OffColor);
            _first_lock_led.Set((pdelstatus1 & 0x01) != 0 ? Color.LimeGreen : LedControl.OffColor);
            SetFault(2, _bch_flag_led, locked && (pdelstatus1 & 0x08) != 0, now);
            _specinv_led.Set(locked && spectrum_inverted ? Color.DodgerBlue : LedControl.OffColor);
            SetText(_bch_label, locked
                ? "BCHERR:  counter " + (bcherr & 0x0F) + ",  ERRORFLAG " + ((bcherr >> 4) & 1) + "   (chip-wide)"
                : "BCHERR:  -");

            LogRawValues(demod_status, dstatus, dstatus2, ldi, tmglock, symbol_rate, now);
        }

        // The update of the variant without chip registers (Longmynd): only what its status provides.
        // dvbs2 / dvbs: the lock; rf_valid false = no level; constellation: the (I, Q) points or null; lock_time_ms: -1 = not locked
        // yet; viterbi_error_rate in 1/100 % (DVB-S only); bch_text: the BCH line.
        public void UpdateBasic(bool dvbs2, bool dvbs, double rf_dbm, bool rf_valid, double mer_db, double cn_needed_db, byte[,] constellation,
                                double lock_time_ms, uint viterbi_error_rate, uint ldpc_errors, string bch_text, ushort agc2, string lna_text,
                                string rf_text = null, int ldpc_iterations = -1, double carrier_snr = double.NaN, string verror_text = null)
        {
            bool locked = dvbs2 || dvbs;

            _constellation.AddSamples(constellation, constellation != null && locked);
            if (rf_valid)
                _rf_gauge.SetValue(rf_dbm, rf_text ?? rf_dbm.ToString("F2") + " dBm");
            else
                _rf_gauge.SetValue(-110, "-");

            if (locked && !double.IsNaN(carrier_snr))
                _snr_gauge.SetValue(carrier_snr, carrier_snr.ToString("N1") + " dB");
            else
                _snr_gauge.SetValue(0, "-");

            double margin = locked ? mer_db - (double.IsNaN(cn_needed_db) ? _last_cn_needed_db : cn_needed_db) : double.NaN;
            if (!double.IsNaN(margin))
                _margin_gauge.SetValue(margin, margin.ToString("N1") + " dB");
            else
                _margin_gauge.SetValue(-5, "-");
            _margin_gauge.SetBand(-5, 0, Color.Orange);

            if (locked)
            {
                _mer_gauge.SetValue(mer_db, mer_db.ToString("N1") + " dB");
                if (!double.IsNaN(cn_needed_db))
                    _last_cn_needed_db = cn_needed_db;
                _mer_gauge.SetBand(-5, _last_cn_needed_db, Color.Orange);
            }
            else
            {
                _mer_gauge.SetValue(-5, "-");
                _last_cn_needed_db = double.NaN;
                _mer_gauge.SetBand(double.NaN, double.NaN, Color.Orange);
            }

            SetText(_lock_time_label, "Lock Time:  " + LockTimeText(lock_time_ms));
            if (dvbs2)
                ReceiverHistory.Shared.SetLdpc(HistoryTuner, ldpc_iterations >= 0 ? ldpc_iterations : double.NaN, ldpc_errors);
            SetText(_verror_label, verror_text ?? (dvbs
                ? "VERROR (Viterbi):  " + (viterbi_error_rate / 100.0).ToString("N2") + " %"
                : "VERROR (Viterbi):  -   (DVB-S only)"));
            SetText(_agc_label, agc2 == ushort.MaxValue ? "" : "AGC2  " + agc2);
            SetText(_lna_label, agc2 == ushort.MaxValue ? "" : "LNA  " + lna_text);
            SetText(_bch_label, locked ? bch_text : "BCH:  -");
        }

        private void SetFault(int index, LedControl led, bool set, long now)
        {
            if (set)
                _fault_until[index] = now + FaultHoldMs;

            led.Set(now < _fault_until[index] ? Color.Red : LedControl.OffColor);
        }

        private static void SetText(Control control, string text)
        {
            if (control.Text == text || !control.IsHandleCreated || control.IsDisposed)
                return;

            try
            {
                control.BeginInvoke((MethodInvoker)(() => control.Text = text));
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException)
            {
            }
        }

        // ms below one second, otherwise seconds. Software-measured, so the resolution is the poll interval.
        private static string LockTimeText(double lock_time_ms)
        {
            if (lock_time_ms < 0)
                return "-";

            return lock_time_ms < 1000 ? Math.Round(lock_time_ms).ToString("N0") + " ms" : (lock_time_ms / 1000.0).ToString("N2") + " s";
        }

        // PROVISIONAL - MiniTioune's own conversion is unknown. LDI is a signed 8 bit accumulator that
        // is "maximised when locked" (datasheet 5.10; lock above LDT = -48, lost below LDT2 = -72), so
        // -128..+127 is mapped to 0..100 %. To be calibrated against MiniTioune on the same signal.
        private static double CarrierLockPercent(sbyte ldi)
        {
            return Math.Max(0, Math.Min(100, (ldi + 128) * 100.0 / 255.0));
        }

        // TMGLOCK is the signed 16 bit timing lock indicator accumulator. The demodulator compares its high byte
        // (TMGLOCK_LEVEL[15:8], signed) with TMGTHRISE (0x1E, lock) and TMGTHFALL (0x08, lock lost) to get the 2 bit
        // TMGLOCK_QUALITY of DSTATUS. Measured at lock: 0x1C00..0x20DB = 28..32; unlocked it is negative or small.
        // The gauge shows the level in units of that high byte, with fractions.
        private static double TimingLockLevel(ushort tmglock)
        {
            return unchecked((short)tmglock) / 256.0;
        }

        // Raw values every 2 s at debug level (--debuglevel 1) so the conversions above can be
        // calibrated against MiniTioune by comparing its gauges with these numbers.
        private void LogRawValues(byte demod_status, byte dstatus, byte dstatus2, sbyte ldi, ushort tmglock, uint symbol_rate, long now)
        {
            if (now - _last_raw_log < RawLogIntervalMs)
                return;

            _last_raw_log = now;
            Log.Debug("Expert " + _title + ": demod_status=" + demod_status + ", DSTATUS=0x" + dstatus.ToString("X2") +
                      ", DSTATUS2=0x" + dstatus2.ToString("X2") + ", LDI=" + ldi + " (0x" + ((byte)ldi).ToString("X2") +
                      "), TMGLOCK=" + tmglock + " (0x" + tmglock.ToString("X4") + "), SR=" + symbol_rate);
        }
    }
}
