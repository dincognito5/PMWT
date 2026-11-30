using System.Text;
using TickScope.Core.Analysis;
using TickScope.Core.Audio;

namespace TickScope.Tests;

/// <summary>Regression tests on microphone recordings of real watches.</summary>
public class RecordedWatchTests
{
    // Sellita SW200-1 (Studio Underd0g 02Series), 30 s each via a USB stand microphone.
    // The unlocking sound starts softly several ms before the first sharp click and is easily
    // lost in noise; in take 2 the ticks show little more than a click before the drop. Per-beat
    // detection gave impossible amplitudes (400–450°), tick/tock disagreeing by over 100° and a
    // bogus 1.7 ms beat error. Expected values come from cross-checks (tick and tock agreeing,
    // rate from drop-burst timing) rather than a reference timegrapher.
    [RecordingTheory]
    [InlineData("sw200-1-dial-up.wav", -1.0, 0.5, 0.05, 0.4, 295, 330)]
    [InlineData("sw200-1-take2.wav", -3.5, -1.5, 0.0, 0.35, 270, 300)]
    // Dial up / dial down from a positional test; the live app showed DU +1.6 s/d 298°, DD +3.7 s/d 284°.
    // (Version 1.1 gave DD a beat error of about 0.5 ms from a timing reference fixed before the
    // averaged sound had settled; with a settled reference it is consistently 0.0–0.3 ms.)
    [InlineData("sw200-1-du.wav", 0.8, 2.2, 0.05, 0.45, 283, 310)]
    [InlineData("sw200-1-dd.wav", 3.0, 4.4, 0.0, 0.35, 275, 295)]
    public void Sw200(string file, double rateMin, double rateMax, double beMin, double beMax, double ampMin, double ampMax)
    {
        var (samples, rate) = ReadWav(Recordings.PathOf(file));
        foreach (int? bph in new int?[] { 28800, null })
        {
            var analyzer = new BeatAnalyzer(rate, new AnalyzerSettings { Bph = bph, LiftAngle = 51, Threshold = 0.3, IntegrationSeconds = 20 });
            analyzer.Process(samples);

            var r = analyzer.GetResult();
            Assert.NotNull(r);
            Assert.Equal(28800, r.Bph);
            Assert.InRange(r.RateSecPerDay, rateMin, rateMax);
            Assert.InRange(r.BeatErrorMs, beMin, beMax);
            Assert.InRange(r.Amplitude, ampMin, ampMax);
            // Tick and tock should agree; on real recordings they differ by up to ~15–20°.
            Assert.InRange(Math.Abs(r.AmplitudeTick - r.AmplitudeTock), 0, 20);
        }
    }

    /// <summary>
    /// Same watch, live in the app, where about 18 ms of microphone samples were lost ~13 s in
    /// (the capture buffer overran). Every later beat appeared 18 ms early, and the rate shot to
    /// ~+58 s/d for the length of the averaging window. Timing must restart cleanly at the gap.
    /// </summary>
    [RecordingFact]
    public void Sw200_with_audio_dropout()
    {
        var (samples, rate) = ReadWav(Recordings.PathOf("sw200-1-dropout.wav"));
        var analyzer = new BeatAnalyzer(rate, new AnalyzerSettings { Bph = 28800, LiftAngle = 51, Threshold = 0.31, IntegrationSeconds = 20 });
        analyzer.Process(samples);

        Assert.Equal(1, analyzer.TimingBreaks);
        var r = analyzer.GetResult();
        Assert.NotNull(r);
        Assert.InRange(r.RateSecPerDay, -2.0, 3.0);
        Assert.InRange(r.BeatErrorMs, 0.0, 0.8);
        Assert.InRange(r.Amplitude, 280, 305);
    }

