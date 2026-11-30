using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using TickScope.Core.Audio;
using TickScope.Core.Data;

namespace TickScope.Desktop;

/// <summary>A check in the log.</summary>
public sealed class CheckRow(TimeCheck check, TimeCheckRow row)
{
    public TimeCheck Check => check;
    public string When => check.TrueUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    public string Offset => $"{check.OffsetSeconds:+0.0;-0.0;0.0} s";
    public string Change => row.Check.NewRun || double.IsNaN(row.ChangeSeconds) ? "watch set / start" : $"{row.ChangeSeconds:+0.0;-0.0;0.0} s";
    public string Over => double.IsNaN(row.ElapsedDays) ? "" : TimeChecksWindow.FormatSpan(row.ElapsedDays);
    public string Rate => double.IsNaN(row.RateSecPerDay) ? "" : $"{row.RateSecPerDay:+0.0;-0.0;0.0} s/day";
    public string Reference => check.UncertaintySeconds is double u ? $"{check.Source} (±{u:0.00} s)" : check.Source;
    public string Notes { get => check.Notes; set => check.Notes = value ?? ""; }
}

/// <summary>
/// Compares a watch with a reference clock now and then, to follow its drift in real use: type the time
/// the watch will show, press Mark when it does, and the difference is logged.
/// </summary>
public partial class TimeChecksWindow : Window
{
    /// <summary>A watch more than this far out probably had a mistyped time; ask before saving.</summary>
    private const double SuspiciousOffsetSeconds = 600;
    private static readonly TimeSpan ResyncInterval = TimeSpan.FromMinutes(10);
    private static readonly IBrush Muted = new ImmutableSolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xAE));
    private static readonly IBrush Ready = new ImmutableSolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80));
    private static readonly IBrush Caution = new ImmutableSolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));

    private readonly WatchRepository _repo;
    private readonly Watch _watch;
    private readonly ReferenceClock _clock = new();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly CancellationTokenSource _closing = new();
    private bool _syncing, _asking;

    public TimeChecksWindow(WatchRepository repo, Watch watch)
    {
        InitializeComponent();
        WindowFit.Apply(this);
        _repo = repo;
        _watch = watch;
        Title = $"Time checks — {watch.Name}";
        WatchText.Text = watch.Name;
        PlotStyle.ApplyDark(DriftPlot.Plot, "Watch offset from reference", "", "Seconds ahead (+) / behind (−)");
        _tick.Tick += (_, _) => OnTick();
        // Space marks, unless the user is typing in a text box or editing the log. Seen before any control handles it.
        AddHandler(KeyDownEvent, Window_PreviewKeyDown, RoutingStrategies.Tunnel);
        Opened += async (_, _) =>
        {
            SetNextMinute();
            Refresh();
            _tick.Start();
            await Sync();
        };
        Closing += (_, _) =>
        {
            _closing.Cancel();
            _tick.Stop();
        };
    }

    internal static string FormatSpan(double days) =>
        days >= 1 ? $"{days:0.0} days" : days * 24 >= 1 ? $"{days * 24:0.0} h" : $"{days * 1440:0} min";

    // ------------------------------------------------------------------ reference clock

    private async Task Sync()
    {
        if (_syncing) return;
        _syncing = true;
        SyncButton.IsEnabled = false;
        SourceText.Text = "Contacting an internet time server…";
        try
        {
            await _clock.SyncAsync(_closing.Token);
        }
        catch (OperationCanceledException) { return; }
        finally
        {
            _syncing = false;
            SyncButton.IsEnabled = true;
        }
        ShowSource();
    }

    private void ShowSource()
    {
        var now = _clock.Now;
        if (now.UncertaintySeconds is double u)
        {
            string system = _clock.WindowsClockError is double e && Math.Abs(e) >= 0.05
                ? $" {Capitalised(Platform.ClockName)} is {Math.Abs(e):0.0} s {(e < 0 ? "fast" : "slow")}."
                : "";
            SourceText.Text = $"Internet time from {now.Source}, good to ±{u:0.00} s.{system}";
            SourceText.Foreground = Muted;
        }
        else
        {
            SourceText.Text = $"No internet time server answered, so this is {Platform.ClockName}, which can be a second or more out. "
                + "Checks are still saved, marked as such. Press Resync to try again.";
            SourceText.Foreground = Caution;
        }
    }

    private static string Capitalised(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private void Sync_Click(object? sender, RoutedEventArgs e) => _ = Sync();

    private void OnTick()
    {
        var local = _clock.Now.Utc.ToLocalTime();
        ClockText.Text = local.ToString("HH:mm:ss.") + (local.Millisecond / 100);
        if (TimeCheck.TryParseTimeOfDay(TargetBox.Text ?? "", out var target))
        {
            double toGo = TimeCheck.OffsetFor(target, local);
            CountdownText.Text = toGo > 0.5 ? $"in {toGo:0} s" : toGo > -3 ? "now!" : "passed";
            CountdownText.Foreground = toGo is <= 5 and > -3 ? Ready : Muted;
        }
        else CountdownText.Text = "";
        if (!_syncing && _clock.SinceSync is { } since && since > ResyncInterval) _ = Sync();
    }

    // ------------------------------------------------------------------ marking

    private void SetNextMinute()
    {
        // At least 15 s to get ready, by the reference clock.
        var t = _clock.Now.Utc.ToLocalTime().AddSeconds(15);
        var next = new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0).AddMinutes(1);
        TargetBox.Text = next.ToString("HH:mm:ss");
    }

    private void NextMinute_Click(object? sender, RoutedEventArgs e) => SetNextMinute();

    private void TargetBox_TextChanged(object? sender, TextChangedEventArgs e) => TargetBox.ClearValue(BorderBrushProperty);

    /// <summary>The button clicks on press (ClickMode Press), so this is the moment of the press.</summary>
    private void MarkButton_Click(object? sender, RoutedEventArgs e) => _ = Mark(Stopwatch.GetTimestamp());

    private void Window_PreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || FocusManager?.GetFocusedElement() is TextBox || ChecksGrid.IsKeyboardFocusWithin) return;
        _ = Mark(Stopwatch.GetTimestamp());
        e.Handled = true;
    }

    private async Task Mark(long timestamp)
    {
        var reference = _clock.At(timestamp); // first, so nothing below delays the moment
        if (_asking) return;
        if (!TimeCheck.TryParseTimeOfDay(TargetBox.Text ?? "", out var shows))
        {
            TargetBox.BorderBrush = Brushes.IndianRed;
            ResultText.Text = "Type the time the watch will show first, e.g. 14:05:00.";
            return;
        }
        double offset = TimeCheck.OffsetFor(shows, reference.Utc.ToLocalTime());
        if (Math.Abs(offset) > SuspiciousOffsetSeconds)
        {
            _asking = true;
            bool sure = await Dialogs.Ask(this, $"That would make the watch {FormatOffset(offset)}. Was {TargetBox.Text} really the time it showed?", "Time checks");
            _asking = false;
            if (!sure) return;
        }

        var previous = _repo.GetTimeChecks(_watch.Id).LastOrDefault();
        var check = new TimeCheck
        {
            WatchId = _watch.Id,
            TrueUtc = reference.Utc,
            OffsetSeconds = offset,
            UncertaintySeconds = reference.UncertaintySeconds,
            Source = reference.Source,
            NewRun = NewRunBox.IsChecked == true || previous == null,
            Notes = (NotesBox.Text ?? "").Trim(),
        };
        _repo.SaveTimeCheck(check);

        string since = "";
        if (previous != null && !check.NewRun)
        {
            double days = (check.TrueUtc - previous.TrueUtc).TotalDays;
            double change = check.OffsetSeconds - previous.OffsetSeconds;
            since = $" Since the last check {FormatSpan(days)} ago it {(change >= 0 ? "gained" : "lost")} {Math.Abs(change):0.0} s"
                + (days >= DriftLog.MinRateDays ? $" ({change / days:+0.0;-0.0} s/day)." : ".");
        }
        ResultText.Text = $"Saved: the watch is {FormatOffset(offset)}.{since}";
        NewRunBox.IsChecked = false;
        NotesBox.Text = "";
        SetNextMinute();
        Refresh();
    }

    private static string FormatOffset(double s) =>
        Math.Abs(s) < 0.05 ? "exactly on time" : $"{Math.Abs(s):0.0} s {(s > 0 ? "ahead" : "behind")}";

    // ------------------------------------------------------------------ log, summary and chart

    private void Refresh()
    {
        var checks = _repo.GetTimeChecks(_watch.Id);
        var rows = DriftLog.Rows(checks);
        ChecksGrid.ItemsSource = rows.Select(r => new CheckRow(r.Check, r)).Reverse().ToList();

        var runs = DriftLog.Runs(checks);
        if (runs.Count == 0)
            SummaryText.Text = "No checks yet. Set the watch (or note how far out it is), wind it, and mark it against the reference. "
                + "Come back after a day or more and mark it again to see its drift.";
        else
        {
            var run = runs[^1];
            var last = checks.OrderBy(c => c.TrueUtc).Last();
            SummaryText.Text = double.IsNaN(run.RateSecPerDay)
                ? $"Watch {FormatOffset(last.OffsetSeconds)} at the last check. "
                  + (run.Count == 1 ? "Mark it again later" : "These checks are too close together for a rate: mark it again")
                  + " after a few hours, or better a day, to see its drift."
                : $"This run: {run.Count} checks over {FormatSpan(run.Days)}, average {run.RateSecPerDay:+0.0;-0.0} s/day "
                  + $"(±{run.UncertaintySecPerDay:0.0#}). Last check: {FormatOffset(last.OffsetSeconds)}."
                  + (runs.Count > 1 ? $" {runs.Count - 1} earlier run{(runs.Count > 2 ? "s" : "")} in the log." : "");
        }
        Plot(checks);
    }

    private void Plot(List<TimeCheck> checks)
    {
        var plot = DriftPlot.Plot;
        plot.Clear();
        var colors = new[] { PlotStyle.Line, PlotStyle.Tock, PlotStyle.Tick, PlotStyle.Marker };
        foreach (var run in DriftLog.Rows(checks).GroupBy(r => r.Run))
        {
            var xs = run.Select(r => r.Check.TrueUtc.ToLocalTime().ToOADate()).ToArray();
            var ys = run.Select(r => r.Check.OffsetSeconds).ToArray();
            var s = plot.Add.Scatter(xs, ys, colors[run.Key % colors.Length]);
            s.MarkerSize = 8;
            s.LineWidth = 2;
        }
        plot.Axes.DateTimeTicksBottom();
        plot.Axes.AutoScale();
        if (checks.Count <= 1)
        {
            double x = (checks.Count == 1 ? checks[0].TrueUtc : DateTime.UtcNow).ToLocalTime().ToOADate();
            plot.Axes.SetLimitsX(x - 1, x + 1);
        }
        DriftPlot.Refresh();
    }

    private void ChecksGrid_SelectionChanged(object? sender, SelectionChangedEventArgs e) =>
        DeleteButton.IsEnabled = ChecksGrid.SelectedItem != null;

    private void ChecksGrid_CellEditEnded(object? sender, DataGridCellEditEndedEventArgs e)
    {
        // The binding has written the new note by now.
        if (e.EditAction == DataGridEditAction.Commit && e.Row.DataContext is CheckRow row) _repo.SaveTimeCheck(row.Check);
    }

    private async void Delete_Click(object? sender, RoutedEventArgs e)
    {
        if (ChecksGrid.SelectedItem is not CheckRow row) return;
        if (!await Dialogs.Ask(this, $"Delete the check of {row.When}?", "Time checks")) return;
        _repo.DeleteTimeCheck(row.Check.Id);
        Refresh();
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
