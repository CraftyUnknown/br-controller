using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BRController.Core;

/// <summary>Copies parts of the Roblox window. Works while another window is in front, but not when minimised.</summary>
public sealed partial class RobloxScreen(Func<nint>? findWindow = null) : IGameScreen
{
    private readonly Func<nint> _find = findWindow ?? FindRoblox;
    private nint _window;
    private long _nextSearch;

    public (int Width, int Height)? Size()
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (_window == 0 || !IsWindow(_window))
        {
            if (Environment.TickCount64 < _nextSearch) return null;
            _nextSearch = Environment.TickCount64 + 1000;
            _window = _find();
        }
        return _window != 0 && GetClientRect(_window, out var r) && r.Right > 0 && r.Bottom > 0 ? (r.Right, r.Bottom) : null;
    }

    public ScreenImage? Grab(PixelBox box)
    {
        if (Size() is null || IsIconic(_window)) return null;
        // In front, copying a small part of the screen is much cheaper than having the window drawn again.
        if (GetForegroundWindow() == _window && Grab(box, fromScreen: true) is { } image && !IsBlack(image)) return image;
        return Grab(box, fromScreen: false);
    }

    internal ScreenImage? Grab(PixelBox box, bool fromScreen)
    {
        if (Size() is not { } size) return null;
        var (width, height) = fromScreen ? (box.Width, box.Height) : size;
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        nint bitmap = 0, before = 0;
        try
        {
            var header = new BitmapHeader { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            bitmap = CreateDIBSection(memory, ref header, 0, out var bits, 0, 0);
            if (bitmap == 0) return null;
            before = SelectObject(memory, bitmap);

            const uint clientOnly = 1, fullContent = 2, sourceCopy = 0x00CC0020;
            if (fromScreen)
            {
                var origin = new Point();
                ClientToScreen(_window, ref origin);
                if (!BitBlt(memory, 0, 0, width, height, screen, origin.X + box.X, origin.Y + box.Y, sourceCopy)) return null;
            }
            else if (!PrintWindow(_window, memory, clientOnly | fullContent)) return null;
            GdiFlush();

            var pixels = new byte[box.Width * box.Height * 4];
            var (left, top) = fromScreen ? (0, 0) : (box.X, box.Y);
            for (var y = 0; y < box.Height; y++)
                Marshal.Copy(bits + ((top + y) * width + left) * 4, pixels, y * box.Width * 4, box.Width * 4);
            return new(box.Width, box.Height, pixels);
        }
        finally
        {
            if (before != 0) SelectObject(memory, before);
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }

    private static bool IsBlack(ScreenImage image)
    {
        for (var i = 0; i < image.Bgra.Length; i += 4)
            if (image.Bgra[i] > 3 || image.Bgra[i + 1] > 3 || image.Bgra[i + 2] > 3) return false;
        return true;
    }

    private static nint FindRoblox()
    {
        nint found = 0;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (found == 0 && RobloxWindow.IsPlayer(process.ProcessName)) found = process.MainWindowHandle;
                }
                catch (InvalidOperationException) { } // it has just exited
            }
        }
        return found;
    }

    private struct Rect { public int Left, Top, Right, Bottom; }
    private struct Point { public int X, Y; }
    private struct BitmapHeader
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, ImageSize, XPixelsPerMeter, YPixelsPerMeter, ColoursUsed, ColoursImportant;
    }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindow(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsIconic(nint window);
    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetClientRect(nint window, out Rect rect);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ClientToScreen(nint window, ref Point point);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PrintWindow(nint window, nint dc, uint flags);
    [LibraryImport("user32.dll")] private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteDC(nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateDIBSection(nint dc, ref BitmapHeader header, uint usage, out nint bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint dc, nint item);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(nint item);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GdiFlush();
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, uint operation);
}
