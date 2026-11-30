using System.Collections.ObjectModel;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TickScope.Core.Data;

namespace TickScope.Desktop;

public partial class MovementDatabaseWindow : Window
{
    private readonly MovementRepository _repo;
    private readonly ObservableCollection<Movement> _items = [];
    private readonly HashSet<Movement> _dirty = [];
    private readonly List<Movement> _deleted = [];
    private readonly DataGridCollectionView _view;
    private bool _closeConfirmed;

    public MovementDatabaseWindow(MovementRepository repo)
    {
        InitializeComponent();
        WindowFit.Apply(this);
        _repo = repo;
        _view = new DataGridCollectionView(_items) { Filter = o => Matches((Movement)o, SearchBox.Text ?? "") };
        Grid.ItemsSource = _view;
        Reload();
        Closing += OnClosing;
    }

    /// <summary>The movement the user picked with "Use selected", if any.</summary>
    public Movement? ChosenMovement { get; private set; }

    private bool HasChanges => _dirty.Count > 0 || _deleted.Count > 0;

    private void Reload()
    {
        _items.Clear();
        foreach (var m in _repo.GetAll()) _items.Add(m);
        _dirty.Clear();
        _deleted.Clear();
    }

    private static bool Matches(Movement m, string query) =>
        string.IsNullOrWhiteSpace(query) ||
        query.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(q =>
            m.Manufacturer.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            m.Caliber.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            m.Notes.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            m.BeatRate.Contains(q, StringComparison.OrdinalIgnoreCase));

    private void SearchBox_TextChanged(object? sender, TextChangedEventArgs e) => _view?.Refresh();

    private void Grid_CellEditEnded(object? sender, DataGridCellEditEndedEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Commit && e.Row.DataContext is Movement m) _dirty.Add(m);
    }

    private void Add_Click(object? sender, RoutedEventArgs e)
    {
        var m = new Movement { Manufacturer = "New", Caliber = "Movement", Bph = 28800, LiftAngle = 52 };
        SearchBox.Text = "";
        _items.Add(m);
        _dirty.Add(m);
        Grid.SelectedItem = m;
        Grid.ScrollIntoView(m, Grid.Columns[0]);
        Grid.CurrentColumn = Grid.Columns[0];
        Grid.Focus();
        Grid.BeginEdit();
    }

    private async void Delete_Click(object? sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not Movement m) return;
        if (!await Dialogs.Ask(this, $"Delete {m.DisplayName}?", "Movement database")) return;
        _items.Remove(m);
        _dirty.Remove(m);
        if (m.Id != 0) _deleted.Add(m);
    }

    private async void Restore_Click(object? sender, RoutedEventArgs e)
    {
        if (await Dialogs.Show(this, "Re-add deleted built-in movements and reset edited built-in entries to their original values? Your own movements are kept. Unsaved changes are discarded.",
                "Movement database", DialogButtons.OkCancel, DialogIcon.Question) != DialogAnswer.Ok) return;
        _repo.RestoreDefaults();
        Reload();
    }

    private async void Save_Click(object? sender, RoutedEventArgs e) => await TrySave();

    private async Task<bool> TrySave()
    {
        Grid.CommitEdit(DataGridEditingUnit.Row, true);
        foreach (var m in _dirty)
        {
            try
            {
                MovementRepository.Validate(m);
            }
            catch (ArgumentException ex)
            {
                Grid.SelectedItem = m;
                Grid.ScrollIntoView(m, null);
                await Dialogs.Warning(this, $"{m.DisplayName}: {ex.Message}", "Movement database");
                return false;
            }
        }
        foreach (var m in _deleted) _repo.Delete(m.Id);
        foreach (var m in _dirty) _repo.Save(m);
        _deleted.Clear();
        _dirty.Clear();
        return true;
    }

    private async void Use_Click(object? sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not Movement m) return;
        if (!await TrySave()) return;
        ChosenMovement = m;
        _closeConfirmed = true;
        Close();
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed) return;
        Grid.CommitEdit(DataGridEditingUnit.Row, true);
        if (!HasChanges) return;
        // The question needs an answer before closing: stay open, ask, then close again.
        e.Cancel = true;
        var answer = await Dialogs.Show(this, "Save your changes to the movement database?", "Movement database",
            DialogButtons.YesNoCancel, DialogIcon.Question);
        if (answer == DialogAnswer.Cancel || (answer == DialogAnswer.Yes && !await TrySave())) return;
        _closeConfirmed = true;
        Close();
    }
}
