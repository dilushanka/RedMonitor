using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RedMonitor.Core.Models;

namespace RedMonitor.App.Pages;

public sealed partial class AlertsPage : Page
{
    public AlertsPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        IReadOnlyList<AlertRecord> alerts = await App.Session.QueryAlertsAsync();
        AlertsListView.ItemsSource = alerts.Select(a => new AlertListItem(a)).ToList();
    }

    private async void AckAllButton_Click(object sender, RoutedEventArgs e)
    {
        await App.Session.AcknowledgeAllAlertsAsync();
        await LoadAsync();
    }

    private async void SnoozeButton_Click(object sender, RoutedEventArgs e)
    {
        DataUsageSettings? settings = await App.Session.QueryUsageSettingsAsync();
        if (settings is not null)
        {
            await App.Session.SaveUsageSettingsAsync(settings with { SnoozedUntilUtc = DateTimeOffset.UtcNow.AddHours(1) });
            StatusInfoBar.Title = "Alerts Snoozed";
            StatusInfoBar.Message = "Alert notifications are snoozed for 1 hour.";
            StatusInfoBar.IsOpen = true;
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private sealed class AlertListItem
    {
        public string TimestampDisplay { get; }
        public string Title { get; }
        public string Message { get; }
        public string StatusDisplay { get; }

        public AlertListItem(AlertRecord record)
        {
            TimestampDisplay = record.CreatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
            Title = record.Title;
            Message = record.Message;
            StatusDisplay = record.IsAcknowledged ? "Acked" : "New";
        }
    }
}
