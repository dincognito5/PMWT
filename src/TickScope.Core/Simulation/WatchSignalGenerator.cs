using TickScope.Core.Analysis;

namespace TickScope.Core.Simulation;

public sealed class SimulatedWatch
{
    public int Bph { get; set; } = 28800;
    public double RateSecPerDay { get; set; } = 5;
    public double BeatErrorMs { get; set; } = 0.4;
    public double Amplitude { get; set; } = 275;
    public double LiftAngle { get; set; } = 52;
    /// <summary>RMS of the background noise relative to the loudest beat sound (≈0.5).</summary>
    public double Noise { get; set; } = 0.01;
    /// <summary>Random variation of each beat's timing, in ms.</summary>
    public double JitterMs { get; set; } = 0.02;

    /// <summary>
    /// For a tuning fork (<see cref="Bph"/> of 720,000 or more): level of each harmonic of its hum, fundamental
    /// first. Through a stand microphone the fundamental is often not the loudest.
    /// </summary>
    public double[] ForkHarmonics { get; set; } = [0.08, 0.25, 0.12, 0.06];
}

/// <summary>
/// Synthesises the sound of a mechanical watch: each beat is three short ringing pulses
/// (unlocking, impulse, drop) where the drop follows the first sound by the lift time
/// that corresponds to the configured amplitude. A tuning fork is a steady hum.
/// </summary>
public sealed class WatchSignalGenerator
{
    private readonly int _sampleRate;
    private readonly SimulatedWatch _watch;
    private readonly Random _random;
    private readonly List<Pulse> _active = [];
    private long _n;
    private long _beat;
    private double _nextBeatTime = 0.05;

    private sealed record Pulse(double Start, double Gain, double Freq, double Phase, double Tau);

    public WatchSignalGenerator(int sampleRate, SimulatedWatch watch, int seed = 1)
    {
        _sampleRate = sampleRate;
        _watch = watch;
        _random = new Random(seed);
    }

    public void Generate(Span<float> buffer)
    {
        for (int k = 0; k < buffer.Length; k++)
        {
            double t = (double)_n++ / _sampleRate;
            double s = 0;
            if (WatchMath.IsTuningFork(_watch.Bph)) s = ForkSample(t);
            else while (_nextBeatTime <= t + 0.001) ScheduleBeat();

            for (int p = _active.Count - 1; p >= 0; p--)
            {
                var pulse = _active[p];
                double dt = t - pulse.Start;
                if (dt < 0) continue;
                if (dt > pulse.Tau * 12) { _active.RemoveAt(p); continue; }
                s += pulse.Gain * Math.Exp(-dt / pulse.Tau) * Math.Sin(2 * Math.PI * pulse.Freq * dt + pulse.Phase);
            }
            s += _watch.Noise * Gaussian() + 0.02 * Math.Sin(2 * Math.PI * 50 * t);
            buffer[k] = (float)Math.Clamp(s, -1, 1);
        }
    }

    /// <summary>A tuning fork's steady hum at its frequency (adjusted for the rate) and harmonics.</summary>
    private double ForkSample(double t)
    {
        double hz = WatchMath.ForkHz(_watch.Bph) * (1 + _watch.RateSecPerDay / WatchMath.SecondsPerDay);
        double s = 0;
        for (int h = 0; h < _watch.ForkHarmonics.Length; h++)
            s += _watch.ForkHarmonics[h] * Math.Sin(2 * Math.PI * (h + 1) * hz * t + 0.7 * h);
        return s;
    }

    private void ScheduleBeat()
    {
        double period = WatchMath.BeatPeriod(_watch.Bph) / (1 + _watch.RateSecPerDay / WatchMath.SecondsPerDay);
        bool tock = _beat % 2 == 1;
        double t0 = _nextBeatTime + (tock ? _watch.BeatErrorMs / 1000 : 0) + _watch.JitterMs / 1000 * Gaussian();

        double oscillation = 2 * period;
        double lift = oscillation / Math.PI * Math.Asin(Math.Min(1, _watch.LiftAngle / (2 * _watch.Amplitude)));
        double gain = tock ? 0.45 : 0.5;

        AddPulse(t0, gain * 0.55);
        AddPulse(t0 + 0.0012, gain * 0.35);
        AddPulse(t0 + lift, gain);

        _beat++;
        _nextBeatTime += period;
    }

    private void AddPulse(double start, double gain) =>
        _active.Add(new Pulse(start, gain, 3500 + 4000 * _random.NextDouble(), _random.NextDouble() * Math.PI * 2, 0.00025));

    private double Gaussian()
    {
        double u1 = 1 - _random.NextDouble(), u2 = _random.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }
}