    // Ball Trainmaster with an ETA 6498-1 (18,000 bph, lift angle 44°), 30 s each: dial up, dial down,
    // crown right. A slow, loud movement whose first sound rises gradually. Version 1.1.0 rejected
    // almost every beat on the crown-right take with the beat rate fixed (a stale prediction in the
    // dropout guard), fixed the timing reference too early (tick/tock trace offset that did not match
    // the beat error) and gave amplitudes and beat errors that depended on where the replay started.
    public static readonly TheoryData<string, int?> Eta6498Takes = new()
    {
        { "eta6498-du.wav", 18000 }, { "eta6498-du.wav", null },
        { "eta6498-dd.wav", 18000 }, { "eta6498-dd.wav", null },
        { "eta6498-cr.wav", 18000 }, { "eta6498-cr.wav", null },
    };

    [RecordingTheory]
    [MemberData(nameof(Eta6498Takes))]
    public void Eta6498_keeps_tracking(string file, int? bph)
    {
        var (samples, rate) = ReadWav(Recordings.PathOf(file));
        var analyzer = Analyze(file, samples, rate, bph, start: 0);
        var beats = analyzer.GetBeatsSince(0);
        // 30 s at 5 beats/s is 150 beats; allow for the first seconds while the beat sounds are learned
        // (longer with auto-detect, which first has to find the beat rate).
        int minimum = bph == null ? 80 : 100;
        Assert.True(beats.Count >= minimum, $"only {beats.Count} beats accepted");
        Assert.True(analyzer.TimingBreaks <= 1, $"{analyzer.TimingBreaks} timing restarts");
        Assert.NotNull(analyzer.GetResult());
    }

    [RecordingTheory]
    [MemberData(nameof(Eta6498Takes))]
    public void Eta6498_trace_agrees_with_beat_error(string file, int? bph)
    {
        var (samples, rate) = ReadWav(Recordings.PathOf(file));
        var analyzer = Analyze(file, samples, rate, bph, start: 0);
        var r = analyzer.GetResult()!;
        var beats = analyzer.GetBeatsSince(0).Where(b => b.Sequence == analyzer.Sequence).ToList();

        // Offset of each tock from the midpoint of the ticks either side of it, as drawn on the trace.
        var offsets = new List<double>();
        for (int k = 1; k + 1 < beats.Count; k++)
        {
            if (!beats[k].IsTock || beats[k - 1].IsTock || beats[k + 1].IsTock) continue;
            if (beats[k + 1].Index - beats[k - 1].Index != 2) continue;
            offsets.Add(beats[k].DeviationMs - (beats[k - 1].DeviationMs + beats[k + 1].DeviationMs) / 2);
        }
        double traceOffset = Math.Abs(offsets.Order().ElementAt(offsets.Count / 2));
        Assert.InRange(traceOffset, r.BeatErrorMs - 0.25, r.BeatErrorMs + 0.25);
    }

    [RecordingTheory]
    [InlineData("eta6498-du.wav")]
    [InlineData("eta6498-dd.wav")]
    [InlineData("eta6498-cr.wav")]
    [InlineData("sw200-1-du.wav")]
    [InlineData("sw200-1-dd.wav")]
    public void Results_do_not_depend_on_where_measuring_starts(string file)
    {
        var (samples, rate) = ReadWav(Recordings.PathOf(file));
        var results = new[] { 0, 3, 6 }
            .Select(start => Analyze(file, samples, rate, null, start).GetResult())
            .ToList();
        Assert.All(results, Assert.NotNull);
        double Spread(Func<TickScope.Core.Analysis.MeasurementResult, double> f) => results.Max(r => f(r!)) - results.Min(r => f(r!));
        Assert.True(Spread(r => r.RateSecPerDay) <= 1.0, $"rate spread {Spread(r => r.RateSecPerDay):F2} s/d");
        // Beat error on a noisy position (the 6498 crown right) varies by about ±0.15 ms.
        Assert.True(Spread(r => r.BeatErrorMs) <= 0.35, $"beat error spread {Spread(r => r.BeatErrorMs):F2} ms");
        Assert.True(Spread(r => r.Amplitude) <= 25, $"amplitude spread {Spread(r => r.Amplitude):F0}°");
    }

