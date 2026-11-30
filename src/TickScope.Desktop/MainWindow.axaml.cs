using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using TickScope.Core.Analysis;
using TickScope.Core.Audio;
using TickScope.Core.Data;
using TickScope.Core.Reports;
using TickScope.Core.Simulation;
using TickScope.Desktop.Audio;
using SP = ScottPlot;

namespace TickScope.Desktop;

/// <summary>A recorded position in the side panel's list.</summary>
public sealed record PositionRow(WatchPosition Position, string Code, string Rate, string Amplitude, string BeatError);

public partial class MainWindow : Window
{
    private const string AutoBph = "Auto-detect";
    private const string ManualMovement = "(manual entry)";
    private const double TraceSeconds = 120;
    private const string CoAxialNote =
        "A co-axial escapement's tick and tock come from different parts and sound unlike each other, so beat error "
        + "and amplitude cannot be read from the sound (that needs a timing machine with a co-axial program). The rate is measured normally.";
    private const string ForkNote =
        "A tuning fork has no balance, so there is no beat error or amplitude: the rate is measured from the frequency of its hum.";
    private List<Movement> _movementList = [];

    private sealed record DeviceItem(string Name, string? Id)
    {
        public override string ToString() => Name;
    }

    private readonly MovementRepository _movements;
    private readonly WatchRepository _watches;
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly SimulatedWatch _simWatch = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Dictionary<WatchPosition, PositionResult> _positions = [];

    private IAudioSource? _source;
    private SampleQueue? _queue;
    private bool _measuring;
    private readonly InputLevelMeter _meter = new();
    private readonly SignalQuality _quality = new();
    private readonly bool _saveSettings;
    private readonly Queue<(DateTime Time, double Peak)> _recentPeaks = new();
    private DateTime _clippedUntil;
    private IInputGain? _gain;
    private CancellationTokenSource? _autoGain;
    private volatile IWatchAnalyzer? _analyzer;
    private bool _suppressEvents;
    private int _tickCount;

    // Live plot data.
    private readonly List<double> _tickX = [], _tickY = [], _tockX = [], _tockY = [];
    private long _lastBeatId;
    private int _traceSequence = -1;
    private double _traceStart;
    private readonly List<double> _histT = [], _histRate = [], _histAmp = [], _histBe = [];
    private double _nextHistoryTime;

    private readonly TickScopeDatabase _db;
    private readonly DatabaseLock _dbLock;
    private readonly DispatcherTimer _lockTimer = new() { Interval = DatabaseLock.RefreshEvery };

    /// <param name="note">Shown in the status line once open (e.g. that the NAS database could not be reached).</param>
    public MainWindow(TickScopeDatabase db, DatabaseLock dbLock, string? note)
    {
        InitializeComponent();
        Title = $"PMWT {Core.AppInfo.DisplayVersion} — Watch Timegrapher";
        FitToScreen();
        MovementCombo.AlwaysShown = ManualMovement;
        MovementCombo.SelectionChanged += (_, _) => MovementCombo_SelectionChanged();
        _db = db;
        _dbLock = dbLock;
        _lockTimer.Tick += (_, _) => _dbLock.Refresh(DateTime.UtcNow);
        _lockTimer.Start();
        _movements = new MovementRepository(db);
        _watches = new WatchRepository(db);
        _timer.Tick += (_, _) => OnTimer();

        _suppressEvents = true;
        BphCombo.ItemsSource = WatchMath.StandardBph.Select(b => b.ToString())
            .Concat(WatchMath.TuningForkHz.Select(hz => WatchMath.FormatBeatRate(WatchMath.ForkBph(hz)))).Prepend(AutoBph).ToList();
        IntegrationCombo.ItemsSource = new[] { 2.0, 4, 10, 20, 30, 60 }.Select(s => new ComboBoxItem { Content = $"{s:0} seconds", Tag = s }).ToList();
        PositionCombo.ItemsSource = Enum.GetValues<WatchPosition>().Select(p => new ComboBoxItem { Content = $"{p.Label()} ({p.Code()})", Tag = p }).ToList();
        PositionCombo.SelectedIndex = 0;

        BphCombo.Text = _settings.Bph;
        LiftBox.Text = _settings.LiftAngle.ToString(CultureInfo.CurrentCulture);
        ThresholdSlider.Value = _settings.Threshold;
        ShowForkControls(TryReadSettings(out int? startBph, out _, out _) && WatchMath.IsTuningFork(startBph));
        CoAxialBox.IsChecked = _settings.CoAxial;
        var integrations = IntegrationCombo.Items.Cast<ComboBoxItem>().ToList();
        IntegrationCombo.SelectedItem = integrations.FirstOrDefault(i => (double)i.Tag! == _settings.IntegrationSeconds) ?? integrations[2];
        _suppressEvents = false;

        LoadDevices();
        LoadMovements(_settings.MovementId);
        LoadWatches(_settings.WatchId, apply: true);
        SetupPlots();
        UpdatePositions();
        var args = Environment.GetCommandLineArgs();
        bool demo = args.Contains("--demo", StringComparer.OrdinalIgnoreCase);
        // Demo and test runs must not overwrite the user's remembered device and movement.
        _saveSettings = !demo && !args.Contains("--no-save", StringComparer.OrdinalIgnoreCase);
        Closing += (_, _) =>
        {
            StopCapture();
            if (_saveSettings) SaveSettings();
            InputGain.RestoreAll(); // the input level is a system-wide setting: leave it as we found it
            _lockTimer.Stop();
            _dbLock.Release();
        };
        if (note != null) Opened += (_, _) => StatusText.Text = note;

        // "PMWT --demo" starts straight away on the simulated watch.
        if (demo)
        {
            Opened += (_, _) =>
            {
                DeviceCombo.SelectedItem = DeviceCombo.Items.Cast<DeviceItem>().Last();
                _ = StartCapture();
            };
        }
    }

    /// <summary>
    /// Sizes the window to fit the primary screen's work area. With display scaling a fixed size can be larger than
    /// the screen, which would push the title bar off screen. Small screens start maximised.
    /// </summary>
    private void FitToScreen()
    {
        if (WindowFit.WorkArea(this) is not { } area) return;
        if (area.Width < 1400 || area.Height < 850)
        {
            MinWidth = Math.Min(MinWidth, area.Width);
            MinHeight = Math.Min(MinHeight, area.Height);
            WindowState = WindowState.Maximized;
        }
        Width = Math.Min(Width, area.Width * 0.95);
        Height = Math.Min(Height, area.Height * 0.95);
    }

    // ------------------------------------------------------------------ devices and capture

