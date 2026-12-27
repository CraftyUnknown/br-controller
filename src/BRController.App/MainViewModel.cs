using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using BRController.Core;

namespace BRController.App;

public sealed class MainViewModel : Observable, IDisposable
{
    private static readonly IBrush Good = Brush.Parse("#4FC38A"), Warn = Brush.Parse("#FFC629"),
        Bad = Brush.Parse("#FF6B6B"), Idle = Brush.Parse("#93A4B2");

    private readonly string _path;
    private readonly IInputProvider _provider;
    private readonly DispatcherTimer _refresh, _save;
    private AppConfig _config;
    private bool _loading;
    private EngineSnapshot _snap = EngineSnapshot.Empty;
    private LogEntry? _lastLog;

    // An axis search or button capture in progress.
    private InputState? _learnFrom;
    private Action<InputState, InputState>? _learn;

    public ControllerEngine Engine { get; }

    public MainViewModel(IInputProvider provider, string path, IGameScreen? screen = null)
    {
        (_provider, _path) = (provider, path);
        _config = AppConfig.Load(path, out var warning);
        _message = warning ?? "";
        Engine = new(_config, provider, screen: screen);
        Engine.Failed += m => Dispatcher.UIThread.Post(() => { Message = m; Raise(nameof(IsRunning)); Raise(nameof(RunLabel)); });

        AxisMeters = [.. InputState.AxisNames.Select((n, i) => new AxisMeter(n, v => Engine.Simulated.SetAxis(i, v)))];
        ButtonLights = [.. Enumerable.Range(1, 32).Select(i => new ButtonLight(i, d => Engine.Simulated.SetButton(i - 1, d)))];
        ActionRows = [.. GameControls.All.Select(c => new ActionRow(this, c))];

        ToggleRun = new(() => { if (!IsRunning) Message = ""; Engine.Enabled = !Engine.Enabled; Raise(nameof(IsRunning)); Raise(nameof(RunLabel)); });
        Sync = new(Engine.RequestSync);
        Rescan = new(RefreshDevices);
        FindCombinedAxis = new(() => FindAxis("the power/brake lever", a => _config.Combined.Axis = a));
        FindThrottleAxis = new(() => FindAxis("the throttle lever", a => _config.Throttle.Axis = a));
        FindBrakeAxis = new(() => FindAxis("the brake lever", a => _config.Brake.Axis = a));
        SetBrakeEnd = Capture(() => _config.Combined.Axis, v => _config.Combined.BrakeEnd = v);
        SetNeutral = Capture(() => _config.Combined.Axis, v => _config.Combined.Neutral = v);
        SetPowerEnd = Capture(() => _config.Combined.Axis, v => _config.Combined.PowerEnd = v);
        SetThrottleZero = Capture(() => _config.Throttle.Axis, v => _config.Throttle.Zero = v);
        SetThrottleFull = Capture(() => _config.Throttle.Axis, v => _config.Throttle.Full = v);
        SetBrakeZero = Capture(() => _config.Brake.Axis, v => _config.Brake.Zero = v);
        SetBrakeFull = Capture(() => _config.Brake.Axis, v => _config.Brake.Full = v);
        LearnSync = new(() => Learn("the button that should re-sync the handle", i => { _config.SyncInput = i; Changed(nameof(SyncText)); }));
        ClearSync = new(() => { _config.SyncInput = null; Changed(nameof(SyncText)); });
        CancelLearn = new(StopLearning);
        AddTrain = new(() =>
        {
            var name = "New train";
            for (var n = 2; _config.Trains.Any(t => t.Name == name); n++) name = $"New train {n}";
            _config.Trains.Add(new() { Name = name });
            SelectTrain(name);
        });
        RemoveTrain = new(() =>
        {
            if (_config.Trains.Count < 2) return;
            _config.Trains.Remove(_config.Train);
            SelectTrain(_config.Trains[0].Name);
        });
        ResetOutputs = new(() =>
        {
            _config.Outputs = AppConfig.DefaultOutputs();
            Changed(null);
            foreach (var r in ActionRows) r.RaiseAll();
        });
        TakePicture = new(ShowPicture);
        StandardGauge = new(() =>
        {
            if (_config.GameHandle == GameHandle.Combined) _config.Screen.Combined = ScreenConfig.StandardCombined();
            else (_config.Screen.Brake, _config.Screen.Power) = (ScreenConfig.StandardBrake(), ScreenConfig.StandardPower());
            Changed(null);
        });
        SetGaugeFull = SetMark((g, bar) => g.Full = bar);
        SetGaugeOff = SetMark((g, bar) => g.Off = bar);
        SetGaugeBrake = SetMark((g, bar) => g.FullBrake = bar);
        ClearLog = new(() => { Engine.ClearLog(); LogText = ""; _lastLog = null; });

        _save = new(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => SaveNow()) { IsEnabled = false };
        _refresh = new(TimeSpan.FromMilliseconds(33), DispatcherPriority.Normal, (_, _) => Refresh());
        CheckDriver = new(() =>
        {
            _driverProblem = IsGamepadOutput ? VirtualPad.FindDriverProblem() : null;
            foreach (var p in new[] { nameof(IsGamepadOutput), nameof(DriverText), nameof(HasDriverProblem) }) Raise(p);
        });
        CheckDriver.Execute(null);
        RefreshDevices();
        Engine.Launch();
        _refresh.Start();
    }

