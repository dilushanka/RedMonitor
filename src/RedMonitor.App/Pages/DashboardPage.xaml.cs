using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RedMonitor.App.Controls;
using RedMonitor.App.Helpers;
using RedMonitor.Core.Ipc;
using RedMonitor.Core.Models;
using RedMonitor.Core.Services;
using Windows.UI;

namespace RedMonitor.App.Pages;

public sealed partial class DashboardPage : Page
{
    private static readonly SolidColorBrush OnlineBrush = new(Color.FromArgb(255, 16, 185, 129));
    private static readonly SolidColorBrush OfflineBrush = new(Color.FromArgb(255, 239, 68, 68));
    private const string MaskedSpeed = "•••";

    private readonly DispatcherTimer _pollTimer;
    private readonly ObservableCollection<TopAppItem> _topApps = [];
    private readonly ObservableCollection<AdapterPanelItem> _adapters = [];
    private TimeSpan _selectedWindow = TimeSpan.FromMinutes(5);
    private string _viewMode = "graph";
    private bool _updatingAdapters;
    private bool _isRefreshing;
    private int _pollTick;
    private DateTime _speedPreviewUntil = DateTime.MinValue;
    private TimeSpan _cachedHistoryWindow;
    private ulong? _cachedHistoryAdapter;
    private DateTime _cachedHistoryFetchedUtc = DateTime.MinValue;
    private WindowLoadResult? _cachedHistoryResult;

    public DashboardPage()
    {
        InitializeComponent();
        TopAppsListView.ItemsSource = _topApps;
        AdaptersListView.ItemsSource = _adapters;

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _pollTimer.Tick += PollTimer_Tick;

        Loaded += DashboardPage_Loaded;
        Unloaded += DashboardPage_Unloaded;
    }

    private async void DashboardPage_Loaded(object sender, RoutedEventArgs e)
    {
        App.Session.TelemetryUpdated += Session_TelemetryUpdated;
        await App.Session.PollOnceAsync();
        await RefreshRecentAlertsAsync();
        await RefreshBreakdownAndMapAsync();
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
        _pollTick++;
        if (_pollTick % 3 == 0 && _viewMode != "graph")
        {
            await RefreshBreakdownAndMapAsync();
        }

        if (_pollTick % 5 == 0)
        {
            await RefreshRecentAlertsAsync();
        }
    }

    private void Session_TelemetryUpdated(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(async () => await RefreshUiAsync());
    }

