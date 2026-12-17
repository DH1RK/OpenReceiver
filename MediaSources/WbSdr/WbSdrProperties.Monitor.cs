using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Serilog;
using opentuner.ExtraFeatures.Curves;
using opentuner.Utilities;

namespace opentuner.MediaSources.WbSdr
{
    // The "Monitor" tab (#398): the SDR (of a PlutoSDR with the Tezuka firmware also what it says about itself over MQTT) and
    // the load of this PC with its graphics cards, with curves over the last five minutes. The "Properties" keep one line of the SDR.
    // Every group folds away (click on its title, kept in the settings); what is closed is not fetched either.
    public partial class WbSdrSource
    {
        private const int CurveSeconds = 5 * 60;
        private const int BoxIntervalMs = 5000;
        private const double GigaByte = 1024.0 * 1024 * 1024;

        private Panel _monitor_panel;
        private DynamicPropertyGroup _monitor_sdr, _monitor_load, _monitor_clock, _monitor_stream, _monitor_pc, _monitor_gpu;
        private CurveHistory _box_curves, _pc_curve, _gpu_curve;
        private readonly HashSet<DynamicPropertyGroup> _closed = new HashSet<DynamicPropertyGroup>();
        private SdrTelemetry _telemetry;
        private SdrBoxInfo _box;                        // model, firmware and temperatures over libiio
        private int _box_reading;                       // 1 while a background read runs
        private long _box_next;
        private volatile SdrBoxInfo.Values _box_values;
        private PcLoad _pc;
        private int _pc_reading;
        private volatile PcLoad.Values _pc_values;
        private long _monitor_next;
        private int _overloads, _underflows;            // seconds with one since the connect
        private readonly bool[] _locked_now = new bool[MaxTuners];
        private readonly bool[] _on_gpu = new bool[MaxTuners];

        // curves over the same five minutes at the end of a group, two side by side
        private sealed class CurveHistory
        {
            private const int BarHeight = 62;
            private readonly CurveBar[] _bars;
            private readonly CurveSample[][] _rings;

            public CurveHistory(DynamicPropertyGroup group, params CurveChart[] charts)
            {
                _bars = charts.Select(chart => new CurveBar(chart) { Height = BarHeight }).ToArray();
                _rings = charts.Select(chart => new CurveSample[CurveSeconds]).ToArray();
                var grid = new TableLayoutPanel { ColumnCount = 2, RowCount = (charts.Length + 1) / 2, Height = (charts.Length + 1) / 2 * BarHeight, Margin = Padding.Empty };
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                for (int row = 0; row < grid.RowCount; row++)
                    grid.RowStyles.Add(new RowStyle(SizeType.Absolute, BarHeight));
                for (int i = 0; i < _bars.Length; i++)
                {
                    _bars[i].Dock = DockStyle.Fill;
                    _bars[i].Margin = new Padding(1);
                    grid.Controls.Add(_bars[i], i % 2, i / 2);
                }
                group.AddControl(grid);
            }

            // once a second, also while the group is closed (with NaN): the time axis stays right
            public void Add(bool show, params double[] values)
            {
                for (int i = 0; i < _rings.Length; i++)
                {
                    CurveSample[] ring = _rings[i];
                    Array.Copy(ring, 1, ring, 0, ring.Length - 1);
                    ring[ring.Length - 1] = new CurveSample { Level = i < values.Length ? values[i] : double.NaN };
                    if (show)
                        _bars[i].SetData(ring);
                }
            }
        }

        private bool HasTelemetry => _settings.GetProfile().Id == WbSdrRadioProfile.DefaultId;     // the network Pluto