    // --- navigation and status ---

    private int _page;
    public int Page { get => _page; set { if (!Set(ref _page, value)) return; Engine.Screen.Preview = IsScreen; foreach (var p in new[] { nameof(IsDrive), nameof(IsController), nameof(IsButtons), nameof(IsGame), nameof(IsScreen), nameof(IsDebug) }) Raise(p); } }
    public bool IsDrive => _page == 0;
    public bool IsController => _page == 1;
    public bool IsButtons => _page == 2;
    public bool IsGame => _page == 3;
    public bool IsScreen => _page == 4;
    public bool IsDebug => _page == 5;

    private string _message;
    public string Message { get => _message; set { if (Set(ref _message, value)) Raise(nameof(HasMessage)); } }
    public bool HasMessage => _message != "";

    public bool IsRunning => Engine.Enabled;
    public string RunLabel => IsRunning ? "Stop" : "Start";
    public Command ToggleRun { get; }
    public Command Sync { get; }

    public string StatusTitle => _snap.Status switch
    {
        EngineStatus.NoDevice => "No controller",
        EngineStatus.Stopped => "Stopped",
        EngineStatus.WaitingForNeutral => "Waiting for lever",
        EngineStatus.WaitingForRoblox => "Waiting for Roblox",
        EngineStatus.Syncing => "Syncing handle",
        EngineStatus.Driving => "Driving",
        _ => "Emergency brake",
    };
    public string StatusHint => _snap.Status switch
    {
        EngineStatus.NoDevice => "Connect a controller and pick it on the Controller page.",
        EngineStatus.Stopped => "Press Start, then switch to Roblox.",
        EngineStatus.WaitingForNeutral => "Bring the throttle back to neutral once.",
        EngineStatus.WaitingForRoblox => "Click into the Roblox window. Nothing is sent to other windows.",
        EngineStatus.Syncing => "Applying full brake so both handles start from a known position.",
        EngineStatus.Driving => "The in-game handle follows your lever.",
        _ => "Move the lever out of emergency to release it.",
    };
    public IBrush StatusBrush => _snap.Status switch
    {
        EngineStatus.Driving => Good,
        EngineStatus.Emergency => Bad,
        EngineStatus.NoDevice or EngineStatus.Stopped => Idle,
        _ => Warn,
    };

    // --- live values ---