    private async Task RefreshUiAsync()
    {
        if (_isRefreshing)
        {
            return;
        }

        _isRefreshing = true;
        try
        {
            UpdateSpeedPrivacyControls();

            if (!App.Session.IsServiceConnected || App.Session.LatestSnapshot is null)
            {
                StatusDot.Background = OfflineBrush;
                ServiceStatusText.Text = "Service Offline";
                ServiceMetricsText.Text = string.Empty;
                ServiceOfflineBar.IsOpen = true;
                if (SpeedsMasked)
                {
                    DownloadSpeedText.Text = MaskedSpeed;
                    UploadSpeedText.Text = MaskedSpeed;
                }

                return;
            }

            LiveSnapshotDto snap = App.Session.LatestSnapshot;
            ServiceStatusDto? status = App.Session.LatestStatus;
            StatusDot.Background = OnlineBrush;
            ServiceOfflineBar.IsOpen = false;
            ServiceStatusText.Text = snap.IsEtwActive
                ? "Connected · ETW + IP Helper Active"
                : "Connected · IP Helper Active (ETW requires elevated service)";

            if (status is not null)
            {
                TimeSpan uptime = status.TimestampUtc - status.StartedAtUtc;
                ServiceMetricsText.Text = $"· Uptime: {FormatUptime(uptime)} · Lost ETW: {status.EtwLostEvents}";
            }

            UpdateAdapterList(snap.Adapters);
            UpdateSelectedAdapterDetail(snap.Adapters);

            bool masked = SpeedsMasked;
            (double downBps, double upBps) = App.Session.GetSelectedSpeeds(snap);
            DownloadSpeedText.Text = masked ? MaskedSpeed : ByteFormatter.FormatSpeed(downBps);
            UploadSpeedText.Text = masked ? MaskedSpeed : ByteFormatter.FormatSpeed(upBps);

            ulong todayTotal = snap.UsageTotals.TodayInboundBytes + snap.UsageTotals.TodayOutboundBytes;
            ulong monthTotal = snap.UsageTotals.MonthInboundBytes + snap.UsageTotals.MonthOutboundBytes;

            TodayUsageText.Text = ByteFormatter.FormatBytes(todayTotal);
            TodayBreakdownText.Text = $"↓ {ByteFormatter.FormatBytes(snap.UsageTotals.TodayInboundBytes)} · ↑ {ByteFormatter.FormatBytes(snap.UsageTotals.TodayOutboundBytes)}";

            MonthUsageText.Text = ByteFormatter.FormatBytes(monthTotal);
            MonthBreakdownText.Text = $"↓ {ByteFormatter.FormatBytes(snap.UsageTotals.MonthInboundBytes)} · ↑ {ByteFormatter.FormatBytes(snap.UsageTotals.MonthOutboundBytes)}";

            int upNicCount = snap.Adapters.Count(a => a.Adapter.Status == AdapterOperationalStatus.Up && a.Adapter.Kind != AdapterKind.Loopback);
            ActiveConnectionsText.Text = $"{snap.ActiveConnections.ToString(CultureInfo.CurrentCulture)} conns";
            ActiveAppsDetailText.Text = $"{snap.ActiveApplications} active apps · {upNicCount} NICs up";

            WindowLoadResult windowData = await LoadWindowPointsAsync(snap);
            TrafficGraph.SetData(windowData.Points);
            UpdateGraphAndPeakMetrics(windowData.Points, snap.UsageTotals, masked);
            TrafficStatsBar.Update(
                windowData.WindowDownBytes,
                windowData.WindowUpBytes,
                downBps,
                upBps,
                windowData.WanDownBytes,
                windowData.WanUpBytes,
                windowData.LanDownBytes,
                windowData.LanUpBytes,
                masked);

            UpdateTopAppsPanel(snap, masked);
            UpdateAdaptersPanel(snap.Adapters, masked);
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private bool SpeedsMasked => App.Session.HideNetworkSpeeds && DateTime.UtcNow >= _speedPreviewUntil;

    private void UpdateSpeedPrivacyControls()
    {
        PreviewSpeedsButton.Visibility = App.Session.HideNetworkSpeeds
            ? Visibility.Visible
            : Visibility.Collapsed;
        PreviewSpeedsButtonText.Text = SpeedsMasked ? "Preview speeds" : "Hide preview";
    }

    private void PreviewSpeedsButton_Click(object sender, RoutedEventArgs e)
    {
        _speedPreviewUntil = SpeedsMasked
            ? DateTime.UtcNow.AddSeconds(10)
            : DateTime.MinValue;

        UpdateSpeedPrivacyControls();
        if (App.Session.LatestSnapshot is not null)
        {
            _ = RefreshUiAsync();
        }

        if (_viewMode != "graph")
        {
            _ = RefreshBreakdownAndMapAsync();
        }
    }

    private sealed record WindowLoadResult(
        IReadOnlyList<GraphDataPoint> Points,
        double WindowDownBytes,
        double WindowUpBytes,
        double WanDownBytes,
        double WanUpBytes,
        double LanDownBytes,
        double LanUpBytes);

    private async Task<WindowLoadResult> LoadWindowPointsAsync(LiveSnapshotDto snap)
    {
        if (_selectedWindow <= TimeSpan.FromHours(1))
        {
            IReadOnlyList<GraphDataPoint> points = App.Session.GraphBuffer.GetWindow(_selectedWindow, snap.TimestampUtc);
            double downBytes = points.Sum(p => p.DownloadBytesPerSecond);
            double upBytes = points.Sum(p => p.UploadBytesPerSecond);

            bool selectedIsLan = App.Session.SelectedAdapterLuid is ulong selectedLuid &&
                snap.Adapters.Any(a => a.Adapter.InterfaceLuid == selectedLuid && (a.Adapter.IsVirtual || a.Adapter.Kind == AdapterKind.Loopback));

            if (selectedIsLan)
            {
                return new WindowLoadResult(points, downBytes, upBytes, 0, 0, downBytes, upBytes);
            }

            IReadOnlyList<GraphDataPoint> lanPoints = App.Session.LanGraphBuffer.GetWindow(_selectedWindow, snap.TimestampUtc);
            double lanDown = App.Session.SelectedAdapterLuid is null ? lanPoints.Sum(p => p.DownloadBytesPerSecond) : 0;
            double lanUp = App.Session.SelectedAdapterLuid is null ? lanPoints.Sum(p => p.UploadBytesPerSecond) : 0;

            return new WindowLoadResult(points, downBytes, upBytes, downBytes, upBytes, lanDown, lanUp);
        }

        if (_cachedHistoryResult is not null &&
            _cachedHistoryWindow == _selectedWindow &&
            _cachedHistoryAdapter == App.Session.SelectedAdapterLuid &&
            (DateTime.UtcNow - _cachedHistoryFetchedUtc) < TimeSpan.FromSeconds(15))
        {
            return _cachedHistoryResult;
        }

        IReadOnlyList<AdapterTrafficBucket> buckets = await App.Session.QueryHistoryAsync(_selectedWindow, App.Session.SelectedAdapterLuid);
        HashSet<ulong> lanLuids = snap.Adapters
            .Where(a => a.Adapter.IsVirtual || a.Adapter.Kind == AdapterKind.Loopback)
            .Select(a => a.Adapter.InterfaceLuid)
            .ToHashSet();

        double totalDown = 0;
        double totalUp = 0;
        double wanDown = 0;
        double wanUp = 0;
        double lanBucketDown = 0;
        double lanBucketUp = 0;

        foreach (AdapterTrafficBucket bucket in buckets)
        {
            totalDown += bucket.InboundBytes;
            totalUp += bucket.OutboundBytes;

            if (lanLuids.Contains(bucket.InterfaceLuid))
            {
                lanBucketDown += bucket.InboundBytes;
                lanBucketUp += bucket.OutboundBytes;
            }
            else
            {
                wanDown += bucket.InboundBytes;
                wanUp += bucket.OutboundBytes;
            }
        }

        List<GraphDataPoint> aggregated = buckets
            .GroupBy(b => b.BucketStartUtc)
            .OrderBy(g => g.Key)
            .Select(g => new GraphDataPoint(
                g.Key,
                g.Sum(x => (double)x.InboundBytes) / 60.0,
                g.Sum(x => (double)x.OutboundBytes) / 60.0))
            .ToList();

        WindowLoadResult result = new(aggregated, totalDown, totalUp, wanDown, wanUp, lanBucketDown, lanBucketUp);
        _cachedHistoryWindow = _selectedWindow;
        _cachedHistoryAdapter = App.Session.SelectedAdapterLuid;
        _cachedHistoryFetchedUtc = DateTime.UtcNow;
        _cachedHistoryResult = result;
        return result;
    }

    private void UpdateGraphAndPeakMetrics(IReadOnlyList<GraphDataPoint> points, UsageTotals totals, bool maskSpeeds)
    {
        double peakDown = 0;
        double peakUp = 0;
        double sumDown = 0;
        double sumUp = 0;

        foreach (GraphDataPoint pt in points)
        {
            peakDown = Math.Max(peakDown, pt.DownloadBytesPerSecond);
            peakUp = Math.Max(peakUp, pt.UploadBytesPerSecond);
            sumDown += pt.DownloadBytesPerSecond;
            sumUp += pt.UploadBytesPerSecond;
        }

        double avgDown = points.Count > 0 ? sumDown / points.Count : 0;
        double avgUp = points.Count > 0 ? sumUp / points.Count : 0;

        PeakDownText.Text = maskSpeeds
            ? $"Peak: {MaskedSpeed} · Total: {ByteFormatter.FormatBytes(totals.TotalInboundBytes)}"
            : $"Peak: {ByteFormatter.FormatSpeed(peakDown)} · Total: {ByteFormatter.FormatBytes(totals.TotalInboundBytes)}";
        PeakUpText.Text = maskSpeeds
            ? $"Peak: {MaskedSpeed} · Total: {ByteFormatter.FormatBytes(totals.TotalOutboundBytes)}"
            : $"Peak: {ByteFormatter.FormatSpeed(peakUp)} · Total: {ByteFormatter.FormatBytes(totals.TotalOutboundBytes)}";
        GraphSummaryText.Text = maskSpeeds
            ? $"Avg ↓ {MaskedSpeed} · Avg ↑ {MaskedSpeed} · {points.Count} pts"
            : $"Avg ↓ {ByteFormatter.FormatSpeed(avgDown)} · Avg ↑ {ByteFormatter.FormatSpeed(avgUp)} · {points.Count} pts";
    }

    private void UpdateTopAppsPanel(LiveSnapshotDto snap, bool maskSpeeds)
    {
        EtwModeHintText.Text = snap.IsEtwActive ? "ETW Live Attribution" : "ETW Inactive (Run service elevated)";

        if (snap.TopProcesses.Count == 0)
        {
            _topApps.Clear();
            NoTopAppsText.Visibility = Visibility.Visible;
            return;
        }

        NoTopAppsText.Visibility = Visibility.Collapsed;
        List<ProcessRateDto> top = snap.TopProcesses.Take(8).ToList();
        double maxTotal = Math.Max(1.0, top.Max(p => p.DownloadBytesPerSecond + p.UploadBytesPerSecond));

        ObservableCollectionSync.SyncByKey(
            _topApps,
            top,
            item => (item.ProcessId, item.ProcessName),
            dto => (dto.ProcessId, dto.ProcessName),
            (item, dto) => item.Update(dto, maxTotal, maskSpeeds),
            dto => new TopAppItem(dto, maxTotal, maskSpeeds));
    }

    private void UpdateAdaptersPanel(IReadOnlyList<AdapterRateDto> adapters, bool maskSpeeds)
    {
        List<AdapterRateDto> active = adapters
            .Where(a => a.Adapter.Status == AdapterOperationalStatus.Up && a.Adapter.Kind != AdapterKind.Loopback)
            .OrderBy(a => a.Adapter.IsVirtual)
            .ThenByDescending(a => a.DownloadBytesPerSecond + a.UploadBytesPerSecond)
            .ToList();

        ObservableCollectionSync.SyncByKey(
            _adapters,
            active,
            item => item.InterfaceLuid,
            dto => dto.Adapter.InterfaceLuid,
            (item, dto) => item.Update(dto, maskSpeeds),
            dto => new AdapterPanelItem(dto, maskSpeeds));
    }

    private async Task RefreshRecentAlertsAsync()
    {
        IReadOnlyList<AlertRecord> alerts = await App.Session.QueryAlertsAsync();
        if (alerts.Count == 0)
        {
            RecentAlertsListView.ItemsSource = Array.Empty<RecentAlertItem>();
            NoAlertsText.Visibility = Visibility.Visible;
            return;
        }

        NoAlertsText.Visibility = Visibility.Collapsed;
        RecentAlertsListView.ItemsSource = alerts
            .Take(4)
            .Select(a => new RecentAlertItem(a))
            .ToList();
    }

    private void UpdateSelectedAdapterDetail(IReadOnlyList<AdapterRateDto> adapters)
    {
        if (App.Session.SelectedAdapterLuid is null)
        {
            int physicalUp = adapters.Count(a => !a.Adapter.IsVirtual && a.Adapter.Status == AdapterOperationalStatus.Up);
            SelectedAdapterDetailText.Text = $"Scope: All Physical Adapters ({physicalUp} active)";
            return;
        }

        AdapterRateDto? match = adapters.FirstOrDefault(a => a.Adapter.InterfaceLuid == App.Session.SelectedAdapterLuid.Value);
        SelectedAdapterDetailText.Text = match is not null
            ? $"Adapter: {match.Adapter.Description} · {match.Adapter.Kind} · Status: {match.Adapter.Status} · Index #{match.Adapter.InterfaceIndex}"
            : "Adapter not found";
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
        if (!IsLoaded || _updatingAdapters)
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
        if (!IsLoaded)
        {
            return;
        }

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
        App.Session.LanGraphBuffer.Clear();
        TrafficGraph.SetData([]);
        TrafficStatsBar.Update(0, 0, 0, 0, 0, 0, 0, 0);
    }

    private async void ReconnectButton_Click(object sender, RoutedEventArgs e)
    {
        await App.Session.PollOnceAsync();
        await RefreshRecentAlertsAsync();
        await RefreshBreakdownAndMapAsync();
    }

    private async void ViewModeButtons_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || TrafficGraph is null || BreakdownViewPanel is null || WorldMap is null)
        {
            return;
        }

        string tag = (ViewModeButtons.SelectedItem as RadioButton)?.Tag as string ?? "graph";
        _viewMode = tag;

        TrafficGraph.Visibility = tag == "graph" ? Visibility.Visible : Visibility.Collapsed;
        BreakdownViewPanel.Visibility = tag == "breakdown" ? Visibility.Visible : Visibility.Collapsed;
        WorldMap.Visibility = tag == "map" ? Visibility.Visible : Visibility.Collapsed;

        if (tag != "graph")
        {
            await RefreshBreakdownAndMapAsync();
        }
    }

