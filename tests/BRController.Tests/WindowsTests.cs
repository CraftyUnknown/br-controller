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

    [Fact]
    public void Every_default_key_can_be_sent() =>
        Assert.All(GameControls.All, c => Assert.True(Keys.All.ContainsKey(c.Key)));
}
