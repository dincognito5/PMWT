using System.Runtime.Versioning;
using NAudio.CoreAudioApi;

namespace TickScope.Desktop.Audio;

/// <summary>
/// The Windows input level of a recording device (the same setting as the Recording slider in
/// Windows Sound settings).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WasapiInputGain : IInputGain
{
    private static readonly Dictionary<string, float> Originals = [];
    private static readonly Lock OriginalsLock = new();

    private readonly MMDevice _device;
    private readonly AudioEndpointVolume _volume;

    private WasapiInputGain(MMDevice device)
    {
        _device = device;
        _volume = device.AudioEndpointVolume;
        DeviceId = device.ID;
    }

    public string DeviceId { get; }
    public double MinDb => _volume.VolumeRange.MinDecibels;
    public double MaxDb => _volume.VolumeRange.MaxDecibels;
    public double StepDb => _volume.VolumeRange.IncrementDecibels;

    public double GainDb
    {
        get => _volume.MasterVolumeLevel;
        set
        {
            lock (OriginalsLock) Originals.TryAdd(DeviceId, _volume.MasterVolumeLevel);
            _volume.MasterVolumeLevel = (float)Math.Clamp(value, MinDb, MaxDb);
        }
    }

    public static WasapiInputGain? Open(string deviceId)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var device = enumerator.GetDevice(deviceId);
            var gain = new WasapiInputGain(device);
            return gain.MaxDb > gain.MinDb ? gain : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static void RestoreAll()
    {
        lock (OriginalsLock)
        {
            foreach (var (id, level) in Originals)
            {
                try
                {
                    using var enumerator = new MMDeviceEnumerator();
                    enumerator.GetDevice(id).AudioEndpointVolume.MasterVolumeLevel = level;
                }
                catch (Exception) { /* device unplugged: nothing to restore */ }
            }
            Originals.Clear();
        }
    }

    public void Dispose() => _device.Dispose();
}
