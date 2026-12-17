using System;
using Serilog;

namespace opentuner
{
    // Audio faults seen in the transport stream (#384): continuity errors of the audio PID, jumps of its PTS against the PCR,
    // audio that comes too late for its PTS or drifts away, and audio packets missing while the video runs. A player stays
    // silent after such a fault without saying why. Fed by the TS parser thread only.
    internal class AudioWatch
    {
        private const long Wrap = 1L << 33;     // PCR base and PTS: 33 bit at 90 kHz
        private const long SettleMs = 3000;     // after a start or a gap the stream sorts itself out
        private const long GapMs = 1000;        // no packet at all: a new start (tune, lost signal), measured anew
        private const long MissingMs = 3000;    // video without audio
        private const long JumpMs = 1000;       // PTS step between two audio PES beyond the usual one (how they arrive says nothing:
                                                // a muxer holds the audio back behind a big key frame)
        private const int LateCount = 3;        // that many PES in a row
        private const long LateMs = -1000;      // PTS - PCR (some stations run a few 100 ms below zero): below that the sound is past its time when it arrives
        private const long AheadMs = 10000;
        private const long DriftMs = 1500;      // PTS - PCR against its value at the start
        private const int BaselineCount = 10;
        private const long GapStepMs = 40;      // AAC: the PTS step longer than the frames of the last PES last

        private readonly TSHealth _health;
        private readonly TSAnalyzer _analyzer;

        private long _start_ms = -1, _last_packet_ms, _last_video_ms, _last_audio_ms;
        private int _audio_pid = -1, _pcr_pid = -1;
        private long _pcr = -1, _last_pts = -1, _usual_step = -1;
        private int _late;
        private long _min_offset, _max_offset, _report_ms;
        private bool _reported;
        private readonly long[] _first_offsets = new long[BaselineCount];
        private int _offsets;
        private long _baseline, _offset;
        private bool _has_offset;
        private string _state = "";
        private long _last_log_ms;

        // the AAC frames (ADTS) of the PES being received: how long it sounds
        private readonly byte[] _adts = new byte[7];
        private int _adts_fill, _adts_skip, _frames, _rate;
        private bool _frames_valid;
        private static readonly int[] AdtsRates = { 96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000, 7350 };

        public AudioWatch(TSHealth health, TSAnalyzer analyzer)
        {
            _health = health;
            _analyzer = analyzer;
        }

        public void Reset()
        {
            _start_ms = -1;
            _audio_pid = _pcr_pid = -1;
            _pcr = _last_pts = _usual_step = -1;
            _late = 0;
            _report_ms = 0;
            _reported = false;
            _offsets = 0;
            _frames_valid = false;
            _has_offset = false;
            _state = "";
            _health.SetAudioState("");
        }

        public void OnContinuityError(uint pid)
        {
            if (!_analyzer.IsAudio(pid))
                return;

            _health.AddAudioContinuityError();
            if (pid == _audio_pid)
                _frames_valid = false;      // bytes are missing: the frames of this PES can't be counted
        }

        public void OnPacket(byte[] packet, uint pid)
        {
            long now = Environment.TickCount64;
            if (_start_ms >= 0 && now - _last_packet_ms > GapMs)
                Reset();
            if (_start_ms < 0)
            {
                _start_ms = now;
                _last_video_ms = _last_audio_ms = 0;
            }
            _last_packet_ms = now;

            if (pid != TSParserThread.TS_PID_NULL && (packet[1] & 0x80) == 0)
            {
                ReadPcr(packet, pid);

                if (_analyzer.IsVideo(pid))
                    _last_video_ms = now;
                else if (_analyzer.IsAudio(pid))
                {
                    _last_audio_ms = now;
                    if (_audio_pid < 0)
                        _audio_pid = (int)pid;      // the PTS of one audio PID is followed
                    if (pid == _audio_pid)
                    {
                        bool pes_start = (packet[1] & 0x40) != 0;
                        if (pes_start)
                            ReadPts(packet, now);
                        if (_analyzer.StreamTypeOf(pid) == 0x0F)
                            CountFrames(packet, pes_start);
                    }
                }
            }

            Judge(now);
        }

        private void Judge(long now)
        {
            string state = "";
            if (now - _start_ms > SettleMs)
            {
                if (_analyzer.PmtHasAudio && _last_video_ms > 0 && now - _last_video_ms < 1000
                    && now - Math.Max(_last_audio_ms, _start_ms) > MissingMs)
                    state = "NO AUDIO";
                else if (_late >= LateCount)
                    state = "AUDIO LATE";
                else if (_has_offset && (_offset > AheadMs || (_offsets >= BaselineCount && Math.Abs(_offset - _baseline) > DriftMs)))
                    state = "AUDIO DRIFT";
            }

            _health.SetAudioState(state);
            if (state == _state)
                return;

            if (state.Length > 0)
                Log.Warning(_analyzer.LogName + ": " + state + (_has_offset ? " (audio PTS - PCR " + _offset + " ms" + (_offsets >= BaselineCount ? ", at the start " + _baseline + " ms)" : ")") : ""));
            else
                Log.Information(_analyzer.LogName + ": audio OK again (was " + _state + ")");
            _state = state;
        }

