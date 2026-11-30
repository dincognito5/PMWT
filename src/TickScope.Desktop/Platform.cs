using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TickScope.Desktop;

/// <summary>The few things that differ between operating systems, outside audio.</summary>
public static class Platform
{
    /// <summary>What the computer's own clock is called in messages.</summary>
    public static string ClockName => OperatingSystem.IsWindows() ? "the Windows clock" : "the computer's clock";

    /// <summary>Where a microphone's input level is set, for tooltips.</summary>
    public static string GainName => OperatingSystem.IsWindows() ? "Windows input level" : "system input level";

    private static Process? _inhibitor;

    /// <summary>Keeps the computer from sleeping while on (sleep would stop the microphone).</summary>
    public static void KeepAwake(bool on)
    {
        if (OperatingSystem.IsWindows()) SetThreadExecutionState(on ? 0x80000001u : 0x80000000u); // ES_CONTINUOUS | ES_SYSTEM_REQUIRED
        else if (OperatingSystem.IsLinux()) Inhibit(on);
    }

    /// <summary>
    /// On Linux, systemd-inhibit holds off sleep for as long as the command it runs (here an endless sleep); ending
    /// that process lifts it. Without systemd the computer may sleep, as it would anyway.
    /// </summary>
    private static void Inhibit(bool on)
    {
        if (!on)
        {
            try { _inhibitor?.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            _inhibitor?.Dispose();
            _inhibitor = null;
            return;
        }
        if (_inhibitor is { HasExited: false }) return;
        try
        {
            var start = new ProcessStartInfo("systemd-inhibit") { UseShellExecute = false };
            foreach (string a in new[] { "--what=sleep:idle", "--who=PMWT", "--why=Calibrating the microphone clock", "sleep", "infinity" })
                start.ArgumentList.Add(a);
            _inhibitor = Process.Start(start);
        }
        catch (System.ComponentModel.Win32Exception) { /* no systemd-inhibit */ }
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
