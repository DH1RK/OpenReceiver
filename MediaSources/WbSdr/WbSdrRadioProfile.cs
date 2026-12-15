// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 DH1RK
// Additional attribution term under section 7(b) of the GNU GPL v3: see ADDITIONAL-TERMS.md in this folder.

using System;

namespace opentuner.MediaSources.WbSdr
{
    // What the WB SDR-Receiver knows about a kind of radio (#365): how it is addressed, which sample rates and widths it offers, what it
    // starts with and how many tuners fit into its window. The values are starting points; the sample rate and width can be changed.
    internal class WbSdrRadioProfile
    {
        public class Width
        {
            public string Name;
            public int Bits;        // what goes to the library
        }

        public string Id;           // as saved in the settings
        public string Library;      // the driver name in ot_sdr.dll ("pluto", "rtlsdr", ...)
        public string Name;
        public string AddressLabel;
        public string DefaultAddress;
        public double OrangeAbove;  // MS/s: above this the rate is shown in orange (it may lose samples, to be measured)
        public double RedAbove;     // MS/s: above this in red (not expected to work)
        public double DefaultRate;
        public double MaxRate;      // MS/s, what is accepted
        public Width[] Widths;
        public int MaxTuners;       // that fit into the window at the usual rates
        public int DefaultTuners;
        public int DefaultGain = 28;       // dB, what the gain is set to for this radio
        public bool AllowAutomaticGain = true;       // the AGC of the radio may be switched on (not with an RTL-SDR: its gain steps are rough and its AGC is poor)
        public bool HasBoxInfo;     // the model, firmware and temperatures can be read (PlutoSDR over libiio)

        public const string DefaultId = "plutonet";

        private static readonly Width Sixteen = new Width { Name = "16 bit", Bits = 16 };
        private static readonly Width EightTezuka = new Width { Name = "8 bit (if the firmware offers it)", Bits = 8 };

        public static readonly WbSdrRadioProfile[] All = new WbSdrRadioProfile[]
        {
            new WbSdrRadioProfile
            {
                Id = "plutonet", Library = "pluto", Name = "PlutoSky / LibreSDR (network)", AddressLabel = "SDR IP address", DefaultAddress = "192.168.2.1",
                DefaultRate = 12, MaxRate = 16, OrangeAbove = 12, RedAbove = 16, Widths = new[] { Sixteen, EightTezuka },
                MaxTuners = 12, DefaultTuners = 4, HasBoxInfo = true
            },
            new WbSdrRadioProfile
            {
                Id = "plutousb", Library = "pluto", Name = "ADI Pluto (USB)", AddressLabel = "SDR IP address", DefaultAddress = "192.168.2.1",
                DefaultRate = 4, MaxRate = 6, OrangeAbove = 6, RedAbove = 6, Widths = new[] { Sixteen },     // confirmed with F5OEO: only 16 bit, and 6 MS/s is the end over USB
                MaxTuners = 4, DefaultTuners = 3, HasBoxInfo = true
            },
            new WbSdrRadioProfile
            {
                Id = "rtlsdr", Library = "rtlsdr", Name = "RTL-SDR (USB)", AddressLabel = "Device number", DefaultAddress = "0",
                DefaultRate = 2.4, MaxRate = 2.5, OrangeAbove = 2.4, RedAbove = 2.5,
                Widths = new[] { new Width { Name = "8 bit (the stick's own width)", Bits = 16 } },
                MaxTuners = 4, DefaultTuners = 2, DefaultGain = 10, AllowAutomaticGain = false
            },
            new WbSdrRadioProfile
            {
                Id = "rtltcp", Library = "rtltcp", Name = "RTL-SDR via rtl_tcp", AddressLabel = "rtl_tcp (host:port)", DefaultAddress = "127.0.0.1:1234",
                DefaultRate = 2.4, MaxRate = 2.5, OrangeAbove = 2.4, RedAbove = 2.5,
                Widths = new[] { new Width { Name = "8 bit (the stick's own width)", Bits = 16 } },
                MaxTuners = 4, DefaultTuners = 2, DefaultGain = 10, AllowAutomaticGain = false
            },
            new WbSdrRadioProfile
            {
                Id = "sdrplay", Library = "sdrplay", Name = "SDRplay RSP (RSP1B ...) - Experimental, pse feedb.", AddressLabel = "Device (empty: the first)", DefaultAddress = "",
                DefaultRate = 8, MaxRate = 10, OrangeAbove = 8, RedAbove = 10, Widths = new[] { Sixteen },
                MaxTuners = 6, DefaultTuners = 4   // gain in dB, 28 is about a third of its range
            },
            new WbSdrRadioProfile
            {
                Id = "airspy", Library = "airspy", Name = "Airspy R2 / Mini - Experimental, pse feedb.", AddressLabel = "Device (empty: the first)", DefaultAddress = "",
                DefaultRate = 10, MaxRate = 10, OrangeAbove = 10, RedAbove = 10, Widths = new[] { Sixteen },   // an R2 samples 10 or 2.5 MS/s, a Mini 6 or 3
                MaxTuners = 6, DefaultTuners = 4, DefaultGain = 7   // 21 steps, not dB: a third
            },
            new WbSdrRadioProfile
            {
                Id = "hackrf", Library = "hackrf", Name = "HackRF One - Experimental, pse feedb.", AddressLabel = "Serial (empty: the first)", DefaultAddress = "",
                DefaultRate = 10, MaxRate = 20, OrangeAbove = 10, RedAbove = 20,
                Widths = new[] { new Width { Name = "8 bit (the HackRF's own width)", Bits = 16 } },
                MaxTuners = 6, DefaultTuners = 4, DefaultGain = 34, AllowAutomaticGain = false   // LNA + VGA together, 0 to 102 dB: a third
            },
        };

        public static WbSdrRadioProfile Find(string id)
        {
            foreach (WbSdrRadioProfile profile in All)
                if (string.Equals(profile.Id, id, StringComparison.OrdinalIgnoreCase))
                    return profile;
            return All[0];
        }

        public Width WidthFor(int bits)
        {
            foreach (Width width in Widths)
                if (width.Bits == bits)
                    return width;
            return Widths[0];
        }

        public override string ToString()
        {
            return Name;
        }
    }
}
