using Microsoft.Data.Sqlite;
using TickScope.Core.Analysis;
using TickScope.Core.Audio;
using TickScope.Core.Data;

namespace TickScope.Tests;

public class InputLevelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "TickScopeTests_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void Smooth_signal_above_full_scale_is_not_clipping()
    {
        // Like the Trainmaster recordings: peaks to 1.1 after digital gain, but no flat tops.
        var meter = new InputLevelMeter();
        var samples = Enumerable.Range(0, 4800).Select(i => (float)(1.1 * Math.Sin(i * 0.37))).ToArray();
        meter.Process(samples);
        var (peak, clipped) = meter.Read();
        Assert.InRange(peak, 1.09, 1.101);
        Assert.False(clipped);
    }

    [Fact]
    public void Flat_tops_are_clipping_and_read_resets()
    {
        var meter = new InputLevelMeter();
        var samples = Enumerable.Range(0, 4800).Select(i => (float)Math.Clamp(1.5 * Math.Sin(i * 0.05), -1, 1)).ToArray();
        meter.Process(samples);
        Assert.True(meter.Read().Clipped);
        Assert.Equal((0.0, false), meter.Read());
    }

    [Theory]
    [InlineData(0.5, 0.0, AutoRangeOutcome.Done)]          // −6 dB: in band
    [InlineData(0.05, 0.0, AutoRangeOutcome.Adjusted)]     // −26 dB: raise by 20 dB
    [InlineData(1.0, 0.0, AutoRangeOutcome.AtMinimum)]     // too loud, already at the bottom
    [InlineData(0.01, 23.8, AutoRangeOutcome.AtMaximum)]   // too quiet, already at the top
    [InlineData(0.0, 5.0, AutoRangeOutcome.NoSignal)]
    public void Auto_range_steps(double peak, double gain, AutoRangeOutcome expected)
    {
        var outcome = AutoRange.Step(peak, gain, 0, 23.8, out double newGain);
        Assert.Equal(expected, outcome);
        if (expected == AutoRangeOutcome.Adjusted) Assert.Equal(20, newGain, 1);
        else Assert.Equal(gain, newGain);
    }

    [Theory]
    [InlineData(300, 305, true)]
    [InlineData(303, 341, false)]
    [InlineData(double.NaN, 300, true)]
    public void Amplitude_confidence_from_tick_tock_agreement(double tick, double tock, bool confident)
    {
        var r = new MeasurementResult(18000, 0, 0.1, 300, tick, tock, 100, 20);
        Assert.Equal(confident, r.AmplitudeConfident);
    }

    [Fact]
    public void Watch_remembers_gain_and_trigger_level()
    {
        var repo = new WatchRepository(new TickScopeDatabase(Path.Combine(_dir, "t.db")));
        long id = repo.SaveWatch(new Watch { Name = "Trainmaster", Bph = 18000, LiftAngle = 44 });
        Assert.Null(repo.GetWatch(id)!.InputGainDb);

        var w = repo.GetWatch(id)!;
        w.InputDeviceId = "{0.0.1.00000000}.{test}";
        w.InputGainDb = 4.5;
        w.TriggerLevel = 0.35;
        repo.SaveWatch(w);

        var loaded = repo.GetWatch(id)!;
        Assert.Equal("{0.0.1.00000000}.{test}", loaded.InputDeviceId);
        Assert.Equal(4.5, loaded.InputGainDb);
        Assert.Equal(0.35, loaded.TriggerLevel);
    }
}
