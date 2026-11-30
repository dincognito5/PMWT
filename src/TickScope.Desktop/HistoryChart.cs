using TickScope.Core.Reports;
using SP = ScottPlot;

namespace TickScope.Desktop;

/// <summary>Mean rate and amplitude of a watch's sessions over time.</summary>
public static class HistoryChart
{
    public static void Populate(SP.Plot plot, IReadOnlyList<(DateTime Date, ReportSummary Summary)> points, bool dark)
    {
        plot.Clear();
        if (dark) PlotStyle.ApplyDark(plot, "History", "", "Mean rate (s/day)");
        else PlotStyle.Labels(plot, "", "", "Mean rate (s/day)");
        plot.Axes.Right.Label.Text = "Amplitude (°)";
        plot.Axes.Right.Label.FontSize = 15;

        var ordered = points.OrderBy(p => p.Date).ToList();
        if (ordered.Count > 0)
        {
            double[] xs = ordered.Select(p => p.Date.ToOADate()).ToArray();
            var rate = plot.Add.Scatter(xs, ordered.Select(p => p.Summary.MeanRate).ToArray(), dark ? PlotStyle.Line : SP.Color.FromHex("#1F5E8C"));
            rate.LegendText = "Mean rate";
            rate.MarkerSize = 7;

            var withAmp = ordered.Where(p => !double.IsNaN(p.Summary.MeanAmplitude)).ToList();
            if (withAmp.Count > 0)
            {
                var amp = plot.Add.Scatter(withAmp.Select(p => p.Date.ToOADate()).ToArray(),
                    withAmp.Select(p => p.Summary.MeanAmplitude).ToArray(), dark ? PlotStyle.Tock : SP.Color.FromHex("#B45309"));
                amp.LegendText = "Amplitude";
                amp.MarkerSize = 7;
                amp.Axes.YAxis = plot.Axes.Right;
            }
            plot.ShowLegend(SP.Alignment.UpperLeft);
        }
        plot.Axes.DateTimeTicksBottom();
        plot.Axes.AutoScale();
        // A single session would otherwise get a zero-width date range.
        if (ordered.Count == 1)
        {
            double x = ordered[0].Date.ToOADate();
            plot.Axes.SetLimitsX(x - 15, x + 15);
        }
    }

    public static byte[] RenderPng(IReadOnlyList<(DateTime Date, ReportSummary Summary)> points)
    {
        var plot = new SP.Plot();
        Populate(plot, points, dark: false);
        return plot.GetImageBytes(900, 320, SP.ImageFormat.Png);
    }
}
