namespace TickScope.Core.Audio;

/// <summary>
/// Input level for the level meter: peak level and whether the signal clipped, since the last read.
/// </summary>
/// <remarks>
/// Clipping is recognised by flat tops (several identical samples in a row at a high level), not
/// by the level passing 1.0: Windows' 32-bit float audio can go above 1.0 without losing anything
/// when gain is applied after the converter, while a clipped converter repeats its limit value.
/// Thread safety: <see cref="Process"/> runs on the audio thread, <see cref="Read"/> on the UI.
/// </remarks>
public sealed class InputLevelMeter
{
    /// <summary>Identical samples in a row (at a high level) that count as a flat top.</summary>
    private const int FlatSamples = 3;
    private const float HighLevel = 0.5f;

    private readonly object _lock = new();
    private float _peak, _previous;
    private int _run;
    private bool _clipped;

    public void Process(ReadOnlySpan<float> samples)
    {
        lock (_lock)
        {
            foreach (float s in samples)
            {
                float a = Math.Abs(s);
                if (a > _peak) _peak = a;
                _run = a >= HighLevel && s == _previous ? _run + 1 : 1;
                if (_run >= FlatSamples) _clipped = true;
                _previous = s;
            }
        }
    }

    /// <summary>Peak level (1.0 = full scale) and whether clipping was seen since the previous call.</summary>
    public (double Peak, bool Clipped) Read()
    {
        lock (_lock)
        {
            var result = ((double)_peak, _clipped);
            _peak = 0;
            _clipped = false;
            return result;
        }
    }
}
