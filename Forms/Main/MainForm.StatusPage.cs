using opentuner.ExtraFeatures.BATCSpectrum;
using opentuner.ExtraFeatures.StatusPage;
using opentuner.Utilities;
using System;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace opentuner
{
    // The info line as a web page for OBS (#504): the server asks for a picture, it is drawn on the UI thread.
    public partial class MainForm
    {
        private StatusPageServer _status_page;
        private static byte[] _status_page_empty;

        // at the start and after the Main Settings were saved: on, off or another port
        private void ApplyStatusPage()
        {
            if (_status_page != null && (!_settings.status_page_enabled || _status_page.Port != _settings.status_page_port))
                StopStatusPage();

            if (!_settings.status_page_enabled || _status_page != null)
                return;

            var server = new StatusPageServer(StatusPagePicture);
            if (server.Start(_settings.status_page_port))
                _status_page = server;
        }

        private void StopStatusPage()
        {
            _status_page?.Stop();
            _status_page = null;
        }

        // any thread
        private byte[] StatusPagePicture(NameValueCollection query)
        {
            try
            {
                var drawing = BeginInvoke(new Func<byte[]>(() => DrawStatusPagePicture(query)));
                if (drawing.AsyncWaitHandle.WaitOne(2000))
                    return (byte[])EndInvoke(drawing);
            }
            catch (InvalidOperationException) { }   // the window is closing
            return EmptyPicture();
        }

        // the tuner which feeds this output (0 based), -1 if it is free, not ticked or there is no output list
        private int OutputTuner(int output, int count)
        {
            if (!_settings.udp_output_list || output < 0 || output >= _settings.udp_output_on.Length || !_settings.udp_output_on[output])
                return -1;

            int tuner = _settings.udp_output_tuner[output];
            return tuner >= 0 && tuner < count ? tuner : -1;
        }

        // tuner=N (1 based) shows that tuner, output=N the tuner which feeds that fixed UDP output (#520), own the one which
        // receives the own callsign; without them the one which streams by UDP (output list: the one of the first output). width = width of the whole line in pixels (else as wide as its text), scale = 1 to 4 for a sharp enlarged
        // line. Nothing to show: one clear pixel.
        private byte[] DrawStatusPagePicture(NameValueCollection query)
        {
            int count = videoSource != null ? Math.Min(videoSource.GetVideoSourceCount(), info_display.Count) : 0;

            int tuner = -1;
            if (int.TryParse(query["tuner"], out int wanted))
                tuner = wanted >= 1 && wanted <= count ? wanted - 1 : -1;
            else if (int.TryParse(query["output"], out int output))
                tuner = OutputTuner(output - 1, count);
            else if ((query.GetValues(null)?.Contains("own") == true))
                tuner = OwnSignalTuner(count);
            else if (_settings.udp_output_list)
                for (int i = 0; i < _settings.udp_output_on.Length && tuner < 0; i++)
                    tuner = OutputTuner(i, count);
            else
                for (int i = 0; i < count && tuner < 0; i++)
                    if (videoSource.IsUdpStreaming(i) == true)
                        tuner = i;

            StreamInfoContainer info = tuner >= 0 ? info_display[tuner] : null;
            if (info == null || !info.HasData)
                return EmptyPicture();

            int.TryParse(query["width"], out int width);
            int.TryParse(query["scale"], out int scale);
            scale = Math.Max(1, Math.Min(4, scale));

            float dpi = info.DeviceDpi;
            int height = info.LineHeight;
            int badge = height;     // the symbol of the tuner, as over its video
            int line = width > 0 ? Math.Max(200, Math.Min(4000, width)) - badge : info.NaturalWidth();

            using (var picture = new Bitmap((badge + line) * scale, height * scale, PixelFormat.Format32bppArgb))
            {
                // the fonts are given in points and follow the resolution; everything is enlarged by the transformation alone
                picture.SetResolution(dpi, dpi);
                using (Graphics g = Graphics.FromImage(picture))
                {
                    g.ScaleTransform(scale, scale);
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.FillRectangle(Brushes.Black, 0, 0, badge + line, height);
                    TunerMarker.DrawNumber(g, tuner, new PointF(badge / 2f, height / 2f), true, null, videoSource.IsHardwareTuner(tuner));
                    g.TranslateTransform(badge, 0);
                    info.PaintPicture(g, line);
                }
                using (var bytes = new MemoryStream())
                {
                    picture.Save(bytes, ImageFormat.Png);
                    return bytes.ToArray();
                }
            }
        }

        // the first locked tuner whose station name carries the own callsign, -1 = none
        private int OwnSignalTuner(int count)
        {
            string call = (_settings.status_page_callsign ?? "").Trim();
            for (int i = 0; i < count && call.Length > 0; i++)
                if (info_display[i] != null && info_display[i].ReceivesStation(call))
                    return i;
            return -1;
        }

        private static byte[] EmptyPicture()
        {
            if (_status_page_empty == null)
            {
                using (var pixel = new Bitmap(1, 1, PixelFormat.Format32bppArgb))
                using (var bytes = new MemoryStream())
                {
                    pixel.Save(bytes, ImageFormat.Png);
                    _status_page_empty = bytes.ToArray();
                }
            }
            return _status_page_empty;
        }
    }
}
