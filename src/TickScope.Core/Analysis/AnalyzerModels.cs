namespace TickScope.Core.Analysis;

public enum AnalyzerState
{
    /// <summary>No beats heard yet (or signal lost).</summary>
    Listening,
    /// <summary>Beats heard; collecting enough of them to identify the beat rate.</summary>
    DetectingBph,
    /// <summary>Beat rate known; beats are being tracked and measured.</summary>
    Locked,
}

/// <summary>One accepted beat.</summary>
/// <param name="Id">Monotonic id, unique for the lifetime of the analyzer.</param>
/// <param name="Time">Time of the beat, seconds since the analyzer started, measured at the foot of the
/// drop (third) sound of the averaged beat (see <see cref="BeatTemplate"/>).</param>
/// <param name="Index">Beat number within the current sequence (missed beats leave gaps).</param>
/// <param name="IsTock">Odd beats are tocks, even beats are ticks.</param>
/// <param name="DeviationMs">How far the beat is ahead of a perfect watch at the nominal rate
/// (positive = early), so a gaining watch traces a rising line as on a classic timegrapher.</param>
/// <param name="Amplitude">Balance amplitude in degrees from the averaged lift time when the beat was added, NaN if not measurable.</param>
/// <param name="LiftTimeMs">Averaged time from first to third sound when the beat was added, NaN if not found.</param>
public sealed record BeatEvent(
    long Id, int Sequence, double Time, long Index, bool IsTock,
    double DeviationMs, double Amplitude, double LiftTimeMs);

/// <summary>Averaged envelope of the ticks or tocks, for the waveform scope.</summary>
/// <param name="StartMs">Time of Envelope[0] relative to the start of the beat's first sound.</param>
/// <param name="SampleMs">Spacing of envelope samples.</param>
/// <param name="ThirdSoundMs">Position of the detected third sound (drop) relative to the first, NaN if not found.</param>
public sealed record BeatWaveform(bool IsTock, double[] Envelope, double StartMs, double SampleMs, double ThirdSoundMs);

/// <summary>Averaged measurement over the integration window.</summary>
public sealed record MeasurementResult(
    int Bph,
    double RateSecPerDay,
    double BeatErrorMs,
    double Amplitude,
    double AmplitudeTick,
    double AmplitudeTock,
    int BeatCount,
    double WindowSeconds,
    bool CoAxial = false,
    double ScatterMs = 0,
    double FrequencyHz = double.NaN)
{
    /// <summary>A tuning-fork watch (Accutron): <see cref="FrequencyHz"/> is its measured fork frequency.</summary>
    public bool TuningFork => WatchMath.IsTuningFork(Bph);

    /// <summary>Only the rate is measurable: co-axial escapement or tuning fork (no beat error or amplitude).</summary>
    public bool RateOnly => CoAxial || TuningFork;

    /// <summary>Tick and tock amplitudes further apart than this make the amplitude uncertain.</summary>
    public const double AmplitudeDisagreementLimit = 20;

    /// <summary>
    /// Above this a lever escapement knocks (the impulse pin hits the outside of the fork, "rebanking"),
    /// so readings beyond it are almost always a misread beat sound rather than a real swing.
    /// </summary>
    public const double MaxPlausibleAmplitude = 360;

    /// <summary>Tick and tock amplitudes differ by more than <see cref="AmplitudeDisagreementLimit"/>.</summary>
    public bool AmplitudeDisagrees =>
        !double.IsNaN(AmplitudeTick) && !double.IsNaN(AmplitudeTock)
        && Math.Abs(AmplitudeTick - AmplitudeTock) > AmplitudeDisagreementLimit;

    /// <summary>The amplitude (or the tick or tock one) is beyond what a lever escapement can swing.</summary>
    public bool AmplitudeImplausible =>
        new[] { Amplitude, AmplitudeTick, AmplitudeTock }.Any(a => a > MaxPlausibleAmplitude);

    /// <summary>False when the amplitude is only a rough figure (see <see cref="AmplitudeUncertainReason"/>).</summary>
    public bool AmplitudeConfident => !AmplitudeDisagrees && !AmplitudeImplausible;

    /// <summary>
    /// The amplitude comes from the tick or the tock alone: the other's third sound could not be found (a Poljot 3133
    /// tock is a cluster of similar sounds). The figure is sound, as the balance swings equally far both ways, but it
    /// could not be checked against the other side.
    /// </summary>
    public bool AmplitudeOneSided =>
        !double.IsNaN(Amplitude) && double.IsNaN(AmplitudeTick) != double.IsNaN(AmplitudeTock);

    /// <summary>" *" for an uncertain amplitude, " †" for one from one side only, else "".</summary>
    public string AmplitudeMark => !AmplitudeConfident ? " *" : AmplitudeOneSided ? " †" : "";

    /// <summary>Why the amplitude is from one side only, in a sentence for tooltips and reports; null if it is not.</summary>
    public string? AmplitudeOneSidedNote => AmplitudeOneSided
        ? $"Measured on the {(double.IsNaN(AmplitudeTock) ? "tick" : "tock")} only: the third sound of the "
          + $"{(double.IsNaN(AmplitudeTock) ? "tock" : "tick")} could not be found, so the two could not be checked against each other."
        : null;

    /// <summary>Why the amplitude is uncertain, in a sentence for tooltips and reports; null if it is not.</summary>
    public string? AmplitudeUncertainReason =>
        AmplitudeImplausible
            ? $"Above about {MaxPlausibleAmplitude:0}° a lever escapement knocks, so a reading this high is almost certainly a misread beat sound."
            : AmplitudeDisagrees
                ? $"Tick and tock amplitudes differ by more than {AmplitudeDisagreementLimit:0}°: the balance swings equally far both ways, so one of the beat sounds was hard to read."
                : null;
}

public sealed class AnalyzerSettings
{
    /// <summary>Beat rate, or null to detect it automatically.</summary>
    public int? Bph { get; set; }

    public double LiftAngle { get; set; } = 52;

    /// <summary>Results are averaged over the beats of this many most recent seconds.</summary>
    public double IntegrationSeconds { get; set; } = 10;

    /// <summary>0..1; lower values trigger on quieter first sounds (more sensitive, but noisier).</summary>
    public double Threshold { get; set; } = 0.2;

    public double HighPassHz { get; set; } = 1000;

    /// <summary>
    /// Co-axial escapement (Omega). Its tick and tock come from different parts and sound unlike each
    /// other, so no sound marks the same event both ways: beat error and amplitude cannot be read from
    /// them (timing from the drop gave about 2 ms of apparent beat error on a 9900, timing from the
    /// first sound 3–4 ms and unstable). Only the rate is measured; the timing reference is never moved
    /// once set, since on these sounds every move would only restart the timing.
    /// </summary>
    public bool CoAxial { get; set; }

    /// <summary>
    /// How fast the microphone's sample clock runs, in ppm (from a clock calibration; 0 = assume exact).
    /// Time between beats is measured in samples, so a fast clock makes watches read slow: 1 ppm = 0.0864 s/day.
    /// </summary>
    public double ClockErrorPpm { get; set; }
}
