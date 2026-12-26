namespace BRController.Core;

/// <summary>What the driver is asking for. Power and brake are 0..1.</summary>
public readonly record struct LeverDemand(double Power, double Brake, bool Emergency)
{
    public bool IsNeutralPower => Power <= 0;
}

/// <summary>In-game handle position to reach, in steps.</summary>
public readonly record struct HandleTarget(int Power, int Brake);

/// <summary>Turns raw axis values into a demand, and a demand into steps without flicker between them.</summary>
public sealed class LeverReader
{
    private const double Hysteresis = 0.12;
    private int _power, _brake;
    private bool _emergency;

    public static LeverDemand Read(AppConfig c, InputState s, bool wasEmergency = false)
    {
        double power, brake;
        if (c.Layout == LeverLayout.Combined)
        {
            var v = s.Axis(c.Combined.Axis);
            // Positive towards the power end, whichever way round the axis runs.
            power = Travel(v, c.Combined.Neutral, c.Combined.PowerEnd);
            brake = Travel(v, c.Combined.Neutral, c.Combined.BrakeEnd);
        }
        else
        {
            power = Travel(s.Axis(c.Throttle.Axis), c.Throttle.Zero, c.Throttle.Full);
            brake = Travel(s.Axis(c.Brake.Axis), c.Brake.Zero, c.Brake.Full);
        }

        var emergency = c.EmergencyOnLever && brake >= c.EmergencyAt - (wasEmergency ? 0.01 : 0);
        return new(Scale(power, c.Deadzone, 0.98), Scale(brake, c.Deadzone, c.FullServiceAt), emergency);
    }

    public (LeverDemand Demand, HandleTarget Target) Update(AppConfig c, InputState s)
    {
        var d = Read(c, s, _emergency);
        _emergency = d.Emergency;
        _power = Step(d.Power, c.Train.PowerSteps, _power);
        _brake = Step(d.Brake, c.Train.BrakeSteps, _brake);
        // One in-game handle cannot do both: braking wins.
        var power = _brake > 0 || d.Emergency ? 0 : _power;
        return (d, new(power, _brake));
    }

    private static double Travel(double value, double from, double to) =>
        Math.Abs(to - from) < 0.02 ? 0 : Math.Clamp((value - from) / (to - from), 0, 1);

    private static double Scale(double travel, double from, double to) =>
        to <= from ? 0 : Math.Clamp((travel - from) / (to - from), 0, 1);

    private static int Step(double demand, int steps, int current)
    {
        current = Math.Min(current, steps);
        if (demand <= 0) return 0;
        if (demand >= 1) return steps;
        var exact = demand * steps;
        return Math.Abs(exact - current) <= 0.5 + Hysteresis ? current : (int)Math.Round(exact);
    }
}
