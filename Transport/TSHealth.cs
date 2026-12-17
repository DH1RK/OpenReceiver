using System;

namespace opentuner
{
    // Snapshot of the TSHealth counters (issue #19).
    public struct TSHealthCounts
    {
        public uint Continuity;     // continuity counter jumped: TS packets lost
        public uint Transport;      // TEI set: packet flagged uncorrectable by the demodulator
        public uint Sync;           // TS sync (0x47) lost, bytes skipped
        public uint Scrambled;      // packets with the scrambling bits set (encrypted stream)
        public uint Overflow;       // a consumer queue was full and dropped bytes (player/recorder/UDP too slow)
        public uint AudioContinuity;    // the part of Continuity on audio PIDs (#384)
        public uint AudioPtsJumps;
        public uint AudioGaps;          // sound missing between two audio PES (AAC)
        public string AudioState;       // "NO AUDIO", "AUDIO LATE", "AUDIO DRIFT", null or empty = none
    }

    // Error counters of the TS analysis (issue #19), summed over a sliding window: they show
    // problems that are happening *now* and fall back to zero on their own, instead of growing forever.
    // Written by the TS threads, read by the UI/status code, hence the lock.
    public class TSHealth
    {
        public const int WindowSeconds = 10;

        // "CC 12 ACC 3 AG 2", empty when nothing happened. The audio entries (#384) are short, Explain() says what they mean:
        // AN no audio, AL audio late, AD audio drift, AG audio gaps, AP audio PTS jumps, ACC the lost packets of the audio.
        public static string Describe(TSHealthCounts h)
        {
            var parts = new System.Collections.Generic.List<string>();

            string state = StateCode(h.AudioState);
            if (state.Length > 0) parts.Add(state);
            if (h.Continuity > 0) parts.Add("CC " + h.Continuity);
            if (h.AudioContinuity > 0) parts.Add("ACC " + h.AudioContinuity);
            if (h.AudioGaps > 0) parts.Add("AG " + h.AudioGaps);
            if (h.AudioPtsJumps > 0) parts.Add("AP " + h.AudioPtsJumps);
            if (h.Transport > 0) parts.Add("TEI " + h.Transport);
            if (h.Sync > 0) parts.Add("SYNC " + h.Sync);
            if (h.Overflow > 0) parts.Add("BUF " + h.Overflow);
            if (h.Scrambled > 0) parts.Add("ENC");

            return string.Join(" ", parts);
        }

        private static string StateCode(string state)
        {
            switch (state)
            {
                case "NO AUDIO": return "AN";
                case "AUDIO LATE": return "AL";
                case "AUDIO DRIFT": return "AD";
                default: return "";
            }
        }

        // the hover text: one line for every entry Describe() shows, "" when there is none
        public static string Explain(TSHealthCounts h)
        {
            var lines = new System.Collections.Generic.List<string>();

            switch (StateCode(h.AudioState))
            {
                case "AN": lines.Add("AN - No audio: the video runs, but no audio packets arrive (more than 3 s)"); break;
                case "AL": lines.Add("AL - Audio late: the sound arrives more than 1 s after its play time, players drop it"); break;
                case "AD": lines.Add("AD - Audio drift: sound and sender clock run apart"); break;
            }
            if (h.Continuity > 0) lines.Add("CC " + h.Continuity + " - TS packets lost");
            if (h.AudioContinuity > 0) lines.Add("ACC " + h.AudioContinuity + " - of these, lost in the audio");
            if (h.AudioGaps > 0) lines.Add("AG " + h.AudioGaps + " - Audio gaps: sound missing in the stream (AAC)");
            if (h.AudioPtsJumps > 0) lines.Add("AP " + h.AudioPtsJumps + " - Audio PTS jumps: the time stamps of the sound jumped");
            if (h.Transport > 0) lines.Add("TEI " + h.Transport + " - packets flagged uncorrectable by the demodulator");
            if (h.Sync > 0) lines.Add("SYNC " + h.Sync + " - TS sync lost, bytes skipped");
            if (h.Overflow > 0) lines.Add("BUF " + h.Overflow + " - a queue overflowed, bytes dropped (player/recorder/UDP too slow)");
            if (h.Scrambled > 0) lines.Add("ENC - scrambled (encrypted) packets");

            if (lines.Count > 0)
                lines.Add("Numbers: the last " + WindowSeconds + " s");
            return string.Join("\n", lines);
        }

        private const int Cc = 0, Tei = 1, Sync = 2, Scrambled = 3, Overflow = 4, AudioCc = 5, AudioPts = 6, AudioGap = 7, Kinds = 8;

        private string _audio_state = "";
        private long _audio_state_ms;

        private readonly object _lock = new object();
        private readonly long[] _bucketSecond = new long[WindowSeconds];
        private readonly uint[][] _counts = CreateCounts();

        private static uint[][] CreateCounts()
        {
            var counts = new uint[Kinds][];
            for (int k = 0; k < Kinds; k++)
                counts[k] = new uint[WindowSeconds];
            return counts;
        }

        public void AddContinuityError() { Add(Cc); }
        public void AddTransportError() { Add(Tei); }
        public void AddSyncLoss() { Add(Sync); }
        public void AddScrambled() { Add(Scrambled); }
        public void AddBufferOverflow() { Add(Overflow); }
        public void AddAudioContinuityError() { Add(AudioCc); }
        public void AddAudioPtsJump() { Add(AudioPts); }
        public void AddAudioGap() { Add(AudioGap); }

        // the state right now: it lapses when the parser stops saying it (no packets any more)
        public void SetAudioState(string state)
        {
            lock (_lock)
            {
                _audio_state = state;
                _audio_state_ms = Environment.TickCount64;
            }
        }

        public TSHealthCounts Get()
        {
            long now = Environment.TickCount64 / 1000;
            var sum = new uint[Kinds];
            string audio_state;

            lock (_lock)
            {
                audio_state = Environment.TickCount64 - _audio_state_ms < 3000 ? _audio_state : "";
                for (int i = 0; i < WindowSeconds; i++)
                {
                    if (now - _bucketSecond[i] < WindowSeconds)
                    {
                        for (int k = 0; k < Kinds; k++)
                            sum[k] += _counts[k][i];
                    }
                }
            }

            return new TSHealthCounts
            {
                Continuity = sum[Cc],
                Transport = sum[Tei],
                Sync = sum[Sync],
                Scrambled = sum[Scrambled],
                Overflow = sum[Overflow],
                AudioContinuity = sum[AudioCc],
                AudioPtsJumps = sum[AudioPts],
                AudioGaps = sum[AudioGap],
                AudioState = audio_state
            };
        }

        public void Reset()
        {
            lock (_lock)
            {
                for (int i = 0; i < WindowSeconds; i++)
                    ClearBucket(i, 0);
            }
        }

        private void ClearBucket(int i, long second)
        {
            _bucketSecond[i] = second;
            for (int k = 0; k < Kinds; k++)
                _counts[k][i] = 0;
        }

        private void Add(int kind)
        {
            long now = Environment.TickCount64 / 1000;
            int i = (int)(now % WindowSeconds);

            lock (_lock)
            {
                if (_bucketSecond[i] != now)
                    ClearBucket(i, now);   // bucket still holds an older second: reuse it

                _counts[kind][i]++;
            }
        }
    }
}
