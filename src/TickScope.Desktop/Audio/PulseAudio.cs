using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using TickScope.Core.Audio;

namespace TickScope.Desktop.Audio;

/// <summary>
/// Linux audio through PulseAudio, or PipeWire's PulseAudio service (the default on current desktops). Sources are
/// listed and their levels set with <c>pactl</c>; recording uses libpulse's simple API.
/// </summary>
[SupportedOSPlatform("linux")]
public static class PulseAudio
{
    /// <summary>A recording source: its PulseAudio name (the id), the name to show, its sample rate and level.</summary>
    public sealed record Source(string Name, string Description, int SampleRate, double? VolumeDb);

    /// <summary>Recording devices as names to show and ids to open them by.</summary>
    public static List<(string Name, string Id)> ListDevices() => ListSources().Select(s => (s.Description, s.Name)).ToList();

    /// <summary>Recording devices, without the "monitor" sources that record what the speakers play.</summary>
    public static List<Source> ListSources()
    {
        using var doc = JsonDocument.Parse(Pactl("--format=json", "list", "sources"));
        var list = new List<Source>();
        foreach (var s in doc.RootElement.EnumerateArray())
        {
            string name = s.GetProperty("name").GetString() ?? "";
            if (s.TryGetProperty("monitor_of_sink", out var m) && m.ValueKind == JsonValueKind.String && m.GetString() != "n/a") continue;
            if (name.EndsWith(".monitor", StringComparison.Ordinal)) continue;
            if (s.TryGetProperty("properties", out var p) && p.TryGetProperty("device.class", out var c) && c.GetString() == "monitor") continue;
            string description = s.TryGetProperty("description", out var d) ? d.GetString() ?? name : name;
            list.Add(new Source(name, description, RateOf(s), VolumeOf(s)));
        }
        return list;
    }

    /// <summary>Sample rate from a spec such as "s16le 1ch 44100Hz" (48000 if it can't be read).</summary>
    private static int RateOf(JsonElement s)
    {
        string spec = s.TryGetProperty("sample_specification", out var v) ? v.GetString() ?? "" : "";
        var part = spec.Split(' ').FirstOrDefault(p => p.EndsWith("Hz", StringComparison.Ordinal));
        return part != null && int.TryParse(part[..^2], CultureInfo.InvariantCulture, out int rate) ? rate : 48000;
    }

    /// <summary>The source's level in dB (its first channel), or null if unknown; "-inf dB" (silent) reads as −100.</summary>
    private static double? VolumeOf(JsonElement s)
    {
        if (!s.TryGetProperty("volume", out var volume) || volume.ValueKind != JsonValueKind.Object) return null;
        foreach (var channel in volume.EnumerateObject())
        {
            if (!channel.Value.TryGetProperty("db", out var db)) continue;
            string text = (db.GetString() ?? "").Replace("dB", "").Trim();
            if (text.Contains("inf", StringComparison.OrdinalIgnoreCase)) return -100;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) return value;
        }
        return null;
    }

    public static void SetVolumeDb(string source, double db) =>
        Pactl("set-source-volume", source, string.Create(CultureInfo.InvariantCulture, $"{db:0.0}dB"));

    /// <summary>Runs pactl and returns what it printed; throws if it is missing or fails.</summary>
    internal static string Pactl(params string[] args)
    {
        var start = new ProcessStartInfo("pactl") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string a in args) start.ArgumentList.Add(a);
        Process p;
        try
        {
            p = Process.Start(start) ?? throw new InvalidOperationException("pactl did not start.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new InvalidOperationException("PMWT needs pactl to find microphones: install the pulseaudio-utils package.");
        }
        using (p)
        {
            var output = p.StandardOutput.ReadToEndAsync();
            string error = p.StandardError.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0)
            {
                // sudo drops the variables that lead to the desktop's sound server, and root has no sound server of its own.
                if (Environment.UserName == "root" && error.Contains("connect", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("PMWT is running as root (started with sudo?), which can't reach your desktop's sound. Start it as yourself.");
                throw new InvalidOperationException($"pactl {string.Join(' ', args)}: {error.Trim()}");
            }
            return output.Result;
        }
    }
}

/// <summary>Records a PulseAudio (or PipeWire) source as mono floats at the source's own sample rate.</summary>
[SupportedOSPlatform("linux")]
public sealed class PulseAudioSource : IAudioSource
{
    private const int FramesPerRead = 20; // ms
    private readonly IntPtr _stream;
    private readonly Thread _thread;
    private volatile bool _running, _disposed;

