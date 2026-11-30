namespace TickScope.Core.Analysis;

/// <summary>
/// Running average of one kind of beat (ticks or tocks) as a sound envelope, with each new beat
/// aligned to it by cross-correlation before being averaged in.
/// </summary>
/// <remarks>
/// Single beats are noisy: a faint unlocking sound can sit below the noise and the trigger may
/// fire on different parts of the beat from one beat to the next. Aligning on the whole beat
/// shape gives consistent timing, and the averaged envelope shows the faint start of the
/// first sound clearly, so both the timing reference and the lift time are measured on it.
/// Indices are samples within the template frame, which is fixed by the first beat added.
/// </remarks>
internal sealed class BeatTemplate(int length, int sampleRate, int maxLag, bool allowReanchor = true)
{
    private const double MinCorrelation = 0.6;
    /// <summary>
    /// How many times louder than any other sound the loudest must be, in a template and in a single (noisier) beat,
    /// for <see cref="FarShift"/> to line beats up on it.
    /// </summary>
    private const double TemplateDominance = 2, BeatDominance = 1.5;
    /// <summary>Beats averaged before <see cref="FarShift"/> trusts the template (any single beat has some loudest sound).</summary>
    private const int FarMinCount = 8;
    /// <summary>Highest the envelope may stay between the first sound and the drop, as a fraction of the drop's height.</summary>
    private const double DropDip = 0.8;
    /// <summary>Least height of a drop, as a fraction of the template's loudest sound (both above the background).</summary>
    private const double DropMinLevel = 0.3;
    /// <summary>
    /// A sound that takes longer than <see cref="SlowRiseMs"/> to climb from half its height to its peak has a weaker sound
    /// running into it: it is timed where it passes <see cref="HighLevel"/> of its height instead (see <see cref="RiseEdge"/>).
    /// </summary>
    private const double SlowRiseMs = 2, HighLevel = 0.75;
    private const int MaxMisses = 8;
    /// <summary>Beats averaged before the template is trusted for timing.</summary>
    public const int MatureCount = 12;
    /// <summary>Consecutive beats over which the reference must hold still (fixing) or stay moved (re-anchoring).</summary>
    private const int SettleBeats = 10;
    /// <summary>Beats after which the reference is fixed even if it never settled (a very noisy watch).</summary>
    private const int MaxFormingCount = 30;
    private const double SettledMs = 0.2, ReanchorMs = 0.5;

    private readonly double[] _avg = new double[length];
    private readonly List<double> _recentReferences = [];
    private int _misses, _driftBeats;

    public int Count { get; private set; }
    public int Length => length;
    public IReadOnlyList<double> Values => _avg;

    /// <summary>
    /// Point in the template that beat times refer to: the foot of the drop (third) sound. The
    /// drop's sharp rise is located far more repeatably than the soft start of the first sound,
    /// and since the balance crosses the lift angle in equal times both ways, beat error measured
    /// at the drop equals beat error at the first sound. It is held fixed (a value that follows
    /// every small change of the average would drag the rate with it) and only set once it has
    /// settled, so a half-formed average cannot fix it on the wrong sound. NaN until then.
    /// </summary>
    public double TimingReference { get; private set; } = double.NaN;

    /// <summary>
    /// Call after each <see cref="Add"/>. Fixes <see cref="TimingReference"/> once it has settled, and
    /// moves it if the settled average shows it clearly elsewhere for a while (the sound changed,
    /// or it was fixed on the wrong feature). Returns true when it moved: beat times from before
    /// and after are not comparable, so the caller restarts its timing.
    /// </summary>
    public bool UpdateReference(double minLift, double maxLift)
    {
        double current = CurrentReference(minLift, maxLift);
        if (double.IsNaN(current)) return false;
        double ms = sampleRate / 1000.0;

        if (double.IsNaN(TimingReference))
        {
            _recentReferences.Add(current);
            if (_recentReferences.Count > SettleBeats) _recentReferences.RemoveAt(0);
            bool settled = _recentReferences.Count == SettleBeats
                && _recentReferences.Max() - _recentReferences.Min() <= SettledMs * ms;
            if (Count >= MatureCount && (settled || Count >= MaxFormingCount))
                TimingReference = _recentReferences.Order().ElementAt(_recentReferences.Count / 2);
            return false;
        }

        if (!allowReanchor) return false;
        if (Math.Abs(current - TimingReference) <= ReanchorMs * ms)
        {
            _driftBeats = 0;
            return false;
        }
        if (++_driftBeats < SettleBeats) return false;
        TimingReference = current;
        _driftBeats = 0;
        return true;
    }

