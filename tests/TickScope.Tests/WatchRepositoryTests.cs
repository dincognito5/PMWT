using Microsoft.Data.Sqlite;
using TickScope.Core.Analysis;
using TickScope.Core.Data;
using TickScope.Core.Reports;

namespace TickScope.Tests;

public class WatchRepositoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "TickScopeTests_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private TickScopeDatabase Db() => new(Path.Combine(_dir, "t.db"));

    private static MeasurementResult Result(double rate, double amp) => new(28800, rate, 0.3, amp, amp + 2, amp - 2, 80, 10);

    [Fact]
    public void Watch_crud()
    {
        var db = Db();
        var movements = new MovementRepository(db);
        var sw200 = movements.GetAll().First(m => m.Caliber == "SW200-1");
        var repo = new WatchRepository(db);

        var watch = new Watch
        {
            Name = "02Series Goldfish", Brand = "Studio Underd0g", Model = "02Series", SerialNumber = "A123",
            MovementId = sw200.Id, MovementName = sw200.DisplayName, Bph = sw200.Bph, LiftAngle = sw200.LiftAngle,
        };
        long id = repo.SaveWatch(watch);
        Assert.True(id > 0);

        watch.Notes = "Serviced 2026";
        repo.SaveWatch(watch);
        var loaded = repo.GetWatch(id)!;
        Assert.Equal("Serviced 2026", loaded.Notes);
        Assert.Equal(sw200.Id, loaded.MovementId);
        Assert.Equal("Sellita SW200-1", loaded.MovementName);
        Assert.Single(repo.GetWatches());

        // Deleting the movement keeps the watch and its movement name.
        movements.Delete(sw200.Id);
        loaded = repo.GetWatch(id)!;
        Assert.Null(loaded.MovementId);
        Assert.Equal("Sellita SW200-1", loaded.MovementName);

        Assert.Throws<ArgumentException>(() => repo.SaveWatch(new Watch { Name = " " }));
    }

    [Fact]
    public void Sessions_round_trip_and_cascade()
    {
        var repo = new WatchRepository(Db());
        long watchId = repo.SaveWatch(new Watch { Name = "Test" });
        var png = new byte[] { 1, 2, 3 };
        var first = new MeasurementSession
        {
            WatchId = watchId, Date = new DateTime(2026, 1, 5, 9, 0, 0), Bph = 28800, LiftAngle = 51, Notes = "Before service",
            Positions =
            [
                new(WatchPosition.DialUp, Result(12.5, 230), new DateTime(2026, 1, 5, 9, 1, 0), png),
                new(WatchPosition.CrownDown, Result(4.0, double.NaN), new DateTime(2026, 1, 5, 9, 3, 0), null),
            ],
        };
        repo.SaveSession(first);
        repo.SaveSession(new MeasurementSession
        {
            WatchId = watchId, Date = new DateTime(2026, 3, 1), Bph = 28800, LiftAngle = 51,
            Positions = [new(WatchPosition.DialUp, Result(1.0, 290), DateTime.Now, null)],
        });

        var sessions = repo.GetSessions(watchId);
        Assert.Equal(2, sessions.Count);
        Assert.Equal(new DateTime(2026, 3, 1), sessions[0].Date); // newest first
        var old = sessions[1];
        Assert.Equal("Before service", old.Notes);
        Assert.Equal(2, old.Positions.Count);
        Assert.Null(old.Positions[0].TraceImagePng); // images only on request
        Assert.True(double.IsNaN(old.Positions[1].Result.Amplitude));
        Assert.Equal(8.25, old.Summary!.MeanRate, 6);

        var full = repo.GetSession(old.Id)!;
        Assert.Equal(png, full.Positions[0].TraceImagePng);
        Assert.Equal(12.5, full.Positions[0].Result.RateSecPerDay);

        repo.UpdateSessionNotes(old.Id, "Before service (dirty)");
        Assert.Equal("Before service (dirty)", repo.GetSession(old.Id)!.Notes);

        repo.DeleteSession(sessions[0].Id);
        Assert.Single(repo.GetSessions(watchId));

        repo.DeleteWatch(watchId);
        Assert.Empty(repo.GetSessions(watchId));
        Assert.Null(repo.GetSession(old.Id));
    }

    [Fact]
    public void Upgrades_database_from_movements_only_version()
    {
        string path = Path.Combine(_dir, "old.db");
        Directory.CreateDirectory(_dir);
        using (var con = new SqliteConnection($"Data Source={path}"))
        {
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE movements (id INTEGER PRIMARY KEY AUTOINCREMENT, manufacturer TEXT NOT NULL, caliber TEXT NOT NULL,
                    bph INTEGER NOT NULL, lift_angle REAL NOT NULL, jewels INTEGER NULL, notes TEXT NOT NULL DEFAULT '',
                    built_in INTEGER NOT NULL DEFAULT 0);
                INSERT INTO movements (manufacturer, caliber, bph, lift_angle) VALUES ('Mine', 'X1', 21600, 49);
                """;
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        var db = new TickScopeDatabase(path);
        Assert.Contains(new MovementRepository(db).GetAll(), m => m.Caliber == "X1");
        Assert.True(new WatchRepository(db).SaveWatch(new Watch { Name = "After upgrade" }) > 0);
    }

    [Fact]
    public void Session_report_includes_history()
    {
        var watch = new Watch { Name = "Test", Brand = "Brand", Model = "Model", Reference = "Ref 1", MovementName = "ETA 2824-2" };
        var older = new MeasurementSession { Id = 1, Date = new DateTime(2026, 1, 1), Bph = 28800, LiftAngle = 51, Notes = "Before service",
            Positions = [new(WatchPosition.DialUp, Result(15, 220), DateTime.Now, null)] };
        var current = new MeasurementSession { Id = 2, Date = new DateTime(2026, 6, 1), Bph = 28800, LiftAngle = 51,
            Positions = [new(WatchPosition.DialUp, Result(2, 295), DateTime.Now, null)] };
        var later = new MeasurementSession { Id = 3, Date = new DateTime(2026, 9, 1), Bph = 28800, LiftAngle = 51,
            Positions = [new(WatchPosition.DialUp, Result(3, 280), DateTime.Now, null)] };

        var data = ReportData.ForSession(watch, current, [later, current, older]);
        Assert.Single(data.History); // only sessions up to this one, excluding itself
        Assert.Equal("Before service", data.History[0].Notes);

        var pdf = PdfReportGenerator.Generate(data);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }
}
