namespace TickScope.Core.Analysis;

/// <summary>
/// Streaming timegrapher analysis. Feed it microphone samples; it finds each beat's first
/// sound (unlocking) and third sound (drop), tracks the beat sequence and derives rate,
/// beat error and amplitude.
/// </summary>
/// <remarks>
/// Pipeline: high-pass filter → rectify + smooth into an envelope → adaptive threshold
/// detects each beat → the beat is numbered (tick or tock) from its rough time → its envelope
/// is aligned to the running average of its kind (<see cref="BeatTemplate"/>), which gives the
/// precise beat time (start of the first sound) and, from the average, the lift time.
/// <para>Thread safety: <see cref="Process"/> is called from the audio thread, all other
/// members from the UI; everything is guarded by one lock.</para>
/// </remarks>
public sealed class BeatAnalyzer : IWatchAnalyzer
{
    private const double EnvelopeTauSeconds = 0.00015;
    private const double RingSeconds = 4;
    private const double WarmupSeconds = 0.4;
    private const double PulseLevel = 0.3;          // fraction of a pulse's peak used as its timing point
    private const double MinAmplitude = 100, MaxAmplitude = 380;
    private const double SnippetPreSeconds = 0.016;   // envelope kept before the trigger (first sound can start ~10 ms earlier)
    private const double AlignSeconds = 0.006;        // how far a beat may shift against its template
    private const double TimeStepSeconds = 0.0015;    // beat further than this from its expected time counts as off
    private const double PredictSeconds = 3;         // beats used to predict the next one
    private const double FailSafeSeconds = 2;        // no accepted beat for this long: restart timing
    private const double MinResultSeconds = 3;       // shortest span of beats a result is shown for
    private const double MaxScatterMs = 1.5;         // beats scattering more than this around the fit: too irregular
    private const double MaxShiftSeconds = 0.003;    // a timing reference moving further than this went to another sound: restart
    private const double SearchToleranceSeconds = 0.0008; // a beat found by its shape must be this close to where it was due
    private const int SearchMinBeats = 8;            // fewest recent beats to predict from when beats are missing
    private const double SearchMinCorrelation = 0.6;     // ... and match its template's shape (Pearson) at least this well
    private const int MaxStoredBeats = 200_000;
    private const int BphDetectBeats = 20;

    private readonly object _lock = new();
    private readonly int _sampleRate;
    private readonly int? _fixedBph;
    private readonly Biquad _hp1, _hp2;
    private readonly double _envAlpha, _floorAlpha, _fastFloorAlpha, _peakDecay, _quietUp, _quietDown;
    private readonly float[] _ring;

    private double _liftAngle, _integrationSeconds, _threshold;
    private readonly bool _coAxial;
    private readonly double _clockScale; // measured seconds per true second (sample clock error)

    private long _n;                 // samples processed so far
    private double _env, _floor = 1e-5, _quietFloor = 1e-5, _peakLevel;
    private long _refractoryUntil;
    private long? _pendingOnset;
    private double _lastOnsetTime = double.NegativeInfinity;

    private int? _bph;
    private readonly List<double> _rawOnsets = [];

    private readonly List<BeatEvent> _beats = [];
    private long _nextId = 1;
    private int _sequence;
    private bool _inSequence, _sequenceEmpty;
    private double _sequenceStart, _lastTime, _lastRoughTime, _periodEstimate;
    private long _lastIndex;
    private int _rejects;
    private readonly List<double> _offSteps = [];

    private BeatTemplate? _tickTemplate, _tockTemplate;
    private int _snippetPre, _snippetLength;
    private int _farReach; // how far from the trigger a beat's other sounds can be (samples): a lift time at the lowest amplitude
    private (long Start, long Index, double RoughTime)? _deferred; // a beat whose snippet moved later, waiting for the rest of its sound

    // Search for a beat the trigger missed (see SearchForMissedBeat).
    private long _searchIndex = -1, _searchStart, _searchDue;
    private double _searchPredicted, _searchTolerance;
    private readonly double[] _roughOffset = [double.NaN, double.NaN]; // beat time − rough time, tick and tock