    public double PowerPercent => _snap.Demand.Power * 100;
    public double BrakePercent => _snap.Demand.Brake * 100;
    public string LeverText => Position(_snap.Target.Power, _snap.Target.Brake, _snap.Demand.Emergency);
    public string HandleText => Position(InGame.Power, InGame.Brake, InGame.Emergency);
    public IBrush LeverBrush => PositionBrush(_snap.Target.Power, _snap.Target.Brake, _snap.Demand.Emergency);
    public IBrush HandleBrush => PositionBrush(InGame.Power, InGame.Brake, InGame.Emergency);
    public double HandlePowerPercent => InGame.Power * 100 / _config.Train.PowerSteps;
    public double HandleBrakePercent => InGame.Brake * 100 / _config.Train.BrakeSteps;
    public string HeldText => _snap.Held.Count == 0 ? "Nothing pressed" : string.Join("   ", _snap.Held.Select(a => $"{GameControls.Get(a).Title} [{OutputName(a)}]"));
    public string ConnectionText => _snap.DeviceName == "" ? "Not connected" : _snap.DeviceName;
    /// <summary>The screen is being used and the handle is in view.</summary>
    private bool IsSeen => _config.Screen.Enabled && _config.Output != OutputMode.DryRun && _snap.Seen is not null;
    /// <summary>The estimate while driving; before that, what the screen shows if it is being read.</summary>
    private (double Power, double Brake, bool Emergency) InGame
    {
        get
        {
            if (IsSeen && _snap.Status is not (EngineStatus.Driving or EngineStatus.Syncing or EngineStatus.Emergency)
                && _snap.Seen is { } seen)
            {
                var (power, brake) = HandleCorrector.Steps(seen, _config.Train);
                return (power, brake, seen.Emergency);
            }
            return (_snap.HandlePower, _snap.HandleBrake, _snap.Status == EngineStatus.Emergency);
        }
    }
    public string HandleTitle => IsSeen ? "In-game handle (checked on screen)" : "In-game handle (estimated)";
    public string SeenText => _snap.Seen is { } s && HandleCorrector.Steps(s, _config.Train) is var (power, brake) ? Position(power, brake, s.Emergency) : "–";
    public IBrush SeenBrush => _snap.Seen is { } s ? PositionBrush(s.Power, s.Brake, s.Emergency) : Idle;
    public string ScreenText => !_config.Screen.Enabled ? "Off" : _config.Output == OutputMode.DryRun ? "Not used in a dry run"
        : _snap.Seen is null ? Engine.Screen.Status : $"Shows {SeenText}";
    public string RateText => $"{_snap.PollsPerSecond:0} polls/s";
    public string FocusText => _snap.RobloxFocused ? "Roblox has focus" : "Roblox not in focus";
    public string TrainText => $"{_config.Train.Name}, {Describe(_config.Train.PowerSteps, _config.Train.PowerNotched)} power, {Describe(_config.Train.BrakeSteps, _config.Train.BrakeNotched)} brake";
    public string HatText => _snap.Input is { Hat: >= 0 } s ? $"D-pad {s.Hat}°" : "D-pad centred";

    private static string Describe(int steps, bool notched) => notched ? $"{steps}-notch" : "stepless";
    private static string Position(double power, double brake, bool emergency) =>
        emergency ? "EB" : brake > 0.05 ? $"B{brake:0.#}" : power > 0.05 ? $"P{power:0.#}" : "N";
    private static IBrush PositionBrush(double power, double brake, bool emergency) =>
        emergency ? Bad : brake > 0.05 ? Brush.Parse("#F2994A") : power > 0.05 ? Good : Brush.Parse("#E9EEF2");
    private string OutputName(GameAction a)
    {
        var o = _config.OutputFor(a);
        return _config.Output == OutputMode.Gamepad && o.Pad != PadButton.None ? o.Pad.ToString() : o.Key;
    }

    private void Refresh()
    {
        _snap = Engine.Snapshot;
        if (_learn is { } learn && _snap.Input is { } now)
        {
            if (_learnFrom is null) _learnFrom = now;
            else learn(_learnFrom, now);
        }
        foreach (var p in LiveProperties) Raise(p);
        ScanInBackground();
        if (_snap.Input is { } s)
        {
            for (var i = 0; i < AxisMeters.Count; i++) AxisMeters[i].Show(s.Axes[i]);
            for (var i = 0; i < ButtonLights.Count; i++) ButtonLights[i].Show(i < s.Buttons.Length && s.Buttons[i]);
            foreach (var r in ActionRows) r.Show(_snap.Held.Contains(r.Action));
        }
        if (IsScreen) ShowGauges();
        if (!IsDebug) return;
        var log = Engine.ReadLog();
        if (log.LastOrDefault() is { } last && !ReferenceEquals(last, _lastLog))
        {
            _lastLog = last;
            LogText = string.Join('\n', log.Reverse().Select(l => $"{l.Stamp}  {l.Kind,-8}{l.Text}"));
        }
    }

