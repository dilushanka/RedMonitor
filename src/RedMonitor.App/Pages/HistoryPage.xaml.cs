using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RedMonitor.Core.Models;
using RedMonitor.Core.Services;

namespace RedMonitor.App.Pages;

public sealed partial class HistoryPage : Page
{
    private IReadOnlyList<AppTrafficBucket> _currentBuckets = [];
    private TimeSpan _window = TimeSpan.FromHours(24);

    public HistoryPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        string? filter = string.IsNullOrWhiteSpace(SearchBox.Text) ? null : SearchBox.Text.Trim();
        _currentBuckets = await App.Session.QueryAppHistoryAsync(_window, filter);
        HistoryListView.ItemsSource = _currentBuckets.Select(b => new HistoryRowItem(b)).ToList();

        IReadOnlyList<AdapterTrafficBucket> adapterBuckets = await App.Session.QueryHistoryAsync(_window, App.Session.SelectedAdapterLuid);
        List<GraphDataPoint> points = adapterBuckets
            .GroupBy(b => b.BucketStartUtc)
            .OrderBy(g => g.Key)
            .Select(g => new GraphDataPoint(
                g.Key,
                g.Sum(x => (double)x.InboundBytes) / 60.0,
                g.Sum(x => (double)x.OutboundBytes) / 60.0))
            .ToList();

        HistoryGraph.SetData(points);
    }

    private async void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => await LoadAsync();

    private async void RangeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        if (RangeComboBox.SelectedItem is ComboBoxItem item &&
            item.Tag is string secondsStr &&
            int.TryParse(secondsStr, out int seconds))
        {
            _window = TimeSpan.FromSeconds(seconds);
            await LoadAsync();
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void ExportCsvButton_Click(object sender, RoutedEventArgs e)
    {
        await SaveExportAsync("network_history.csv", ReportExporter.ExportAppBucketsToCsv(_currentBuckets));
    }

    private async void ExportJsonButton_Click(object sender, RoutedEventArgs e)
    {
        await SaveExportAsync("network_history.json", ReportExporter.ExportToJson(_currentBuckets));
    }

    private async Task SaveExportAsync(string fileName, string content)
    {
        string docsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RedMonitor");
        Directory.CreateDirectory(docsDir);
        string path = Path.Combine(docsDir, $"{DateTime.Now:yyyyMMdd_HHmmss}_{fileName}");
        await File.WriteAllTextAsync(path, content);

        ExportInfoBar.Title = "History Exported";
        ExportInfoBar.Message = $"Saved to {path}";
        ExportInfoBar.IsOpen = true;
    }

    private sealed class HistoryRowItem
    {
        public string TimestampDisplay { get; }
        public string ProcessName { get; }
        public string InboundDisplay { get; }
        public string OutboundDisplay { get; }

        public HistoryRowItem(AppTrafficBucket bucket)
        {
            TimestampDisplay = bucket.BucketStartUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
            ProcessName = bucket.IncludesEstimated ? $"{bucket.ProcessName} [est]" : bucket.ProcessName;
            InboundDisplay = ByteFormatter.FormatBytes(bucket.InboundBytes);
            OutboundDisplay = ByteFormatter.FormatBytes(bucket.OutboundBytes);
        }
    }
}
