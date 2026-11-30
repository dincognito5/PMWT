using TickScope.Core.Audio;
using TickScope.Core.Simulation;

namespace TickScope.Tests;

public class SignalQualityTests
{
    private static double Measure(double noise, float gain)
    {
        var generator = new WatchSignalGenerator(48000, new SimulatedWatch { Noise = noise });
        var buffer = new float[48000 * 4];
        generator.Generate(buffer);
        for (int i = 0; i < buffer.Length; i++) buffer[i] *= gain;
        var quality = new SignalQuality();
        quality.Process(buffer, 48000);
        return quality.Read();
    }

    [Fact]
    public void Clear_beats_rate_good_and_buried_beats_poor()
    {
        Assert.Equal(SignalRating.Good, SignalQuality.Rate(Measure(0.002, 1)));
        Assert.Equal(SignalRating.Poor, SignalQuality.Rate(Measure(0.05, 1)));
    }

    /// <summary>More gain raises the beats and the background alike, so it cannot improve the rating.</summary>
    [Fact]
    public void Gain_does_not_change_the_ratio()
    {
        double quiet = Measure(0.01, 0.25f), loud = Measure(0.01, 4);
        Assert.InRange(loud / quiet, 0.95, 1.05);
    }

    [Fact]
    public void Nothing_is_reported_before_a_second_of_input()
    {
        var quality = new SignalQuality();
        quality.Process(new float[24000], 48000);
        Assert.True(double.IsNaN(quality.Read()));
        Assert.Equal(SignalRating.Unknown, SignalQuality.Rate(quality.Read()));
    }
}
