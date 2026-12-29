using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Serilog;

namespace opentuner
{
    // AltGr+M opens Hardy's QO-100 wideband page in the browser (#521). Another program may have taken this combination for
    // the whole PC (RegisterHotKey): then no key message arrives here. So the state of the keys is asked, several times a
    // second and only while a window of OpenReceiver is the active one.
    public partial class MainForm
    {
        private const string WidebandPageUrl = "https://qo100-wb.inf.dhbw-ravensburg.de/";

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(Keys key);

        private System.Windows.Forms.Timer _wideband_key_timer;
        private bool _wideband_key_down;

        private void WatchWidebandPageKey()
        {
            _wideband_key_timer = new System.Windows.Forms.Timer { Interval = 30 };
            _wideband_key_timer.Tick += (s, e) => WidebandPageKey();
            _wideband_key_timer.Start();
            Disposed += (s, e) => _wideband_key_timer.Dispose();
        }

        private void WidebandPageKey()
        {
            // AltGr is Ctrl + the right Alt key. The lowest bit: pressed since the last question, for a very short press.
            short m = GetAsyncKeyState(Keys.M);
            bool down = (m & 0x8000) != 0, pressed = down || (m & 1) != 0;
            bool alt_gr = GetAsyncKeyState(Keys.ControlKey) < 0 && GetAsyncKeyState(Keys.RMenu) < 0;

            bool was_down = _wideband_key_down;
            _wideband_key_down = down;

            // once per press; in a text field AltGr+M stays what the keyboard types there
            if (!pressed || was_down || !alt_gr || Form.ActiveForm == null || TypingInTextField())
                return;

            _wideband_key_down = true;
            Log.Information("AltGr+M: " + WidebandPageUrl);
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(WidebandPageUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log.Warning("The page " + WidebandPageUrl + " could not be opened: " + ex.Message);
            }
        }
    }
}
