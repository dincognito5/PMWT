using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace TickScope.Desktop;

public enum DialogButtons { Ok, OkCancel, YesNo, YesNoCancel }
public enum DialogAnswer { Ok, Cancel, Yes, No }
public enum DialogIcon { Information, Question, Warning, Error }

/// <summary>Message boxes: a question or notice with a row of buttons.</summary>
public static class Dialogs
{
    /// <summary>
    /// Shows a message and waits for the answer. With an owner it is modal to that window; without one (before the
    /// main window exists) it is a window of its own. Closing it with the title bar counts as Cancel (No for Yes/No).
    /// </summary>
    public static async Task<DialogAnswer> Show(Window? owner, string message, string title,
        DialogButtons buttons = DialogButtons.Ok, DialogIcon icon = DialogIcon.Information)
    {
        var answer = buttons switch
        {
            DialogButtons.Ok => DialogAnswer.Ok,
            DialogButtons.YesNo => DialogAnswer.No,
            _ => DialogAnswer.Cancel,
        };
        var window = new Window
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = owner == null,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
        };

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 18, 0, 0),
        };
        void Add(string text, DialogAnswer result, bool isDefault = false, bool isCancel = false)
        {
            var b = new Button { Content = text, MinWidth = 84, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = isDefault, IsCancel = isCancel };
            b.Click += (_, _) =>
            {
                answer = result;
                window.Close();
            };
            row.Children.Add(b);
        }
        switch (buttons)
        {
            case DialogButtons.Ok:
                Add("OK", DialogAnswer.Ok, isDefault: true, isCancel: true);
                break;
            case DialogButtons.OkCancel:
                Add("OK", DialogAnswer.Ok, isDefault: true);
                Add("Cancel", DialogAnswer.Cancel, isCancel: true);
                break;
            case DialogButtons.YesNo:
                Add("Yes", DialogAnswer.Yes, isDefault: true);
                Add("No", DialogAnswer.No, isCancel: true);
                break;
            default:
                Add("Yes", DialogAnswer.Yes, isDefault: true);
                Add("No", DialogAnswer.No);
                Add("Cancel", DialogAnswer.Cancel, isCancel: true);
                break;
        }

        var (glyph, color) = icon switch
        {
            DialogIcon.Warning => ("!", "#FBBF24"),
            DialogIcon.Error => ("✕", "#F87171"),
            DialogIcon.Question => ("?", "#60A5FA"),
            _ => ("i", "#60A5FA"),
        };
        var badge = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(17), VerticalAlignment = VerticalAlignment.Top,
            BorderBrush = Brush.Parse(color), BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 16, 0),
            Child = new TextBlock
            {
                Text = glyph, FontSize = 18, FontWeight = FontWeight.Bold, Foreground = Brush.Parse(color),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var text = new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 540, VerticalAlignment = VerticalAlignment.Center };
        var body = new DockPanel();
        DockPanel.SetDock(badge, Dock.Left);
        body.Children.Add(badge);
        body.Children.Add(text);
        window.Content = new StackPanel { Margin = new Thickness(22, 20, 22, 18), Children = { body, row } };

        if (owner is { IsVisible: true }) await window.ShowDialog(owner);
        else
        {
            var closed = new TaskCompletionSource();
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            await closed.Task;
        }
        return answer;
    }

    public static Task<DialogAnswer> Info(Window? owner, string message, string title = "PMWT") =>
        Show(owner, message, title, DialogButtons.Ok, DialogIcon.Information);

    public static Task<DialogAnswer> Warning(Window? owner, string message, string title = "PMWT") =>
        Show(owner, message, title, DialogButtons.Ok, DialogIcon.Warning);

    public static Task<DialogAnswer> Error(Window? owner, string message, string title = "PMWT") =>
        Show(owner, message, title, DialogButtons.Ok, DialogIcon.Error);

    /// <summary>A Yes/No question; true for Yes.</summary>
    public static async Task<bool> Ask(Window? owner, string message, string title = "PMWT", DialogIcon icon = DialogIcon.Question) =>
        await Show(owner, message, title, DialogButtons.YesNo, icon) == DialogAnswer.Yes;
}
