using BRController.Core;

namespace BRController.Tests;

public class EngineTests
{
    private sealed class RecordingSink : IOutputSink
    {
        public volatile HashSet<GameAction> Held = [];
        public readonly HashSet<GameAction> Seen = [];
        public void Apply(IReadOnlySet<GameAction> held, AppConfig config)
        {
            Held = [.. held];
            lock (Seen) Seen.UnionWith(held);
        }
        public bool Saw(GameAction a) { lock (Seen) return Seen.Contains(a); }
        public void Dispose() => Held = [];
    }

    private readonly RecordingSink _sink = new();
    private volatile bool _focused = true;

    private ControllerEngine Start()
    {
        var c = new AppConfig { DeviceId = SimulatedDevice.DeviceInfo.Id };
        c.Buttons.Add(new() { Input = new(InputKind.Button, 0), Action = GameAction.AwsAcknowledge });
        var e = new ControllerEngine(c, new EmptyProvider(), _ => _sink, () => _focused);
        e.Simulated.SetAxis(0, 0);
        e.Simulated.SetAxis(1, 0);
        e.Launch();
        return _engine = e;
    }

    private ControllerEngine? _engine;

    private void Until(Func<bool> condition) => Assert.True(SpinWait.SpinUntil(condition, 5000),
        $"Status {_engine?.Snapshot.Status}. Log:\n{string.Join('\n', _engine?.ReadLog().Select(l => $"{l.Stamp} {l.Kind} {l.Text}") ?? [])}");

    [Fact]
    public void Waits_for_neutral_then_syncs_then_drives()
    {
        using var e = Start();
        e.Simulated.SetAxis(0, 1);
        e.Enabled = true;
        Until(() => e.Snapshot.Status == EngineStatus.WaitingForNeutral);
        Assert.Empty(_sink.Seen);
        e.Simulated.SetAxis(0, 0);
        Until(() => _sink.Saw(GameAction.ThrottleDown));
        Until(() => e.Snapshot.Status == EngineStatus.Driving && e.Snapshot.HandleBrake == 0);
        e.Simulated.SetAxis(0, 1);
        Until(() => e.Snapshot.HandlePower == 4);
    }

    [Fact]
    public void Emergency_brake_is_held_and_released()
    {
        using var e = Start();
        e.Enabled = true;
        e.Simulated.SetAxis(1, 1);
        Until(() => _sink.Held.SetEquals([GameAction.EmergencyBrake]));
        e.Simulated.SetAxis(1, 0);
        Until(() => !_sink.Held.Contains(GameAction.EmergencyBrake));
        Until(() => e.Snapshot.Status == EngineStatus.Driving);
    }

    [Fact]
    public void Nothing_is_sent_while_roblox_is_in_the_background()
    {
        using var e = Start();
        _focused = false;
        e.Enabled = true;
        e.Simulated.SetButton(0, true);
        Until(() => e.Snapshot.Status == EngineStatus.WaitingForRoblox);
        Thread.Sleep(100);
        Assert.Empty(_sink.Held);
        _focused = true;
        Until(() => _sink.Held.Contains(GameAction.AwsAcknowledge));
        _focused = false;
        Until(() => _sink.Held.Count == 0);
    }
}
