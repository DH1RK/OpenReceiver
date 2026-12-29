using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Net;
using System.Net.Sockets;
using System.CodeDom;
using opentuner.MediaSources;
using Serilog;

namespace opentuner
{
    public class TSUdpStreamer
    {
        public CircularBuffer ts_data_queue = new CircularBuffer(GlobalDefines.CircularBufferStartingCapacity);

        object locker = new object();

        protected bool _stream;
        public bool stream
        {
            get
            {
                lock (locker)
                    return _stream;
            }
            set
            {
                lock (locker)
                    _stream = value;
            }
        }

        // Steady UDP stream (settings): the sources do not switch the stream off when the signal is lost or the tuner is stopped
        public bool steady = false;

        bool streaming = false;

        // fixed outputs this tuner feeds (#520), besides its own stream
        private volatile IPEndPoint[] _outputs = new IPEndPoint[0];

        public void SetOutputs(IPEndPoint[] outputs) => _outputs = outputs;

        // where the stream goes; can be changed while running (Main Settings)
        private volatile IPEndPoint _target;

        private bool _running = false;
        private Thread _StreamThread = null;

        public event EventHandler<bool> onStreamStatusChange;

        public int ID { get { return _id; } }
        private int _id = 0;

        public TSUdpStreamer(string udp_address, int udp_port, int Id, OTSource TSSource)
        {
            this._id = Id;
            SetTarget(udp_address, udp_port);

            // register for TS Stream
            TSSource.RegisterTSConsumer(Id, ts_data_queue);

            streaming = false;

            _StreamThread = new Thread(worker_thread);
            _StreamThread.IsBackground = true;
            _StreamThread.Start();
        }

        public void SetTarget(string udp_address, int udp_port)
        {
            if (IPAddress.TryParse(udp_address, out IPAddress address) && udp_port > 0 && udp_port <= 65535)
                _target = new IPEndPoint(address, udp_port);
            else
                Log.Warning("UDP stream " + (_id + 1) + ": not a usable target: " + udp_address + ":" + udp_port);
        }

        public void Close()
        {
            // Thread.Abort() doesn't exist on modern .NET (throws PlatformNotSupportedException) -
            // _running=false already stops worker_thread's loop cooperatively without it.
            _running = false;
        }

        public void worker_thread()
        {
            byte data;
            _running = true;
            // Create a UDP client to send data to VLC
            UdpClient udpClient = new UdpClient();

            bool ts_sync = false;

            while (_running)
            {

                if (streaming == false && stream == true)
                {
                    streaming = true;
                    ts_sync = false;

                    onStreamStatusChange?.Invoke(this, true);
                }
                else
                {
                    if (streaming == true && stream == false)
                    {
                        streaming = false;
                        onStreamStatusChange?.Invoke(this, false);
                    }
                }

                // if we are streaming, throw away data until synced
                IPEndPoint[] outputs = _outputs;
                bool sending = streaming || outputs.Length > 0;

                if (sending && ts_sync == false) 
                {
                    if (ts_data_queue.Count > 0)
                    {
                        if (ts_data_queue.TryPeek() == 0x47)
                        {
                            Log.Information("TS Synced");
                            ts_sync = true;
                        }
                        else
                        {
                            data = ts_data_queue.Dequeue();
                        }
                    }
                }

                // we are streaming and in sync
                if (sending && ts_sync)
                {
                    if (ts_data_queue.Count >= 188)
                    {

                        if (ts_data_queue.TryPeek() != 0x47)
                        {
                            Log.Information("TS Sync Lost");
                            ts_sync = false;
                            continue;
                        }

                        byte[] dt = new byte[188];
                        int count = 0;

                        while (count < 188)
                        {
                            if (ts_data_queue.Count > 0)
                            {
                                data = ts_data_queue.Dequeue();
                                dt[count++] = data;
                            }
                            else
                            {
                                Log.Information("Warning: Trying to dequeue, but no bytes : TSUdpThread");
                            }
                        }

                        IPEndPoint target = _target;
                        if (streaming && target != null)
                            udpClient.Send(dt, count, target);
                        foreach (IPEndPoint output in outputs)
                            udpClient.Send(dt, count, output);
                    }
                    else  // streaming but not enough data yet
                    {
                        Thread.Sleep(100);
                    }
                }
                else
                {
                    // throw away data
                    if (ts_data_queue.Count > 0)
                        ts_data_queue.Clear();
                    Thread.Sleep(100);
                }
            }
        }
    }
}
