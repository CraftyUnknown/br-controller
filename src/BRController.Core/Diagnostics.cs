using System.Runtime.InteropServices;
using System.Text;

namespace BRController.Core;

/// <summary>Text report on what this PC offers the app, for bug reports and automated checks.</summary>
public static class Diagnostics
{
    public static string Report(IInputProvider provider)
    {
        var text = new StringBuilder();
        text.AppendLine($"BR Controller {typeof(Diagnostics).Assembly.GetName().Version}");
        text.AppendLine($"{RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}");
        var problem = VirtualPad.FindDriverProblem();
        text.AppendLine($"Virtual pad driver: {problem ?? "ready"}");
        if (problem is null) text.AppendLine($"Virtual pad: {TestPad(provider)}");
        try
        {
            var devices = provider.List();
            text.AppendLine($"Controllers: {devices.Count}");
            foreach (var d in devices) text.AppendLine($"  {d}  {TryRead(provider, d)}");
        }
        catch (Exception e) { text.AppendLine($"Controllers could not be listed: {e.Message}"); }
        return text.ToString();
    }

    /// <summary>Presses a button on a new virtual pad and checks that it comes back in as a controller.</summary>
    private static string TestPad(IInputProvider provider)
    {
        try
        {
            using var sink = VirtualPad.Create();
            DeviceInfo? pad = null;
            if (!SpinWait.SpinUntil(() => (pad = provider.List().LastOrDefault(d => d.IsVirtualXboxPad)) is not null, 8000))
                return "added, but Windows does not list it as a controller";
            using var device = provider.Open(pad!.Id);
            sink.Apply(new HashSet<GameAction> { GameAction.AwsAcknowledge }, new AppConfig()); // the B button
            return SpinWait.SpinUntil(() => device.Poll().Buttons[1], 3000) ? "works" : "listed, but presses do not arrive";
        }
        catch (Exception e) { return e.Message; }
    }

    private static string TryRead(IInputProvider provider, DeviceInfo device)
    {
        try
        {
            using var open = provider.Open(device.Id);
            return "axes " + string.Join(" ", open.Poll().Axes.Select(a => $"{a:P0}"));
        }
        catch (Exception e) { return $"cannot be read: {e.Message.ReplaceLineEndings(" ").Trim()}"; }
    }
}
