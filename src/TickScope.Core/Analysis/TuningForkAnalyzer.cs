namespace TickScope.Core.Analysis;

/// <summary>
/// Measures a tuning-fork watch (Bulova Accutron, ESA 9162 "Mosaba", Omega f300) from its hum. Its rate is
/// the fork's frequency against nominal: at 360 Hz, 1 s/day is 0.0042 Hz. That is found by following the
/// hum's phase: a fork running fast gets steadily ahead of an exact reference tone.
/// </summary>
/// <remarks>
/// Each harmonic of the fork frequency (up to the 8th) is mixed down against an exact reference tone and
/// low-pass filtered (complex demodulation), and so are two quiet stretches of spectrum 83 Hz either side,
/// which give the background level. Through a stand microphone the fundamental is often not the loudest
/// part of the hum, so the harmonic standing out most from its background is followed. Every 50 ms its
/// phase gives a point of the timing trace: the time the fork has gained on a perfect one. There is no
/// beat error or amplitude to measure.
/// <para>The rate comes from every clearly heard harmonic (each followed the same way, in parallel), not just
/// the one on the trace: those disagreeing with the rest are dropped and the others averaged, steadier ones
/// counting more (up to a cap, so no single one decides). On an Accutron 214 the 1st, 2nd and 7th harmonics
/// agreed to 0.1–0.3 s/day but which was loudest changed with position; on another Accutron the loud 1st and
/// 2nd wobbled (±0.13 ms, 0.3–0.9 s period) while the 7th and 8th held steady.</para>
/// <para>Mains hum can sit on the same frequencies (360 Hz is the 6th harmonic of 60 Hz), so the watch
/// must be the loudest tone: with the watch removed, PMWT should hear no tone.</para>
/// <para>Thread safety: <see cref="Process"/> runs on the audio thread, the rest on the UI; one lock.</para>
/// </remarks>
public sealed class TuningForkAnalyzer : IWatchAnalyzer
{
    private const double BlockSeconds = 0.05;
    private const double FilterTau = 0.02;      // two-pole low-pass: about 5 Hz either side of the tone
    private const double NoiseOffsetHz = 83;    // background measured this far either side (clear of mains harmonics)
    private const int MaxHarmonic = 8;
    private const double SelectSeconds = 2;     // listen this long before choosing a harmonic
    private const double MinSnr = 10;           // tone power over background (10 dB) to count as heard
    private const double LevelAlpha = 0.05;     // smoothing of the tone and background levels (about 1 s)
    private const double LostSeconds = 1.5;     // tone too weak for this long: start again
    private const double MaxGapSeconds = 0.5;   // longest gap the phase is carried across
    // No result from less than this: a fork whose hum wobbles (an Accutron with a ±0.13 ms, 0.3–0.9 s periodic
    // wobble) gave rates several s/day out over 3–5 s.
    private const double MinResultSeconds = 8;
    private const double MaxScatterCycles = 0.1; // trace scattering more than this (in cycles of the tone): irregular
    private const double StrongSnr = 100;       // harmonics at least 20 dB above their background count towards the rate
    private const double OutlierSecPerDay = 1;   // a harmonic further than this (or 4 MADs) from the median is left out
    private const double SeriesSeconds = 70;    // phase history kept per harmonic (the longest averaging window plus margin)
    private const int MaxStoredPoints = 200_000;

    private readonly object _lock = new();
    private readonly int _sampleRate, _bph;
    private readonly double _forkHz, _clockError;
    private readonly int _blockSamples;
    private readonly List<Channel> _channels = [];

    private double _integrationSeconds, _liftAngle, _threshold;
    private long _n;
    private int _blockPos;
    private double _listenStart;

    private Channel? _chosen;
    private readonly List<BeatEvent> _points = [];
    private long _nextId = 1, _index;
    private int _sequence, _timingBreaks;
    private bool _sequenceEmpty = true;
    private double _seqStartTime, _seqStartPhase, _phase, _phaseRate, _lastGoodTime = double.NegativeInfinity;

    public TuningForkAnalyzer(int sampleRate, AnalyzerSettings settings)
    {
        if (!WatchMath.IsTuningFork(settings.Bph)) throw new ArgumentException("Not a tuning-fork beat rate.", nameof(settings));
        _sampleRate = sampleRate;
        _bph = settings.Bph!.Value;
        _forkHz = WatchMath.ForkHz(_bph);
        _clockError = settings.ClockErrorPpm * 1e-6;
        _integrationSeconds = settings.IntegrationSeconds;
        _liftAngle = settings.LiftAngle;
        _threshold = settings.Threshold;
        _blockSamples = (int)(BlockSeconds * sampleRate);
        double alpha = 1 - Math.Exp(-1.0 / (FilterTau * sampleRate));
        for (int h = 1; h <= MaxHarmonic && h * _forkHz + NoiseOffsetHz < 0.45 * sampleRate; h++)
            _channels.Add(new Channel(h, h * _forkHz, sampleRate, alpha));
    }

