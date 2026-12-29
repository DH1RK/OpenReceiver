using opentuner.MediaSources;
using opentuner.MediaSources.Longmynd;
using opentuner.MediaSources.Minitiouner;
using opentuner.MediaSources.Mixed;
using opentuner.MediaSources.WbSdr;
using opentuner.MediaSources.WinterHill;
using Serilog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace opentuner
{
    // The tuner table (#516): which inputs this instance uses. It replaces the choice of one source on the start page.
    public partial class MainForm
    {
        private List<InputRow> _inputs;                     // as they are used now; saved in the settings
        private readonly Dictionary<string, InputState> _input_states = new Dictionary<string, InputState>();
        private readonly HashSet<string> _inputs_left_out = new HashSet<string>();     // missing, "Continue without"
        private FlexButton _input_table_button;
        private ToolStripMenuItem _input_table_item;

        // the command line names one source: it is used for this start, the table stays as it is
        private bool SingleSourceGiven => _cli_overrides.Contains("defaultsource");

        private OTSource SourceOfType(string type)
        {
            switch (type)
            {
                case InputTable.Usb: return _availableSources.OfType<MinitiounerMultiSource>().First();
                case InputTable.Sdr: return _availableSources.OfType<WbSdrSource>().First();
                case InputTable.WinterHill: return _availableSources.OfType<WinterHillSource>().First();
                default: return _availableSources.OfType<LongmyndSource>().First();
            }
        }

        private static string TypeOfSource(OTSource source) =>
            source is MinitiounerMultiSource ? InputTable.Usb : source is WbSdrSource ? InputTable.Sdr
            : source is WinterHillSource ? InputTable.WinterHill : InputTable.Longmynd;

        private List<InputRow> UsedInputs => _inputs.Where(r => r.Used && !_inputs_left_out.Contains(r.Type)).ToList();

        // once, after the sources exist: the button and menu entry, and the table of the settings (made from the
        // settings of an older version if there is none)
        private void SetUpInputTable()
        {
            _input_table_button = new FlexButton { Text = "Tuner Table...", Bounds = comboAvailableSources.Bounds, Anchor = comboAvailableSources.Anchor };
            _input_table_button.Click += (s, e) => ShowInputTable(false);
            comboAvailableSources.Parent.Controls.Add(_input_table_button);

            // A new instance starts as a copy of instance 1: the radio and the network inputs are in use there, so only the
            // USB boards are preselected (Hardware Info shares them out)
            if (BoardTable.MainSettingsCopied)
            {
                _settings.inputs = null;
                _inputs = InputTable.Complete(new[] { new InputRow { Type = InputTable.Usb, Used = true } });
            }
            else if (_settings.inputs != null)
                _inputs = InputTable.Complete(_settings.inputs);
            else
                _inputs = InputsOfOlderSettings();

            _input_table_item.Available = !SingleSourceGiven;
            _input_table_button.Visible = !SingleSourceGiven;
            if (SingleSourceGiven)
                return;

            comboAvailableSources.Visible = false;
            _input_table_button.BringToFront();
            ShowInputSummary();
        }

        // the source chosen before, with the hardware tuners the WB SDR had in some of its places (#408)
        private List<InputRow> InputsOfOlderSettings()
        {
            OTSource chosen = _availableSources[_settings.default_source];
            var rows = new List<InputRow> { new InputRow { Type = TypeOfSource(chosen), Used = true } };
            if (chosen is WbSdrSource sdr && sdr.HardwarePosition != 0 && sdr.HardwareWanted > 0)
                rows.Insert(sdr.HardwarePosition == 1 ? 0 : 1, new InputRow { Type = InputTable.Usb, Used = true });
            return InputTable.Complete(rows);
        }

        // Before the first connect. First start with the table: everything is looked for and the table is shown. Later
        // only the used inputs are checked, and the table appears if one of them is missing. false: do not connect.
        private bool PrepareInputs()
        {
            if (SingleSourceGiven)
                return true;

            if (_settings.inputs == null)
            {
                // the SDR had the hardware tuners counted among its own
                var sdr = _availableSources.OfType<WbSdrSource>().First();
                if (sdr.HardwarePosition != 0 && _inputs.Any(r => r.Type == InputTable.Sdr && r.Used) && sdr.HardwareWanted > 0)
                    sdr.GiveUpPlaces(MinitiounerMultiSource.PlanTuners(sdr.HardwareWanted));
                // saved at once: the settings of the older version are read only this one time
                _settings.inputs = _inputs;
                _settingsManager.SaveSettings(_settings);

                foreach (InputRow row in _inputs)
                    _input_states[row.Type] = CheckInput(row.Type);
                return ShowInputTable(false);
            }

            foreach (InputRow row in UsedInputs)
                _input_states[row.Type] = CheckInput(row.Type);
            if (UsedInputs.All(r => _input_states[r.Type].Found))
            {
                ShowInputSummary();
                return true;
            }
            return ShowInputTable(true);
        }

        // after Hardware Info (its board table): the start page shows the boards as they are chosen now
        private void RecheckUsbInput()
        {
            if (SingleSourceGiven || source_connected || !UsedInputs.Any(r => r.Type == InputTable.Usb))
                return;
            _input_states[InputTable.Usb] = CheckInput(InputTable.Usb);
            ShowInputSummary();
        }

        private InputState CheckInput(string type) =>
            InputTable.Check(type, _availableSources, source_connected && UsedInputs.Any(r => r.Type == type));

        // false: cancelled, or saved and restarting
        private bool ShowInputTable(bool missing)
        {
            // the boards and the table of Hardware Info may have changed since the last check
            _input_states[InputTable.Usb] = CheckInput(InputTable.Usb);

            var connected = new HashSet<string>();
            if (source_connected)
                connected.UnionWith(UsedInputs.Select(r => r.Type));

            var rows = _inputs.Select(r => new InputRow { Type = r.Type, Used = r.Used }).ToList();
            using (var table = new InputTableForm(rows, _input_states, connected, CheckInput, ShowInputSettings, missing))
            {
                PlaceInputTable(table);
                if (table.ShowDialog(this) != DialogResult.OK)
                    return false;

                _inputs_left_out.Clear();
                if (table.SkipMissing)
                {
                    _inputs = table.Rows;
                    _inputs_left_out.UnionWith(_inputs.Where(r => r.Used && _input_states.TryGetValue(r.Type, out var state) && !state.Found).Select(r => r.Type));
                    Log.Warning("Tuner table: going on without " + string.Join(", ", _inputs_left_out.Select(InputTable.Title)));
                    ShowInputSummary();
                    return UsedInputs.Count > 0;
                }

                _inputs = table.Rows;
            }

            _settings.inputs = _inputs;
            _settingsManager.SaveSettings(_settings);
            Log.Information("Tuner table saved: " + string.Join(", ", UsedInputs.Select(r => InputTable.Title(r.Type))));

            // a new table takes effect with a new start, which checks it and connects
            RestartOpenReceiver();
            return false;
        }

        // With videos up the table stands at the top left corner of the field of tuner 2, so the dialogs it opens are not
        // lost behind it; before the connect it is centred over the application.
        private void PlaceInputTable(Form table)
        {
            if (!source_connected || video_panels.Length < 2 || video_panels[1] == null || !video_panels[1].Visible || !video_panels[1].IsHandleCreated)
                return;

            table.StartPosition = FormStartPosition.Manual;
            table.Location = video_panels[1].PointToScreen(System.Drawing.Point.Empty);
            // its size is known once it is laid out: it stays on the screen
            table.Shown += (s, e) =>
            {
                var area = Screen.FromControl(this).WorkingArea;
                table.Location = new System.Drawing.Point(Math.Max(area.Left, Math.Min(table.Left, area.Right - table.Width)),
                                                          Math.Max(area.Top, Math.Min(table.Top, area.Bottom - table.Height)));
            };
        }

        private void ShowInputSettings(string type, Action closed)
        {
            OTSource source = SourceOfType(type);
            source.SettingsDialogAnchor = null;
            source.ShowSettings(closed);
        }

        // the start page: the used inputs, and "Source Settings" and the description are those of the leading one
        private void ShowInputSummary()
        {
            if (SingleSourceGiven)
                return;

            var used = UsedInputs;
            InputRow lead = used.FirstOrDefault(r => r.Type == InputTable.Sdr) ?? used.FirstOrDefault();
            if (lead != null)
                comboAvailableSources.SelectedIndex = _availableSources.IndexOf(SourceOfType(lead.Type));

            sourceInfo.Text = used.Count == 0
                ? "No input chosen: open the Tuner Table."
                : "Inputs, in the order of the tuner numbers:" + Environment.NewLine + Environment.NewLine
                  + string.Join(Environment.NewLine, used.Select(r => InputTable.Title(r.Type)
                      + (_input_states.TryGetValue(r.Type, out var state) && state.Device.Length > 0 ? ": " + state.Device : "")));
        }

        // the source of the connect: the one used input, or all of them mixed; null: none
        private OTSource SourceFromInputs()
        {
            if (SingleSourceGiven)
                return _availableSources[comboAvailableSources.SelectedIndex];

            var sources = UsedInputs.Select(r => SourceOfType(r.Type)).ToList();
            if (sources.Count == 0)
                return null;

            foreach (var sdr in sources.OfType<WbSdrSource>())
            {
                sdr.HardwarePlaces = 0;
                sdr.FirstNumber = 0;
            }
            return sources.Count == 1 ? sources[0] : new MixedSource(sources);
        }

        // closes OpenReceiver; Program starts it again, with the same options, and it connects (#516)
        private void RestartOpenReceiver()
        {
            Log.Information("Restart: the tuner table was changed");
            Program.RestartRequested = true;
            BeginInvoke((Action)Close);
        }
    }
}