    /// <summary>
    /// Where the reference point is on the template as it is now: the middle of the drop sound's
    /// rise (where it passes half its peak). That steep part of the edge is located much more
    /// repeatably than its foot, where the rise begins and noise moves it most. Without a drop to
    /// be found (the first sound is lost in the background, so the start is the drop itself), the
    /// same point on the loudest sound's rise: the soft start would move as the faint sound fades
    /// in and out of the average.
    /// </summary>
    public double CurrentReference(double minLift, double maxLift)
    {
        double start = Start();
        if (double.IsNaN(start)) return start;
        double edge = DropEdge(start, minLift, maxLift, true, out _);
        if (!double.IsNaN(edge)) return edge;
        int ms = sampleRate / 1000, loudest = 0;
        for (int k = 1; k < length; k++) if (_avg[k] > _avg[loudest]) loudest = k;
        return RiseEdge(loudest, Math.Max(1, (int)start - ms), _avg.Take(2 * ms).Average(), true, out _);
    }

    /// <summary>
    /// Aligns <paramref name="snippet"/> (same length as the template) to the average and blends it in.
    /// Returns the snippet's offset in samples relative to the template frame, or null if it does not
    /// resemble the template (noise, a knock). After repeated misses the template restarts from the snippet.
    /// </summary>
    public double? Add(double[] snippet, double alpha)
    {
        if (Count == 0) return Restart(snippet);

        if (Match(snippet, out double frac) < MinCorrelation)
            return ++_misses >= MaxMisses ? Restart(snippet) : null;
        _misses = 0;

        int lag = (int)Math.Round(frac);

        for (int k = Math.Max(0, -lag), end = Math.Min(length, length - lag); k < end; k++)
            _avg[k] += alpha * (snippet[k + lag] - _avg[k]);
        Count++;
        return frac;
    }

    /// <summary>
    /// Correlation of the snippet with this template at its best alignment (0..1), and that alignment
    /// in fractional samples, without adding it.
    /// </summary>
    public double Match(double[] snippet, out double lag)
    {
        lag = 0;
        if (Count == 0) return 0;
        double similarity = Correlate(snippet, out var corr, out int best);
        lag = best - maxLag;
        if (best > 0 && best < corr.Length - 1)
        {
            double l = corr[best - 1], c = corr[best], r = corr[best + 1];
            double denom = l - 2 * c + r;
            if (denom < 0) lag += 0.5 * (l - r) / denom;
        }
        return similarity;
    }

    /// <summary>
    /// Pearson correlation of the snippet, shifted by <paramref name="lag"/> samples, with this template:
    /// the shape alone, without the plain match's bias towards any all-positive envelope (a noisy
    /// stretch with no beat in it still matches a beat envelope at 0.8 or more).
    /// </summary>
    public double ShapeCorrelation(double[] snippet, int lag)
    {
        int from = Math.Max(0, -lag), to = Math.Min(length, length - lag), n = to - from;
        if (Count == 0 || n < 2) return 0;
        double ma = 0, ms = 0;
        for (int k = from; k < to; k++) { ma += _avg[k]; ms += snippet[k + lag]; }
        ma /= n; ms /= n;
        double sab = 0, saa = 0, sbb = 0;
        for (int k = from; k < to; k++)
        {
            double a = _avg[k] - ma, b = snippet[k + lag] - ms;
            sab += a * b; saa += a * a; sbb += b * b;
        }
        return saa > 0 && sbb > 0 ? sab / Math.Sqrt(saa * sbb) : 0;
    }

    /// <summary>How well the snippet matches this template at its best alignment (0..1), without adding it.</summary>
    public double Similarity(double[] snippet) => Count == 0 ? 0 : Correlate(snippet, out _, out _);

