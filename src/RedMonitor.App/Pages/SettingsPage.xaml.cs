using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RedMonitor.App.Services;
using RedMonitor.Core.Ipc;

namespace RedMonitor.App.Pages;

public sealed partial class SettingsPage : Page
{
    private readonly bool _initializing;

    public SettingsPage()
    {
        _initializing = true;
        InitializeComponent();

        ThemeComboBox.SelectedIndex = App.Session.CurrentTheme switch
        {
            ElementTheme.Light => 1,
            ElementTheme.Dark => 2,
            _ => 0
        };

        StartWithWindowsToggle.IsOn = StartupRegistration.IsEnabled();
        MinimizeToTrayToggle.IsOn = App.Session.MinimizeToTray;
        ShowTaskbarSpeedToggle.IsOn = App.Session.ShowTaskbarSpeedOverlay;
        HideNetworkSpeedsToggle.IsOn = App.Session.HideNetworkSpeeds;
        LockSpeedOverlayToggle.IsOn = App.Session.IsSpeedOverlayLocked;
        GeoIpToggle.IsOn = App.Session.GeoIpEnabled;
        AutoDownloadUpdatesToggle.IsOn = App.Session.AutoDownloadUpdates;

        _initializing = false;
        RenderUpdateState();

        Loaded += SettingsPage_Loaded;
        Unloaded += SettingsPage_Unloaded;
    }

    private void SettingsPage_Loaded(object sender, RoutedEventArgs e)
    {
        App.Session.SpeedOverlayLockChanged += OnSpeedOverlayLockChanged;
        App.Updates.StateChanged += OnUpdateStateChanged;
        RenderUpdateState();
    }

    private void SettingsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        App.Session.SpeedOverlayLockChanged -= OnSpeedOverlayLockChanged;
        App.Updates.StateChanged -= OnUpdateStateChanged;
    }

    private void OnUpdateStateChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(RenderUpdateState);
    }

    private void RenderUpdateState()
    {
        double progress = Math.Clamp(App.Updates.Progress * 100, 0, 100);
        UpdateCheckProgressBar.Value = progress;
        UpdateCheckProgressBar.Visibility = App.Updates.State == AppUpdateState.Downloading
            ? Visibility.Visible
            : Visibility.Collapsed;

        UpdateStatusText.Text = App.Updates.State switch
        {
            AppUpdateState.Checking => "Checking GitHub Releases…",
            AppUpdateState.Downloading => $"Downloading update… {progress:F0}%",
            _ => App.Updates.Message ?? "No update check has run yet."
        };
    }

    private void OnSpeedOverlayLockChanged(object? sender, bool locked)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            LockSpeedOverlayToggle.Toggled -= LockSpeedOverlayToggle_Toggled;
            LockSpeedOverlayToggle.IsOn = locked;
            LockSpeedOverlayToggle.Toggled += LockSpeedOverlayToggle_Toggled;
        });
    }

    private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || ThemeComboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string tag)
        {
            return;
        }

        ElementTheme theme = tag switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        App.Session.SetTheme(theme);
    }

    private void StartWithWindowsToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        StartupRegistration.SetEnabled(StartWithWindowsToggle.IsOn);
    }

    private void MinimizeToTrayToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        App.Session.MinimizeToTray = MinimizeToTrayToggle.IsOn;
    }

    private void ShowTaskbarSpeedToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        App.Session.SetTaskbarSpeedOverlay(ShowTaskbarSpeedToggle.IsOn);
    }

    private void HideNetworkSpeedsToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        App.Session.SetHideNetworkSpeeds(HideNetworkSpeedsToggle.IsOn);
    }

    private void AutoDownloadUpdatesToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        App.Session.SetAutoDownloadUpdates(AutoDownloadUpdatesToggle.IsOn);
        if (AutoDownloadUpdatesToggle.IsOn)
        {
            _ = RunUpdateCheckAsync();
        }
    }

    private async void CheckUpdatesNowButton_Click(object sender, RoutedEventArgs e)
    {
        await RunUpdateCheckAsync();
    }

    private async Task RunUpdateCheckAsync()
    {
        CheckUpdatesNowButton.IsEnabled = false;
        try
        {
            if (App.Session.AutoDownloadUpdates)
            {
                await App.Updates.CheckAndAutoDownloadAsync();
            }
            else
            {
                await App.Updates.CheckAsync();
            }
        }
        finally
        {
            CheckUpdatesNowButton.IsEnabled = true;
            DispatcherQueue.TryEnqueue(RenderUpdateState);
        }
    }

    private void LockSpeedOverlayToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        App.Session.SetSpeedOverlayLocked(LockSpeedOverlayToggle.IsOn);
    }

    private void ResetSpeedOverlayPosButton_Click(object sender, RoutedEventArgs e)
    {
        App.Session.ResetSpeedOverlayPosition();
        StatusInfoBar.Severity = InfoBarSeverity.Informational;
        StatusInfoBar.Title = "Widget Position Reset";
        StatusInfoBar.Message = "Floating speed widget moved back to the default taskbar corner.";
        StatusInfoBar.IsOpen = true;
    }

    private void GeoIpToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        App.Session.GeoIpEnabled = GeoIpToggle.IsOn;
    }

    private async void BackupDbButton_Click(object sender, RoutedEventArgs e)
    {
        IpcResponse<string> resp = await App.Session.BackupDatabaseAsync();
        StatusInfoBar.Severity = resp.Success ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
        StatusInfoBar.Title = resp.Success ? "Backup Created" : "Backup Failed";
        StatusInfoBar.Message = resp.Success ? $"Saved to {resp.Data}" : resp.Error ?? "Service offline.";
        StatusInfoBar.IsOpen = true;
    }
}
