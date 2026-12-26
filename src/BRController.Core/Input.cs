namespace BRController.Core;

/// <summary>One poll of a controller. Axes run 0..1, Hat is degrees or -1 when centred.</summary>
public sealed record InputState(double[] Axes, bool[] Buttons, int Hat)
{
    public static readonly string[] AxisNames = ["X", "Y", "Z", "Rx", "Ry", "Rz", "Slider 1", "Slider 2"];

    public double Axis(int index) => index >= 0 && index < Axes.Length ? Axes[index] : 0.5;
}

public sealed record DeviceInfo(string Id, string Name, int VendorId, int ProductId, bool IsGameController = true)
{
    public bool IsVirtualXboxPad => VendorId == 0x045E && ProductId == 0x028E;
    public string UsbId => $"{VendorId:X4}:{ProductId:X4}";
    public override string ToString() => VendorId == 0 ? Name : $"{Name}  ({UsbId}){(IsGameController ? "" : "  - other device")}";
}

public interface IInputDevice : IDisposable
{
    DeviceInfo Info { get; }
    /// <summary>Reads the controller; throws when it has been unplugged.</summary>
    InputState Poll();
}

public interface IInputProvider
{
    IReadOnlyList<DeviceInfo> List();
    IInputDevice Open(string id);
}

/// <summary>On-screen controller, for trying settings without hardware.</summary>
public sealed class SimulatedDevice : IInputDevice
{
    public static readonly DeviceInfo DeviceInfo = new("simulated", "Simulated controller", 0, 0);

    private readonly object _gate = new();
    private readonly double[] _axes = [0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5];
    private readonly bool[] _buttons = new bool[32];

    public DeviceInfo Info => DeviceInfo;

    public void SetAxis(int index, double value) { lock (_gate) _axes[index] = Math.Clamp(value, 0, 1); }
    public void SetButton(int index, bool down) { lock (_gate) _buttons[index] = down; }

    public InputState Poll()
    {
        lock (_gate) return new([.. _axes], [.. _buttons], -1);
    }

    public void Dispose() { }
}

public enum InputKind { Button, Hat, AxisLow, AxisHigh }

/// <summary>
/// A physical control used as a switch: button n, hat direction n (degrees),
/// or a spare lever pushed to one end.
/// </summary>
public sealed record InputRef(InputKind Kind, int Index)
{
    public bool IsActive(InputState s) => Kind switch
    {
        InputKind.Button => Index < s.Buttons.Length && s.Buttons[Index],
        InputKind.Hat => s.Hat >= 0 && Math.Abs((s.Hat - Index + 540) % 360 - 180) <= 45,
        InputKind.AxisLow => s.Axis(Index) < 0.2,
        InputKind.AxisHigh => s.Axis(Index) > 0.8,
        _ => false,
    };

    public override string ToString() => Kind switch
    {
        InputKind.Button => $"Button {Index + 1}",
        InputKind.Hat => "D-pad " + Index switch { 0 => "up", 90 => "right", 180 => "down", _ => "left" },
        InputKind.AxisLow => $"{InputState.AxisNames[Index]} axis low",
        _ => $"{InputState.AxisNames[Index]} axis high",
    };

    /// <summary>Finds a control that was idle in <paramref name="before"/> and is active now.</summary>
    public static InputRef? Detect(InputState before, InputState now, params int[] leverAxes)
    {
        for (var i = 0; i < now.Buttons.Length; i++)
            if (now.Buttons[i] && !before.Buttons[i]) return new(InputKind.Button, i);
        if (now.Hat >= 0 && before.Hat < 0) return new(InputKind.Hat, (now.Hat + 45) / 90 % 4 * 90);
        for (var i = 0; i < now.Axes.Length; i++)
        {
            if (leverAxes.Contains(i) || Math.Abs(now.Axes[i] - before.Axes[i]) < 0.3) continue;
            if (now.Axes[i] < 0.2) return new(InputKind.AxisLow, i);
            if (now.Axes[i] > 0.8) return new(InputKind.AxisHigh, i);
        }
        return null;
    }
}
