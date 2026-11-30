using TickScope.Core.Analysis;
using TickScope.Core.Simulation;

namespace TickScope.Tests;

public class BeatAnalyzerTests
{
    private const int SampleRate = 48000;

    private static BeatAnalyzer Run(SimulatedWatch watch, AnalyzerSettings settings, double seconds, int seed = 7)
    {
        var generator = new WatchSignalGenerator(SampleRate, watch, seed);
        var analyzer = new BeatAnalyzer(SampleRate, settings);
        var buffer = new float[480];
        for (int k = 0; k < seconds * SampleRate / buffer.Length; k++)
        {
            generator.Generate(buffer);
            analyzer.Process(buffer);
        }
        return analyzer;
    }

    [Theory]
    [InlineData(18000, 52, 12.0, 0.8, 250)]
    [InlineData(21600, 53, -7.5, 0.3, 230)]
    [InlineData(28800, 52, 3.0, 1.5, 290)]
    [InlineData(36000, 50, -20.0, 0.2, 300)]
    public void Measures_simulated_watch_with_auto_bph(int bph, double lift, double rate, double beatError, double amplitude)
    {
        var watch = new SimulatedWatch
        {
            Bph = bph, LiftAngle = lift, RateSecPerDay = rate, BeatErrorMs = beatError, Amplitude = amplitude,
        };
        var analyzer = Run(watch, new AnalyzerSettings { LiftAngle = lift, IntegrationSeconds = 10 }, 20);

        Assert.Equal(bph, analyzer.Bph);
        Assert.Equal(AnalyzerState.Locked, analyzer.State);
        var r = analyzer.GetResult();
        Assert.NotNull(r);
        Assert.InRange(r.RateSecPerDay, rate - 1.0, rate + 1.0);
        Assert.InRange(r.BeatErrorMs, beatError - 0.1, beatError + 0.1);
        Assert.InRange(r.Amplitude, amplitude - 10, amplitude + 10);
    }

    [Fact]
    public void Fixed_bph_tolerates_noise()
    {
        var watch = new SimulatedWatch { Bph = 28800, RateSecPerDay = -4, BeatErrorMs = 0.6, Amplitude = 260, Noise = 0.04 };
        var analyzer = Run(watch, new AnalyzerSettings { Bph = 28800, LiftAngle = 52 }, 15);

        var r = analyzer.GetResult();
        var beats = analyzer.GetBeatsSince(0);
        Assert.True(r != null, $"state {analyzer.State}, beats {beats.Count}, seq {analyzer.Sequence}, " +
            string.Join(" ", beats.TakeLast(10).Select(b => $"{b.Time:F4}/{b.Index}/{b.LiftTimeMs:F2}")));
        Assert.True(r.RateSecPerDay is > -6 and < -2, r.ToString() + " seq " + analyzer.Sequence + " " +
            string.Join(" ", beats.TakeLast(12).Select(b => $"{b.Time:F4}/{b.Index}/{b.DeviationMs:F3}")));
        Assert.InRange(r.BeatErrorMs, 0.4, 0.8);
        Assert.InRange(r.Amplitude, 245, 275);
    }

    [Theory]
    [InlineData(18.0)]
    [InlineData(5.0)]
    public void Recovers_from_lost_audio(double lostMs)
    {
        var watch = new SimulatedWatch { Bph = 28800, RateSecPerDay = 6, BeatErrorMs = 0.5, Amplitude = 280 };
        var generator = new WatchSignalGenerator(SampleRate, watch, 11);
        var analyzer = new BeatAnalyzer(SampleRate, new AnalyzerSettings { Bph = 28800, LiftAngle = 52, IntegrationSeconds = 10 });
        var buffer = new float[480];
        for (int k = 0; k < 12 * 100; k++)
        {
            generator.Generate(buffer);
            analyzer.Process(buffer);
        }
        generator.Generate(new float[(int)(lostMs / 1000 * SampleRate)]); // samples the analyzer never sees
        for (int k = 0; k < 14 * 100; k++)
        {
            generator.Generate(buffer);
            analyzer.Process(buffer);
        }

        Assert.Equal(1, analyzer.TimingBreaks);
        var r = analyzer.GetResult();
        Assert.NotNull(r);
        Assert.InRange(r.RateSecPerDay, 5, 7);
        Assert.InRange(r.BeatErrorMs, 0.4, 0.6);
    }

    [Fact]
    public void Silence_produces_no_result()
    {
        var watch = new SimulatedWatch { Amplitude = 0.0001 }; // no usable beats
        var analyzer = new BeatAnalyzer(SampleRate, new AnalyzerSettings());
        var rng = new Random(3);
        var buffer = new float[480];
        for (int k = 0; k < 500; k++)
        {
            for (int i = 0; i < buffer.Length; i++) buffer[i] = (float)((rng.NextDouble() - 0.5) * 0.01);
            analyzer.Process(buffer);
        }
        Assert.Null(analyzer.GetResult());
        Assert.Null(analyzer.Bph);
    }

    [Theory]
    [InlineData(0.008, 52, 28800, 259.1)]
    [InlineData(0.0104, 52, 28800, 199.5)]
    public void Amplitude_formula(double lift, double liftAngle, int bph, double expected)
    {
        Assert.Equal(expected, WatchMath.AmplitudeFromLiftTime(lift, liftAngle, bph), 0);
        Assert.Equal(lift, WatchMath.LiftTimeFromAmplitude(WatchMath.AmplitudeFromLiftTime(lift, liftAngle, bph), liftAngle, bph), 6);
    }
}