    private PulseAudioSource(PulseAudio.Source source)
    {
        Name = source.Description;
        SampleRate = source.SampleRate;
        var spec = new SampleSpec { Format = SampleFormatFloat32Le, Rate = (uint)SampleRate, Channels = 1 };
        // A generous server-side buffer: latency does not matter here, lost samples do.
        uint fragment = (uint)(SampleRate * 4 * FramesPerRead / 1000);
        var attr = new BufferAttr { MaxLength = fragment * 25, TLength = uint.MaxValue, PreBuf = uint.MaxValue, MinReq = uint.MaxValue, FragSize = fragment };
        _stream = pa_simple_new(null, "PMWT", StreamRecord, source.Name, "Watch sound", ref spec, IntPtr.Zero, ref attr, out int error);
        if (_stream == IntPtr.Zero) throw new InvalidOperationException($"Could not open {source.Description}: {Describe(error)}");
        _thread = new Thread(Run) { IsBackground = true, Name = "PMWT audio", Priority = ThreadPriority.AboveNormal };
    }

    public string Name { get; }
    public int SampleRate { get; }

    public event Action<float[], int>? SamplesAvailable;
    public event Action<Exception?>? Stopped;

    public static PulseAudioSource Open(string name)
    {
        var source = PulseAudio.ListSources().FirstOrDefault(s => s.Name == name)
            ?? throw new InvalidOperationException("That microphone is no longer connected.");
        return new PulseAudioSource(source);
    }

    public void Start()
    {
        if (_running) return;
        _running = true;
        _thread.Start();
    }

    public void Stop() => _running = false;

    private void Run()
    {
        var buffer = new float[SampleRate * FramesPerRead / 1000];
        while (_running)
        {
            int result = pa_simple_read(_stream, buffer, (nuint)(buffer.Length * 4), out int error);
            if (!_running) break;
            if (result < 0)
            {
                _running = false;
                Stopped?.Invoke(new IOException(Describe(error)));
                return;
            }
            SamplesAvailable?.Invoke(buffer, buffer.Length);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _running = false;
        // A read returns within one fragment (20 ms), after which the thread sees it should stop.
        if (_thread.IsAlive) _thread.Join(TimeSpan.FromSeconds(1));
        pa_simple_free(_stream);
    }

    private static string Describe(int error) => Marshal.PtrToStringUTF8(pa_strerror(error)) ?? $"PulseAudio error {error}";

    // ------------------------------------------------------------------ libpulse

    private const int SampleFormatFloat32Le = 5; // PA_SAMPLE_FLOAT32LE
    private const int StreamRecord = 2;          // PA_STREAM_RECORD

    [StructLayout(LayoutKind.Sequential)]
    private struct SampleSpec
    {
        public int Format;
        public uint Rate;
        public byte Channels;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BufferAttr
    {
        public uint MaxLength, TLength, PreBuf, MinReq, FragSize;
    }

    [DllImport("libpulse-simple.so.0")]
    private static extern IntPtr pa_simple_new(string? server, string name, int dir, string? dev, string streamName,
        ref SampleSpec spec, IntPtr map, ref BufferAttr attr, out int error);

    [DllImport("libpulse-simple.so.0")]
    private static extern int pa_simple_read(IntPtr s, [Out] float[] data, nuint bytes, out int error);

    [DllImport("libpulse-simple.so.0")]
    private static extern void pa_simple_free(IntPtr s);

    [DllImport("libpulse.so.0")]
    private static extern IntPtr pa_strerror(int error);
}

/// <summary>A PulseAudio source's level, set with pactl.</summary>
[SupportedOSPlatform("linux")]
public sealed class PulseInputGain : IInputGain
{
    private static readonly Dictionary<string, double> Originals = [];
    private static readonly Lock OriginalsLock = new();
    private double _db;

    private PulseInputGain(string name, double db)
    {
        DeviceId = name;
        _db = db;
    }

    public string DeviceId { get; }
    // PulseAudio's software volume: 0 dB is the source's normal level; above it amplifies (like 150 % in sound settings).
    public double MinDb => -30;
    public double MaxDb => 12;
    public double StepDb => 0.5;

    public double GainDb
    {
        get => _db;
        set
        {
            lock (OriginalsLock) Originals.TryAdd(DeviceId, _db);
            double db = Math.Clamp(value, MinDb, MaxDb);
            try
            {
                PulseAudio.SetVolumeDb(DeviceId, db);
                _db = db;
            }
            catch (InvalidOperationException) { /* device gone: the slider just doesn't take */ }
        }
    }

    public static PulseInputGain? Open(string name)
    {
        try
        {
            var source = PulseAudio.ListSources().FirstOrDefault(s => s.Name == name);
            return source?.VolumeDb is double db ? new PulseInputGain(name, Math.Max(db, -30)) : null;
        }
        catch (InvalidOperationException) { return null; }
    }

    public static void RestoreAll()
    {
        lock (OriginalsLock)
        {
            foreach (var (name, db) in Originals)
            {
                try { PulseAudio.SetVolumeDb(name, db); }
                catch (InvalidOperationException) { /* unplugged: nothing to restore */ }
            }
            Originals.Clear();
        }
    }

    public void Dispose() { }
}
