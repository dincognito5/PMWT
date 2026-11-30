using System.Globalization;
using System.Reflection;
using Microsoft.Data.Sqlite;
using TickScope.Core.Analysis;

namespace TickScope.Core.Data;

/// <summary>SQLite-backed list of watch movements and their timing parameters.</summary>
public sealed class MovementRepository
{
    /// <summary>
    /// Version of the built-in list (Data/movements.csv). Raising it adds the new built-in
    /// movements to existing databases on next start, leaving the user's own edits alone.
    /// 1 = the first 21 modern calibers; 2 = ~3,800 calibers including vintage makers (taken out of the list in 1.12.0:
    /// databases that already have them keep them);
    /// 3 = Soviet calibers from the WatchUSeek thread (Chaika, Molnija, Pobeda, Vostok 22xx/28xx, ...);
    /// 4 = modern Omega co-axial calibers (2500, 8xxx, 9300, 9900, 3861); 5 = tuning-fork watches (Accutron);
    /// 6 = Christopher Ward CW-001 (SH21) and CW-002.
    /// </summary>
    private const int SeedVersion = 6;
    private const string SeedKey = "movement_seed_version";

    private static readonly Lazy<IReadOnlyList<Movement>> Defaults = new(LoadDefaults);

    private readonly TickScopeDatabase _db;

    public MovementRepository(TickScopeDatabase db)
    {
        _db = db;
        int current = _db.GetMeta(SeedKey) is { } v ? int.Parse(v, CultureInfo.InvariantCulture) : (Count() > 0 ? 1 : 0);
        if (current < SeedVersion)
        {
            AddMissingDefaults();
            _db.SetMeta(SeedKey, SeedVersion.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Number of built-in movements shipped with the app.</summary>
    public static int BuiltInCount => Defaults.Value.Count;

    public List<Movement> GetAll()
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = """
            SELECT id, manufacturer, caliber, bph, lift_angle, jewels, notes, built_in, coaxial FROM movements
            ORDER BY manufacturer COLLATE NOCASE, caliber COLLATE NOCASE
            """;
        using var r = cmd.ExecuteReader();
        var list = new List<Movement>();
        while (r.Read())
        {
            list.Add(new Movement
            {
                Id = r.GetInt64(0),
                Manufacturer = r.GetString(1),
                Caliber = r.GetString(2),
                Bph = r.GetInt32(3) is > 0 and var bph ? bph : null,
                LiftAngle = r.GetDouble(4),
                Jewels = r.IsDBNull(5) ? null : r.GetInt32(5),
                Notes = r.GetString(6),
                BuiltIn = r.GetInt32(7) != 0,
                CoAxial = r.GetInt32(8) != 0,
            });
        }
        return list;
    }

    /// <summary>Inserts (Id == 0) or updates a movement; returns its id.</summary>
    public long Save(Movement m)
    {
        Validate(m);
        using var con = Open();
        return Save(con, null, m);
    }

    public void Delete(long id)
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "DELETE FROM movements WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Re-adds any built-in movement that is missing and resets edited built-ins to their shipped values.</summary>
    public void RestoreDefaults()
    {
        var existing = GetAll().Where(m => m.BuiltIn).GroupBy(Key).ToDictionary(g => g.Key, g => g.First().Id);
        WriteDefaults(m => existing.TryGetValue(Key(m), out long id) ? id : 0);
    }

    public static void Validate(Movement m)
    {
        if (string.IsNullOrWhiteSpace(m.Manufacturer) && string.IsNullOrWhiteSpace(m.Caliber))
            throw new ArgumentException("A movement needs a manufacturer or caliber name.");
        if (m.Bph is int bph && !WatchMath.IsValidBeatRate(bph))
            throw new ArgumentException($"Beat rate {m.Bph} bph is outside 3600–72000 and is not a tuning fork of 100–1000 Hz (leave it empty if unknown).");
        if (m.LiftAngle is < 10 or > 90)
            throw new ArgumentException($"Lift angle {m.LiftAngle}° is outside 10–90°.");
    }

    /// <summary>Adds the built-in movements the database does not have yet (by manufacturer and caliber).</summary>
    private void AddMissingDefaults()
    {
        var present = GetAll().Select(Key).ToHashSet();
        WriteDefaults(m => present.Contains(Key(m)) ? -1 : 0);
    }

    /// <summary>Writes built-ins in one transaction; <paramref name="target"/> gives the id to update, 0 to insert, -1 to skip.</summary>
    private void WriteDefaults(Func<Movement, long> target)
    {
        using var con = Open();
        using var tx = con.BeginTransaction();
        foreach (var d in Defaults.Value)
        {
            long id = target(d);
            if (id < 0) continue;
            var m = d.Clone();
            m.Id = id;
            Save(con, tx, m);
        }
        tx.Commit();
    }

    private static long Save(SqliteConnection con, SqliteTransaction? tx, Movement m)
    {
        using var cmd = con.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = m.Id == 0
            ? "INSERT INTO movements (manufacturer, caliber, bph, lift_angle, jewels, notes, built_in, coaxial) VALUES ($man, $cal, $bph, $la, $jw, $notes, $bi, $coax); SELECT last_insert_rowid();"
            : "UPDATE movements SET manufacturer=$man, caliber=$cal, bph=$bph, lift_angle=$la, jewels=$jw, notes=$notes, coaxial=$coax WHERE id=$id; SELECT $id;";
        cmd.Parameters.AddWithValue("$man", m.Manufacturer.Trim());
        cmd.Parameters.AddWithValue("$cal", m.Caliber.Trim());
        cmd.Parameters.AddWithValue("$bph", m.Bph ?? 0); // 0 = unknown (column is NOT NULL)
        cmd.Parameters.AddWithValue("$la", m.LiftAngle);
        cmd.Parameters.AddWithValue("$jw", (object?)m.Jewels ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$notes", m.Notes ?? "");
        cmd.Parameters.AddWithValue("$bi", m.BuiltIn ? 1 : 0);
        cmd.Parameters.AddWithValue("$coax", m.CoAxial ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", m.Id);
        m.Id = (long)cmd.ExecuteScalar()!;
        return m.Id;
    }

    private int Count()
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM movements";
        return (int)(long)cmd.ExecuteScalar()!;
    }

    private static string Key(Movement m) => $"{m.Manufacturer.Trim()}|{m.Caliber.Trim()}".ToLowerInvariant();

    private SqliteConnection Open() => _db.Open();

    /// <summary>Reads the built-in list: Manufacturer;Caliber;Bph;LiftAngle;Jewels;Notes, empty Bph = unknown.</summary>
    private static IReadOnlyList<Movement> LoadDefaults()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("TickScope.Core.Data.movements.csv")
            ?? throw new InvalidOperationException("Built-in movement list is missing from the assembly.");
        using var reader = new StreamReader(stream);
        reader.ReadLine(); // header
        var list = new List<Movement>();
        while (reader.ReadLine() is { } line)
        {
            var f = line.Split(';');
            if (f.Length < 6) continue;
            list.Add(new Movement
            {
                Manufacturer = f[0],
                Caliber = f[1],
                Bph = f[2].Length > 0 ? int.Parse(f[2], CultureInfo.InvariantCulture) : null,
                LiftAngle = double.Parse(f[3], CultureInfo.InvariantCulture),
                Jewels = f[4].Length > 0 ? int.Parse(f[4], CultureInfo.InvariantCulture) : null,
                Notes = string.Join(";", f[5..]),
                BuiltIn = true,
                CoAxial = f[5].Contains("Co-axial escapement", StringComparison.OrdinalIgnoreCase),
            });
        }
        return list;
    }
}