        private void ReadPcr(byte[] packet, uint pid)
        {
            if ((packet[3] & 0x20) == 0 || packet[4] < 7 || (packet[5] & 0x10) == 0)
                return;

            if (_pcr_pid < 0)
                _pcr_pid = (int)pid;
            if (pid != _pcr_pid)
                return;

            _pcr = ((long)packet[6] << 25) | ((long)packet[7] << 17) | ((long)packet[8] << 9) | ((long)packet[9] << 1) | ((long)packet[10] >> 7);
        }

        // the difference of two 90 kHz values in ms (33 bit wrap handled)
        private static long Ms(long later, long earlier)
        {
            long delta = (later - earlier) & (Wrap - 1);
            if (delta >= Wrap / 2)
                delta -= Wrap;
            return delta / 90;
        }

        // walks the ADTS headers through the payload of the audio packets and counts the frames of one PES
        private void CountFrames(byte[] packet, bool pes_start)
        {
            if ((packet[3] & 0x10) == 0)
                return;

            int at = 4;
            if ((packet[3] & 0x20) != 0)
                at += 1 + packet[4];

            if (pes_start)
            {
                if (at + 9 > TSParserThread.TS_PACKET_SIZE)
                {
                    _frames_valid = false;
                    return;
                }
                at += 9 + packet[at + 8];       // the PES header
                _frames = _adts_fill = _adts_skip = 0;
                _frames_valid = true;
            }

            while (_frames_valid && at < TSParserThread.TS_PACKET_SIZE)
            {
                if (_adts_skip > 0)
                {
                    int skip = Math.Min(_adts_skip, TSParserThread.TS_PACKET_SIZE - at);
                    _adts_skip -= skip;
                    at += skip;
                    continue;
                }

                _adts[_adts_fill++] = packet[at++];
                if (_adts_fill < _adts.Length)
                    continue;

                _adts_fill = 0;
                int index = (_adts[2] >> 2) & 0x0F;
                int length = ((_adts[3] & 0x03) << 11) | (_adts[4] << 3) | (_adts[5] >> 5);
                if (_adts[0] != 0xFF || (_adts[1] & 0xF0) != 0xF0 || index >= AdtsRates.Length || length < _adts.Length)
                {
                    _frames_valid = false;
                    return;
                }
                _rate = AdtsRates[index];
                _frames += 1 + (_adts[6] & 0x03);
                _adts_skip = length - _adts.Length;
            }
        }

        // the numbers behind the states, once 10 s after the start
        private void Report(long now)
        {
            if (!_has_offset || _report_ms == 0)
            {
                _min_offset = _max_offset = _offset;
                if (_report_ms == 0)
                    _report_ms = now;
            }
            _min_offset = Math.Min(_min_offset, _offset);
            _max_offset = Math.Max(_max_offset, _offset);

            if (_reported || now - _report_ms < 10000)
                return;

            Log.Information(_analyzer.LogName + ": audio PID 0x" + _audio_pid.ToString("X4") + ", PTS - PCR " + _min_offset + " to " + _max_offset + " ms, PES step " + _usual_step + " ms");
            _reported = true;
        }

        private void ReadPts(byte[] packet, long now)
        {
            int offset = 4;
            if ((packet[3] & 0x20) != 0)
                offset += 1 + packet[4];

            // a PES header with a PTS
            if (_pcr < 0 || offset + 14 > TSParserThread.TS_PACKET_SIZE || packet[offset] != 0 || packet[offset + 1] != 0 || packet[offset + 2] != 1
                || (packet[offset + 7] & 0x80) == 0)
                return;

            long pts = ((long)(packet[offset + 9] >> 1) & 0x07) << 30 | ((long)packet[offset + 10] << 22) | ((long)(packet[offset + 11] >> 1) << 15)
                       | ((long)packet[offset + 12] << 7) | ((long)packet[offset + 13] >> 1);

            if (_last_pts >= 0 && now - _start_ms > SettleMs)
            {
                long step = Ms(pts, _last_pts);
                if (_frames_valid && _frames > 0 && _adts_skip == 0 && _adts_fill == 0)
                {
                    long gap = step - _frames * 1024000L / _rate;
                    if (gap > GapStepMs && gap <= JumpMs)
                    {
                        _health.AddAudioGap();
                        if (now - _last_log_ms > 2000)
                        {
                            Log.Warning(_analyzer.LogName + ": audio gap of " + gap + " ms (" + _frames + " AAC frames, PTS step " + step + " ms)");
                            _last_log_ms = now;
                        }
                    }
                }
                if (step < -100 || (_usual_step >= 0 && step > _usual_step + JumpMs))
                {
                    _health.AddAudioPtsJump();
                    if (now - _last_log_ms > 2000)
                    {
                        Log.Warning(_analyzer.LogName + ": audio PTS jump, step " + step + " ms (usual " + _usual_step + " ms)");
                        _last_log_ms = now;
                    }
                    _offsets = 0;       // what is normal is measured anew
                    _has_offset = false;
                    _late = 0;
                }
                else if (step >= 0 && step < 3000)
                    _usual_step = step;
            }
            _last_pts = pts;

            if (now - _start_ms <= SettleMs)
                return;

            _offset = Ms(pts, _pcr);
            _late = _offset < LateMs ? _late + 1 : 0;
            Report(now);
            _has_offset = true;
            if (_offsets < BaselineCount)
            {
                _first_offsets[_offsets++] = _offset;
                if (_offsets == BaselineCount)
                {
                    var sorted = (long[])_first_offsets.Clone();
                    Array.Sort(sorted);
                    _baseline = sorted[BaselineCount / 2];
                }
            }
        }
    }
}