    public int? Bph => _bph;
    public double ElapsedSeconds { get { lock (_lock) return (double)_n / _sampleRate; } }
    public int TimingBreaks { get { lock (_lock) return _timingBreaks; } }
    public bool Irregular { get; private set; }
    public int Sequence { get { lock (_lock) return _sequence; } }

    /// <summary>Not used for a tuning fork (it has no lift angle); kept so settings can be passed on unchanged.</summary>
    public double LiftAngle { get { lock (_lock) return _liftAngle; } set { lock (_lock) _liftAngle = value; } }
    /// <summary>Not used for a tuning fork: the hum is followed continuously, not triggered.</summary>
    public double Threshold { get { lock (_lock) return _threshold; } set { lock (_lock) _threshold = value; } }

    public double IntegrationSeconds
    {
        get { lock (_lock) return _integrationSeconds; }
        set { lock (_lock) _integrationSeconds = value; }
    }

    /// <summary>The harmonic of the fork frequency being followed (1 = the fundamental), null while none is heard.</summary>
    public int? Harmonic { get { lock (_lock) return _chosen?.Harmonic; } }

    /// <summary>The harmonics the last result's rate was taken from.</summary>
    public IReadOnlyList<int> UsedHarmonics { get { lock (_lock) return _usedHarmonics; } }
    private int[] _usedHarmonics = [];

    /// <summary>How far each harmonic stands out from its background, in dB (index 0 = fundamental).</summary>
    public double[] HarmonicLevelsDb()
    {
        lock (_lock) return _channels.Select(c => 10 * Math.Log10(Math.Max(c.Snr, 1e-3))).ToArray();
    }

    public AnalyzerState State
    {
        get
        {
            lock (_lock)
                return _chosen != null && (double)_n / _sampleRate - _lastGoodTime <= LostSeconds ? AnalyzerState.Locked : AnalyzerState.Listening;
        }
    }

    public void Process(ReadOnlySpan<float> samples)
    {
        lock (_lock)
        {
            foreach (float x in samples)
            {
                foreach (var c in _channels) c.Add(x);
                _n++;
                if (++_blockPos < _blockSamples) continue;
                _blockPos = 0;
                foreach (var c in _channels) c.EndBlock(_n);
                OnBlock((double)_n / _sampleRate);
            }
        }
    }

