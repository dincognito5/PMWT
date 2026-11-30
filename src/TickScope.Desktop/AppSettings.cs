using System.IO;
using System.Text.Json;

namespace TickScope.Desktop;

/// <summary>A microphone's clock calibration (see <see cref="Core.Audio.ClockCalibrator"/>).</summary>
public sealed class MicrophoneClock
{
    public string DeviceName { get; set; } = "";
    public double Ppm { get; set; }
    public double UncertaintyPpm { get; set; }
    public double Minutes { get; set; }
    public DateTime MeasuredUtc { get; set; }
}

/// <summary>Last-used choices, remembered between runs.</summary>
public sealed class AppSettings
{
    public string? DeviceId { get; set; }
    public long? MovementId { get; set; }
    public long? WatchId { get; set; }
    public string Bph { get; set; } = "Auto-detect";
    public double LiftAngle { get; set; } = 52;
    public double IntegrationSeconds { get; set; } = 10;
    public double Threshold { get; set; } = 0.2;
    public bool CoAxial { get; set; }

    /// <summary>Measured sample-clock error of each microphone, by device id.</summary>
    public Dictionary<string, MicrophoneClock> ClockCalibrations { get; set; } = [];

    private static string FilePath => Path.Combine(Core.Data.TickScopeDatabase.DataFolder, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new()
                : new();
        }
        catch (Exception)
        {
            return new();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (IOException) { }
    }
}
