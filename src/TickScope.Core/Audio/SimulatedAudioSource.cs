using System.Diagnostics;
using TickScope.Core.Simulation;

namespace TickScope.Core.Audio;

/// <summary>Plays a <see cref="WatchSignalGenerator"/> in real time, for trying the app without a watch.</summary>
public sealed class SimulatedAudioSource(SimulatedWatch watch) : IAudioSource
{
    private CancellationTokenSource? _cts;
    private Task? _task;

    public string Name => "Simulated watch";
    public int SampleRate => 48000;
    public SimulatedWatch Watch => watch;

    public event Action<float[], int>? SamplesAvailable;
    public event Action<Exception?>? Stopped;

    public void Start()
    {
        if (_task != null) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _task = Task.Run(async () =>
        {
            var generator = new WatchSignalGenerator(SampleRate, watch, Environment.TickCount);
            var buffer = new float[SampleRate / 50];
            var clock = Stopwatch.StartNew();
            long produced = 0;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    long due = (long)(clock.Elapsed.TotalSeconds * SampleRate);
                    while (produced + buffer.Length <= due)
                    {
                        generator.Generate(buffer);
                        produced += buffer.Length;
                        SamplesAvailable?.Invoke(buffer, buffer.Length);
                    }
                    await Task.Delay(10, token);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Stopped?.Invoke(ex); }
        }, token);
    }

    public void Stop()
    {
        _cts?.Cancel();
        try { _task?.Wait(500); } catch (AggregateException) { }
        _task = null;
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose() => Stop();
}
