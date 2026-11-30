using System.Collections.Concurrent;

namespace TickScope.Desktop.Audio;

/// <summary>
/// Hands audio from the capture thread to a worker thread. The capture thread only copies the
/// samples, so a slow moment in the analysis (or the UI holding its lock) can never make Windows
/// drop microphone samples, which would shift every later beat and wreck the rate.
/// </summary>
public sealed class SampleQueue : IDisposable
{
    // About 10 s of 20 ms buffers; analysis is far faster than real time, so this is never reached in practice.
    private readonly BlockingCollection<float[]> _queue = new(boundedCapacity: 500);
    private readonly Thread _worker;

    public SampleQueue(Action<float[]> consumer)
    {
        _worker = new Thread(() =>
        {
            foreach (var buffer in _queue.GetConsumingEnumerable()) consumer(buffer);
        })
        {
            IsBackground = true,
            Name = "PMWT analysis",
        };
        _worker.Start();
    }

    /// <summary>Called on the capture thread: copies the samples and returns immediately.</summary>
    public void Post(float[] buffer, int count)
    {
        if (!_queue.IsAddingCompleted) _queue.TryAdd(buffer[..count]);
    }

    public void Dispose()
    {
        _queue.CompleteAdding();
        _worker.Join(TimeSpan.FromSeconds(2));
        _queue.Dispose();
    }
}