    // Vintage Seiko 5126 (19,800 bph) in poor condition, crown right, two 30 s takes. Its ticks and
    // tocks alternate at about 168/196 ms, and the first take has a stretch of hesitating beats.
    // Version 1.2.0 showed rates such as +617 and −454 s/d computed from those erratic beats.
    [RecordingTheory]
    [InlineData("seiko5126-cr1.wav", 19800)]
    [InlineData("seiko5126-cr1.wav", null)]
    [InlineData("seiko5126-cr2.wav", 19800)]
    [InlineData("seiko5126-cr2.wav", null)]
    public void Erratic_watch_never_shows_wild_figures(string file, int? bph)
    {
        var (samples, rate) = ReadWav(Recordings.PathOf(file));
        var analyzer = new BeatAnalyzer(rate, new AnalyzerSettings { Bph = bph, LiftAngle = 54, Threshold = 0.3, IntegrationSeconds = 20 });
        bool sawIrregular = false;
        for (int i = 0; i < samples.Length; i += rate)
        {
            analyzer.Process(samples.AsSpan(i, Math.Min(rate, samples.Length - i)));
            if (analyzer.GetResult() is { } r)
                Assert.InRange(r.RateSecPerDay, -100, 100);
            sawIrregular |= analyzer.Irregular;
        }
        if (file == "seiko5126-cr1.wav" && bph != null) Assert.True(sawIrregular, "the hesitating stretch was not recognised");
    }

    // Omega 9900 (co-axial), dial up and dial down. Measured as a lever escapement, beat error came out
    // at about 2 ms (not real: the drop is a different event each way) with timing restarts. In
    // co-axial mode only the rate is measured, and it is steady.
    [RecordingTheory]
    [InlineData("omega9900-du.wav", -11.5, -8.5, 1.0)]
    [InlineData("omega9900-dd.wav", -7.0, -4.0, 1.0)]
    // Crown down, left and right, recorded later: about −25 to −30 s/d. An independent check (the sound envelope
    // correlated with itself 10 and 20 s later, no beat detection) gave the same, so this is the watch, not the analysis.
    [InlineData("omega9900-cd.wav", -28.0, -23.0, 1.0)]
    [InlineData("omega9900-cl.wav", -32.5, -28.0, 1.0)]
    // (Crown right has a poor signal, about 2.4×, so where measuring starts matters more.)
    [InlineData("omega9900-cr.wav", -28.0, -22.0, 3.0)]
    public void CoAxial_mode_measures_rate_only(string file, double rateMin, double rateMax, double maxSpread)
    {
        var (samples, rate) = ReadWav(Recordings.PathOf(file));
        foreach (int? bph in new int?[] { 28800, null })
        {
            var rates = new List<double>();
            foreach (int start in new[] { 0, 3, 6 })
            {
                var analyzer = new BeatAnalyzer(rate, new AnalyzerSettings { Bph = bph, LiftAngle = 38, Threshold = 0.3, IntegrationSeconds = 20, CoAxial = true });
                analyzer.Process(samples.AsSpan(start * rate));
                var r = analyzer.GetResult();
                Assert.NotNull(r);
                Assert.True(r.CoAxial);
                Assert.True(double.IsNaN(r.Amplitude));
                Assert.Equal(0, analyzer.TimingBreaks);
                rates.Add(r.RateSecPerDay);
            }
            Assert.All(rates, x => Assert.InRange(x, rateMin, rateMax));
            Assert.True(rates.Max() - rates.Min() <= maxSpread, $"rate spread {rates.Max() - rates.Min():F2} s/d");
        }
    }