    private async Task RefreshBreakdownAndMapAsync()
    {
        IReadOnlyList<ConnectionViewDto> connections = await App.Session.QueryConnectionsAsync();
        LiveSnapshotDto? snap = App.Session.LatestSnapshot;

        // Apps column (prefer live ETW rates, fallback to connection counts)
        if (snap is not null && snap.TopProcesses.Count > 0)
        {
            bool maskSpeeds = SpeedsMasked;
            BreakdownAppsList.ItemsSource = snap.TopProcesses
                .Take(12)
                .Select(p => new BreakdownItem(
                    p.ProcessName,
                    maskSpeeds
                        ? MaskedSpeed
                        : ByteFormatter.FormatSpeed(p.DownloadBytesPerSecond + p.UploadBytesPerSecond)))
                .ToList();
        }
        else
        {
            BreakdownAppsList.ItemsSource = connections
                .GroupBy(c => c.ProcessName)
                .OrderByDescending(g => g.Count())
                .Take(12)
                .Select(g => new BreakdownItem(g.Key, $"{g.Count()} conns"))
                .ToList();
        }

        // Hosts column
        BreakdownHostsList.ItemsSource = connections
            .Where(c => c.RemotePort > 0 && c.RemoteAddress != "0.0.0.0" && c.RemoteAddress != "::")
            .GroupBy(c => string.IsNullOrWhiteSpace(c.Hostname) ? c.RemoteAddress : c.Hostname!)
            .OrderByDescending(g => g.Count())
            .Take(12)
            .Select(g => new BreakdownItem(g.Key, $"{g.Count()}"))
            .ToList();

        // Traffic Type column
        BreakdownTypesList.ItemsSource = connections
            .GroupBy(c => TrafficTypeClassifier.Classify(c.Protocol, c.RemotePort, c.LocalPort))
            .OrderByDescending(g => g.Count())
            .Take(12)
            .Select(g => new BreakdownItem(g.Key, $"{g.Count()}"))
            .ToList();

        // Countries + WAN/LAN + World Map pins
        int wanCount = 0;
        int lanCount = 0;
        Dictionary<string, int> countryCounts = [];
        Dictionary<string, (double Lat, double Lon, int Count)> pinBuckets = [];

        foreach (ConnectionViewDto conn in connections)
        {
            if (!IPAddress.TryParse(conn.RemoteAddress, out IPAddress? ip) ||
                ip.Equals(IPAddress.Any) ||
                ip.Equals(IPAddress.IPv6Any) ||
                IPAddress.IsLoopback(ip))
            {
                continue;
            }

            if (IpAddressClassifier.IsPrivateOrLocal(ip))
            {
                lanCount++;
                countryCounts["Local Network"] = countryCounts.GetValueOrDefault("Local Network") + 1;
                continue;
            }

            wanCount++;
            GeoLocationInfo? geo = App.Session.GeoIpCache.GetOrSchedule(ip, App.Session.GeoIpEnabled);
            string countryName = geo?.Country ?? (App.Session.GeoIpEnabled ? "Resolving..." : "Public IP (GeoIP Off)");
            countryCounts[countryName] = countryCounts.GetValueOrDefault(countryName) + 1;

            if (geo is not null && (geo.Latitude != 0 || geo.Longitude != 0))
            {
                pinBuckets.TryGetValue(geo.Country, out (double Lat, double Lon, int Count) existing);
                pinBuckets[geo.Country] = (geo.Latitude, geo.Longitude, existing.Count + 1);
            }
        }

        WanLanSummaryText.Text = $"WAN remote connections: {wanCount} · LAN connections: {lanCount}";
        BreakdownCountriesList.ItemsSource = countryCounts
            .OrderByDescending(kvp => kvp.Value)
            .Take(12)
            .Select(kvp => new BreakdownItem(kvp.Key, $"{kvp.Value}"))
            .ToList();

        List<MapEndpointPin> pins = pinBuckets
            .Select(kvp => new MapEndpointPin(kvp.Key, kvp.Value.Lat, kvp.Value.Lon, kvp.Value.Count))
            .ToList();
        WorldMap.SetData(pins, App.Session.GeoIpEnabled);
    }

