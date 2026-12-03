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
        LockSpeedOverlayToggle.IsOn = App.Session.IsSpeedOverlayLocked;
        GeoIpToggle.IsOn = App.Session.GeoIpEnabled;

        _initializing = false;

        Loaded += (_, _) => App.Session.SpeedOverlayLockChanged += OnSpeedOverlayLockChanged;
        Unloaded += (_, _) => App.Session.SpeedOverlayLockChanged -= OnSpeedOverlayLockChanged;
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
