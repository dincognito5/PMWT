using Microsoft.Data.Sqlite;
using TickScope.Core.Analysis;
using TickScope.Core.Data;

namespace TickScope.Tests;

public class MovementSeedTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "TickScopeTests_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void Ships_modern_vintage_and_tuning_fork_movements()
    {
        var all = new MovementRepository(new TickScopeDatabase(Path.Combine(_dir, "t.db"))).GetAll();
        Movement Find(string man, string cal) => all.Single(m => m.Manufacturer == man && m.Caliber == cal);
        Assert.True(all.Count >= 90, $"only {all.Count} movements");
        Assert.True(all.Count == MovementRepository.BuiltInCount);
        // Only sources that may be shared: nothing from the WatchmakingTools.com list.
        Assert.DoesNotContain(all, m => m.Notes.Contains("watchmakingtools", StringComparison.OrdinalIgnoreCase));
        Assert.All(all, m => Assert.InRange(m.LiftAngle, 20, 80));
        Assert.All(all.Where(m => m.Bph != null && !WatchMath.IsTuningFork(m.Bph)), m => Assert.InRange(m.Bph!.Value, 12000, 43200));
        // Tuning forks, stored at two beats per vibration.
        Assert.Equal(360, WatchMath.ForkHz(Find("Bulova Accutron", "214").Bph!.Value));
        Assert.Equal(300, WatchMath.ForkHz(Find("ESA", "9162").Bph!.Value));
        Assert.Equal("Bulova Accutron 214  (360 Hz tuning fork)", Find("Bulova Accutron", "214").ToString());
        Assert.Null(Find("Poljot", "2609").Bph); // beat rate not listed: auto-detect
        Assert.Equal(43.33, Find("Zarja", "15xx").LiftAngle);
        Assert.Equal(42, Find("Molnija", "36xx").LiftAngle);
        Assert.Equal((28800, 51.0), (Find("Christopher Ward", "CW-002").Bph!.Value, Find("Christopher Ward", "CW-002").LiftAngle));
        Assert.Equal((28800, 38.0), (Find("Omega", "9900").Bph!.Value, Find("Omega", "9900").LiftAngle));
        Assert.Contains("amplitude readings", Find("Omega", "9900").Notes); // co-axial caveat
        Assert.Equal(36, Find("Omega", "8806").LiftAngle);
        Assert.True(Find("Omega", "9900").CoAxial);
        Assert.False(Find("ETA", "2824-2").CoAxial);
        Assert.Contains(all, m => m.Manufacturer == "Waltham" && m.Notes.Contains("Pocket watch"));
        Assert.Equal((28800, 51.0, 26), (Find("Sellita", "SW200-1").Bph!.Value, Find("Sellita", "SW200-1").LiftAngle, Find("Sellita", "SW200-1").Jewels!.Value));
        foreach (var maker in new[] { "ETA", "Seiko", "Miyota", "Rolex", "Vostok", "Poljot", "Longines", "Chaika", "Pobeda", "Waltham", "Elgin" })
            Assert.Contains(all, m => m.Manufacturer == maker);
    }

    /// <summary>A database from the first release: 21 built-ins (one edited), plus a movement of the user's own.</summary>
    [Fact]
    public void Upgrading_adds_new_builtins_and_keeps_user_edits()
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
                INSERT INTO movements (manufacturer, caliber, bph, lift_angle, built_in) VALUES ('Sellita', 'SW200-1', 28800, 52.5, 1);
                INSERT INTO movements (manufacturer, caliber, bph, lift_angle, built_in) VALUES ('ETA', '2824-2', 28800, 51, 1);
                INSERT INTO movements (manufacturer, caliber, bph, lift_angle, built_in) VALUES ('Mine', 'X1', 21600, 49, 0);
                """;
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        var db = new TickScopeDatabase(path);
        var all = new MovementRepository(db).GetAll();
        Assert.Equal(52.5, all.Single(m => m.Caliber == "SW200-1").LiftAngle); // user's edit kept
        Assert.Single(all, m => m.Caliber == "2824-2" && m.Manufacturer == "ETA"); // not duplicated
        Assert.Contains(all, m => m.Caliber == "X1");
        Assert.Contains(all, m => m.Manufacturer == "Vostok");
        Assert.Equal(MovementRepository.BuiltInCount + 1, all.Count);

        // Opening again does not add anything twice.
        Assert.Equal(all.Count, new MovementRepository(db).GetAll().Count);
    }

    [Fact]
    public void Unknown_beat_rate_round_trips()
    {
        var db = new TickScopeDatabase(Path.Combine(_dir, "t.db"));
        var movements = new MovementRepository(db);
        long id = movements.Save(new Movement { Manufacturer = "Mine", Caliber = "Vintage 1", Bph = null, LiftAngle = 46 });
        Assert.Null(movements.GetAll().Single(m => m.Id == id).Bph);

        var watches = new WatchRepository(db);
        long w = watches.SaveWatch(new Watch { Name = "Grandfather's", Bph = null, LiftAngle = 46 });
        Assert.Null(watches.GetWatch(w)!.Bph);
    }
}
