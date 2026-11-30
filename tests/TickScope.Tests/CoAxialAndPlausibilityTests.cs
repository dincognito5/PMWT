using Microsoft.Data.Sqlite;
using TickScope.Core.Analysis;
using TickScope.Core.Data;
using TickScope.Core.Reports;

namespace TickScope.Tests;

public class CoAxialAndPlausibilityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "TickScopeTests_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Theory]
    [InlineData(300, 305, 302, true)]
    [InlineData(456, 129, 290, false)] // tick reads beyond what a lever escapement can swing
    [InlineData(365, 362, 363, false)] // both agree but are implausibly high
    [InlineData(340, 345, 342, true)]
    public void Amplitude_over_360_is_uncertain(double tick, double tock, double amp, bool confident)
    {
        var r = new MeasurementResult(19800, 10, 0.5, amp, tick, tock, 100, 20);
        Assert.Equal(confident, r.AmplitudeConfident);
        Assert.Equal(confident, r.AmplitudeUncertainReason == null);
    }

    /// <summary>
    /// A vintage Seiko 7005 report (1.8.0) marked each position's amplitude uncertain (tick 342° / tock 171° and the like)
    /// yet averaged them into "Horizontal amplitude 258°: healthy". Averages of uncertain readings are marked, not judged.
    /// </summary>
    [Fact]
    public void Averages_of_uncertain_amplitudes_are_marked_and_not_judged()
    {
        PositionResult P(WatchPosition pos, double amp, double tick, double tock) =>
            new(pos, new MeasurementResult(21600, 50, 0.4, amp, tick, tock, 60, 10), DateTime.Now, null);
        // The report's figures (amplitude from the mean lift time, so not the mean of tick and tock).
        var seiko = ReportSummary.From([P(WatchPosition.DialUp, 227, 342, 171), P(WatchPosition.DialDown, 289, 383, 232), P(WatchPosition.CrownLeft, 197, 196, 199)])!;
        Assert.True(seiko.HorizontalAmplitudeUncertain && seiko.MeanAmplitudeUncertain);
        Assert.False(seiko.VerticalAmplitudeUncertain);
        Assert.Equal("258° *", ReportSummary.FormatAmplitude(seiko.HorizontalAmplitude, seiko.HorizontalAmplitudeUncertain));
        var lines = PdfReportGenerator.Assess(seiko).ToList();
        Assert.Contains(lines, l => l.StartsWith("Horizontal amplitude 258° *: not assessed"));
        Assert.DoesNotContain(lines, l => l.Contains("healthy"));
        Assert.Contains(lines, l => l.StartsWith("Horizontal to vertical amplitude drop: not assessed"));

        var good = ReportSummary.From([P(WatchPosition.DialUp, 288, 290, 286), P(WatchPosition.CrownDown, 252, 250, 255)])!;
        Assert.False(good.MeanAmplitudeUncertain);
        Assert.Contains(PdfReportGenerator.Assess(good), l => l == "Horizontal amplitude 288°: healthy.");
    }

    /// <summary>
    /// A Poljot 3133 tock is a cluster of similar sounds with no drop to find, so its amplitude came from the tick
    /// alone (322° / –) and looked as checked as any other. Such readings are marked †, and still assessed.
    /// </summary>
    [Fact]
    public void One_sided_amplitudes_are_marked_but_still_assessed()
    {
        var poljot = new MeasurementResult(21600, 3, 0.5, 322, 322, double.NaN, 60, 10);
        Assert.True(poljot.AmplitudeConfident);
        Assert.True(poljot.AmplitudeOneSided);
        Assert.Equal(" †", poljot.AmplitudeMark);
        Assert.StartsWith("Measured on the tick only", poljot.AmplitudeOneSidedNote);
        Assert.False(new MeasurementResult(21600, 3, 0.5, 300, 301, 299, 60, 10).AmplitudeOneSided);
        Assert.False(new MeasurementResult(21600, 3, 0.5, double.NaN, double.NaN, double.NaN, 60, 10).AmplitudeOneSided);
        // An uncertain reading keeps its *, even if one-sided.
        Assert.Equal(" *", new MeasurementResult(21600, 3, 0.5, 400, 400, double.NaN, 60, 10).AmplitudeMark);

        PositionResult P(WatchPosition pos, MeasurementResult r) => new(pos, r, DateTime.Now, null);
        var s = ReportSummary.From([P(WatchPosition.DialUp, poljot), P(WatchPosition.CrownDown, new(21600, 5, 0.6, 280, 282, 278, 60, 10))])!;
        Assert.True(s.MeanAmplitudeOneSided && s.HorizontalAmplitudeOneSided);
        Assert.False(s.VerticalAmplitudeOneSided || s.MeanAmplitudeUncertain);
        Assert.Equal("301° †", ReportSummary.FormatAmplitude(s.MeanAmplitude, s.MeanAmplitudeUncertain, s.MeanAmplitudeOneSided));
        Assert.Contains(PdfReportGenerator.Assess(s), l => l == "Horizontal amplitude 322° †: healthy.");

        var pdf = PdfReportGenerator.Generate(new ReportData { WatchName = "Poljot", Bph = 21600, LiftAngle = 51, Positions = [P(WatchPosition.DialUp, poljot)] });
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void Co_axial_beat_error_is_left_out_of_summaries()
    {
        var lever = new MeasurementResult(28800, 2, 0.4, 290, 291, 289, 150, 20);
        var coax = new MeasurementResult(28800, -8, 2.3, double.NaN, double.NaN, double.NaN, 150, 20, CoAxial: true);

        var onlyCoax = ReportSummary.From([new(WatchPosition.DialUp, coax, DateTime.Now, null)])!;
        Assert.True(double.IsNaN(onlyCoax.MaxBeatError));
        Assert.Equal("n/a", ReportSummary.FormatBeatError(onlyCoax.MaxBeatError));
        Assert.True(double.IsNaN(onlyCoax.MeanAmplitude));

        var mixed = ReportSummary.From([new(WatchPosition.DialUp, coax, DateTime.Now, null), new(WatchPosition.DialDown, lever, DateTime.Now, null)])!;
        Assert.Equal(0.4, mixed.MaxBeatError);

        var pdf = PdfReportGenerator.Generate(new ReportData { WatchName = "Speedmaster", Bph = 28800, LiftAngle = 38, Positions = [new(WatchPosition.DialUp, coax, DateTime.Now, null)] });
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void Co_axial_flag_is_stored_with_watches_and_sessions()
    {
        var repo = new WatchRepository(new TickScopeDatabase(Path.Combine(_dir, "t.db")));
        long id = repo.SaveWatch(new Watch { Name = "Speedmaster", Bph = 28800, LiftAngle = 38, CoAxial = true });
        Assert.True(repo.GetWatch(id)!.CoAxial);

        var coax = new MeasurementResult(28800, -8, 2.3, double.NaN, double.NaN, double.NaN, 150, 20, CoAxial: true);
        repo.SaveSession(new MeasurementSession { WatchId = id, Bph = 28800, LiftAngle = 38, Positions = [new(WatchPosition.DialUp, coax, DateTime.Now, null)] });
        Assert.True(repo.GetSessions(id).Single().Positions.Single().Result.CoAxial);
    }

    /// <summary>Saving an Accutron session failed in 1.7.1 with "Cannot store NaN values": a fork has no beat error.</summary>
    [Fact]
    public void Tuning_fork_measurements_can_be_saved()
    {
        var repo = new WatchRepository(new TickScopeDatabase(Path.Combine(_dir, "t.db")));
        int bph = WatchMath.ForkBph(360);
        long id = repo.SaveWatch(new Watch { Name = "Accutron", Bph = bph, LiftAngle = 52 });
        var fork = new MeasurementResult(bph, -2.6, double.NaN, double.NaN, double.NaN, double.NaN, 400, 20, FrequencyHz: 359.99);
        repo.SaveSession(new MeasurementSession { WatchId = id, Bph = bph, LiftAngle = 52, Positions = [new(WatchPosition.DialUp, fork, DateTime.Now, null)] });

        var saved = repo.GetSessions(id).Single().Positions.Single().Result;
        Assert.True(saved.TuningFork && saved.RateOnly);
        Assert.Equal(-2.6, saved.RateSecPerDay, 6);
        Assert.Equal("n/a", ReportSummary.FormatBeatError(ReportSummary.From([new(WatchPosition.DialUp, saved, DateTime.Now, null)])!.MaxBeatError));
    }

    /// <summary>A version-4 database (from 1.2.x): its co-axial movements get the new flag from their notes.</summary>
    [Fact]
    public void Upgrade_marks_existing_co_axial_movements()
    {
        string path = Path.Combine(_dir, "v4.db");
        new TickScopeDatabase(path); // creates the current schema; wind it back to how 1.2 left it
        SqliteConnection.ClearAllPools();
        using (var con = new SqliteConnection($"Data Source={path}"))
        {
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = """
                ALTER TABLE movements DROP COLUMN coaxial;
                ALTER TABLE watches DROP COLUMN coaxial;
                ALTER TABLE session_positions DROP COLUMN coaxial;
                INSERT INTO movements (manufacturer, caliber, bph, lift_angle, notes, built_in)
                    VALUES ('Omega', '8500 / 8800', 25200, 38, 'Co-axial escapement. Commonly cited value', 1),
                           ('Mine', 'Lever', 28800, 52, '', 0);
                PRAGMA user_version = 4;
                """;
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        var all = new MovementRepository(new TickScopeDatabase(path)).GetAll();
        Assert.True(all.Single(m => m.Caliber == "8500 / 8800").CoAxial);
        Assert.False(all.Single(m => m.Caliber == "Lever").CoAxial);
    }
}
