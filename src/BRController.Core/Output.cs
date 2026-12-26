using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Exceptions;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace BRController.Core;

/// <summary>Holds exactly the given actions down and releases everything else.</summary>
public interface IOutputSink : IDisposable
{
    void Apply(IReadOnlySet<GameAction> held, AppConfig config);
}

/// <summary>Sends nothing; the debug page still shows what would have been pressed.</summary>
public sealed class DryRunSink : IOutputSink
{
    public void Apply(IReadOnlySet<GameAction> held, AppConfig config) { }
    public void Dispose() { }
}

public readonly record struct KeyCode(ushort Scan, ushort Virtual, bool Extended = false);

public static class Keys
{
    /// <summary>Key names by US keyboard position, with their scan and virtual key codes.</summary>
    public static readonly IReadOnlyDictionary<string, KeyCode> All = Build();

    private static Dictionary<string, KeyCode> Build()
    {
        var keys = new Dictionary<string, KeyCode>(StringComparer.OrdinalIgnoreCase);
        void Row(string names, ushort scan)
        {
            foreach (var c in names) keys[c.ToString()] = new(scan++, c);
        }
        Row("QWERTYUIOP", 0x10);
        Row("ASDFGHJKL", 0x1E);
        Row("ZXCVBNM", 0x2C);
        Row("1234567890", 0x02);
        for (ushort i = 0; i < 10; i++) keys[$"F{i + 1}"] = new((ushort)(0x3B + i), (ushort)(0x70 + i));
        keys["F11"] = new(0x57, 0x7A);
        keys["F12"] = new(0x58, 0x7B);
        keys["["] = new(0x1A, 0xDB);
        keys["]"] = new(0x1B, 0xDD);
        keys[";"] = new(0x27, 0xBA);
        keys["'"] = new(0x28, 0xDE);
        keys[","] = new(0x33, 0xBC);
        keys["."] = new(0x34, 0xBE);
        keys["/"] = new(0x35, 0xBF);
        keys["-"] = new(0x0C, 0xBD);
        keys["="] = new(0x0D, 0xBB);
        keys["Space"] = new(0x39, 0x20);
        keys["Enter"] = new(0x1C, 0x0D);
        keys["Tab"] = new(0x0F, 0x09);
        keys["Shift"] = new(0x2A, 0xA0);
        keys["Ctrl"] = new(0x1D, 0xA2);
        keys["Up"] = new(0x48, 0x26, true);
        keys["Down"] = new(0x50, 0x28, true);
        keys["Left"] = new(0x4B, 0x25, true);
        keys["Right"] = new(0x4D, 0x27, true);
        return keys;
    }
}

public sealed partial class KeyboardSink : IOutputSink
{
    // The code each key went down with, so it is released the same way even if settings change.
    private readonly Dictionary<string, KeyMode> _down = [];

    public void Apply(IReadOnlySet<GameAction> held, AppConfig config)
    {
        var wanted = held.Select(a => config.OutputFor(a).Key).Where(Keys.All.ContainsKey).ToHashSet();
        foreach (var key in _down.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            Send(key, _down[key], up: true);
            _down.Remove(key);
        }
        foreach (var key in wanted.Where(k => !_down.ContainsKey(k)))
        {
            Send(key, config.KeyMode, up: false);
            _down[key] = config.KeyMode;
        }
    }

    public void Dispose()
    {
        foreach (var (key, mode) in _down) Send(key, mode, up: true);
        _down.Clear();
    }

    private static void Send(string name, KeyMode mode, bool up)
    {
        const uint extended = 1, keyUp = 2, scanCode = 8;
        var code = Keys.All[name];
        var input = new Input
        {
            Type = 1,
            Virtual = mode == KeyMode.VirtualKey ? code.Virtual : (ushort)0,
            Scan = code.Scan,
            Flags = (up ? keyUp : 0) | (code.Extended ? extended : 0) | (mode == KeyMode.ScanCode ? scanCode : 0),
        };
        if (SendInput(1, ref input, Marshal.SizeOf<Input>()) != 1 && !up)
            throw new InvalidOperationException("Windows refused the key press. If Roblox runs as administrator, start this app as administrator too.");
    }

    // INPUT with its KEYBDINPUT member, as laid out on 64-bit Windows.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Virtual;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint count, ref Input input, int size);
}

/// <summary>
/// Entry point to the virtual pad. The ViGEm library unpacks a file when it is first touched, and a failure
/// there is thrown before any code in <see cref="GamepadSink"/> runs, so it has to be caught from outside.
/// </summary>
public static class VirtualPad
{
    /// <summary>Returns null when the driver can be used, otherwise what is wrong and what to do.</summary>
    public static string? FindDriverProblem()
    {
        if (!OperatingSystem.IsWindows()) return "The virtual pad only works on Windows.";
        try { return Check(); }
        catch (Exception e) { return LoadProblem(e); }
    }