    /// <summary>
    /// Where to cut a beat's snippet when the trigger caught another of its sounds than usual (a faint first sound one
    /// time, the drop a lift time later the next): too far for the usual alignment, which reaches only a few ms, so the
    /// beat would be timed on the wrong sound and, averaged in, smear the template. Works from the loudest sound, and only
    /// on a template with one sound that clearly stands out. <paramref name="wide"/> is the envelope from
    /// <paramref name="reach"/> samples before the snippet's start to its end (what has been heard so far). Returns how
    /// many samples later (negative: earlier) to cut the snippet, 0 to leave it, or null to skip the beat: its loudest
    /// sound is far from the template's but does not stand out enough to line it up by.
    /// </summary>
    public int? FarShift(double[] wide, int reach)
    {
        if (Count < FarMinCount || reach <= maxLag || wide.Length != length + reach) return 0;
        // A template without one clearly loudest sound (unlock and drop alike, or a faint watch's noise): as before.
        if (DominantPeak(_avg, TemplateDominance) is not int inTemplate) return 0;
        int loudest = 0;
        for (int k = 1; k < wide.Length; k++) if (wide[k] > wide[loudest]) loudest = k;
        int shift = loudest - reach - inTemplate;
        if (Math.Abs(shift) <= maxLag) return 0;
        return Math.Abs(shift) <= reach && DominantPeak(wide, BeatDominance) == loudest ? shift : null;
    }

    /// <summary>
    /// Index of the envelope's loudest point if it is at least <paramref name="ratio"/> times any other peak more than
    /// 3 ms away from it (the loud sound's own decay is not another peak), else null.
    /// </summary>
    private int? DominantPeak(double[] v, double ratio)
    {
        int p = 0;
        for (int k = 1; k < v.Length; k++) if (v[k] > v[p]) p = k;
        if (v[p] <= 0) return null;
        int apart = 3 * sampleRate / 1000;
        double other = 0;
        for (int k = 1; k < v.Length - 1; k++)
            if (Math.Abs(k - p) > apart && v[k] >= v[k - 1] && v[k] >= v[k + 1]) other = Math.Max(other, v[k]);
        return v[p] >= ratio * other ? p : null;
    }

    /// <summary>Cross-correlation over all lags; returns the normalised correlation at the best one.</summary>
    private double Correlate(double[] snippet, out double[] corr, out int best)
    {
        corr = new double[2 * maxLag + 1];
        best = 0;
        for (int d = -maxLag; d <= maxLag; d++)
        {
            double sum = 0;
            for (int k = Math.Max(0, -d), end = Math.Min(length, length - d); k < end; k++) sum += _avg[k] * snippet[k + d];
            corr[d + maxLag] = sum;
            if (sum > corr[best]) best = d + maxLag;
        }
        double norm = Math.Sqrt(SumSquares(_avg) * SumSquares(snippet));
        return norm > 0 ? corr[best] / norm : 0;
    }

    /// <summary>
    /// Fractional index where the beat's first sound starts: from the first rise through 10 % of
    /// the peak, back down to a quarter of the way between that level and the quiet level before it.
    /// NaN if the template has no clear beat.
    /// </summary>
    /// <remarks>
    /// Fitting a line through several low-level crossings and extending it to the quiet level was
    /// tried (1.2.0 development): slightly steadier on one recording, but tick and tock amplitudes
    /// disagreed far more (up to 40° on an ETA 6498), so this simpler walk-back was kept.
    /// </remarks>
    public double Start()
    {
        int ms = sampleRate / 1000;
        if (Count == 0 || length < 4 * ms) return double.NaN;
        double baseLevel = 0;
        for (int k = 0; k < 2 * ms; k++) baseLevel += _avg[k];
        baseLevel /= 2 * ms;
        double peak = _avg.Max();
        if (peak <= baseLevel * 1.5) return double.NaN;

        double level10 = baseLevel + 0.1 * (peak - baseLevel);
        int c = 2 * ms;
        while (c < length && _avg[c] < level10) c++;
        if (c >= length) return double.NaN;

        double localMin = double.MaxValue;
        for (int k = Math.Max(0, c - 6 * ms); k <= c; k++) localMin = Math.Min(localMin, _avg[k]);
        double threshold = localMin + 0.25 * (level10 - localMin);

        int s = c;
        while (s > 1 && _avg[s - 1] > threshold) s--;
        double lo = _avg[s - 1], hi = _avg[s];
        return hi > lo && threshold >= lo ? s - 1 + (threshold - lo) / (hi - lo) : s;
    }

    /// <summary>
    /// Index of the foot of the drop (third) sound: the loudest sound between
    /// <paramref name="minLift"/> and <paramref name="maxLift"/> samples after <paramref name="start"/>,
    /// traced back through its burst to where it first rose. NaN if there is no clear peak in range.
    /// </summary>
    public double Drop(double start, double minLift, double maxLift)
    {
        if (double.IsNaN(DropEdge(start, minLift, maxLift, false, out int c))) return double.NaN;
        int ms = sampleRate / 1000;
        int foot = c;
        while (foot > c - ms && foot > start && _avg[foot - 1] < _avg[foot]) foot--;
        return foot;
    }

