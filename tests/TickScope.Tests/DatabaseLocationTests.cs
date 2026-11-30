using Microsoft.Data.Sqlite;
using TickScope.Core.Analysis;
using TickScope.Core.Data;
using TickScope.Core.Reports;

namespace TickScope.Tests;

public class DatabaseLocationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "TickScopeTests_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    /// <summary>
    /// Renamed from TickScope to PMWT (1.11): its data folder (database, settings, backups, NAS location) moves once to
    /// the new name, and while it can't be moved it is used where it is. An existing PMWT folder is never replaced.
    /// </summary>
    [Fact]
    public void TickScope_data_folder_moves_to_PMWT()
    {
        Directory.CreateDirectory(_dir);
        string legacy = Path.Combine(_dir, "TickScope"), current = Path.Combine(_dir, "PMWT");
        Assert.Equal(current, TickScopeDatabase.DataFolderIn(_dir)); // nothing yet: a fresh install uses PMWT

        long id = AddWatch(TickScopeDatabase.OpenIn(legacy), "Poljot");
        File.WriteAllText(Path.Combine(legacy, "settings.json"), "{}");
        File.WriteAllText(Path.Combine(legacy, "database-location.txt"), @"\\nas\Watches");
        Directory.CreateDirectory(Path.Combine(legacy, "Backups"));
        Assert.Equal(legacy, TickScopeDatabase.DataFolderIn(_dir)); // not moved yet: used where it is
        SqliteConnection.ClearAllPools();

        Assert.True(TickScopeDatabase.MoveLegacyDataFolder(_dir));
        Assert.False(Directory.Exists(legacy));
        Assert.Equal(current, TickScopeDatabase.DataFolderIn(_dir));
        foreach (string f in new[] { TickScopeDatabase.FileName, "settings.json", "database-location.txt" })
            Assert.True(File.Exists(Path.Combine(current, f)), f);
        Assert.True(Directory.Exists(Path.Combine(current, "Backups")));
        Assert.Equal("Poljot", new WatchRepository(TickScopeDatabase.OpenIn(current)).GetWatch(id)!.Name);
        SqliteConnection.ClearAllPools();

        // Both there (TickScope run again after the move, say): PMWT's is kept and used, TickScope's left alone.
        Directory.CreateDirectory(legacy);
        Assert.False(TickScopeDatabase.MoveLegacyDataFolder(_dir));
        Assert.True(Directory.Exists(legacy) && File.Exists(Path.Combine(current, TickScopeDatabase.FileName)));
        Assert.Equal(current, TickScopeDatabase.DataFolderIn(_dir));
    }

    [Fact]
    public void A_data_folder_that_cannot_be_moved_is_used_where_it_is()
    {
        string legacy = Path.Combine(_dir, "TickScope");
        Directory.CreateDirectory(legacy);
        // A file held open, as by a TickScope still running: Windows refuses to move the folder.
        using var held = new FileStream(Path.Combine(legacy, "settings.json"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        bool moved = TickScopeDatabase.MoveLegacyDataFolder(_dir);
        if (OperatingSystem.IsWindows()) Assert.False(moved);
        Assert.Equal(moved ? Path.Combine(_dir, "PMWT") : legacy, TickScopeDatabase.DataFolderIn(_dir));
    }

    private static long AddWatch(TickScopeDatabase db, string name)
    {
        var repo = new WatchRepository(db);
        long id = repo.SaveWatch(new Watch { Name = name });
        repo.SaveSession(new MeasurementSession
        {
            WatchId = id, Bph = 28800, LiftAngle = 51, Date = new DateTime(2026, 10, 1),
            Positions = [new(WatchPosition.DialUp, new MeasurementResult(28800, 2, 0.3, 280, 281, 279, 150, 20), DateTime.Now, null)],
        });
        repo.SaveTimeCheck(new TimeCheck { WatchId = id, TrueUtc = DateTime.UtcNow, OffsetSeconds = 1.5, Source = "test" });
        return id;
    }

    [Fact]
    public void Backup_and_restore_round_trip()
    {
        var db = TickScopeDatabase.OpenIn(Path.Combine(_dir, "live"));
        AddWatch(db, "Field watch");
        string backup = Path.Combine(_dir, "backups", "my backup.db");
        db.BackupTo(backup);

        var summary = TickScopeDatabase.Inspect(backup)!;
        Assert.Equal((1L, 1L, 1L), (summary.Watches, summary.Sessions, summary.TimeChecks));
        Assert.Equal(TickScopeDatabase.SchemaVersion, summary.SchemaVersion);
        Assert.Equal(new DateTime(2026, 10, 1), summary.LastMeasurement!.Value.Date);
        Assert.Contains("1 watch,", summary.Describe());

        // Later changes are undone by restoring.
        var repo = new WatchRepository(db);
        repo.DeleteWatch(repo.GetWatches().Single().Id);
        repo.SaveWatch(new Watch { Name = "Added after the backup" });
        db.RestoreFrom(backup);
        var watches = new WatchRepository(db).GetWatches();
        Assert.Equal("Field watch", watches.Single().Name);
        Assert.Single(new WatchRepository(db).GetTimeChecks(watches[0].Id));
    }

    [Fact]
    public void Files_that_are_not_TickScope_databases_are_refused()
    {
        Directory.CreateDirectory(_dir);
        string text = Path.Combine(_dir, "notes.db");
        File.WriteAllText(text, "not a database");
        Assert.Null(TickScopeDatabase.Inspect(text));
        Assert.Null(TickScopeDatabase.Inspect(Path.Combine(_dir, "missing.db")));
        var db = TickScopeDatabase.OpenIn(Path.Combine(_dir, "live"));
        Assert.Throws<InvalidDataException>(() => db.RestoreFrom(text));
        Assert.Throws<IOException>(() => db.BackupTo(db.Path));
    }

    [Fact]
    public void A_backup_from_a_newer_version_is_refused()
    {
        var db = TickScopeDatabase.OpenIn(Path.Combine(_dir, "live"));
        string newer = Path.Combine(_dir, "newer.db");
        db.BackupTo(newer);
        using (var con = new SqliteConnection($"Data Source={newer};Pooling=False"))
        {
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = $"PRAGMA user_version = {TickScopeDatabase.SchemaVersion + 1}";
            cmd.ExecuteNonQuery();
        }
        Assert.Throws<InvalidDataException>(() => db.RestoreFrom(newer));
    }

    [Fact]
    public void Daily_backups_keep_one_per_day_and_only_the_newest()
    {
        var db = TickScopeDatabase.OpenIn(Path.Combine(_dir, "live"));
        AddWatch(db, "Field watch");
        string folder = Path.Combine(_dir, "auto");
        var day = new DateTime(2026, 10, 1);
        for (int i = 0; i < 20; i++) Assert.NotNull(db.DailyBackup(folder, keep: 14, day.AddDays(i)));
        Assert.Null(db.DailyBackup(folder, keep: 14, day.AddDays(19))); // already made today
        var kept = Directory.GetFiles(folder).Select(Path.GetFileName).Order().ToList();
        Assert.Equal(14, kept.Count);
        Assert.Equal("tickscope-2026-10-07.db", kept[0]);
        Assert.Equal("tickscope-2026-10-20.db", kept[^1]);
        Assert.Equal(1, TickScopeDatabase.Inspect(Path.Combine(folder, kept[^1]))!.Watches);
    }

    [Fact]
    public void In_use_marker_warns_about_another_computer_until_it_goes_stale()
    {
        string path = Path.Combine(_dir, "nas", TickScopeDatabase.FileName);
        TickScopeDatabase.OpenIn(Path.GetDirectoryName(path)!);
        var now = new DateTime(2026, 10, 25, 12, 0, 0, DateTimeKind.Utc);
        var laptop = new DatabaseLock(path, "LAPTOP", "pat", 100, _ => true);
        var desktop = new DatabaseLock(path, "DESKTOP", "pat", 200);

        Assert.Null(desktop.OtherUser(now));
        laptop.Refresh(now);
        var other = desktop.OtherUser(now.AddMinutes(3))!;
        Assert.Equal(("LAPTOP", 100), (other.Machine, other.ProcessId));
        Assert.Null(laptop.OtherUser(now.AddMinutes(3)));                  // its own marker
        Assert.Null(desktop.OtherUser(now.AddMinutes(11)));                // laptop crashed long ago: stale

        // A marker left on this computer by a TickScope that is no longer running (it crashed) is ignored at once;
        // one whose program is still running is not.
        Assert.Null(new DatabaseLock(path, "LAPTOP", "pat", 300, _ => false).OtherUser(now.AddMinutes(1)));
        Assert.NotNull(new DatabaseLock(path, "LAPTOP", "pat", 300, _ => true).OtherUser(now.AddMinutes(1)));

        desktop.Release();                                                  // not ours: left alone
        Assert.True(File.Exists(laptop.MarkerPath));
        laptop.Release();
        Assert.False(File.Exists(laptop.MarkerPath));
    }

    [Fact]
    public void Network_paths_are_recognised()
    {
        Assert.True(TickScopeDatabase.IsNetworkPath(@"\\nas\watches\tickscope.db"));
        Assert.False(TickScopeDatabase.IsNetworkPath(Path.Combine(Path.GetTempPath(), "tickscope.db")));
    }
}
