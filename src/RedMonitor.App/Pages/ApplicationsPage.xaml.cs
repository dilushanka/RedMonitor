using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RedMonitor.Core.Models;
using RedMonitor.Core.Services;

namespace RedMonitor.App.Pages;

public sealed partial class ApplicationsPage : Page
{
    private IReadOnlyList<StoredApplicationRecord> _allApps = [];

    public ApplicationsPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _allApps = await App.Session.QueryApplicationsAsync();
        ApplyFilterAndSort();
    }

    private void ApplyFilterAndSort()
    {
        if (AppsListView is null || SearchBox is null || SortComboBox is null)
        {
            return;
        }

        string query = SearchBox.Text?.Trim() ?? string.Empty;
        IEnumerable<StoredApplicationRecord> filtered = _allApps;

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(a =>
                a.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (a.ExecutablePath?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (a.Publisher?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        string sortTag = (SortComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "total";
        filtered = sortTag switch
        {
            "down" => filtered.OrderByDescending(a => a.TotalInboundBytes),
            "up" => filtered.OrderByDescending(a => a.TotalOutboundBytes),
            "name" => filtered.OrderBy(a => a.ProcessName, StringComparer.OrdinalIgnoreCase),
            "last" => filtered.OrderByDescending(a => a.LastSeenUtc),
            _ => filtered.OrderByDescending(a => a.TotalInboundBytes + a.TotalOutboundBytes)
        };

        AppsListView.ItemsSource = filtered.Select(a => new AppListItem(a)).ToList();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilterAndSort();

    private void SortComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyFilterAndSort();

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void AppsListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AppsListView.SelectedItem is AppListItem item)
        {
            StatusInfoBar.Title = item.ProcessName;
            StatusInfoBar.Message =
                $"Path: {item.PathDisplay} | First seen: {item.Record.FirstSeenUtc.ToLocalTime():g} | Total Down: {item.TotalDownDisplay}, Up: {item.TotalUpDisplay}";
            StatusInfoBar.Severity = InfoBarSeverity.Informational;
            StatusInfoBar.IsOpen = true;
        }
    }

    private async void ExportCsvButton_Click(object sender, RoutedEventArgs e)
    {
        await ExportReportAsync("applications.csv", ReportExporter.ExportApplicationsToCsv(_allApps));
    }

    private async void ExportJsonButton_Click(object sender, RoutedEventArgs e)
    {
        await ExportReportAsync("applications.json", ReportExporter.ExportToJson(_allApps));
    }

    private async Task ExportReportAsync(string fileName, string content)
    {
        string docsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RedMonitor");
        Directory.CreateDirectory(docsDir);
        string path = Path.Combine(docsDir, $"{DateTime.Now:yyyyMMdd_HHmmss}_{fileName}");
        await File.WriteAllTextAsync(path, content);

        StatusInfoBar.Title = "Report Exported";
        StatusInfoBar.Message = $"Saved to {path}";
        StatusInfoBar.Severity = InfoBarSeverity.Success;
        StatusInfoBar.IsOpen = true;
    }

    private sealed class AppListItem
    {
        public StoredApplicationRecord Record { get; }
        public string ProcessName => Record.ProcessName;
        public string PathDisplay => Record.ExecutablePath ?? "(Path unavailable)";
        public string PublisherDisplay => Record.Publisher ?? "Unknown Publisher";
        public string TotalDownDisplay => ByteFormatter.FormatBytes(Record.TotalInboundBytes);
        public string TotalUpDisplay => ByteFormatter.FormatBytes(Record.TotalOutboundBytes);
        public string LastSeenDisplay => Record.LastSeenUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

        public AppListItem(StoredApplicationRecord record) => Record = record;
    }
}
