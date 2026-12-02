using RedMonitor.Core.Models;

namespace RedMonitor.Core.Ipc;

public static class IpcConstants
{
    public const string DefaultPipeName = "RedMonitor.Ipc.v1";
    public const int MaxMessageBytes = 4 * 1024 * 1024;
}

/// <summary>
/// Strictly allowlisted IPC commands supported by RedMonitor.Service.
/// </summary>
public enum IpcCommand
{
    Ping = 1,
    GetStatus = 2,
    GetLiveSnapshot = 3,
    GetAdapters = 4,
    GetApplications = 5,
    GetActiveConnections = 6,
    GetUsageTotals = 7,
    GetHistoryBuckets = 8,
    GetAppHistoryBuckets = 9,
    GetConnectionViews = 10,
    GetUsageSettings = 11,
    SaveUsageSettings = 12,
    GetAlerts = 13,
    AcknowledgeAllAlerts = 14,
    GetFirewallRules = 15,
    UpsertFirewallRule = 16,
    DeleteFirewallRule = 17,
    RecoverFirewallRules = 18,
    GetLanDevices = 19,
    BackupDatabase = 20
}

public sealed record LanDeviceDto(
    string IpAddress,
    string MacAddress,
    string State,
    uint InterfaceIndex);

public sealed record IpcRequest(
    IpcCommand Command,
    ulong? InterfaceLuid = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    int BillingStartDay = 1,
    string? SearchFilter = null,
    DataUsageSettings? UsageSettings = null,
    FirewallRuleRecord? FirewallRule = null,
    Guid? FirewallRuleId = null);

public sealed record IpcResponse<T>(
    bool Success,
    string? Error,
    T? Data);

public sealed record ServiceStatusDto(
    bool IsEtwActive,
    long EtwLostEvents,
    long DroppedSamples,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset TimestampUtc,
    int ActiveAdapterCount,
    int ActiveConnectionCount);

public sealed record AdapterRateDto(
    NetworkAdapterInfo Adapter,
    double DownloadBytesPerSecond,
    double UploadBytesPerSecond);

public sealed record ProcessRateDto(
    int ProcessId,
    string ProcessName,
    string? ExecutablePath,
    string? Publisher,
    double DownloadBytesPerSecond,
    double UploadBytesPerSecond,
    ulong TotalInboundBytes,
    ulong TotalOutboundBytes,
    bool IncludesEstimated);

public sealed record ConnectionViewDto(
    int ProcessId,
    string ProcessName,
    TransportProtocol Protocol,
    string LocalAddress,
    int LocalPort,
    string RemoteAddress,
    int RemotePort,
    string? Hostname,
    TcpConnectionState State,
    DateTimeOffset ObservedAtUtc);

public sealed record LiveSnapshotDto(
    DateTimeOffset TimestampUtc,
    double DownloadBytesPerSecond,
    double UploadBytesPerSecond,
    UsageTotals UsageTotals,
    IReadOnlyList<AdapterRateDto> Adapters,
    IReadOnlyList<ProcessRateDto> TopProcesses,
    int ActiveConnections,
    int ActiveApplications,
    bool IsEtwActive);
