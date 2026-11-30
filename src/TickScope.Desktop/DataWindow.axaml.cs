using Avalonia.Controls;
using Avalonia.Interactivity;
using TickScope.Core.Data;

namespace TickScope.Desktop;

/// <summary>Where the watch database is kept, and backing it up or restoring it.</summary>
public partial class DataWindow : Window
{
    private readonly TickScopeDatabase _db;

    public DataWindow(TickScopeDatabase db)
    {
        InitializeComponent();
        WindowFit.Apply(this);
        _db = db;
        Refresh();
    }

    private string CurrentFolder => Path.GetDirectoryName(_db.Path)!;

    private void Refresh()
    {
        PathBox.Text = _db.Path;
        SummaryText.Text = TickScopeDatabase.Inspect(_db.Path)?.Describe() ?? "";
        NetworkText.IsVisible = _db.IsOnNetwork;
        LocalButton.IsEnabled = !DataLocation.IsDefault(CurrentFolder) || DataLocation.Get() != null;
        AutoBackupText.Text = $"A copy is saved automatically on this computer each day you use PMWT, and the last " +
            $"{DataLocation.BackupsKept} are kept, in {DataLocation.BackupFolder}. Back up to another drive now and then too.";
    }

    // ------------------------------------------------------------------ location

    private async void Move_Click(object? sender, RoutedEventArgs e)
    {
        string? folder = await Pickers.OpenFolder(this, "Choose the folder to keep your PMWT database in (for example on your NAS)");
        if (folder == null) return;
        if (DataLocation.SameFolder(folder, CurrentFolder))
        {
            await Say("The database is already in that folder.");
            return;
        }
        if (!CanWrite(folder))
        {
            await Say($"PMWT can't write to:\n{folder}\n\nChoose a folder you have permission to change.", DialogIcon.Warning);
            return;
        }
        await SwitchTo(folder, moving: true);
    }

    private async void Local_Click(object? sender, RoutedEventArgs e) => await SwitchTo(TickScopeDatabase.DataFolder, moving: false);

    /// <summary>
    /// Uses the database in <paramref name="folder"/> from now on. If there is already one there, the user chooses
    /// between it and this one; otherwise this one is copied there. Anything replaced is backed up first.
    /// </summary>
    private async Task SwitchTo(string folder, bool moving)
    {
        string target = Path.Combine(folder, TickScopeDatabase.FileName);
        var mine = TickScopeDatabase.Inspect(_db.Path);
        var theirs = TickScopeDatabase.Inspect(target);
        bool copy;
        if (File.Exists(target) && theirs == null)
        {
            await Say($"There is a file called {TickScopeDatabase.FileName} in that folder that isn't a PMWT database:\n{target}\n\n" +
                "Choose another folder, or move that file away first.", DialogIcon.Warning);
            return;
        }
        if (theirs != null)
        {
            var answer = await Dialogs.Show(this,
                $"That folder already has a PMWT database:\n{theirs.Describe()}\n\nThe one you are using now:\n{mine?.Describe()}\n\n" +
                $"Yes: use the database that is there{(moving ? " (for example one your other computer uses)" : "")}\n" +
                "No: replace it with the one you are using now (it is backed up first)\nCancel: leave things as they are",
                Title!, DialogButtons.YesNoCancel, DialogIcon.Question);
            if (answer == DialogAnswer.Cancel) return;
            copy = answer == DialogAnswer.No;
        }
        else
        {
            if (await Dialogs.Show(this,
                    $"Copy your database ({mine?.Describe()}) to\n{folder}\nand keep it there from now on?\n\n" +
                    "The copy on this computer is left as it is.", Title!, DialogButtons.OkCancel, DialogIcon.Question) != DialogAnswer.Ok)
                return;
            copy = true;
        }

        var other = new DatabaseLock(target, Environment.MachineName, Environment.UserName, Environment.ProcessId).OtherUser(DateTime.UtcNow);
        if (other != null && !await Dialogs.Ask(this,
                $"That database is open on {other.Machine} ({other.User}) right now. Using it from two computers at once can damage it.\n\nContinue anyway?",
                Title!, DialogIcon.Warning))
            return;

        try
        {
            if (copy)
            {
                if (theirs != null) BackUpFile(target, "replaced");
                _db.BackupTo(target);
            }
            DataLocation.Set(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            await Say($"That didn't work, and nothing was changed:\n{ex.Message}", DialogIcon.Error);
            return;
        }
        await Say($"PMWT will now restart and use the database in:\n{folder}");
        App.Restart();
    }

    private static bool CanWrite(string folder)
    {
        try
        {
            string probe = Path.Combine(folder, $".tickscope-{Environment.ProcessId}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // ------------------------------------------------------------------ backups

    private async void Backup_Click(object? sender, RoutedEventArgs e)
    {
        string? path = await Pickers.SaveFile(this, "Back up the PMWT database", $"PMWT backup {DateTime.Now:yyyy-MM-dd}.db",
            "PMWT database", "db", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        if (path == null) return;
        try
        {
            _db.BackupTo(path);
            await Say($"Backed up to:\n{path}\n\n{TickScopeDatabase.Inspect(path)?.Describe()}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            await Say($"The backup failed:\n{ex.Message}", DialogIcon.Error);
        }
    }

    private async void Restore_Click(object? sender, RoutedEventArgs e)
    {
        string? path = await Pickers.OpenFile(this, "Restore the PMWT database from a backup", "PMWT database", "db", DataLocation.BackupFolder);
        if (path == null) return;
        var backup = TickScopeDatabase.Inspect(path);
        if (backup == null)
        {
            await Say("That file is not a PMWT database.", DialogIcon.Warning);
            return;
        }
        if (await Dialogs.Show(this,
                $"Replace your database with this backup?\n\nBackup: {backup.Describe()}\nNow: {TickScopeDatabase.Inspect(_db.Path)?.Describe()}\n\n" +
                $"Your current data is backed up first, to {DataLocation.BackupFolder}. PMWT restarts afterwards.",
                Title!, DialogButtons.OkCancel, DialogIcon.Question) != DialogAnswer.Ok)
            return;
        try
        {
            BackUpFile(_db.Path, "before-restore");
            _db.RestoreFrom(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            await Say($"The restore failed:\n{ex.Message}", DialogIcon.Error);
            return;
        }
        await Say("Restored. PMWT will now restart.");
        App.Restart();
    }

    /// <summary>A safety copy of a database file in the backups folder before it is replaced.</summary>
    private static void BackUpFile(string path, string why)
    {
        string copy = Path.Combine(DataLocation.BackupFolder, $"{why}-{DateTime.Now:yyyy-MM-dd-HHmmss}.db");
        TickScopeDatabase.CopyDatabase(path, copy);
    }

    private async void OpenDatabaseFolder_Click(object? sender, RoutedEventArgs e) => await Pickers.ShowFolder(this, CurrentFolder);

    private async void OpenBackups_Click(object? sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(DataLocation.BackupFolder);
        await Pickers.ShowFolder(this, DataLocation.BackupFolder);
    }

    private Task<DialogAnswer> Say(string message, DialogIcon icon = DialogIcon.Information) =>
        Dialogs.Show(this, message, Title!, DialogButtons.Ok, icon);

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
