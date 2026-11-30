using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using TickScope.Core.Data;

namespace TickScope.Desktop;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override async void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        // Questions asked before the main window exists must not end the app when their window closes.
        desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        var opened = await Startup.OpenDatabaseAsync();
        if (opened == null)
        {
            desktop.Shutdown();
            return;
        }
        var main = new MainWindow(opened.Value.Db, opened.Value.Lock, opened.Value.Note);
        desktop.MainWindow = main;
        main.Show();
    }

    /// <summary>
    /// Closes PMWT (saving settings and releasing the database, as on any close) and starts it again with the
    /// same arguments: used after moving or restoring the database, which every window has open.
    /// </summary>
    public static void Restart()
    {
        if (Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        desktop.MainWindow?.Close();
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        foreach (string a in Environment.GetCommandLineArgs().Skip(1)) start.ArgumentList.Add(a);
        Process.Start(start);
        desktop.Shutdown();
    }
}
