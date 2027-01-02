// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 DH1RK
// Additional attribution term under section 7(b) of the GNU GPL v3: see ADDITIONAL-TERMS.md in this folder.

using System;

namespace opentuner.MediaSources.WbSdr
{
    public class WbSdrSettings
    {
        public string SdrAddress = "192.168.2.1";

        public uint LnbOffset = 9750000;            // kHz, LNB oscillator, the same for all tuners
        public uint CenterFrequency = 10494500;     // kHz, centre of the capture (satellite frequency)

        public int CaptureMode = 0;                 // an older file: 0 = 12 MS/s 16 bit, 1 = 12 MS/s 8 bit, 2 = 16 MS/s 8 bit; taken over by Radio, SampleRateMsps and SampleBits
        public string Radio = "";                   // the kind of radio (WbSdrRadioProfile.Id), empty in an older file (#365)
        public double SampleRateMsps = 0;           // capture rate in MS/s, 0 in an older file
        public int SampleBits = 0;                  // what goes to the library: 16, or 8 (Tezuka firmware), 0 in an older file
        public int LiveOffsetX, LiveOffsetY;        // the WB SDR Live window against its anchor (top right of the tuner properties), changed by moving it
        public int SetupOffsetX, SetupOffsetY;      // and the settings window, opened from the main menu while connected, against the same anchor (#337)
        public double FreqCorrectionPpm = 0;        // correction of the radio's reference for all tuners, ppm of the tuner frequency (Special tab, #336)
        public int Gain = 28;                       // dB, -1 = automatic (the radio's slow AGC); changed live in the WB SDR Live window (#325)
        public int LnbSupply = 0;                   // the LNB supply of a MiniTiouner: 0 off, 1 13 V (vertical), 2 18 V (horizontal)
        public int LnbSupplyOutput = 0;             // 0 LNB-A, 1 LNB-B of the board
        public bool LnbSupplyDisplay = false;       // the state also on the Digole display of the board
        public string LnbSupplyBoard = "";          // chip serial of the board, empty: the first one
        public bool UseGpu = true;                  // error correction on the graphics card
        public bool WarnMissingSamples = true;      // red bar in the spectrum (#447)
        public bool CompensateFilterDroop = true;   // the loss of the receive filter at the edge of the window is put back, in the spectrum and in the RF level (#348, Pluto radios)
        public bool ServeSpectrum = false;          // the spectrum for other programs on this PC, ws://127.0.0.1:port/wb/fft (#543)
        public int SpectrumServerPort = 8096;

        public int TunerCount = 4;                  // 1 .. 12 tuners (#337), from the next connect on
        // ticked: a chosen number of video fields stays, the automatics take no more tuners than that
        public bool LockVideoGrid = false;
        // MiniTiouner / PicoTuner tuners in the places of tuners of the SDR (#408), from the next connect on
        public int HardwareTuners = 0;              // 0 none, 1 they get the first tuner numbers, 2 the last ones
        public int HardwareTunerCount = 2;          // how many places they take at most

        // the lists below have a place for every possible tuner (Normalize() fills up those of an older file)
        public const int MaxTuners = 12;

        // per tuner: kHz and kS, a symbol rate of 0 leaves the tuner off
        public uint[] DefaultFrequency = new uint[] { 10491500, 10491500, 10491500, 10491500 };
        public uint[] DefaultSR = new uint[] { 1500, 0, 0, 0 };

        // memories M1 .. M7 of the Special tab (#336), the same for all tuners: Frequency kHz without the LNB oscillator, Offset = the LNB oscillator it was stored with
        public opentuner.MediaSources.Minitiouner.MemorySlot[] Memory = new opentuner.MediaSources.Minitiouner.MemorySlot[MemorySlots];
        public const int MemorySlots = 7;

        // PID choice per tuner (Special tab): automatic = the whole stream reaches the player, else only the video and audio PID typed in
        public int[] DvbMode = new int[] { 0, 0, 0, 0 };      // per tuner: 0 Auto, 1 DVB-S only, 2 DVB-S2 only, 3 AVM (Special tab, video menu)
        // what a tuner in AVM mode expects (#556): AVM does not say it in its signal
        public string[] AvmMode = new string[] { "S", "S", "S", "S" };
        public int[] AvmWidth = new int[] { 40, 40, 40, 40 };                // kHz
        public string[] AvmModulation = new string[] { "QPSK", "QPSK", "QPSK", "QPSK" };
        public bool[] PidAuto = new bool[] { true, true, true, true };
        public int[] VideoPid = new int[4];
        public int[] AudioPid = new int[4];

        // PID memories P1 .. P7, the same for all tuners
        public opentuner.MediaSources.Minitiouner.PidSlot[] PidMemory = new opentuner.MediaSources.Minitiouner.PidSlot[MemorySlots];

        public uint[] DefaultVolume = new uint[] { 50, 50, 50, 50 };
        public int[] DefaultBalance = new int[] { 0, 0, 0, 0 };   // -100 left .. 0 centre .. +100 right (#257)
        public bool[] DefaultMuted = new bool[] { true, true, true, true };

        // a method and no property: the settings are saved with all their public properties
        internal WbSdrRadioProfile GetProfile()
        {
            return WbSdrRadioProfile.Find(Radio);
        }

        public void Normalize()
        {
            // the centre of the capture lies on the 250 kHz grid
            CenterFrequency = (uint)(Math.Round(CenterFrequency / 250.0) * 250);
            // a file of an earlier version: the PlutoSDR over the network with the capture mode it had
            if (string.IsNullOrEmpty(Radio))
            {
                Radio = WbSdrRadioProfile.DefaultId;
                SampleRateMsps = CaptureMode == 2 ? 16 : 12;
                SampleBits = CaptureMode == 0 ? 16 : 8;
            }

            WbSdrRadioProfile profile = GetProfile();
            Radio = profile.Id;
            if (SampleRateMsps <= 0 || SampleRateMsps > profile.MaxRate)
                SampleRateMsps = profile.DefaultRate;
            SampleBits = profile.WidthFor(SampleBits).Bits;
            if (SdrAddress == null)
                SdrAddress = profile.DefaultAddress;
            // the device number of an RTL-SDR, Airspy or SDRplay is a number: an address left from another radio would not open
            if ((profile.Library == "rtlsdr" || profile.Library == "airspy" || profile.Library == "sdrplay") && !uint.TryParse(SdrAddress.Trim(), out _))
                SdrAddress = profile.DefaultAddress;

            if (TunerCount < 1 || TunerCount > MaxTuners)
                TunerCount = 4;
            TunerCount = Math.Min(TunerCount, profile.MaxTuners);   // what fits into the window of the radio
            if (HardwareTuners < 0 || HardwareTuners > 2)
                HardwareTuners = 0;
            HardwareTunerCount = Math.Max(1, Math.Min(MaxTuners - 1, HardwareTunerCount));
            SampleRateMsps = Math.Min(SampleRateMsps, profile.MaxRate);
            if (Gain < 0 && !profile.AllowAutomaticGain)
                Gain = profile.DefaultGain;
            SampleBits = profile.WidthFor(SampleBits).Bits;     // a width the radio does not offer becomes its own

            DefaultFrequency = Fill(DefaultFrequency, 10491500u);
            DefaultSR = Fill(DefaultSR, 0u);
            DvbMode = Fill(DvbMode, 0);
            AvmMode = Fill(AvmMode, "S");
            AvmWidth = Fill(AvmWidth, 40);
            AvmModulation = Fill(AvmModulation, "QPSK");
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
