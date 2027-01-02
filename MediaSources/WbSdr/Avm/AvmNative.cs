// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 DH1RK
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace opentuner.MediaSources.WbSdr.Avm
{
    // avm.dll: the receiver, deframer and picture decoder of AVM, the audio/video modem by M0DTS (https://github.com/m0dts/avm,
    // GPL-3.0). The DLL is in the avm\ folder next to the program (#556).
    internal static class AvmNative
    {
        private const string Library = "avm.dll";

        // events of the deframer (framing.cpp)
        public const int EvAudioConfig = 1;     // [profile id: 0 Opus, 1 Codec2 3200][2 byte slot length]
        public const int EvAudioPacket = 2;
        public const int EvVideoConfig = 3;     // [w][h][fps * 1000] (2 bytes each) + codec tag
        public const int EvVideoPacket = 4;
        public const int EvStationId = 5;
        public const int EvMessage = 7;         // [4 byte time stamp][UTF-8 text]

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void DataCallback(IntPtr user, IntPtr data, UIntPtr bytes);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void LineCallback(IntPtr user, IntPtr line);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void DoneCallback(IntPtr user);

        [StructLayout(LayoutKind.Sequential)]
        public struct Callbacks
        {
            public DataCallback data;
            public LineCallback log;
            public DoneCallback done;
            public IntPtr user;
        }

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr avm_rx_create(int argc, IntPtr[] argv, ref Callbacks callbacks);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern void avm_rx_push(IntPtr rx, float[] iq, UIntPtr bytes);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern void avm_rx_destroy(IntPtr rx);

        // the net bit rate of a mode, in bit/s (0: no such mode)
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern double avm_link_bitrate([MarshalAs(UnmanagedType.LPStr)] string mode, double occupancy,
            [MarshalAs(UnmanagedType.LPStr)] string modulation, [MarshalAs(UnmanagedType.LPStr)] string fec, int fragment_bytes, double gap_ms);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr df_create(int fragment_size);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern void df_free(IntPtr df);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int df_push(IntPtr df, byte[] block, int length, double now);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int df_event_type(IntPtr df, int i);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int df_event_len(IntPtr df, int i);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern void df_event_data(IntPtr df, int i, byte[] output);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr wvt_create_auto(long w, long h, long frame_bytes, double leak, long refresh_frames, int adaptive,
                                                    int motion, int block_motion);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int wvt_decode(IntPtr codec, byte[] packet, long length, byte[] y, byte[] u, byte[] v);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern void wvt_free(IntPtr codec);

        private static IntPtr _handle;

        // false: why says what is wrong
        public static bool TryLoad(out string why)
        {
            why = null;
            if (_handle != IntPtr.Zero)
                return true;

            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "avm", Library);
            if (!File.Exists(path))
                why = "The AVM library is missing: " + path;
            else if (!NativeLibrary.TryLoad(path, out _handle))
                why = "The AVM library cannot be loaded: " + path;

            return why == null;
        }
    }
}
