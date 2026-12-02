using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RedMonitor.Core.Ipc;
using RedMonitor.Core.Models;

namespace RedMonitor.App.Pages;

public sealed partial class ConnectionsPage : Page
{
    private IReadOnlyList<ConnectionViewDto> _allConnections = [];

    public ConnectionsPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _allConnections = await App.Session.QueryConnectionsAsync();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (ConnectionsListView is null || SearchBox is null || ProtocolComboBox is null)
        {
            return;
        }

        string query = SearchBox.Text?.Trim() ?? string.Empty;
        string protoTag = (ProtocolComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "all";

        IEnumerable<ConnectionViewDto> filtered = _allConnections;

        if (protoTag == "tcp")
        {
            filtered = filtered.Where(c => c.Protocol == TransportProtocol.Tcp);
        }
        else if (protoTag == "udp")
        {
            filtered = filtered.Where(c => c.Protocol == TransportProtocol.Udp);
        }

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(c =>
                c.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                c.LocalAddress.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                c.RemoteAddress.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (c.Hostname?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                c.LocalPort.ToString(System.Globalization.CultureInfo.InvariantCulture).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                c.RemotePort.ToString(System.Globalization.CultureInfo.InvariantCulture).Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        ConnectionsListView.ItemsSource = filtered.Select(c => new ConnectionListItem(c)).ToList();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void ProtocolComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void ScanLanButton_Click(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<LanDeviceDto> devices = await App.Session.QueryLanDevicesAsync();
        string summary = devices.Count == 0
            ? "No neighbor devices found (or RedMonitor.Service is offline)."
            : string.Join(Environment.NewLine, devices.Take(20).Select(d => $"{d.IpAddress,-18} {d.MacAddress,-20} ({d.State})"));

        ContentDialog dialog = new()
        {
            Title = $"LAN Devices ({devices.Count} discovered via ARP/NDP)",
            Content = new TextBlock { Text = summary, FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap },
            CloseButtonText = "Close",
            XamlRoot = XamlRoot
        };
        await dialog.ShowAsync();
    }

    private sealed class ConnectionListItem
    {
        public string AppDisplay { get; }
        public string ProtocolDisplay { get; }
        public string LocalEndpoint { get; }
        public string RemoteEndpoint { get; }
        public string HostnameDisplay { get; }
        public string StateDisplay { get; }

        public ConnectionListItem(ConnectionViewDto dto)
        {
            AppDisplay = $"{dto.ProcessName} ({dto.ProcessId})";
            ProtocolDisplay = dto.Protocol.ToString().ToUpperInvariant();
            LocalEndpoint = $"{dto.LocalAddress}:{dto.LocalPort}";
            RemoteEndpoint = dto.RemotePort > 0 ? $"{dto.RemoteAddress}:{dto.RemotePort}" : dto.RemoteAddress;
            HostnameDisplay = dto.Hostname ?? "-";
            StateDisplay = dto.Protocol == TransportProtocol.Tcp ? dto.State.ToString() : "Stateless";
        }
    }
}