    public BeatAnalyzer(int sampleRate, AnalyzerSettings settings)
    {
        _sampleRate = sampleRate;
        _fixedBph = settings.Bph;
        _bph = settings.Bph;
        _liftAngle = settings.LiftAngle;
        _coAxial = settings.CoAxial;
        _clockScale = 1 + settings.ClockErrorPpm * 1e-6;
        _integrationSeconds = settings.IntegrationSeconds;
        _threshold = settings.Threshold;

        _hp1 = Biquad.HighPass(sampleRate, settings.HighPassHz);
        _hp2 = Biquad.HighPass(sampleRate, settings.HighPassHz);
        _envAlpha = 1 - Math.Exp(-1.0 / (EnvelopeTauSeconds * sampleRate));
        _floorAlpha = 1.0 / (0.3 * sampleRate);
        _fastFloorAlpha = 1.0 / (0.05 * sampleRate);
        _peakDecay = Math.Exp(-1.0 / (3.0 * sampleRate));
        _quietUp = 1.0 / (2.0 * sampleRate);
        _quietDown = 1.0 / (0.02 * sampleRate);
        _ring = new float[(int)(RingSeconds * sampleRate)];
        if (_bph is int b) Lock(b);
    }

    public int SampleRate => _sampleRate;

    public double LiftAngle
    {
        get { lock (_lock) return _liftAngle; }
        set { lock (_lock) _liftAngle = value; }
    }

    public double IntegrationSeconds
    {
        get { lock (_lock) return _integrationSeconds; }
        set { lock (_lock) _integrationSeconds = value; }
    }

    public double Threshold
    {
        get { lock (_lock) return _threshold; }
        set { lock (_lock) _threshold = Math.Clamp(value, 0.02, 0.95); }
    }

    /// <summary>Locked beat rate (fixed or detected), null while still detecting.</summary>
    public int? Bph { get { lock (_lock) return _bph; } }

    public double ElapsedSeconds { get { lock (_lock) return (double)_n / _sampleRate; } }

    /// <summary>
    /// Times timing restarted: after lost audio samples (the computer could not keep up with the
    /// microphone), when a beat sound's reference point had to move, or after losing lock.
    /// </summary>
    public int TimingBreaks { get { lock (_lock) return _timingBreaks; } private set => _timingBreaks = value; }
    private int _timingBreaks;

    /// <summary>
    /// The last <see cref="GetResult"/> found the beats too irregular to measure (they scatter far
    /// more around a steady rate than a working watch does).
    /// </summary>
    public bool Irregular { get; private set; }

    /// <summary>
    /// Beats the trigger missed (too faint against the background) but that were found by their
    /// sound's shape where the next beat was due.
    /// </summary>
    public int RecoveredBeats { get { lock (_lock) return _recoveredBeats; } }
    private int _recoveredBeats;

    /// <summary>Id of the current beat sequence; it changes whenever tracking had to restart.</summary>
    public int Sequence { get { lock (_lock) return _sequence; } }

    public AnalyzerState State
    {
        get
        {
            lock (_lock)
            {
                double now = (double)_n / _sampleRate;
                if (now - _lastOnsetTime > 2.5) return AnalyzerState.Listening;
                return _bph is null ? AnalyzerState.DetectingBph : AnalyzerState.Locked;
            }
        }
    }

    public void Process(ReadOnlySpan<float> samples)
    {
        lock (_lock)
        {
            long warmup = (long)(WarmupSeconds * _sampleRate);
            foreach (float s in samples)
            {
                double y = _hp2.Process(_hp1.Process(s));
                _env += _envAlpha * (Math.Abs(y) - _env);
                long i = _n++;
                _ring[i % _ring.Length] = (float)_env;
                _peakLevel *= _peakDecay;
                // Tracks the quiet background between beats (falls fast, rises slowly), unlike _floor
                // which also absorbs the decaying tail of each beat.
                _quietFloor += (_env < _quietFloor ? _quietDown : _quietUp) * (_env - _quietFloor);

                if (i < warmup)
                {
                    _floor += _fastFloorAlpha * (_env - _floor);
                    continue;
                }

                if (_deferred is { } d && i >= d.Start + _snippetLength) TimeDeferredBeat();
                if (_pendingOnset is null)
                {
                    double thr = CurrentThreshold();
                    if (_env < thr) _floor += _floorAlpha * (_env - _floor);
                    if (i >= _refractoryUntil && _env > thr)
                    {
                        _pendingOnset = i;
                        _refractoryUntil = i + RefractorySamples();
                    }
                }
                else if (i >= _pendingOnset.Value + CollectSamples())
                {
                    AnalyseBeat(_pendingOnset.Value);
                    _pendingOnset = null;
                }

                // Only once the trigger has had its chance at the beat (nothing pending).
                if (_searchIndex >= 0 && i >= _searchDue && _pendingOnset is null) SearchForMissedBeat();
            }
        }
    }

