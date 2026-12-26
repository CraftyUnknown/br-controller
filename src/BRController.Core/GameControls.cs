namespace BRController.Core;

/// <summary>Everything British Railway lets a driver do from the keyboard or a gamepad.</summary>
public enum GameAction
{
    ThrottleUp, ThrottleDown, BrakeApply, BrakeRelease,
    AwsAcknowledge, EmergencyBrake, Doors,
    Pantograph, Engine, Battery,
    HornHigh, HornLow, Wipers, Sanders,
    Interact, Map,
}

public enum PadButton
{
    None, A, B, X, Y, LeftBumper, RightBumper, LeftTrigger, RightTrigger,
    LeftStick, RightStick, Up, Down, Left, Right, Start, Back,
}

/// <summary>One row of the in-game controls menu.</summary>
/// <param name="Key">Default key, named by its position on a US keyboard.</param>
/// <param name="Pad">Default gamepad button; None where the game leaves it unbound.</param>
public sealed record GameControl(GameAction Action, string Title, string Key, PadButton Pad);

public static class GameControls
{
    // Source: the in-game settings pages (Controls, Core Functions, Power, Train Functions, Miscellaneous).
    public static readonly IReadOnlyList<GameControl> All =
    [
        new(GameAction.ThrottleUp, "Throttle up", "W", PadButton.RightTrigger),
        new(GameAction.ThrottleDown, "Throttle down", "S", PadButton.RightBumper),
        new(GameAction.BrakeApply, "Apply brake", "A", PadButton.LeftTrigger),
        new(GameAction.BrakeRelease, "Release brake", "D", PadButton.LeftBumper),
        new(GameAction.AwsAcknowledge, "AWS acknowledge", "Q", PadButton.B),
        new(GameAction.EmergencyBrake, "Emergency brake", "E", PadButton.RightStick),
        new(GameAction.Doors, "Doors / signal bell", "T", PadButton.X),
        new(GameAction.Pantograph, "Pantograph up/down", "P", PadButton.Left),
        new(GameAction.Engine, "Engine start/stop", "O", PadButton.Right),
        new(GameAction.Battery, "Battery", "9", PadButton.None),
        new(GameAction.HornHigh, "Horn (high)", "H", PadButton.Up),
        new(GameAction.HornLow, "Horn (low)", "B", PadButton.Down),
        new(GameAction.Wipers, "Wipers", "Z", PadButton.None),
        new(GameAction.Sanders, "Sanders", "[", PadButton.None),
        new(GameAction.Interact, "Interact", "F", PadButton.X),
        new(GameAction.Map, "Map", "M", PadButton.None),
    ];

    public static GameControl Get(GameAction action) => All.First(c => c.Action == action);
}

public enum GameHandle
{
    /// <summary>W/S move one handle through brake, neutral and power.</summary>
    Combined,
    /// <summary>W/S move the throttle, A/D move a separate brake.</summary>
    TwoHandle,
}

/// <summary>How a train class's in-game handle responds to key presses.</summary>
public sealed class TrainProfile
{
    public string Name { get; set; } = "New train";
    /// <summary>Notch count, or for a stepless handle the number of positions to aim for.</summary>
    public int PowerSteps { get; set; } = 4;
    public bool PowerNotched { get; set; } = true;
    public int BrakeSteps { get; set; } = 8;
    public bool BrakeNotched { get; set; }
    /// <summary>Stepless handles only: key-hold time from zero to full.</summary>
    public int PowerTravelMs { get; set; } = 980;
    public int BrakeTravelMs { get; set; } = 755;

    public override string ToString() => Name;

    // Notch counts and travel times were measured by the BRMascon project.
    public static List<TrainProfile> Defaults() =>
    [
        new() { Name = "Class 180 / 80x", PowerSteps = 4 },
        new() { Name = "Class 90", PowerSteps = 7 },
        new() { Name = "Class 142 / 150 / 153", PowerSteps = 7, BrakeSteps = 3, BrakeNotched = true },
        new() { Name = "Class 170", PowerSteps = 7, BrakeSteps = 4, BrakeNotched = true },
        new() { Name = "Class 220 / 221", PowerSteps = 4, PowerNotched = false, BrakeSteps = 6, BrakeNotched = true },
        new() { Name = "Class 230", PowerSteps = 6 },
        new() { Name = "Class 231 / 745 / 755 / 756", PowerSteps = 5, PowerNotched = false },
        new() { Name = "Class 321", PowerSteps = 4, BrakeSteps = 3, BrakeNotched = true },
        new() { Name = "Class 350", PowerSteps = 5 },
    ];
}
