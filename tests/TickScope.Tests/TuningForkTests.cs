using TickScope.Core.Analysis;
using TickScope.Core.Reports;
using TickScope.Core.Simulation;

namespace TickScope.Tests;

public class TuningForkTests
{
    private const int Rate = 48000;

    private static float[] Hum(SimulatedWatch watch, double seconds, int seed = 1)
    {
        var samples = new float[(int)(seconds * Rate)];
        new WatchSignalGenerator(Rate, watch, seed).Generate(samples);
        return samples;
    }

    private static TuningForkAnalyzer Analyze(float[] samples, int hz = 360, double clockPpm = 0)
    {
        var analyzer = (TuningForkAnalyzer)WatchAnalyzer.Create(Rate, new AnalyzerSettings
        {
            Bph = WatchMath.ForkBph(hz), IntegrationSeconds = 20, ClockErrorPpm = clockPpm,
        });
        analyzer.Process(samples);
        return analyzer;
    }

    [Theory]
    [InlineData(360, 4.0)]
    [InlineData(360, -12.5)]
    [InlineData(300, 2.0)]
    [InlineData(480, -1.0)]
    public void Measures_the_rate_from_the_hum(int hz, double rate)
    {
        var watch = new SimulatedWatch { Bph = WatchMath.ForkBph(hz), RateSecPerDay = rate, Noise = 0.05 };
        var analyzer = Analyze(Hum(watch, 25), hz);
        var r = analyzer.GetResult();
        Assert.NotNull(r);
        Assert.True(r.TuningFork && r.RateOnly);
        Assert.InRange(r.RateSecPerDay, rate - 0.1, rate + 0.1);
        Assert.InRange(r.FrequencyHz, hz * (1 + rate / 86400) - 0.0005, hz * (1 + rate / 86400) + 0.0005);
        Assert.Equal(0, analyzer.TimingBreaks);
    }

    /// <summary>The trace is time gained: a fork 4 s/day fast gains 4/86400 s every second.</summary>
    [Fact]
    public void Trace_rises_with_the_time_gained()
    {
        var analyzer = Analyze(Hum(new SimulatedWatch { Bph = WatchMath.ForkBph(360), RateSecPerDay = 8.64 }, 12));
        var points = analyzer.GetBeatsSince(0);
        double slope = (points[^1].DeviationMs - points[0].DeviationMs) / (points[^1].Time - points[0].Time);
        Assert.InRange(slope, 0.095, 0.105); // 0.1 ms per second
    }

    [Fact]
    public void Follows_the_clearest_harmonic()
    {
        var watch = new SimulatedWatch { Bph = WatchMath.ForkBph(360), RateSecPerDay = 3, Noise = 0.05, ForkHarmonics = [0.005, 0.02, 0.3, 0.05] };
        var analyzer = Analyze(Hum(watch, 20));
        Assert.Equal(3, analyzer.Harmonic);
        Assert.InRange(analyzer.GetResult()!.RateSecPerDay, 2.9, 3.1);
    }

    [Fact]
    public void Hears_no_tone_without_the_watch()
    {
        var watch = new SimulatedWatch { Bph = WatchMath.ForkBph(360), Noise = 0.05, ForkHarmonics = [] };
        var analyzer = Analyze(Hum(watch, 10));
        Assert.Equal(AnalyzerState.Listening, analyzer.State);
        Assert.Null(analyzer.GetResult());
        Assert.Null(analyzer.Harmonic);
    }

    [Fact]
    public void Starts_a_new_trace_when_the_hum_comes_back()
    {
        var watch = new SimulatedWatch { Bph = WatchMath.ForkBph(360), RateSecPerDay = 5, Noise = 0.05 };
        var samples = Hum(watch, 30);
        Array.Clear(samples, 10 * Rate, 3 * Rate); // watch lifted off the stand for 3 s
        var analyzer = Analyze(samples);
        Assert.Equal(1, analyzer.TimingBreaks);
        Assert.Equal(AnalyzerState.Locked, analyzer.State);
        Assert.InRange(analyzer.GetResult()!.RateSecPerDay, 4.9, 5.1);
    }

    /// <summary>A microphone clock 100 ppm fast makes the hum sound 100 ppm low, i.e. 8.64 s/day slow.</summary>
    [Fact]
    public void Rate_is_corrected_for_the_microphone_clock()
    {
        var samples = Hum(new SimulatedWatch { Bph = WatchMath.ForkBph(360), RateSecPerDay = 2 }, 20);
        Assert.InRange(Analyze(samples, clockPpm: 100).GetResult()!.RateSecPerDay - Analyze(samples).GetResult()!.RateSecPerDay, 8.6, 8.7);
    }

    [Theory]
    [InlineData("360 Hz", 2_592_000)]
    [InlineData("360 Hz tuning fork", 2_592_000)]
    [InlineData("300hz", 2_160_000)]
    [InlineData("28800", 28800)]
    public void Beat_rates_parse(string text, int bph)
    {
        Assert.True(WatchMath.TryParseBeatRate(text, out int parsed));
        Assert.Equal(bph, parsed);
    }

    [Theory]
    [InlineData("2592000")] // a fork must be given in Hz
    [InlineData("50 Hz")]
    [InlineData("100")]
    public void Bad_beat_rates_are_refused(string text) => Assert.False(WatchMath.TryParseBeatRate(text, out _));

    [Fact]
    public void Forks_are_shown_in_hertz()
    {
        Assert.Equal("360 Hz tuning fork", WatchMath.FormatBeatRate(2_592_000));
        Assert.Equal("28800", WatchMath.FormatBeatRate(28800));
        Assert.IsType<BeatAnalyzer>(WatchAnalyzer.Create(Rate, new AnalyzerSettings { Bph = 28800 }));
    }

    [Fact]
    public void Reports_show_a_fork_as_rate_only()
    {
        var fork = new MeasurementResult(WatchMath.ForkBph(360), 1.5, double.NaN, double.NaN, double.NaN, double.NaN, 400, 20, FrequencyHz: 360.00625);
        var positions = new List<PositionResult> { new(WatchPosition.DialUp, fork, DateTime.Now, null), new(WatchPosition.CrownDown, fork with { RateSecPerDay = -0.5 }, DateTime.Now, null) };
        var summary = ReportSummary.From(positions)!;
        Assert.True(summary.TuningFork);
        Assert.Equal("n/a", ReportSummary.FormatBeatError(summary.MaxBeatError));
        var pdf = PdfReportGenerator.Generate(new ReportData { WatchName = "Accutron", Bph = WatchMath.ForkBph(360), Positions = positions });
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }
}
