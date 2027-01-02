using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using opentuner.Transport;
using opentuner.Utilities;

namespace opentuner.MediaSources.Minitiouner
{
    // One tuner's group on the "TS Info" tab (issue #61), top to bottom: service and provider, TS bit rate over time
    // (with the expected and the chip's bit rate), Payload Diagram (pie), TS statistics and the TS error flags. The numbers
    // come from the TSAnalyzer / TSHealth of the tuner's TS parser, once per second. Below the service: LipSync (#480).
    public class TsInfoTunerView
    {
        private const int PacketBits = TSParserThread.TS_PACKET_SIZE * 8;

        private readonly CustomGroupBox _group;
        private readonly Func<TSParserThread> _get_parser;
        private readonly Timer _timer = new Timer();

        private readonly FlowLayoutPanel _service_row = new FlowLayoutPanel();
        private const string ErrorHelp = "TS errors of the last 10 s. CC = TS packets lost (ACC = of these in the audio), TEI = packet flagged uncorrectable, SYNC = TS sync lost, BUF = a consumer was too slow, ENC = scrambled. " +
                                         "Audio: AN = no audio, AL = audio late, AD = audio drift, AG = audio gaps, AP = audio PTS jumps";
        private readonly ToolTip _error_tips = new ToolTip { AutoPopDelay = 32000 };
        private string _last_fault = "";
        private string _error_explanation = "";
        private readonly Label _service_value = new Label();    // the callsign, bold
        private readonly Label _provider_value = new Label();
        private readonly BitrateChartControl _chart = new BitrateChartControl();
        // what the chart shows: the whole TS, only the video or only the audio packets (#340)
        private readonly RadioButton _show_common = new RadioButton { Text = "Common", Checked = true };
        private readonly RadioButton _show_video = new RadioButton { Text = "Video" };
        private readonly RadioButton _show_audio = new RadioButton { Text = "Audio" };
        private readonly Label _scale_label = new Label();
        private readonly Label _bitrate_label = new Label();
        private readonly Label _expected_label = new Label();
        private readonly PayloadPieControl _pie = new PayloadPieControl();
        private readonly AlignedValueLabel _null_label = new AlignedValueLabel();
        private readonly AlignedValueLabel _video_label = new AlignedValueLabel();
        private readonly AlignedValueLabel _audio_label = new AlignedValueLabel();
        private readonly AlignedValueLabel _overhead_label = new AlignedValueLabel();
        private readonly AlignedValueLabel _received_label = new AlignedValueLabel();
        private readonly AlignedValueLabel _chip_label = new AlignedValueLabel();
        private readonly AlignedValueLabel _error_label = new AlignedValueLabel();

        private readonly Label _lipsync_value = new Label();
        private LipSyncMeter _lipsync;
        private TSParserThread _lipsync_parser;
        private const string LipSyncHelp = "Offset between sound and picture, measured with the test video LipSync_Testsignal.mp4 of OpenTransmitter: " +
                                           "median of the last 10 flash / beep pairs.\n" +
                                           "Played through the same path as your live picture and sound (e.g. as a video in OBS), it is what to change " +
                                           "Audio Delay by: sound late = lower it, sound early = raise it.\n" +
                                           "The stream is decoded for it only while this section is open and in view.";

        private string _service_name = "";
        private string _service_provider = "";
        private volatile float _expected_kbps = float.NaN;
        private volatile float _chip_kbps = float.NaN;

        internal Control Box => _group;

        public void SetHighlight(Color color)
        {
            _group.HighlightColor = color;
        }

