using System.Diagnostics;

namespace BRController.Core;

public enum EngineStatus { NoDevice, Stopped, WaitingForNeutral, WaitingForRoblox, Syncing, Driving, Emergency }

public sealed record EngineSnapshot(
    EngineStatus Status, string DeviceName, InputState? Input, LeverDemand Demand, HandleTarget Target,
    double HandlePower, double HandleBrake, IReadOnlyList<GameAction> Held, bool RobloxFocused, double PollsPerSecond,
    ScreenReading? Seen = null)
{
    public static readonly EngineSnapshot Empty =
        new(EngineStatus.NoDevice, "", null, default, default, 0, 0, [], false, 0);
}

public sealed record LogEntry(DateTime Time, string Kind, string Text)
{
    public string Stamp => Time.ToString("HH:mm:ss.fff");
}

/// <summary>Reads the controller, decides what the game should be told, and sends it, on its own thread.</summary>
public sealed class ControllerEngine : IDisposable
{
    private readonly IInputProvider _provider;
    private readonly Func<OutputMode, IOutputSink> _createSink;
    private readonly Func<bool> _robloxFocused;
    private readonly Thread _thread;
    private readonly CancellationTokenSource _stop = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _gate = new();

    // Shared with the UI thread, guarded by _gate.
    private readonly Queue<LogEntry> _log = new();
    private AppConfig _config;
    private bool _enabled, _syncRequested, _reopen, _rearm;
    private (GameAction Action, double From, double Until)? _test;

    // Owned by the engine thread.
    private readonly HandleDriver _driver = new();
    private readonly LeverReader _lever = new();
    private readonly HandleCorrector _corrector = new();
    private bool _gaveUpLogged;
    private IInputDevice? _device;
    private IOutputSink? _sink;
    private OutputMode _sinkMode;
    private bool _armed, _emergency, _syncButton, _focused;
    private double _nextOpen, _nextFocusCheck, _rateFrom;
    private int _polls;
    private double _rate;
    private InputState? _previous;
    private HashSet<GameAction> _held = [];
    private string _lastOpenError = "";

    /// <summary>Reads the in-game handle from the Roblox window.</summary>
    public ScreenWatcher Screen { get; }
    public SimulatedDevice Simulated { get; } = new();
    public EngineSnapshot Snapshot { get; private set; } = EngineSnapshot.Empty;

    /// <summary>Raised on the engine thread when output had to be stopped.</summary>
    public event Action<string>? Failed;

    public ControllerEngine(AppConfig config, IInputProvider provider,
        Func<OutputMode, IOutputSink>? createSink = null, Func<bool>? robloxFocused = null, IGameScreen? screen = null)
    {
        Screen = new(config, screen ?? new RobloxScreen());
        _config = config.Clone();
        _provider = provider;
        _createSink = createSink ?? CreateSink;
        _robloxFocused = robloxFocused ?? RobloxWindow.HasFocus;
        _thread = new Thread(Run) { IsBackground = true, Name = "Controller", Priority = ThreadPriority.AboveNormal };
    }

    public static IOutputSink CreateSink(OutputMode mode) => mode switch
    {
        OutputMode.DryRun => new DryRunSink(),
        _ when !OperatingSystem.IsWindows() => throw new InvalidOperationException("Sending input only works on Windows. Use the dry run output here."),
        OutputMode.Gamepad => VirtualPad.Create(),
        _ => new KeyboardSink(),
    };

    public void Launch()
    {
        Screen.Launch();
        _thread.Start();
    }

    public bool Enabled
    {
        get { lock (_gate) return _enabled; }
        set
        {
            lock (_gate)
            {
                if (_enabled == value) return;
                _enabled = value;
                _rearm = true;
                _test = null;
            }
            Log("app", value ? "Started" : "Stopped");
        }
    }

    public void Update(AppConfig config)
    {
        var next = config.Clone();
        Screen.Update(next);
        lock (_gate)
        {
            _reopen |= next.DeviceId != _config.DeviceId;
            // Anything that changes what a key press does to the handle makes the estimate worthless.
            _rearm |= next.DeviceId != _config.DeviceId || next.GameHandle != _config.GameHandle
                || next.Layout != _config.Layout || next.Output != _config.Output
                || next.Train.Name != _config.Train.Name
                || next.Train.PowerSteps != _config.Train.PowerSteps || next.Train.BrakeSteps != _config.Train.BrakeSteps
                || next.Train.PowerNotched != _config.Train.PowerNotched || next.Train.BrakeNotched != _config.Train.BrakeNotched;
            _config = next;
        }
    }