        private void BuildMonitorTab()
        {
            _monitor_panel = NewPairPanel();
            _pc = new PcLoad();
            _overloads = _underflows = 0;
            _box_next = 0;
            _closed.Clear();
            _box_curves = _gpu_curve = null;
            _monitor_load = _monitor_clock = _monitor_gpu = null;

            // docked to the top: what is added last is on top
            if (_pc.Cards.Count > 0)
            {
                _monitor_gpu = MonitorGroup("GPU", _pc.Cards.SelectMany((card, i) => new[]
                {
                    ("name" + i, "Card"), ("load" + i, "Load"), ("memory" + i, "Video memory")
                }).Concat(new[] { ("decoding", "Decoding") }).ToArray());
                _gpu_curve = new CurveHistory(_monitor_gpu, CurveChart.Value("GPU, 5 min", " %", 20, Color.DarkViolet),
                    CurveChart.Value("OpenReceiver", " %", 10, Color.MediumOrchid));
                Foldable(_monitor_gpu);
            }

            _monitor_pc = MonitorGroup("PC", ("cpu", "CPU"), ("memory", "Memory"));
            _pc_curve = new CurveHistory(_monitor_pc, CurveChart.Value("CPU, 5 min", " %", 20, Color.SteelBlue),
                CurveChart.Value("OpenReceiver", " %", 10, Color.CornflowerBlue));
            Foldable(_monitor_pc);

            _monitor_stream = MonitorGroup("Data stream", ("rate", "Sample / Data"), ("lost", "Lost / Clipped"));
            if (HasTelemetry)
            {
                _monitor_stream.AddItem("overload", "Overload RX / TX");
                _monitor_stream.AddItem("underflow", "Underflow RX / TX");
                _monitor_stream.UseCompactTitles(_tuner_properties[0]);
            }
            Foldable(_monitor_stream);

            if (HasTelemetry)
            {
                _monitor_clock = MonitorGroup("Clock reference", ("source", "Source"), ("lock", "State"), ("xo", "Oscillator"), ("gps", "GPS fix"));
                Foldable(_monitor_clock);

                // CPU and memory with the temperature of a chip in a second column
                _monitor_load = MonitorGroup("SDR load");
                _monitor_load.AddPair("cpu", "temp_rf", "CPU");
                _monitor_load.AddPair("memory", "temp_fpga", "Memory");
                _monitor_load.AddItem("uptime", "Uptime");
                _monitor_load.UseCompactTitles(_tuner_properties[0]);
                _box_curves = new CurveHistory(_monitor_load,
                    CurveChart.Value("CPU, 5 min", " %", 20, Color.SteelBlue), CurveChart.Value("Memory", " %", 10, Color.SeaGreen),
                    CurveChart.Value("AD936x temperature", " °C", 6, Color.Firebrick), CurveChart.Value("FPGA temperature", " °C", 6, Color.Chocolate));
                Foldable(_monitor_load);

                _monitor_sdr = MonitorGroup("SDR", ("state", "Telemetry"), ("model", "Device"), ("firmware", "Firmware"), ("linux", "Linux"),
                    ("host", "Host / IP"), ("lnb", "LNB Supply"));
            }
            else
                _monitor_sdr = MonitorGroup("SDR", ("model", "Device"), ("firmware", "Firmware"), ("temp", "Temperature"), ("lnb", "LNB Supply"));
            Foldable(_monitor_sdr);

            // the one line that tells whether all is well (green, orange, red): on top and not foldable
            _source_properties = new DynamicPropertyGroup("Status", _monitor_panel);
            _source_properties.setID(99);
            var sdrMenu = new ContextMenuStrip();
            AddMenuItem(sdrMenu, "SDR Live...", ShowLive);
            _source_properties.AddItem("sdr_line", "SDR Input", sdrMenu);
            _source_properties.UseCompactTitles(_tuner_properties[0]);
        }

        private DynamicPropertyGroup MonitorGroup(string title, params (string key, string name)[] items)
        {
            var group = new DynamicPropertyGroup(title, _monitor_panel);
            group.setID(100);
            foreach (var item in items)
                group.AddItem(item.key, item.name);
            group.UseCompactTitles(_tuner_properties[0]);
            return group;
        }

