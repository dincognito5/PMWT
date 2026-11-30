using TickScope.Core.Analysis;

namespace TickScope.Core.Reports;

public enum WatchPosition { DialUp, DialDown, CrownUp, CrownDown, CrownLeft, CrownRight }

public static class WatchPositionExtensions
{
    public static string Code(this WatchPosition p) => p switch
    {
        WatchPosition.DialUp => "DU", WatchPosition.DialDown => "DD",
        WatchPosition.CrownUp => "CU", WatchPosition.CrownDown => "CD",
        WatchPosition.CrownLeft => "CL", _ => "CR",
    };

    public static string Label(this WatchPosition p) => p switch
    {
        WatchPosition.DialUp => "Dial up", WatchPosition.DialDown => "Dial down",
        WatchPosition.CrownUp => "Crown up", WatchPosition.CrownDown => "Crown down",
        WatchPosition.CrownLeft => "Crown left", _ => "Crown right",
    };

    public static bool IsHorizontal(this WatchPosition p) => p is WatchPosition.DialUp or WatchPosition.DialDown;
}

public sealed record PositionResult(WatchPosition Position, MeasurementResult Result, DateTime RecordedAt, byte[]? TraceImagePng);

public sealed class ReportData
{
    public string WatchName { get; set; } = "";
    public string Brand { get; set; } = "";
    public string Model { get; set; } = "";
    public string Reference { get; set; } = "";
    public string SerialNumber { get; set; } = "";
    public string Owner { get; set; } = "";
    public string Notes { get; set; } = "";
    public string Movement { get; set; } = "";
    public int Bph { get; set; }
    public double LiftAngle { get; set; }
    public DateTime Date { get; set; } = DateTime.Now;
    public List<PositionResult> Positions { get; set; } = [];

    /// <summary>Earlier sessions of the same watch (oldest first), for the history section.</summary>
    public List<HistoryEntry> History { get; set; } = [];

    /// <summary>Optional chart of the history, rendered by the caller.</summary>
    public byte[]? HistoryChartPng { get; set; }

    /// <summary>Report for one session of a saved watch, with all its other sessions up to that date as history.</summary>
    public static ReportData ForSession(Data.Watch watch, Data.MeasurementSession session, IEnumerable<Data.MeasurementSession> allSessions) => new()
    {
        WatchName = watch.Name,
        Brand = watch.Brand,
        Model = watch.Model,
        Reference = watch.Reference,
        SerialNumber = watch.SerialNumber,
        Owner = watch.Owner,
        Movement = watch.MovementName,
        Notes = session.Notes,
        Bph = session.Bph,
        LiftAngle = session.LiftAngle,
        Date = session.Date,
        Positions = session.Positions,
        History = HistoryEntry.From(allSessions.Where(s => s.Id != session.Id && s.Date <= session.Date)),
    };
}

/// <summary>Summary of one earlier session, for a report's history section.</summary>
public sealed record HistoryEntry(DateTime Date, ReportSummary Summary, int PositionCount, string Notes)
{
    public static List<HistoryEntry> From(IEnumerable<Data.MeasurementSession> sessions) =>
        sessions.Where(s => s.Summary != null)
            .OrderBy(s => s.Date)
            .Select(s => new HistoryEntry(s.Date, s.Summary!, s.Positions.Count, s.Notes))
            .ToList();
}

/// <summary>Figures derived from all measured positions.</summary>
public sealed record ReportSummary(
    double MeanRate, double RateDelta, double MaxBeatError,
    double MeanAmplitude, double HorizontalAmplitude, double VerticalAmplitude, bool TuningFork = false,
    bool MeanAmplitudeUncertain = false, bool HorizontalAmplitudeUncertain = false, bool VerticalAmplitudeUncertain = false,
    bool MeanAmplitudeOneSided = false, bool HorizontalAmplitudeOneSided = false, bool VerticalAmplitudeOneSided = false)
{
    /// <summary>
    /// "258°", with " *" when it includes positions whose amplitude was uncertain (tick and tock disagreeing), or else
    /// " †" when it includes positions measured on the tick or tock alone.
    /// </summary>
    public static string FormatAmplitude(double degrees, bool uncertain, bool oneSided = false) =>
        double.IsNaN(degrees) ? "–" : $"{degrees:0}°" + (uncertain ? " *" : oneSided ? " †" : "");

    /// <summary>"0.4 ms", or "n/a" when beat error was not measurable (co-axial escapement, tuning fork).</summary>
    public static string FormatBeatError(double ms) => double.IsNaN(ms) ? "n/a" : $"{ms:0.0} ms";

    public static ReportSummary? From(IReadOnlyList<PositionResult> positions)
    {
        if (positions.Count == 0) return null;
        var rates = positions.Select(p => p.Result.RateSecPerDay).ToList();
        double Amp(IEnumerable<PositionResult> ps) =>
            ps.Select(p => p.Result.Amplitude).Where(a => !double.IsNaN(a)).DefaultIfEmpty(double.NaN).Average();
        // An average including uncertain amplitudes (a vintage Seiko 7005 read tick 342° / tock 171°) is no better than them.
        bool Uncertain(IEnumerable<PositionResult> ps) => ps.Any(p => !double.IsNaN(p.Result.Amplitude) && !p.Result.AmplitudeConfident);
        // One-sided readings are sound (the balance swings equally far both ways), just unchecked: marked, still assessed.
        bool OneSided(IEnumerable<PositionResult> ps) => ps.Any(p => p.Result.AmplitudeOneSided);
        var horizontal = positions.Where(p => p.Position.IsHorizontal()).ToList();
        var vertical = positions.Where(p => !p.Position.IsHorizontal()).ToList();

        return new ReportSummary(
            rates.Average(),
            rates.Max() - rates.Min(),
            positions.Where(p => !p.Result.RateOnly).Select(p => p.Result.BeatErrorMs).DefaultIfEmpty(double.NaN).Max(),
            Amp(positions),
            Amp(horizontal),
            Amp(vertical),
            positions.All(p => p.Result.TuningFork),
            Uncertain(positions),
            Uncertain(horizontal),
            Uncertain(vertical),
            OneSided(positions),
            OneSided(horizontal),
            OneSided(vertical));
    }
}
