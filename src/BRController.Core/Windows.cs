using System.Diagnostics;
using System.Runtime.InteropServices;
using SharpDX.DirectInput;

namespace BRController.Core;

/// <summary>Reads joysticks through DirectInput, which also works while another window has focus.</summary>
public sealed class DirectInputProvider : IInputProvider, IDisposable
{
    private readonly DirectInput _input = new();

    public IReadOnlyList<DeviceInfo> List() =>
        [.. Instances().Select(Describe).OrderByDescending(d => d.IsGameController)];

    // Some train controllers describe themselves as a generic device instead of a joystick, so list
    // everything except mice, keyboards and pens.
    private IEnumerable<DeviceInstance> Instances() =>
        _input.GetDevices(DeviceClass.All, DeviceEnumerationFlags.AttachedOnly)
            .Where(d => d.Type is not (DeviceType.Mouse or DeviceType.Keyboard or DeviceType.ScreenPointer));

    public IInputDevice Open(string id)
    {
        var instance = Instances().FirstOrDefault(d => d.InstanceGuid.ToString() == id)
            ?? throw new InvalidOperationException("The controller is not connected.");
        return new Device(new Joystick(_input, instance.InstanceGuid), Describe(instance));
    }

    // DirectInput packs the USB ids into the first four bytes of the product GUID: PPPPVVVV.
    private static DeviceInfo Describe(DeviceInstance d)
    {
        var usb = BitConverter.ToUInt32(d.ProductGuid.ToByteArray(), 0);
        return new(d.InstanceGuid.ToString(), d.InstanceName.TrimEnd('\0', ' '), (int)(usb & 0xFFFF), (int)(usb >> 16),
            d.Type is DeviceType.Joystick or DeviceType.Gamepad or DeviceType.Driving or DeviceType.Flight or DeviceType.FirstPerson);
    }

    public void Dispose() => _input.Dispose();

    private sealed class Device : IInputDevice
    {
        private readonly Joystick _joystick;
        public DeviceInfo Info { get; }

        public Device(Joystick joystick, DeviceInfo info)
        {
            (_joystick, Info) = (joystick, info);
            // Joysticks default to this range; generic devices may not. Devices without axes refuse it.
            try { _joystick.Properties.Range = new InputRange(0, 65535); } catch (SharpDX.SharpDXException) { }
            try { _joystick.Acquire(); }
            catch { _joystick.Dispose(); throw; }
        }

        public InputState Poll()
        {
            _joystick.Poll();
            var s = _joystick.GetCurrentState();
            int[] raw = [s.X, s.Y, s.Z, s.RotationX, s.RotationY, s.RotationZ, s.Sliders[0], s.Sliders[1]];
            var pov = s.PointOfViewControllers[0];
            return new([.. raw.Select(v => v / 65535.0)], [.. s.Buttons], pov < 0 ? -1 : pov / 100);
        }

        public void Dispose()
        {
            try { _joystick.Unacquire(); } catch (SharpDX.SharpDXException) { }
            _joystick.Dispose();
        }
    }
}

/// <summary>Used where DirectInput does not exist, so the app can still run with the simulated controller.</summary>
public sealed class EmptyProvider : IInputProvider
{
    public IReadOnlyList<DeviceInfo> List() => [];
    public IInputDevice Open(string id) => throw new InvalidOperationException("No controller available.");
}

public static partial class RobloxWindow
{
    private static nint _window;
    private static bool _isRoblox;

    public static bool IsPlayer(string process) =>
        process.StartsWith("Roblox", StringComparison.OrdinalIgnoreCase)
        && !process.Contains("Studio", StringComparison.OrdinalIgnoreCase);

    public static bool HasFocus()
    {
        if (!OperatingSystem.IsWindows()) return false;
        var window = GetForegroundWindow();
        if (window == _window) return _isRoblox;
        _window = window;
        _isRoblox = false;
        if (window == 0) return false;
        GetWindowThreadProcessId(window, out var pid);
        try
        {
            using var process = Process.GetProcessById((int)pid);
            _isRoblox = IsPlayer(process.ProcessName);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        return _isRoblox;
    }

    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint window, out uint processId);
}

/// <summary>Asks Windows for 1 ms sleeps; the default of about 15 ms is too coarse for 50 ms taps.</summary>
public sealed partial class HighResolutionTimer : IDisposable
{
    public HighResolutionTimer() { if (OperatingSystem.IsWindows()) timeBeginPeriod(1); }
    public void Dispose() { if (OperatingSystem.IsWindows()) timeEndPeriod(1); }

    [LibraryImport("winmm.dll")] private static partial uint timeBeginPeriod(uint ms);
    [LibraryImport("winmm.dll")] private static partial uint timeEndPeriod(uint ms);
}
