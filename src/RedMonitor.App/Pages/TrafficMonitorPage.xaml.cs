using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RedMonitor.App.Helpers;
using RedMonitor.Core.Ipc;
using RedMonitor.Core.Services;

namespace RedMonitor.App.Pages;

public sealed partial class TrafficMonitorPage : Page
{
    private readonly DispatcherTimer _timer;
    private readonly ObservableCollection<ProcessRateItem> _processRates = [];

    public TrafficMonitorPage()
    {
        InitializeComponent();
        ProcessRatesListView.ItemsSource = _processRates;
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
            _processRates.Clear();
            return;
        }

        EmptyHintText.Visibility = snap.IsEtwActive ? Visibility.Collapsed : Visibility.Visible;
        bool maskSpeeds = App.Session.HideNetworkSpeeds;
        ObservableCollectionSync.SyncByKey(
            _processRates,
            snap.TopProcesses,
            item => (item.ProcessId, item.RawProcessName),
            dto => (dto.ProcessId, dto.ProcessName),
            (item, dto) => item.Update(dto, maskSpeeds),
            dto => new ProcessRateItem(dto, maskSpeeds));
    }

    private sealed class ProcessRateItem : ObservableObject
    {
        private string _processName = string.Empty;
        private string _executablePath = string.Empty;
        private string _pidDisplay = string.Empty;
        private string _downSpeedDisplay = string.Empty;
        private string _upSpeedDisplay = string.Empty;

        public int ProcessId { get; }
        public string RawProcessName { get; }
        public string ProcessName { get => _processName; private set => SetField(ref _processName, value); }
        public string ExecutablePath { get => _executablePath; private set => SetField(ref _executablePath, value); }
        public string PidDisplay { get => _pidDisplay; private set => SetField(ref _pidDisplay, value); }
        public string DownSpeedDisplay { get => _downSpeedDisplay; private set => SetField(ref _downSpeedDisplay, value); }
        public string UpSpeedDisplay { get => _upSpeedDisplay; private set => SetField(ref _upSpeedDisplay, value); }

        public ProcessRateItem(ProcessRateDto dto, bool maskSpeeds)
        {
            ProcessId = dto.ProcessId;
            RawProcessName = dto.ProcessName;
            Update(dto, maskSpeeds);
        }

        public void Update(ProcessRateDto dto, bool maskSpeeds)
        {
            ProcessName = dto.IncludesEstimated ? $"{dto.ProcessName} [est]" : dto.ProcessName;
            ExecutablePath = dto.ExecutablePath ?? "(System / Path unavailable)";
            PidDisplay = $"PID {dto.ProcessId}";
            DownSpeedDisplay = maskSpeeds ? "•••" : ByteFormatter.FormatSpeed(dto.DownloadBytesPerSecond);
            UpSpeedDisplay = maskSpeeds ? "•••" : ByteFormatter.FormatSpeed(dto.UploadBytesPerSecond);
        }
    }
}