    public static IOutputSink Create()
    {
        try { return Open(); }
        catch (Exception e) when (e is not InvalidOperationException) { throw new InvalidOperationException(LoadProblem(e), e); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)] private static string? Check() => GamepadSink.FindDriverProblem();
    [MethodImpl(MethodImplOptions.NoInlining)] private static IOutputSink Open() => new GamepadSink();

    private static string LoadProblem(Exception e) =>
        $"The virtual pad library could not be loaded ({e.GetBaseException().Message}). Antivirus software may be blocking it. Switch the output to Keyboard to drive without it.";
}

/// <summary>Virtual Xbox 360 pad through the ViGEmBus driver. Actions without a pad button use their key.</summary>
public sealed class GamepadSink : IOutputSink
{
    private readonly ViGEmClient _client;
    private readonly IXbox360Controller _pad;
    private readonly KeyboardSink _keyboard = new();
    private HashSet<PadButton> _down = [];

    public GamepadSink()
    {
        var (client, problem) = Connect();
        _client = client ?? throw new InvalidOperationException(problem);
        try { _pad = PlugIn(_client); }
        catch { _client.Dispose(); throw; }
    }

    // The first pad after installing the driver can fail while Windows is still setting the device up.
    private static IXbox360Controller PlugIn(ViGEmClient client)
    {
        for (var attempt = 1; ; attempt++)
        {
            var pad = client.CreateXbox360Controller();
            pad.AutoSubmitReport = false;
            try
            {
                pad.Connect();
                return pad;
            }
            catch (Exception) when (attempt < 4) { Thread.Sleep(1000); }
            catch (Exception e)
            {
                throw new InvalidOperationException("ViGEmBus is installed, but Windows could not add the virtual Xbox pad. "
                    + "Restart the PC and try again, or switch the output to Keyboard.", e);
            }
        }
    }

    internal static string? FindDriverProblem()
    {
        var (client, problem) = Connect();
        client?.Dispose();
        return problem;
    }

    private static (ViGEmClient? Client, string? Problem) Connect()
    {
        try { return (new ViGEmClient(), null); }
        catch (VigemBusNotFoundException)
        {
            return (null, "The ViGEmBus driver was not found. Install it, restart the PC if it is still not found, or switch the output to Keyboard.");
        }
        catch (VigemBusVersionMismatchException)
        {
            return (null, "The installed ViGEmBus driver is a different version than this app needs. Install the current one, or switch the output to Keyboard.");
        }
        catch (VigemBusAccessFailedException)
        {
            return (null, "ViGEmBus is installed, but Windows refused access to it. Restart the PC and try again, or switch the output to Keyboard.");
        }
        catch (Exception e)
        {
            return (null, $"ViGEmBus could not be used ({e.GetType().Name}: {e.Message}). Switch the output to Keyboard to drive without it.");
        }
    }

    public void Apply(IReadOnlySet<GameAction> held, AppConfig config)
    {
        var onKeyboard = held.Where(a => config.OutputFor(a).Pad == PadButton.None).ToHashSet();
        _keyboard.Apply(onKeyboard, config);

        var wanted = held.Select(a => config.OutputFor(a).Pad).Where(b => b != PadButton.None).ToHashSet();
        if (wanted.SetEquals(_down)) return;
        foreach (var b in _down.Except(wanted)) Set(b, false);
        foreach (var b in wanted.Except(_down)) Set(b, true);
        _pad.SubmitReport();
        _down = wanted;
    }

    private void Set(PadButton button, bool down)
    {
        if (button is PadButton.LeftTrigger or PadButton.RightTrigger)
        {
            var slider = button == PadButton.LeftTrigger ? Xbox360Slider.LeftTrigger : Xbox360Slider.RightTrigger;
            _pad.SetSliderValue(slider, down ? byte.MaxValue : byte.MinValue);
            return;
        }
        _pad.SetButtonState(button switch
        {
            PadButton.A => Xbox360Button.A,
            PadButton.B => Xbox360Button.B,
            PadButton.X => Xbox360Button.X,
            PadButton.Y => Xbox360Button.Y,
            PadButton.LeftBumper => Xbox360Button.LeftShoulder,
            PadButton.RightBumper => Xbox360Button.RightShoulder,
            PadButton.LeftStick => Xbox360Button.LeftThumb,
            PadButton.RightStick => Xbox360Button.RightThumb,
            PadButton.Up => Xbox360Button.Up,
            PadButton.Down => Xbox360Button.Down,
            PadButton.Left => Xbox360Button.Left,
            PadButton.Right => Xbox360Button.Right,
            PadButton.Start => Xbox360Button.Start,
            _ => Xbox360Button.Back,
        }, down);
    }

    public void Dispose()
    {
        _keyboard.Dispose();
        _pad.Disconnect();
        _client.Dispose();
    }
}
