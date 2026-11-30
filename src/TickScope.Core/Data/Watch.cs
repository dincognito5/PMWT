using TickScope.Core.Reports;

namespace TickScope.Core.Data;

/// <summary>One of the user's own watches, with the timing parameters to measure it with.</summary>
public sealed class Watch
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Brand { get; set; } = "";
    public string Model { get; set; } = "";
    public string Reference { get; set; } = "";
    public string SerialNumber { get; set; } = "";
    public string Owner { get; set; } = "";
    /// <summary>Movement from the movement database, if chosen from it.</summary>
    public long? MovementId { get; set; }
    /// <summary>Movement name as shown in reports (kept even if the movement entry is deleted).</summary>
    public string MovementName { get; set; } = "";
    /// <summary>Beat rate, or null to auto-detect it when measuring.</summary>
    public int? Bph { get; set; } = 28800;
    public double LiftAngle { get; set; } = 52;
    public string Notes { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.Now;

    /// <summary>Microphone the input gain below was set for (Windows device id), if remembered.</summary>
    public string? InputDeviceId { get; set; }
    /// <summary>Windows input level in dB that suits this watch on <see cref="InputDeviceId"/>.</summary>
    public double? InputGainDb { get; set; }
    /// <summary>Trigger level (fraction of beat loudness) that suits this watch.</summary>
    public double? TriggerLevel { get; set; }
    /// <summary>Co-axial escapement: only the rate can be measured from its sound.</summary>
    public bool CoAxial { get; set; }

    public override string ToString() => Name;

    public Watch Clone() => (Watch)MemberwiseClone();
}

/// <summary>A measurement of a watch on one occasion, usually in several positions.</summary>
public sealed class MeasurementSession
{
    public long Id { get; set; }
    public long WatchId { get; set; }
    public DateTime Date { get; set; } = DateTime.Now;
    public int Bph { get; set; }
    public double LiftAngle { get; set; }
    public string Notes { get; set; } = "";
    public List<PositionResult> Positions { get; set; } = [];

    public ReportSummary? Summary => ReportSummary.From(Positions);
}
