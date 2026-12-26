using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace BRController.App;

public sealed partial class MainWindow : Window
{
    public MainWindow() => AvaloniaXamlLoader.Load(this);
}