        // get_parser: the TS parser of this tuner, null as long as there is none (the tab is built before the TS threads start)
        public TsInfoTunerView(string title, Control parent, Func<TSParserThread> get_parser)
        {
            _get_parser = get_parser;

            _group = new CustomGroupBox();
            _group.Dock = DockStyle.Top;
            _group.Height = 700; // starting value, FitHeight() sets it from the content
            _group.Text = title;
            _group.Font = new Font("Segoe UI Semibold", 10F, FontStyle.Regular, GraphicsUnit.Point, (byte)0);
            _group.Padding = new Padding(8, 7, 8, 8);

            var tips = _error_tips;
            tips.ShowAlways = true;

            // Docking is evaluated last-added first, so the controls are added bottom to top.
            ConfigureValueLabel(_error_label, DockStyle.Top, "TS err:  -");
            tips.SetToolTip(_error_label, ErrorHelp);
            _group.Controls.Add(_error_label);

            _group.Controls.Add(TitleLabel("TS err"));

            var stat = new TableLayoutPanel();
            stat.Dock = DockStyle.Top;
            stat.RowCount = 3;
            stat.ColumnCount = 2;
            stat.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            stat.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            for (int row = 0; row < 3; row++)
                stat.RowStyles.Add(new RowStyle(SizeType.Absolute, 24f));
            stat.Height = 3 * 24 + 4;
            foreach (var label in new[] { _null_label, _overhead_label, _video_label, _audio_label, _received_label, _chip_label })
                ConfigureValueLabel(label, DockStyle.Fill, "");
            _null_label.Text = "Null Packets:  -";
            _overhead_label.Text = "Overhead:  -";
            _video_label.Text = "Video:  -";
            _audio_label.Text = "Audio:  -";
            _received_label.Text = "data rcvd:  -";
            _chip_label.Text = "chip TS bitrate:  -";

            // the values of a column start at the same place: "Null Packets:" sets it for the left column, "chip TS bitrate:" for the right
            foreach (var label in new[] { _error_label, _null_label, _video_label, _received_label })
                label.AlignTo("Null Packets:", "Video:", "data rcvd:");   // (TS err: stands in its own row, its value is in the left column too)
            foreach (var label in new[] { _overhead_label, _audio_label, _chip_label })
                label.AlignTo("Overhead:", "Audio:", "chip TS bitrate:");
            tips.SetToolTip(_received_label, "TS bit rate counted from the received packets of the last 10 s (including null packets)");
            tips.SetToolTip(_chip_label, "TSBITRATE register of the demodulator: bit rate of the stream leaving the packet delineator");
            stat.Controls.Add(_null_label, 0, 0);
            stat.Controls.Add(_overhead_label, 1, 0);
            stat.Controls.Add(_video_label, 0, 1);
            stat.Controls.Add(_audio_label, 1, 1);
            stat.Controls.Add(_received_label, 0, 2);
            stat.Controls.Add(_chip_label, 1, 2);
            _group.Controls.Add(stat);

            var stat_header = new Panel();
            stat_header.Dock = DockStyle.Top;
            stat_header.Height = 28;
            var reset_stat = new FlexButton { Text = "reset %", Width = 80, Height = 24, Dock = DockStyle.Right };
            reset_stat.Click += (s, e) => { _get_parser()?.Analyzer.ResetStats(); reset_stat.Flash(); };
            tips.SetToolTip(reset_stat, "Payload Diagram and statistics show the last 10 s; this starts them again from zero");
            stat_header.Controls.Add(reset_stat);
            var stat_title = TitleLabel("TS stat");
            stat_title.Dock = DockStyle.Fill;
            stat_header.Controls.Add(stat_title);
            stat_title.BringToFront();
            _group.Controls.Add(stat_header);

            _pie.Dock = DockStyle.Top;
            _group.Controls.Add(_pie);

            var values = new TableLayoutPanel();
            values.Dock = DockStyle.Top;
            values.Height = 26;
            values.RowCount = 1;
            values.ColumnCount = 2;
            values.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            values.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            values.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            ConfigureValueLabel(_bitrate_label, DockStyle.Fill, "TS bitrate:  -");
            ConfigureValueLabel(_expected_label, DockStyle.Fill, "Bitrate expected:  -");
            tips.SetToolTip(_bitrate_label, "Bit rate of the received TS (all packets including null packets), average of the last 3 s");
            tips.SetToolTip(_expected_label, "The bit rate the signal can carry at most, from symbol rate, modulation, code rate, frame size and pilots (DVB-S2: Rs * (Kbch - 80) / symbols per frame, DVB-S: Rs * 2 * rate * 188/204)");
            values.Controls.Add(_bitrate_label, 0, 0);
            values.Controls.Add(_expected_label, 1, 0);
            _group.Controls.Add(values);

            _scale_label.Dock = DockStyle.Top;
            _scale_label.Height = 18;
            _scale_label.Font = new Font("Segoe UI Semibold", 8f);
            _scale_label.Text = "";
            _scale_label.TextAlign = ContentAlignment.MiddleLeft;
            _group.Controls.Add(_scale_label);

            _chart.Dock = DockStyle.Top;
            _group.Controls.Add(_chart);

            var show_row = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 26, WrapContents = false };
            foreach (var choice in new[] { _show_common, _show_video, _show_audio })
            {
                choice.AutoSize = true;
                choice.Margin = new Padding(0, 1, 16, 0);
                choice.CheckedChanged += (s, e) => { if (((RadioButton)s).Checked) UpdateView(); };
                show_row.Controls.Add(choice);
            }
            tips.SetToolTip(_show_common, "All packets of the TS, with the bit rate the signal can carry (dashed)");
            tips.SetToolTip(_show_video, "Only the video packets");
            tips.SetToolTip(_show_audio, "Only the audio packets");
            _group.Controls.Add(show_row);

