using Microsoft.UI.Xaml;
using RedMonitor.App.Services;

namespace RedMonitor.App;

public partial class App : Application
{
    private Window? _mainWindow;

    public static AppSessionService Session { get; } = new();

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _mainWindow = new MainWindow();
        _mainWindow.Activate();
    }
}
