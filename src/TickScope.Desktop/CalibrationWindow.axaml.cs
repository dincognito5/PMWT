using System.Diagnostics;
using System.Net;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using TickScope.Core.Audio;
using TickScope.Desktop.Audio;

namespace TickScope.Desktop;

/// <summary>Measures a microphone's sample-clock error against internet time (<see cref="ClockCalibrator"/>).</summary>
public partial class CalibrationWindow : Window
{
    private const int StartQueries = 8, LaterQueries = 4;
    private static readonly TimeSpan ReferenceInterval = TimeSpan.FromSeconds(60);

    private readonly string _deviceId, _deviceName;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private IAudioSource? _source;
    private ClockCalibrator? _calibrator;
    private CancellationTokenSource? _run;
    private Stopwatch _elapsed = new();
    private IPEndPoint? _server;
    private double _lastRoundTripMs;
    private string? _problem;

    /// <summary>After closing: the calibration to keep for the microphone (null = none), if it changed.</summary>
    public MicrophoneClock? Result { get; private set; }
    public bool Changed { get; private set; }

    public CalibrationWindow(string deviceId, string deviceName, MicrophoneClock? saved)
    {
        InitializeComponent();
        WindowFit.Apply(this);
        _deviceId = deviceId;
        _deviceName = deviceName;
        Result = saved;
        DeviceText.Text = deviceName;
        ShowSaved();
        _timer.Tick += (_, _) => ShowProgress();
        Closing += (_, _) => StopRun();
    }

    public static string Describe(MicrophoneClock c) =>
        $"{c.Ppm:+0.0;-0.0} ppm (±{c.UncertaintyPpm:0.0}): rates are corrected by {Correction(c.Ppm):+0.0;-0.0;0.0} s/day "
        + $"(±{c.UncertaintyPpm * 0.0864:0.0#}). Measured over {c.Minutes:0} min on {c.MeasuredUtc.ToLocalTime():d MMM yyyy}.";

    /// <summary>What the correction adds to a watch's rate: a fast microphone clock makes watches read slow.</summary>
    public static double Correction(double ppm) => ppm * 0.0864;

    private void ShowSaved()
    {
        SavedText.Text = Result is { } c ? Describe(c) : "None: rates assume the microphone's clock is exact.";
        ClearButton.IsEnabled = Result != null;
    }

    private async void Start_Click(object? sender, RoutedEventArgs e)
    {
        if (_run != null)
        {
            StopRun();
            RunText.Text += " Stopped.";
            return;
        }
        _problem = null;
        try
        {
            _source = AudioDevices.Open(_deviceId);
        }
        catch (Exception ex)
        {
            RunText.Text = "Could not open the microphone: " + ex.Message;
            return;
        }

        var run = new CancellationTokenSource();
        _run = run;
        var calibrator = new ClockCalibrator(_source.SampleRate);
        _calibrator = calibrator;
        _source.SamplesAvailable += (_, count) => calibrator.AddSamples(Stopwatch.GetTimestamp(), count);
        _source.Stopped += ex => Dispatcher.UIThread.Post(() =>
        {
            if (_run != run) return;
            _problem = "The microphone stopped" + (ex != null ? $" ({ex.Message})" : "") + ".";
            StopRun();
            ShowProgress();
        });
        StartButton.Content = "Stop";
        SaveButton.IsEnabled = false;
        EstimateText.Text = "";
        RunText.Text = "Contacting an internet time server…";
        Platform.KeepAwake(true);

        try
        {
            _server = await Sntp.FindServerAsync(run.Token);
            _source.Start();
            _elapsed = Stopwatch.StartNew();
            _timer.Start();
            await AddReference(StartQueries, run.Token);
            while (!run.IsCancellationRequested)
            {
                await Task.Delay(ReferenceInterval, run.Token);
                try
                {
                    await AddReference(LaterQueries, run.Token);
                }
                catch (TimeoutException ex)
                {
                    // One missed reading is no loss: the next one will do.
                    _problem = ex.Message + " Retrying.";
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is TimeoutException or System.Net.Sockets.SocketException)
        {
            _problem = ex.Message + " Check the internet connection (time servers use UDP port 123).";
            StopRun();
            ShowProgress();
        }
    }

    private async Task AddReference(int queries, CancellationToken ct)
    {
        var reference = await Sntp.BestOfAsync(_server!, queries, ct);
        _calibrator?.AddReference(reference);
        _lastRoundTripMs = reference.UncertaintySeconds * 2000;
        _problem = null;
        ShowProgress();
    }

    private void ShowProgress()
    {
        if (_calibrator is not { } c) return;
        string server = _server != null ? $"Time server {_server.Address}, round trip {_lastRoundTripMs:0} ms. " : "";
        string dropouts = c.Dropouts > 0 ? $" Samples were lost {c.Dropouts}× (the count restarted each time)." : "";
        RunText.Text = $"Running {_elapsed.Elapsed:h\\:mm\\:ss}. {server}{c.ReferenceCount} time readings.{dropouts}"
            + (_problem != null ? " " + _problem : "");

        var estimate = c.Estimate();
        if (estimate == null)
        {
            EstimateText.Text = "Estimate after the second time reading (about a minute)…";
            return;
        }
        EstimateText.Text = $"Microphone clock {estimate.Ppm:+0.0;-0.0} ppm ±{estimate.UncertaintyPpm:0.0}: "
            + $"correction {Correction(estimate.Ppm):+0.00;-0.00} s/day ±{estimate.UncertaintySecPerDay:0.00}";
        bool longEnough = estimate.Minutes >= ClockCalibrator.MinMinutes;
        SaveButton.IsEnabled = longEnough;
        ToolTip.SetTip(SaveButton, longEnough
            ? "Use this result for the microphone from now on"
            : $"Available after {ClockCalibrator.MinMinutes:0} minutes");
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (_calibrator?.Estimate() is not { } estimate) return;
        Result = new MicrophoneClock
        {
            DeviceName = _deviceName,
            Ppm = estimate.Ppm,
            UncertaintyPpm = estimate.UncertaintyPpm,
            Minutes = estimate.Minutes,
            MeasuredUtc = DateTime.UtcNow,
        };
        Changed = true;
        StopRun();
        SaveButton.IsEnabled = false;
        ShowSaved();
        RunText.Text += " Saved.";
    }

    private void Clear_Click(object? sender, RoutedEventArgs e)
    {
        Result = null;
        Changed = true;
        ShowSaved();
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    private void StopRun()
    {
        _run?.Cancel();
        _run = null;
        _timer.Stop();
        _elapsed.Stop();
        try { _source?.Dispose(); } catch (Exception) { /* device already gone */ }
        _source = null;
        Platform.KeepAwake(false);
        StartButton.Content = "Start";
    }
}
