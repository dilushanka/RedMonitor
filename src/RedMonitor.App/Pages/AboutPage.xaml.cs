using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RedMonitor.Core.Services;

namespace RedMonitor.App.Pages;

public sealed partial class AboutPage : Page
{
    private readonly GitHubUpdateChecker _updateChecker = new();

    public AboutPage()
    {
        InitializeComponent();
        Version v = GetCurrentVersion();
        VersionText.Text = $"v{v.Major}.{v.Minor}.{v.Build}";
    }

    private async void CheckUpdatesButton_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        DownloadUpdateLink.Visibility = Visibility.Collapsed;
        UpdateInfoBar.Severity = InfoBarSeverity.Informational;
        UpdateInfoBar.Title = "Checking GitHub Releases...";
        UpdateInfoBar.Message = GitHubUpdateChecker.RepositoryUrl;
        UpdateInfoBar.IsOpen = true;

        try
        {
            UpdateCheckResult result = await _updateChecker.CheckForUpdatesAsync(GetCurrentVersion());

            if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                UpdateInfoBar.Severity = InfoBarSeverity.Warning;
                UpdateInfoBar.Title = "Update check failed";
                UpdateInfoBar.Message = result.ErrorMessage;
                return;
            }

            if (result.UpdateAvailable)
            {
                UpdateInfoBar.Severity = InfoBarSeverity.Success;
                UpdateInfoBar.Title = $"Update available: v{result.LatestVersion}";
                UpdateInfoBar.Message = $"You are running v{result.CurrentVersion}. Download the latest installer from GitHub.";
                string targetUrl = result.InstallerDownloadUrl ?? result.ReleaseUrl ?? $"{GitHubUpdateChecker.RepositoryUrl}/releases";
                if (Uri.TryCreate(targetUrl, UriKind.Absolute, out Uri? uri))
                {
                    DownloadUpdateLink.NavigateUri = uri;
                    DownloadUpdateLink.Visibility = Visibility.Visible;
                }
            }
            else
            {
                UpdateInfoBar.Severity = InfoBarSeverity.Success;
                UpdateInfoBar.Title = "You are up to date";
                UpdateInfoBar.Message = $"RedMonitor v{result.CurrentVersion} is the latest release.";
            }
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
        }
    }

    private static Version GetCurrentVersion()
    {
        Version? v = Assembly.GetExecutingAssembly().GetName().Version;
        return v is null ? new Version(0, 1, 0) : new Version(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));
    }
}
