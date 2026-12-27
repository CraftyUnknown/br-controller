using System.Diagnostics;
using BRController.Core;

namespace BRController.Tests;

/// <summary>Draws the game's handle gauge over a noisy background, at the measured positions.</summary>
sealed class FakeScreen : IGameScreen
{
    public volatile bool Visible = true;
    public Func<(double Power, double Brake, bool Emergency)> Handle = () => (0, 0, false);
    public bool Two;
    public int Width = 1920, Height = 1080;
    public double Scale = 1;

    public (int Width, int Height)? Size() => (Width, Height);

    public ScreenImage? Grab(PixelBox box)
    {
        var pixels = new byte[box.Width * box.Height * 4];
        var (power, brake, emergency) = Handle();
        var random = new Random(1);
        void Set(double x, double y, byte r, byte g, byte b)
        {
            var (px, py) = ((int)x - box.X, (int)y - box.Y);
            if (px < 0 || py < 0 || px >= box.Width || py >= box.Height) return;
            var i = (py * box.Width + px) * 4;
            (pixels[i], pixels[i + 1], pixels[i + 2]) = (b, g, r);
        }
        void Fill(double x, double y, double w, double h, byte r, byte g, byte b)
        {
            for (var yy = 0.0; yy < h * Scale; yy++)
                for (var xx = 0.0; xx < w * Scale; xx++)
                    Set(Width / 2.0 + x * Scale + xx, Height + y * Scale + yy, r, g, b);
        }
        random.NextBytes(pixels);
        for (var i = 0; i < pixels.Length; i++) pixels[i] = (byte)(60 + pixels[i] / 4);
        if (!Visible) return new(box.Width, box.Height, pixels);

        if (!Two)
        {
            Fill(130, -126, 18, 115, 25, 25, 30);
            Fill(80, -28, 6, 2, 220, 40, 40); // part of the red "E-" label
            var y = emergency ? 0.883 : brake > 0 ? 0.49 + brake * (0.804 - 0.49) : 0.49 - power * 0.4;
            Fill(131, -126 + y * 115 - 3, 16, 6, 210, 40, 40);
        }
        else
        {
            Fill(75, -126, 18, 115, 25, 25, 30);
            Fill(76, -126 + (emergency ? 0.12 : 0.89 - brake * 0.62) * 115 - 3, 16, 6, 210, 40, 40);
            Fill(155, -126, 18, 115, 25, 25, 30);
            Fill(155, -126 + (0.89 - power * 0.77) * 115 - 3, 18, 6, 150, 150, 150);
        }
        return new(box.Width, box.Height, pixels);
    }
}

