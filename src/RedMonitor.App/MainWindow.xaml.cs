using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RedMonitor.App.Pages;

namespace RedMonitor.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        SystemBackdrop = new MicaBackdrop();

        App.Session.ThemeChanged += OnThemeChanged;
        RootGrid.RequestedTheme = App.Session.CurrentTheme;
        AppWindow.Closing += MainWindow_Closing;

        ContentFrame.Navigate(typeof(DashboardPage));
    }

    private void MainWindow_Closing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (App.Session.MinimizeToTray)
        {
            args.Cancel = true;
            sender.Hide();
        }
    }

    private void OnThemeChanged(object? sender, ElementTheme theme)
    {
        DispatcherQueue.TryEnqueue(() => RootGrid.RequestedTheme = theme);
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer is not NavigationViewItem item || item.Tag is not string tag)
        {
            return;
        }

        switch (tag)
        {
            case "dashboard":
                ContentFrame.Navigate(typeof(DashboardPage));
                break;
            case "traffic":
                ContentFrame.Navigate(typeof(TrafficMonitorPage));
                break;
            case "applications":
                ContentFrame.Navigate(typeof(ApplicationsPage));
                break;
            case "connections":
                ContentFrame.Navigate(typeof(ConnectionsPage));
                break;
            case "history":
                ContentFrame.Navigate(typeof(HistoryPage));
                break;
            case "usage":
                ContentFrame.Navigate(typeof(DataUsagePage));
                break;
            case "alerts":
                ContentFrame.Navigate(typeof(AlertsPage));
                break;
            case "firewall":
                ContentFrame.Navigate(typeof(FirewallPage));
                break;
            case "settings":
                ContentFrame.Navigate(typeof(SettingsPage));
                break;
            case "about":
                ContentFrame.Navigate(typeof(AboutPage));
                break;
            default:
                ContentFrame.Navigate(typeof(FeaturePlaceholderPage), tag);
                break;
        }
    }
}
