using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Serilog;

namespace opentuner.MediaSources.WbSdr
{
    // What the SDR says about itself (#340): model, firmware and the temperatures of its chips, read with the libiio
    // that comes with the receiver library (a connection of its own, beside the one that receives). Read() blocks as
    // long as the network takes, so it is called from a background thread.
    public sealed class SdrBoxInfo : IDisposable
    {
        public class Values
        {
            public string Model = "", Firmware = "";
            public double RadioTemperature = double.NaN;    // AD936x, degrees Celsius
            public double FpgaTemperature = double.NaN;     // Zynq (XADC)
        }

        private const string Library = "libiio.dll";

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr iio_create_context_from_uri(string uri);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern void iio_context_destroy(IntPtr context);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr iio_context_get_attr_value(IntPtr context, string name);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr iio_context_find_device(IntPtr context, string name);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr iio_device_find_channel(IntPtr device, string name, [MarshalAs(UnmanagedType.I1)] bool output);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern nint iio_channel_attr_read(IntPtr channel, string attribute, byte[] destination, nuint length);

        private readonly string _uri;
        private readonly object _lock = new object();
        private IntPtr _context = IntPtr.Zero;
        private bool _disposed;
        private bool _failed;       // the library can't be used: don't try again

        public SdrBoxInfo(string address)
        {
            _uri = "ip:" + address.Trim();
        }

        // null: nothing to read (no connection, or an older SDR without these values)
        public Values Read()
        {
            lock (_lock)
            {
                if (_disposed || _failed)
                    return null;

                try
                {
                    if (_context == IntPtr.Zero)
                    {
                        NativeLibrary.Load(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "otsdr", Library));
                        _context = iio_create_context_from_uri(_uri);
                        if (_context == IntPtr.Zero)
                            return null;
                    }

                    var values = new Values
                    {
                        Model = ContextAttribute("hw_model"),
                        Firmware = ContextAttribute("fw_version"),
                    };

                    double input = Number("ad9361-phy", "input");
                    values.RadioTemperature = input / 1000.0;

                    double raw = Number("xadc", "raw"), offset = Number("xadc", "offset"), scale = Number("xadc", "scale");
                    values.FpgaTemperature = (raw + offset) * scale / 1000.0;

                    // the connection is gone (SDR restarted): a new one next time
                    if (double.IsNaN(values.RadioTemperature) && double.IsNaN(values.FpgaTemperature))
                        Close();

                    return values;
                }
                catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is BadImageFormatException || ex is FileNotFoundException)
                {
                    Log.Warning("WB SDR: no SDR details, " + ex.Message);
                    _failed = true;
                    return null;
                }
            }
        }

        private string ContextAttribute(string name)
        {
            IntPtr text = iio_context_get_attr_value(_context, name);
            return text == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(text) ?? "";
        }

        // an attribute of the temperature channel of a device, NaN = not there
        private double Number(string device_name, string attribute)
        {
            IntPtr device = iio_context_find_device(_context, device_name);
            if (device == IntPtr.Zero)
                return double.NaN;
            IntPtr channel = iio_device_find_channel(device, "temp0", false);
            if (channel == IntPtr.Zero)
                return double.NaN;

            var buffer = new byte[64];
            if (iio_channel_attr_read(channel, attribute, buffer, (nuint)buffer.Length) <= 0)
                return double.NaN;

            int end = Array.IndexOf(buffer, (byte)0);
            string text = Encoding.ASCII.GetString(buffer, 0, end < 0 ? buffer.Length : end);
            return double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value) ? value : double.NaN;
        }

        private void Close()
        {
            if (_context != IntPtr.Zero)
                iio_context_destroy(_context);
            _context = IntPtr.Zero;
        }

        public void Dispose()
        {
            // not waiting for a read that hangs on the network
            if (!System.Threading.Monitor.TryEnter(_lock, 500))
                return;
            try
            {
                _disposed = true;
                Close();
            }
            finally
            {
                System.Threading.Monitor.Exit(_lock);
            }
        }
    }
}
