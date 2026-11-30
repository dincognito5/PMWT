using NAudio.CoreAudioApi;
using NAudio.Wave;
using TickScope.Core.Audio;

namespace TickScope.Desktop.Audio;

// WasapiCapture is marked obsolete in NAudio 3 in favour of WasapiRecorder, but remains supported
// and gives the simple event-driven shared-mode capture this app needs.
#pragma warning disable CS0618

/// <summary>Captures a Windows recording device in shared mode and down-mixes it to mono floats.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class WasapiAudioSource : IAudioSource
{
    private readonly WasapiCapture _capture;
    private readonly WaveFormat _format;
    private float[] _mono = [];

    public WasapiAudioSource(MMDevice device)
    {
        Name = device.FriendlyName;
        // A generous buffer: latency does not matter here, lost samples do.
        _capture = new WasapiCapture(device, true, 200);
        _format = _capture.WaveFormat;
        _capture.DataAvailable += OnData;
        _capture.RecordingStopped += (_, e) => Stopped?.Invoke(e.Exception);
    }

    public string Name { get; }
    public int SampleRate => _format.SampleRate;

    public event Action<float[], int>? SamplesAvailable;
    public event Action<Exception?>? Stopped;

    public static List<(string Name, string Id)> ListDevices()
    {
        using var enumerator = new MMDeviceEnumerator();
        return enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)
            .Select(d => (d.FriendlyName, d.ID))
            .ToList();
    }

    public static WasapiAudioSource Open(string deviceId)
    {
        using var enumerator = new MMDeviceEnumerator();
        return new WasapiAudioSource(enumerator.GetDevice(deviceId));
    }

    public void Start() => _capture.StartRecording();

    public void Stop()
    {
        if (_capture.CaptureState != CaptureState.Stopped) _capture.StopRecording();
    }

    public void Dispose()
    {
        Stop();
        _capture.Dispose();
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        int channels = _format.Channels;
        int bytesPerSample = _format.BitsPerSample / 8;
        int frames = e.BytesRecorded / (bytesPerSample * channels);
        if (_mono.Length < frames) _mono = new float[frames];

        bool isFloat = _format.BitsPerSample == 32 &&
            (_format.Encoding == WaveFormatEncoding.IeeeFloat || _format.Encoding == WaveFormatEncoding.Extensible);
        var span = e.Buffer.AsSpan(0, e.BytesRecorded);

        for (int f = 0; f < frames; f++)
        {
            float sum = 0;
            for (int c = 0; c < channels; c++)
            {
                int o = (f * channels + c) * bytesPerSample;
                sum += bytesPerSample switch
                {
                    4 when isFloat => BitConverter.ToSingle(span.Slice(o, 4)),
                    4 => BitConverter.ToInt32(span.Slice(o, 4)) / 2147483648f,
                    3 => ((span[o] << 8 | span[o + 1] << 16 | span[o + 2] << 24) >> 8) / 8388608f,
                    2 => BitConverter.ToInt16(span.Slice(o, 2)) / 32768f,
                    _ => 0,
                };
            }
            _mono[f] = sum / channels;
        }
        SamplesAvailable?.Invoke(_mono, frames);
    }
}