    // Miyota 8215 (21,600 bph), dial up and dial down. Its beats stood only about 2× above a steady background
    // (the other recordings here: 10–80×), so the trigger caught only some of them: version 1.3 accepted 105 and
    // 54 of about 180 beats, with a scattered trace and, dial down, figures that came and went. Missed beats are
    // now looked for by their shape where they are due. About 22 s into the dial-down take the beats all but
    // vanish into the background; from there nothing wild may be shown (1.3 let off-beat noise in, drifting).
    [RecordingTheory]
    [InlineData("miyota8215-du.wav", 125, -9.0, 6.0)]
    [InlineData("miyota8215-dd.wav", 80, -4.0, 10.0)]
    public void Weak_beats_are_found_by_their_shape(string file, int minBeats, double rateMin, double rateMax)
    {
        var (samples, rate) = ReadWav(Recordings.PathOf(file));
        var analyzer = new BeatAnalyzer(rate, new AnalyzerSettings { Bph = 21600, LiftAngle = 52, Threshold = 0.3, IntegrationSeconds = 20 });
        for (int i = 0; i < samples.Length; i += rate)
        {
            analyzer.Process(samples.AsSpan(i, Math.Min(rate, samples.Length - i)));
            if (i >= 10 * rate && analyzer.GetResult() is { } r) Assert.InRange(r.RateSecPerDay, rateMin, rateMax);
        }
        int beats = analyzer.GetBeatsSince(0).Count;
        Assert.True(beats >= minBeats, $"only {beats} beats accepted");
        Assert.True(analyzer.RecoveredBeats >= 20, $"only {analyzer.RecoveredBeats} beats found by their shape");
    }

    // Seiko 7005 (21,600 bph, Seiko Diametic), crown right, 30 s after demagnetising. Each beat has a faint first sound
    // 15–27 ms before its loud one, barely above the background, and the trigger fired on either. Its snippet then started
    // up to 27 ms away from where its template's did, too far for the ±6 ms alignment: in 1.10.4, with the beat rate set,
    // every tock for 20 s was timed on its faint sound, a false beat error of 14.5 ms, then a timing restart and
    // "irregular". (Auto-detect happened to start on consistent triggers.) Such beats are now lined up by their loud
    // sound. Folding the envelope over the oscillation, with no beat detection, gives +18.6 s/d and the two loud sounds
    // exactly half a period apart.
    [RecordingTheory]
    [InlineData(21600)]
    [InlineData(null)]
    public void Beats_are_timed_on_the_same_sound_wherever_the_trigger_fired(int? bph)
    {
        var (samples, rate) = ReadWav(Recordings.PathOf("seiko7005-cr.wav"));
        var analyzer = new BeatAnalyzer(rate, new AnalyzerSettings { Bph = bph, LiftAngle = 53, Threshold = 0.3, IntegrationSeconds = 10 });
        int results = 0;
        for (int i = 0; i < samples.Length; i += rate)
        {
            analyzer.Process(samples.AsSpan(i, Math.Min(rate, samples.Length - i)));
            if (analyzer.GetResult() is not { } r) continue;
            results++;
            Assert.Equal(21600, r.Bph);
            Assert.InRange(r.BeatErrorMs, 0, 1.0);
            // The rate itself climbs from about −12 to +33 s/d over the take, with the beat rate set or not.
            Assert.InRange(r.RateSecPerDay, -15, 40);
        }
        Assert.True(results >= 12, $"only {results} results");
        Assert.Equal(0, analyzer.TimingBreaks);
    }

    // Helbros (unknown caliber, 21,600 bph) just after a service, 30 s. One or two more sounds follow every tock, 35–100 ms
    // later, about 8× the background, so the trigger caught three or four sounds per oscillation: intervals of 167, 50
    // and 116 ms, or 167, 50, 51 and 64. Auto-detect in 1.10.5 never found a beat rate (the two-beat spans disagreed).
    [RecordingFact]
    public void Beat_rate_is_detected_despite_extra_sounds_after_the_tock()
    {
        var (samples, rate) = ReadWav(Recordings.PathOf("helbros-21600.wav"));
        var analyzer = new BeatAnalyzer(rate, new AnalyzerSettings { Bph = null, LiftAngle = 52, Threshold = 0.3, IntegrationSeconds = 10 });
        analyzer.Process(samples.AsSpan(0, 5 * rate));
        Assert.Equal(21600, analyzer.Bph);
        analyzer.Process(samples.AsSpan(5 * rate));
        var r = analyzer.GetResult();
        Assert.NotNull(r);
        Assert.InRange(r.RateSecPerDay, 28, 40);
        Assert.InRange(r.BeatErrorMs, 0, 1.0);
    }

