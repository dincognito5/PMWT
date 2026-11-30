namespace TickScope.Core.Audio;

/// <summary>A mono audio stream (microphone or simulator).</summary>
public interface IAudioSource : IDisposable
{
    string Name { get; }
    int SampleRate { get; }

    /// <summary>Raised on a background thread with mono samples in the range -1..1.</summary>
    event Action<float[], int>? SamplesAvailable;

    /// <summary>Raised if the stream stops unexpectedly (device unplugged etc.).</summary>
    event Action<Exception?>? Stopped;

    void Start();
    void Stop();
}
