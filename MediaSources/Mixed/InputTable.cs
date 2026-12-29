using opentuner.MediaSources.Longmynd;
using opentuner.MediaSources.Minitiouner;
using opentuner.MediaSources.WbSdr;
using opentuner.MediaSources.WinterHill;
using Serilog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace opentuner.MediaSources.Mixed
{
    // One input of the tuner table (#516). The order of the lines is the order of the tuner numbers.
    public class InputRow
    {
        public string Type = "";        // one of the names in InputTable
        public bool Used;
    }

    public class InputState
    {
        public bool Found;
        public string Device = "";      // what was looked for, or what was found
        public string Note = "";        // why it is not there
        public int Tuners;              // 0: not known
    }

    // The inputs of an instance and whether they are there. Device details (addresses, radio, receivers) stay in the
    // settings of each source; the table only says which inputs are used and in which order.
    public static class InputTable
    {
        public const string Usb = "usb";
        public const string Sdr = "sdr";
        public const string WinterHill = "winterhill";
        public const string Longmynd = "longmynd";

        private const int TimeoutMs = 1500;

        public static string Title(string type)
        {
            switch (type)
            {
                case Usb: return "MiniTiouner / PicoTuner (USB)";
                case Sdr: return "WB SDR";
                case WinterHill: return "WinterHill / PicoTuner (network)";
                case Longmynd: return "Longmynd";
                default: return type;
            }
        }

        // every known input once; unknown lines are dropped, missing ones added unused
        public static List<InputRow> Complete(IEnumerable<InputRow> rows)
        {
            var all = new[] { Sdr, Usb, WinterHill, Longmynd };
            var result = (rows ?? Enumerable.Empty<InputRow>())
                .Where(r => r != null && all.Contains(r.Type))
                .GroupBy(r => r.Type)
                .Select(g => new InputRow { Type = g.Key, Used = g.First().Used })
                .ToList();
            result.AddRange(all.Where(t => result.All(r => r.Type != t)).Select(t => new InputRow { Type = t }));
            return result;
        }

        // null if the choice can be connected, else why not
        public static string Refusal(IEnumerable<InputRow> rows)
        {
            var used = rows.Where(r => r.Used).ToList();
            if (used.Count == 0)
                return "Tick at least one input.";
            if (used.Count > 1 && used.Any(r => r.Type == Longmynd))
                return "Longmynd cannot be mixed with other inputs yet. Use it alone.";
            return null;
        }

        public static InputState Check(string type, List<OTSource> sources, bool connected)
        {
            var state = new InputState();
            try
            {
                switch (type)
                {
                    case Usb: CheckUsb(state, connected ? sources.OfType<MinitiounerMultiSource>().First() : null); break;
                    case Sdr: CheckSdr(state, sources.OfType<WbSdrSource>().First()); break;
                    case WinterHill: CheckWinterHill(state, sources.OfType<WinterHillSource>().First()); break;
                    case Longmynd: CheckLongmynd(state, sources.OfType<LongmyndSource>().First()); break;
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Tuner table: " + type + " could not be checked");
                state.Found = false;
                state.Note = ex.Message;
            }
            Log.Information("Tuner table: " + Title(type) + ": " + (state.Found ? "found" : "not found") + " (" + state.Device
                + (state.Note.Length > 0 ? ", " + state.Note : "") + (state.Tuners > 0 ? ", " + state.Tuners + " tuners" : "") + ")");
            return state;
        }

        // held: the connected source; its boards are open, a board which is free now was added since the connect
        private static void CheckUsb(InputState state, MinitiounerMultiSource held)
        {
            var boards = BoardSelection.Find(out var leftOut);
            string others = leftOut.Count > 0 ? "; not used: " + string.Join(", ", leftOut) : "";
            if (held != null)
            {
                var (tuners, names) = held.Held;
                boards = boards.Where(b => !b.ChipSerials.Any(held.HeldChips.Contains)).ToList();
                state.Found = true;
                state.Tuners = tuners + boards.Sum(b => b.TsCount);
                state.Device = names;
                if (boards.Count > 0)
                {
                    state.Device += " + " + string.Join(", ", boards.Select(b => b.Name));
                    state.Note = "new board, used after a restart";
                }
                state.Device += others;
                return;
            }
            state.Found = boards.Count > 0 || BoardSelection.OnlyUnrecognisedFtdi();
            state.Tuners = boards.Sum(b => b.TsCount);
            state.Device = boards.Count > 0 ? string.Join(", ", boards.Select(b => b.Name)) : "boards of Hardware Info";
            state.Device += others;
            if (!state.Found)
                state.Note = "no free board on USB";
        }

        private static void CheckSdr(InputState state, WbSdrSource sdr)
        {
            WbSdrRadioProfile profile = sdr.RadioProfile;
            string address = sdr.RadioAddress;
            state.Tuners = sdr.TunerCountSetting;
            state.Device = profile.Name.Split(',')[0] + (address.Length > 0 ? " " + address : "");

            switch (profile.Id)
            {
                case "plutonet":
                case "plutousb":
                    state.Found = Answers(address, 30431);      // the libiio daemon of the Pluto
                    break;
                case "rtltcp":
                    int colon = address.LastIndexOf(':');
                    state.Found = colon > 0 && int.TryParse(address.Substring(colon + 1), out int port) && Answers(address.Substring(0, colon), port);
                    break;
                case "rtlsdr": state.Found = UsbPresent("VID_0BDA&PID_2832", "VID_0BDA&PID_2838"); break;
                case "sdrplay": state.Found = UsbPresent("VID_1DF7"); break;
                case "airspy": state.Found = UsbPresent("VID_1D50&PID_60A1"); break;
                case "hackrf": state.Found = UsbPresent("VID_1D50&PID_6089"); break;
                default: state.Found = true; break;
            }
            if (!state.Found)
                state.Note = "the radio does not answer";
        }

        private static void CheckWinterHill(InputState state, WinterHillSource winterhill)
        {
            var (kind, host, port, receivers) = winterhill.Target;
            state.Tuners = receivers;
            if (kind == 1)
            {
                state.Device = "WinterHill " + host + ":" + port;
                state.Found = Answers(host, port);
            }
            else if (kind == 2)
            {
                state.Device = "PicoTuner " + host;
                state.Found = Pings(host);
            }
            else
            {
                state.Device = "not set up";
                state.Note = "choose the interface in its settings";
                return;
            }
            if (!state.Found)
                state.Note = "does not answer";
        }

        private static void CheckLongmynd(InputState state, LongmyndSource longmynd)
        {
            var (host, port) = longmynd.Target;
            state.Device = "Longmynd " + host + ":" + port;
            state.Found = Answers(host, port);
            if (!state.Found)
                state.Note = "does not answer";
        }

        private static bool Answers(string host, int port)
        {
            using (var client = new TcpClient())
            {
                try
                {
                    Task connect = client.ConnectAsync(host.Trim(), port);
                    return connect.Wait(TimeoutMs) && client.Connected;
                }
                catch (AggregateException)
                {
                    return false;
                }
            }
        }

        private static bool Pings(string host)
        {
            try
            {
                using (var ping = new Ping())
                    return ping.Send(host.Trim(), TimeoutMs).Status == IPStatus.Success;
            }
            catch (PingException)
            {
                return false;
            }
        }

        // ---- USB devices which are plugged in now -------------------------------------------------------------------

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_List_SizeW(out int length, string filter, int flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_ListW(string filter, char[] buffer, int length, int flags);

        private const int FilterEnumerator = 0x1, FilterPresent = 0x100;

        private static bool UsbPresent(params string[] ids)
        {
            if (CM_Get_Device_ID_List_SizeW(out int length, "USB", FilterEnumerator | FilterPresent) != 0 || length <= 0)
                return false;
            var buffer = new char[length];
            if (CM_Get_Device_ID_ListW("USB", buffer, length, FilterEnumerator | FilterPresent) != 0)
                return false;
            string all = new string(buffer).ToUpperInvariant();
            return ids.Any(id => all.Contains(id));
        }
    }
}
