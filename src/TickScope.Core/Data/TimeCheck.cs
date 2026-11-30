using System.Globalization;

namespace TickScope.Core.Data;

/// <summary>
/// One comparison of a watch with a reference clock: at <see cref="TrueUtc"/> the watch showed a time
/// <see cref="OffsetSeconds"/> ahead of it. A series of these shows the watch's drift in real use.
/// </summary>
public sealed class TimeCheck
{
    public long Id { get; set; }
    public long WatchId { get; set; }

    /// <summary>The reference time at the moment the watch showed the marked time.</summary>
    public DateTime TrueUtc { get; set; }

    /// <summary>Watch minus reference, in seconds: positive when the watch is ahead (fast).</summary>
    public double OffsetSeconds { get; set; }

    /// <summary>How far the reference itself could be off (half the time server's round trip); null for the Windows clock.</summary>
    public double? UncertaintySeconds { get; set; }

    /// <summary>Where the reference time came from, e.g. "time.cloudflare.com" or "Windows clock".</summary>
    public string Source { get; set; } = "";

    /// <summary>The watch had just been set: drift is measured afresh from this check.</summary>
    public bool NewRun { get; set; }

    /// <summary>E.g. "worn", "dial up overnight", "fully wound".</summary>
    public string Notes { get; set; } = "";

    /// <summary>
    /// The watch's offset when it showed <paramref name="watchShows"/> (a time of day, as on its dial) at
    /// the true local time <paramref name="trueLocal"/>. The watch's date is taken as the one that puts the
    /// two closest together, so a check just after midnight against a watch still before it works.
    /// </summary>
    public static double OffsetFor(TimeSpan watchShows, DateTime trueLocal)
    {
        var watch = trueLocal.Date + watchShows;
        double offset = (watch - trueLocal).TotalSeconds;
        if (offset > 12 * 3600) offset -= 24 * 3600;
        else if (offset < -12 * 3600) offset += 24 * 3600;
        return offset;
    }

    /// <summary>A time of day typed as "14:05", "14:05:30" or "2:05:30 PM".</summary>
    public static bool TryParseTimeOfDay(string text, out TimeSpan time)
    {
        time = default;
        string[] formats = ["H:mm", "H:mm:ss", "h:mm tt", "h:mm:ss tt", "HH:mm", "HH:mm:ss"];
        if (!DateTime.TryParseExact(text.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            && !DateTime.TryParseExact(text.Trim(), formats, CultureInfo.CurrentCulture, DateTimeStyles.None, out t))
            return false;
        time = t.TimeOfDay;
        return true;
    }
}

/// <summary>A time check with how it compares with the one before it in the same run.</summary>
/// <param name="ElapsedDays">Time since the previous check of the run, NaN for a run's first check.</param>
/// <param name="ChangeSeconds">Change in offset since that check (positive = the watch gained).</param>
/// <param name="RateSecPerDay">Average rate between the two checks.</param>
public sealed record TimeCheckRow(TimeCheck Check, int Run, double ElapsedDays, double ChangeSeconds, double RateSecPerDay);

/// <summary>A run of checks between settings of the watch.</summary>
/// <param name="RateSecPerDay">Best straight line through the run's offsets (least squares), NaN with one check.</param>
/// <param name="UncertaintySecPerDay">
/// From the timing of the checks themselves: a press of the button is good to about a quarter of a second, plus
/// the reference's own uncertainty, at each end. Shrinks as the run gets longer.
/// </param>
public sealed record TimeCheckRun(int Run, DateTime StartUtc, DateTime EndUtc, int Count, double RateSecPerDay, double UncertaintySecPerDay)
{
    public double Days => (EndUtc - StartUtc).TotalDays;
}

public static class DriftLog
{
    /// <summary>How well a person marks the moment the watch shows a time (seconds).</summary>
    public const double MarkingSeconds = 0.25;

    /// <summary>
    /// Checks closer together than this give no rate: a quarter-second press error over ten minutes is already
    /// ±36 s/day. A day or more apart gives a rate good to a few tenths of a second a day.
    /// </summary>
    public const double MinRateDays = 1.0 / 24;

    /// <summary>The checks in time order, numbered into runs, with the change since the previous check.</summary>
    public static List<TimeCheckRow> Rows(IEnumerable<TimeCheck> checks)
    {
        var rows = new List<TimeCheckRow>();
        int run = 0;
        TimeCheck? previous = null;
        foreach (var c in checks.OrderBy(c => c.TrueUtc))
        {
            if (previous == null || c.NewRun)
            {
                if (previous != null) run++;
                rows.Add(new TimeCheckRow(c, run, double.NaN, double.NaN, double.NaN));
            }
            else
            {
                double days = (c.TrueUtc - previous.TrueUtc).TotalDays;
                double change = c.OffsetSeconds - previous.OffsetSeconds;
                rows.Add(new TimeCheckRow(c, run, days, change, days >= MinRateDays ? change / days : double.NaN));
            }
            previous = c;
        }
        return rows;
    }

    public static List<TimeCheckRun> Runs(IEnumerable<TimeCheck> checks) =>
        Rows(checks).GroupBy(r => r.Run).Select(g =>
        {
            var cs = g.Select(r => r.Check).ToList();
            double rate = double.NaN, uncertainty = double.NaN;
            double span = (cs[^1].TrueUtc - cs[0].TrueUtc).TotalDays;
            if (cs.Count >= 2 && span >= MinRateDays)
            {
                double mx = cs.Average(c => (c.TrueUtc - cs[0].TrueUtc).TotalDays), my = cs.Average(c => c.OffsetSeconds);
                double sxx = cs.Sum(c => Math.Pow((c.TrueUtc - cs[0].TrueUtc).TotalDays - mx, 2));
                rate = cs.Sum(c => ((c.TrueUtc - cs[0].TrueUtc).TotalDays - mx) * (c.OffsetSeconds - my)) / sxx;
                double perCheck(TimeCheck c) => Math.Sqrt(MarkingSeconds * MarkingSeconds + Math.Pow(c.UncertaintySeconds ?? 0.5, 2));
                uncertainty = Math.Sqrt(Math.Pow(perCheck(cs[0]), 2) + Math.Pow(perCheck(cs[^1]), 2)) / span;
            }
            return new TimeCheckRun(g.Key, cs[0].TrueUtc, cs[^1].TrueUtc, cs.Count, rate, uncertainty);
        }).ToList();
}
