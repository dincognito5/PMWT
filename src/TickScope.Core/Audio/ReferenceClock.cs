using System.Diagnostics;
using System.Net;

namespace TickScope.Core.Audio;

/// <summary>A moment on the reference clock.</summary>
/// <param name="Utc">The true time.</param>
/// <param name="UncertaintySeconds">How far it could be off; null when it is only the Windows clock.</param>
/// <param name="Source">Time server name, or "Windows clock".</param>
public readonly record struct ReferenceTime(DateTime Utc, double? UncertaintySeconds, string Source);

/// <summary>
/// True time for comparing a watch with: internet time (<see cref="Sntp"/>) carried forward by the
/// computer's high-resolution timer, or the Windows clock if no time server answers. Windows only
/// corrects its own clock now and then, so it can be a second or more out; the time server reading
/// is good to half its round trip (typically a few hundredths of a second).
/// </summary>
public sealed class ReferenceClock
{
    private static readonly DateTime NtpEpoch = new(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public const string WindowsClock = "Windows clock";

    private readonly object _lock = new();
    private TimeReference? _reference;
    private string _host = "";
    private IPEndPoint? _server;

    /// <summary>A reading from a time server is in use.</summary>
    public bool IsInternetTime { get { lock (_lock) return _reference != null; } }

    /// <summary>When the last time server reading was taken (by the computer's timer), or null.</summary>
    public TimeSpan? SinceSync
    {
        get { lock (_lock) return _reference is { } r ? Stopwatch.GetElapsedTime(r.Timestamp) : null; }
    }

    /// <summary>How far the Windows clock is behind true time (seconds; negative = Windows is ahead), null without a reading.</summary>
    public double? WindowsClockError
    {
        get
        {
            var now = At(Stopwatch.GetTimestamp());
            return now.UncertaintySeconds == null ? null : (now.Utc - DateTime.UtcNow).TotalSeconds;
        }
    }

    /// <summary>Takes a fresh reading from a time server. False (and the Windows clock is used) if none answers.</summary>
    public async Task<bool> SyncAsync(CancellationToken ct)
    {
        try
        {
            var (server, host) = _server is { } known ? (known, _host) : await Sntp.FindNamedServerAsync(ct);
            var reading = await Sntp.BestOfAsync(server, 4, ct);
            lock (_lock)
            {
                _server = server;
                _host = host;
                _reference = reading;
            }
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or System.Net.Sockets.SocketException)
        {
            lock (_lock) _server = null; // try the list again next time
            return IsInternetTime;
        }
    }

    /// <summary>The reference time at the given <see cref="Stopwatch"/> timestamp (e.g. when a button was pressed).</summary>
    public ReferenceTime At(long timestamp)
    {
        lock (_lock)
        {
            if (_reference is { } r)
            {
                double seconds = r.TrueSeconds + (timestamp - r.Timestamp) / (double)Stopwatch.Frequency;
                return new ReferenceTime(NtpEpoch.AddTicks((long)(seconds * TimeSpan.TicksPerSecond)), r.UncertaintySeconds, _host);
            }
        }
        double ago = (Stopwatch.GetTimestamp() - timestamp) / (double)Stopwatch.Frequency;
        return new ReferenceTime(DateTime.UtcNow.AddSeconds(-ago), null, WindowsClock);
    }

    public ReferenceTime Now => At(Stopwatch.GetTimestamp());
}
