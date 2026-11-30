using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using TickScope.Core.Analysis;
using TickScope.Core.Data;
using TickScope.Core.Reports;

namespace TickScope.Desktop;

/// <summary>A saved measurement in the history list.</summary>
public sealed class SessionRow(MeasurementSession session)
{
    public MeasurementSession Session => session;
    public string DateText => session.Date.ToString("yyyy-MM-dd HH:mm");
    public string Positions => string.Join(" ", session.Positions.Select(p => p.Position.Code()));
    public string Rate => session.Summary is { } s ? $"{s.MeanRate:+0.0;-0.0;0.0} s/d" : "–";
    public string Delta => session.Summary is { } s ? $"{s.RateDelta:0.0} s/d" : "–";
    public string Amplitude => session.Summary is { } s ? ReportSummary.FormatAmplitude(s.MeanAmplitude, s.MeanAmplitudeUncertain, s.MeanAmplitudeOneSided) : "–";
    public string BeatError => session.Summary is { } s ? ReportSummary.FormatBeatError(s.MaxBeatError) : "–";
    public string Notes { get; set; } = session.Notes;
}

/// <summary>The user's own watches: details, timing parameters and saved measurement history.</summary>
public partial class WatchesWindow : Window
{
    private const string ManualMovement = "(not in movement database)";
    private const string AutoBph = "Auto-detect";

    private readonly WatchRepository _watches;
    private readonly MovementRepository _movements;
    private readonly List<Movement> _movementList = [];
    private Watch? _current;
    private List<MeasurementSession> _sessions = [];
    private bool _loading, _dirty, _closeConfirmed;

    private readonly TickScopeDatabase _db;

    public WatchesWindow(WatchRepository watches, MovementRepository movements, long? selectId, TickScopeDatabase db)
    {
        InitializeComponent();
        WindowFit.Apply(this);
        _db = db;
        _watches = watches;
        _movements = movements;

        BphCombo.ItemsSource = WatchMath.StandardBph.Select(b => b.ToString())
            .Concat(WatchMath.TuningForkHz.Select(hz => WatchMath.FormatBeatRate(WatchMath.ForkBph(hz)))).Prepend(AutoBph).ToList();
        _movementList = _movements.GetAll();
        MovementCombo.AlwaysShown = ManualMovement;
        MovementCombo.Items = new List<object>(_movementList.Count + 1) { ManualMovement }.Concat(_movementList).ToList();
        MovementCombo.SelectionChanged += (_, _) => MovementCombo_SelectionChanged();

        LoadWatches(selectId);
        Closing += OnClosing;
    }

    /// <summary>The watch picked with "Measure this watch", if any.</summary>
    public Watch? ChosenWatch { get; private set; }

    /// <summary>True if anything was saved or deleted, so the main window should reload its list.</summary>
    public bool Changed { get; private set; }

    private void LoadWatches(long? selectId)
    {
        _loading = true;
        var list = _watches.GetWatches();
        WatchList.ItemsSource = list;
        WatchList.SelectedItem = list.FirstOrDefault(w => w.Id == selectId) ?? list.FirstOrDefault();
        _loading = false;
        ShowWatch(WatchList.SelectedItem as Watch);
    }

