using TickScope.Core.Audio;

namespace TickScope.Desktop.Audio;

/// <summary>The computer's recording devices, through the operating system's own audio interface.</summary>
public static class AudioDevices
{
    /// <summary>Active recording devices: a name to show and an id to open them by.</summary>
    public static List<(string Name, string Id)> List()
    {
        if (OperatingSystem.IsWindows()) return WasapiAudioSource.ListDevices();
        if (OperatingSystem.IsLinux()) return PulseAudio.ListDevices();
        throw new PlatformNotSupportedException("Microphone input is not available on this system yet.");
    }

    /// <summary>Opens a recording device (not started yet).</summary>
    public static IAudioSource Open(string id)
    {
        if (OperatingSystem.IsWindows()) return WasapiAudioSource.Open(id);
        if (OperatingSystem.IsLinux()) return PulseAudioSource.Open(id);
        throw new PlatformNotSupportedException("Microphone input is not available on this system yet.");
    }
}

/// <summary>
/// A recording device's input level in the system's sound settings. It is a system-wide setting, so the level each
/// device had before PMWT first changed it is remembered and put back by <see cref="InputGain.RestoreAll"/> on exit.
/// </summary>
public interface IInputGain : IDisposable
{
    string DeviceId { get; }
    double MinDb { get; }
    double MaxDb { get; }
    double StepDb { get; }

    /// <summary>Current input level in dB (as the system reports it).</summary>
    double GainDb { get; set; }
}

public static class InputGain
{
    /// <summary>Opens the device's level control, or null if it has none (or the device is gone).</summary>
    public static IInputGain? Open(string deviceId) =>
        OperatingSystem.IsWindows() ? WasapiInputGain.Open(deviceId)
        : OperatingSystem.IsLinux() ? PulseInputGain.Open(deviceId)
        : null;

    /// <summary>Puts every device PMWT changed back to the level it had before.</summary>
    public static void RestoreAll()
    {
        if (OperatingSystem.IsWindows()) WasapiInputGain.RestoreAll();
        if (OperatingSystem.IsLinux()) PulseInputGain.RestoreAll();
    }
}
