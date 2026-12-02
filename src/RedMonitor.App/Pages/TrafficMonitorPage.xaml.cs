using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RedMonitor.Core.Ipc;
using RedMonitor.Core.Services;

namespace RedMonitor.App.Pages;

public sealed partial class TrafficMonitorPage : Page
{
    private readonly DispatcherTimer _timer;

    public TrafficMonitorPage()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += async (_, _) =>
        {
            await App.Session.PollOnceAsync();
            Refresh();
        };

        Loaded += (_, _) =>
        {
            Refresh();
            _timer.Start();
        };
        Unloaded += (_, _) => _timer.Stop();
    }

    private void Refresh()
    {
        LiveSnapshotDto? snap = App.Session.LatestSnapshot;
        if (snap is null)
        {
            ProcessRatesListView.ItemsSource = Array.Empty<ProcessRateItem>();
            return;
        }

        EmptyHintText.Visibility = snap.IsEtwActive ? Visibility.Collapsed : Visibility.Visible;
        ProcessRatesListView.ItemsSource = snap.TopProcesses.Select(p => new ProcessRateItem(p)).ToList();
    }

    private sealed class ProcessRateItem
    {
        public string ProcessName { get; }
        public string ExecutablePath { get; }
        public string PidDisplay { get; }
        public string DownSpeedDisplay { get; }
        public string UpSpeedDisplay { get; }

        public ProcessRateItem(ProcessRateDto dto)
        {
            ProcessName = dto.IncludesEstimated ? $"{dto.ProcessName} [est]" : dto.ProcessName;
            ExecutablePath = dto.ExecutablePath ?? "(System / Path unavailable)";
            PidDisplay = $"PID {dto.ProcessId}";
            DownSpeedDisplay = ByteFormatter.FormatSpeed(dto.DownloadBytesPerSecond);
            UpSpeedDisplay = ByteFormatter.FormatSpeed(dto.UploadBytesPerSecond);
        }
    }
}
