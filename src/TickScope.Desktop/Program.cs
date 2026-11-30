using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

namespace TickScope.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Renamed from TickScope (1.11): bring its data folder over before anything reads it.
        Core.Data.TickScopeDatabase.MoveLegacyDataFolder();
        // On Linux, logging out or "kill" ends the program with a signal: close the windows as if by hand instead,
        // so the input level is restored and the database released.
        var signals = OperatingSystem.IsWindows() ? []
            : new[] { PosixSignal.SIGTERM, PosixSignal.SIGINT, PosixSignal.SIGHUP }.Select(s => PosixSignalRegistration.Create(s, CloseGracefully)).ToList();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        foreach (var s in signals) s.Dispose();
    }

    private static void CloseGracefully(PosixSignalContext context)
    {
        context.Cancel = true;
        Dispatcher.UIThread.Post(() => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown());
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