    // The same Helbros with the beat rate set. A weaker sound runs into each tock's loud one, 2–5 ms before it, without
    // falling below half between them, so the timing point (half-way up the rise) landed on the weaker sound. Where
    // that is depends on how the two blend in the average, which differed from Auto-detect's: 1.10.6 showed 2.0–2.7 ms
    // against 0.3. Measured from each beat's own loudest point, both give about 0.7 ms (folding: 0.77).
    [RecordingFact]
    public void Beat_error_with_the_beat_rate_set_matches_auto_detect()
    {
        var (samples, rate) = ReadWav(Recordings.PathOf("helbros-21600.wav"));
        double? auto = null;
        foreach (int? bph in new int?[] { null, 21600 })
        {
            var analyzer = new BeatAnalyzer(rate, new AnalyzerSettings { Bph = bph, LiftAngle = 52, Threshold = 0.3, IntegrationSeconds = 10 });
            analyzer.Process(samples);
            var r = analyzer.GetResult();
            Assert.NotNull(r);
            Assert.InRange(r.BeatErrorMs, 0, 1.0);
            if (auto is double a) Assert.InRange(Math.Abs(r.BeatErrorMs - a), 0, 0.5);
            auto = r.BeatErrorMs;
        }
    }

    // Poljot 3133 (21,600 bph chronograph), dial up, 30 s. Its tock is a cluster of sounds over about 20 ms; the tock
    // average fixed its timing reference about 5 s in, then settled with the loud sound's rise 1.5 ms earlier. Up to
    // 1.10.7 that restarted the timing (three times in 30 s): readings vanished for seconds and then jumped (+2 to
    // +18 s/d with the beat rate set). The earlier beats are now moved by the same 1.5 ms instead.
    [RecordingTheory]
    [InlineData(21600)]
    [InlineData(null)]
    public void Timing_reference_settling_does_not_restart_timing(int? bph)
    {
        var (samples, rate) = ReadWav(Recordings.PathOf("poljot3133-du.wav"));
        var analyzer = new BeatAnalyzer(rate, new AnalyzerSettings { Bph = bph, LiftAngle = 52, Threshold = 0.3, IntegrationSeconds = 10 });
        for (int i = 0; i < samples.Length; i += rate)
        {
            analyzer.Process(samples.AsSpan(i, Math.Min(rate, samples.Length - i)));
            if (i < 14 * rate) continue;
            var r = analyzer.GetResult();
            Assert.NotNull(r);
            Assert.InRange(r.RateSecPerDay, 1, 5);
            Assert.InRange(r.BeatErrorMs, 0, 1.0);
        }
        Assert.Equal(0, analyzer.TimingBreaks);
    }

    [RecordingTheory]
    [InlineData("miyota8215-du.wav", SignalRating.Poor)]
    [InlineData("sw200-1-du.wav", SignalRating.Good)]
    [InlineData("eta6498-cr.wav", SignalRating.Good)]
    [InlineData("omega9900-du.wav", SignalRating.Good)]
    public void Signal_quality_of_recordings(string file, SignalRating expected)
    {
        var (samples, rate) = ReadWav(Recordings.PathOf(file));
        var quality = new SignalQuality();
        quality.Process(samples, rate);
        Assert.Equal(expected, SignalQuality.Rate(quality.Read()));
    }

