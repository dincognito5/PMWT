using System.Text;

namespace TickScope.Core.Audio;

/// <summary>Mono 32-bit float WAV files, for saving what the microphone heard.</summary>
public static class WavFile
{
    public static void Write(string path, ReadOnlySpan<float> samples, int sampleRate)
    {
        using var w = new BinaryWriter(File.Create(path));
        int dataBytes = samples.Length * 4;
        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(36 + dataBytes);
        w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16);                // fmt chunk size
        w.Write((short)3);          // IEEE float
        w.Write((short)1);          // mono
        w.Write(sampleRate);
        w.Write(sampleRate * 4);    // bytes per second
        w.Write((short)4);          // bytes per frame
        w.Write((short)32);         // bits per sample
        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(dataBytes);
        foreach (float s in samples) w.Write(s);
    }

    /// <summary>Reads a PCM (16-bit) or float (32-bit) WAV file, keeping the first channel.</summary>
    public static (float[] Samples, int SampleRate) Read(string path)
    {
        var b = File.ReadAllBytes(path);
        int pos = 12, rate = 0, bits = 0, channels = 1;
        while (pos + 8 <= b.Length)
        {
            string id = Encoding.ASCII.GetString(b, pos, 4);
            int len = BitConverter.ToInt32(b, pos + 4);
            if (id == "fmt ")
            {
                channels = BitConverter.ToInt16(b, pos + 10);
                rate = BitConverter.ToInt32(b, pos + 12);
                bits = BitConverter.ToInt16(b, pos + 22);
            }
            else if (id == "data")
            {
                int frame = channels * bits / 8, n = Math.Min(len, b.Length - pos - 8) / frame;
                var s = new float[n];
                for (int i = 0; i < n; i++)
                {
                    int o = pos + 8 + i * frame;
                    s[i] = bits == 32 ? BitConverter.ToSingle(b, o) : BitConverter.ToInt16(b, o) / 32768f;
                }
                return (s, rate);
            }
            pos += 8 + len + (len & 1);
        }
        throw new InvalidDataException("WAV file has no data chunk.");
    }
}