    private async void WatchList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        var target = WatchList.SelectedItem as Watch;
        if (_dirty && _current != null)
        {
            // Stay on the edited watch while asking; move on only if the edits were saved or dropped.
            Select(_current.Id);
            if (!await ConfirmLeave()) return;
            if (target != null) Select(target.Id);
        }
        ShowWatch(WatchList.SelectedItem as Watch);
    }

    private void Select(long id)
    {
        _loading = true;
        WatchList.SelectedItem = (WatchList.ItemsSource as List<Watch>)?.FirstOrDefault(w => w.Id == id);
        _loading = false;
    }

    /// <summary>Asks about unsaved edits; false if the user cancelled.</summary>
    private async Task<bool> ConfirmLeave()
    {
        var answer = await Dialogs.Show(this, $"Save changes to \"{(NameBox.Text ?? "").Trim()}\"?", "My watches",
            DialogButtons.YesNoCancel, DialogIcon.Question);
        if (answer == DialogAnswer.Cancel) return false;
        return answer == DialogAnswer.No || await SaveCurrent();
    }

    private void ShowWatch(Watch? watch)
    {
        _current = watch?.Clone();
        _loading = true;
        DetailPanel.IsEnabled = _current != null;
        MeasureButton.IsEnabled = _current != null;
        TimeChecksButton.IsEnabled = _current != null;
        var w = _current ?? new Watch();
        NameBox.Text = w.Name;
        BrandBox.Text = w.Brand;
        ModelBox.Text = w.Model;
        ReferenceBox.Text = w.Reference;
        SerialBox.Text = w.SerialNumber;
        OwnerBox.Text = w.Owner;
        NotesBox.Text = w.Notes;
        BphCombo.Text = w.Bph is int wb ? WatchMath.FormatBeatRate(wb) : AutoBph;
        CoAxialBox.IsChecked = w.CoAxial;
        LiftBox.Text = w.LiftAngle.ToString(CultureInfo.CurrentCulture);
        MovementCombo.SelectedItem = (object?)_movementList.FirstOrDefault(m => m.Id == w.MovementId) ?? ManualMovement;
        MovementNameBox.Text = w.MovementName;
        MovementNameBox.IsVisible = MovementCombo.SelectedItem is not Movement;
        _loading = false;
        SetDirty(false);
        LoadSessions();
    }

    private void LoadSessions()
    {
        _sessions = _current is { Id: > 0 } ? _watches.GetSessions(_current.Id) : [];
        SessionsGrid.ItemsSource = _sessions.Select(s => new SessionRow(s)).ToList();
        NoSessionsText.IsVisible = _sessions.Count == 0;
        HistoryChart.Populate(HistoryPlot.Plot, Points(_sessions), dark: true);
        HistoryPlot.Refresh();
    }

    private static List<(DateTime, ReportSummary)> Points(IEnumerable<MeasurementSession> sessions) =>
        sessions.Where(s => s.Summary != null).Select(s => (s.Date, s.Summary!)).ToList();

    private void Field_Changed(object? sender, RoutedEventArgs e)
    {
        if (!_loading && _current != null) SetDirty(FormDiffers(_current));
    }

    /// <summary>
    /// Whether the form shows anything other than what <see cref="ShowWatch"/> put in it. The controls also raise
    /// their events when nothing was edited (the beat rate box on losing focus, the movement box after a short
    /// delay), so the fields are compared rather than counting events. A new watch always counts as changed.
    /// </summary>
    private bool FormDiffers(Watch w)
    {
        if (w.Id == 0) return true;
        static bool Same(TextBox box, string? shown) => Trimmed(box) == (shown ?? "").Trim();
        var movement = MovementCombo.SelectedItem as Movement;
        return !Same(NameBox, w.Name) || !Same(BrandBox, w.Brand) || !Same(ModelBox, w.Model)
            || !Same(ReferenceBox, w.Reference) || !Same(SerialBox, w.SerialNumber) || !Same(OwnerBox, w.Owner)
            || !Same(NotesBox, w.Notes) || !Same(LiftBox, w.LiftAngle.ToString(CultureInfo.CurrentCulture))
            || (BphCombo.Text ?? "").Trim() != (w.Bph is int wb ? WatchMath.FormatBeatRate(wb) : AutoBph)
            || (CoAxialBox.IsChecked == true) != w.CoAxial
            || movement?.Id != _movementList.FirstOrDefault(m => m.Id == w.MovementId)?.Id // one since deleted shows as manual
            || (movement == null && !Same(MovementNameBox, w.MovementName));
    }

    private void SetDirty(bool dirty)
    {
        _dirty = dirty;
        SaveButton.IsEnabled = dirty;
        SaveStatus.Text = dirty ? "Unsaved changes" : "";
    }

    private void MovementCombo_SelectionChanged()
    {
        if (_loading || _current == null || MovementCombo.SelectedItem == null) return;
        if (MovementCombo.SelectedItem is Movement m)
        {
            BphCombo.Text = m.Bph is int mb ? WatchMath.FormatBeatRate(mb) : AutoBph;
            LiftBox.Text = m.LiftAngle.ToString(CultureInfo.CurrentCulture);
            CoAxialBox.IsChecked = m.CoAxial;
            MovementNameBox.Text = m.DisplayName;
            MovementNameBox.IsVisible = false;
        }
        else
        {
            MovementNameBox.IsVisible = true;
            MovementNameBox.Focus();
        }
        SetDirty(FormDiffers(_current));
    }

    private async void New_Click(object? sender, RoutedEventArgs e)
    {
        if (_dirty && _current != null && !await ConfirmLeave()) return;
        _loading = true;
        WatchList.SelectedItem = null;
        _loading = false;
        ShowWatch(new Watch { Name = "" });
        SetDirty(true);
        NameBox.Focus();
    }

    private async void Save_Click(object? sender, RoutedEventArgs e) => await SaveCurrent();

    private async Task<bool> SaveCurrent()
    {
        if (_current == null) return true;
        if (!await ReadForm(_current)) return false;
        try
        {
            _watches.SaveWatch(_current);
        }
        catch (ArgumentException ex)
        {
            await Dialogs.Warning(this, ex.Message, "My watches");
            return false;
        }
        Changed = true;
        long id = _current.Id;
        _dirty = false;
        LoadWatches(id);
        SaveStatus.Text = "Saved";
        return true;
    }

    private async Task<bool> ReadForm(Watch w)
    {
        int? bph = null;
        string bphText = (BphCombo.Text ?? "").Trim();
        if (!bphText.StartsWith("Auto", StringComparison.OrdinalIgnoreCase) && bphText.Length > 0)
        {
            if (!WatchMath.TryParseBeatRate(bphText, out int b))
            {
                await Dialogs.Warning(this, "Enter the beat rate in beats per hour (e.g. 28800), a tuning fork's frequency (e.g. 360 Hz), or choose Auto-detect.", "My watches");
                return false;
            }
            bph = b;
        }
        if (!double.TryParse(LiftBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double lift))
        {
            await Dialogs.Warning(this, "Enter the lift angle in degrees, e.g. 52.", "My watches");
            return false;
        }
        w.Name = Trimmed(NameBox);
        w.Brand = Trimmed(BrandBox);
        w.Model = Trimmed(ModelBox);
        w.Reference = Trimmed(ReferenceBox);
        w.SerialNumber = Trimmed(SerialBox);
        w.Owner = Trimmed(OwnerBox);
        w.Notes = Trimmed(NotesBox);
        w.Bph = bph;
        w.LiftAngle = lift;
        w.CoAxial = CoAxialBox.IsChecked == true;
        var movement = MovementCombo.SelectedItem as Movement;
        w.MovementId = movement?.Id;
        w.MovementName = movement?.DisplayName ?? Trimmed(MovementNameBox);
        return true;
    }

    private static string Trimmed(TextBox box) => (box.Text ?? "").Trim();

    private async void Delete_Click(object? sender, RoutedEventArgs e)
    {
        if (WatchList.SelectedItem is not Watch w) return;
        int count = _watches.GetSessions(w.Id).Count;
        string extra = count > 0 ? $" and its {count} saved measurement{(count == 1 ? "" : "s")}" : "";
        if (!await Dialogs.Ask(this, $"Delete \"{w.Name}\"{extra}? This cannot be undone.", "My watches", DialogIcon.Warning)) return;
        _watches.DeleteWatch(w.Id);
        Changed = true;
        _dirty = false;
        LoadWatches(null);
    }

    private void SessionsGrid_CellEditEnded(object? sender, DataGridCellEditEndedEventArgs e)
    {
        if (e.EditAction != DataGridEditAction.Commit || e.Row.DataContext is not SessionRow row) return;
        string notes = row.Notes.Trim();
        _watches.UpdateSessionNotes(row.Session.Id, notes);
        row.Session.Notes = notes;
    }

    private void SessionsGrid_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (SessionsGrid.CurrentColumn?.IsReadOnly == true && SessionsGrid.SelectedItem is SessionRow) SessionReport_Click(sender, e);
    }

    private async void SessionReport_Click(object? sender, RoutedEventArgs e)
    {
        if (_current == null || SessionsGrid.SelectedItem is not SessionRow row)
        {
            await Dialogs.Info(this, "Select a measurement in the history list first.", "My watches");
            return;
        }
        var session = _watches.GetSession(row.Session.Id);
        if (session == null) return;

        string? path = await Pickers.SaveFile(this, "Save the report", ReportFileName(_current.Name, session.Date), "PDF document", "pdf");
        if (path == null) return;

        var data = ReportData.ForSession(_current, session, _sessions);
        if (data.History.Count > 0)
            data.HistoryChartPng = HistoryChart.RenderPng(Points(_sessions.Where(s => s.Date <= session.Date)));
        await GenerateAndOpen(this, data, path);
    }

    private async void DeleteSession_Click(object? sender, RoutedEventArgs e)
    {
        if (SessionsGrid.SelectedItem is not SessionRow row) return;
        if (!await Dialogs.Ask(this, $"Delete the measurement of {row.DateText}? This cannot be undone.", "My watches", DialogIcon.Warning)) return;
        _watches.DeleteSession(row.Session.Id);
        Changed = true;
        LoadSessions();
    }

    private async void Measure_Click(object? sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        if (_dirty && !await SaveCurrent()) return;
        ChosenWatch = _current;
        _closeConfirmed = true;
        Close();
    }

    private async void TimeChecks_Click(object? sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        // Checks belong to a saved watch.
        if ((_dirty || _current.Id == 0) && !await SaveCurrent()) return;
        await new TimeChecksWindow(_watches, _current).ShowDialog(this);
    }

    private async void Data_Click(object? sender, RoutedEventArgs e)
    {
        if (_dirty && _current != null && !await SaveCurrent()) return;
        await new DataWindow(_db).ShowDialog(this);
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed || !_dirty || _current == null) return;
        // The question needs an answer before closing: stay open, ask, then close again.
        e.Cancel = true;
        if (!await ConfirmLeave()) return;
        _closeConfirmed = true;
        Close();
    }

    internal static string ReportFileName(string watchName, DateTime date)
    {
        string name = $"Timing report {(watchName.Length > 0 ? watchName + " " : "")}{date:yyyy-MM-dd}.pdf";
        // Characters not allowed in Windows file names, whatever system writes the file (it may go to a shared drive).
        foreach (char c in Path.GetInvalidFileNameChars().Concat("<>:\"/\\|?*")) name = name.Replace(c, '_');
        return name;
    }

    /// <summary>Writes the PDF in the background and opens it with the default viewer.</summary>
    internal static async Task GenerateAndOpen(Window owner, ReportData data, string path)
    {
        owner.Cursor = new Cursor(StandardCursorType.Wait);
        try
        {
            await Task.Run(() => PdfReportGenerator.Generate(data, path));
            await Pickers.Launch(owner, path);
        }
        catch (Exception ex)
        {
            await Dialogs.Error(owner, "Could not create the report:\n" + ex.Message);
        }
        finally
        {
            owner.Cursor = null;
        }
    }
}