    public List<BeatEvent> GetBeatsSince(long afterId)
    {
        lock (_lock)
        {
            int lo = 0, hi = _points.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (_points[mid].Id <= afterId) lo = mid + 1; else hi = mid;
            }
            return _points.GetRange(lo, _points.Count - lo);
        }
    }

    public MeasurementResult? GetResult()
    {
        lock (_lock)
        {
            Irregular = false;
            if (_chosen is not { } chosen || _sequenceEmpty) return null;
            double end = _points[^1].Time;
            var window = new List<BeatEvent>();
            for (int k = _points.Count - 1; k >= 0 && _points[k].Sequence == _sequence && _points[k].Time >= end - _integrationSeconds; k--)
                window.Add(_points[k]);
            if (window.Count < 20 || end - window[^1].Time < Math.Min(MinResultSeconds, 0.9 * _integrationSeconds)) return null;

            // Least squares: time gained (s) against time; the slope is the rate as a fraction.
            double mt = window.Average(p => p.Time), md = window.Average(p => p.DeviationMs / 1000);
            double stt = window.Sum(p => (p.Time - mt) * (p.Time - mt));
            double slope = window.Sum(p => (p.Time - mt) * (p.DeviationMs / 1000 - md)) / stt;
            var residuals = window.Select(p => Math.Abs(p.DeviationMs / 1000 - (md + slope * (p.Time - mt)))).Order().ToList();
            double scatter = residuals[residuals.Count / 2];
            Irregular = scatter > MaxScatterCycles / chosen.Hz;
            if (Irregular) return null;

            // The rate from every clearly heard harmonic over the same stretch. Harmonics that disagree with the
            // rest (a slipped cycle, a stray tone) are dropped; the others are averaged, the steadier ones (smaller
            // wobble about their own line) counting more.
            double from = Math.Max(window[^1].Time, _seqStartTime);
            var rates = new List<(int Harmonic, double Slope, double Rms)>();
            foreach (var c in _channels)
            {
                if (c != chosen && c.Snr < StrongSnr) continue;
                if (c.SlopeSince(from, end, MaxScatterCycles / c.Hz) is var (s, rms)) rates.Add((c.Harmonic, s + _clockError, Math.Max(rms, 1e-6)));
            }
            if (rates.Count > 0)
            {
                double median = Median(rates.Select(r => r.Slope));
                double spread = Math.Max(4 * 1.4826 * Median(rates.Select(r => Math.Abs(r.Slope - median))), OutlierSecPerDay / WatchMath.SecondsPerDay);
                var kept = rates.Where(r => Math.Abs(r.Slope - median) <= spread).ToList();
                // Weights capped at the typical steadiness, so one very steady harmonic (often the fundamental, which
                // mains hum can also reach) cannot outvote the rest; a harmonic that wobbles more counts for less.
                double typical = Median(kept.Select(r => r.Rms));
                double Weight((int, double, double Rms) r) => 1 / Math.Pow(Math.Max(r.Rms, typical), 2);
                slope = kept.Sum(r => r.Slope * Weight(r)) / kept.Sum(r => Weight(r));
                _usedHarmonics = kept.Select(r => r.Harmonic).ToArray();
            }
            else _usedHarmonics = [chosen.Harmonic];

            return new MeasurementResult(_bph, slope * WatchMath.SecondsPerDay, double.NaN, double.NaN, double.NaN, double.NaN,
                window.Count, end - window[^1].Time, ScatterMs: scatter * 1000, FrequencyHz: _forkHz * (1 + slope));
        }
    }

    private void OnBlock(double t)
    {
        if (_chosen == null)
        {
            if (t - _listenStart < SelectSeconds) return;
            var best = _channels.MaxBy(c => c.Snr);
            if (best == null || best.Snr < MinSnr) return;
            _chosen = best;
            _lastGoodTime = t;
            _phaseRate = 0;
            _phase = best.Phase;
            return;
        }

        foreach (var c in _channels) c.Track(t);
        var ch = _chosen;
        if (ch.BlockSnr < MinSnr / 2)
        {
            if (t - _lastGoodTime > LostSeconds) Lose(t);
            return;
        }

        // Carry the phase on from the last good block, allowing for the fork's offset from nominal.
        double gap = t - _lastGoodTime;
        if (gap > MaxGapSeconds && !_sequenceEmpty) Restart();
        double predicted = _phase + _phaseRate * gap;
        double delta = ch.Phase - predicted;
        delta -= 2 * Math.PI * Math.Round(delta / (2 * Math.PI));
        double phase = predicted + delta;
        if (gap <= BlockSeconds * 1.5 && !_sequenceEmpty)
            _phaseRate += 0.05 * ((phase - _phase) / gap - _phaseRate);
        _phase = phase;
        _lastGoodTime = t;

        if (_sequenceEmpty)
        {
            _sequenceEmpty = false;
            _seqStartTime = t;
            _seqStartPhase = phase;
            _index = 0;
        }
        // Time the fork has gained on a perfect one (as the microphone's clock sees it, then corrected for it).
        double gained = (phase - _seqStartPhase) / (2 * Math.PI * ch.Hz) + _clockError * (t - _seqStartTime);
        _points.Add(new BeatEvent(_nextId++, _sequence, t, _index++, false, gained * 1000, double.NaN, double.NaN));
        if (_points.Count > MaxStoredPoints) _points.RemoveRange(0, _points.Count - MaxStoredPoints);
    }

    private static double Median(IEnumerable<double> values)
    {
        var s = values.Order().ToList();
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    /// <summary>The tone faded away: listen again, and start a new trace when it comes back.</summary>
    private void Lose(double t)
    {
        _chosen = null;
        foreach (var c in _channels) c.StopTracking();
        _listenStart = t;
        if (!_sequenceEmpty) Restart();
    }

    private void Restart()
    {
        _timingBreaks++;
        _sequence++;
        _sequenceEmpty = true;
        _phaseRate = 0;
    }

    /// <summary>One harmonic: the tone mixed down to 0 Hz, plus two stretches of background either side.</summary>
    private sealed class Channel(int harmonic, double hz, int sampleRate, double alpha)
    {
        private readonly Demodulator _tone = new(hz, sampleRate, alpha);
        private readonly Demodulator _below = new(hz - NoiseOffsetHz, sampleRate, alpha);
        private readonly Demodulator _above = new(hz + NoiseOffsetHz, sampleRate, alpha);
        private double _toneLevel, _noiseLevel;

        public int Harmonic => harmonic;
        public double Hz => hz;
        /// <summary>Phase of the tone against the reference at the end of the last block (radians).</summary>
        public double Phase { get; private set; }
        /// <summary>Smoothed tone-to-background power ratio.</summary>
        public double Snr => _noiseLevel > 0 ? _toneLevel / _noiseLevel : 0;
        /// <summary>The last block's tone power over the smoothed background.</summary>
        public double BlockSnr { get; private set; }

        // Phase followed over time, as for the trace: the time this harmonic says the fork has gained.
        private bool _tracking;
        private double _unwrapped, _start, _phaseRate, _lastGood;
        private readonly List<(double T, double Gained)> _series = [];

        /// <summary>Carries this harmonic's phase on by one block (if it is heard well enough).</summary>
        public void Track(double t)
        {
            if (BlockSnr < MinSnr / 2)
            {
                if (_tracking && t - _lastGood > MaxGapSeconds) StopTracking();
                return;
            }
            if (!_tracking)
            {
                _tracking = true;
                _unwrapped = _start = Phase;
                _phaseRate = 0;
                _series.Clear();
            }
            else
            {
                double gap = t - _lastGood, predicted = _unwrapped + _phaseRate * gap;
                double delta = Phase - predicted;
                delta -= 2 * Math.PI * Math.Round(delta / (2 * Math.PI));
                double phase = predicted + delta;
                if (gap <= BlockSeconds * 1.5) _phaseRate += 0.05 * ((phase - _unwrapped) / gap - _phaseRate);
                _unwrapped = phase;
            }
            _lastGood = t;
            _series.Add((t, (_unwrapped - _start) / (2 * Math.PI * hz)));
            int old = 0;
            while (old < _series.Count && _series[old].T < t - SeriesSeconds) old++;
            if (old > 0) _series.RemoveRange(0, old);
        }

        public void StopTracking()
        {
            _tracking = false;
            _series.Clear();
        }

        /// <summary>
        /// Rate (fraction, before clock correction) from this harmonic's continuous phase between the two times,
        /// or null if it was not followed throughout or scatters more than <paramref name="maxScatter"/> seconds.
        /// </summary>
        public (double Slope, double Rms)? SlopeSince(double from, double to, double maxScatter)
        {
            var pts = _series.Where(p => p.T >= from - 1e-9 && p.T <= to + 1e-9).ToList();
            if (pts.Count < 20 || pts[0].T > from + 0.5 || pts[^1].T < to - 0.5) return null;
            double mt = pts.Average(p => p.T), mg = pts.Average(p => p.Gained);
            double slope = pts.Sum(p => (p.T - mt) * (p.Gained - mg)) / pts.Sum(p => (p.T - mt) * (p.T - mt));
            var residuals = pts.Select(p => Math.Abs(p.Gained - (mg + slope * (p.T - mt)))).Order().ToList();
            if (residuals[residuals.Count / 2] > maxScatter) return null;
            return (slope, Math.Sqrt(residuals.Average(r => r * r)));
        }

        public void Add(float x)
        {
            _tone.Add(x);
            _below.Add(x);
            _above.Add(x);
        }

        public void EndBlock(long n)
        {
            var (ti, tq) = _tone.End(n);
            var (bi, bq) = _below.End(n);
            var (ai, aq) = _above.End(n);
            double tone = ti * ti + tq * tq, noise = (bi * bi + bq * bq + ai * ai + aq * aq) / 2;
            Phase = Math.Atan2(tq, ti);
            _toneLevel = _toneLevel == 0 ? tone : _toneLevel + LevelAlpha * (tone - _toneLevel);
            _noiseLevel = _noiseLevel == 0 ? noise : _noiseLevel + LevelAlpha * (noise - _noiseLevel);
            BlockSnr = _noiseLevel > 0 ? tone / _noiseLevel : 0;
        }
    }

    /// <summary>Mixes the signal with an exact reference tone and low-pass filters it (two poles).</summary>
    private sealed class Demodulator(double hz, int sampleRate, double alpha)
    {
        private readonly double _stepCos = Math.Cos(2 * Math.PI * hz / sampleRate), _stepSin = Math.Sin(2 * Math.PI * hz / sampleRate);
        private double _cos = 1, _sin, _i1, _q1, _i2, _q2;

        public void Add(float x)
        {
            _i1 += alpha * (x * _cos - _i1);
            _q1 += alpha * (-x * _sin - _q1);
            _i2 += alpha * (_i1 - _i2);
            _q2 += alpha * (_q1 - _q2);
            (_cos, _sin) = (_cos * _stepCos - _sin * _stepSin, _sin * _stepCos + _cos * _stepSin);
        }

        /// <summary>The filtered value; the reference is re-aligned to its exact phase for sample n so it never drifts.</summary>
        public (double I, double Q) End(long n)
        {
            double cycles = hz * n / sampleRate;
            (_sin, _cos) = Math.SinCos(2 * Math.PI * (cycles - Math.Floor(cycles)));
            return (_i2, _q2);
        }
    }
}
