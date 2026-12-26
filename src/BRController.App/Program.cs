using Avalonia;

namespace BRController.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Used by the automated build to check the finished exe without its window.
        if (args is ["--check", var file] && OperatingSystem.IsWindows())
        {
            using var provider = new Core.DirectInputProvider();
            File.WriteAllText(file, Core.Diagnostics.Report(provider));
            return;
        }

        // Two copies would both press keys in the game.
        using var single = new Mutex(true, "BRController.SingleInstance", out var first);
        if (first) BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}
