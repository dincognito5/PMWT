namespace TickScope.Core.Audio;

public enum AutoRangeOutcome
{
    /// <summary>The beat peaks are in the target band.</summary>
    Done,
    /// <summary>Gain changed; measure again.</summary>
    Adjusted,
    /// <summary>Too loud but the gain is already at its minimum.</summary>
    AtMinimum,
    /// <summary>Too quiet but the gain is already at its maximum.</summary>
    AtMaximum,
    /// <summary>No beats heard (nothing to set the gain from).</summary>
    NoSignal,
}

/// <summary>
/// One step of automatic input-gain setting: from the peak level of the beats heard at the current
/// gain, the gain that puts them at the target level. Repeated until <see cref="AutoRangeOutcome.Done"/>,
/// because a device's gain steps are not always exactly the decibels they claim.
/// </summary>
public static class AutoRange
{
    /// <summary>Target beat peak: −6 dBFS, half of full scale, leaving room for louder positions.</summary>
    public const double TargetDb = -6;
    /// <summary>Peaks between these are fine (no change needed).</summary>
    public const double LowDb = -10, HighDb = -3;
    /// <summary>Below this the input is effectively silent.</summary>
    public const double SilenceDb = -50;

    public static double ToDb(double peak) => 20 * Math.Log10(Math.Max(peak, 1e-6));

    /// <summary>Is a beat peak at this level in the good band?</summary>
    public static bool InBand(double peak) => ToDb(peak) is >= LowDb and <= HighDb;

    public static AutoRangeOutcome Step(double peak, double gainDb, double minDb, double maxDb, out double newGainDb)
    {
        newGainDb = gainDb;
        double level = ToDb(peak);
        if (level < SilenceDb) return AutoRangeOutcome.NoSignal;
        if (level is >= LowDb and <= HighDb) return AutoRangeOutcome.Done;

        double wanted = Math.Clamp(gainDb + (TargetDb - level), minDb, maxDb);
        if (Math.Abs(wanted - gainDb) < 0.05)
            return level > HighDb ? AutoRangeOutcome.AtMinimum : AutoRangeOutcome.AtMaximum;
        newGainDb = wanted;
        return AutoRangeOutcome.Adjusted;
    }
}
