using System.Text.Json;
using Microsoft.UI.Xaml;
using RedMonitor.Core.Ipc;
using RedMonitor.Core.Models;
using RedMonitor.Core.Services;

namespace RedMonitor.App.Services;

/// <summary>
/// Manages IPC polling to <c>RedMonitor.Service</c>, live graph buffering,
/// selected adapter state, and application theme.
/// </summary>
public sealed class AppSessionService : IDisposable
{
    private static readonly string OverlaySettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RedMonitor",
        "overlay_settings.json");

    private readonly NamedPipeIpcClient _ipcClient = new();
    private readonly SemaphoreSlim _pollGate = new(1, 1);

    public LiveGraphBuffer GraphBuffer { get; } = new(maxPoints: 3600);

    public LiveGraphBuffer LanGraphBuffer { get; } = new(maxPoints: 3600);

    public GeoIpLookupCache GeoIpCache { get; } = new();

    public LiveSnapshotDto? LatestSnapshot { get; private set; }

    public ServiceStatusDto? LatestStatus { get; private set; }

    public bool IsServiceConnected { get; private set; }

    public string? ConnectionError { get; private set; }

    public ulong? SelectedAdapterLuid { get; set; }

    public bool MinimizeToTray { get; set; } = true;

    public bool ShowTaskbarSpeedOverlay { get; private set; } = true;

    public bool IsSpeedOverlayLocked { get; private set; } = true;

    public int? SpeedOverlayX { get; private set; }

    public int? SpeedOverlayY { get; private set; }

    public bool GeoIpEnabled { get; set; }

    public bool AutoDownloadUpdates { get; private set; }

    public bool HideNetworkSpeeds { get; private set; }

    public ElementTheme CurrentTheme { get; private set; } = ElementTheme.Default;

    public event EventHandler? TelemetryUpdated;

    public event EventHandler<ElementTheme>? ThemeChanged;

    public event EventHandler<bool>? TaskbarSpeedOverlayChanged;

    public event EventHandler<bool>? SpeedOverlayLockChanged;

    public event EventHandler? SpeedOverlayResetRequested;

    public event EventHandler<bool>? AutoDownloadUpdatesChanged;

    public event EventHandler<bool>? NetworkSpeedVisibilityChanged;

    public AppSessionService()
    {
        LoadOverlaySettings();
    }

    public void SetTaskbarSpeedOverlay(bool enabled)
    {
        ShowTaskbarSpeedOverlay = enabled;
        TaskbarSpeedOverlayChanged?.Invoke(this, enabled);
    }

    public void SetSpeedOverlayLocked(bool locked)
    {
        if (IsSpeedOverlayLocked == locked)
        {
            return;
        }

        IsSpeedOverlayLocked = locked;
        SaveOverlaySettings();
        SpeedOverlayLockChanged?.Invoke(this, locked);
    }

    public void SetAutoDownloadUpdates(bool enabled)
    {
        if (AutoDownloadUpdates == enabled)
        {
            return;
        }

        AutoDownloadUpdates = enabled;
        SaveOverlaySettings();
        AutoDownloadUpdatesChanged?.Invoke(this, enabled);
    }

    public void SetHideNetworkSpeeds(bool hidden)
    {
        if (HideNetworkSpeeds == hidden)
        {
            return;
        }

        HideNetworkSpeeds = hidden;
        SaveOverlaySettings();
        NetworkSpeedVisibilityChanged?.Invoke(this, hidden);
    }

    public void SaveSpeedOverlayPosition(int x, int y)
    {
        SpeedOverlayX = x;
        SpeedOverlayY = y;
        SaveOverlaySettings();
    }

    public void ResetSpeedOverlayPosition()
    {
        SpeedOverlayX = null;
        SpeedOverlayY = null;
        SaveOverlaySettings();
        SpeedOverlayResetRequested?.Invoke(this, EventArgs.Empty);
    }

    private void LoadOverlaySettings()
    {
        try
        {
            if (!File.Exists(OverlaySettingsPath))
            {
                return;
            }

            string json = File.ReadAllText(OverlaySettingsPath);
            OverlaySettingsData? data = JsonSerializer.Deserialize<OverlaySettingsData>(json);
            if (data is not null)
            {
                IsSpeedOverlayLocked = data.IsLocked;
                SpeedOverlayX = data.X;
                SpeedOverlayY = data.Y;
                AutoDownloadUpdates = data.AutoDownloadUpdates;
                HideNetworkSpeeds = data.HideNetworkSpeeds;
            }
        }
        catch (Exception)
        {
            // Ignore malformed or inaccessible settings file.
        }
    }

    private void SaveOverlaySettings()
    {
        try
        {
            string? dir = Path.GetDirectoryName(OverlaySettingsPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            OverlaySettingsData data = new(
                IsSpeedOverlayLocked,
                SpeedOverlayX,
                SpeedOverlayY,
                AutoDownloadUpdates,
                HideNetworkSpeeds);
            File.WriteAllText(OverlaySettingsPath, JsonSerializer.Serialize(data));
        }
        catch (Exception)
        {
            // Ignore write errors for non-critical UI preferences.
        }
    }

    private sealed record OverlaySettingsData(
        bool IsLocked,
        int? X,
        int? Y,
        bool AutoDownloadUpdates = false,
        bool HideNetworkSpeeds = false);

    public void SetTheme(ElementTheme theme)
    {
        CurrentTheme = theme;
        ThemeChanged?.Invoke(this, theme);
    }

    public async Task PollOnceAsync(CancellationToken cancellationToken = default)
    {
        if (!await _pollGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            Task<IpcResponse<LiveSnapshotDto>> liveTask = _ipcClient
                .SendAsync<LiveSnapshotDto>(new IpcRequest(IpcCommand.GetLiveSnapshot), TimeSpan.FromSeconds(1), cancellationToken);
            Task<IpcResponse<ServiceStatusDto>> statusTask = _ipcClient
                .SendAsync<ServiceStatusDto>(new IpcRequest(IpcCommand.GetStatus), TimeSpan.FromSeconds(1), cancellationToken);

            await Task.WhenAll(liveTask, statusTask).ConfigureAwait(false);
            IpcResponse<LiveSnapshotDto> liveResp = liveTask.Result;
            IpcResponse<ServiceStatusDto> statusResp = statusTask.Result;

            if (liveResp.Success && liveResp.Data is not null)
            {
                LatestSnapshot = liveResp.Data;
                LatestStatus = statusResp.Success ? statusResp.Data : null;
                IsServiceConnected = true;
                ConnectionError = null;

                (double downBps, double upBps) = GetSelectedSpeeds(liveResp.Data);
                GraphBuffer.AddPoint(liveResp.Data.TimestampUtc, downBps, upBps);

                double lanDownBps = 0;
                double lanUpBps = 0;
                foreach (AdapterRateDto adapter in liveResp.Data.Adapters)
                {
                    if (adapter.Adapter.IsVirtual || adapter.Adapter.Kind == AdapterKind.Loopback)
                    {
                        lanDownBps += adapter.DownloadBytesPerSecond;
                        lanUpBps += adapter.UploadBytesPerSecond;
                    }
                }

                LanGraphBuffer.AddPoint(liveResp.Data.TimestampUtc, lanDownBps, lanUpBps);
            }
            else
            {
                IsServiceConnected = false;
                ConnectionError = liveResp.Error ?? "Service returned an empty snapshot.";
            }
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            IsServiceConnected = false;
            ConnectionError = ex.Message;
        }
        finally
        {
            _pollGate.Release();
        }

        TelemetryUpdated?.Invoke(this, EventArgs.Empty);
    }

    public Task<IReadOnlyList<AdapterTrafficBucket>> QueryHistoryAsync(
        TimeSpan window,
        ulong? interfaceLuid,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset to = DateTimeOffset.UtcNow;
        return SendQueryOrEmptyAsync<AdapterTrafficBucket>(
            new IpcRequest(IpcCommand.GetHistoryBuckets, interfaceLuid, to - window, to),
            cancellationToken);
    }

    public Task<IReadOnlyList<StoredApplicationRecord>> QueryApplicationsAsync(CancellationToken cancellationToken = default)
    {
        return SendQueryOrEmptyAsync<StoredApplicationRecord>(
            new IpcRequest(IpcCommand.GetApplications),
            cancellationToken);
    }

    public Task<IReadOnlyList<ConnectionViewDto>> QueryConnectionsAsync(CancellationToken cancellationToken = default)
    {
        return SendQueryOrEmptyAsync<ConnectionViewDto>(
            new IpcRequest(IpcCommand.GetConnectionViews),
            cancellationToken);
    }

    public Task<IReadOnlyList<AppTrafficBucket>> QueryAppHistoryAsync(
        TimeSpan window,
        string? searchFilter,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset to = DateTimeOffset.UtcNow;
        return SendQueryOrEmptyAsync<AppTrafficBucket>(
            new IpcRequest(IpcCommand.GetAppHistoryBuckets, FromUtc: to - window, ToUtc: to, SearchFilter: searchFilter),
            cancellationToken);
    }

    public async Task<DataUsageSettings?> QueryUsageSettingsAsync(CancellationToken cancellationToken = default)
    {
        IpcResponse<DataUsageSettings> resp = await SendRawAsync<DataUsageSettings>(new IpcRequest(IpcCommand.GetUsageSettings), cancellationToken).ConfigureAwait(false);
        return resp.Success ? resp.Data : null;
    }

    public async Task<bool> SaveUsageSettingsAsync(DataUsageSettings settings, CancellationToken cancellationToken = default)
    {
        IpcResponse<bool> resp = await SendRawAsync<bool>(new IpcRequest(IpcCommand.SaveUsageSettings, UsageSettings: settings), cancellationToken).ConfigureAwait(false);
        return resp.Success && resp.Data;
    }

    public Task<IReadOnlyList<AlertRecord>> QueryAlertsAsync(CancellationToken cancellationToken = default)
    {
        return SendQueryOrEmptyAsync<AlertRecord>(new IpcRequest(IpcCommand.GetAlerts), cancellationToken);
    }

    public async Task<bool> AcknowledgeAllAlertsAsync(CancellationToken cancellationToken = default)
    {
        IpcResponse<bool> resp = await SendRawAsync<bool>(new IpcRequest(IpcCommand.AcknowledgeAllAlerts), cancellationToken).ConfigureAwait(false);
        return resp.Success && resp.Data;
    }

    public Task<IReadOnlyList<FirewallRuleRecord>> QueryFirewallRulesAsync(CancellationToken cancellationToken = default)
    {
        return SendQueryOrEmptyAsync<FirewallRuleRecord>(new IpcRequest(IpcCommand.GetFirewallRules), cancellationToken);
    }

    public async Task<IpcResponse<bool>> UpsertFirewallRuleAsync(FirewallRuleRecord rule, CancellationToken cancellationToken = default)
    {
        return await SendRawAsync<bool>(new IpcRequest(IpcCommand.UpsertFirewallRule, FirewallRule: rule), cancellationToken).ConfigureAwait(false);
    }

    public async Task<IpcResponse<bool>> DeleteFirewallRuleAsync(Guid ruleId, CancellationToken cancellationToken = default)
    {
        return await SendRawAsync<bool>(new IpcRequest(IpcCommand.DeleteFirewallRule, FirewallRuleId: ruleId), cancellationToken).ConfigureAwait(false);
    }

    public async Task<IpcResponse<int>> RecoverFirewallRulesAsync(CancellationToken cancellationToken = default)
    {
        return await SendRawAsync<int>(new IpcRequest(IpcCommand.RecoverFirewallRules), cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<LanDeviceDto>> QueryLanDevicesAsync(CancellationToken cancellationToken = default)
    {
        return SendQueryOrEmptyAsync<LanDeviceDto>(new IpcRequest(IpcCommand.GetLanDevices), cancellationToken);
    }

    public async Task<IpcResponse<string>> BackupDatabaseAsync(CancellationToken cancellationToken = default)
    {
        return await SendRawAsync<string>(new IpcRequest(IpcCommand.BackupDatabase), cancellationToken).ConfigureAwait(false);
    }

    private async Task<IpcResponse<T>> SendRawAsync<T>(IpcRequest request, CancellationToken cancellationToken)
    {
        if (!IsServiceConnected)
        {
            return new IpcResponse<T>(false, "Service is offline.", default);
        }

        try
        {
            return await _ipcClient.SendAsync<T>(request, TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return new IpcResponse<T>(false, ex.Message, default);
        }
    }

    private async Task<IReadOnlyList<T>> SendQueryOrEmptyAsync<T>(IpcRequest request, CancellationToken cancellationToken)
    {
        if (!IsServiceConnected)
        {
            return [];
        }

        try
        {
            IpcResponse<IReadOnlyList<T>> resp = await _ipcClient
                .SendAsync<IReadOnlyList<T>>(request, TimeSpan.FromSeconds(2), cancellationToken)
                .ConfigureAwait(false);

            return resp.Success && resp.Data is not null ? resp.Data : [];
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public (double DownloadBps, double UploadBps) GetSelectedSpeeds(LiveSnapshotDto snapshot)
    {
        if (SelectedAdapterLuid is null)
        {
            return (snapshot.DownloadBytesPerSecond, snapshot.UploadBytesPerSecond);
        }

        AdapterRateDto? match = snapshot.Adapters.FirstOrDefault(a => a.Adapter.InterfaceLuid == SelectedAdapterLuid.Value);
        return match is not null
            ? (match.DownloadBytesPerSecond, match.UploadBytesPerSecond)
            : (0, 0);
    }

    public void Dispose()
    {
        _pollGate.Dispose();
    }
}
