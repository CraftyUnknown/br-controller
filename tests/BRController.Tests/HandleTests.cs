using BRController.Core;

namespace BRController.Tests;

/// <summary>Stand-in for the game: moves its handles from held keys the way British Railway does.</summary>
sealed class FakeGame(TrainProfile train, GameHandle handle)
{
    public double Power, Brake;
    private GameAction? _key;
    private bool _used;

    public void Hold(GameAction? key, double ms)
    {
        var pressed = key != _key;
        _key = key;
        if (pressed) _used = false;
        if (key is not { } k || _used) return;
        switch (k)
        {
            case GameAction.ThrottleUp when Brake > 0 && handle == GameHandle.Combined: MoveBrake(-1); break;
            case GameAction.ThrottleUp: MovePower(1); break;
            case GameAction.ThrottleDown when Power > 0 || handle == GameHandle.TwoHandle: MovePower(-1); break;
            case GameAction.ThrottleDown: MoveBrake(1); break;
            case GameAction.BrakeApply: MoveBrake(1); break;
            case GameAction.BrakeRelease: MoveBrake(-1); break;
        }
        void MovePower(int d) => Power = Math.Clamp(Power + d * Amount(train.PowerNotched, train.PowerSteps, train.PowerTravelMs), 0, train.PowerSteps);
        void MoveBrake(int d) => Brake = Math.Clamp(Brake + d * Amount(train.BrakeNotched, train.BrakeSteps, train.BrakeTravelMs), 0, train.BrakeSteps);
        double Amount(bool notched, int steps, int travel)
        {
            if (!notched) return ms * steps / travel;
            _used = true; // a notch takes the whole key press
            return pressed ? 1 : 0;
        }
    }
}

public class HandleTests
{
    private const double Dt = 4;
    private double _now;

    private void Run(HandleDriver d, FakeGame g, AppConfig c, HandleTarget t, double ms = 4000)
    {
        for (var end = _now + ms; _now < end; _now += Dt) g.Hold(d.Tick(_now, t, c), Dt);
    }

    private static void AssertAt(FakeGame g, TrainProfile p, HandleTarget t)
    {
        Assert.InRange(g.Power, t.Power - (p.PowerNotched ? 0.001 : 0.35), t.Power + (p.PowerNotched ? 0.001 : 0.35));
        Assert.InRange(g.Brake, t.Brake - (p.BrakeNotched ? 0.001 : 0.35), t.Brake + (p.BrakeNotched ? 0.001 : 0.35));
    }

    public static TheoryData<string, GameHandle> AllTrains()
    {
        var data = new TheoryData<string, GameHandle>();
        foreach (var t in TrainProfile.Defaults())
            foreach (var h in Enum.GetValues<GameHandle>()) data.Add(t.Name, h);
        return data;
    }

    [Theory, MemberData(nameof(AllTrains))]
    public void Reaches_every_position_from_an_unknown_start(string train, GameHandle handle)
    {
        var c = new AppConfig { TrainName = train, GameHandle = handle };
        var p = c.Train;
        foreach (var (power, brake) in new[] { (0.0, 0.0), (p.PowerSteps, 0), (0, p.BrakeSteps) })
        {
            var g = new FakeGame(p, handle) { Power = power, Brake = brake };
            var d = new HandleDriver();
            d.Tick(_now, new(0, 0), c);
            d.Sync(p);
            Run(d, g, c, new(0, 0));
            AssertAt(g, p, new(0, 0));
            foreach (var t in new HandleTarget[] { new(p.PowerSteps, 0), new(1, 0), new(0, p.BrakeSteps), new(0, 1), new(2, 0), new(0, 0) })
            {
                Run(d, g, c, t);
                AssertAt(g, p, t);
            }
        }
    }

    [Fact]
    public void Follows_the_latest_target_instead_of_queueing_old_ones()
    {
        var c = new AppConfig { TrainName = "Class 90" };
        var g = new FakeGame(c.Train, GameHandle.Combined);
        var d = new HandleDriver();
        Run(d, g, c, new(7, 0), 250);
        Run(d, g, c, new(0, 8), 2500);
        AssertAt(g, c.Train, new(0, 8));
        Run(d, g, c, new(3, 0), 2500);
        AssertAt(g, c.Train, new(3, 0));
    }

