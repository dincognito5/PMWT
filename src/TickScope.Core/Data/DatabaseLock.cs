using System.Globalization;

namespace TickScope.Core.Data;

/// <summary>Who has a database open, from its "in use" marker.</summary>
public sealed record DatabaseUser(string Machine, string User, int ProcessId, DateTime LastSeenUtc);

/// <summary>
/// Marks a database as in use, so a second computer opening the same file (on a NAS, say) can warn first.
/// SQLite's own locking over network shares is not always reliable, and two computers writing at once can damage
/// the file. The marker is a small text file next to the database ("tickscope.db.inuse") that the app refreshes
/// while it runs and deletes when it closes; one left behind by a crash is ignored once it is stale.
/// </summary>
public sealed class DatabaseLock(string databasePath, string machine, string user, int processId, Func<int, bool>? isRunning = null)
{
    // Whether PMWT (or TickScope, as it was called up to 1.10) is running with this process id on this computer
    // (a marker left by one that crashed is not a user).
    private readonly Func<int, bool> _isRunning = isRunning ?? (pid =>
    {
        try
        {
            string name = System.Diagnostics.Process.GetProcessById(pid).ProcessName;
            return name.StartsWith("PMWT", StringComparison.OrdinalIgnoreCase) || name.StartsWith("TickScope", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
    });

    /// <summary>A marker not refreshed for this long is from a PMWT that is no longer running.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(10);
    /// <summary>How often a running PMWT refreshes its marker.</summary>
    public static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(2);

    public static DatabaseLock ForThisProcess(string databasePath) =>
        new(databasePath, Environment.MachineName, Environment.UserName, Environment.ProcessId);

    public string MarkerPath => databasePath + ".inuse";

    /// <summary>Someone else (another computer, or another PMWT here) who has the database open now, or null.</summary>
    public DatabaseUser? OtherUser(DateTime nowUtc)
    {
        var current = Read();
        if (current == null || nowUtc - current.LastSeenUtc > StaleAfter) return null;
        if (!string.Equals(current.Machine, machine, StringComparison.OrdinalIgnoreCase)) return current;
        return current.ProcessId == processId || !_isRunning(current.ProcessId) ? null : current;
    }

    /// <summary>Writes (or refreshes) the marker. Failures are ignored: the marker is only a courtesy.</summary>
    public void Refresh(DateTime nowUtc)
    {
        try
        {
            File.WriteAllText(MarkerPath, string.Join("\n", machine, user, processId.ToString(CultureInfo.InvariantCulture),
                nowUtc.ToString("o", CultureInfo.InvariantCulture)));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Removes the marker if it is ours.</summary>
    public void Release()
    {
        try
        {
            var current = Read();
            if (current != null && string.Equals(current.Machine, machine, StringComparison.OrdinalIgnoreCase) && current.ProcessId == processId)
                File.Delete(MarkerPath);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private DatabaseUser? Read()
    {
        try
        {
            if (!File.Exists(MarkerPath)) return null;
            var parts = File.ReadAllText(MarkerPath).Split('\n');
            if (parts.Length < 4 || !int.TryParse(parts[2], CultureInfo.InvariantCulture, out int pid)
                || !DateTime.TryParse(parts[3], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var seen))
                return null;
            return new DatabaseUser(parts[0], parts[1], pid, seen);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}
