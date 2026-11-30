using Microsoft.Data.Sqlite;
using TickScope.Core.Audio;
using TickScope.Core.Data;

namespace TickScope.Tests;

public class TimeCheckTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "TickScopeTests_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Theory]
    [InlineData("14:05:00", "2026-10-24 14:04:57.5", 2.5)]    // watch ahead
    [InlineData("14:05:00", "2026-10-24 14:05:03", -3.0)]     // watch behind
    [InlineData("23:59:58", "2026-10-25 00:00:01", -3.0)]     // watch still before midnight, true time after
    [InlineData("00:00:05", "2026-10-24 23:59:59", 6.0)]      // watch already past midnight
    public void Offset_is_watch_minus_true_time(string shows, string trueLocal, double expected)
    {
        Assert.True(TimeCheck.TryParseTimeOfDay(shows, out var t));
        double offset = TimeCheck.OffsetFor(t, DateTime.Parse(trueLocal, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(expected, offset, 6);
    }

    [Theory]
    [InlineData("9:30", 9, 30, 0)]
    [InlineData("09:30:15", 9, 30, 15)]
    [InlineData("2:05:30 PM", 14, 5, 30)]
    public void Times_of_day_parse(string text, int h, int m, int s)
    {
        Assert.True(TimeCheck.TryParseTimeOfDay(text, out var t));
        Assert.Equal(new TimeSpan(h, m, s), t);
    }

    [Fact]
    public void Rates_between_checks_and_over_a_run()
    {
        var start = new DateTime(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc);
        TimeCheck C(double days, double offset, bool newRun = false) =>
            new() { TrueUtc = start.AddDays(days), OffsetSeconds = offset, UncertaintySeconds = 0.05, NewRun = newRun };
        // Gains 3 s/day for 4 days, then the watch is set and loses 2 s/day.
        var checks = new[] { C(0, 0.5, true), C(1, 3.5), C(2, 6.5), C(4, 12.5), C(4.1, 0.2, true), C(5.1, -1.8), C(7.1, -5.8) };

        var rows = DriftLog.Rows(checks);
        Assert.Equal([0, 0, 0, 0, 1, 1, 1], rows.Select(r => r.Run));
        Assert.True(double.IsNaN(rows[0].RateSecPerDay) && double.IsNaN(rows[4].RateSecPerDay));
        Assert.Equal(3.0, rows[3].RateSecPerDay, 6);
        Assert.Equal(6.0, rows[3].ChangeSeconds, 6);
        Assert.Equal(2.0, rows[3].ElapsedDays, 6);
        Assert.Equal(-2.0, rows[6].RateSecPerDay, 6);

        var runs = DriftLog.Runs(checks);
        Assert.Equal(2, runs.Count);
        Assert.Equal(3.0, runs[0].RateSecPerDay, 6);
        Assert.Equal(4.0, runs[0].Days, 6);
        Assert.Equal(-2.0, runs[1].RateSecPerDay, 6);
        // About a quarter-second press at each end over four days.
        Assert.InRange(runs[0].UncertaintySecPerDay, 0.08, 0.1);
    }

    /// <summary>Two marks minutes apart: a quarter-second press error would swamp any rate, so none is given.</summary>
    [Fact]
    public void Checks_minutes_apart_give_no_rate()
    {
        var t = new DateTime(2026, 10, 24, 16, 12, 0, DateTimeKind.Utc);
        TimeCheck[] checks = [new() { TrueUtc = t, OffsetSeconds = 31.6, NewRun = true }, new() { TrueUtc = t.AddMinutes(10), OffsetSeconds = 31.3 }];
        Assert.True(double.IsNaN(DriftLog.Rows(checks)[1].RateSecPerDay));
        Assert.Equal(-0.3, DriftLog.Rows(checks)[1].ChangeSeconds, 6);
        Assert.True(double.IsNaN(DriftLog.Runs(checks).Single().RateSecPerDay));
    }

    [Fact]
    public void A_single_check_has_no_rate_yet()
    {
        var run = DriftLog.Runs([new TimeCheck { TrueUtc = DateTime.UtcNow, OffsetSeconds = 1 }]).Single();
        Assert.True(double.IsNaN(run.RateSecPerDay));
        Assert.Equal(1, run.Count);
    }

    [Fact]
    public void Checks_are_stored_with_the_watch_and_deleted_with_it()
    {
        var repo = new WatchRepository(new TickScopeDatabase(Path.Combine(_dir, "t.db")));
        long id = repo.SaveWatch(new Watch { Name = "Field watch" });
        var when = new DateTime(2026, 10, 24, 12, 0, 0, 123, DateTimeKind.Utc);
        repo.SaveTimeCheck(new TimeCheck { WatchId = id, TrueUtc = when.AddDays(1), OffsetSeconds = 4.25, UncertaintySeconds = 0.03, Source = "time.cloudflare.com", Notes = "worn" });
        repo.SaveTimeCheck(new TimeCheck { WatchId = id, TrueUtc = when, OffsetSeconds = 1.0, Source = ReferenceClock.WindowsClock, NewRun = true });

        var checks = repo.GetTimeChecks(id);
        Assert.Equal(2, checks.Count);
        Assert.Equal(when, checks[0].TrueUtc); // oldest first, exact to the millisecond
        Assert.Equal(DateTimeKind.Utc, checks[0].TrueUtc.Kind);
        Assert.True(checks[0].NewRun);
        Assert.Null(checks[0].UncertaintySeconds);
        Assert.Equal((4.25, 0.03, "worn"), (checks[1].OffsetSeconds, checks[1].UncertaintySeconds!.Value, checks[1].Notes));

        checks[1].Notes = "worn, then dial up overnight";
        repo.SaveTimeCheck(checks[1]);
        Assert.Equal("worn, then dial up overnight", repo.GetTimeChecks(id)[1].Notes);

        repo.DeleteTimeCheck(checks[0].Id);
        Assert.Single(repo.GetTimeChecks(id));
        repo.DeleteWatch(id);
        Assert.Empty(repo.GetTimeChecks(id));
    }
}
