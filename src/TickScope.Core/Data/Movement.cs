using TickScope.Core.Analysis;

namespace TickScope.Core.Data;

public sealed class Movement
{
    public long Id { get; set; }
    public string Manufacturer { get; set; } = "";
    public string Caliber { get; set; } = "";
    /// <summary>Beat rate, or null if not known (measure with auto-detect).</summary>
    public int? Bph { get; set; } = 28800;
    public double LiftAngle { get; set; } = 52;
    public int? Jewels { get; set; }
    public string Notes { get; set; } = "";
    /// <summary>Shipped with the app (still editable; "Restore defaults" brings it back).</summary>
    public bool BuiltIn { get; set; }

    /// <summary>Co-axial escapement: only the rate can be measured from its sound.</summary>
    public bool CoAxial { get; set; }

    public string DisplayName => $"{Manufacturer} {Caliber}".Trim();

    /// <summary>The beat rate as shown and typed in the movement list: "28800", "360 Hz tuning fork", or empty if unknown.</summary>
    public string BeatRate
    {
        get => Bph is int bph ? WatchMath.FormatBeatRate(bph) : "";
        set
        {
            if (string.IsNullOrWhiteSpace(value)) Bph = null;
            else if (WatchMath.TryParseBeatRate(value, out int bph)) Bph = bph;
            else throw new ArgumentException("Enter beats per hour (e.g. 28800), a tuning fork's frequency (e.g. 360 Hz), or leave it empty.");
        }
    }

    public override string ToString() =>
        Bph is int bph
            ? WatchMath.IsTuningFork(bph) ? $"{DisplayName}  ({WatchMath.FormatBeatRate(bph)})" : $"{DisplayName}  ({bph} bph, {LiftAngle:0.#}°)"
            : $"{DisplayName}  ({LiftAngle:0.#}°)";

    public Movement Clone() => (Movement)MemberwiseClone();
}