        // the list of the settings holds what the user folded away: a group is open at the start
        private void Foldable(DynamicPropertyGroup group)
        {
            string key = "Monitor: " + group.Box.Text;
            bool open = !Minitiouner.ExpertTunerView.OpenSections.Contains(key);
            if (!open)
                _closed.Add(group);
            group.MakeFoldable(open, now =>
            {
                Minitiouner.ExpertTunerView.OpenSections.Remove(key);
                if (now)
                    _closed.Remove(group);
                else
                {
                    Minitiouner.ExpertTunerView.OpenSections.Add(key);
                    _closed.Add(group);
                }
                _monitor_next = _box_next = 0;      // values at once
            });
        }

        private bool Open(DynamicPropertyGroup group) => group != null && !_closed.Contains(group);

        // the box is only connected while a group needs what it says
        private void ConnectTelemetry()
        {
            bool wanted = HasTelemetry && (Open(_monitor_sdr) || Open(_monitor_load) || Open(_monitor_clock) || Open(_monitor_stream));
            if (wanted && _telemetry == null)
                _telemetry = new SdrTelemetry(_settings.SdrAddress);
            else if (!wanted && _telemetry != null)
            {
                _telemetry.Dispose();
                _telemetry = null;
            }
        }

        // from the status timer: the values once a second
        private void UpdateMonitor(OtSdrNative.RadioStatus radio)
        {
            long now = Environment.TickCount64;
            if (_pc == null || now < _monitor_next)
                return;
            _monitor_next = now + 1000;
            bool show = _monitor_panel.Visible;

            ConnectTelemetry();
            ReadInBackground(now);
            UpdateSdrValues(radio, show);
            UpdatePcValues(show);
        }

        // libiio and the performance counters may take a moment: not on the UI thread
        private void ReadInBackground(long now)
        {
            PcLoad pc = _pc;
            if (!Open(_monitor_pc) && !Open(_monitor_gpu))
                _pc_values = null;
            else if (System.Threading.Interlocked.CompareExchange(ref _pc_reading, 1, 0) == 0)
            {
                System.Threading.Tasks.Task.Run(() =>
                {
                    try { _pc_values = pc.Read(); }
                    catch (Exception ex) { Log.Warning(ex, "Monitor: PC load"); }
                    finally { System.Threading.Interlocked.Exchange(ref _pc_reading, 0); }
                });
            }

            if (_monitor_panel.Visible && (Open(_monitor_sdr) || Open(_monitor_load)) && _settings.GetProfile().HasBoxInfo && now >= _box_next
                && System.Threading.Interlocked.CompareExchange(ref _box_reading, 1, 0) == 0)
            {
                _box_next = now + BoxIntervalMs;
                SdrBoxInfo reader = _box ?? (_box = new SdrBoxInfo(_settings.SdrAddress));
                System.Threading.Tasks.Task.Run(() =>
                {
                    try { _box_values = reader.Read(); }
                    catch (Exception ex) { Log.Warning(ex, "Monitor: SDR details"); }
                    finally { System.Threading.Interlocked.Exchange(ref _box_reading, 0); }
                });
            }
        }

