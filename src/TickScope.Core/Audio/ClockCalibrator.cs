using System.Diagnostics;

namespace TickScope.Core.Audio;

/// <summary>A microphone's measured clock error.</summary>
/// <param name="Ppm">How fast the microphone's sample clock runs, in parts per million (positive = fast).</param>
/// <param name="UncertaintyPpm">The most the figure can be off by, from the time server readings.</param>
/// <param name="Minutes">Length of the calibration.</param>
public sealed record ClockEstimate(double Ppm, double UncertaintyPpm, double Minutes)
{
    /// <summary>
    /// What the error does to a watch's rate if not corrected: a fast sample clock makes time
    /// appear to pass more slowly between beats, so watches read slow by this much (s/day).
    /// </summary>
    public double WatchRateErrorSecPerDay => -Ppm * WatchErrorPerPpm;
    public double UncertaintySecPerDay => UncertaintyPpm * WatchErrorPerPpm;

    private const double WatchErrorPerPpm = 86400e-6;
}

/// <summary>
/// Measures how fast a microphone's sample clock really runs: samples delivered are counted against
/// the computer's high-resolution timer, and the timer is checked against internet time
/// (<see cref="Sntp"/>) at the start and periodically after. Every watch measurement depends on the
/// sample clock, and a USB microphone's crystal is commonly tens of ppm off (1 ppm = 0.0864 s/day).
/// </summary>
/// <remarks>
/// Capture callbacks arrive with tens of ms of scheduling jitter, so the samples are related to the
/// timer through the least-delayed callback of each 2 s block, which tracks the stream closely. Lost
/// samples (the computer falling behind) show as a lasting jump in that delay; the sample count then
/// starts again from there. Thread safety: <see cref="AddSamples"/> runs on the audio thread, the
/// rest on the UI; all guarded by one lock.
/// </remarks>
public sealed class ClockCalibrator(int nominalRate)
{
    private const double BlockSeconds = 2;
    /// <summary>A jump in the least delay larger than this means samples were lost.</summary>
    private const double DropoutSeconds = 0.004;
    /// <summary>Calibrations shorter than this are too easily thrown by one poor time reading.</summary>
    public const double MinMinutes = 10;
    /// <summary>Time readings needed before their scatter says how sure the result is.</summary>
    private const int MinReadingsForScatter = 6;

    private readonly object _lock = new();
    private readonly List<(double Time, double Samples)> _points = [];
    private readonly List<TimeReference> _references = [];
    private long _start = -1, _samples;
    private double _blockStart, _blockBestLag = double.MaxValue, _blockBestTime, _blockBestSamples;
    private double _lastBlockLag = double.NaN;

    public int NominalRate => nominalRate;

    /// <summary>Times samples were lost; the sample count restarted after each.</summary>
    public int Dropouts { get; private set; }

    public int ReferenceCount { get { lock (_lock) return _references.Count; } }

    /// <summary>Call from the capture callback with its sample count, as soon as the samples arrive.</summary>
    public void AddSamples(long timestamp, int count)
    {
        lock (_lock)
        {
            if (_start < 0) _start = timestamp;
            _samples += count;
            double t = Seconds(timestamp);
            // How far the callback runs behind the stream (plus a constant): smallest = least delayed.
            double lag = t - _samples / (double)nominalRate;
            if (lag < _blockBestLag) (_blockBestLag, _blockBestTime, _blockBestSamples) = (lag, t, _samples);
            if (t - _blockStart < BlockSeconds) return;

            if (!double.IsNaN(_lastBlockLag) && _blockBestLag - _lastBlockLag > DropoutSeconds)
            {
                Dropouts++;
                _points.Clear();
            }
            _points.Add((_blockBestTime, _blockBestSamples));
            _lastBlockLag = _blockBestLag;
            _blockStart = t;
            _blockBestLag = double.MaxValue;
        }
    }

    public void AddReference(TimeReference reference)
    {
        lock (_lock) _references.Add(reference);
    }

    /// <summary>The estimate so far, or null until there are two time readings a minute apart and samples between them.</summary>
    public ClockEstimate? Estimate()
    {
        lock (_lock)
        {
            if (_references.Count < 2 || _points.Count < 10) return null;
            var first = _references[0];
            var last = _references[^1];
            double timerSpan = (last.Timestamp - first.Timestamp) / (double)Stopwatch.Frequency;
            if (timerSpan < 60) return null;

            // True seconds per timer second: a line through all the time readings, the better ones (shorter
            // round trip) counting more, so no single reading decides it. Then samples per timer second.
            var readings = _references.Select(r => (
                X: (r.Timestamp - first.Timestamp) / (double)Stopwatch.Frequency, Y: r.TrueSeconds - first.TrueSeconds,
                W: 1 / Math.Pow(Math.Max(r.UncertaintySeconds, 0.0005), 2))).ToList();
            double trueRate = WeightedSlope(readings, out double intercept);
            double mt = _points.Average(p => p.Time), ms = _points.Average(p => p.Samples);
            double sts = _points.Sum(p => (p.Time - mt) * (p.Samples - ms)), stt = _points.Sum(p => (p.Time - mt) * (p.Time - mt));
            if (stt <= 0) return null;
            double samplesPerTrueSecond = sts / stt / trueRate;

            double ppm = (samplesPerTrueSecond / nominalRate - 1) * 1e6;
            // How sure: a network delay that stays the same cancels out of a rate, so what matters is how much the
            // readings wander about the line (three standard errors of its slope), with a floor of 1 ms over the run
            // for anything the scatter cannot show. With too few readings for that, assume the worst: the first and
            // last both off by half their round trip.
            double uncertainty;
            if (readings.Count >= MinReadingsForScatter)
            {
                double mx = readings.Average(r => r.X);
                double residual2 = readings.Sum(r => Math.Pow(r.Y - (intercept + trueRate * r.X), 2)) / (readings.Count - 2);
                double slopeError = Math.Sqrt(residual2 / readings.Sum(r => (r.X - mx) * (r.X - mx)));
                uncertainty = Math.Max(3 * slopeError, 0.001 / timerSpan) / trueRate * 1e6;
            }
            else uncertainty = (first.UncertaintySeconds + last.UncertaintySeconds) / timerSpan * 1e6;
            return new ClockEstimate(ppm, uncertainty, timerSpan / 60);
        }
    }

    private static double WeightedSlope(List<(double X, double Y, double W)> p, out double intercept)
    {
        double w = p.Sum(q => q.W), mx = p.Sum(q => q.W * q.X) / w, my = p.Sum(q => q.W * q.Y) / w;
        double slope = p.Sum(q => q.W * (q.X - mx) * (q.Y - my)) / p.Sum(q => q.W * (q.X - mx) * (q.X - mx));
        intercept = my - slope * mx;
        return slope;
    }

    private double Seconds(long timestamp) => (timestamp - _start) / (double)Stopwatch.Frequency;
}
