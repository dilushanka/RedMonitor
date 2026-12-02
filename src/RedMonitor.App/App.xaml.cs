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
        UnhandledException += OnUnhandledException;
    }

    private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        try
        {
            string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RedMonitor");
            Directory.CreateDirectory(logDir);
            File.WriteAllText(Path.Combine(logDir, "app_crash.log"), $"{DateTimeOffset.Now:O}\n{e.Message}\n{e.Exception}");
        }
        catch (IOException)
        {
            // Ignore logging failures during crash handling.
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _mainWindow = new MainWindow();
        _mainWindow.Activate();
    }
}
