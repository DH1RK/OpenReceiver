using System;
using System.IO;
using System.Media;
using System.Text;
using Serilog;

namespace opentuner.Utilities
{
    // The sound of the chat keyword alert (#381): a built-in chord, or a WAV file of the user, at its own volume.
    // The volume is applied to the samples, Windows' mixer still works on top of it.
    public static class AlertSound
    {
        private static SoundPlayer _player;     // held while it plays

        public static void Play(string wav_file, int volume)
        {
            try
            {
                byte[] wave = null;
                if (!string.IsNullOrWhiteSpace(wav_file))
                {
                    if (File.Exists(wav_file))
                        wave = Scale(File.ReadAllBytes(wav_file), volume);
                    else
                        Log.Warning("Alert sound: file not found: " + wav_file);
                }
                if (wave == null)
                    wave = Tone(volume);

                _player?.Stop();
                _player = new SoundPlayer(new MemoryStream(wave));
                _player.Play();
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Alert sound: not played");
            }
        }

        // a chord of stacked fourths (D5, G5, C6) that dies away, 16 bit mono
        private static byte[] Tone(int volume)
        {
            const int rate = 44100;
            double[] frequencies = { 587.33, 783.99, 1046.50 };
            int samples = rate * 800 / 1000, attack = rate * 8 / 1000, release = rate * 20 / 1000;
            double amplitude = 30000.0 * Math.Max(0, Math.Min(100, volume)) / 100.0;

            var stream = new MemoryStream();
            var writer = new BinaryWriter(stream);
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + samples * 2);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);     // PCM
            writer.Write((short)1);     // mono
            writer.Write(rate);
            writer.Write(rate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(samples * 2);
            for (int i = 0; i < samples; i++)
            {
                double time = i / (double)rate;
                double envelope = Math.Min(1.0, i / (double)attack) * Math.Exp(-3.5 * time) * Math.Min(1.0, (samples - 1 - i) / (double)release);
                double sum = 0;
                foreach (double frequency in frequencies)
                    sum += Math.Sin(2 * Math.PI * frequency * time);
                writer.Write((short)(amplitude * envelope * sum / frequencies.Length));
            }
            writer.Flush();
            return stream.ToArray();
        }

        // the 16 bit samples of a PCM file scaled by the volume; another format is played as it is
        private static byte[] Scale(byte[] wave, int volume)
        {
            if (wave.Length < 44 || Encoding.ASCII.GetString(wave, 0, 4) != "RIFF")
                return wave;

            bool pcm16 = false;
            for (int position = 12; position + 8 <= wave.Length; )
            {
                string id = Encoding.ASCII.GetString(wave, position, 4);
                int length = BitConverter.ToInt32(wave, position + 4);
                if (length < 0)
                    break;
                if (id == "fmt " && position + 24 <= wave.Length)
                    pcm16 = BitConverter.ToInt16(wave, position + 8) == 1 && BitConverter.ToInt16(wave, position + 22) == 16;
                if (id == "data" && pcm16)
                {
                    int end = (int)Math.Min(wave.Length, (long)position + 8 + length);
                    double gain = Math.Max(0, Math.Min(100, volume)) / 100.0;
                    for (int i = position + 8; i + 1 < end; i += 2)
                    {
                        short sample = (short)(BitConverter.ToInt16(wave, i) * gain);
                        wave[i] = (byte)sample;
                        wave[i + 1] = (byte)(sample >> 8);
                    }
                }
                position += 8 + length + (length & 1);
            }
            return wave;
        }
    }
}
