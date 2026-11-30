using System.Globalization;
using Microsoft.Data.Sqlite;
using TickScope.Core.Analysis;
using TickScope.Core.Reports;

namespace TickScope.Core.Data;

/// <summary>The user's watches and their saved measurement sessions.</summary>
public sealed class WatchRepository(TickScopeDatabase db)
{
    private const string WatchColumns =
        "id, name, brand, model, reference, serial, owner, movement_id, movement_name, bph, lift_angle, notes, created, input_device, input_gain_db, trigger_level, coaxial";

    public List<Watch> GetWatches()
    {
        using var con = db.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = $"SELECT {WatchColumns} FROM watches ORDER BY name COLLATE NOCASE";
        using var r = cmd.ExecuteReader();
        var list = new List<Watch>();
        while (r.Read()) list.Add(ReadWatch(r));
        return list;
    }

    public Watch? GetWatch(long id)
    {
        using var con = db.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = $"SELECT {WatchColumns} FROM watches WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadWatch(r) : null;
    }

    /// <summary>Inserts (Id == 0) or updates a watch; returns its id.</summary>
    public long SaveWatch(Watch w)
    {
        Validate(w);
        using var con = db.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = w.Id == 0
            ? """
              INSERT INTO watches (name, brand, model, reference, serial, owner, movement_id, movement_name, bph, lift_angle, notes, created,
                  input_device, input_gain_db, trigger_level, coaxial)
              VALUES ($name, $brand, $model, $ref, $serial, $owner, $mid, $mname, $bph, $la, $notes, $created, $dev, $gain, $trig, $coax);
              SELECT last_insert_rowid();
              """
            : """
              UPDATE watches SET name=$name, brand=$brand, model=$model, reference=$ref, serial=$serial, owner=$owner,
                  movement_id=$mid, movement_name=$mname, bph=$bph, lift_angle=$la, notes=$notes,
                  input_device=$dev, input_gain_db=$gain, trigger_level=$trig, coaxial=$coax
              WHERE id=$id;
              SELECT $id;
              """;
        cmd.Parameters.AddWithValue("$id", w.Id);
        cmd.Parameters.AddWithValue("$name", w.Name.Trim());
        cmd.Parameters.AddWithValue("$brand", w.Brand.Trim());
        cmd.Parameters.AddWithValue("$model", w.Model.Trim());
        cmd.Parameters.AddWithValue("$ref", w.Reference.Trim());
        cmd.Parameters.AddWithValue("$serial", w.SerialNumber.Trim());
        cmd.Parameters.AddWithValue("$owner", w.Owner.Trim());
        cmd.Parameters.AddWithValue("$mid", (object?)w.MovementId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$mname", w.MovementName.Trim());
        cmd.Parameters.AddWithValue("$bph", w.Bph ?? 0); // 0 = auto-detect (column is NOT NULL)
        cmd.Parameters.AddWithValue("$la", w.LiftAngle);
        cmd.Parameters.AddWithValue("$notes", w.Notes ?? "");
        cmd.Parameters.AddWithValue("$created", w.Created.ToString("o", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$dev", (object?)w.InputDeviceId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$gain", (object?)w.InputGainDb ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$trig", (object?)w.TriggerLevel ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$coax", w.CoAxial ? 1 : 0);
        w.Id = (long)cmd.ExecuteScalar()!;
        return w.Id;
    }

    /// <summary>Deletes a watch together with all its saved sessions and time checks.</summary>
    public void DeleteWatch(long id) => Execute("DELETE FROM watches WHERE id = $id", id);

    // ---------------------------------------------------------------- time checks

    /// <summary>A watch's time checks, oldest first.</summary>
    public List<TimeCheck> GetTimeChecks(long watchId)
    {
        using var con = db.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = """
            SELECT id, watch_id, true_utc, offset_seconds, uncertainty_seconds, source, new_run, notes
            FROM time_checks WHERE watch_id = $id ORDER BY true_utc
            """;
        cmd.Parameters.AddWithValue("$id", watchId);
        using var r = cmd.ExecuteReader();
        var list = new List<TimeCheck>();
        while (r.Read())
            list.Add(new TimeCheck
            {
                Id = r.GetInt64(0),
                WatchId = r.GetInt64(1),
                TrueUtc = DateTime.Parse(r.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
                OffsetSeconds = r.GetDouble(3),
                UncertaintySeconds = r.IsDBNull(4) ? null : r.GetDouble(4),
                Source = r.GetString(5),
                NewRun = r.GetInt64(6) != 0,
                Notes = r.GetString(7),
            });
        return list;
    }

    /// <summary>Inserts (Id == 0) or updates a time check; returns its id.</summary>
    public long SaveTimeCheck(TimeCheck c)
    {
        using var con = db.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = c.Id == 0
            ? """
              INSERT INTO time_checks (watch_id, true_utc, offset_seconds, uncertainty_seconds, source, new_run, notes)
              VALUES ($watch, $utc, $offset, $unc, $source, $run, $notes);
              SELECT last_insert_rowid();
              """
            : """
              UPDATE time_checks SET true_utc=$utc, offset_seconds=$offset, uncertainty_seconds=$unc, source=$source,
                  new_run=$run, notes=$notes WHERE id=$id;
              SELECT $id;
              """;
        cmd.Parameters.AddWithValue("$id", c.Id);
        cmd.Parameters.AddWithValue("$watch", c.WatchId);
        cmd.Parameters.AddWithValue("$utc", DateTime.SpecifyKind(c.TrueUtc, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$offset", c.OffsetSeconds);
        cmd.Parameters.AddWithValue("$unc", (object?)c.UncertaintySeconds ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$source", c.Source);
        cmd.Parameters.AddWithValue("$run", c.NewRun ? 1 : 0);
        cmd.Parameters.AddWithValue("$notes", c.Notes ?? "");
        c.Id = (long)cmd.ExecuteScalar()!;
        return c.Id;
    }

    public void DeleteTimeCheck(long id) => Execute("DELETE FROM time_checks WHERE id = $id", id);

    /// <summary>Sessions of a watch, newest first. Trace images are left out unless asked for.</summary>
    public List<MeasurementSession> GetSessions(long watchId, bool includeImages = false)
    {
        using var con = db.Open();
        var sessions = new List<MeasurementSession>();
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "SELECT id, watch_id, date, bph, lift_angle, notes FROM sessions WHERE watch_id = $w ORDER BY date DESC";
            cmd.Parameters.AddWithValue("$w", watchId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) sessions.Add(ReadSession(r));
        }
        foreach (var s in sessions) s.Positions = ReadPositions(con, s, includeImages);
        return sessions;
    }

    public MeasurementSession? GetSession(long id)
    {
        using var con = db.Open();
        MeasurementSession? s;
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "SELECT id, watch_id, date, bph, lift_angle, notes FROM sessions WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            s = r.Read() ? ReadSession(r) : null;
        }
        if (s != null) s.Positions = ReadPositions(con, s, includeImages: true);
        return s;
    }

    /// <summary>Stores a new session with its positions; returns its id.</summary>
    public long SaveSession(MeasurementSession s)
    {
        if (s.Positions.Count == 0) throw new ArgumentException("A session needs at least one measured position.");
        using var con = db.Open();
        using var tx = con.BeginTransaction();
        using (var cmd = con.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO sessions (watch_id, date, bph, lift_angle, notes) VALUES ($w, $date, $bph, $la, $notes);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$w", s.WatchId);
            cmd.Parameters.AddWithValue("$date", s.Date.ToString("o", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$bph", s.Bph);
            cmd.Parameters.AddWithValue("$la", s.LiftAngle);
            cmd.Parameters.AddWithValue("$notes", s.Notes ?? "");
            s.Id = (long)cmd.ExecuteScalar()!;
        }
        foreach (var p in s.Positions)
        {
            using var cmd = con.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO session_positions (session_id, position, rate, beat_error, amplitude, amplitude_tick, amplitude_tock,
                    beat_count, window_seconds, recorded, trace_png, coaxial)
                VALUES ($s, $pos, $rate, $be, $amp, $ampTick, $ampTock, $beats, $window, $recorded, $png, $coax);
                """;
            var r = p.Result;
            cmd.Parameters.AddWithValue("$s", s.Id);
            cmd.Parameters.AddWithValue("$pos", (int)p.Position);
            cmd.Parameters.AddWithValue("$rate", r.RateSecPerDay);
            // A tuning fork has no beat error (NaN); the column needs a number, and rate-only results never show it.
            cmd.Parameters.AddWithValue("$be", double.IsNaN(r.BeatErrorMs) ? 0.0 : r.BeatErrorMs);
            cmd.Parameters.AddWithValue("$amp", Nullable(r.Amplitude));
            cmd.Parameters.AddWithValue("$ampTick", Nullable(r.AmplitudeTick));
            cmd.Parameters.AddWithValue("$ampTock", Nullable(r.AmplitudeTock));
            cmd.Parameters.AddWithValue("$beats", r.BeatCount);
            cmd.Parameters.AddWithValue("$window", r.WindowSeconds);
            cmd.Parameters.AddWithValue("$recorded", p.RecordedAt.ToString("o", CultureInfo.InvariantCulture));
            cmd.Parameters.Add("$png", SqliteType.Blob).Value = (object?)p.TraceImagePng ?? DBNull.Value;
            cmd.Parameters.AddWithValue("$coax", r.CoAxial ? 1 : 0);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return s.Id;
    }

    public void UpdateSessionNotes(long sessionId, string notes)
    {
        using var con = db.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "UPDATE sessions SET notes = $notes WHERE id = $id";
        cmd.Parameters.AddWithValue("$notes", notes ?? "");
        cmd.Parameters.AddWithValue("$id", sessionId);
        cmd.ExecuteNonQuery();
    }

    public void DeleteSession(long id) => Execute("DELETE FROM sessions WHERE id = $id", id);

    public static void Validate(Watch w)
    {
        if (string.IsNullOrWhiteSpace(w.Name)) throw new ArgumentException("Give the watch a name.");
        if (w.Bph is int bph && !WatchMath.IsValidBeatRate(bph))
            throw new ArgumentException($"Beat rate {w.Bph} bph is outside 3600–72000 and is not a tuning fork of 100–1000 Hz (or use Auto-detect).");
        if (w.LiftAngle is < 10 or > 90) throw new ArgumentException($"Lift angle {w.LiftAngle}° is outside 10–90°.");
    }

    private void Execute(string sql, long id)
    {
        using var con = db.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    private static Watch ReadWatch(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        Name = r.GetString(1),
        Brand = r.GetString(2),
        Model = r.GetString(3),
        Reference = r.GetString(4),
        SerialNumber = r.GetString(5),
        Owner = r.GetString(6),
        MovementId = r.IsDBNull(7) ? null : r.GetInt64(7),
        MovementName = r.GetString(8),
        Bph = r.GetInt32(9) is > 0 and var bph ? bph : null,
        LiftAngle = r.GetDouble(10),
        Notes = r.GetString(11),
        Created = ParseDate(r.GetString(12)),
        InputDeviceId = r.IsDBNull(13) ? null : r.GetString(13),
        InputGainDb = r.IsDBNull(14) ? null : r.GetDouble(14),
        TriggerLevel = r.IsDBNull(15) ? null : r.GetDouble(15),
        CoAxial = r.GetInt32(16) != 0,
    };

    private static MeasurementSession ReadSession(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        WatchId = r.GetInt64(1),
        Date = ParseDate(r.GetString(2)),
        Bph = r.GetInt32(3),
        LiftAngle = r.GetDouble(4),
        Notes = r.GetString(5),
    };

    private static List<PositionResult> ReadPositions(SqliteConnection con, MeasurementSession s, bool includeImages)
    {
        using var cmd = con.CreateCommand();
        cmd.CommandText = $"""
            SELECT position, rate, beat_error, amplitude, amplitude_tick, amplitude_tock, beat_count, window_seconds, recorded,
                {(includeImages ? "trace_png" : "NULL")}, coaxial
            FROM session_positions WHERE session_id = $s ORDER BY position
            """;
        cmd.Parameters.AddWithValue("$s", s.Id);
        using var r = cmd.ExecuteReader();
        var list = new List<PositionResult>();
        while (r.Read())
        {
            var result = new MeasurementResult(s.Bph, r.GetDouble(1), r.GetDouble(2),
                ReadNullable(r, 3), ReadNullable(r, 4), ReadNullable(r, 5), r.GetInt32(6), r.GetDouble(7), r.GetInt32(10) != 0);
            list.Add(new PositionResult((WatchPosition)r.GetInt32(0), result, ParseDate(r.GetString(8)),
                r.IsDBNull(9) ? null : (byte[])r.GetValue(9)));
        }
        return list;
    }

    private static object Nullable(double v) => double.IsNaN(v) ? DBNull.Value : v;
    private static double ReadNullable(SqliteDataReader r, int i) => r.IsDBNull(i) ? double.NaN : r.GetDouble(i);
    private static DateTime ParseDate(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
