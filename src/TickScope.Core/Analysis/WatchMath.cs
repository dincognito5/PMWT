using System.Globalization;
using System.Text.RegularExpressions;

namespace TickScope.Core.Analysis;

public static class WatchMath
{
    /// <summary>Beat rates (beats per hour) in common use, slowest first.</summary>
    public static readonly int[] StandardBph = [12000, 14400, 18000, 19800, 21600, 25200, 28800, 36000, 43200];

    public const double SecondsPerDay = 86400.0;

    /// <summary>Time between two consecutive beats (tick to tock), in seconds.</summary>
    public static double BeatPeriod(int bph) => 3600.0 / bph;

    /// <summary>Full oscillation period of the balance (two beats), in seconds.</summary>
    public static double OscillationPeriod(int bph) => 7200.0 / bph;

    /// <summary>
    /// Balance amplitude from the lift time (first sound to third sound of one beat).
    /// The balance moves as θ(t) = A·sin(2πt/T); it covers the lift angle LA around the
    /// dead point in time Δt, so sin(πΔt/T) = LA / (2A).
    /// </summary>
    public static double AmplitudeFromLiftTime(double liftTimeSeconds, double liftAngleDeg, int bph)
    {
        double s = Math.Sin(Math.PI * liftTimeSeconds / OscillationPeriod(bph));
        return s <= 0 ? double.NaN : liftAngleDeg / (2 * s);
    }

    /// <summary>Inverse of <see cref="AmplitudeFromLiftTime"/>.</summary>
    public static double LiftTimeFromAmplitude(double amplitudeDeg, double liftAngleDeg, int bph)
    {
        double ratio = Math.Min(1.0, liftAngleDeg / (2 * amplitudeDeg));
        return OscillationPeriod(bph) / Math.PI * Math.Asin(ratio);
    }

    /// <summary>Daily rate in seconds/day from the measured beat period (positive = watch gains).</summary>
    public static double RateFromPeriod(double measuredBeatPeriod, int bph) =>
        (BeatPeriod(bph) / measuredBeatPeriod - 1.0) * SecondsPerDay;

    /// <summary>Closest standard beat rate to a measured beat period, or null if none is within 5 %.</summary>
    public static int? NearestStandardBph(double beatPeriodSeconds)
    {
        double bph = 3600.0 / beatPeriodSeconds;
        int best = StandardBph.MinBy(b => Math.Abs(b - bph));
        return Math.Abs(best - bph) / best < 0.05 ? best : null;
    }

    // ---------------------------------------------------------------- tuning forks

    /// <summary>
    /// Tuning-fork frequencies in use: 300 Hz (ESA 9162 "Mosaba", Omega f300, Longines Ultronic), 360 Hz (Bulova
    /// Accutron 214 and 218), 480 Hz (some later, smaller calibers).
    /// </summary>
    public static readonly int[] TuningForkHz = [300, 360, 480];

    /// <summary>
    /// Tuning-fork watches are stored as beat rates like any other, at two beats per vibration (360 Hz =
    /// 2,592,000 bph), so movements, watches and history need nothing extra. Anything from 100 Hz up is a
    /// fork: the fastest balance watches beat at 50 Hz (360,000 bph).
    /// </summary>
    public const int MinTuningForkBph = 720_000;
    private const double MinForkHz = 100, MaxForkHz = 1000;

    public static bool IsTuningFork(int? bph) => bph >= MinTuningForkBph;
    public static double ForkHz(int bph) => bph / 7200.0;
    public static int ForkBph(double hz) => (int)Math.Round(hz * 7200);

    /// <summary>A beat rate as shown to the user: "28800", or "360 Hz tuning fork".</summary>
    public static string FormatBeatRate(int bph) =>
        IsTuningFork(bph) ? $"{ForkHz(bph).ToString("0.##", CultureInfo.CurrentCulture)} Hz tuning fork" : bph.ToString(CultureInfo.CurrentCulture);

    /// <summary>A balance beat rate (3,600–72,000 bph) or a tuning fork (100–1,000 Hz, stored as bph).</summary>
    public static bool IsValidBeatRate(int bph) =>
        bph is >= 3600 and <= 72000 || (IsTuningFork(bph) && ForkHz(bph) is >= MinForkHz and <= MaxForkHz);

    /// <summary>
    /// Reads a beat rate typed or chosen by the user: beats per hour ("28800"), or a fork frequency in Hz
    /// ("360 Hz", "360 Hz tuning fork").
    /// </summary>
    public static bool TryParseBeatRate(string text, out int bph)
    {
        bph = 0;
        var hz = Regex.Match(text, @"^\s*([0-9]+(?:[.,][0-9]+)?)\s*hz\b", RegexOptions.IgnoreCase);
        if (hz.Success)
        {
            if (!double.TryParse(hz.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double f)
                || f is < MinForkHz or > MaxForkHz) return false;
            bph = ForkBph(f);
            return true;
        }
        return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out bph) && IsValidBeatRate(bph) && !IsTuningFork(bph);
    }
}
