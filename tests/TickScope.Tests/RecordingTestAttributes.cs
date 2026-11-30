namespace TickScope.Tests;

/// <summary>
/// Recordings of real watches are personal data and are not kept in git: they live only in
/// tests/TickScope.Tests/Recordings on the machine that made them. Tests that need them are
/// skipped (not failed) where that folder has no recordings.
/// </summary>
internal static class Recordings
{
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "Recordings");

    public static string PathOf(string file) => Path.Combine(Folder, file);

    public static bool Available => Directory.Exists(Folder) && Directory.EnumerateFiles(Folder, "*.wav").Any();

    public const string SkipReason = "Watch recordings are kept locally only (not in git); put WAV files in tests/TickScope.Tests/Recordings to run this.";
}

/// <summary>A fact that needs the local watch recordings.</summary>
public sealed class RecordingFactAttribute : FactAttribute
{
    public RecordingFactAttribute()
    {
        if (!Recordings.Available) Skip = Recordings.SkipReason;
    }
}

/// <summary>A theory that needs the local watch recordings.</summary>
public sealed class RecordingTheoryAttribute : TheoryAttribute
{
    public RecordingTheoryAttribute()
    {
        if (!Recordings.Available) Skip = Recordings.SkipReason;
    }
}
