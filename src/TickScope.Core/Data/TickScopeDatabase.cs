using Microsoft.Data.Sqlite;

namespace TickScope.Core.Data;

/// <summary>The app's SQLite database file: creates and upgrades the schema, hands out connections.</summary>
public sealed class TickScopeDatabase
{
    public const int SchemaVersion = 6;
    public const string FileName = "tickscope.db";

    private readonly string _connectionString;

    public TickScopeDatabase(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        IsOnNetwork = IsNetworkPath(Path);
        // On a network share, close the file between uses (no connection pool) so other computers are not kept out
        // and nothing is left half-written if the connection drops.
        _connectionString = new SqliteConnectionStringBuilder { DataSource = Path, ForeignKeys = true, Pooling = !IsOnNetwork }.ToString();
        Upgrade();
    }

    public string Path { get; }

    /// <summary>The database is on a network share or mapped network drive (e.g. a NAS).</summary>
    public bool IsOnNetwork { get; }

    public static bool IsNetworkPath(string path)
    {
        string full = System.IO.Path.GetFullPath(path);
        if (full.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        try
        {
            return new DriveInfo(System.IO.Path.GetPathRoot(full)!).DriveType == DriveType.Network;
        }
        catch (ArgumentException) { return false; }
    }

    /// <summary>Opens (or creates) the database in the given folder, carrying over a movements.db from earlier versions.</summary>
    public static TickScopeDatabase OpenIn(string folder)
    {
        string path = System.IO.Path.Combine(folder, FileName);
        string legacy = System.IO.Path.Combine(folder, "movements.db");
        if (!File.Exists(path) && File.Exists(legacy)) File.Copy(legacy, path);
        return new TickScopeDatabase(path);
    }

    // ---------------------------------------------------------------- backup and restore

    /// <summary>
    /// Writes a complete, consistent copy of the database to <paramref name="path"/> (SQLite's online backup, safe
    /// while the database is in use). An existing file there is replaced.
    /// </summary>
    public void BackupTo(string path) => CopyDatabase(Path, path);

    /// <summary>
    /// Copies a database file consistently (SQLite's online backup) without opening it as a PMWT database, so
    /// nothing in it is changed or upgraded. Written to a temporary file first, so a failed copy replaces nothing.
    /// </summary>
    public static void CopyDatabase(string sourcePath, string targetPath)
    {
        string from = System.IO.Path.GetFullPath(sourcePath), to = System.IO.Path.GetFullPath(targetPath);
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) throw new IOException("A backup cannot replace the database itself.");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(to)!);
        string temp = to + ".partial";
        using (var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = from, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        using (var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temp, Pooling = false }.ToString()))
        {
            source.Open();
            target.Open();
            source.BackupDatabase(target);
        }
        File.Move(temp, to, overwrite: true);
    }

    /// <summary>
    /// Replaces everything in this database with the contents of a backup (checked with <see cref="Inspect"/> first),
    /// then brings it up to the current schema if the backup came from an older version.
    /// </summary>
    public void RestoreFrom(string path)
    {
        var summary = Inspect(path) ?? throw new InvalidDataException("That file is not a PMWT database.");
        if (summary.SchemaVersion > SchemaVersion)
            throw new InvalidDataException("That backup was made by a newer version of PMWT. Update PMWT first.");
        using (var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        using (var target = Open())
        {
            source.Open();
            source.BackupDatabase(target);
        }
        SqliteConnection.ClearAllPools();
        Upgrade();
    }

    /// <summary>What a database file holds, or null if it is not a PMWT database.</summary>
    public static DatabaseSummary? Inspect(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var con = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            con.Open();
            var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table'";
                using var r = cmd.ExecuteReader();
                while (r.Read()) tables.Add(r.GetString(0));
            }
            if (!tables.Contains("movements")) return null;
            long Count(string table) => tables.Contains(table) ? Scalar(con, $"SELECT COUNT(*) FROM {table}") : 0;
            string? last = null;
            if (tables.Contains("sessions"))
            {
                using var cmd = con.CreateCommand();
                cmd.CommandText = "SELECT MAX(date) FROM sessions";
                last = cmd.ExecuteScalar() as string;
            }
            return new DatabaseSummary((int)Scalar(con, "PRAGMA user_version"), Count("watches"), Count("sessions"), Count("time_checks"),
                Count("movements"), last is null ? null : DateTime.Parse(last, System.Globalization.CultureInfo.InvariantCulture),
                new FileInfo(path).Length, File.GetLastWriteTime(path));
        }
        catch (SqliteException) { return null; }
    }

    /// <summary>
    /// Keeps a daily copy in <paramref name="folder"/> ("tickscope-yyyy-MM-dd.db", one per day) and deletes all but
    /// the newest <paramref name="keep"/>. Returns the backup made, or null if today's already exists.
    /// </summary>
    public string? DailyBackup(string folder, int keep, DateTime today)
    {
        string path = System.IO.Path.Combine(folder, $"tickscope-{today:yyyy-MM-dd}.db");
        string? made = null;
        if (!File.Exists(path))
        {
            BackupTo(path);
            made = path;
        }
        foreach (var old in new DirectoryInfo(folder).GetFiles("tickscope-????-??-??.db").OrderByDescending(f => f.Name).Skip(keep))
            old.Delete();
        return made;
    }

    /// <summary>Name of the data folder; and the one used before the app was renamed (TickScope, up to 1.10).</summary>
    public const string FolderName = "PMWT", LegacyFolderName = "TickScope";

    /// <summary>
    /// Folder for the database and settings: %LOCALAPPDATA%\PMWT (~/.local/share/PMWT on Linux), or the folder
    /// named by the PMWT_DATA_DIR environment variable (TICKSCOPE_DATA_DIR before the rename, still honoured), for
    /// trying things out without touching real data. While a TickScope folder has not been moved yet (see
    /// <see cref="MoveLegacyDataFolder()"/>), that one.
    /// </summary>
    public static string DataFolder =>
        Environment.GetEnvironmentVariable("PMWT_DATA_DIR") is { Length: > 0 } dir ? dir
        : Environment.GetEnvironmentVariable("TICKSCOPE_DATA_DIR") is { Length: > 0 } legacy ? legacy
        : DataFolderIn(LocalData);

    private static string LocalData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>The data folder under <paramref name="baseFolder"/>: PMWT, or TickScope if only that one exists.</summary>
    public static string DataFolderIn(string baseFolder)
    {
        string current = System.IO.Path.Combine(baseFolder, FolderName), legacy = System.IO.Path.Combine(baseFolder, LegacyFolderName);
        return !Directory.Exists(current) && Directory.Exists(legacy) ? legacy : current;
    }

    /// <summary>
    /// Renames the TickScope data folder (database, settings, backups, database location) to PMWT, once, at start-up.
    /// If it can't be moved (an old TickScope still running has files open), it is simply used where it is, and moved
    /// on a later start. Does nothing when a data folder is set by environment variable.
    /// </summary>
    public static void MoveLegacyDataFolder()
    {
        if (Environment.GetEnvironmentVariable("PMWT_DATA_DIR") is { Length: > 0 }
            || Environment.GetEnvironmentVariable("TICKSCOPE_DATA_DIR") is { Length: > 0 }) return;
        MoveLegacyDataFolder(LocalData);
    }

    /// <summary>Moves <paramref name="baseFolder"/>/TickScope to PMWT if only the former exists; true if it did.</summary>
    public static bool MoveLegacyDataFolder(string baseFolder)
    {
        string current = System.IO.Path.Combine(baseFolder, FolderName), legacy = System.IO.Path.Combine(baseFolder, LegacyFolderName);
        if (Directory.Exists(current) || !Directory.Exists(legacy)) return false;
        try
        {
            Directory.Move(legacy, current);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static string DefaultPath => System.IO.Path.Combine(DataFolder, FileName);

    /// <summary>Opens the database in the default folder.</summary>
    public static TickScopeDatabase OpenDefault() => OpenIn(DataFolder);

    internal SqliteConnection Open()
    {
        var con = new SqliteConnection(_connectionString);
        con.Open();
        return con;
    }

    private void Upgrade()
    {
        using var con = Open();
        long version = Scalar(con, "PRAGMA user_version");
        if (version >= SchemaVersion) return;

        using var tx = con.BeginTransaction();
        // Version 1: movements (databases from before versioning also have this table, with user_version 0).
        Execute(con, tx, """
            CREATE TABLE IF NOT EXISTS movements (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                manufacturer TEXT NOT NULL,
                caliber TEXT NOT NULL,
                bph INTEGER NOT NULL,
                lift_angle REAL NOT NULL,
                jewels INTEGER NULL,
                notes TEXT NOT NULL DEFAULT '',
                built_in INTEGER NOT NULL DEFAULT 0);
            """);
        if (version < 2)
        {
            Execute(con, tx, """
                CREATE TABLE watches (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL,
                    brand TEXT NOT NULL DEFAULT '',
                    model TEXT NOT NULL DEFAULT '',
                    reference TEXT NOT NULL DEFAULT '',
                    serial TEXT NOT NULL DEFAULT '',
                    owner TEXT NOT NULL DEFAULT '',
                    movement_id INTEGER NULL REFERENCES movements(id) ON DELETE SET NULL,
                    movement_name TEXT NOT NULL DEFAULT '',
                    bph INTEGER NOT NULL,
                    lift_angle REAL NOT NULL,
                    notes TEXT NOT NULL DEFAULT '',
                    created TEXT NOT NULL);
                CREATE TABLE sessions (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    watch_id INTEGER NOT NULL REFERENCES watches(id) ON DELETE CASCADE,
                    date TEXT NOT NULL,
                    bph INTEGER NOT NULL,
                    lift_angle REAL NOT NULL,
                    notes TEXT NOT NULL DEFAULT '');
                CREATE INDEX sessions_watch ON sessions(watch_id, date);
                CREATE TABLE session_positions (
                    session_id INTEGER NOT NULL REFERENCES sessions(id) ON DELETE CASCADE,
                    position INTEGER NOT NULL,
                    rate REAL NOT NULL,
                    beat_error REAL NOT NULL,
                    amplitude REAL NULL,
                    amplitude_tick REAL NULL,
                    amplitude_tock REAL NULL,
                    beat_count INTEGER NOT NULL,
                    window_seconds REAL NOT NULL,
                    recorded TEXT NOT NULL,
                    trace_png BLOB NULL,
                    PRIMARY KEY (session_id, position));
                """);
        }
        if (version < 3)
            Execute(con, tx, "CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT NOT NULL)");
        if (version < 4)
            Execute(con, tx, """
                ALTER TABLE watches ADD COLUMN input_device TEXT NULL;
                ALTER TABLE watches ADD COLUMN input_gain_db REAL NULL;
                ALTER TABLE watches ADD COLUMN trigger_level REAL NULL;
                """);
        if (version < 5)
            Execute(con, tx, """
                ALTER TABLE movements ADD COLUMN coaxial INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE watches ADD COLUMN coaxial INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE session_positions ADD COLUMN coaxial INTEGER NOT NULL DEFAULT 0;
                UPDATE movements SET coaxial = 1 WHERE notes LIKE '%Co-axial escapement%';
                """);
        if (version < 6)
            Execute(con, tx, """
                CREATE TABLE IF NOT EXISTS time_checks (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    watch_id INTEGER NOT NULL REFERENCES watches(id) ON DELETE CASCADE,
                    true_utc TEXT NOT NULL,
                    offset_seconds REAL NOT NULL,
                    uncertainty_seconds REAL NULL,
                    source TEXT NOT NULL DEFAULT '',
                    new_run INTEGER NOT NULL DEFAULT 0,
                    notes TEXT NOT NULL DEFAULT '');
                CREATE INDEX IF NOT EXISTS time_checks_watch ON time_checks(watch_id, true_utc);
                """);
        Execute(con, tx, $"PRAGMA user_version = {SchemaVersion}");
        tx.Commit();
    }

    /// <summary>App-level value stored in the database (e.g. which built-in data it has), or null.</summary>
    public string? GetMeta(string key)
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT value FROM meta WHERE key = $key";
        cmd.Parameters.AddWithValue("$key", key);
        return cmd.ExecuteScalar() as string;
    }

    public void SetMeta(string key, string value)
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "INSERT INTO meta (key, value) VALUES ($key, $value) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$value", value);
        cmd.ExecuteNonQuery();
    }

    private static long Scalar(SqliteConnection con, string sql)
    {
        using var cmd = con.CreateCommand();
        cmd.CommandText = sql;
        return (long)cmd.ExecuteScalar()!;
    }

    private static void Execute(SqliteConnection con, SqliteTransaction tx, string sql)
    {
        using var cmd = con.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}

/// <summary>What a PMWT database file holds (for checking a backup before restoring it).</summary>
public sealed record DatabaseSummary(
    int SchemaVersion, long Watches, long Sessions, long TimeChecks, long Movements, DateTime? LastMeasurement, long Bytes, DateTime Modified)
{
    public string Describe() =>
        $"{Watches} watch{(Watches == 1 ? "" : "es")}, {Sessions} saved measurement{(Sessions == 1 ? "" : "s")}, {TimeChecks} time check{(TimeChecks == 1 ? "" : "s")}"
        + (LastMeasurement is { } d ? $"; last measurement {d:d MMM yyyy}" : "")
        + $" ({Bytes / 1024.0 / 1024:0.0} MB, saved {Modified:d MMM yyyy HH:mm})";
}
