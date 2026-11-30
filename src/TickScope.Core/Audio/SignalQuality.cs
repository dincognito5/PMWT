using TickScope.Core.Analysis;

namespace TickScope.Core.Audio;

public enum SignalRating { Unknown, Poor, Fair, Good }

/// <summary>
/// How clearly the beats stand out from the background: the loudest moments (the beats) against
/// the typical level between them, in the same 1 kHz high-passed band the analysis uses.
/// </summary>
/// <remarks>
/// Ratio = 99th percentile ÷ median of the envelope (sampled every ms) over the last 3 s. Healthy
/// recordings give 10–80× (Sellita SW200, ETA 6498, Omega 9900); a Miyota 8215 whose beats were
/// lost in noise gave 1.5–2.3×, a failing Seiko 5126 about 3.5×. Unlike the peak level, it does not
/// change with gain: more gain raises the beats and the background alike.
/// Thread safety: <see cref="Process"/> runs on the audio thread, <see cref="Read"/> on the UI.
/// </remarks>
public sealed class SignalQuality
{
    public const double GoodRatio = 8, FairRatio = 4;
    private const double WindowSeconds = 3, MinSeconds = 1;

    private readonly object _lock = new();
    private int _sampleRate;
    private Biquad? _hp1, _hp2;
    private double _env, _envAlpha;
    private int _step, _sinceStep;
    private readonly Queue<double> _values = new();

    public void Process(ReadOnlySpan<float> samples, int sampleRate)
    {
        lock (_lock)
        {
            if (sampleRate != _sampleRate) Reset(sampleRate);
            foreach (float s in samples)
            {
                _env += _envAlpha * (Math.Abs(_hp2!.Process(_hp1!.Process(s))) - _env);
                if (++_sinceStep < _step) continue;
                _sinceStep = 0;
                _values.Enqueue(_env);
                if (_values.Count > WindowSeconds * 1000) _values.Dequeue();
            }
        }
    }

    /// <summary>Beat-to-background ratio over the last 3 s, NaN until a second has been heard.</summary>
    public double Read()
    {
        lock (_lock)
        {
            if (_values.Count < MinSeconds * 1000) return double.NaN;
            var sorted = _values.Order().ToList();
            double median = sorted[sorted.Count / 2];
            return median > 0 ? sorted[(int)(0.99 * (sorted.Count - 1))] / median : double.NaN;
        }
    }

    public void Clear()
    {
        lock (_lock) _values.Clear();
    }

    public static SignalRating Rate(double ratio) =>
        double.IsNaN(ratio) ? SignalRating.Unknown
        : ratio >= GoodRatio ? SignalRating.Good
        : ratio >= FairRatio ? SignalRating.Fair
        : SignalRating.Poor;

    /// <summary>Advice for a quiet signal, the same wherever it is shown.</summary>
    public const string PoorAdvice =
        "The beats barely stand out from the background. More gain will not help: it raises the background as much as the beats. " +
        "Seat the watch firmly against the microphone, try another position (crown down is often clearest), keep the stand away " +
        "from vibration and fans, and let an automatic's rotor come to rest.";

    private void Reset(int sampleRate)
    {
        _sampleRate = sampleRate;
        _hp1 = Biquad.HighPass(sampleRate, 1000);
        _hp2 = Biquad.HighPass(sampleRate, 1000);
        _envAlpha = 1 - Math.Exp(-1.0 / (0.0005 * sampleRate));
        _step = Math.Max(1, sampleRate / 1000);
        _sinceStep = 0;
        _env = 0;
        _values.Clear();
    }
}