            var bitrate_header = new Panel();
            bitrate_header.Dock = DockStyle.Top;
            bitrate_header.Height = 28;
            var reset_ts = new FlexButton { Text = "reset TS", Width = 80, Height = 24, Dock = DockStyle.Right };
            reset_ts.Click += (s, e) => { _get_parser()?.Analyzer.ResetHistory(); UpdateView(); reset_ts.Flash(); };
            tips.SetToolTip(reset_ts, "Clears the bit rate chart");
            bitrate_header.Controls.Add(reset_ts);
            var bitrate_title = TitleLabel("TS bitrate [kbit/s], last " + TSAnalyzer.HistorySeconds + " s");
            bitrate_title.Dock = DockStyle.Fill;
            bitrate_header.Controls.Add(bitrate_title);
            bitrate_title.BringToFront();
            _group.Controls.Add(bitrate_header);
            MakeFoldable(title + ": TS bitrate chart", bitrate_title, new Control[] { show_row, _chart, _scale_label }, reset_ts);

            ConfigureValueLabel(_lipsync_value, DockStyle.Top, "-");
            tips.SetToolTip(_lipsync_value, LipSyncHelp);
            _group.Controls.Add(_lipsync_value);
            var lipsync_title = TitleLabel("LipSync");
            _group.Controls.Add(lipsync_title);
            MakeFoldable(title + ": LipSync", lipsync_title, new Control[] { _lipsync_value }, null);

            _service_row.Dock = DockStyle.Top;
            _service_row.Height = 26;
            _service_row.WrapContents = false;
            _service_row.Padding = new Padding(0, 3, 0, 0);
            Label service_caption = ServiceLabel("Service:", FontStyle.Regular);
            Label provider_caption = ServiceLabel("Provider:", FontStyle.Regular);
            provider_caption.Margin = new Padding(16, 0, 3, 0);
            _service_row.Controls.Add(service_caption);
            _service_row.Controls.Add(ServiceLabel("", FontStyle.Regular, _service_value, bold: true));
            _service_row.Controls.Add(provider_caption);
            _service_row.Controls.Add(ServiceLabel("", FontStyle.Regular, _provider_value));
            _service_value.Text = "-";
            _provider_value.Text = "-";
            _group.Controls.Add(_service_row);

            _group.SizeChanged += (s, e) => FitHeight();
            parent.Controls.Add(_group);
            _group.BringToFront(); // stacks the groups top to bottom in creation order
            FitHeight();

            _timer.Interval = 1000;
            _timer.Tick += (s, e) => { if (_group.Visible) UpdateView(); UpdateLipSync(); };
            _timer.Start();
            _group.Disposed += (s, e) => { _timer.Dispose(); StopLipSync(); };
        }

