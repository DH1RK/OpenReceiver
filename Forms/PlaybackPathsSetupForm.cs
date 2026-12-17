using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace opentuner.Utilities
{
    // Shown once at startup when a native playback dependency (ffmpeg shared build, libmpv) is
    // missing - guides the user to the right download page and lets them point Settings at the
    // extracted folder, instead of two silent MessageBox warnings that just point at SETUP.md.
    // "Skip" leaves the existing fallback behavior (bundled "ffmpeg\" folder / default DLL search
    // order) untouched, so someone who doesn't need video right now isn't blocked from starting.
    public class PlaybackPathsSetupForm : Form
    {
        private readonly TextBox _ffmpegPathBox = new TextBox();
        private readonly TextBox _libmpvPathBox = new TextBox();
        private readonly bool _showFfmpeg;
        private readonly bool _showLibmpv;

        public string FfmpegPath => _ffmpegPathBox.Text;
        public string LibmpvPath => _libmpvPathBox.Text;

        public PlaybackPathsSetupForm(string ffmpegPath, string libmpvPath, bool showFfmpeg, bool showLibmpv)
        {
            _showFfmpeg = showFfmpeg;
            _showLibmpv = showLibmpv;
            _ffmpegPathBox.Text = ffmpegPath;
            _libmpvPathBox.Text = libmpvPath;

            Text = "OpenReceiver - Playback Setup";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(560, 40);
            Font = new Font("Segoe UI Semibold", 9F);

            var intro = new Label
            {
                Text = "OpenReceiver needs one or more native playback libraries that can't be installed via NuGet\n" +
                       "(the exact build has to match this version of OpenReceiver). Point OpenReceiver at where you\n" +
                       "extracted them, or download them now - see SETUP.md for details. You can skip this and\n" +
                       "set it later under Settings > Playback Paths.",
                AutoSize = false,
                Location = new Point(12, 12),
                Size = new Size(536, 60)
            };
            Controls.Add(intro);

            int y = 80;

            if (_showFfmpeg)
            {
                y = AddPathRow(y, "ffmpeg (video/audio playback):",
                    "Shared build, e.g. ffmpeg-9.0.2-full_build-shared - folder with avcodec-*.dll etc.",
                    _ffmpegPathBox, "https://github.com/GyanD/codexffmpeg/releases/tag/9.0.2");
            }

            if (_showLibmpv)
            {
                y = AddPathRow(y, "libmpv (MPV player option):",
                    "Point at the folder containing libmpv-2.dll.",
                    _libmpvPathBox, "https://sourceforge.net/projects/mpv-player-windows/files/libmpv/");
            }

            var buttonSave = new FlexButton
            {
                Text = "Save && Continue",
                DialogResult = DialogResult.OK,
                Location = new Point(340, y + 8),
                Size = new Size(120, 28)
            };
            Controls.Add(buttonSave);

            var buttonSkip = new FlexButton
            {
                Text = "Skip for now",
                DialogResult = DialogResult.Cancel,
                Location = new Point(468, y + 8),
                Size = new Size(80, 28)
            };
            Controls.Add(buttonSkip);

            AcceptButton = buttonSave;
            CancelButton = buttonSkip;
            ClientSize = new Size(560, y + 48);
            DarkTheme.ApplyDialog(this);
        }

        private int AddPathRow(int y, string title, string hint, TextBox pathBox, string downloadUrl)
        {
            var titleLabel = new Label { Text = title, AutoSize = true, Location = new Point(12, y), Font = new Font(Font, FontStyle.Bold) };
            Controls.Add(titleLabel);

            var hintLabel = new Label { Text = hint, AutoSize = true, Location = new Point(12, y + 18) };
            Controls.Add(hintLabel);

            pathBox.Location = new Point(12, y + 38);
            pathBox.Size = new Size(340, 23);
            Controls.Add(pathBox);

            var browseButton = new FlexButton { Text = "Browse...", Location = new Point(358, y + 37), Size = new Size(80, 25) };
            browseButton.Click += (s, e) =>
            {
                using (var fbd = new FolderBrowserDialog { SelectedPath = pathBox.Text })
                {
                    if (fbd.ShowDialog() == DialogResult.OK)
                        pathBox.Text = fbd.SelectedPath + "\\";
                }
            };
            Controls.Add(browseButton);

            var downloadButton = new FlexButton { Text = "Download page", Location = new Point(444, y + 37), Size = new Size(104, 25) };
            downloadButton.Click += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo(downloadUrl) { UseShellExecute = true }); }
                catch (Exception ex) { MessageBox.Show("Could not open the browser: " + ex.Message); }
            };
            Controls.Add(downloadButton);

            return y + 70;
        }

        // The configured folder if it holds the FFmpeg libraries, else the bundled "ffmpeg\" next to the program.
        public static string FfmpegFolder(string path)
        {
            return HasFfmpeg(path) ? path : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"ffmpeg\");
        }

        private static bool HasFfmpeg(string path)
        {
            return !string.IsNullOrWhiteSpace(path) && Directory.Exists(path) && Directory.EnumerateFiles(path, "avcodec-*.dll").GetEnumerator().MoveNext();
        }

        // false only when neither the configured nor the bundled libraries are there: then the setup dialog is shown
        public static bool FfmpegPathValid(string path)
        {
            return HasFfmpeg(FfmpegFolder(path));
        }

        public static bool LibmpvPathValid(string path)
        {
            return (!string.IsNullOrWhiteSpace(path) && File.Exists(Path.Combine(path, "libmpv-2.dll")))
                || File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "libmpv-2.dll"));
        }
    }
}
