using Avalonia;
using Avalonia.Controls;

namespace TickScope.Desktop;

/// <summary>Keeps windows within the screen at any display scaling.</summary>
public static class WindowFit
{
    /// <summary>The primary screen's work area in device-independent units (null if it can't be found).</summary>
    public static Rect? WorkArea(Window window)
    {
        var screen = window.Screens.Primary ?? window.Screens.All.FirstOrDefault();
        if (screen == null) return null;
        var a = screen.WorkingArea;
        double s = screen.Scaling;
        return new Rect(a.X / s, a.Y / s, a.Width / s, a.Height / s);
    }

    /// <summary>
    /// Shrinks the window (and its minimum size) to fit the screen's work area. Window sizes are in device-independent
    /// units, so at high scaling (e.g. 225 % on a small laptop) a window designed for 1200 × 860 is taller than the
    /// screen. Call after InitializeComponent.
    /// </summary>
    public static void Apply(Window window)
    {
        if (WorkArea(window) is not { } area) return;
        double maxWidth = area.Width * 0.96, maxHeight = area.Height * 0.96;
        window.MinWidth = Math.Min(window.MinWidth, maxWidth);
        window.MinHeight = Math.Min(window.MinHeight, maxHeight);
        window.MaxWidth = Math.Max(window.MinWidth, area.Width);
        window.MaxHeight = Math.Max(window.MinHeight, area.Height);
        if (!double.IsNaN(window.Width)) window.Width = Math.Min(window.Width, maxWidth);
        if (!double.IsNaN(window.Height)) window.Height = Math.Min(window.Height, maxHeight);
    }
}
