using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using Serilog;

namespace opentuner
{
    public class TSStreamMediaInput : LibVLCSharp.Shared.MediaInput
    {

        CircularBuffer ts_data_queue;
        public bool ts_sync = false;
        public bool end = false;

        private readonly opentuner.Transport.Av1StreamAdapter _av1;

        public TSStreamMediaInput(CircularBuffer _ts_data_queue )
        {
            // we can't seek live data
            CanSeek = false;
            ts_data_queue = _ts_data_queue;
            _av1 = new opentuner.Transport.Av1StreamAdapter(_ts_data_queue);   // AV1 in a transport stream goes to VLC as Matroska (#306)
        }

        public override bool Open(out ulong size)
        {
            Log.Information("Open Media Input");

            bool success = true;
            size = ulong.MaxValue;

            return success;
        }

        public override void Close()
        {
            Log.Information("Close Media Input");
        }


        public override int Read(IntPtr buf, uint len)
        {
            // a stopped player takes nothing more from the queue, the next one may already read it (#395)
            if (end)
                return 0;

            if (_av1 != null)
            {
                byte[] converted = new byte[len];
                int n = _av1.Read(converted, 0, (int)len, () => end);
                if (n == 0)
                    return 0;
                if (n > 0)
                {
                    Marshal.Copy(converted, 0, buf, n);
                    return n;
                }
                if (_av1.PassThroughStarted)
                    ts_sync = true;
            }

            // until there is something for VLC, or the player stops
            while (end == false)
            {
                int timeout = 0;

                // wait for next data: three TS packets are enough, waiting for more adds delay (#508)
                while (ts_data_queue.Count < 3 * 188)
                {
                    if (end == true)
                    {
                        return 0;
                    }
                    //Log.Information("Waiting: " + timeout.ToString());
                    // if we haven't received anything within a few seconds then most likely won't get anything
                    if (timeout > 500000)
                    {
                        Log.Information("TSStreamMediaInput : Read Timeout");
                        return 0;
                    }

                    Thread.Sleep(5);
                    timeout += 50;
                }

                int buildLen = (int)Math.Min(len, (uint)ts_data_queue.Count);
                byte[] vlc_data = new byte[buildLen];
                int counter = 0;

                // takes what is there: a stop or a retune may empty the queue meanwhile, waiting for the rest in here
                // never ended (#444)
                for (int taken = 0; taken < buildLen && ts_data_queue.Count > 0; taken++)
                {
                    byte raw_ts_data = ts_data_queue.Dequeue();

                    if (ts_sync == false && raw_ts_data != 0x47)
                        continue;

                    ts_sync = true;
                    vlc_data[counter++] = raw_ts_data;
                }

                if (counter == 0)
                    continue;

                Marshal.Copy(vlc_data, 0, buf, counter);
                return counter;
            }

            return 0;
        }

        public override bool Seek(ulong offset)
        {
            // seeking is not allowed/possible
            Log.Information("VLC Trying to Seek" + offset.ToString());
            return false;
        }

    }
}
