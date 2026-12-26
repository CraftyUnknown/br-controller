using System.Runtime.InteropServices;
using BRController.Core;

namespace BRController.Tests;

/// <summary>Checks the parts that talk to Windows. They do nothing on other systems.</summary>
public partial class WindowsTests
{
    [LibraryImport("user32.dll")] private static partial short GetAsyncKeyState(int key);
    private static bool IsDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    [Theory]
    [InlineData(KeyMode.ScanCode)]
    [InlineData(KeyMode.VirtualKey)]
    public void Keyboard_output_presses_and_releases_real_keys(KeyMode mode)
    {
        if (!OperatingSystem.IsWindows()) return;
        var c = new AppConfig { KeyMode = mode };
        c.OutputFor(GameAction.HornHigh).Key = "F9";
        using var sink = new KeyboardSink();
        sink.Apply(new HashSet<GameAction> { GameAction.HornHigh }, c);
        Assert.True(SpinWait.SpinUntil(() => IsDown(0x78), 2000));
        sink.Apply(new HashSet<GameAction>(), c);
        Assert.True(SpinWait.SpinUntil(() => !IsDown(0x78), 2000));
    }

    [Fact]
    public void Controllers_can_be_listed()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var provider = new DirectInputProvider();
        Assert.NotNull(provider.List());
        Assert.False(RobloxWindow.HasFocus());
    }

    /// <summary>Presses go out through the driver and come back in as a connected controller.</summary>
    [Fact]
    public void Virtual_pad_is_listed_and_its_presses_arrive()
    {
        if (Environment.GetEnvironmentVariable("EXPECT_VIGEMBUS") is null) return;
        Assert.Null(GamepadSink.FindDriverProblem());
        using var sink = new GamepadSink();
        using var provider = new DirectInputProvider();
        DeviceInfo? pad = null;
        Assert.True(SpinWait.SpinUntil(() => (pad = provider.List().FirstOrDefault(d => d.IsVirtualXboxPad)) is not null, 10000));
        using var device = provider.Open(pad!.Id);
        var c = new AppConfig();
        sink.Apply(new HashSet<GameAction> { GameAction.AwsAcknowledge }, c); // B, button 2
        Assert.True(SpinWait.SpinUntil(() => device.Poll().Buttons[1], 3000));
        sink.Apply(new HashSet<GameAction>(), c);
        Assert.True(SpinWait.SpinUntil(() => !device.Poll().Buttons[1], 3000));
    }

    [Fact]
    public void Every_default_key_can_be_sent() =>
        Assert.All(GameControls.All, c => Assert.True(Keys.All.ContainsKey(c.Key)));
}