        // label of the service row: autosized, so the callsign (bold) and the provider follow each other
        private Label ServiceLabel(string text, FontStyle style, Label label = null, bool bold = false)
        {
            label = label ?? new Label();
            label.AutoSize = true;
            label.Margin = new Padding(0, 0, 3, 0);
            label.Font = new Font("Segoe UI Semibold", 9f, bold ? FontStyle.Bold : style);
            label.Text = text;
            return label;
        }

        private Label TitleLabel(string text)
        {
            var label = new Label();
            label.Dock = DockStyle.Top;
            label.Height = 24;
            label.Text = text;
            label.Font = new Font(_group.Font, FontStyle.Bold);
            label.TextAlign = ContentAlignment.BottomLeft;
            return label;
        }

        // Dock Fill for the labels inside a table, Top for the ones that stand on their own
        private static void ConfigureValueLabel(Label label, DockStyle dock, string text)
        {
            label.Dock = dock;
            if (dock == DockStyle.Top)
                label.Height = 26;
            label.Margin = new Padding(0);
            label.Font = new Font("Segoe UI Semibold", 9f);
            label.Text = text;
            label.TextAlign = ContentAlignment.MiddleLeft;
        }

        private readonly System.Collections.Generic.HashSet<Control> _folded = new System.Collections.Generic.HashSet<Control>();

        // The header gets an arrow and folds what belongs to it away, as on the Expert tab (#414). Open is the normal state,
        // so the saved list (the one of the Expert tab) has the closed ones.
        private void MakeFoldable(string key, Label header, Control[] content, Control button)
        {
            bool open = !ExpertTunerView.OpenSections.Contains(key);

            void Apply()
            {
                foreach (Control control in content)
                {
                    control.Visible = open;
                    if (open)
                        _folded.Remove(control);
                    else
                        _folded.Add(control);
                }
                if (button != null)
                    button.Visible = open;
                header.Invalidate();
                FitHeight();
            }

            // the arrow is painted, so that it keeps its colour: orange while something is folded away
            header.Padding = new Padding(18, 0, 0, 0);
            header.Paint += (s, e) => TextRenderer.DrawText(e.Graphics, open ? "\u25BC" : "\u25B6", header.Font,
                new Rectangle(0, 0, 18, header.Height), open ? Color.White : Color.Orange, TextFormatFlags.Left | TextFormatFlags.Bottom);
            header.Cursor = Cursors.Hand;
            header.Click += (s, e) =>
            {
                open = !open;
                ExpertTunerView.OpenSections.Remove(key);
                if (!open)
                    ExpertTunerView.OpenSections.Add(key);
                Apply();
            };
            Apply();
        }

        // the meter runs only while its line can be seen; it starts anew after a retune or when it found nothing for a while
        private void UpdateLipSync()
        {
            TSParserThread parser = _get_parser();
            if (parser == null || !_group.Visible || _folded.Contains(_lipsync_value))
            {
                StopLipSync();
                return;
            }

            long now = Environment.TickCount64;
            if (_lipsync != null && (parser != _lipsync_parser || now - Math.Max(_lipsync.Created, _lipsync.LastPairMs) > (_lipsync.Finished ? 5000 : 30000)))
                StopLipSync();
            if (_lipsync == null)
            {
                _lipsync_parser = parser;
                _lipsync = new LipSyncMeter(parser.Analyzer.LogName);
                parser.LipSync = _lipsync;
            }

            double[] offsets = _lipsync.Offsets();
            if (offsets.Length == 0)
            {
                _lipsync_value.Text = "no test signal";
                return;
            }

            int median = (int)Math.Round(offsets[offsets.Length / 2]);
            string text = median == 0 ? "sound and picture together" : "sound " + Math.Abs(median) + " ms " + (median > 0 ? "late" : "early");
            _lipsync_value.Text = text + "   (" + offsets[0].ToString("+0;-0;0") + " ... " + offsets[offsets.Length - 1].ToString("+0;-0;0") +
                                  " ms, " + offsets.Length + (offsets.Length == 1 ? " pair)" : " pairs)");
        }

        private void StopLipSync()
        {
            if (_lipsync == null)
                return;
            if (_lipsync_parser.LipSync == _lipsync)
                _lipsync_parser.LipSync = null;
            _lipsync.Dispose();
            _lipsync = null;
            _lipsync_value.Text = "-";
        }

