// Copyright (C) 2026 Ruediger Kolb (DH1RK)
// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text.RegularExpressions;

namespace opentuner
{
    // The folders for snapshots and videos (#424). Stored: empty = "Screenshots\" / "Videos\" next to the program,
    // relative = inside the program folder, else absolute. So copied settings follow the program to its new folder.
    internal static class MediaFolders
    {
        private static string Base => AppDomain.CurrentDomain.BaseDirectory;

        public static string Full(string stored, string standard)
        {
            try
            {
                return WithSlash(Path.GetFullPath(string.IsNullOrWhiteSpace(stored) ? standard : stored, Base));
            }
            catch (Exception)
            {
                return stored;      // not a usable path: the caller reports that the folder cannot be created
            }
        }

        public static string Store(string path, string standard)
        {
            if (string.IsNullOrWhiteSpace(path))
                return "";

            try
            {
                string full = WithSlash(Path.GetFullPath(path, Base));
                if (Same(full, Base) || Same(full, Full("", standard)))
                    return "";

                // the standard folder of another copy of the program (settings taken over from an older release)
                DirectoryInfo folder = new DirectoryInfo(full.TrimEnd('\\'));
                if (folder.Parent != null && Same(folder.Name, standard) && IsProgramFolder(folder.Parent))
                    return "";

                return full.StartsWith(Base, StringComparison.OrdinalIgnoreCase) ? full.Substring(Base.Length) : full;
            }
            catch (Exception)
            {
                return path;
            }
        }

        private static bool IsProgramFolder(DirectoryInfo folder)
        {
            return Regex.IsMatch(folder.Name, "^(opentuner|openreceiver)-.*win-x64$", RegexOptions.IgnoreCase)
                || File.Exists(Path.Combine(folder.FullName, "opentuner.exe"))
                || File.Exists(Path.Combine(folder.FullName, "OpenReceiver.exe"));
        }

        private static string WithSlash(string path) => path.EndsWith("\\") ? path : path + "\\";

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