    private static readonly string[] LiveProperties =
    [
        nameof(StatusTitle), nameof(StatusHint), nameof(StatusBrush), nameof(PowerPercent), nameof(BrakePercent),
        nameof(LeverText), nameof(HandleText), nameof(LeverBrush), nameof(HandleBrush), nameof(HandlePowerPercent),
        nameof(HandleBrakePercent), nameof(HeldText), nameof(ConnectionText), nameof(RateText), nameof(FocusText),
        nameof(HatText), nameof(CombinedValue), nameof(ThrottleValue), nameof(BrakeValue),
        nameof(HandleTitle), nameof(SeenText), nameof(SeenBrush), nameof(ScreenText),
    ];

    // --- controller page ---

    public ObservableCollection<DeviceInfo> Devices { get; } = [];
    public Command Rescan { get; }

    public DeviceInfo? Device
    {
        get => Devices.FirstOrDefault(d => d.Id == _config.DeviceId);
        set
        {
            if (_loading || value is null || value.Id == _config.DeviceId) return;
            _config.DeviceId = value.Id;
            Message = _config.ApplyDevicePreset(value) ? $"Loaded the preset for {value.Name}." : "";
            Changed(null);
            foreach (var r in ActionRows) r.RaiseAll();
        }
    }

    private bool _scanning;
    private DateTime _nextScan;

    /// <summary>Notices controllers that are plugged in while none is connected.</summary>
    private async void ScanInBackground()
    {
        if (_scanning || _snap.Status != EngineStatus.NoDevice || DateTime.UtcNow < _nextScan) return;
        _scanning = true;
        try
        {
            var found = await Task.Run(_provider.List);
            if (!found.SequenceEqual(Devices.Where(d => d.Id != SimulatedDevice.DeviceInfo.Id))) ShowDevices(found);
        }
        catch (Exception) { /* Scan again reports the reason */ }
        _nextScan = DateTime.UtcNow.AddSeconds(2);
        _scanning = false;
    }

    private void RefreshDevices()
    {
        IReadOnlyList<DeviceInfo> found = [];
        try { found = _provider.List(); }
        catch (Exception e) { Message = $"Controllers could not be listed: {e.Message}"; }
        ShowDevices(found);
    }

    private void ShowDevices(IReadOnlyList<DeviceInfo> found)
    {
        _loading = true;
        Devices.Clear();
        foreach (var d in found) Devices.Add(d);
        if (Devices.All(d => d.Id != SimulatedDevice.DeviceInfo.Id)) Devices.Add(SimulatedDevice.DeviceInfo);
        _loading = false;

        // First run: take the only real controller. The virtual pad this app creates is not a candidate.
        var real = Devices.Where(d => d.Id != SimulatedDevice.DeviceInfo.Id && d.IsGameController && !d.IsVirtualXboxPad).ToList();
        if (_config.DeviceId == "" && real.Count == 1) Device = real[0];
        Raise(nameof(Device));
    }

    public bool IsCombinedLayout { get => _config.Layout == LeverLayout.Combined; set { if (value) SetLayout(LeverLayout.Combined); } }
    public bool IsSeparateLayout { get => _config.Layout == LeverLayout.Separate; set { if (value) SetLayout(LeverLayout.Separate); } }
    private void SetLayout(LeverLayout l) { _config.Layout = l; Changed(nameof(IsCombinedLayout)); Raise(nameof(IsSeparateLayout)); }

    public string[] AxisNames => InputState.AxisNames;
    public int CombinedAxis { get => _config.Combined.Axis; set { if (value >= 0) { _config.Combined.Axis = value; Changed(); } } }
    public int ThrottleAxis { get => _config.Throttle.Axis; set { if (value >= 0) { _config.Throttle.Axis = value; Changed(); } } }
    public int BrakeAxis { get => _config.Brake.Axis; set { if (value >= 0) { _config.Brake.Axis = value; Changed(); } } }
    public double CombinedValue => AxisValue(_config.Combined.Axis);
    public double ThrottleValue => AxisValue(_config.Throttle.Axis);
    public double BrakeValue => AxisValue(_config.Brake.Axis);
    private double AxisValue(int axis) => (_snap.Input?.Axis(axis) ?? 0) * 100;