    private void LoadDevices()
    {
        var items = new List<DeviceItem>();
        try
        {
            items.AddRange(AudioDevices.List().Select(d => new DeviceItem(d.Name, d.Id)));
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not list audio devices: " + ex.Message;
        }
        items.Add(new DeviceItem("Simulated watch (demo)", null));
        DeviceCombo.ItemsSource = items;
        DeviceCombo.SelectedItem = items.FirstOrDefault(i => i.Id == _settings.DeviceId) ?? items[0];
    }

    private void RefreshDevices_Click(object? sender, RoutedEventArgs e)
    {
        StopCapture();
        _settings.DeviceId = (DeviceCombo.SelectedItem as DeviceItem)?.Id;
        LoadDevices();
    }

    private void DeviceCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        var item = DeviceCombo.SelectedItem as DeviceItem;
        SimulatorPanel.IsVisible = item is { Id: null };
        if (_source != null) StopCapture();
        SetupGain();
        ShowClockCorrection();
        if (SelectedWatch is { } w) ApplyWatchLevels(w);
    }

    private async void Start_Click(object? sender, RoutedEventArgs e)
    {
        if (_measuring) StopCapture();
        else await StartCapture();
    }

    /// <summary>Starts timing; opens the input first unless it is already open for a level check.</summary>
    private async Task StartCapture()
    {
        if (!await CheckSettings()) return;
        if (_source == null && !await OpenInput()) return;
        _measuring = true;
        CreateAnalyzer();
        StartButton.Content = "■  Stop";
        CheckLevelButton.Content = "Check level";
        CheckLevelButton.IsEnabled = false;
    }

    /// <summary>Opens the selected input with the level meter running but no timing.</summary>
    private async Task<bool> OpenInput()
    {
        if (DeviceCombo.SelectedItem is not DeviceItem item) return false;
        try
        {
            UpdateSimulator();
            _source = item.Id is null ? new SimulatedAudioSource(_simWatch) : AudioDevices.Open(item.Id);
            lock (_clipLock)
            {
                _clip = new float[_source.SampleRate * ClipSeconds];
                _clipRate = _source.SampleRate;
                _clipPos = 0;
                _clipFull = false;
            }
            _meter.Read();
            _quality.Clear();
            _recentPeaks.Clear();
            int sampleRate = _source.SampleRate;
            // Analysis runs on its own thread; the capture callback only queues a copy of the samples.
            var queue = new SampleQueue(buffer =>
            {
                _meter.Process(buffer);
                _quality.Process(buffer, sampleRate);
                _analyzer?.Process(buffer);
                StoreClip(buffer, buffer.Length);
            });
            _queue = queue;
            _source.SamplesAvailable += queue.Post;
            _source.Stopped += ex => Dispatcher.UIThread.Post(async () =>
            {
                StopCapture();
                if (ex != null) await Dialogs.Warning(this, "Audio capture stopped: " + ex.Message);
            });
            _source.Start();
            _timer.Start();
            _settings.DeviceId = item.Id;
            CheckLevelButton.Content = "Stop listening";
            return true;
        }
        catch (Exception ex)
        {
            _source?.Dispose();
            _source = null;
            _queue?.Dispose();
            _queue = null;
            await Dialogs.Error(this, $"Could not open \"{item.Name}\":\n{ex.Message}");
            return false;
        }
    }

    private void StopCapture()
    {
        _autoGain?.Cancel();
        if (_source == null) return;
        var source = _source;
        _source = null;
        _measuring = false;
        _analyzer = null;
        try { source.Dispose(); } catch (Exception) { /* device already gone */ }
        _queue?.Dispose();
        _queue = null;
        _timer.Stop();
        StartButton.Content = "▶  Start";
        CheckLevelButton.Content = "Check level";
        CheckLevelButton.IsEnabled = true;
        StatusText.Text = "Stopped";
        LevelBar.Value = LevelBar.Minimum;
        LevelText.Text = "—";
        SignalText.Text = "";
    }

    private async void CheckLevel_Click(object? sender, RoutedEventArgs e)
    {
        if (_source != null) StopCapture();
        else if (await OpenInput()) StatusText.Text = "Listening — set the gain so the level bar is green, then press Start";
    }

    // ------------------------------------------------------------------ input level and gain

    /// <summary>Beat peak over the last 1.5 s (the level bar holds peaks so it does not flicker between ticks).</summary>
    private double HeldPeak => _recentPeaks.Count == 0 ? 0 : _recentPeaks.Max(p => p.Peak);

    private void UpdateLevel()
    {
        if (_source == null) return;
        var (peak, clipped) = _meter.Read();
        var now = DateTime.UtcNow;
        _recentPeaks.Enqueue((now, peak));
        while (_recentPeaks.Count > 0 && now - _recentPeaks.Peek().Time > TimeSpan.FromSeconds(1.5)) _recentPeaks.Dequeue();
        if (clipped) _clippedUntil = now.AddSeconds(3);

        double db = AutoRange.ToDb(HeldPeak);
        bool clipping = now < _clippedUntil;
        LevelBar.Value = Math.Clamp(db, LevelBar.Minimum, 0);
        LevelBar.Foreground = clipping ? Poor : AutoRange.InBand(HeldPeak) ? Good : Fair;
        LevelText.Text = clipping ? "clipping!" : $"{db:0} dB";
        LevelText.Foreground = clipping ? Poor : Muted;
        ToolTip.SetTip(LevelText, clipping ? "The input is clipping (flat-topped). Lower the gain." : null);

        if (ForkSelected)
        {
            ShowHumLevel();
            return;
        }
        double ratio = _quality.Read();
        var rating = SignalQuality.Rate(ratio);
        SignalText.Text = rating == SignalRating.Unknown ? "" : $"Signal: {rating.ToString().ToLowerInvariant()} ({ratio:0}×)";
        SignalText.Foreground = rating switch { SignalRating.Good => Good, SignalRating.Fair => Fair, _ => Poor };
        ToolTip.SetTip(SignalText, "How far the beats stand out from the background between them (beat peaks ÷ typical background). "
            + $"Good: {SignalQuality.GoodRatio:0}× or more. Gain does not change it: it raises the beats and the background alike."
            + (rating == SignalRating.Poor ? "\n\n" + SignalQuality.PoorAdvice : ""));
    }

    /// <summary>Connects the gain slider to the selected microphone's input level.</summary>
    private void SetupGain()
    {
        _autoGain?.Cancel();
        _gain?.Dispose();
        _gain = DeviceCombo.SelectedItem is DeviceItem { Id: string id } ? InputGain.Open(id) : null;

        _suppressEvents = true;
        if (_gain != null)
        {
            GainSlider.Minimum = _gain.MinDb;
            GainSlider.Maximum = _gain.MaxDb;
            GainSlider.SmallChange = Math.Max(_gain.StepDb, 0.1);
            GainSlider.LargeChange = 3;
            GainSlider.Value = _gain.GainDb;
        }
        _suppressEvents = false;
        GainSlider.IsEnabled = AutoGainButton.IsEnabled = _gain != null;
        ToolTip.SetTip(GainSlider, _gain != null
            ? $"{Platform.GainName} of this microphone ({_gain.MinDb:+0.#;-0.#;0} to {_gain.MaxDb:+0.#;-0.#;0} dB); put back as it was when PMWT closes"
            : "This input has no adjustable level");
        UpdateGainText();
    }

    private void UpdateGainText() => GainText.Text = _gain != null ? $"{_gain.GainDb:+0.0;-0.0;0.0} dB" : "—";

    private void GainSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressEvents || _gain == null) return;
        _gain.GainDb = e.NewValue;
        UpdateGainText();
    }

    private void SetGain(double db)
    {
        if (_gain == null) return;
        _gain.GainDb = db;
        _suppressEvents = true;
        GainSlider.Value = _gain.GainDb;
        _suppressEvents = false;
        UpdateGainText();
    }

    /// <summary>Listens to the ticks and adjusts the gain until their peaks sit around −6 dB. Clicking again stops it.</summary>
    private async void AutoGain_Click(object? sender, RoutedEventArgs e)
    {
        if (_autoGain != null)
        {
            _autoGain.Cancel();
            return;
        }
        if (_gain == null || (_source == null && !await OpenInput())) return;

        var cts = new CancellationTokenSource();
        _autoGain = cts;
        AutoGainButton.Content = "Stop";
        string message = "Auto gain gave up after several tries; set the gain by hand.";
        try
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                StatusText.Text = ForkSelected ? "Auto gain: listening to the hum…" : "Auto gain: listening to the ticks…";
                _recentPeaks.Clear();
                await Task.Delay(1800, cts.Token);
                if (_gain == null) break;
                var outcome = AutoRange.Step(HeldPeak, _gain.GainDb, _gain.MinDb, _gain.MaxDb, out double newGain);
                if (outcome == AutoRangeOutcome.Adjusted)
                {
                    SetGain(newGain);
                    continue;
                }
                // A fork hums steadily rather than ticking: the same peak level suits it, only the words differ.
                string sound = ForkSelected ? "the hum" : "the beats";
                message = outcome switch
                {
                    AutoRangeOutcome.Done => $"Gain set to {_gain.GainDb:+0.0;-0.0;0.0} dB: {sound} peak{(ForkSelected ? "s" : "")} at {AutoRange.ToDb(HeldPeak):0} dB.",
                    AutoRangeOutcome.AtMinimum => $"Gain is at its minimum and {sound} {(ForkSelected ? "is" : "are")} still loud. That is fine unless the level bar turns red (clipping).",
                    AutoRangeOutcome.AtMaximum => $"Gain is at its maximum and {sound} {(ForkSelected ? "is" : "are")} still quiet. Move the watch closer to the microphone.",
                    _ => ForkSelected ? "No sound heard. Check the watch is running and on the microphone." : "No ticks heard. Check the watch is on the microphone.",
                };
                break;
            }
        }
        catch (OperationCanceledException)
        {
            message = "Auto gain stopped.";
        }
        finally
        {
            _autoGain = null;
            AutoGainButton.Content = "Auto";
        }
        // How clear the signal is, which gain cannot change. A steady hum would always look "poor" to the
        // tick-based check, so a fork is judged by how far its hum stands out (when it is being measured).
        if (ForkSelected)
        {
            if (_analyzer is TuningForkAnalyzer fork && fork.HarmonicLevelsDb().DefaultIfEmpty(0).Max() < 10)
                message += " The tuning-fork hum is not heard clearly, and more gain cannot change that: check the watch is running "
                    + "and touching the microphone.";
        }
        else if (SignalQuality.Rate(_quality.Read()) == SignalRating.Poor)
            message += " The beats barely stand out from the background, and more gain cannot change that (see the Signal tooltip).";
        StatusText.Text = message;
    }

    /// <summary>Saves the current gain (for this microphone) and trigger level with the selected watch.</summary>
    private void RememberLevel_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedWatch is not Watch w) return;
        RememberLevels(w);
        StatusText.Text = $"Saved the {(_gain != null ? "gain and " : "")}trigger level for {w.Name}";
    }

    private void RememberLevels(Watch w)
    {
        if (_gain != null)
        {
            w.InputDeviceId = _gain.DeviceId;
            w.InputGainDb = _gain.GainDb;
        }
        w.TriggerLevel = ThresholdSlider.Value;
        _watches.SaveWatch(w);
    }

    /// <summary>Sets the trigger level, and the gain if it was saved for this same microphone.</summary>
    private void ApplyWatchLevels(Watch w)
    {
        if (w.TriggerLevel is double trigger) ThresholdSlider.Value = trigger;
        if (w.InputGainDb is double gain && _gain != null && w.InputDeviceId == _gain.DeviceId) SetGain(gain);
    }

    // Rolling copy of the raw input so the last few seconds can be saved as a WAV file.
    private const int ClipSeconds = 30;
    private readonly Lock _clipLock = new();
    private float[] _clip = [];
    private int _clipPos, _clipRate;
    private bool _clipFull;

    private void StoreClip(float[] buffer, int count)
    {
        lock (_clipLock)
        {
            if (_clip.Length == 0) return;
            for (int k = 0; k < count; k++)
            {
                _clip[_clipPos++] = buffer[k];
                if (_clipPos == _clip.Length) { _clipPos = 0; _clipFull = true; }
            }
        }
    }

    private async void SaveAudio_Click(object? sender, RoutedEventArgs e)
    {
        float[] samples;
        int rate;
        lock (_clipLock)
        {
            rate = _clipRate;
            samples = _clipFull ? [.. _clip[_clipPos..], .. _clip[.._clipPos]] : _clip[.._clipPos];
        }
        if (samples.Length == 0)
        {
            await Dialogs.Info(this, "Nothing has been recorded yet. Start the measurement first.");
            return;
        }

        string? path = await Pickers.SaveFile(this, "Save audio", $"PMWT {DateTime.Now:yyyy-MM-dd HHmmss}.wav", "WAV audio", "wav");
        if (path == null) return;
        try
        {
            WavFile.Write(path, samples, rate);
            StatusText.Text = $"Saved {samples.Length / (double)rate:0} s of audio to {Path.GetFileName(path)}";
        }
        catch (Exception ex)
        {
            await Dialogs.Error(this, "Could not save the audio:\n" + ex.Message);
        }
    }

    private void Reset_Click(object? sender, RoutedEventArgs e)
    {
        if (_measuring) CreateAnalyzer();
        else ClearLiveData();
    }

    /// <summary>Starts a fresh analysis with the current settings.</summary>
    private void CreateAnalyzer()
    {
        if (_source == null || !_measuring || !TryReadSettings(out int? bph, out double lift, out _)) return;
        _analyzer = WatchAnalyzer.Create(_source.SampleRate, new AnalyzerSettings
        {
            Bph = bph,
            LiftAngle = lift,
            IntegrationSeconds = SelectedIntegration(),
            Threshold = ThresholdSlider.Value,
            CoAxial = CoAxialBox.IsChecked == true,
            ClockErrorPpm = SelectedClock?.Ppm ?? 0,
        });
        ClearLiveData();
        ShowClockCorrection();
        ShowForkControls(WatchMath.IsTuningFork(bph));
    }

    // ------------------------------------------------------------------ microphone clock

    /// <summary>The saved clock calibration of the selected microphone, if any.</summary>
    private MicrophoneClock? SelectedClock =>
        DeviceCombo.SelectedItem is DeviceItem { Id: string id } && _settings.ClockCalibrations.TryGetValue(id, out var c) ? c : null;

    private void ShowClockCorrection()
    {
        var clock = SelectedClock;
        RateUnitText.Text = clock != null ? "seconds / day · clock-corrected" : "seconds / day";
        ToolTip.SetTip(RateUnitText, clock != null
            ? "Corrected for this microphone's measured clock error: " + CalibrationWindow.Describe(clock)
            : "The microphone's clock is assumed exact. Use Calibrate clock… to measure it.");
        CalibrateButton.IsEnabled = DeviceCombo.SelectedItem is DeviceItem { Id: not null };
    }

    private async void Calibrate_Click(object? sender, RoutedEventArgs e)
    {
        if (DeviceCombo.SelectedItem is not DeviceItem { Id: string id } item) return;
        var dialog = new CalibrationWindow(id, item.Name, SelectedClock);
        await dialog.ShowDialog(this);
        if (!dialog.Changed) return;
        if (dialog.Result is { } clock) _settings.ClockCalibrations[id] = clock;
        else _settings.ClockCalibrations.Remove(id);
        if (_saveSettings) SaveSettings();
        ShowClockCorrection();
        if (_measuring)
        {
            CreateAnalyzer(); // new rates must use the new correction
            StatusText.Text = "Clock calibration changed: measuring restarted";
        }
    }

    // ------------------------------------------------------------------ settings panel

    private void LoadMovements(long? selectId)
    {
        _suppressEvents = true;
        _movementList = _movements.GetAll();
        MovementCombo.Items = new List<object>(_movementList.Count + 1) { ManualMovement }.Concat(_movementList).ToList();
        var match = _movementList.FirstOrDefault(m => m.Id == selectId);
        MovementCombo.SelectedItem = (object?)match ?? ManualMovement;
        MovementNotes.Text = match?.Notes ?? "";
        _suppressEvents = false;
    }

    private void MovementCombo_SelectionChanged()
    {
        if (_suppressEvents || MovementCombo.SelectedItem == null) return;
        var m = MovementCombo.SelectedItem as Movement;
        MovementNotes.Text = m?.Notes ?? "Enter the beat rate and lift angle below.";
        if (m == null) return;
        _suppressEvents = true;
        BphCombo.Text = FormatBph(m.Bph);
        LiftBox.Text = m.LiftAngle.ToString(CultureInfo.CurrentCulture);
        CoAxialBox.IsChecked = m.CoAxial;
        _suppressEvents = false;
        ApplySettingsChange(bphChanged: true);
    }

    private async void OpenDatabase_Click(object? sender, RoutedEventArgs e)
    {
        var current = (MovementCombo.SelectedItem as Movement)?.Id;
        var dialog = new MovementDatabaseWindow(_movements);
        await dialog.ShowDialog(this);
        LoadMovements(dialog.ChosenMovement?.Id ?? current);
        if (dialog.ChosenMovement != null) MovementCombo_SelectionChanged();
    }

    private void BphCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e) => BphCombo_Changed(sender, e);

    private void BphCombo_Changed(object? sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        // SelectionChanged fires before Text updates; read the new value afterwards.
        Dispatcher.UIThread.Post(() =>
        {
            DetachMovementIfEdited();
            ApplySettingsChange(bphChanged: true);
        }, DispatcherPriority.Background);
    }

    private void LiftBox_Changed(object? sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        DetachMovementIfEdited();
        ApplySettingsChange(bphChanged: false);
    }

    private void LiftBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) LiftBox_Changed(sender, e);
    }

    /// <summary>Manual edits that no longer match the selected movement switch to manual entry.</summary>
    private void DetachMovementIfEdited()
    {
        if (MovementCombo.SelectedItem is not Movement m || !TryReadSettings(out int? bph, out double lift, out _)) return;
        if (bph == m.Bph && Math.Abs(lift - m.LiftAngle) < 0.01) return;
        _suppressEvents = true;
        MovementCombo.SelectedItem = ManualMovement;
        MovementNotes.Text = "Enter the beat rate and lift angle below.";
        _suppressEvents = false;
    }

    private int? _appliedBph = -1;
    private bool _appliedCoAxial;

    private void ApplySettingsChange(bool bphChanged)
    {
        if (!TryReadSettings(out int? bph, out double lift, out _)) return;
        ShowForkControls(WatchMath.IsTuningFork(bph));
        UpdateSimulator();
        var analyzer = _analyzer;
        if (analyzer == null || _source == null) return;
        analyzer.LiftAngle = lift;
        bool coAxial = CoAxialBox.IsChecked == true;
        if ((bphChanged && bph != _appliedBph) || coAxial != _appliedCoAxial) CreateAnalyzer();
    }

    private void CoAxialBox_Changed(object? sender, RoutedEventArgs e)
    {
        if (!_suppressEvents) ApplySettingsChange(bphChanged: false);
    }

    private void IntegrationCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        if (_analyzer is { } a) a.IntegrationSeconds = SelectedIntegration();
    }

    private void ThresholdSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_analyzer is { } a) a.Threshold = e.NewValue;
    }

    private void Sim_Changed(object? sender, RangeBaseValueChangedEventArgs e) => UpdateSimulator();

    private void UpdateSimulator()
    {
        if (SimRate == null || SimNoise == null || LiftBox == null) return; // during InitializeComponent
        _simWatch.RateSecPerDay = SimRate.Value;
        _simWatch.BeatErrorMs = SimBeatError.Value;
        _simWatch.Amplitude = SimAmplitude.Value;
        _simWatch.Noise = SimNoise.Value;
        if (TryReadSettings(out int? bph, out double lift, out _))
        {
            _simWatch.Bph = bph ?? 28800;
            _simWatch.LiftAngle = lift;
        }
    }

    private double SelectedIntegration() => (IntegrationCombo.SelectedItem as ComboBoxItem)?.Tag as double? ?? 10;

    /// <summary>Reads the beat rate and lift angle; false (with what is wrong) if they are not valid.</summary>
    private bool TryReadSettings(out int? bph, out double lift, out string? problem)
    {
        bph = null;
        lift = 0;
        problem = null;
        string text = (BphCombo.Text ?? "").Trim();
        if (!text.StartsWith("Auto", StringComparison.OrdinalIgnoreCase) && text.Length > 0)
        {
            if (!WatchMath.TryParseBeatRate(text, out int b))
            {
                problem = "Beat rate must be beats per hour between 3600 and 72000, a tuning fork's frequency (e.g. 360 Hz), or Auto-detect.";
                return false;
            }
            bph = b;
        }
        bool liftOk = double.TryParse(LiftBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out lift) && lift is >= 10 and <= 90;
        if (WatchMath.IsTuningFork(bph))
        {
            if (!liftOk) lift = 52; // a fork has no lift angle; the value is never used
            return true;
        }
        if (!liftOk)
        {
            problem = "Lift angle must be between 10° and 90°.";
            return false;
        }
        return true;
    }

    /// <summary>Checks the beat rate and lift angle, telling the user what is wrong if they are not valid.</summary>
    private async Task<bool> CheckSettings()
    {
        if (TryReadSettings(out _, out _, out string? problem)) return true;
        await Dialogs.Warning(this, problem!);
        return false;
    }

    /// <summary>A tuning fork is selected (or being measured).</summary>
    private bool ForkSelected =>
        _analyzer is TuningForkAnalyzer || (_analyzer == null && TryReadSettings(out int? bph, out _, out _) && WatchMath.IsTuningFork(bph));

    /// <summary>
    /// For a tuning fork the Signal readout shows how far its hum stands out from the background (the tick-based
    /// ratio means nothing for a steady tone): good from 20 dB, fair from 10 dB, below that it is not heard.
    /// </summary>
    private void ShowHumLevel()
    {
        if (_analyzer is not TuningForkAnalyzer fork)
        {
            SignalText.Text = "";
            ToolTip.SetTip(SignalText, null);
            return;
        }
        double db = fork.HarmonicLevelsDb().DefaultIfEmpty(0).Max();
        SignalText.Text = $"Hum: {Math.Max(db, 0):0} dB";
        SignalText.Foreground = db >= 20 ? Good : db >= 10 ? Fair : Poor;
        ToolTip.SetTip(SignalText, "How far the tuning fork's hum stands out from the background (its clearest harmonic). "
            + "Good: 20 dB or more; below 10 dB it is not heard. Check that no tone is heard with the watch removed: "
            + "mains hum can sit on the same frequencies.");
    }

    private static string FormatBph(int? bph) => bph is int b ? WatchMath.FormatBeatRate(b) : AutoBph;

    /// <summary>Lift angle, co-axial and trigger level mean nothing for a tuning fork.</summary>
    private void ShowForkControls(bool fork)
    {
        LiftBox.IsEnabled = CoAxialBox.IsEnabled = ThresholdSlider.IsEnabled = !fork;
        ToolTip.SetTip(LiftBox, fork ? "A tuning fork has no lift angle" : null);
    }

    private void SaveSettings()
    {
        _settings.MovementId = (MovementCombo.SelectedItem as Movement)?.Id;
        _settings.WatchId = SelectedWatch?.Id;
        _settings.Bph = BphCombo.Text ?? AutoBph;
        if (TryReadSettings(out _, out double lift, out _)) _settings.LiftAngle = lift;
        _settings.IntegrationSeconds = SelectedIntegration();
        _settings.Threshold = ThresholdSlider.Value;
        _settings.CoAxial = CoAxialBox.IsChecked == true;
        _settings.Save();
    }

    // ------------------------------------------------------------------ live display

    private SP.Plottables.Scatter? _tickScatter, _tockScatter;

    private void SetupPlots()
    {
        var trace = TracePlot.Plot;
        PlotStyle.ApplyDark(trace, "Timing trace", "Time (s)", "Gain (ms)");
        _tickScatter = trace.Add.Scatter(_tickX, _tickY, PlotStyle.Tick);
        _tockScatter = trace.Add.Scatter(_tockX, _tockY, PlotStyle.Tock);
        foreach (var s in new[] { _tickScatter, _tockScatter })
        {
            s.LineWidth = 0;
            s.MarkerSize = 4;
        }
        _tickScatter.LegendText = "Tick";
        _tockScatter.LegendText = "Tock";
        trace.ShowLegend(SP.Alignment.UpperLeft);
        TracePlot.Refresh();

        PlotStyle.ApplyDark(ScopePlot.Plot, "Average beat sound", "Time from first sound (ms)", "Envelope");
        ScopePlot.Refresh();
        RebuildHistoryPlot();
    }

    private void ClearLiveData()
    {
        _tickX.Clear(); _tickY.Clear(); _tockX.Clear(); _tockY.Clear();
        _histT.Clear(); _histRate.Clear(); _histAmp.Clear(); _histBe.Clear();
        _lastBeatId = 0;
        _traceSequence = -1;
        _nextHistoryTime = 0;
        _appliedBph = TryReadSettings(out int? bph, out _, out _) ? bph : -1;
        _appliedCoAxial = CoAxialBox.IsChecked == true;
        TracePlot.Plot.Axes.AutoScale();
        TracePlot.Refresh();
        ScopePlot.Plot.Clear();
        ScopePlot.Refresh();
        RebuildHistoryPlot();
        ShowResult(null, null);
    }

    private void OnTimer()
    {
        UpdateLevel();
        var analyzer = _analyzer;
        if (analyzer == null) return;
        _tickCount++;

        var beats = analyzer.GetBeatsSince(_lastBeatId);
        if (beats.Count > 0)
        {
            foreach (var b in beats)
            {
                if (b.Sequence != _traceSequence)
                {
                    _tickX.Clear(); _tickY.Clear(); _tockX.Clear(); _tockY.Clear();
                    _traceSequence = b.Sequence;
                    _traceStart = b.Time;
                }
                (b.IsTock ? _tockX : _tickX).Add(b.Time - _traceStart);
                (b.IsTock ? _tockY : _tickY).Add(b.DeviationMs);
            }
            _lastBeatId = beats[^1].Id;
            double cutoff = beats[^1].Time - _traceStart - TraceSeconds;
            Trim(_tickX, _tickY, cutoff);
            Trim(_tockX, _tockY, cutoff);
            TracePlot.Plot.Axes.AutoScale();
            TracePlot.Refresh();
        }

        if (_tickCount % 3 == 0)
        {
            var result = analyzer.GetResult();
            ShowResult(result, analyzer);
            UpdateScope(analyzer);

            double now = analyzer.ElapsedSeconds;
            // Skip the first seconds: averages over only a handful of beats swamp the graph's scale.
            bool settled = result != null && result.WindowSeconds >= Math.Min(4, SelectedIntegration() * 0.5);
            if (settled && now >= _nextHistoryTime)
            {
                _nextHistoryTime = now + 1;
                _histT.Add(now);
                _histRate.Add(result!.RateSecPerDay);
                _histAmp.Add(result.Amplitude);
                _histBe.Add(result.RateOnly ? double.NaN : result.BeatErrorMs);
                HistoryPlot.Plot.Axes.AutoScale();
                HistoryPlot.Refresh();
            }
        }
    }

    private static void Trim(List<double> xs, List<double> ys, double cutoff)
    {
        int n = 0;
        while (n < xs.Count && xs[n] < cutoff) n++;
        if (n == 0) return;
        xs.RemoveRange(0, n);
        ys.RemoveRange(0, n);
    }

    private void ShowResult(MeasurementResult? r, IWatchAnalyzer? analyzer)
    {
        var state = analyzer?.State;
        bool fork = analyzer is TuningForkAnalyzer;
        StatusText.Text = state switch
        {
            null => _source == null ? "Stopped" : "Starting…",
            AnalyzerState.Listening when fork => "Listening — no tuning-fork hum heard. Check the watch is running and on the microphone.",
            AnalyzerState.Listening => "Listening — no beats heard. Check the microphone position and level.",
            AnalyzerState.DetectingBph => "Beats heard — identifying the beat rate…",
            _ => (r != null ? $"Measuring · {analyzer!.ElapsedSeconds:0} s"
                  : analyzer!.Irregular && fork ? "Hum too unsteady to measure: check the watch sits still on the microphone"
                  : analyzer!.Irregular ? "Beats too irregular to measure: the watch may be hesitating, knocking or badly out of beat"
                  : fork ? "Hum heard — collecting…"
                  : "Locked — collecting beats…")
                 + (analyzer!.TimingBreaks > 0
                     ? $" · timing restarted {analyzer.TimingBreaks}× ({(fork ? "hum lost" : "lost audio or beats")})"
                     : ""),
        };

        int? bph = analyzer?.Bph;
        if (WatchMath.IsTuningFork(bph))
        {
            BphText.Text = $"{WatchMath.ForkHz(bph!.Value):0.##} Hz";
            string harmonic = analyzer is TuningForkAnalyzer fa
                ? r != null && fa.UsedHarmonics.Count > 1 ? $" · harmonics {string.Join(", ", fa.UsedHarmonics)}"
                  : fa.Harmonic is int h ? $" · harmonic {h}" : ""
                : "";
            BeatsText.Text = r != null ? $"{r.FrequencyHz:0.0000} Hz{harmonic}" : "tuning fork" + harmonic;
        }
        else
        {
            BphText.Text = bph?.ToString() ?? "—";
            BeatsText.Text = bph is int b ? $"{b / 7200.0:0.##} Hz · {r?.BeatCount ?? 0} beats averaged" : "beats per hour";
        }

        if (r == null || state == AnalyzerState.Listening)
        {
            RateText.Text = AmplitudeText.Text = BeatErrorText.Text = "—";
            AmplitudeDetail.Text = "degrees";
            RateText.Foreground = AmplitudeText.Foreground = BeatErrorText.Foreground = Brushes.White;
            return;
        }

        RateText.Text = r.RateSecPerDay.ToString("+0.0;-0.0;0.0");
        RateText.Foreground = Grade(Math.Abs(r.RateSecPerDay), 6, 15);
        string rateOnlyNote = r.TuningFork ? ForkNote : CoAxialNote;
        BeatErrorText.Text = r.RateOnly ? "n/a" : r.BeatErrorMs.ToString("0.0");
        BeatErrorText.Foreground = r.RateOnly ? Brushes.White : Grade(r.BeatErrorMs, 0.5, 1.0);
        ToolTip.SetTip(BeatErrorText, r.RateOnly ? rateOnlyNote : null);
        ToolTip.SetTip(AmplitudeText, null);
        if (r.RateOnly)
        {
            AmplitudeText.Text = "n/a";
            AmplitudeDetail.Text = r.TuningFork ? "no balance (tuning fork)" : "not measurable on co-axial";
            AmplitudeText.Foreground = Brushes.White;
            ToolTip.SetTip(AmplitudeText, rateOnlyNote);
        }
        else if (double.IsNaN(r.Amplitude))
        {
            AmplitudeText.Text = "—";
            AmplitudeDetail.Text = "third sound not found";
            AmplitudeText.Foreground = Brushes.White;
        }
        else
        {
            AmplitudeText.Text = $"{r.Amplitude:0}°";
            AmplitudeDetail.Text = $"tick {Deg(r.AmplitudeTick)} · tock {Deg(r.AmplitudeTock)}"
                                   + (!r.AmplitudeConfident ? " · uncertain" : r.AmplitudeOneSided ? " · one side only" : "");
            AmplitudeText.Foreground = r.AmplitudeConfident ? Grade(-r.Amplitude, -250, -200) : Fair;
            ToolTip.SetTip(AmplitudeText, r.AmplitudeUncertainReason is string why ? why + " Treat this amplitude as a rough figure."
                : r.AmplitudeOneSidedNote);
        }
    }

    private static readonly IBrush Good = new ImmutableSolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80));
    private static readonly IBrush Fair = new ImmutableSolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));
    private static readonly IBrush Poor = new ImmutableSolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71));
    private static readonly IBrush Muted = new ImmutableSolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xAE));

    private static IBrush Grade(double value, double good, double fair) => value <= good ? Good : value <= fair ? Fair : Poor;

    private static string Deg(double a) => double.IsNaN(a) ? "—" : $"{a:0}°";

    private void UpdateScope(IWatchAnalyzer analyzer)
    {
        var plot = ScopePlot.Plot;
        plot.Clear();
        if (analyzer is TuningForkAnalyzer fork)
        {
            ShowForkLevels(fork);
            return;
        }
        PlotStyle.Labels(plot, "Average beat sound", "Time from first sound (ms)", "Envelope");
        var (tick, tock) = ((BeatAnalyzer)analyzer).GetLatestWaveforms();
        double max = new[] { tick, tock }.Where(w => w != null).SelectMany(w => w!.Envelope).DefaultIfEmpty(1).Max();
        foreach (var w in new[] { tick, tock })
        {
            if (w == null) continue;
            var xs = Enumerable.Range(0, w.Envelope.Length).Select(k => w.StartMs + k * w.SampleMs).ToArray();
            var ys = w.Envelope.Select(v => v / max + (w.IsTock ? -1.1 : 0)).ToArray();
            var s = plot.Add.ScatterLine(xs, ys, w.IsTock ? PlotStyle.Tock : PlotStyle.Tick);
            s.LegendText = w.IsTock ? "Tock" : "Tick";
            if (!double.IsNaN(w.ThirdSoundMs))
            {
                var line = plot.Add.VerticalLine(w.ThirdSoundMs, 1, w.IsTock ? PlotStyle.Tock : PlotStyle.Tick);
                line.LinePattern = SP.LinePattern.Dashed;
            }
        }
        plot.Add.VerticalLine(0, 1, PlotStyle.Marker);
        plot.Axes.AutoScale();
        ScopePlot.Refresh();
    }

    /// <summary>For a tuning fork: how clearly each harmonic of the hum stands out, the one followed highlighted.</summary>
    private void ShowForkLevels(TuningForkAnalyzer fork)
    {
        var plot = ScopePlot.Plot;
        PlotStyle.Labels(plot, "Tuning-fork hum by harmonic", "Harmonic (× fork frequency)", "Above background (dB)");
        var levels = fork.HarmonicLevelsDb();
        int? chosen = fork.Harmonic;
        var bars = levels.Select((db, i) => new SP.Bar
        {
            Position = i + 1,
            Value = Math.Max(db, 0),
            FillColor = chosen == i + 1 ? PlotStyle.Tick : PlotStyle.Line.WithAlpha(0.45),
            LineWidth = 0,
        }).ToList();
        plot.Add.Bars(bars);
        var line = plot.Add.HorizontalLine(10, 1, PlotStyle.Marker);
        line.LinePattern = SP.LinePattern.Dashed;
        plot.Axes.AutoScale();
        plot.Axes.SetLimitsY(0, Math.Max(20, levels.DefaultIfEmpty(0).Max() + 5));
        ScopePlot.Refresh();
    }

    private void HistoryKind_Checked(object? sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { IsChecked: true } && HistoryPlot != null) RebuildHistoryPlot();
    }

    private void RebuildHistoryPlot()
    {
        var plot = HistoryPlot.Plot;
        plot.Clear();
        var (ys, title, unit) = HistAmpRadio.IsChecked == true ? (_histAmp, "Amplitude", "degrees")
            : HistBeRadio.IsChecked == true ? (_histBe, "Beat error", "ms")
            : (_histRate, "Rate", "s/day");
        PlotStyle.ApplyDark(plot, title + " history", "Time (s)", unit);
        var s = plot.Add.Scatter(_histT, ys, PlotStyle.Line);
        s.MarkerSize = 3;
        plot.Axes.AutoScale();
        HistoryPlot.Refresh();
    }

    // ------------------------------------------------------------------ positions and report

    private async void Record_Click(object? sender, RoutedEventArgs e)
    {
        var result = _analyzer?.GetResult();
        if (result == null || _analyzer?.State != AnalyzerState.Locked)
        {
            await Dialogs.Info(this, "There is no stable measurement to record yet. Start the measurement and wait until rate, amplitude and beat error are shown.");
            return;
        }
        if (result.WindowSeconds < SelectedIntegration() * 0.8 &&
            !await Dialogs.Ask(this, $"Only {result.WindowSeconds:0} s of beats are averaged so far (window {SelectedIntegration():0} s). Record anyway?"))
            return;

        var position = (WatchPosition)((ComboBoxItem)PositionCombo.SelectedItem!).Tag!;
        _positions[position] = new PositionResult(position, result, DateTime.Now, RenderTraceImage());
        PositionsChanged();
        if (PositionCombo.SelectedIndex < PositionCombo.ItemCount - 1) PositionCombo.SelectedIndex++;
    }

    /// <summary>A light-themed copy of the current trace for printing.</summary>
    private byte[] RenderTraceImage()
    {
        var plot = new SP.Plot();
        PlotStyle.Labels(plot, "", "Time (s)", "Gain (ms)");
        var tick = plot.Add.Scatter(_tickX.ToArray(), _tickY.ToArray(), SP.Color.FromHex("#15803D"));
        var tock = plot.Add.Scatter(_tockX.ToArray(), _tockY.ToArray(), SP.Color.FromHex("#B45309"));
        foreach (var s in new[] { tick, tock }) { s.LineWidth = 0; s.MarkerSize = 3; }
        return plot.GetImageBytes(700, 320, SP.ImageFormat.Png);
    }

    private void UpdatePositions()
    {
        PositionsList.ItemsSource = _positions.Values.OrderBy(p => p.Position).Select(p => new PositionRow(
            p.Position, p.Position.Code(),
            p.Result.RateSecPerDay.ToString("+0.0;-0.0;0.0"),
            Deg(p.Result.Amplitude) + (double.IsNaN(p.Result.Amplitude) ? "" : p.Result.AmplitudeMark),
            p.Result.RateOnly ? "n/a" : $"{p.Result.BeatErrorMs:0.0} ms")).ToList();

        var s = ReportSummary.From(_positions.Values.ToList());
        PositionSummary.Text = s == null
            ? "Record the watch in each position you want in the report (all six for a full test)."
            : $"Mean {s.MeanRate:+0.0;-0.0;0.0} s/d · delta {s.RateDelta:0.0} s/d · max BE {ReportSummary.FormatBeatError(s.MaxBeatError)}"
              + (double.IsNaN(s.MeanAmplitude) ? "" : $" · mean amplitude {ReportSummary.FormatAmplitude(s.MeanAmplitude, s.MeanAmplitudeUncertain, s.MeanAmplitudeOneSided)}");

        bool saved = _savedSessionId != null;
        SaveSessionButton.IsEnabled = _positions.Count > 0 && SelectedWatch != null && !saved;
        RememberLevelButton.IsEnabled = SelectedWatch != null;
        SaveSessionButton.Content = saved ? "Saved to history ✓" : "Save to history";
        ToolTip.SetTip(SaveSessionButton, SelectedWatch == null
            ? "Choose a watch above (or add one with My watches…) to save measurements to its history"
            : $"Save the recorded positions as a measurement of {SelectedWatch.Name}");
    }

    /// <summary>The recorded positions changed, so they are no longer the session saved to history.</summary>
    private void PositionsChanged()
    {
        _savedSessionId = null;
        UpdatePositions();
    }

    private async void ClearPositions_Click(object? sender, RoutedEventArgs e)
    {
        if (_positions.Count == 0 || !await Dialogs.Ask(this, "Clear all recorded positions?")) return;
        _positions.Clear();
        PositionsChanged();
        PositionCombo.SelectedIndex = 0;
    }

    private void RemovePosition_Click(object? sender, RoutedEventArgs e)
    {
        if (PositionsList.SelectedItem is not PositionRow row) return;
        _positions.Remove(row.Position);
        PositionsChanged();
    }

    // ------------------------------------------------------------------ watches and history

    private const string NoWatch = "(no watch selected)";
    private long? _savedSessionId;

    private Watch? SelectedWatch => WatchCombo.SelectedItem as Watch;

    /// <summary>Fills the watch list; <paramref name="apply"/> also loads the selected watch's beat rate and lift angle.</summary>
    private void LoadWatches(long? selectId, bool apply)
    {
        _suppressEvents = true;
        var items = new List<object> { NoWatch };
        items.AddRange(_watches.GetWatches());
        WatchCombo.ItemsSource = items;
        var match = items.OfType<Watch>().FirstOrDefault(w => w.Id == selectId);
        WatchCombo.SelectedItem = (object?)match ?? NoWatch;
        _suppressEvents = false;
        ShowWatchDetails();
        if (apply && match != null) ApplyWatch(match);
        UpdatePositions();
    }

    private void WatchCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        _savedSessionId = null;
        ShowWatchDetails();
        if (SelectedWatch is { } w) ApplyWatch(w);
        UpdatePositions();
    }

    private void ShowWatchDetails()
    {
        var w = SelectedWatch;
        WatchDetails.Text = w == null
            ? "Pick one of your watches to save its measurements to its history, or measure without one."
            : string.Join(" · ", new[]
            {
                $"{w.Brand} {w.Model}".Trim(), w.Reference,
                w.SerialNumber.Length > 0 ? "S/N " + w.SerialNumber : "", w.MovementName,
            }.Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    /// <summary>Measures with the watch's own beat rate, lift angle and movement.</summary>
    private void ApplyWatch(Watch w)
    {
        _suppressEvents = true;
        var movement = _movementList.FirstOrDefault(m => m.Id == w.MovementId);
        MovementCombo.SelectedItem = (object?)movement ?? ManualMovement;
        MovementNotes.Text = movement?.Notes ?? w.MovementName;
        BphCombo.Text = FormatBph(w.Bph);
        LiftBox.Text = w.LiftAngle.ToString(CultureInfo.CurrentCulture);
        CoAxialBox.IsChecked = w.CoAxial || movement?.CoAxial == true;
        _suppressEvents = false;
        ApplySettingsChange(bphChanged: true);
        ApplyWatchLevels(w);
    }

    private async void OpenWatches_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new WatchesWindow(_watches, _movements, SelectedWatch?.Id, _db);
        await dialog.ShowDialog(this);
        if (dialog.ChosenWatch != null) LoadWatches(dialog.ChosenWatch.Id, apply: true);
        else if (dialog.Changed) LoadWatches(SelectedWatch?.Id, apply: true);
    }

    private async void SaveSession_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedWatch is not Watch w || _positions.Count == 0) return;
        TryReadSettings(out _, out double lift, out _);
        var session = new MeasurementSession
        {
            WatchId = w.Id,
            Date = _positions.Values.Min(p => p.RecordedAt),
            Bph = _positions.Values.First().Result.Bph,
            LiftAngle = lift,
            Notes = (NotesBox.Text ?? "").Trim(),
            Positions = _positions.Values.OrderBy(p => p.Position).ToList(),
        };
        try
        {
            _savedSessionId = _watches.SaveSession(session);
            RememberLevels(w); // the gain and trigger level that worked for this measurement
            StatusText.Text = $"Saved {session.Positions.Count} position{(session.Positions.Count == 1 ? "" : "s")} to the history of {w.Name}";
        }
        catch (Exception ex)
        {
            await Dialogs.Error(this, "Could not save the measurement:\n" + ex.Message);
        }
        UpdatePositions();
    }

    private async void Report_Click(object? sender, RoutedEventArgs e)
    {
        if (_positions.Count == 0)
        {
            await Dialogs.Info(this, "Record at least one position before creating a report.");
            return;
        }
        TryReadSettings(out _, out double lift, out _);
        var w = SelectedWatch;
        string? path = await Pickers.SaveFile(this, "Save the report", WatchesWindow.ReportFileName(w?.Name ?? "", DateTime.Now), "PDF document", "pdf");
        if (path == null) return;

        var data = new ReportData
        {
            WatchName = w?.Name ?? "",
            Brand = w?.Brand ?? "",
            Model = w?.Model ?? "",
            Reference = w?.Reference ?? "",
            SerialNumber = w?.SerialNumber ?? "",
            Owner = w?.Owner ?? "",
            Notes = (NotesBox.Text ?? "").Trim(),
            Movement = MovementCombo.SelectedItem is Movement m ? m.DisplayName
                : w is { MovementName.Length: > 0 } ? w.MovementName : "Manual entry",
            Bph = _positions.Values.First().Result.Bph,
            LiftAngle = lift,
            Date = _positions.Values.Min(p => p.RecordedAt),
            Positions = _positions.Values.ToList(),
        };
        if (w != null)
        {
            // Earlier sessions of this watch, not counting this one if it has already been saved.
            var earlier = _watches.GetSessions(w.Id).Where(s => s.Id != _savedSessionId).ToList();
            data.History = HistoryEntry.From(earlier);
            if (data.History.Count > 0 && ReportSummary.From(data.Positions) is { } current)
                data.HistoryChartPng = HistoryChart.RenderPng(
                    data.History.Select(h => (h.Date, h.Summary)).Append((data.Date, current)).ToList());
        }

        ReportButton.IsEnabled = false;
        await WatchesWindow.GenerateAndOpen(this, data, path);
        ReportButton.IsEnabled = true;
    }
}