        private void UpdateSdrValues(OtSdrNative.RadioStatus radio, bool show)
        {
            SdrTelemetry mqtt = _telemetry;
            bool live = mqtt != null && mqtt.Connected && mqtt.Value("main/cpu").Length > 0;
            Func<string, string> text = topic => live && mqtt.Value(topic).Length > 0 ? mqtt.Value(topic) : "";
            SdrBoxInfo.Values box = _box_values;

            // a Pluto tells its model and firmware itself; the other radios give their name and the tuner chip through the receiver library
            string device = OtSdrNative.Text(radio.device), detail = OtSdrNative.Text(radio.detail);
            string model = text("main/hw_model").Length > 0 ? text("main/hw_model") : box != null && box.Model.Length > 0 ? box.Model : device;
            string firmware = text("main/fw_version").Length > 0 ? text("main/fw_version") : box != null && box.Firmware.Length > 0 ? box.Firmware : detail;
            double rf = Number(text("main/temp")), fpga = Number(text("main/fpga_temp"));
            if (!live && box != null)
            {
                rf = box.RadioTemperature;
                fpga = box.FpgaTemperature;
            }

            _monitor_sdr.UpdateValue("model", model.Length > 0 ? model.Split('(')[0].Trim() : "-");
            _monitor_sdr.UpdateValue("firmware", firmware.Length > 0 ? firmware : "-");
            if (!HasTelemetry)      // without the group "SDR load" the temperatures stand here
                _monitor_sdr.UpdateValue("temp", double.IsNaN(rf) && double.IsNaN(fpga) ? "-" : "RF " + Degrees(rf) + " | FPGA " + Degrees(fpga));
            _monitor_sdr.UpdateValue("lnb", LnbSupplyText);

            _monitor_stream.UpdateValue("rate", double.IsNaN(_rate_msps) ? "-"
                : _rate_msps.ToString("0.00") + " MS/s, " + radio.sample_bits + " bit, " + (_rate_msps * 2 * radio.sample_bits).ToString("0") + " Mbit/s");
            _monitor_stream.UpdateValue("lost", radio.lost_samples.ToString("N0") + " / " + radio.clipped_samples.ToString("N0"));

            if (!HasTelemetry)
                return;

            Func<string, string> dash = topic => text(topic).Length > 0 ? text(topic) : "-";
            _monitor_sdr.UpdateValue("state", live ? "MQTT, live" : mqtt != null && mqtt.Connected ? "waiting" : "no MQTT (Tezuka firmware only)");
            _monitor_sdr.UpdateValue("linux", dash("main/linux"));
            _monitor_sdr.UpdateValue("host", dash("net/hostname") + " / " + dash("net/eth0/ip"));

            double cpu = Number(text("main/cpu")), memory = Number(text("main/mem")), uptime = Number(text("main/uptime"));
            _monitor_load.UpdateValue("cpu", Percent(cpu));
            _monitor_load.UpdateValue("memory", Percent(memory));
            _monitor_load.UpdateValue("temp_rf", "RF " + Degrees(rf));
            _monitor_load.UpdateValue("temp_fpga", "FPGA " + Degrees(fpga));
            _monitor_load.UpdateValue("uptime", double.IsNaN(uptime) ? "-" : Uptime(TimeSpan.FromSeconds(uptime)));

            string source = dash("system/clkref/source"), locked = text("system/clkref/lock");
            double frequency = Number(text("system/clkref/frequency")), xo = Number(text("system/xo_correction"));
            _monitor_clock.UpdateValue("source", source + (frequency >= 1e6 ? " (" + (frequency / 1e6).ToString("0.###") + " MHz)" : ""));
            _monitor_clock.UpdateValue("lock", locked == "1" ? "locked" : locked == "0" ? "NOT locked" : "-");
            _monitor_clock.UpdateValueTextColor("lock", locked == "1" ? Color.PaleGreen : locked == "0" ? Color.OrangeRed : Color.Empty);
            _monitor_clock.UpdateValue("xo", double.IsNaN(xo) ? "-" : xo.ToString("N0") + " Hz");
            _monitor_clock.UpdateValue("gps", dash("system/gps/fix"));

            string rx_over = text("rx/overload"), tx_over = text("tx/overload"), rx_under = text("rx/underflow"), tx_under = text("tx/underflow");
            if (rx_over == "1" || tx_over == "1")
                _overloads++;
            if (rx_under == "1" || tx_under == "1")
                _underflows++;
            _monitor_stream.UpdateValue("overload", YesNo(rx_over) + " / " + YesNo(tx_over) + (_overloads > 0 ? "  (" + _overloads + " s)" : ""));
            _monitor_stream.UpdateValueTextColor("overload", rx_over == "1" || tx_over == "1" ? Color.OrangeRed : Color.Empty);
            _monitor_stream.UpdateValue("underflow", YesNo(rx_under) + " / " + YesNo(tx_under) + (_underflows > 0 ? "  (" + _underflows + " s)" : ""));
            _monitor_stream.UpdateValueTextColor("underflow", rx_under == "1" || tx_under == "1" ? Color.OrangeRed : Color.Empty);

            if (Open(_monitor_load))
                _box_curves.Add(show, cpu, memory, rf, fpga);
            else
                _box_curves.Add(false);
        }