    // Bulova Accutron 214 (360 Hz tuning fork), all six positions, about 24 s each. Its 1st, 2nd and 7th harmonics
    // were all strong and agreed to 0.1–0.3 s/day; which one was loudest changed between positions and with where
    // measuring started, so 1.7.1, which used only the loudest, moved by that much. The rate is now their median.
    // (The positional spread, −6.7 to +2.6 s/day, is the watch: every strong harmonic shows it.)
    [RecordingTheory]
    [InlineData("accutron360-du.wav", -2.64)]
    [InlineData("accutron360-dd.wav", -3.27)]
    [InlineData("accutron360-cu.wav", -1.38)]
    [InlineData("accutron360-cd.wav", -2.78)]
    [InlineData("accutron360-cl.wav", 2.58)]
    [InlineData("accutron360-cr.wav", -6.71)]
    public void Accutron_rate_does_not_depend_on_the_harmonic_followed(string file, double expected)
    {
        var (samples, rate) = ReadWav(Recordings.PathOf(file));
        foreach (int start in new[] { 0, 3, 6 })
        {
            var analyzer = (TuningForkAnalyzer)WatchAnalyzer.Create(rate, new AnalyzerSettings { Bph = WatchMath.ForkBph(360), IntegrationSeconds = 20 });
            analyzer.Process(samples.AsSpan(start * rate));
            var r = analyzer.GetResult();
            Assert.NotNull(r);
            // Its harmonics themselves differ by up to 0.3 s/day, so the combined rate is good to about ±0.15.
            Assert.InRange(r.RateSecPerDay, expected - 0.15, expected + 0.15);
            Assert.True(analyzer.UsedHarmonics.Count >= 3, $"rate from harmonics {string.Join(",", analyzer.UsedHarmonics)}");
            Assert.Equal(0, analyzer.TimingBreaks);
        }
    }

    // A second Accutron (dial up, 22 s) whose hum wobbles: about ±0.13 ms on the fundamental, repeating every 0.3 and
    // 0.85–0.9 s, while the 7th and 8th harmonics wobble far less and show a steady −4.9 s/day. Version 1.7.3 rated it
    // from the loud but wobbly 1st and 2nd harmonics (one slipped a cycle) from 3 s on, swinging between +1.5 and −6.3.
    [RecordingFact]
    public void Wobbling_Accutron_gives_a_steady_rate()
    {
        var (samples, rate) = ReadWav(Recordings.PathOf("accutron-variable-du.wav"));
        var analyzer = WatchAnalyzer.Create(rate, new AnalyzerSettings { Bph = WatchMath.ForkBph(360), IntegrationSeconds = 20 });
        var rates = new List<double>();
        for (int i = 0; i < samples.Length; i += rate)
        {
            analyzer.Process(samples.AsSpan(i, Math.Min(rate, samples.Length - i)));
            if (analyzer.GetResult() is { } r) rates.Add(r.RateSecPerDay);
        }
        Assert.True(rates.Count >= 8, $"only {rates.Count} results");
        Assert.All(rates, x => Assert.InRange(x, -6.0, -3.0));
        Assert.All(rates.TakeLast(6), x => Assert.InRange(x, -5.2, -4.4));
    }

    private static BeatAnalyzer Analyze(string file, float[] samples, int rate, int? bph, int start)
    {
        double lift = file.StartsWith("eta6498") ? 44 : 51;
        var analyzer = new BeatAnalyzer(rate, new AnalyzerSettings { Bph = bph, LiftAngle = lift, Threshold = 0.3, IntegrationSeconds = 20 });
        analyzer.Process(samples.AsSpan(start * rate));
        return analyzer;
    }

    /// <summary>Reads a mono or multi-channel 16-bit PCM or 32-bit float WAV, returning channel 0.</summary>
    private static (float[] Samples, int Rate) ReadWav(string path)
    {
        var b = File.ReadAllBytes(path);
        int pos = 12, rate = 0, bits = 0, channels = 1;
        while (pos + 8 <= b.Length)
        {
            string id = Encoding.ASCII.GetString(b, pos, 4);
            int len = BitConverter.ToInt32(b, pos + 4);
            if (id == "fmt ")
            {
                channels = BitConverter.ToInt16(b, pos + 10);
                rate = BitConverter.ToInt32(b, pos + 12);
                bits = BitConverter.ToInt16(b, pos + 22);
            }
            else if (id == "data")
            {
                int frame = channels * bits / 8, n = len / frame;
                var s = new float[n];
                for (int i = 0; i < n; i++)
                {
                    int o = pos + 8 + i * frame;
                    s[i] = bits == 32 ? BitConverter.ToSingle(b, o) : BitConverter.ToInt16(b, o) / 32768f;
                }
                return (s, rate);
            }
            pos += 8 + len + (len & 1);
        }
        throw new InvalidDataException("WAV file has no data chunk.");
    }
}