    public string CombinedCalibration => $"Full brake {_config.Combined.BrakeEnd:P0}, neutral {_config.Combined.Neutral:P0}, full power {_config.Combined.PowerEnd:P0}";
    public string ThrottleCalibration => $"Off {_config.Throttle.Zero:P0}, full {_config.Throttle.Full:P0}";
    public string BrakeCalibration => $"Released {_config.Brake.Zero:P0}, far end {_config.Brake.Full:P0}";

    public Command FindCombinedAxis { get; }
    public Command FindThrottleAxis { get; }
    public Command FindBrakeAxis { get; }
    public Command SetBrakeEnd { get; }
    public Command SetNeutral { get; }
    public Command SetPowerEnd { get; }
    public Command SetThrottleZero { get; }
    public Command SetThrottleFull { get; }
    public Command SetBrakeZero { get; }
    public Command SetBrakeFull { get; }

    public decimal? Deadzone { get => Percent(_config.Deadzone); set { if (value is { } v) { _config.Deadzone = (double)v / 100; Changed(); } } }
    public decimal? FullServiceAt { get => Percent(_config.FullServiceAt); set { if (value is { } v) { _config.FullServiceAt = (double)v / 100; Changed(); } } }
    public decimal? EmergencyAt { get => Percent(_config.EmergencyAt); set { if (value is { } v) { _config.EmergencyAt = (double)v / 100; Changed(); } } }
    public bool EmergencyOnLever { get => _config.EmergencyOnLever; set { _config.EmergencyOnLever = value; Changed(); } }
    private static decimal Percent(double v) => (decimal)Math.Round(v * 100, 1);

    private Command Capture(Func<int> axis, Action<double> store) => new(() =>
    {
        if (_snap.Input is not { } s) { Message = "Connect a controller first."; return; }
        store(s.Axis(axis()));
        Changed(nameof(CombinedCalibration));
        Raise(nameof(ThrottleCalibration));
        Raise(nameof(BrakeCalibration));
    });

    private void FindAxis(string lever, Action<int> store) => StartLearning($"Move {lever} through its full travel.", (from, now) =>
    {
        var best = Enumerable.Range(0, now.Axes.Length).MaxBy(i => Math.Abs(now.Axes[i] - from.Axes[i]));
        if (Math.Abs(now.Axes[best] - from.Axes[best]) < 0.3) return;
        store(best);
        StopLearning();
        Changed(null);
    });

    // --- learning ---

    private string _learnText = "";
    public string LearnText { get => _learnText; private set { if (Set(ref _learnText, value)) Raise(nameof(IsLearning)); } }
    public bool IsLearning => _learnText != "";
    public Command CancelLearn { get; }

    public void Learn(string what, Action<InputRef> store) => StartLearning($"Press {what}.", (from, now) =>
    {
        if (InputRef.Detect(from, now, _config.LeverAxes) is not { } input) return;
        StopLearning();
        store(input);
    });

    private void StartLearning(string text, Action<InputState, InputState> step)
    {
        if (_snap.Input is null) { Message = "Connect a controller first."; return; }
        (_learnFrom, _learn, LearnText) = (null, step, text);
    }

    private void StopLearning() => (_learnFrom, _learn, LearnText) = (null, null, "");

    // --- buttons page ---

    public IReadOnlyList<ActionRow> ActionRows { get; }
    public string SyncText => _config.SyncInput?.ToString() ?? "Not set";
    public Command LearnSync { get; }
    public Command ClearSync { get; }
    public Command ResetOutputs { get; }

    internal AppConfig Config => _config;

    // --- game page ---

    public IReadOnlyList<string> TrainNames => [.. _config.Trains.Select(t => t.Name)];
    public string? SelectedTrain
    {
        get => _config.Train.Name;
        set { if (value is not null && value != _config.TrainName) SelectTrain(value); }
    }
    private void SelectTrain(string name) { _config.TrainName = name; Changed(null); }
    public Command AddTrain { get; }
    public Command RemoveTrain { get; }

