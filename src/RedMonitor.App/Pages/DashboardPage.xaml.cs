using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RedMonitor.Core.Ipc;
using RedMonitor.Core.Models;
using RedMonitor.Core.Services;
using Windows.UI;

namespace RedMonitor.App.Pages;

public sealed partial class DashboardPage : Page
{
    private static readonly SolidColorBrush OnlineBrush = new(Color.FromArgb(255, 16, 185, 129));
    private static readonly SolidColorBrush OfflineBrush = new(Color.FromArgb(255, 239, 68, 68));

    private readonly DispatcherTimer _pollTimer;
    private TimeSpan _selectedWindow = TimeSpan.FromSeconds(60);
    private bool _updatingAdapters;

    public DashboardPage()
    {
        InitializeComponent();

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _pollTimer.Tick += PollTimer_Tick;

        Loaded += DashboardPage_Loaded;
        Unloaded += DashboardPage_Unloaded;
    }

    private async void DashboardPage_Loaded(object sender, RoutedEventArgs e)
    {
        App.Session.TelemetryUpdated += Session_TelemetryUpdated;
        await App.Session.PollOnceAsync();
        _pollTimer.Start();
    }

    private void DashboardPage_Unloaded(object sender, RoutedEventArgs e)
    {
        _pollTimer.Stop();
        App.Session.TelemetryUpdated -= Session_TelemetryUpdated;
    }

    private async void PollTimer_Tick(object? sender, object e)
    {
        await App.Session.PollOnceAsync();
    }

    private void Session_TelemetryUpdated(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(async () => await RefreshUiAsync());
    }

    private async Task RefreshUiAsync()
    {
        if (!App.Session.IsServiceConnected || App.Session.LatestSnapshot is null)
        {
            StatusDot.Background = OfflineBrush;
            ServiceStatusText.Text = "Service Offline";
            ServiceOfflineBar.IsOpen = true;
            return;
        }

        LiveSnapshotDto snap = App.Session.LatestSnapshot;
        StatusDot.Background = OnlineBrush;
        ServiceOfflineBar.IsOpen = false;
        ServiceStatusText.Text = snap.IsEtwActive
            ? "Connected · ETW + IP Helper Active"
            : "Connected · IP Helper Active (ETW requires elevated service)";

        UpdateAdapterList(snap.Adapters);

        (double downBps, double upBps) = App.Session.GetSelectedSpeeds(snap);
        DownloadSpeedText.Text = ByteFormatter.FormatSpeed(downBps);
        UploadSpeedText.Text = ByteFormatter.FormatSpeed(upBps);

        ulong todayTotal = snap.UsageTotals.TodayInboundBytes + snap.UsageTotals.TodayOutboundBytes;
        ulong monthTotal = snap.UsageTotals.MonthInboundBytes + snap.UsageTotals.MonthOutboundBytes;

        TodayUsageText.Text = ByteFormatter.FormatBytes(todayTotal);
        MonthUsageText.Text = ByteFormatter.FormatBytes(monthTotal);
        TotalDownText.Text = ByteFormatter.FormatBytes(snap.UsageTotals.TotalInboundBytes);
        TotalUpText.Text = ByteFormatter.FormatBytes(snap.UsageTotals.TotalOutboundBytes);
        ActiveConnectionsText.Text = snap.ActiveConnections.ToString(System.Globalization.CultureInfo.CurrentCulture);
        ActiveAppsText.Text = snap.ActiveApplications.ToString(System.Globalization.CultureInfo.CurrentCulture);

        if (_selectedWindow <= TimeSpan.FromHours(1))
        {
            TrafficGraph.SetData(App.Session.GraphBuffer.GetWindow(_selectedWindow, snap.TimestampUtc));
        }
        else
        {
            IReadOnlyList<AdapterTrafficBucket> buckets = await App.Session.QueryHistoryAsync(_selectedWindow, App.Session.SelectedAdapterLuid);
            List<GraphDataPoint> historicalPoints = buckets
                .GroupBy(b => b.BucketStartUtc)
                .OrderBy(g => g.Key)
                .Select(g => new GraphDataPoint(
                    g.Key,
                    g.Sum(x => (double)x.InboundBytes) / 60.0,
                    g.Sum(x => (double)x.OutboundBytes) / 60.0))
                .ToList();
            TrafficGraph.SetData(historicalPoints);
        }
    }

    private void UpdateAdapterList(IReadOnlyList<AdapterRateDto> adapters)
    {
        if (AdapterComboBox.Items.Count > 0 && AdapterComboBox.Items.Count == adapters.Count + 1)
        {
            return;
        }

        _updatingAdapters = true;
        try
        {
            ulong? selected = App.Session.SelectedAdapterLuid;
            AdapterComboBox.Items.Clear();
            AdapterComboBox.Items.Add(new ComboBoxItem { Content = "All Physical Adapters", Tag = null });

            int selectedIndex = 0;
            for (int i = 0; i < adapters.Count; i++)
            {
                NetworkAdapterInfo adapter = adapters[i].Adapter;
                AdapterComboBox.Items.Add(new ComboBoxItem
                {
                    Content = $"{adapter.Name} ({adapter.Kind})",
                    Tag = adapter.InterfaceLuid
                });

                if (selected.HasValue && adapter.InterfaceLuid == selected.Value)
                {
                    selectedIndex = i + 1;
                }
            }

            AdapterComboBox.SelectedIndex = selectedIndex;
        }
        finally
        {
            _updatingAdapters = false;
        }
    }

    private void AdapterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingAdapters)
        {
            return;
        }

        if (AdapterComboBox.SelectedItem is ComboBoxItem item)
        {
            App.Session.SelectedAdapterLuid = item.Tag is ulong luid ? luid : null;
            App.Session.GraphBuffer.Clear();
        }
    }

    private async void WindowComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WindowComboBox.SelectedItem is ComboBoxItem item &&
            item.Tag is string secondsStr &&
            int.TryParse(secondsStr, out int seconds))
        {
            _selectedWindow = TimeSpan.FromSeconds(seconds);
            await RefreshUiAsync();
        }
    }

    private void PauseToggleButton_Click(object sender, RoutedEventArgs e)
    {
        if (PauseToggleButton.IsChecked == true)
        {
            App.Session.GraphBuffer.Pause();
            PauseToggleButton.Content = "Resume";
        }
        else
        {
            App.Session.GraphBuffer.Resume();
            PauseToggleButton.Content = "Pause";
        }
    }

    private void ClearGraphButton_Click(object sender, RoutedEventArgs e)
    {
        App.Session.GraphBuffer.Clear();
        TrafficGraph.SetData([]);
    }

    private async void ReconnectButton_Click(object sender, RoutedEventArgs e)
    {
        await App.Session.PollOnceAsync();
    }
}
