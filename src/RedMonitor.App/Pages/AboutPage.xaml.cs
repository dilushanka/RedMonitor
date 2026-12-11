using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RedMonitor.App.Services;
using RedMonitor.Core.Services;

namespace RedMonitor.App.Pages;

public sealed partial class AboutPage : Page
{
    public AboutPage()
    {
        InitializeComponent();
        Version v = App.Updates.CurrentVersion;
        VersionText.Text = $"v{v.Major}.{v.Minor}.{v.Build}";
        RenderUpdateState();

        Loaded += AboutPage_Loaded;
        Unloaded += AboutPage_Unloaded;
    }

    private void AboutPage_Loaded(object sender, RoutedEventArgs e)
    {
        App.Updates.StateChanged += OnUpdateStateChanged;
        RenderUpdateState();
    }

    private void AboutPage_Unloaded(object sender, RoutedEventArgs e)
    {
        App.Updates.StateChanged -= OnUpdateStateChanged;
    }

    private void OnUpdateStateChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(RenderUpdateState);
    }

    private async void CheckUpdatesButton_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        DownloadUpdateLink.Visibility = Visibility.Collapsed;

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
            CheckUpdatesButton.IsEnabled = true;
            RenderUpdateState();
        }
    }

    private async void DownloadUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        DownloadUpdateButton.IsEnabled = false;
        await App.Updates.DownloadAsync();
        RenderUpdateState();
    }

    private async void InstallUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        InstallUpdateButton.IsEnabled = false;
        if (await App.Updates.ApplyAsync())
        {
            App.ShutdownForUpdate();
        }
        else
        {
            InstallUpdateButton.IsEnabled = true;
            RenderUpdateState();
        }
    }

    private void RenderUpdateState()
    {
        double progress = Math.Clamp(App.Updates.Progress * 100, 0, 100);
        UpdateProgressBar.Value = progress;
        UpdateProgressBar.Visibility = App.Updates.State == AppUpdateState.Downloading
            ? Visibility.Visible
            : Visibility.Collapsed;

        bool isBusy = App.Updates.State is AppUpdateState.Checking or AppUpdateState.Downloading;
        CheckUpdatesButton.IsEnabled = !isBusy;

        bool hasCandidate = App.Updates.State == AppUpdateState.Available ||
            (App.Updates.State == AppUpdateState.Failed && !string.IsNullOrWhiteSpace(App.Updates.LatestVersion));
        DownloadUpdateButton.Content = App.Updates.IsDeltaAvailable
            ? "Download Delta Update"
            : "Download Update";
        DownloadUpdateButton.Visibility = hasCandidate
            ? Visibility.Visible
            : Visibility.Collapsed;
        DownloadUpdateButton.IsEnabled = hasCandidate;
        InstallUpdateButton.Visibility = App.Updates.State == AppUpdateState.Ready
            ? Visibility.Visible
            : Visibility.Collapsed;

        UpdateInfoBar.Severity = App.Updates.State switch
        {
            AppUpdateState.Failed => InfoBarSeverity.Warning,
            AppUpdateState.UpToDate or AppUpdateState.Ready => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational
        };

        UpdateInfoBar.Title = App.Updates.State switch
        {
            AppUpdateState.Checking => "Checking GitHub Releases…",
            AppUpdateState.UpToDate => "You are up to date",
            AppUpdateState.Available => $"Update available: v{App.Updates.LatestVersion}",
            AppUpdateState.Downloading => $"Downloading update v{App.Updates.LatestVersion}…",
            AppUpdateState.Ready => $"Update v{App.Updates.LatestVersion} ready",
            AppUpdateState.Failed => "Update check failed",
            _ => "Updates"
        };

        UpdateInfoBar.Message = App.Updates.State switch
        {
            AppUpdateState.Downloading => $"{progress:F0}% complete",
            _ => App.Updates.Message ?? "Check GitHub Releases for the latest RedMonitor build."
        };

        UpdateInfoBar.IsOpen = App.Updates.State != AppUpdateState.Idle;

        string targetUrl = App.Updates.ReleaseUrl ?? $"{GitHubUpdateChecker.RepositoryUrl}/releases";
        bool showLink = App.Updates.State is AppUpdateState.Available or AppUpdateState.Ready;
        if (showLink && Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri? uri))
        {
            DownloadUpdateLink.NavigateUri = uri;
            DownloadUpdateLink.Visibility = Visibility.Visible;
        }
        else
        {
            DownloadUpdateLink.Visibility = Visibility.Collapsed;
        }
    }
}
