// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 DH1RK
using System;
using System.IO;
using Serilog;

namespace opentuner.MediaSources.WbSdr.Avm
{
    // AVM's receiver sends the points of its constellation only while a file "avm_constellation" is in the TEMP folder (#556).
    // The switch holds for every AVM receiver of this user, AVM's own window included: only a file written here is removed.
    internal static class AvmConstellation
    {
        private const string Mark = "OpenReceiver";
        private const int MaxPoints = 1024;         // what the Expert tab keeps

        private static string FlagFile => Path.Combine(Environment.GetEnvironmentVariable("TEMP") ?? ".", "avm_constellation");

        public static void SwitchOn()
        {
            try
            {
                if (!File.Exists(FlagFile))
                    File.WriteAllText(FlagFile, Mark);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Log.Warning("AVM constellation: " + ex.Message);
            }
        }

        public static void SwitchOff()
        {
            try
            {
                if (File.Exists(FlagFile) && File.ReadAllText(FlagFile) == Mark)
                    File.Delete(FlagFile);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Log.Warning("AVM constellation: " + ex.Message);
            }
        }

        // AVM's line holds the points as base64 of float pairs. As the Expert tab takes them: signed bytes, unit mean power at 50.
        public static byte[,] Parse(string base64)
        {
            byte[] raw;
            try
            {
                raw = Convert.FromBase64String(base64.Trim());
            }
            catch (FormatException)
            {
                return null;
            }

            int count = raw.Length / 8;
            double power = 0;
            for (int n = 0; n < count; n++)
            {
                float i = BitConverter.ToSingle(raw, n * 8), q = BitConverter.ToSingle(raw, n * 8 + 4);
                power += i * i + q * q;
            }
            if (!(power > 0) || double.IsInfinity(power))
                return null;

            double scale = 50 / Math.Sqrt(power / count);
            var points = new byte[Math.Min(count, MaxPoints), 2];
            for (int n = 0; n < points.GetLength(0); n++)
            {
                int at = (int)((long)n * count / points.GetLength(0)) * 8;
                for (int k = 0; k < 2; k++)
                    points[n, k] = unchecked((byte)(sbyte)Math.Clamp(Math.Round(BitConverter.ToSingle(raw, at + 4 * k) * scale), -127, 127));
            }
            return points;
        }
    }
}
