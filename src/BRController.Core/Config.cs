using System.Text.Json;
using System.Text.Json.Serialization;

namespace BRController.Core;

public enum LeverLayout
{
    /// <summary>One lever with brake one way and power the other.</summary>
    Combined,
    /// <summary>A throttle lever and a brake lever.</summary>
    Separate,
}

public enum OutputMode { Keyboard, Gamepad, DryRun }
public enum KeyMode { ScanCode, VirtualKey }

public sealed class CombinedLever
{
    public int Axis { get; set; } = 1;
    public double BrakeEnd { get; set; }
    public double Neutral { get; set; } = 0.5;
    public double PowerEnd { get; set; } = 1;
}

public sealed class SingleLever
{
    public int Axis { get; set; }
    public double Zero { get; set; }
    public double Full { get; set; } = 1;
}

public sealed class ButtonBinding
{
    public required InputRef Input { get; set; }
    public GameAction Action { get; set; }
}

public sealed class OutputBinding
{
    public GameAction Action { get; set; }
    public string Key { get; set; } = "";
    public PadButton Pad { get; set; }
}

public sealed class AppConfig
{
    public string DeviceId { get; set; } = "";

    public LeverLayout Layout { get; set; } = LeverLayout.Separate;
    public CombinedLever Combined { get; set; } = new();
    public SingleLever Throttle { get; set; } = new() { Axis = 0 };
    public SingleLever Brake { get; set; } = new() { Axis = 1 };
    /// <summary>Share of lever travel around neutral/zero that counts as "off".</summary>
    public double Deadzone { get; set; } = 0.08;
    /// <summary>Share of brake travel at which full service braking is reached.</summary>
    public double FullServiceAt { get; set; } = 0.9;
    public bool EmergencyOnLever { get; set; } = true;
    public double EmergencyAt { get; set; } = 0.97;

    public GameHandle GameHandle { get; set; } = GameHandle.Combined;
    public List<TrainProfile> Trains { get; set; } = TrainProfile.Defaults();
    public string TrainName { get; set; } = "Class 180 / 80x";

    public OutputMode Output { get; set; } = OutputMode.Keyboard;
    public KeyMode KeyMode { get; set; } = KeyMode.ScanCode;
    public bool OnlyWhenRobloxFocused { get; set; } = true;
    public int TapMs { get; set; } = 50;
    public int GapMs { get; set; } = 50;

    public ScreenConfig Screen { get; set; } = new();

    public List<ButtonBinding> Buttons { get; set; } = [];
    /// <summary>Controller button that re-syncs the in-game handle.</summary>
    public InputRef? SyncInput { get; set; }
    public List<OutputBinding> Outputs { get; set; } = DefaultOutputs();

    [JsonIgnore] public TrainProfile Train => Trains.FirstOrDefault(t => t.Name == TrainName) ?? Trains[0];
    [JsonIgnore] public int[] LeverAxes => Layout == LeverLayout.Combined ? [Combined.Axis] : [Throttle.Axis, Brake.Axis];

    public OutputBinding OutputFor(GameAction action) => Outputs.First(o => o.Action == action);

    public static List<OutputBinding> DefaultOutputs() =>
        [.. GameControls.All.Select(c => new OutputBinding { Action = c.Action, Key = c.Key, Pad = c.Pad })];

    /// <summary>Lever and button settings for controllers whose hardware layout is known.</summary>
    public bool ApplyDevicePreset(DeviceInfo device)
    {
        if (device.VendorId != 0x33DD) return false; // Zuiki one-handle mascon
        Layout = LeverLayout.Combined;
        Combined = new() { Axis = 1, BrakeEnd = 0, Neutral = 0.5, PowerEnd = 1 };
        Deadzone = 0.1;
        FullServiceAt = 0.96;
        EmergencyOnLever = true;
        EmergencyAt = 0.98;
        Buttons =
        [
            new() { Input = new(InputKind.Button, 2), Action = GameAction.AwsAcknowledge },
            new() { Input = new(InputKind.Button, 3), Action = GameAction.Doors },
            new() { Input = new(InputKind.Hat, 0), Action = GameAction.HornHigh },
            new() { Input = new(InputKind.Hat, 180), Action = GameAction.HornLow },
            new() { Input = new(InputKind.Hat, 270), Action = GameAction.Pantograph },
            new() { Input = new(InputKind.Hat, 90), Action = GameAction.Engine },
        ];
        return true;
    }

    /// <summary>Repairs values a hand-edited or older file may be missing.</summary>
    public AppConfig Normalise()
    {
        Screen ??= new();
        if (Trains.Count == 0) Trains = TrainProfile.Defaults();
        foreach (var t in Trains)
        {
            t.PowerSteps = Math.Clamp(t.PowerSteps, 1, 20);
            t.BrakeSteps = Math.Clamp(t.BrakeSteps, 1, 20);
            t.PowerTravelMs = Math.Clamp(t.PowerTravelMs, 100, 10000);
            t.BrakeTravelMs = Math.Clamp(t.BrakeTravelMs, 100, 10000);
        }
        TapMs = Math.Clamp(TapMs, 10, 500);
        GapMs = Math.Clamp(GapMs, 10, 500);
        Deadzone = Math.Clamp(Deadzone, 0, 0.4);
        FullServiceAt = Math.Clamp(FullServiceAt, 0.5, 1);
        EmergencyAt = Math.Clamp(EmergencyAt, 0.5, 1);
        int Axis(int a) => Math.Clamp(a, 0, InputState.AxisNames.Length - 1);
        Combined.Axis = Axis(Combined.Axis);
        Throttle.Axis = Axis(Throttle.Axis);
        Brake.Axis = Axis(Brake.Axis);
        Outputs = [.. DefaultOutputs().Select(d => Outputs.FirstOrDefault(o => o.Action == d.Action) ?? d)];
        return this;
    }

    // --- storage ---

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create),
        "BRController", "config.json");

    public string Serialise() => JsonSerializer.Serialize(this, Json);
    public static AppConfig Parse(string json) => (JsonSerializer.Deserialize<AppConfig>(json, Json) ?? new()).Normalise();
    public AppConfig Clone() => Parse(Serialise());

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, Serialise());
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Loads settings; an unreadable file is kept as .bak and defaults are used.</summary>
    public static AppConfig Load(string path, out string? warning)
    {
        warning = null;
        if (!File.Exists(path)) return new();
        try { return Parse(File.ReadAllText(path)); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            warning = $"Settings could not be read ({e.Message}). Using defaults.";
            try { File.Copy(path, path + ".bak", overwrite: true); } catch (IOException) { }
            return new();
        }
    }
}