    [Fact]
    public void Full_brake_corrects_a_drifted_estimate()
    {
        var c = new AppConfig();
        var g = new FakeGame(c.Train, GameHandle.Combined);
        var d = new HandleDriver();
        Run(d, g, c, new(0, 4));
        g.Brake -= 1.5; // lag swallowed part of a key press
        Run(d, g, c, new(0, 8));
        Assert.Equal(8, g.Brake);
        Run(d, g, c, new(0, 4));
        AssertAt(g, c.Train, new(0, 4));
    }

    [Fact]
    public void Never_presses_power_while_the_brake_is_on()
    {
        var c = new AppConfig { TrainName = "Class 170" };
        var d = new HandleDriver();
        var g = new FakeGame(c.Train, GameHandle.Combined);
        Run(d, g, c, new(0, 4));
        for (var end = _now + 3000; _now < end; _now += Dt)
        {
            g.Hold(d.Tick(_now, new(7, 0), c), Dt);
            Assert.False(g.Power > 0 && g.Brake > 0);
        }
        AssertAt(g, c.Train, new(7, 0));
    }
}

public class LeverTests
{
    private static InputState Axis(int index, double value)
    {
        var axes = Enumerable.Repeat(0.5, 8).ToArray();
        axes[index] = value;
        return new(axes, new bool[32], -1);
    }

    [Fact]
    public void Zuiki_preset_reads_every_detent()
    {
        var c = new AppConfig();
        Assert.True(c.ApplyDevicePreset(new("", "One Handle MasCon", 0x33DD, 1)));
        c.TrainName = "Class 350";
        // Axis readings published by BRMascon, from B8 to P5.
        int[] raw = [31482, 27884, 24542, 20944, 17346, 14006, 10408, 6810, 0, -8096, -14264, -20176, -26344, -32768];
        int[] expected = [-8, -7, -6, -5, -4, -3, -2, -1, 0, 1, 2, 3, 4, 5];
        for (var i = 0; i < raw.Length; i++)
        {
            var (demand, t) = new LeverReader().Update(c, Axis(1, (32767 - raw[i]) / 65535.0));
            Assert.Equal(expected[i], t.Power - t.Brake);
            Assert.False(demand.Emergency);
        }
        Assert.True(LeverReader.Read(c, Axis(1, 0)).Emergency);
    }

    [Fact]
    public void Reversed_axis_works_through_calibration()
    {
        var c = new AppConfig { Layout = LeverLayout.Combined, Combined = new() { Axis = 0, BrakeEnd = 1, Neutral = 0.6, PowerEnd = 0.1 } };
        Assert.Equal(1, LeverReader.Read(c, Axis(0, 0.1)).Power);
        Assert.Equal(0, LeverReader.Read(c, Axis(0, 0.6)).Power);
        Assert.Equal(1, LeverReader.Read(c, Axis(0, 0.97)).Brake);
    }

    [Fact]
    public void Noise_between_two_steps_does_not_flicker()
    {
        var c = new AppConfig { TrainName = "Class 90", EmergencyOnLever = false, Brake = new() { Axis = 1, Zero = 0, Full = 1 } };
        var r = new LeverReader();
        var seen = new HashSet<int>();
        for (var i = 0; i < 100; i++)
        {
            var s = Axis(0, 0.08 + 0.9 * 3.5 / 7 + (i % 2 == 0 ? 0.004 : -0.004));
            s.Axes[1] = 0;
            seen.Add(r.Update(c, s).Target.Power);
        }
        Assert.Single(seen);
    }

    [Fact]
    public void Braking_wins_when_both_levers_are_forward()
    {
        var c = new AppConfig();
        var s = Axis(0, 1);
        s.Axes[1] = 0.5;
        var t = new LeverReader().Update(c, s).Target;
        Assert.Equal(0, t.Power);
        Assert.True(t.Brake > 0);
    }

    [Fact]
    public void Config_survives_a_round_trip()
    {
        var c = new AppConfig { DeviceId = "x", Output = OutputMode.Gamepad, SyncInput = new(InputKind.Button, 4) };
        c.Buttons.Add(new() { Input = new(InputKind.AxisHigh, 2), Action = GameAction.HornHigh });
        Assert.Equal(c.Serialise(), c.Clone().Serialise());
    }
}