    public void RequestSync() { lock (_gate) _syncRequested = true; }

    /// <summary>Presses one action after a delay, leaving time to click into the game.</summary>
    public void Test(GameAction action, double delayMs = 3000, double pressMs = 150)
    {
        lock (_gate) _test = (action, Now + delayMs, Now + delayMs + pressMs);
        Log("test", $"{GameControls.Get(action).Title} in {delayMs / 1000:0.#} s");
    }

    public LogEntry[] ReadLog() { lock (_gate) return [.. _log]; }
    public void ClearLog() { lock (_gate) _log.Clear(); }

    private void Log(string kind, string text)
    {
        lock (_gate)
        {
            _log.Enqueue(new(DateTime.Now, kind, text));
            while (_log.Count > 300) _log.Dequeue();
        }
    }

    private double Now => _clock.Elapsed.TotalMilliseconds;

    private void Run()
    {
        using var timer = new HighResolutionTimer();
        while (!_stop.IsCancellationRequested)
        {
            try { Step(Now); }
            catch (Exception e)
            {
                // Sending failed: stop driving rather than leave the train doing something half-finished.
                CloseSink();
                lock (_gate) _enabled = false;
                Log("error", e.Message);
                Failed?.Invoke(e.Message);
            }
            Thread.Sleep(3);
        }
        CloseSink();
        _device?.Dispose();
    }

    private void Step(double now)
    {
        AppConfig config;
        bool enabled, sync, rearm, reopen;
        (GameAction Action, double From, double Until)? test;
        lock (_gate)
        {
            config = _config;
            enabled = _enabled;
            (sync, rearm, reopen, test) = (_syncRequested, _rearm, _reopen, _test);
            _syncRequested = _rearm = _reopen = false;
        }

        if (reopen) { CloseDevice(); _nextOpen = 0; }
        var input = Poll(config, now);
        if (input is null) rearm = true;
        if (rearm)
        {
            _armed = _emergency = false;
            _driver.Release(now);
        }
        if (now >= _nextFocusCheck)
        {
            _focused = _robloxFocused();
            _nextFocusCheck = now + 50;
        }

        var (demand, target) = input is null ? default : _lever.Update(config, input);
        LogInput(config, input);

        if (!enabled || _sinkMode != config.Output) CloseSink();
        if (enabled && _sink is null)
        {
            _sink = _createSink(config.Output);
            _sinkMode = config.Output;
        }

        var held = new HashSet<GameAction>();
        EngineStatus status;
        var allowed = _focused || !config.OnlyWhenRobloxFocused || config.Output == OutputMode.DryRun;
        if (input is null) status = EngineStatus.NoDevice;
        else if (!enabled) status = EngineStatus.Stopped;
        else status = Drive(config, input, demand, target, sync, allowed, now, held);

        if (enabled && allowed && test is { } t && now >= t.From)
        {
            if (now < t.Until) held.Add(t.Action);
            else lock (_gate) if (_test == test) _test = null;
        }

        _sink?.Apply(held, config);
        foreach (var a in held.Except(_held)) Log("press", Describe(a, config));
        foreach (var a in _held.Except(held)) Log("release", Describe(a, config));
        _held = held;

        Snapshot = new(status, _device?.Info.Name ?? "", input, demand, target,
            _driver.Power, _driver.Brake, [.. held], _focused, MeasureRate(now), Screen.Latest);
    }

