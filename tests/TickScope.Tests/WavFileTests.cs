using TickScope.Core.Audio;

namespace TickScope.Tests;

public class WavFileTests
{
    [Fact]
    public void WrittenFileReadsBack()
    {
        string path = Path.Combine(Path.GetTempPath(), $"tickscope-wav-{Guid.NewGuid():N}.wav");
        try
        {
            var samples = Enumerable.Range(0, 4800).Select(i => (float)Math.Sin(i * 0.1) * 0.5f).ToArray();
            WavFile.Write(path, samples, 48000);
            Assert.Equal(44 + samples.Length * 4, new FileInfo(path).Length);
            var (read, rate) = WavFile.Read(path);
            Assert.Equal(48000, rate);
            Assert.Equal(samples, read);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
