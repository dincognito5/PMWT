using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;

namespace TickScope.Desktop;

/// <summary>
/// A drop-down for a long list (the movements) that is also a search box: typing filters the list to items
/// containing every typed word, picking an item selects it. Leaving the box (or Escape) without picking anything
/// goes back to the previous choice.
/// </summary>
public sealed class SearchCombo : UserControl
{
    private readonly TextBox _box = new() { VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button _drop = new()
    {
        // The same chevron as a ComboBox's.
        Content = new Avalonia.Controls.Shapes.Path
        {
            Data = Avalonia.Media.Geometry.Parse("M0,0 L5,5 L10,0"),
            Stroke = Avalonia.Media.Brushes.Gainsboro,
            StrokeThickness = 1.3,
            Width = 10,
            Height = 6,
        },
        Padding = new Thickness(10, 0),
        Focusable = false,
        VerticalAlignment = VerticalAlignment.Stretch,
    };
    private readonly ListBox _list = new() { MaxHeight = 420 };
    private readonly Popup _popup;
    private IReadOnlyList<object> _items = [];
    private object? _selected;
    private bool _busy;

    public SearchCombo()
    {
        _popup = new Popup
        {
            Child = new Border
            {
                Child = _list,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                // PMWT always uses the dark theme.
                BorderBrush = Avalonia.Media.Brush.Parse("#454A52"),
                Background = Avalonia.Media.Brush.Parse("#2B2D31"),
            },
            PlacementTarget = this,
            Placement = PlacementMode.Bottom,
            IsLightDismissEnabled = true,
        };
        _popup.Opened += (_, _) =>
        {
            _list.Width = Bounds.Width;
            if (_list.SelectedItem != null) _list.ScrollIntoView(_list.SelectedItem);
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(_drop, 1);
        _drop.Margin = new Thickness(2, 0, 0, 0);
        grid.Children.Add(_box);
        grid.Children.Add(_drop);
        grid.Children.Add(_popup);
        Content = grid;

        // Screen readers (and UI tests) find the box by this name.
        Avalonia.Automation.AutomationProperties.SetName(_box, "Movement search");
        _box.TextChanged += (_, _) => OnTyped();
        _box.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        _box.LostFocus += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            // Focus moving into the open list (a click on it) is not leaving.
            if (!_box.IsFocused && !_list.IsKeyboardFocusWithin) Restore();
        }, DispatcherPriority.Background);
        _drop.Click += (_, _) =>
        {
            if (_popup.IsOpen)
            {
                _popup.IsOpen = false;
                return;
            }
            ShowList(_items);
            _box.Focus();
        };
        _list.AddHandler(TappedEvent, (_, _) =>
        {
            if (_list.SelectedItem != null) Pick(_list.SelectedItem);
        });
    }

    /// <summary>Item kept in the list whatever is typed (e.g. "manual entry").</summary>
    public object? AlwaysShown { get; set; }

    public IReadOnlyList<object> Items
    {
        get => _items;
        set
        {
            _items = value;
            _selected = null;
            SetText("");
        }
    }

    /// <summary>The chosen item. Setting it (to an item of the list or null) raises <see cref="SelectionChanged"/>, as picking does.</summary>
    public object? SelectedItem
    {
        get => _selected;
        set
        {
            if (Equals(value, _selected)) return;
            _selected = value;
            SetText(value?.ToString() ?? "");
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? SelectionChanged;

    public new bool Focus(NavigationMethod method = NavigationMethod.Unspecified, KeyModifiers keyModifiers = KeyModifiers.None) =>
        _box.Focus(method, keyModifiers);

    private void SetText(string text)
    {
        _busy = true;
        _box.Text = text;
        // Not being typed in: show the start of a long name, not its end.
        _box.CaretIndex = _box.IsFocused ? text.Length : 0;
        _busy = false;
    }

    private void OnTyped()
    {
        if (_busy || !_box.IsFocused) return;
        var words = (_box.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        ShowList(words.Length == 0
            ? _items
            : _items.Where(item => item == AlwaysShown || words.All(w => item.ToString()!.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList());
    }

    private void ShowList(IReadOnlyList<object> items)
    {
        _busy = true;
        _list.ItemsSource = items;
        _list.SelectedItem = _selected != null && items.Contains(_selected) ? _selected : items.FirstOrDefault(i => i != AlwaysShown);
        _busy = false;
        _popup.IsOpen = true;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down or Key.Up:
                if (!_popup.IsOpen) ShowList(_items);
                else
                {
                    int count = _list.ItemCount;
                    if (count == 0) break;
                    _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, count - 1);
                    _list.ScrollIntoView(_list.SelectedIndex);
                }
                e.Handled = true;
                break;
            case Key.Enter when _popup.IsOpen:
                if (_list.SelectedItem != null) Pick(_list.SelectedItem);
                e.Handled = true;
                break;
            case Key.Escape:
                Restore();
                e.Handled = true;
                break;
        }
    }

    private void Pick(object item)
    {
        _popup.IsOpen = false;
        if (Equals(item, _selected)) SetText(item.ToString() ?? "");
        else SelectedItem = item;
        _box.CaretIndex = 0; // show the start of the chosen name
    }

    private void Restore()
    {
        _popup.IsOpen = false;
        SetText(_selected?.ToString() ?? "");
    }
}
