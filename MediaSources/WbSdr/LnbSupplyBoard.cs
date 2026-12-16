using System;
using System.Collections.Generic;
using System.Linq;
using opentuner.MediaSources.Minitiouner;
using Serilog;

namespace opentuner.MediaSources.WbSdr
{
    // The LNB supply of a MiniTiouner (Pro) for the WB SDR source: an SDR cannot power the LNB, the MiniTiouner board can (13 V vertical,
    // 18 V horizontal on its LNB-A or LNB-B output). Only the supply pins are used; the demodulators of the board are not touched.
    internal sealed class LnbSupplyBoard
    {
        public const int Off = 0, Volt13 = 1, Volt18 = 2;

        private FTDIInterface _hardware;
        private byte _output;
        private DigoleDisplay _display;
        private string _name = "";

        // the boards that can be chosen: FTDI boards (a PicoTuner does not belong to this)
        public static List<MiniTiounerBoard> Boards()
        {
            try
            {
                return BoardSelection.Find().Where(b => !b.IsPicoTuner).ToList();
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "LNB supply: the MiniTiouner boards could not be listed");
                return new List<MiniTiounerBoard>();
            }
        }

        // null: the supply is on; else why not
        // show_on_display: also write the state to the Digole display of the board (address 0x27, as in the MiniTiouner source)
        public string Open(string serial, int output, int volt, bool show_on_display = false, string radio_name = "", string source_name = "WB SDR-Receiver", string detail = "")
        {
            Close();

            try
            {
                var hardware = new FTDIInterface { PreferredBoardSerial = serial ?? "" };
                uint i2c = 99, ts = 99, ts2 = 99, aux = 99;
                string name = "";

                if (hardware.hw_detect(ref i2c, ref ts, ref ts2, ref aux, ref name) != 0 || i2c == 99 || ts == 99)
                    return string.IsNullOrEmpty(serial) ? "no MiniTiouner board found" : "the MiniTiouner board " + serial + " was not found";

                if (hardware.hw_init(i2c, ts, ts2, aux) != 0)
                {
                    hardware.hw_close();
                    return "the MiniTiouner board cannot be opened (another program may hold it)";
                }

                _hardware = hardware;
                _output = (byte)(output == 1 ? 1 : 0);
                _hardware.hw_set_polarization_supply(_output, true, volt == Volt18);
                _name = name;
                if (show_on_display)
                {
                    _display = new DigoleDisplay(_hardware, 0x27);
                    byte shown = _display.ShowLines(Fit(new[]
                    {
                        name, source_name, radio_name.Split('(')[0].Trim(), detail,
                        "LNB Supply", "LNB-" + (_output == 0 ? "A" : "B") + "  " + (volt == Volt18 ? "18 V  Horiz." : "13 V  Vert."), "ON"
                    }));
                    if (shown != 0)
                        Log.Information("LNB supply: the Digole display did not answer (error " + shown + ")");
                }
                Log.Information("LNB supply: board " + name + ", output LNB-" + (_output == 0 ? "A" : "B") + ", " + (volt == Volt18 ? "18 V" : "13 V") + " on");
                return null;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "LNB supply: the MiniTiouner supply could not be switched on");
                _hardware = null;
                return "the MiniTiouner board cannot be used: " + ex.Message;
            }
        }

        // the display has 20 characters per row: a longer text would run into the next row
        private static string[] Fit(string[] lines)
        {
            return lines.Select(l => l.Length > 20 ? l.Substring(0, 20) : l).ToArray();
        }

        // switches the supply off and gives the board back
        public void Close()
        {
            FTDIInterface hardware = _hardware;
            DigoleDisplay display = _display;
            _hardware = null;
            _display = null;
            if (hardware == null)
                return;

            try
            {
                display?.Clear();     // no stale text, backlight off
                hardware.hw_set_polarization_supply(_output, false, false);
                hardware.hw_close();
                Log.Information("LNB supply: the MiniTiouner supply is off");
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "LNB supply: the MiniTiouner supply could not be switched off");
            }
        }
    }
}
