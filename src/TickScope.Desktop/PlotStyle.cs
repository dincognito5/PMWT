using ScottPlot;

namespace TickScope.Desktop;

/// <summary>Shared colours and dark styling for the live plots.</summary>
public static class PlotStyle
{
    public static readonly Color Tick = Color.FromHex("#4ADE80");
    public static readonly Color Tock = Color.FromHex("#FBBF24");
    public static readonly Color Line = Color.FromHex("#60A5FA");
    public static readonly Color Marker = Color.FromHex("#F87171");

    public static void ApplyDark(Plot plot, string title, string xLabel, string yLabel)
    {
        plot.FigureBackground.Color = Color.FromHex("#1C1F24");
        plot.DataBackground.Color = Color.FromHex("#14161A");
        plot.Axes.Color(Color.FromHex("#AEB6C0"));
        plot.Grid.MajorLineColor = Color.FromHex("#2A2F37");
        plot.Legend.BackgroundColor = Color.FromHex("#1C1F24");
        plot.Legend.FontColor = Color.FromHex("#D6DBE1");
        plot.Legend.OutlineColor = Color.FromHex("#2E333B");
        Labels(plot, title, xLabel, yLabel);
    }

    public static void Labels(Plot plot, string title, string xLabel, string yLabel)
    {
        plot.Title(title, 17);
        plot.XLabel(xLabel, 15);
        plot.YLabel(yLabel, 15);
        plot.Axes.Bottom.TickLabelStyle.FontSize = 13;
        plot.Axes.Left.TickLabelStyle.FontSize = 13;
        plot.Legend.FontSize = 13;
    }
}
