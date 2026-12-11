using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RedMonitor.App.Pages;
using RedMonitor.App.Services;
using RedMonitor.Core.Services;
using WinRT.Interop;

namespace RedMonitor.App;

public sealed partial class MainWindow : Window, IDisposable
{
    private readonly TrayIconService _trayIcon;
    private readonly TaskbarSpeedOverlayWindow _speedOverlay;
    private readonly DispatcherTimer _backgroundPollTimer;
    private bool _allowExit;

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1180, 780));

        App.Session.ThemeChanged += OnThemeChanged;
        App.Session.TelemetryUpdated += OnTelemetryUpdated;
        App.Session.TaskbarSpeedOverlayChanged += OnTaskbarSpeedOverlayChanged;
        App.Session.SpeedOverlayLockChanged += OnSpeedOverlayLockChanged;
        App.Session.SpeedOverlayResetRequested += OnSpeedOverlayResetRequested;
        App.Updates.StateChanged += OnUpdateStateChanged;
        RootGrid.RequestedTheme = App.Session.CurrentTheme;
        AppWindow.Closing += MainWindow_Closing;
        Closed += MainWindow_Closed;

        IntPtr hwnd = WindowNative.GetWindowHandle(this);
        _trayIcon = new TrayIconService(hwnd);
        _trayIcon.OpenRequested += (_, _) => DispatcherQueue.TryEnqueue(RestoreFromTray);
        _trayIcon.ToggleOverlayRequested += (_, _) => DispatcherQueue.TryEnqueue(() => App.Session.SetTaskbarSpeedOverlay(!App.Session.ShowTaskbarSpeedOverlay));
        _trayIcon.CheckUpdatesRequested += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            RestoreFromTray();
            NavView.SelectedItem = AboutNavItem;
        });
        _trayIcon.ExitRequested += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            _allowExit = true;
            Close();
        });

        _speedOverlay = new TaskbarSpeedOverlayWindow();
        _speedOverlay.OpenMainWindowRequested += (_, _) => DispatcherQueue.TryEnqueue(RestoreFromTray);
        _speedOverlay.SetTheme(App.Session.CurrentTheme);
        _speedOverlay.SetLocked(App.Session.IsSpeedOverlayLocked);
        _speedOverlay.ApplySavedOrDefaultPosition();
        if (App.Session.ShowTaskbarSpeedOverlay)
        {
            _speedOverlay.Activate();
        }

        _backgroundPollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _backgroundPollTimer.Tick += async (_, _) =>
        {
            if (!AppWindow.IsVisible && App.Session.ShowTaskbarSpeedOverlay)
            {
                await App.Session.PollOnceAsync();
            }
        };
        _backgroundPollTimer.Start();

        ContentFrame.Navigate(typeof(DashboardPage));
        UpdateNavBadgeVisibility();

        if (App.Session.AutoDownloadUpdates)
        {
            _ = App.Updates.CheckAndAutoDownloadAsync();
        }
        else
        {
            _ = App.Updates.CheckAsync();
        }
    }

    /// <summary>
    /// Allows the window to close even when minimize-to-tray is enabled (used before applying an update).
    /// </summary>
    public void AllowExitAndClose()
    {
        _allowExit = true;
        Close();
    }

    private void RestoreFromTray()
    {
        AppWindow.Show();
        Activate();
    }

    private void MainWindow_Closing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (!_allowExit && App.Session.MinimizeToTray)
        {
            args.Cancel = true;
            sender.Hide();
        }
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _backgroundPollTimer.Stop();
        App.Session.ThemeChanged -= OnThemeChanged;
        App.Session.TelemetryUpdated -= OnTelemetryUpdated;
        App.Session.TaskbarSpeedOverlayChanged -= OnTaskbarSpeedOverlayChanged;
        App.Session.SpeedOverlayLockChanged -= OnSpeedOverlayLockChanged;
        App.Session.SpeedOverlayResetRequested -= OnSpeedOverlayResetRequested;
        App.Updates.StateChanged -= OnUpdateStateChanged;
        _trayIcon.Dispose();
        _speedOverlay.Close();
    }

    public void Dispose()
    {
        _trayIcon.Dispose();
    }

    private void OnThemeChanged(object? sender, ElementTheme theme)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            RootGrid.RequestedTheme = theme;
            _speedOverlay.SetTheme(theme);
        });
    }

    private void OnTaskbarSpeedOverlayChanged(object? sender, bool visible)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (visible)
            {
                _speedOverlay.ApplySavedOrDefaultPosition();
                _speedOverlay.AppWindow.Show();
            }
            else
            {
                _speedOverlay.AppWindow.Hide();
            }
        });
    }

    private void OnSpeedOverlayLockChanged(object? sender, bool locked)
    {
        DispatcherQueue.TryEnqueue(() => _speedOverlay.SetLocked(locked));
    }

    private void OnSpeedOverlayResetRequested(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(() => _speedOverlay.PositionNearTaskbarRight());
    }

    private void OnUpdateStateChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(UpdateNavBadgeVisibility);
    }

    private void UpdateNavBadgeVisibility()
    {
        UpdateNavBadge.Visibility = App.Updates.State is AppUpdateState.Available or AppUpdateState.Ready
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnTelemetryUpdated(object? sender, EventArgs e)
    {
        if (App.Session.LatestSnapshot is not { } snap)
        {
            _trayIcon.UpdateTooltip("RedMonitor (Service Offline)");
            _speedOverlay.UpdateSpeeds(0, 0);
            return;
        }

        (double downBps, double upBps) = App.Session.GetSelectedSpeeds(snap);
        _trayIcon.UpdateTooltip(App.Session.HideNetworkSpeeds
            ? "RedMonitor\nNetwork speeds hidden"
            : $"RedMonitor\n↓ {ByteFormatter.FormatSpeed(downBps)} | ↑ {ByteFormatter.FormatSpeed(upBps)}");
        _speedOverlay.UpdateSpeeds(downBps, upBps);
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