    public string TrainName
    {
        get => _config.Train.Name;
        set
        {
            var name = value.Trim();
            if (name == "" || _config.Trains.Any(t => t.Name == name)) return;
            _config.Train.Name = name;
            SelectTrain(name);
        }
    }
    public decimal? PowerSteps { get => _config.Train.PowerSteps; set => EditTrain(value, (t, v) => t.PowerSteps = v); }
    public decimal? BrakeSteps { get => _config.Train.BrakeSteps; set => EditTrain(value, (t, v) => t.BrakeSteps = v); }
    public decimal? PowerTravelMs { get => _config.Train.PowerTravelMs; set => EditTrain(value, (t, v) => t.PowerTravelMs = v); }
    public decimal? BrakeTravelMs { get => _config.Train.BrakeTravelMs; set => EditTrain(value, (t, v) => t.BrakeTravelMs = v); }
    public bool PowerNotched { get => _config.Train.PowerNotched; set { _config.Train.PowerNotched = value; Changed(); Raise(nameof(PowerStepless)); Raise(nameof(TrainText)); } }
    public bool BrakeNotched { get => _config.Train.BrakeNotched; set { _config.Train.BrakeNotched = value; Changed(); Raise(nameof(BrakeStepless)); Raise(nameof(TrainText)); } }
    public bool PowerStepless => !PowerNotched;
    public bool BrakeStepless => !BrakeNotched;
    private void EditTrain(decimal? value, Action<TrainProfile, int> store)
    {
        if (value is not { } v) return;
        store(_config.Train, (int)v);
        Changed(nameof(TrainText));
    }

    public IReadOnlyList<Choice<GameHandle>> Handles { get; } =
        [new(GameHandle.Combined, "One handle (W/S does power and brake)"), new(GameHandle.TwoHandle, "Two handles (W/S power, A/D brake)")];
    public Choice<GameHandle>? Handle { get => Handles.First(h => h.Value == _config.GameHandle); set { if (value is not null) { _config.GameHandle = value.Value; Changed(null); } } }

    public IReadOnlyList<Choice<OutputMode>> Outputs { get; } =
        [new(OutputMode.Keyboard, "Keyboard (no driver needed)"), new(OutputMode.Gamepad, "Virtual Xbox 360 pad (needs ViGEmBus)"), new(OutputMode.DryRun, "Dry run (send nothing)")];
    public Choice<OutputMode>? Output { get => Outputs.First(o => o.Value == _config.Output); set { if (value is not null) { _config.Output = value.Value; Changed(); CheckDriver.Execute(null); } } }

    public bool IsGamepadOutput => _config.Output == OutputMode.Gamepad;
    private string? _driverProblem;
    public string DriverText => _driverProblem ?? "The ViGEmBus driver is ready.";
    public bool HasDriverProblem => _driverProblem is not null;
    public Command CheckDriver { get; }
    public Command GetDriver { get; } = new(() =>
        Process.Start(new ProcessStartInfo("https://github.com/nefarius/ViGEmBus/releases/latest") { UseShellExecute = true }));

    public IReadOnlyList<Choice<KeyMode>> KeyModes { get; } =
        [new(KeyMode.ScanCode, "By key position (US layout)"), new(KeyMode.VirtualKey, "By key letter")];
    public Choice<KeyMode>? KeyMatching { get => KeyModes.First(k => k.Value == _config.KeyMode); set { if (value is not null) { _config.KeyMode = value.Value; Changed(); } } }

    public bool OnlyWhenRobloxFocused { get => _config.OnlyWhenRobloxFocused; set { _config.OnlyWhenRobloxFocused = value; Changed(); } }
    public decimal? TapMs { get => _config.TapMs; set { if (value is { } v) { _config.TapMs = (int)v; Changed(); } } }
    public decimal? GapMs { get => _config.GapMs; set { if (value is { } v) { _config.GapMs = (int)v; Changed(); } } }

    // --- screen page ---