        private void UpdatePcValues(bool show)
        {
            PcLoad.Values pc = _pc_values;
            if (pc == null)
            {
                _pc_curve.Add(false);
                _gpu_curve?.Add(false);
                return;
            }

            _monitor_pc.UpdateValue("cpu", Percent(pc.Cpu) + ", OpenReceiver " + Percent(pc.OwnCpu) + " (" + Environment.ProcessorCount + " threads)");
            _monitor_pc.UpdateValue("memory", Giga(pc.Memory) + " of " + Giga(pc.MemoryTotal) + " GB, OpenReceiver " + Giga(pc.OwnMemory) + " GB");

            double gpu_load = double.NaN, gpu_own = double.NaN;
            for (int i = 0; i < pc.Gpus.Length && _monitor_gpu != null; i++)
            {
                PcLoad.Gpu gpu = pc.Gpus[i];
                _monitor_gpu.UpdateValue("name" + i, gpu.Name);
                _monitor_gpu.UpdateValue("load" + i, Percent(gpu.Load) + ", OpenReceiver " + Percent(gpu.OwnLoad));
                _monitor_gpu.UpdateValue("memory" + i, Giga(gpu.Memory) + " of " + Giga(gpu.MemoryTotal) + " GB, OpenReceiver " + Giga(gpu.OwnMemory) + " GB");
                if (!double.IsNaN(gpu.Load) && !(gpu.Load <= gpu_load))
                {
                    gpu_load = gpu.Load;    // the curves: the busiest card
                    gpu_own = gpu.OwnLoad;
                }
            }

            int locked = Enumerable.Range(0, Tuners).Count(c => _locked_now[c]);
            int on_gpu = Enumerable.Range(0, Tuners).Count(c => _locked_now[c] && _on_gpu[c]);
            _monitor_gpu?.UpdateValue("decoding", locked == 0 ? "-" : on_gpu + " of " + locked + " locked tuners on the GPU");

            if (Open(_monitor_pc))
                _pc_curve.Add(show, pc.Cpu, pc.OwnCpu);
            else
                _pc_curve.Add(false);
            if (Open(_monitor_gpu))
                _gpu_curve?.Add(show, gpu_load, gpu_own);
            else
                _gpu_curve?.Add(false);
        }

        private static double Number(string value)
        {
            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : double.NaN;
        }

        private static string Percent(double value) => double.IsNaN(value) ? "-" : value.ToString("0") + " %";

        private static string Giga(double bytes) => double.IsNaN(bytes) ? "-" : (bytes / GigaByte).ToString("0.0");

        private static string Degrees(double value) => double.IsNaN(value) ? "-" : value.ToString("0") + " °C";

        private static string YesNo(string flag) => flag == "1" ? "yes" : flag == "0" ? "no" : "-";

        private static string Uptime(TimeSpan time)
        {
            return (time.Days > 0 ? time.Days + " d " : "") + time.Hours + " h " + time.Minutes + " min";
        }

        private void CloseMonitor()
        {
            _telemetry?.Dispose();
            _telemetry = null;
            _box?.Dispose();
            _box = null;
            _box_values = null;
            _pc?.Dispose();
            _pc = null;
            _pc_values = null;
        }
    }
}
