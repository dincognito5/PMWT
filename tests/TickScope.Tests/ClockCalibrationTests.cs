using System.Diagnostics;
using TickScope.Core.Analysis;
using TickScope.Core.Audio;
using TickScope.Core.Simulation;

namespace TickScope.Tests;

public class ClockCalibrationTests
{
    /// <summary>
    /// A microphone running <paramref name="micPpm"/> fast, a computer timer running 20 ppm slow, capture
    /// callbacks every 10 ms arriving up to 15 ms late, and time readings once a minute.
    /// </summary>
    private static ClockCalibrator Run(double micPpm, double minutes, double lostAtMinute = -1, double readingErrorMs = 2, double roundTripMs = 4)
    {
        var random = new Random(7);
        const int rate = 48000;
        double timerScale = 1 - 20e-6; // timer seconds per true second
        long Timer(double trueSeconds) => (long)(trueSeconds * timerScale * Stopwatch.Frequency);
        var calibrator = new ClockCalibrator(rate);

        double samplesPerTrueSecond = rate * (1 + micPpm * 1e-6), produced = 0;
        bool lost = false;
        for (int step = 1; step <= minutes * 6000; step++)
        {
            double t = step * 0.01;
            int count = (int)(t * samplesPerTrueSecond - produced);
            produced += count;
            if (!lost && lostAtMinute >= 0 && t >= lostAtMinute * 60)
            {
                lost = true;
                count -= rate * 30 / 1000; // 30 ms of samples never arrive
            }
            calibrator.AddSamples(Timer(t + random.NextDouble() * 0.015), count);
            if (step % 6000 == 0 || step == 1)
                calibrator.AddReference(new TimeReference(Timer(t), 3_900_000_000 + t + (random.NextDouble() - 0.5) * 2 * readingErrorMs / 1000, roundTripMs / 2000));
        }
        return calibrator;
    }

    [Theory]
    [InlineData(45.0)]
    [InlineData(-30.0)]
    [InlineData(0.0)]
    public void Measures_the_microphone_clock_against_true_time(double micPpm)
    {
        // Exact time readings: the samples are matched to them almost perfectly despite the callback jitter.
        Assert.InRange(Run(micPpm, 20, readingErrorMs: 0).Estimate()!.Ppm, micPpm - 0.1, micPpm + 0.1);

        // Readings scattering ±2 ms: the error stays within the uncertainty reported.
        var estimate = Run(micPpm, 20).Estimate()!;
        Assert.InRange(estimate.Ppm, micPpm - estimate.UncertaintyPpm, micPpm + estimate.UncertaintyPpm);
        Assert.InRange(estimate.Minutes, 19, 21);
        // From the readings' scatter (±2 ms) over 20 minutes.
        Assert.InRange(estimate.UncertaintyPpm, 1.0, 4.0);
    }

    /// <summary>
    /// A slow connection (110 ms round trips, as measured from this PC) with a steady delay: the delay cancels out
    /// of the rate, and the uncertainty comes from how much the readings wander, not from the round trip.
    /// </summary>
    [Fact]
    public void A_slow_but_steady_connection_still_gives_a_tight_result()
    {
        var estimate = Run(45, 20, readingErrorMs: 0.3, roundTripMs: 110).Estimate()!;
        Assert.InRange(estimate.Ppm, 44.5, 45.5);
        Assert.True(estimate.UncertaintySecPerDay < 0.1, $"±{estimate.UncertaintySecPerDay:F2} s/day");
    }

    [Fact]
    public void Lost_samples_are_noticed_and_do_not_skew_the_result()
    {
        var calibrator = Run(45, 20, lostAtMinute: 5);
        Assert.Equal(1, calibrator.Dropouts);
        Assert.InRange(calibrator.Estimate()!.Ppm, 45 - calibrator.Estimate()!.UncertaintyPpm, 45 + calibrator.Estimate()!.UncertaintyPpm);
    }

    [Fact]
    public void No_estimate_before_two_readings_a_minute_apart()
    {
        Assert.Null(Run(45, 0.5).Estimate());
    }

    /// <summary>A microphone clock 100 ppm fast makes a watch read 8.64 s/day slow; the correction puts that back.</summary>
    [Fact]
    public void Rate_is_corrected_for_the_microphone_clock()
    {
        var generator = new WatchSignalGenerator(48000, new SimulatedWatch { RateSecPerDay = 5 });
        var samples = new float[48000 * 20];
        generator.Generate(samples);
        double Rate(double ppm)
        {
            var analyzer = new BeatAnalyzer(48000, new AnalyzerSettings { Bph = 28800, IntegrationSeconds = 10, ClockErrorPpm = ppm });
            analyzer.Process(samples);
            return analyzer.GetResult()!.RateSecPerDay;
        }
        Assert.InRange(Rate(100) - Rate(0), 8.6, 8.7);

        // The trace (deviation from a perfect watch) gets the same correction: its slope matches the rate.
        var corrected = new BeatAnalyzer(48000, new AnalyzerSettings { Bph = 28800, IntegrationSeconds = 10, ClockErrorPpm = 100 });
        corrected.Process(samples);
        var ticks = corrected.GetBeatsSince(0).Where(b => !b.IsTock && b.Sequence == corrected.Sequence).ToList();
        double slope = (ticks[^1].DeviationMs - ticks[0].DeviationMs) / 1000 / (ticks[^1].Time - ticks[0].Time) * 86400;
        Assert.InRange(slope, corrected.GetResult()!.RateSecPerDay - 0.3, corrected.GetResult()!.RateSecPerDay + 0.3);
    }
}
