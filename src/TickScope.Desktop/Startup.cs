using TickScope.Core.Data;

namespace TickScope.Desktop;

/// <summary>Opening the watch database before the main window appears.</summary>
public static class Startup
{
    /// <summary>
    /// Opens the watch database: in the folder chosen under Data &amp; backup (e.g. on a NAS), else this computer's
    /// data folder. If the chosen folder can't be reached the user can retry or use the local database for now; if
    /// another PMWT has the database open, they are warned first. Starts the daily backup. Null if the user
    /// chose to close PMWT.
    /// </summary>
    public static async Task<(TickScopeDatabase Db, DatabaseLock Lock, string? Note)?> OpenDatabaseAsync()
    {
        string? chosen = DataLocation.Get();
        string folder = chosen ?? TickScopeDatabase.DataFolder;
        string? note = null;
        while (chosen != null && !Directory.Exists(chosen))
        {
            var answer = await Dialogs.Show(null,
                $"PMWT can't reach the folder your database is kept in:\n{chosen}\n\nIf it is on a NAS or network drive, " +
                "check that it is switched on and connected.\n\nYes: try again\nNo: use the database on this computer for now\nCancel: close PMWT",
                "PMWT", DialogButtons.YesNoCancel, DialogIcon.Warning);
            if (answer == DialogAnswer.Cancel) return null;
            if (answer == DialogAnswer.No)
            {
                folder = TickScopeDatabase.DataFolder;
                note = $"Using the database on this computer: {chosen} could not be reached";
                break;
            }
        }

        TickScopeDatabase db;
        try
        {
            db = TickScopeDatabase.OpenIn(folder);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            await Dialogs.Show(null,
                $"PMWT can't open its database in this folder:\n{folder}\n\n{ex.Message}\n\nCheck that the folder and the " +
                "database in it can be written to by you. (On Linux, files made by starting PMWT with sudo belong to root.)",
                "PMWT", DialogButtons.Ok, DialogIcon.Error);
            return null;
        }
        var dbLock = DatabaseLock.ForThisProcess(db.Path);
        if (dbLock.OtherUser(DateTime.UtcNow) is { } other)
        {
            string where = string.Equals(other.Machine, Environment.MachineName, StringComparison.OrdinalIgnoreCase)
                ? "in another PMWT window on this computer" : $"on {other.Machine} ({other.User})";
            int minutes = (int)Math.Max(1, (DateTime.UtcNow - other.LastSeenUtc).TotalMinutes);
            if (!await Dialogs.Ask(null,
                    $"This database is open {where}, active {minutes} min ago:\n{db.Path}\n\nUsing the same database from two places at once " +
                    "can damage it. Close PMWT there first if you can.\n\nOpen it here anyway?", "PMWT", DialogIcon.Warning))
                return null;
        }
        dbLock.Refresh(DateTime.UtcNow);

        // A copy a day, kept on this computer; never holds up starting.
        _ = Task.Run(() =>
        {
            try { db.DailyBackup(DataLocation.BackupFolder, DataLocation.BackupsKept, DateTime.Today); }
            catch (Exception) { /* a missed daily backup is not worth interrupting anyone for */ }
        });
        return (db, dbLock, note);
    }
}