        private void FitHeight()
        {
            int height = _group.Padding.Vertical + 24;
            foreach (Control child in _group.Controls)
            {
                if (child.Dock == DockStyle.Top && !_folded.Contains(child))     // not Visible: false while the tab is hidden
                    height += child.Height;
            }

            if (_group.Height != height)
                _group.Height = height;
        }

        // From the SDT callback (any thread).
        public void SetService(string name, string provider)
        {
            _service_name = name ?? "";
            _service_provider = provider ?? "";
        }

        // Called with every status of the tuner: expected_kbps (NaN = unknown) and the chip's bit rate in kbit/s (NaN = not locked).
        public void SetSignal(double expected_kbps, double chip_kbps)
        {
            _expected_kbps = (float)expected_kbps;
            _chip_kbps = (float)chip_kbps;
        }

        // AVM (#556): the TS is OR's own conversion, so the chart shows the radio link instead: link_kbps = what it can carry,
        // rates = what was received in each of the last n seconds. rates = null: back to the TS.
        private volatile Func<int, double[]> _link_rates;
        private volatile float _link_kbps = float.NaN;

        public void SetLink(double link_kbps, Func<int, double[]> rates)
        {
            _link_kbps = (float)link_kbps;
            _link_rates = rates;
        }

        private static string Kbps(double kbps)
        {
            return double.IsNaN(kbps) ? "-" : kbps.ToString("N3") + " kb/s";
        }

        // Name and type of a PID: the fixed DVB PIDs, the PMT PIDs of the PAT and the streams of the PMTs.
        private static void DescribePid(TSPidInfo pid, out string name, out string type)
        {
            switch (pid.Pid)
            {
                case 0x0000: name = "PAT"; type = ""; return;
                case 0x0001: name = "CAT"; type = ""; return;
                case 0x0002: name = "TSDT"; type = ""; return;
                case 0x0010: name = "NIT"; type = ""; return;
                case 0x0011: name = "SDT/BAT"; type = ""; return;
                case 0x0012: name = "EIT"; type = ""; return;
                case 0x0013: name = "RST"; type = ""; return;
                case 0x0014: name = "TDT/TOT"; type = ""; return;
                case 0x1FFF: name = "Null Packets"; type = "(stuffing)"; return;
            }

            if (pid.IsPmt)
            {
                name = "PMT";
                type = "";
                return;
            }

            if (pid.IsPcr && pid.StreamType == -1)
            {
                name = "PCR";
                type = "(clock reference only)";
                return;
            }

            switch (pid.StreamType)
            {
                case 0x01: name = "Video"; type = "MPEG-1"; return;
                case 0x02: name = "Video"; type = "MPEG-2"; return;
                case 0x10: name = "Video"; type = "MPEG-4"; return;
                case 0x1B: name = "Video"; type = "H.264"; return;
                case 0x24: name = "Video"; type = "H.265"; return;
                case 0x33: name = "Video"; type = "H.266"; return;
                case TSAnalyzer.StreamTypeAv1: name = "Video"; type = "AV1"; return;
                case TSAnalyzer.StreamTypeAv1NoDescriptor: name = "Video"; type = "AV1 (no AV01 descriptor)"; return;
                case 0x03: name = "Audio"; type = "MPEG-1"; return;
                case 0x04: name = "Audio"; type = "MPEG-2"; return;
                case 0x0F: name = "Audio"; type = "AAC"; return;
                case 0x11: name = "Audio"; type = "AAC LATM"; return;
                case 0x81: name = "Audio"; type = "AC-3"; return;
                case 0x87: name = "Audio"; type = "E-AC-3"; return;
                case 0x82: name = "Audio"; type = "DTS"; return;
                case TSAnalyzer.StreamTypeOpus: name = "Audio"; type = "Opus"; return;
                case 0x06: name = "Data"; type = "private data"; return;
                case -1: name = "Unknown"; type = "(not in a PMT)"; return;
                default: name = "Data"; type = "type 0x" + pid.StreamType.ToString("X2"); return;
            }
        }

