using Avalonia;

namespace BRController.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Two copies would both press keys in the game.
        using var single = new Mutex(true, "BRController.SingleInstance", out var first);
        if (first) BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}
