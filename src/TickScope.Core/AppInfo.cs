using System.Reflection;

namespace TickScope.Core;

/// <summary>Version of this build, from Directory.Build.props plus the git commit it was built from.</summary>
public static class AppInfo
{
    private static readonly string Informational =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    /// <summary>Release version, e.g. "1.0.0".</summary>
    public static string Version => Informational.Split('+')[0];

    /// <summary>Short commit hash the build came from, or empty if built outside git.</summary>
    public static string Commit => Informational.Split('+') is [_, var hash, ..] ? hash[..Math.Min(7, hash.Length)] : "";

    /// <summary>"1.0.0 (3f2a1c9)", or just the version without a commit.</summary>
    public static string DisplayVersion => Commit.Length > 0 ? $"{Version} ({Commit})" : Version;
}