        // "256" for one PID, "3 PIDs" for several, "" for none
        private static string PidText(List<TSPidInfo> pids)
        {
            return pids.Count == 0 ? "" : pids.Count == 1 ? pids[0].Pid.ToString() : pids.Count + " PIDs";
        }

        // Hover text of a legend row: one line per PID with its number, name, type and the decoded content of its table.
        private static string PidTip(List<TSPidInfo> pids)
        {
            const int MaxLines = 12;
            var text = new System.Text.StringBuilder();

            for (int i = 0; i < pids.Count; i++)
            {
                if (i == MaxLines)
                {
                    text.Append("... " + (pids.Count - MaxLines) + " more");
                    break;
                }

                DescribePid(pids[i], out string name, out string type);
                if (i > 0)
                    text.Append('\n');

                text.Append(pids[i].Pid.ToString().PadLeft(4) + " (0x" + pids[i].Pid.ToString("X4") + ")  " + name + (type == "" ? "" : " " + type));
                if (!string.IsNullOrEmpty(pids[i].Info))
                    text.Append(": " + pids[i].Info);
            }

            return text.ToString();
        }

        // Fills the Payload Diagram: packets of the Overhead per part (PAT, PMT, ...), the PIDs shown in the legend and the
        // hover text of its rows.
        private void UpdatePie(TSAnalysis analysis)
        {
            string[] names = PayloadPieControl.OverheadNames;
            var parts = new double[names.Length];
            var overhead_pids = new List<TSPidInfo>[names.Length];
            var category_pids = new List<TSPidInfo>[3];   // video, audio, null packets (the Overhead has none of its own)
            for (int i = 0; i < overhead_pids.Length; i++) overhead_pids[i] = new List<TSPidInfo>();
            for (int i = 0; i < category_pids.Length; i++) category_pids[i] = new List<TSPidInfo>();

            // the PIDs are sorted by PID, so the list of a part is too
            foreach (TSPidInfo pid in analysis.Pids ?? new TSPidInfo[0])
            {
                if (pid.Category >= 1 && pid.Category <= 3)
                {
                    category_pids[pid.Category - 1].Add(pid);
                    continue;
                }

                DescribePid(pid, out string name, out _);
                int index = Array.IndexOf(names, name);
                if (index < 0)
                    index = names.Length - 1;

                parts[index] += pid.Packets;
                overhead_pids[index].Add(pid);
            }

            var value_pids = new[] { PidText(category_pids[0]), PidText(category_pids[1]), PidText(category_pids[2]), "" };
            var value_tips = new[]
            {
                PidTip(category_pids[0]), PidTip(category_pids[1]), PidTip(category_pids[2]),
                "Everything that is neither video, audio nor a null packet:\nthe tables (PAT, PMT, SDT, ...), the PCR and other PIDs, see the second pie chart",
            };

            _pie.SetData(_service_name, analysis.Video, analysis.Audio, analysis.Null, analysis.Overhead, parts,
                         value_pids, overhead_pids.Select(PidText).ToArray(), value_tips, overhead_pids.Select(PidTip).ToArray());
        }

