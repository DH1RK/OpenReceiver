// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 DH1RK
using System.Collections.Generic;

namespace opentuner.MediaSources.WbSdr.Avm
{
    // The MER a signal needs (#556): where 90 % of the frames decode in plain noise, as AVM's receiver shows it behind its MER.
    // Taken from AVM's mer_thresholds.json (M0DTS, GPL-3.0, made 2026-10-21 by tools/make_mer_table.py), "mer_frame90" in dB.
    internal static class AvmThresholds
    {
        private static readonly Dictionary<string, double> Needed = new Dictionary<string, double>
        {
            { "A/10/QPSK", 3.1 }, { "A/10/16QAM", 6.3 }, { "A/10/32QAM", 9.5 },
            { "A/20/QPSK", 3.2 }, { "A/20/16QAM", 6.0 }, { "A/20/32QAM", 8.8 },
            { "A/40/QPSK", 3.4 }, { "A/40/16QAM", 6.4 }, { "A/40/32QAM", 8.6 },
            { "A/80/QPSK", 3.3 }, { "A/80/16QAM", 6.6 }, { "A/80/32QAM", 8.7 },
            { "A/160/QPSK", 3.5 }, { "A/160/16QAM", 7.1 }, { "A/160/32QAM", 9.5 },
            { "A/250/QPSK", 3.7 }, { "A/250/16QAM", 7.2 }, { "A/250/32QAM", 10.4 },
            { "B/10/QPSK", 3.0 }, { "B/10/16QAM", 5.9 }, { "B/10/32QAM", 9.1 },
            { "B/20/QPSK", 3.0 }, { "B/20/16QAM", 6.1 }, { "B/20/32QAM", 9.0 },
            { "B/40/QPSK", 3.0 }, { "B/40/16QAM", 6.3 }, { "B/40/32QAM", 9.4 },
            { "B/80/QPSK", 3.0 }, { "B/80/16QAM", 6.1 }, { "B/80/32QAM", 8.8 },
            { "B/160/QPSK", 3.0 }, { "B/160/16QAM", 5.9 }, { "B/160/32QAM", 9.0 },
            { "B/250/QPSK", 3.0 }, { "B/250/16QAM", 6.3 }, { "B/250/32QAM", 9.3 },
            { "C/10/QPSK", 2.9 }, { "C/10/16QAM", 5.9 }, { "C/10/32QAM", 9.0 },
            { "C/20/QPSK", 3.0 }, { "C/20/16QAM", 6.3 }, { "C/20/32QAM", 8.8 },
            { "C/40/QPSK", 3.0 }, { "C/40/16QAM", 6.3 }, { "C/40/32QAM", 8.9 },
            { "C/80/QPSK", 3.0 }, { "C/80/16QAM", 6.6 }, { "C/80/32QAM", 9.3 },
            { "C/160/QPSK", 3.0 }, { "C/160/16QAM", 6.4 }, { "C/160/32QAM", 8.5 },
            { "C/250/QPSK", 3.0 }, { "C/250/16QAM", 6.1 }, { "C/250/32QAM", 9.3 },
            { "D/10/QPSK", 3.2 }, { "D/10/16QAM", 5.7 }, { "D/10/32QAM", 8.6 },
            { "D/20/QPSK", 3.2 }, { "D/20/16QAM", 5.6 }, { "D/20/32QAM", 8.4 },
            { "D/40/QPSK", 3.3 }, { "D/40/16QAM", 5.6 }, { "D/40/32QAM", 8.6 },
            { "D/80/QPSK", 3.2 }, { "D/80/16QAM", 5.4 }, { "D/80/32QAM", 8.3 },
            { "D/160/QPSK", 3.3 }, { "D/160/16QAM", 5.3 }, { "D/160/32QAM", 7.9 },
            { "D/250/QPSK", 3.2 }, { "D/250/16QAM", 5.9 }, { "D/250/32QAM", 8.2 },
            { "SH/10/QPSK", 1.8 }, { "SH/10/8PSK", 5.3 }, { "SH/10/16PSK", 8.5 },
            { "SH/20/QPSK", 1.8 }, { "SH/20/8PSK", 5.0 }, { "SH/20/16PSK", 8.6 },
            { "SH/40/QPSK", 1.8 }, { "SH/40/8PSK", 4.9 }, { "SH/40/16PSK", 8.5 },
            { "VU/80/QPSK", 3.0 }, { "VU/80/16QAM", 6.9 }, { "VU/80/32QAM", 9.9 },
            { "VU/160/QPSK", 3.0 }, { "VU/160/16QAM", 7.0 }, { "VU/160/32QAM", 9.9 },
            { "VU/250/QPSK", 3.0 }, { "VU/250/16QAM", 7.0 }, { "VU/250/32QAM", 10.1 },
            { "S/10/QPSK", 2.0 }, { "S/10/8PSK", 5.1 },
            { "S/20/QPSK", 2.0 }, { "S/20/8PSK", 5.2 },
            { "S/40/QPSK", 1.9 }, { "S/40/8PSK", 5.1 },
        };

        public static double NeededMer(string mode, int width, string modulation) =>
            Needed.TryGetValue(mode + "/" + width + "/" + modulation, out double mer) ? mer : double.NaN;
    }
}
