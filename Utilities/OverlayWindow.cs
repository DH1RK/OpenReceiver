using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace opentuner.Utilities
{
    // A child control that lies half transparent over the video (#525). The video is a window of its own (MPV, VLC, Flyleaf),
    // so painting with alpha does not work: the control becomes a layered window, which Windows blends over the picture.
    public static class OverlayWindow
    {
        public const int WS_EX_LAYERED = 0x00080000;
        public const int MinOpacity = 30;

        // percent, 100 = not transparent; set from the settings before the video fields are built and after Save
        public static int Opacity = 75;

        public static void Apply(Control control)
        {
            if (!control.IsHandleCreated)
                return;

            int percent = Math.Max(MinOpacity, Math.Min(100, Opacity));
            SetLayeredWindowAttributes(control.Handle, 0, (byte)(255 * percent / 100), LWA_ALPHA);
        }

        // height of the info line lying over the top of this video, 0 if there is none
        public static int TopInset(Control video)
        {
            if (video.Parent != null)
            {
                foreach (Control c in video.Parent.Controls)
                {
                    if (c is StreamInfoContainer && c.Visible && Equals(c.Tag, video.Tag))
                        return c.Height;
                }
            }

            return 0;
        }

        private const uint LWA_ALPHA = 2;

        [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
    }
}
