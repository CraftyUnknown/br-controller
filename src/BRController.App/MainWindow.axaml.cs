using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace BRController.App;

public sealed partial class MainWindow : Window
{
    public MainWindow() => AvaloniaXamlLoader.Load(this);

    private async void CopyReport(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || Clipboard is null) return;
        await Clipboard.SetTextAsync(await Task.Run(model.DiagnosticsText));
        model.Message = "Report copied. Paste it into your problem report.";
    }
}