    /// <summary>
    /// Fractional index where the drop sound's burst first rises through half its peak (tracing
    /// back from the peak and bridging dips of up to 0.3 ms); <paramref name="crossing"/> is the
    /// first sample at or above that level. NaN if there is no clear peak in range, or it is no
    /// sound of its own (too faint, or with no dip before it).
    /// </summary>
    private double DropEdge(double start, double minLift, double maxLift, bool timing, out int crossing)
    {
        crossing = 0;
        int ms = sampleRate / 1000;
        int a = (int)Math.Ceiling(start + minLift), b = Math.Min(length - 1, (int)(start + maxLift));
        if (double.IsNaN(start) || a < 1 || b <= a + 2) return double.NaN;

        int p = a;
        for (int k = a + 1; k <= b; k++) if (_avg[k] > _avg[p]) p = k;
        if (p <= a + 1 || p >= b - 1) return double.NaN;

        double baseLevel = _avg.Take(2 * ms).Average();
        // A drop is a sound of its own, after a dip: not a bump in the decay of the sound found as the first (when the
        // real first sound is lost in the background, the start lands on the drop itself, and what follows is its decay).
        int from = (int)Math.Ceiling(start), firstPeak = from;
        for (int k = from + 1; k < a; k++) if (_avg[k] > _avg[firstPeak]) firstPeak = k;
        double dip = double.MaxValue;
        for (int k = firstPeak; k <= p; k++) dip = Math.Min(dip, _avg[k]);
        if (dip - baseLevel > DropDip * (_avg[p] - baseLevel)) return double.NaN;
        if (_avg[p] - baseLevel < DropMinLevel * (_avg.Max() - baseLevel)) return double.NaN;

        return RiseEdge(p, a, baseLevel, timing, out crossing);
    }

    /// <summary>
    /// Fractional index where the sound peaking at <paramref name="p"/> first rises through half its height above
    /// <paramref name="baseLevel"/> (see <see cref="Crossing"/>); <paramref name="crossing"/> is the first sample at or
    /// above that level, which the lift time is measured from.
    /// </summary>
    /// <remarks>
    /// For the timing point (<paramref name="timing"/>), a sound that takes more than <see cref="SlowRiseMs"/> to climb from
    /// there to its peak is timed higher up its rise. A weaker sound running into the loud one without dropping below
    /// half between them (a Helbros tock, 2–5 ms before it) would otherwise put the point on the weaker sound's rise,
    /// which moves with how the two blend in the average: with the beat rate set, the Helbros's tocks were timed 2 ms
    /// earlier than with Auto-detect (beat error 2.6 against 0.3 ms). Clean rises take a fraction of a ms and are untouched.
    /// </remarks>
    private double RiseEdge(int p, int limit, double baseLevel, bool timing, out int crossing)
    {
        double edge = Crossing(p, limit, baseLevel, 0.5, out crossing);
        if (timing && p - edge > SlowRiseMs * sampleRate / 1000) edge = Crossing(p, limit, baseLevel, HighLevel, out _);
        return edge;
    }

    /// <summary>
    /// Fractional index where the sound peaking at <paramref name="p"/> first rises through <paramref name="level"/> of its
    /// height above <paramref name="baseLevel"/>, tracing back (no further than <paramref name="limit"/>) and bridging dips
    /// of up to 0.3 ms; <paramref name="crossing"/> is the first sample at or above that level.
    /// </summary>
    private double Crossing(int p, int limit, double baseLevel, double level, out int crossing)
    {
        int ms = sampleRate / 1000;
        double half = baseLevel + level * (_avg[p] - baseLevel);
        int c = p;
        for (int k = p; k > limit; k--)
        {
            if (_avg[k] >= half) c = k;
            else if (c - k > ms * 3 / 10) break;
        }
        crossing = c;
        if (c < 1) return c;
        double lo = _avg[c - 1], hi = _avg[c];
        return hi > lo && half >= lo ? c - 1 + (half - lo) / (hi - lo) : c;
    }

    private double Restart(double[] snippet)
    {
        Array.Copy(snippet, _avg, length);
        Count = 1;
        _misses = 0;
        TimingReference = double.NaN;
        _recentReferences.Clear();
        _driftBeats = 0;
        return 0;
    }

    private static double SumSquares(double[] v)
    {
        double s = 0;
        foreach (double x in v) s += x * x;
        return s;
    }
}