public class ScreenTests
{
    private static ScreenReading? Read(FakeScreen screen, AppConfig? config = null)
    {
        config ??= new AppConfig();
        config.GameHandle = screen.Two ? GameHandle.TwoHandle : GameHandle.Combined;
        config.Screen.Enabled = true;
        using var w = new ScreenWatcher(config, screen);
        w.Launch();
        SpinWait.SpinUntil(() => w.Latest is not null || w.Status.StartsWith("No handle"), 3000);
        return w.Latest;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reads_every_notch(bool two)
    {
        foreach (var steps in new[] { 3, 4, 7, 8 })
            for (var i = -steps; i <= steps; i++)
            {
                var (power, brake) = (Math.Max(0, i) / (double)steps, Math.Max(0, -i) / (double)steps);
                var r = Read(new() { Two = two, Handle = () => (power, brake, false) });
                Assert.NotNull(r);
                Assert.Equal((Math.Max(0, i), Math.Max(0, -i)), ((int)Math.Round(r.Power * steps), (int)Math.Round(r.Brake * steps)));
                Assert.False(r.Emergency);
            }
        Assert.True(Read(new() { Two = two, Handle = () => (0, 1, true) })!.Emergency);
    }

    [Fact]
    public void Standard_gauge_is_found_when_drawn_larger() =>
        Assert.Equal(0.5, Read(new() { Width = 2560, Height = 1440, Scale = 1440 / 1080.0, Handle = () => (0.5, 0, false) })!.Power, 0.04);

    [Fact]
    public void Nothing_is_read_when_the_gauge_is_hidden() => Assert.Null(Read(new() { Visible = false }));

    [Fact]
    public void Marked_box_is_used()
    {
        var c = new AppConfig();
        c.Screen.Combined.MoveTo(new(1000, 900, 300, 170), 1920, 1080);
        // The same marks, as shares of the larger box.
        double Mark(double share) => (1080 - 126 + share * 115 - 900) / 170;
        (c.Screen.Combined.Full, c.Screen.Combined.Off, c.Screen.Combined.FullBrake) = (Mark(0.09), Mark(0.49), Mark(0.804));
        Assert.Equal(0.5, Read(new() { Handle = () => (0, 0.5, false) }, c)!.Brake, 0.04);
    }

    /// <summary>Drives the fake game through the real engine while the game loses key presses.</summary>
    private sealed class LossyGame : IOutputSink
    {
        private readonly FakeGame _game;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private double _last;
        public LossyGame(AppConfig c) => _game = new(c.Train, c.GameHandle);
        public double Power => _game.Power;
        public double Brake => _game.Brake;
        public void Nudge(double power, double brake) { lock (_game) (_game.Power, _game.Brake) = (power, brake); }
        public void Apply(IReadOnlySet<GameAction> held, AppConfig config)
        {
            lock (_game)
            {
                var now = _clock.Elapsed.TotalMilliseconds;
                _game.Hold(held.Count == 0 ? null : held.First(), now - _last);
                _last = now;
            }
        }
        public void Dispose() { }
    }

    [Theory]
    [InlineData("Class 350")]
    [InlineData("Class 170")]
    [InlineData("Class 231")]
    public void Drift_is_seen_and_corrected(string train)
    {
        var c = new AppConfig { DeviceId = SimulatedDevice.DeviceInfo.Id, TrainName = train, Brake = new() { Axis = 1, Zero = 0, Full = 1 } };
        c.Screen.Enabled = true;
        var game = new LossyGame(c);
        game.Nudge(0, 2);
        var screen = new FakeScreen { Handle = () => (game.Power / c.Train.PowerSteps, game.Brake / c.Train.BrakeSteps, false) };
        using var e = new ControllerEngine(c, new EmptyProvider(), _ => game, () => true, screen);
        e.Simulated.SetAxis(0, 0);
        e.Simulated.SetAxis(1, 0);
        e.Launch();
        Assert.True(SpinWait.SpinUntil(() => e.Screen.Latest is not null, 3000));

        // Starting needs no trip to full brake when the handle can be seen.
        var highest = 0.0;
        e.Enabled = true;
        Assert.True(SpinWait.SpinUntil(() => { highest = Math.Max(highest, game.Brake); return game.Brake < 0.3; }, 5000));
        Assert.InRange(highest, 0, 2.5);

        e.Simulated.SetAxis(0, 0.5);
        Assert.True(SpinWait.SpinUntil(() => e.Snapshot.Target.Power > 0 && Math.Abs(game.Power - e.Snapshot.Target.Power) < 0.01, 5000));
        var target = e.Snapshot.Target.Power;
        Thread.Sleep(300);
        game.Nudge(target - 2, 0); // as if two taps had been lost
        Assert.True(SpinWait.SpinUntil(() => Math.Abs(game.Power - target) < 0.4, 5000));
        Thread.Sleep(1200);
        Assert.Equal(target, game.Power, 0.4);
        Assert.Contains(e.ReadLog(), l => l.Text.StartsWith("Corrected"));
    }

    [Fact]
    public void Gives_up_when_the_screen_never_agrees()
    {
        var c = new AppConfig { DeviceId = SimulatedDevice.DeviceInfo.Id };
        c.Screen.Enabled = true;
        var game = new LossyGame(c);
        using var e = new ControllerEngine(c, new EmptyProvider(), _ => game, () => true, new FakeScreen { Handle = () => (0.5, 0, false) });
        e.Simulated.SetAxis(0, 0);
        e.Simulated.SetAxis(1, 0);
        e.Enabled = true;
        e.Launch();
        Assert.True(SpinWait.SpinUntil(() => e.ReadLog().Any(l => l.Text.Contains("Ignoring the screen")), 15000));
        Thread.Sleep(300);
        var count = e.ReadLog().Length;
        Thread.Sleep(1500);
        Assert.Equal(count, e.ReadLog().Length);
    }

    /// <summary>Runs in CI while the app's own window is open, standing in for the Roblox window.</summary>
    [Fact]
    public void Real_window_can_be_captured()
    {
        if (Environment.GetEnvironmentVariable("CAPTURE_PROCESS") is not { } name) return;
        var window = Process.GetProcessesByName(name).Select(p => p.MainWindowHandle).First(h => h != 0);
        var screen = new RobloxScreen(() => window);
        var size = screen.Size()!.Value;
        foreach (var fromScreen in new[] { false, true })
        {
            var image = screen.Grab(new(0, size.Height / 2, 210, size.Height / 2), fromScreen)!;
            var yellow = Enumerable.Range(0, image.Width * image.Height).Count(i => image[i % image.Width, i / image.Width] is ( > 240, > 180 and < 215, < 60));
            Assert.True(yellow > 2000, $"Start button not seen, fromScreen={fromScreen}, yellow={yellow}, size={size}");
        }
    }
}