    private sealed record BreakdownItem(string Label, string Value);

    private static string FormatUptime(TimeSpan uptime)
    {
        if (uptime.TotalDays >= 1)
        {
            return $"{(int)uptime.TotalDays}d {uptime.Hours}h {uptime.Minutes}m";
        }

        return uptime.TotalHours >= 1
            ? $"{uptime.Hours}h {uptime.Minutes}m {uptime.Seconds}s"
            : $"{uptime.Minutes}m {uptime.Seconds}s";
    }

    private sealed class TopAppItem : ObservableObject
    {
        private string _nameDisplay = string.Empty;
        private string _downDisplay = string.Empty;
        private string _upDisplay = string.Empty;
        private double _relativePercent;

        public int ProcessId { get; }
        public string ProcessName { get; }
        public string NameDisplay { get => _nameDisplay; private set => SetField(ref _nameDisplay, value); }
        public string DownDisplay { get => _downDisplay; private set => SetField(ref _downDisplay, value); }
        public string UpDisplay { get => _upDisplay; private set => SetField(ref _upDisplay, value); }
        public double RelativePercent { get => _relativePercent; private set => SetField(ref _relativePercent, value); }

        public TopAppItem(ProcessRateDto dto, double maxTotal, bool maskSpeeds)
        {
            ProcessId = dto.ProcessId;
            ProcessName = dto.ProcessName;
            Update(dto, maxTotal, maskSpeeds);
        }