    public bool ReadScreen { get => _config.Screen.Enabled; set { _config.Screen.Enabled = value; Changed(); } }
    public string ScreenStatus => Engine.Screen.Status;
    public bool IsOneHandle => _config.GameHandle == GameHandle.Combined;
    public bool IsTwoHandles => !IsOneHandle;

    private bool _markPower;
    public bool MarkPower { get => _markPower; set { if (Set(ref _markPower, value)) { Raise(nameof(MarkBrake)); Raise(nameof(GaugeBox)); } } }
    public bool MarkBrake { get => !_markPower; set => MarkPower = !value; }
    private int GaugeIndex => IsTwoHandles && _markPower ? 1 : 0;
    private Gauge Gauge => IsOneHandle ? _config.Screen.Combined : _markPower ? _config.Screen.Power : _config.Screen.Brake;

    public Command TakePicture { get; }
    public Command StandardGauge { get; }
    public Command SetGaugeFull { get; }
    public Command SetGaugeOff { get; }
    public Command SetGaugeBrake { get; }

    private Bitmap? _picture;
    public Bitmap? Picture { get => _picture; private set { var old = _picture; if (Set(ref _picture, value)) { Raise(nameof(HasPicture)); old?.Dispose(); } } }
    public bool HasPicture => _picture is not null;

    /// <summary>The marked box in pixels of the picture.</summary>
    public Rect GaugeBox
    {
        get
        {
            if (_picture is not { } p) return default;
            // Until it is moved, the standard box may be scaled to the window; show the one really in use.
            var boxes = Engine.Screen.Boxes;
            var b = Gauge.IsStandard && GaugeIndex < boxes.Count && boxes.Count == (IsOneHandle ? 1 : 2)
                ? boxes[GaugeIndex] : Gauge.In(p.PixelSize.Width, p.PixelSize.Height);
            return new(b.X, b.Y, b.Width, b.Height);
        }
        set
        {
            if (_picture is not { } p) return;
            Gauge.MoveTo(new((int)value.X, (int)value.Y, (int)value.Width, (int)value.Height), p.PixelSize.Width, p.PixelSize.Height);
            // Both gauges are looked for at the same scale, so the other one is no longer standard either.
            if (IsTwoHandles) (_config.Screen.Brake.IsStandard, _config.Screen.Power.IsStandard) = (false, false);
            Changed();
        }
    }

    private async void ShowPicture()
    {
        ScreenImage? image = null;
        try { image = await Task.Run(Engine.Screen.TakePicture); }
        catch (Exception e) { Message = $"No picture could be taken: {e.Message}"; return; }
        Message = image is null ? "The Roblox window was not found or is minimised." : "";
        if (image is null) return;
        Picture = ToBitmap(image);
        Raise(nameof(GaugeBox));
    }

    private Command SetMark(Action<Gauge, double> store) => new(() =>
    {
        var bars = Engine.Screen.Bars;
        if (GaugeIndex >= bars.Count || bars[GaugeIndex] is not { } bar) { Message = "The handle bar is not visible on the gauge."; return; }
        Message = "";
        store(Gauge, bar);
        Changed(null);
    });

    private IReadOnlyList<ScreenImage> _shown = [];
    public ObservableCollection<Bitmap> GaugeImages { get; } = [];

    private void ShowGauges()
    {
        Raise(nameof(ScreenStatus));
        var images = Engine.Screen.Images;
        if (ReferenceEquals(images, _shown)) return;
        _shown = images;
        Raise(nameof(GaugeBox)); // the watcher picks the scale
        var old = GaugeImages.ToList();
        GaugeImages.Clear();
        foreach (var i in images) GaugeImages.Add(ToBitmap(i));
        foreach (var o in old) o.Dispose();
    }