    /// <summary>Beats accepted after the beat with id <paramref name="afterId"/>.</summary>
    public List<BeatEvent> GetBeatsSince(long afterId)
    {
        lock (_lock)
        {
            int lo = 0, hi = _beats.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (_beats[mid].Id <= afterId) lo = mid + 1; else hi = mid;
            }
            return _beats.GetRange(lo, _beats.Count - lo);
        }
    }

    /// <summary>The averaged tick and tock envelopes, with the measured first and third sounds.</summary>
    public (BeatWaveform? Tick, BeatWaveform? Tock) GetLatestWaveforms()
    {
        lock (_lock)
        {
            if (_bph is not int bph) return (null, null);
            return (Waveform(_tickTemplate, false, bph), Waveform(_tockTemplate, true, bph));
        }
    }

    private BeatWaveform? Waveform(BeatTemplate? t, bool tock, int bph)
    {
        if (t is not { Count: > 0 }) return null;
        double start = t.Start();
        if (double.IsNaN(start)) return null;
        int from = Math.Max(0, (int)start - 2 * _sampleRate / 1000);
        var env = t.Values.Skip(from).ToArray();
        return new BeatWaveform(tock, env, (from - start) * 1000.0 / _sampleRate, 1000.0 / _sampleRate, LiftMs(t, bph));
    }

    /// <summary>Lift time (first to third sound) of a template in ms, NaN if not found.</summary>
    private double LiftMs(BeatTemplate? t, int bph)
    {
        if (t is not { Count: > 0 }) return double.NaN;
        if (_coAxial) return double.NaN; // amplitude is not measurable on a co-axial escapement here
        double start = t.Start();
        double drop = t.Drop(start, MinLift(bph) * _sampleRate, MaxLift(bph) * _sampleRate);
        return (drop - start) * 1000.0 / _sampleRate;
    }

    private double Amplitude(double liftMs, int bph) =>
        double.IsNaN(liftMs) ? double.NaN : WatchMath.AmplitudeFromLiftTime(liftMs / 1000, _liftAngle, bph);

    /// <summary>Averages over the integration window, or null if there are not enough beats yet.</summary>
    public MeasurementResult? GetResult()
    {
        lock (_lock)
        {
            if (_bph is not int bph || !_inSequence) return null;
            var window = WindowBeats(_lastTime);
            // Too few beats (just after starting, or after timing restarted) give wild figures such
            // as +500 s/d from 9 beats: wait for a few seconds' worth.
            Irregular = false;
            if (window.Count < 8 || window[^1].Time - window[0].Time < Math.Min(MinResultSeconds, 0.9 * _integrationSeconds)) return null;
            if (!TryFit(window, out double period, out double tockOffset, out double scatter)) return null;
            // Healthy watches scatter about 0.02–0.1 ms around the fit. Far more means the beat itself is
            // erratic (the watch hesitating, knocking or nearly stopping): no rate or beat error means
            // anything then, so say so rather than show figures like +600 s/d.
            Irregular = scatter * 1000 > MaxScatterMs;
            if (Irregular) return null;

            // Tick and tock lift times should be equal (the balance covers the same lift angle both
            // ways at the same speed), so the reported amplitude uses their mean.
            double liftTick = LiftMs(_tickTemplate, bph), liftTock = LiftMs(_tockTemplate, bph);
            double ampTick = Amplitude(liftTick, bph), ampTock = Amplitude(liftTock, bph);
            // A side beyond what a lever escapement can swing took an earlier sound for its drop (a Poljot 3133 tick
            // read 456° with the tock at 297°, averaging to 360°): the amplitude is taken from the other side, if that
            // reads plausibly. Both sides are still reported, and the reading stays marked uncertain, since a side
            // misread so far says the beat sounds are hard to read.
            const double max = MeasurementResult.MaxPlausibleAmplitude;
            var lifts = new[] { (Lift: liftTick, Amp: ampTick), (Lift: liftTock, Amp: ampTock) }
                .Where(s => !double.IsNaN(s.Lift)).ToList();
            if (lifts.Any(s => s.Amp <= max)) lifts.RemoveAll(s => s.Amp > max);
            double amp = lifts.Count == 0 ? double.NaN : Amplitude(lifts.Average(s => s.Lift), bph);

            return new MeasurementResult(
                bph,
                WatchMath.RateFromPeriod(period / _clockScale, bph),
                Math.Abs(tockOffset) * 1000,
                amp, ampTick, ampTock,
                window.Count,
                window[^1].Time - window[0].Time,
                _coAxial,
                scatter * 1000);
        }
    }

    // ---------------------------------------------------------------- detection

    private double CurrentThreshold()
    {
        double minThr = _floor * 2.5 + 1e-6;
        if (_peakLevel <= 0) return _floor * 3.5 + 1e-6;
        return Math.Max(minThr, _floor + _threshold * (_peakLevel - _floor));
    }

    private long RefractorySamples() =>
        (long)((_bph is int b ? 0.65 * WatchMath.BeatPeriod(b) : 0.05) * _sampleRate);

    private long CollectSamples() =>
        _bph is null ? (long)(0.004 * _sampleRate) : _snippetLength - _snippetPre;

    /// <summary>Beat rate is known: size the beat snippets and create the tick/tock templates.</summary>
    private void Lock(int bph)
    {
        _bph = bph;
        _periodEstimate = WatchMath.BeatPeriod(bph);
        // Long enough for the lowest amplitude at a generous lift angle, so lift angle edits need no resize.
        double longestLift = WatchMath.LiftTimeFromAmplitude(MinAmplitude, 60, bph) * 1.1;
        _snippetPre = (int)(SnippetPreSeconds * _sampleRate);
        _snippetLength = _snippetPre + (int)((longestLift + 0.006) * _sampleRate);
        _farReach = (int)((longestLift + 0.001) * _sampleRate);
        int maxLag = (int)(AlignSeconds * _sampleRate);
        _tickTemplate = new BeatTemplate(_snippetLength, _sampleRate, maxLag, allowReanchor: !_coAxial);
        _tockTemplate = new BeatTemplate(_snippetLength, _sampleRate, maxLag, allowReanchor: !_coAxial);
    }

    /// <summary>Weight of a new beat in its template: about the averaging window's worth of beats.</summary>
    private double TemplateAlpha(BeatTemplate t, int bph)
    {
        double beatsPerKind = _integrationSeconds * bph / 3600 / 2;
        return Math.Max(1.0 / (t.Count + 1), 1.0 / Math.Clamp(beatsPerKind, 8, 64));
    }

    private double MaxLift(int bph) => WatchMath.LiftTimeFromAmplitude(MinAmplitude, _liftAngle, bph) * 1.1;
    private double MinLift(int bph) => WatchMath.LiftTimeFromAmplitude(MaxAmplitude, _liftAngle, bph) * 0.85;

    private float Env(long idx) => _ring[idx % _ring.Length];

    private long ArgMax(long from, long to)
    {
        long best = from;
        for (long k = from + 1; k <= to; k++)
            if (Env(k) > Env(best)) best = k;
        return best;
    }

    /// <summary>
    /// From a pulse's peak, walk back to where the envelope rises through
    /// <see cref="PulseLevel"/> of the peak, stopping early at a valley between pulses.
    /// Returns a fractional sample index.
    /// </summary>
    private double PulseStart(long peak, long limit)
    {
        double p = Env(peak);
        double level = _floor + PulseLevel * (p - _floor);
        double valley = _floor + 0.6 * (p - _floor);
        long k = peak;
        while (k > limit && Env(k - 1) > level)
        {
            if (Env(k - 1) > Env(k) && Env(k) < valley) return k;
            k--;
        }
        double lo = Env(k - 1), hi = Env(k);
        if (hi > lo && level >= lo && level <= hi) return k - 1 + (level - lo) / (hi - lo);
        return k;
    }

    private void AnalyseBeat(long onset)
    {
        int ms = _sampleRate / 1000;
        long collectEnd = onset + CollectSamples();

        // Rough beat time: start of the pulse that tripped the trigger. Good enough to number the
        // beat; the precise time comes from aligning the whole beat to its template.
        long p1 = ArgMax(onset, onset + ms / 2);
        double roughTime = PulseStart(p1, onset - 3 * ms) / _sampleRate;

        double beatPeak = Env(ArgMax(onset, collectEnd));
        _peakLevel = _peakLevel <= 0 ? beatPeak : 0.85 * _peakLevel + 0.15 * Math.Min(beatPeak, 3 * _peakLevel);
        _lastOnsetTime = roughTime;

        if (_bph is not int bph)
        {
            _rawOnsets.Add(roughTime);
            TryDetectBph();
            return;
        }

        if (!TryNumber(roughTime, out long index)) return;
        // Already found by its shape (the trigger caught it late, on its drop sound).
        if (!_sequenceEmpty && _beats.Count > 0 && _beats[^1].Sequence == _sequence && index <= _beats[^1].Index) return;

        long snippetStart = onset - _snippetPre;
        var snippet = new double[_snippetLength];
        for (int k = 0; k < _snippetLength; k++) snippet[k] = Math.Max(0, Env(snippetStart + k) - _quietFloor);

        // After tracking restarts, the first beat could be either kind: tell by its sound, so
        // ticks keep going to the tick template (and beat error keeps its sign).
        if (_sequenceEmpty && index == 0 && _tockTemplate!.Count >= BeatTemplate.MatureCount
            && _tockTemplate.Similarity(snippet) > _tickTemplate!.Similarity(snippet))
            index = 1;

        bool tock = index % 2 == 1;
        var template = tock ? _tockTemplate! : _tickTemplate!;

        _lastRoughTime = roughTime;
        _lastIndex = index;

        // The trigger fires on whichever of the beat's sounds first stands out: on a watch whose first sound is barely
        // above the background (a Seiko 7005), sometimes that one, sometimes the drop a lift time later. Too far apart
        // for the usual alignment, so a beat caught on another sound than its template's would be timed on the wrong
        // one, a false beat error of a whole lift time. Cut its snippet where it lines up instead (from what has been
        // heard so far: up to the snippet's end).
        var heard = new double[_farReach + _snippetLength];
        for (int k = 0; k < heard.Length; k++) heard[k] = Math.Max(0, Env(snippetStart - _farReach + k) - _quietFloor);
        switch (template.FarShift(heard, _farReach))
        {
            case null: return; // caught on another sound, but not clearly enough to line it up: leave it out
            case int shift and < 0:
                snippetStart += shift;
                Array.Copy(heard, _farReach + shift, snippet, 0, _snippetLength);
                break;
            case int shift and > 0:
                // Its snippet ends later than has been heard yet: time it once the rest is in.
                _deferred = (snippetStart + shift, index, roughTime);
                return;
        }
        TimeBeat(snippetStart, snippet, index, roughTime);
    }

    private void TimeDeferredBeat()
    {
        var (snippetStart, index, roughTime) = _deferred!.Value;
        _deferred = null;
        var snippet = new double[_snippetLength];
        for (int k = 0; k < _snippetLength; k++) snippet[k] = Math.Max(0, Env(snippetStart + k) - _quietFloor);
        TimeBeat(snippetStart, snippet, index, roughTime);
    }

    /// <summary>Aligns the beat's snippet with its kind's template and, once the template is ready, times the beat.</summary>
    private void TimeBeat(long snippetStart, double[] snippet, long index, double roughTime)
    {
        if (_bph is not int bph) return;
        bool tock = index % 2 == 1;
        var template = tock ? _tockTemplate! : _tickTemplate!;
        if (template.Add(snippet, TemplateAlpha(template, bph)) is not double lag) return;
        double before = template.TimingReference;
        if (template.UpdateReference(MinLift(bph) * _sampleRate, MaxLift(bph) * _sampleRate))
        {
            double moved = (template.TimingReference - before) / _sampleRate;
            // A small move is the average settling; a large one is a different sound (a hesitating Seiko 5126 jumped
            // 9.5 ms), whose beats must not be joined to the earlier ones.
            if (Math.Abs(moved) <= MaxShiftSeconds) ShiftBeats(tock, moved);
            else RestartTimeBase();
        }
        double reference = template.TimingReference;
        if (double.IsNaN(reference)) return; // template still forming

        // The template's reference point sits at index `reference`; in this beat it is `lag` samples later.
        double time = (snippetStart + lag + reference) / _sampleRate;
        if (!CheckTimeBase(time, index)) return;
        int kind = tock ? 1 : 0;
        _roughOffset[kind] = double.IsNaN(_roughOffset[kind]) ? time - roughTime : 0.9 * _roughOffset[kind] + 0.1 * (time - roughTime);
        Commit(time, index, bph, LiftMs(template, bph));
    }

    /// <summary>
    /// After each beat, arranges to look for the next one by its shape, in case it is too faint for
    /// the trigger: once the template of that kind is mature and recent beats predict where it is due.
    /// </summary>
    private void ScheduleSearch(long index)
    {
        _searchIndex = -1;
        var template = index % 2 == 1 ? _tockTemplate : _tickTemplate;
        if (template is not { Count: >= BeatTemplate.MatureCount } || double.IsNaN(template.TimingReference)) return;
        if (!TryPredict(index, out double predicted, out double scatter, SearchMinBeats, PredictSeconds * 0.5) || predicted <= _lastTime || predicted - _lastTime > FailSafeSeconds) return;

        _searchIndex = index;
        _searchPredicted = predicted;
        _searchTolerance = Math.Max(SearchToleranceSeconds, 3 * scatter);
        _searchStart = (long)Math.Round(predicted * _sampleRate - template.TimingReference);
        _searchDue = _searchStart + _snippetLength + (long)(AlignSeconds * _sampleRate) + 1;
    }

    /// <summary>
    /// The trigger did not produce the beat that was due (on a quiet watch it fires on only some
    /// beats, or on noise). Compare the sound where the beat should be with that kind's template:
    /// if it has the beat's shape and lines up with the prediction, time it like any other beat.
    /// It is not blended into the template, so faint or misread beats cannot change the reference
    /// sound. If not found, the following beat is looked for.
    /// </summary>
    private void SearchForMissedBeat()
    {
        long index = _searchIndex;
        _searchIndex = -1;
        if (_bph is not int bph || _sequenceEmpty || _beats.Count == 0 || index <= _beats[^1].Index) return;

        bool tock = index % 2 == 1;
        var template = tock ? _tockTemplate! : _tickTemplate!;
        var snippet = new double[_snippetLength];
        for (int k = 0; k < _snippetLength; k++) snippet[k] = Math.Max(0, Env(_searchStart + k) - _quietFloor);
        template.Match(snippet, out double lag);
        double similarity = template.ShapeCorrelation(snippet, (int)Math.Round(lag));
        double time = (_searchStart + lag + template.TimingReference) / _sampleRate;

        if (similarity >= SearchMinCorrelation && Math.Abs(time - _searchPredicted) <= _searchTolerance)
        {
            _recoveredBeats++;
            int kind = tock ? 1 : 0;
            if (!double.IsNaN(_roughOffset[kind]))
            {
                // Number the trigger's next beat from this one, as if the trigger had caught it.
                _lastRoughTime = time - _roughOffset[kind];
                _lastIndex = index;
            }
            Commit(time, index, bph, LiftMs(template, bph));
        }
        else ScheduleSearch(index + 1);
    }

    /// <summary>
    /// Compares the beat with where recent beats say it should be. A beat far off is dropped. If
    /// several in a row are off by the same step, samples went missing (an audio dropout shifts
    /// every later beat equally), so timing restarts from here rather than mixing beats from both
    /// sides of the gap into the rate; noise scatters beats by differing amounts, which does not
    /// count as a step. And whatever the reason, if no beat has been accepted for a couple of
    /// seconds, timing restarts too, so a bad prediction can never lock out every later beat.
    /// </summary>
    private bool CheckTimeBase(double time, long index)
    {
        // With beats missing (a quiet watch) there may be too few for the usual prediction: then use fewer,
        // rather than accept any sound that happens to fall near the right time.
        if (_sequenceEmpty || !(TryPredict(index, out double predicted, out double scatter)
                                || TryPredict(index, out predicted, out scatter, SearchMinBeats, PredictSeconds * 0.5)))
        {
            _offSteps.Clear();
            return true;
        }
        double tolerance = Math.Max(TimeStepSeconds, 5 * scatter);
        double step = time - predicted;
        if (Math.Abs(step) <= tolerance)
        {
            _offSteps.Clear();
            return true;
        }

        _offSteps.Add(step);
        if (_offSteps.Count > 3) _offSteps.RemoveAt(0);
        bool consistentStep = _offSteps.Count == 3 && _offSteps.Max() - _offSteps.Min() <= tolerance;
        bool lockedOut = time - _lastTime > FailSafeSeconds;
        if (!consistentStep && !lockedOut) return false;

        RestartTimeBase();
        return true;
    }

    /// <summary>
    /// A template's timing reference moved a little, by <paramref name="seconds"/> (its average settled with the
    /// sound's rise elsewhere, e.g. 1.5 ms on a Poljot 3133 tock): beats of that kind timed so far are moved by the same
    /// amount, so they stay comparable with the ones to come. Restarting instead (as up to 1.10.7) threw them all away:
    /// no readings for several seconds, then figures from a few beats that jumped about.
    /// </summary>
    private void ShiftBeats(bool tock, double seconds)
    {
        for (int k = _beats.Count - 1; k >= 0 && _beats[k].Sequence == _sequence; k--)
        {
            var b = _beats[k];
            if (b.IsTock == tock) _beats[k] = b with { Time = b.Time + seconds, DeviationMs = b.DeviationMs - seconds * 1000 };
        }
        if (_beats.Count > 0 && _beats[^1].Sequence == _sequence) _lastTime = _beats[^1].Time;
        int kind = tock ? 1 : 0;
        if (!double.IsNaN(_roughOffset[kind])) _roughOffset[kind] += seconds;
        _offSteps.Clear();
    }

    /// <summary>Starts a new beat sequence from the next accepted beat (the rate and trace start afresh).</summary>
    private void RestartTimeBase()
    {
        _offSteps.Clear();
        TimingBreaks++;
        _sequence++;
        _sequenceEmpty = true;
    }

    private void TryDetectBph()
    {
        if (_rawOnsets.Count < BphDetectBeats) return;
        if (_rawOnsets.Count > BphDetectBeats) _rawOnsets.RemoveAt(0);

        // Two-beat spans cancel the beat error, which can skew single intervals by several %.
        var spans = new List<double>();
        for (int k = 0; k + 2 < _rawOnsets.Count; k++) spans.Add((_rawOnsets[k + 2] - _rawOnsets[k]) / 2);
        double median = Median(spans);
        int? found = WatchMath.NearestStandardBph(median);
        if (found is int b && spans.Count(s => Math.Abs(s / WatchMath.BeatPeriod(b) - 1) < 0.03) < spans.Count * 0.6) found = null;
        found ??= BphFromRepeats(_rawOnsets);
        if (found is not int bph) return;

        double p = WatchMath.BeatPeriod(bph);
        Lock(bph);
        _rawOnsets.Clear();
        _refractoryUntil = _n + (long)(0.3 * p * _sampleRate);
    }

    /// <summary>
    /// Beat rate from how the sounds repeat, for a watch that makes more than two sounds the trigger catches per
    /// oscillation (a serviced Helbros at 21,600 bph had one or two more, 35–100 ms after every tock, so the intervals
    /// between sounds were a mix of 50, 64 and 116 ms besides the 167 ms beat). Whatever the sounds, the pattern recurs
    /// every oscillation (two beats): the fastest standard rate for which most sounds recur one oscillation later. Any
    /// multiple of the oscillation would fit too, hence fastest first; a rate twice too fast does not fit, since the
    /// sounds after the tock do not follow the tick.
    /// </summary>
    private static int? BphFromRepeats(List<double> onsets)
    {
        const double tolerance = 0.02, minShare = 0.8;
        const int minTested = 8;
        foreach (int bph in WatchMath.StandardBph.OrderDescending())
        {
            double cycle = 2 * WatchMath.BeatPeriod(bph);
            int tested = 0, repeated = 0;
            foreach (double t in onsets)
            {
                if (t + cycle * (1 + tolerance) > onsets[^1]) break;
                tested++;
                if (onsets.Any(u => Math.Abs(u - t - cycle) <= tolerance * cycle)) repeated++;
            }
            if (tested >= minTested && repeated >= minShare * tested) return bph;
        }
        return null;
    }

    // ---------------------------------------------------------------- sequence tracking

    /// <summary>
    /// Beat number within the sequence from the beat's rough time (compared with the previous
    /// beat's rough time, so both use the same reference point). False for a spurious sound.
    /// </summary>
    private bool TryNumber(double roughTime, out long index)
    {
        index = 0;
        if (!_inSequence || roughTime - _lastRoughTime > 3.0)
        {
            StartSequence(roughTime);
            return true;
        }
        double k = (roughTime - _lastRoughTime) / _periodEstimate;
        long r = (long)Math.Round(k);
        if (r < 1 || Math.Abs(k - r) > 0.2)
        {
            // Spurious sound (or we latched onto one). Restart if it keeps happening.
            if (++_rejects < 6) return false;
            StartSequence(roughTime);
            return true;
        }
        index = _lastIndex + r;
        _rejects = 0;
        return true;
    }

    private void Commit(double time, long index, int bph, double liftMs)
    {
        double nominal = WatchMath.BeatPeriod(bph) * _clockScale; // a perfect watch, as the microphone's clock sees it
        if (_sequenceEmpty) _sequenceStart = time - index * nominal;
        _sequenceEmpty = false;
        var beat = new BeatEvent(_nextId++, _sequence, time, index, index % 2 == 1,
            (_sequenceStart + index * nominal - time) * 1000, Amplitude(liftMs, bph), liftMs);

        _beats.Add(beat);
        if (_beats.Count > MaxStoredBeats) _beats.RemoveRange(0, _beats.Count - MaxStoredBeats);
        _lastTime = time;

        var window = WindowBeats(time);
        if (window.Count >= 8 && TryFit(window, out double period, out _) && Math.Abs(period / nominal - 1) < 0.02)
            _periodEstimate = period;
        ScheduleSearch(index + 1);
    }

    private void StartSequence(double roughTime)
    {
        _sequence++;
        _inSequence = true;
        _sequenceEmpty = true;
        _lastRoughTime = roughTime;
        _lastIndex = 0;
        _rejects = 0;
        if (_bph is int b) _periodEstimate = WatchMath.BeatPeriod(b);
    }

    private List<BeatEvent> WindowBeats(double endTime)
    {
        var list = new List<BeatEvent>();
        for (int k = _beats.Count - 1; k >= 0; k--)
        {
            var b = _beats[k];
            if (b.Sequence != _sequence || b.Time < endTime - _integrationSeconds) break;
            list.Add(b);
        }
        list.Reverse();
        return list;
    }

    /// <summary>
    /// Least squares fit of t = a + period·n + offset·[n is odd]. The slope is the mean beat
    /// period (→ rate), the tock offset is the beat error. Beats timed far off the first fit
    /// (noise, a misread sound) are dropped and the fit repeated.
    /// </summary>
    private static bool TryFit(List<BeatEvent> beats, out double period, out double tockOffset) =>
        TryFit(beats, out period, out tockOffset, out _);

    /// <param name="scatter">Median distance of the beats from the first fit, in seconds.</param>
    private static bool TryFit(List<BeatEvent> beats, out double period, out double tockOffset, out double scatter)
    {
        scatter = double.NaN;
        if (!Solve(beats, out double a, out period, out tockOffset)) return false;

        double n0 = beats[0].Index, t0 = beats[0].Time, p = period, o = tockOffset;
        double Residual(BeatEvent b) => Math.Abs(b.Time - t0 - (a + p * (b.Index - n0) + (b.IsTock ? o : 0)));
        scatter = Median(beats.Select(Residual).ToList());
        double limit = Math.Max(5 * scatter, 0.0002);
        var inliers = beats.Where(b => Residual(b) <= limit).ToList();
        if (inliers.Count == beats.Count) return true;
        return Solve(inliers, out _, out period, out tockOffset);
    }

    /// <summary>
    /// Expected time of beat <paramref name="index"/> from the fit of the current window, and the
    /// typical scatter (median distance) of the window's beats around that fit.
    /// </summary>
    /// <param name="minBeats">Fewest beats in the last few seconds to predict from.</param>
    /// <param name="minSpan">Shortest time those beats must span, in seconds.</param>
    private bool TryPredict(long index, out double predicted, out double scatter, int minBeats = 12, double minSpan = PredictSeconds * 0.8)
    {
        predicted = scatter = 0;
        // Only the last few seconds, and only once there are enough of them: an early fit from a
        // handful of beats extrapolates badly, and old beats lag behind a rate that is changing.
        var window = WindowBeats(_lastTime).Where(b => b.Time >= _lastTime - PredictSeconds).ToList();
        if (window.Count < minBeats || window[^1].Time - window[0].Time < minSpan
            || !Solve(window, out double a, out double p, out double o)) return false;

        double n0 = window[0].Index, t0 = window[0].Time;
        double Fit(long n, bool tock) => t0 + a + p * (n - n0) + (tock ? o : 0);
        var residuals = window.Select(b => Math.Abs(b.Time - Fit(b.Index, b.IsTock))).ToList();
        scatter = Median(residuals);

        // Refit without stray beats so they do not pull the prediction.
        double limit = Math.Max(5 * scatter, 0.0002);
        var inliers = window.Where((_, i) => residuals[i] <= limit).ToList();
        // (Into temporaries: a failed solve zeroes its outputs, which would predict every beat at the window start.)
        if (inliers.Count >= 8 && inliers.Count < window.Count && Solve(inliers, out double a2, out double p2, out double o2))
        {
            (a, p, o) = (a2, p2, o2);
            n0 = inliers[0].Index;
            t0 = inliers[0].Time;
        }
        predicted = Fit(index, index % 2 == 1);
        return true;
    }

    private static bool Solve(List<BeatEvent> beats, out double intercept, out double period, out double tockOffset)
    {
        intercept = period = tockOffset = 0;
        int ticks = beats.Count(b => !b.IsTock), tocks = beats.Count - ticks;
        if (ticks < 2 || tocks < 2) return false;

        double n0 = beats[0].Index, t0 = beats[0].Time;
        // Normal equations for columns [1, n, odd].
        double s1 = 0, sn = 0, so = 0, snn = 0, sno = 0, soo = 0, st = 0, snt = 0, sot = 0;
        foreach (var b in beats)
        {
            double n = b.Index - n0, o = b.IsTock ? 1 : 0, t = b.Time - t0;
            s1 += 1; sn += n; so += o; snn += n * n; sno += n * o; soo += o * o;
            st += t; snt += n * t; sot += o * t;
        }
        double[,] m = { { s1, sn, so }, { sn, snn, sno }, { so, sno, soo } };
        double[] rhs = { st, snt, sot };
        double det = Det3(m);
        if (Math.Abs(det) < 1e-12) return false;

        intercept = Det3(Replace(m, 0, rhs)) / det;
        period = Det3(Replace(m, 1, rhs)) / det;
        tockOffset = Det3(Replace(m, 2, rhs)) / det;
        return period > 0;
    }

    private static double Det3(double[,] m) =>
        m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1])
        - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
        + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);

    private static double[,] Replace(double[,] m, int col, double[] v)
    {
        var r = (double[,])m.Clone();
        for (int k = 0; k < 3; k++) r[k, col] = v[k];
        return r;
    }

    private static double Median(List<double> values)
    {
        var s = values.Order().ToList();
        int c = s.Count;
        return c % 2 == 1 ? s[c / 2] : (s[c / 2 - 1] + s[c / 2]) / 2;
    }
}
