using Serilog;
using System;
using System.Threading;

namespace opentuner.MediaSources.WinterHill
{
    // Where does the stream stop (#436: the picture of a PicoTuner over Ethernet stops after a while)? Counted on the way
    // of the TS of every receiver: datagrams from the network -> udp_buffer -> TSThread -> ts_data_queue -> player.
    // The line every 5 s needs --debuglevel 2; the warning "no data" is written always.
    public partial class WinterHillSource
    {
        private const int DiagTickMs = 1000;
        private const int DiagLineEveryTicks = 5;
        private const int DiagNoDataMs = 2000;

        private class ReceiverDiag
        {
            public long Packets, Bytes, IgnoredBytes;   // since the last line; ignored = arrived while the video was off
            public long MaxGapMs;                       // longest time between two datagrams since the last line
            public long LastPacketMs;                   // 0 = none yet
            public long LastStatusMs;                   // last status message of this receiver
            public long TsBytesBefore;                  // TSThread.TotalBytesRead at the last line
            public long PlayingSinceMs;                 // 0 = the video is off
            public bool Silent;                         // "no data" was reported
        }

        private readonly ReceiverDiag[] _diag = new ReceiverDiag[MaxReceivers];
        private Timer _diag_timer;
        private int _diag_ticks;

        private void StartDiagnostics()
        {
            for (int c = 0; c < _diag.Length; c++)
                _diag[c] = new ReceiverDiag();

            for (int c = 0; c < ts_devices; c++)
            {
                if (udp_clients[c] != null)
                    Log.Information("WinterHill receiver " + (c + 1) + ": socket receive buffer " + udp_clients[c].ReceiveBufferSize + " bytes");
            }

            _diag_timer = new Timer(_ => DiagnosticsTick(), null, DiagTickMs, DiagTickMs);
        }

        private void StopDiagnostics()
        {
            _diag_timer?.Dispose();
            _diag_timer = null;
        }

        // on the thread of the UDP client of this receiver
        private void DiagPacket(int device, int length)
        {
            ReceiverDiag diag = _diag[device];
            if (diag == null)
                return;

            long now = Environment.TickCount64;
            if (diag.LastPacketMs != 0 && now - diag.LastPacketMs > diag.MaxGapMs)
                diag.MaxGapMs = now - diag.LastPacketMs;
            diag.LastPacketMs = now;

            Interlocked.Increment(ref diag.Packets);
            Interlocked.Add(ref diag.Bytes, length);
            if (!playing[device])
                Interlocked.Add(ref diag.IgnoredBytes, length);
        }

        private void DiagStatus(int device)
        {
            if (_diag[device] != null)
                _diag[device].LastStatusMs = Environment.TickCount64;
        }

        private void DiagnosticsTick()
        {
            try
            {
                long now = Environment.TickCount64;
                bool line = ++_diag_ticks % DiagLineEveryTicks == 0;

                for (int c = 0; c < ts_devices; c++)
                {
                    ReceiverDiag diag = _diag[c];
                    if (diag == null)
                        continue;

                    if (!playing[c])
                    {
                        diag.PlayingSinceMs = 0;
                        diag.Silent = false;
                    }
                    else
                    {
                        if (diag.PlayingSinceMs == 0)
                            diag.PlayingSinceMs = now;

                        // nothing since the video is on, or since the last datagram
                        long silent_ms = now - Math.Max(diag.PlayingSinceMs, diag.LastPacketMs);
                        if (!diag.Silent && silent_ms > DiagNoDataMs)
                        {
                            diag.Silent = true;
                            Log.Warning("WinterHill receiver " + (c + 1) + ": video is on, but no TS data from the network for " + silent_ms + " ms");
                        }
                        else if (diag.Silent && silent_ms <= DiagNoDataMs)
                        {
                            diag.Silent = false;
                            Log.Warning("WinterHill receiver " + (c + 1) + ": TS data from the network again");
                        }
                    }

                    if (line)
                        DiagLine(c, diag, now);
                }
            }
            catch (Exception ex)
            {
                // closing: the buffers and clients go away under the timer
                Log.Information("WinterHill diagnostics: " + ex.Message);
            }
        }

        private void DiagLine(int c, ReceiverDiag diag, long now)
        {
            long packets = Interlocked.Exchange(ref diag.Packets, 0);
            long bytes = Interlocked.Exchange(ref diag.Bytes, 0);
            long ignored = Interlocked.Exchange(ref diag.IgnoredBytes, 0);
            long gap = diag.MaxGapMs;
            diag.MaxGapMs = 0;

            long ts_total = ts_threads?[c]?.TotalBytesRead ?? 0;
            long ts_bytes = ts_total - diag.TsBytesBefore;
            diag.TsBytesBefore = ts_total;

            int backlog = udp_clients?[c]?.TakeMaxBacklog() ?? 0;

            // a receiver that is off and gets nothing needs no line
            if (!playing[c] && packets == 0)
                return;

            Log.Information("WinterHill receiver " + (c + 1) + ": video " + (playing[c] ? "on" : "off") + ", demod state " + demodstate[c]
                + ", last status " + (diag.LastStatusMs == 0 ? "never" : (now - diag.LastStatusMs) + " ms ago")
                + " | network " + packets + " datagrams, " + bytes + " bytes (" + ignored + " ignored), longest gap " + gap
                + " ms, socket backlog max " + backlog
                + " | TS thread " + ts_bytes + " bytes"
                + " | waiting: udp buffer " + udp_buffer[c].Count + " (dropped " + udp_buffer[c].DroppedBytes + ")"
                + ", player queue " + ts_data_queue[c].Count + " (dropped " + ts_data_queue[c].DroppedBytes + ")");
        }
    }
}
