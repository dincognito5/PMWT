using TickScope.Core.Data;

namespace TickScope.Desktop;

/// <summary>
/// Where the watch database lives. Settings stay on each computer (in the data folder: microphones, gains and clock
/// calibrations belong to that computer), but the database can be put in any folder, such as a NAS share, so several
/// computers see the same watches. The choice is kept in a small file next to the settings.
/// </summary>
public static class DataLocation
{
    private static string FilePath => Path.Combine(TickScopeDatabase.DataFolder, "database-location.txt");

    /// <summary>Automatic daily backups: always on this computer, so they survive the NAS being away.</summary>
    public static string BackupFolder => Path.Combine(TickScopeDatabase.DataFolder, "Backups");
    public const int BackupsKept = 14;

    /// <summary>The chosen database folder, or null for the default (this computer's data folder).</summary>
    public static string? Get()
    {
        try
        {
            string folder = File.Exists(FilePath) ? File.ReadAllText(FilePath).Trim() : "";
            return folder.Length > 0 ? folder : null;
        }
        catch (IOException) { return null; }
    }

    public static void Set(string? folder)
    {
        Directory.CreateDirectory(TickScopeDatabase.DataFolder);
        if (folder == null || IsDefault(folder)) File.Delete(FilePath);
        else File.WriteAllText(FilePath, folder);
    }

    public static bool IsDefault(string folder) => SameFolder(folder, TickScopeDatabase.DataFolder);

    /// <summary>Whether two paths name the same folder (ignoring case on Windows, where file names do).</summary>
    public static bool SameFolder(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