        public void Update(ProcessRateDto dto, double maxTotal, bool maskSpeeds)
        {
            string est = dto.IncludesEstimated ? " [est]" : string.Empty;
            NameDisplay = $"{dto.ProcessName} ({dto.ProcessId}){est}";
            DownDisplay = maskSpeeds ? $"↓ {MaskedSpeed}" : $"↓ {ByteFormatter.FormatSpeed(dto.DownloadBytesPerSecond)}";
            UpDisplay = maskSpeeds ? $"↑ {MaskedSpeed}" : $"↑ {ByteFormatter.FormatSpeed(dto.UploadBytesPerSecond)}";
            RelativePercent = Math.Clamp(((dto.DownloadBytesPerSecond + dto.UploadBytesPerSecond) / maxTotal) * 100.0, 2.0, 100.0);
        }
    }

    private sealed class AdapterPanelItem : ObservableObject
    {
        private string _name = string.Empty;
        private string _subtitle = string.Empty;
        private string _downDisplay = string.Empty;
        private string _upDisplay = string.Empty;

        public ulong InterfaceLuid { get; }
        public string Name { get => _name; private set => SetField(ref _name, value); }
        public string Subtitle { get => _subtitle; private set => SetField(ref _subtitle, value); }
        public string DownDisplay { get => _downDisplay; private set => SetField(ref _downDisplay, value); }
        public string UpDisplay { get => _upDisplay; private set => SetField(ref _upDisplay, value); }

        public AdapterPanelItem(AdapterRateDto dto, bool maskSpeeds)
        {
            InterfaceLuid = dto.Adapter.InterfaceLuid;
            Update(dto, maskSpeeds);
        }

        public void Update(AdapterRateDto dto, bool maskSpeeds)
        {
            Name = dto.Adapter.Name;
            Subtitle = $"{dto.Adapter.Kind} · {(dto.Adapter.IsVirtual ? "Virtual" : "Physical")}";
            DownDisplay = maskSpeeds ? $"↓ {MaskedSpeed}" : $"↓ {ByteFormatter.FormatSpeed(dto.DownloadBytesPerSecond)}";
            UpDisplay = maskSpeeds ? $"↑ {MaskedSpeed}" : $"↑ {ByteFormatter.FormatSpeed(dto.UploadBytesPerSecond)}";
        }
    }

    private sealed class RecentAlertItem
    {
        public string Title { get; }
        public string Detail { get; }

        public RecentAlertItem(AlertRecord alert)
        {
            Title = alert.Title;
            Detail = $"{alert.CreatedUtc.ToLocalTime():g} · {alert.Message}";
        }
    }
}
