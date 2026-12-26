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
        text.AppendLine($"Virtual pad driver: {GamepadSink.FindDriverProblem() ?? "ready"}");
        try
        {
            var devices = provider.List();
            text.AppendLine($"Controllers: {devices.Count}");
            foreach (var d in devices) text.AppendLine($"  {d}  {TryRead(provider, d)}");
        }
        catch (Exception e) { text.AppendLine($"Controllers could not be listed: {e.Message}"); }
        return text.ToString();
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