        private void UpdateView()
        {
            TSParserThread parser = _get_parser();
            if (parser == null)
                return;

            TSAnalysis analysis = parser.Analyzer.Get();

            // bit rate per second; the seconds before the first packet have no value (not 0)
            uint[] packets = analysis.PacketsPerSecond;
            uint[] shown = _show_video.Checked ? analysis.VideoPerSecond : _show_audio.Checked ? analysis.AudioPerSecond : packets;
            var chart_kbps = new double[packets.Length];
            var kbps = new double[packets.Length];
            bool started = false;
            for (int i = 0; i < packets.Length; i++)
            {
                started |= packets[i] > 0;
                kbps[i] = started ? packets[i] * (double)PacketBits / 1000.0 : double.NaN;
                chart_kbps[i] = started ? shown[i] * (double)PacketBits / 1000.0 : double.NaN;
            }

            // no TS packet in the last 3 complete seconds: the station is gone, service, provider and the statistics are cleared
            bool no_ts = true;
            for (int i = Math.Max(0, packets.Length - 3); i < packets.Length; i++)
                no_ts &= packets[i] == 0;

            if (no_ts)
            {
                _service_name = "";
                _service_provider = "";
                analysis.Video = analysis.Audio = analysis.Null = analysis.Overhead = 0;
                analysis.Pids = new TSPidInfo[0];
            }

            double expected = _expected_kbps;
            double line = _show_common.Checked ? expected : double.NaN;   // the capacity is that of the whole TS
            Color color = _show_video.Checked ? Color.DeepSkyBlue : _show_audio.Checked ? Color.FromArgb(240, 150, 60) : Color.Yellow;
            Func<int, double[]> link_rates = _link_rates;
            if (link_rates != null)
            {
                kbps = chart_kbps = link_rates(packets.Length);
                line = expected = _link_kbps;
                color = Color.Yellow;
            }
            _chart.SetData(chart_kbps, line, color);
            _scale_label.Text = "scale " + _chart.ScaleMin.ToString("0") + " ... " + _chart.ScaleMax.ToString("0") + " kb/s,  " + _chart.ScaleStep.ToString("0") + " / div" +
                                (double.IsNaN(line) ? "" : link_rates != null ? "   (AVM link, dashed: net rate)" : "   (dashed: expected)");

            // average of the last 3 complete seconds
            double sum = 0;
            int n = 0;
            // (AVM's blocks come unevenly: a longer average)
            for (int i = kbps.Length - (link_rates != null ? 10 : 3); i < kbps.Length; i++)
            {
                if (i >= 0 && !double.IsNaN(kbps[i]))
                {
                    sum += kbps[i];
                    n++;
                }
            }
            _bitrate_label.Text = (link_rates != null ? "AVM bitrate:  " : "TS bitrate:  ") + Kbps(n > 0 ? sum / n : double.NaN);
            _expected_label.Text = "Bitrate expected:  " + Kbps(expected);

            _service_value.Text = _service_name == "" ? "-" : _service_name;
            _provider_value.Text = _service_provider == "" ? "-" : _service_provider;

            // sums of the last TSAnalyzer.StatWindowSeconds seconds
            long total = analysis.Total;
            double seconds = Math.Max(1, analysis.Seconds);
            UpdatePie(analysis);

            if (total > 0)
            {
                Func<long, string> text = count =>
                    (count * (double)PacketBits / seconds / 1000.0).ToString("N0") + " kb/s  " + (count * 100.0 / total).ToString("0.0") + " %";

                _null_label.Text = "Null Packets:  " + (analysis.Null * 100.0 / total).ToString("0.0") + " %";
                _overhead_label.Text = "Overhead:  " + text(analysis.Overhead);
                _video_label.Text = "Video:  " + text(analysis.Video);
                _audio_label.Text = "Audio:  " + text(analysis.Audio);
                _received_label.Text = "data rcvd:  " + Kbps(total * (double)PacketBits / seconds / 1000.0);
            }
            else
            {
                _null_label.Text = "Null Packets:  -";
                _overhead_label.Text = "Overhead:  -";
                _video_label.Text = "Video:  -";
                _audio_label.Text = "Audio:  -";
                _received_label.Text = "data rcvd:  -";
            }

            _chip_label.Text = "chip TS bitrate:  " + Kbps(_chip_kbps);

            TSHealthCounts counts = parser.Health.Get();
            string errors = TSHealth.Describe(counts);
            string explanation = TSHealth.Explain(counts);
            // the last fault stays readable after it is over; the text does not change while the mouse is on it
            if (explanation.Length > 0)
                _last_fault = "Last fault " + DateTime.Now.ToString("HH:mm:ss") + ":\n" + explanation;
            else
                explanation = _last_fault;
            bool reading = _error_label.ClientRectangle.Contains(_error_label.PointToClient(Control.MousePosition));
            if (explanation != _error_explanation && !reading)
            {
                _error_explanation = explanation;
                _error_tips.SetToolTip(_error_label, explanation.Length > 0 ? explanation : ErrorHelp);
            }
            _error_label.Text = "TS err:  " + (errors == "" ? "none" : errors);
        }
    }
}