    private EngineStatus Drive(AppConfig config, InputState input, LeverDemand demand, HandleTarget target,
        bool sync, bool allowed, double now, HashSet<GameAction> held)
    {
        var syncButton = config.SyncInput?.IsActive(input) == true;
        sync |= syncButton && !_syncButton;
        _syncButton = syncButton;

        if (!allowed)
        {
            _driver.Release(now);
            return EngineStatus.WaitingForRoblox;
        }

        foreach (var b in config.Buttons)
            if (b.Input.IsActive(input)) held.Add(b.Action);

        // The emergency brake works even before the lever has been armed.
        if (demand.Emergency || held.Contains(GameAction.EmergencyBrake))
        {
            if (!_emergency) _driver.Release(now);
            _emergency = true;
            held.Add(GameAction.EmergencyBrake);
            return EngineStatus.Emergency;
        }
        if (_emergency)
        {
            _emergency = false;
            _driver.Sync(config.Train, powerIsOff: true);
        }

        if (!_armed)
        {
            if (!demand.IsNeutralPower) return EngineStatus.WaitingForNeutral;
            _armed = true;
            _corrector.Reset();
            // With the handle in view there is no need to go to full brake to find it.
            if (Seen(config) is { AgeMs: < 300 } seen)
            {
                var (power, brake) = HandleCorrector.Steps(seen, config.Train);
                _driver.Place(power, brake);
                Log("screen", $"Handle is at {Position(power, brake)}");
            }
            else sync = true;
        }
        if (sync)
        {
            Log("sync", "Moving handle to full service brake");
            _driver.Release(now);
            _driver.Sync(config.Train);
        }

        if (_corrector.Check(now, Seen(config), _driver, target, config.Train))
            Log("screen", $"Corrected to {Position(_driver.Power, _driver.Brake)}");
        if (_corrector.GaveUp && !_gaveUpLogged) Log("screen", "The handle keeps showing something else. Ignoring the screen until the lever moves.");
        _gaveUpLogged = _corrector.GaveUp;

        if (_driver.Tick(now, target, config) is { } key) held.Add(key);
        return _driver.IsSyncing ? EngineStatus.Syncing : EngineStatus.Driving;
    }

    // In a dry run the in-game handle does not follow, so there is nothing to compare.
    private ScreenReading? Seen(AppConfig config) => config.Screen.Enabled && config.Output != OutputMode.DryRun ? Screen.Latest : null;

    private static string Position(double power, double brake) =>
        brake > 0.05 ? $"B{brake:0.#}" : power > 0.05 ? $"P{power:0.#}" : "N";

    private InputState? Poll(AppConfig config, double now)
    {
        if (_device is null)
        {
            if (config.DeviceId == "" || now < _nextOpen) return null;
            _nextOpen = now + 1000;
            try
            {
                _device = config.DeviceId == SimulatedDevice.DeviceInfo.Id ? Simulated : _provider.Open(config.DeviceId);
                _previous = null;
                _lastOpenError = "";
                Log("device", $"Connected: {_device.Info.Name}");
            }
            catch (Exception e)
            {
                if (e.Message != _lastOpenError) Log("device", e.Message);
                _lastOpenError = e.Message;
                return null;
            }
        }
        try
        {
            _polls++;
            return _device.Poll();
        }
        catch (Exception e)
        {
            Log("device", $"Lost connection to {_device.Info.Name}: {e.Message.Split('\n')[0].Trim()}");
            CloseDevice();
            _nextOpen = now + 1000;
            return null;
        }
    }

    private void LogInput(AppConfig config, InputState? input)
    {
        if (input is not null && _previous is { } before)
        {
            for (var i = 0; i < input.Buttons.Length; i++)
                if (input.Buttons[i] != before.Buttons[i])
                    Log("input", $"Button {i + 1} {(input.Buttons[i] ? "down" : "up")}");
            if (input.Hat != before.Hat) Log("input", input.Hat < 0 ? "D-pad centred" : $"D-pad {input.Hat}°");
        }
        _previous = input;
    }

    private static string Describe(GameAction action, AppConfig config)
    {
        var o = config.OutputFor(action);
        var via = config.Output == OutputMode.Gamepad && o.Pad != PadButton.None ? o.Pad.ToString() : $"key {o.Key}";
        return $"{GameControls.Get(action).Title}  ({via})";
    }

    private double MeasureRate(double now)
    {
        if (now - _rateFrom < 1000) return _rate;
        _rate = _polls * 1000 / (now - _rateFrom);
        (_polls, _rateFrom) = (0, now);
        return _rate;
    }

    private void CloseDevice() { _device?.Dispose(); _device = null; }

    private void CloseSink()
    {
        try { _sink?.Dispose(); } catch (Exception e) { Log("error", e.Message); }
        _sink = null;
    }

    public void Dispose()
    {
        _stop.Cancel();
        if (_thread.IsAlive) _thread.Join(2000);
        Screen.Dispose();
    }
}
