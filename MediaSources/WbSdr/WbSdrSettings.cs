// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 DH1RK
// Additional attribution term under section 7(b) of the GNU GPL v3: see ADDITIONAL-TERMS.md in this folder.

namespace opentuner.MediaSources.WbSdr
{
    public class WbSdrSettings
    {
        public string SdrAddress = "192.168.2.1";

        public uint LnbOffset = 9750000;            // kHz, LNB oscillator, the same for all tuners
        public uint CenterFrequency = 10494500;     // kHz, centre of the capture (satellite frequency)

        public int CaptureMode = 0;                 // index into WbSdrSource.CaptureModes
        public int LiveOffsetX, LiveOffsetY;        // the WB SDR Live window against its anchor (top right of the tuner properties), changed by moving it
        public int SetupOffsetX, SetupOffsetY;      // and the settings window, opened from the main menu while connected, against the same anchor (#337)
        public double FreqCorrectionPpm = 0;        // correction of the radio's reference for all tuners, ppm of the tuner frequency (Special tab, #336)
        public int Gain = 28;                       // dB, -1 = automatic (the radio's slow AGC); changed live in the WB SDR Live window (#325)
        public bool UseGpu = true;                  // error correction on the graphics card

        public int TunerCount = 4;                  // 1 .. 12 tuners (#337), from the next connect on
        // ticked: a chosen number of video fields stays, the automatics take no more tuners than that
        public bool LockVideoGrid = false;

        // the lists below have a place for every possible tuner (Normalize() fills up those of an older file)
        public const int MaxTuners = 12;

        // per tuner: kHz and kS, a symbol rate of 0 leaves the tuner off
        public uint[] DefaultFrequency = new uint[] { 10491500, 10491500, 10491500, 10491500 };
        public uint[] DefaultSR = new uint[] { 1500, 0, 0, 0 };

        // memories M1 .. M7 of the Special tab (#336), the same for all tuners: Frequency kHz without the LNB oscillator, Offset = the LNB oscillator it was stored with
        public opentuner.MediaSources.Minitiouner.MemorySlot[] Memory = new opentuner.MediaSources.Minitiouner.MemorySlot[MemorySlots];
        public const int MemorySlots = 7;

        // PID choice per tuner (Special tab): automatic = the whole stream reaches the player, else only the video and audio PID typed in
        public int[] DvbMode = new int[] { 0, 0, 0, 0 };      // per tuner: 0 Auto, 1 DVB-S only, 2 DVB-S2 only (Special tab)
        public bool[] PidAuto = new bool[] { true, true, true, true };
        public int[] VideoPid = new int[4];
        public int[] AudioPid = new int[4];

        // PID memories P1 .. P7, the same for all tuners
        public opentuner.MediaSources.Minitiouner.PidSlot[] PidMemory = new opentuner.MediaSources.Minitiouner.PidSlot[MemorySlots];

        public uint[] DefaultVolume = new uint[] { 50, 50, 50, 50 };
        public int[] DefaultBalance = new int[] { 0, 0, 0, 0 };   // -100 left .. 0 centre .. +100 right (#257)
        public bool[] DefaultMuted = new bool[] { true, true, true, true };

        public void Normalize()
        {
            if (TunerCount < 1 || TunerCount > MaxTuners)
                TunerCount = 4;

            DefaultFrequency = Fill(DefaultFrequency, 10491500u);
            DefaultSR = Fill(DefaultSR, 0u);
            DvbMode = Fill(DvbMode, 0);
            PidAuto = Fill(PidAuto, true);
            VideoPid = Fill(VideoPid, 0);
            AudioPid = Fill(AudioPid, 0);
            DefaultVolume = Fill(DefaultVolume, 50u);
            DefaultBalance = Fill(DefaultBalance, 0);
            DefaultMuted = Fill(DefaultMuted, true);
        }

        private static T[] Fill<T>(T[] values, T value)
        {
            var filled = new T[MaxTuners];
            for (int i = 0; i < MaxTuners; i++)
                filled[i] = values != null && i < values.Length ? values[i] : value;
            return filled;
        }
    }
}
