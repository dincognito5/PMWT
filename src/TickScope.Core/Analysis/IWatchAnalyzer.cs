namespace TickScope.Core.Analysis;

/// <summary>Measures a watch from its sound: <see cref="BeatAnalyzer"/> for balance watches, <see cref="TuningForkAnalyzer"/> for tuning forks.</summary>
public interface IWatchAnalyzer
{
    void Process(ReadOnlySpan<float> samples);

    /// <summary>Points of the timing trace after the one with id <paramref name="afterId"/>.</summary>
    List<BeatEvent> GetBeatsSince(long afterId);

    MeasurementResult? GetResult();
    AnalyzerState State { get; }
    int? Bph { get; }
    double ElapsedSeconds { get; }
    int TimingBreaks { get; }

    /// <summary>The last <see cref="GetResult"/> found the timing too irregular to measure.</summary>
    bool Irregular { get; }

    double LiftAngle { get; set; }
    double IntegrationSeconds { get; set; }
    double Threshold { get; set; }
}

public static class WatchAnalyzer
{
    /// <summary>The analyzer for the settings' beat rate: a tuning fork's, or a balance watch's (fixed or auto-detected).</summary>
    public static IWatchAnalyzer Create(int sampleRate, AnalyzerSettings settings) =>
        WatchMath.IsTuningFork(settings.Bph) ? new TuningForkAnalyzer(sampleRate, settings) : new BeatAnalyzer(sampleRate, settings);
}