    private static WriteableBitmap ToBitmap(ScreenImage image)
    {
        var bitmap = new WriteableBitmap(new PixelSize(image.Width, image.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var target = bitmap.Lock();
        for (var y = 0; y < image.Height; y++)
            Marshal.Copy(image.Bgra, y * image.Width * 4, target.Address + y * target.RowBytes, image.Width * 4);
        return bitmap;
    }

    // --- debug page ---

    public IReadOnlyList<AxisMeter> AxisMeters { get; }
    public IReadOnlyList<ButtonLight> ButtonLights { get; }
    public bool IsSimulated => _config.DeviceId == SimulatedDevice.DeviceInfo.Id;
    public Command ClearLog { get; }
    public string DiagnosticsText() => Diagnostics.Report(_provider);
    private string _logText = "";
    public string LogText { get => _logText; private set => Set(ref _logText, value); }

    // --- saving ---

    /// <summary>Applies an edit to the running engine and saves it shortly after. Null refreshes every field.</summary>
    internal void Changed([System.Runtime.CompilerServices.CallerMemberName] string? property = null)
    {
        Engine.Update(_config);
        _save.Stop();
        _save.Start();
        Raise(property);
    }

    private void SaveNow()
    {
        _save.Stop();
        try { _config.Save(_path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message = $"Settings could not be saved: {e.Message}"; }
    }

    public void Dispose()
    {
        _refresh.Stop();
        if (_save.IsEnabled) SaveNow();
        Engine.Dispose();
        (_provider as IDisposable)?.Dispose();
    }
}

/// <summary>One game action: which controller button triggers it and what is sent to the game.</summary>
public sealed class ActionRow : Observable
{
    private readonly MainViewModel _owner;
    private readonly GameControl _control;
    private bool _active;

    public ActionRow(MainViewModel owner, GameControl control)
    {
        (_owner, _control) = (owner, control);
        Learn = new(() => owner.Learn($"the button for {control.Title.ToLowerInvariant()}", input =>
        {
            // A physical button does one thing.
            owner.Config.Buttons.RemoveAll(b => b.Input == input || b.Action == Action);
            owner.Config.Buttons.Add(new() { Input = input, Action = Action });
            owner.Changed(null);
            foreach (var r in owner.ActionRows) r.RaiseAll();
        }));
        Clear = new(() => { owner.Config.Buttons.RemoveAll(b => b.Action == Action); owner.Changed(null); RaiseAll(); });
        Test = new(() => owner.Engine.Test(Action));
    }

    public GameAction Action => _control.Action;
    public string Title => _control.Title;
    /// <summary>Handle movements come from the lever; a button would upset the position estimate.</summary>
    public bool IsLever => Action is GameAction.ThrottleUp or GameAction.ThrottleDown or GameAction.BrakeApply or GameAction.BrakeRelease;
    public bool CanBind => !IsLever;
    public string InputText => IsLever ? "Lever" : _owner.Config.Buttons.FirstOrDefault(b => b.Action == Action)?.Input.ToString() ?? "Not set";

    public string[] KeyNames { get; } = [.. Keys.All.Keys];
    public PadButton[] PadNames { get; } = Enum.GetValues<PadButton>();
    public string? Key { get => _owner.Config.OutputFor(Action).Key; set { if (value is not null) { _owner.Config.OutputFor(Action).Key = value; _owner.Changed(null); } } }
    public PadButton Pad { get => _owner.Config.OutputFor(Action).Pad; set { _owner.Config.OutputFor(Action).Pad = value; _owner.Changed(null); } }

    public Command Learn { get; }
    public Command Clear { get; }
    public Command Test { get; }

    public bool IsActive { get => _active; private set => Set(ref _active, value); }
    public void Show(bool active) => IsActive = active;
    public void RaiseAll() => Raise("");
}

public sealed class AxisMeter(string name, Action<double> simulate) : Observable
{
    private double _value;
    public string Name { get; } = name;
    public string Text => $"{_value * 100,5:0.0}%  {_value * 65535,5:0}";
    public double Value { get => _value; set { if (Set(ref _value, value)) { Raise(nameof(Text)); simulate(value); } } }
    public void Show(double value) { if (Set(ref _value, value, nameof(Value))) Raise(nameof(Text)); }
}

public sealed class ButtonLight(int number, Action<bool> simulate) : Observable
{
    private bool _down;
    public int Number { get; } = number;
    public bool IsDown { get => _down; set { if (Set(ref _down, value)) simulate(value); } }
    public void Show(bool down) => Set(ref _down, down, nameof(IsDown));
}
