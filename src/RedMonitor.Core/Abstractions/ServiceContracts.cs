using RedMonitor.Core.Models;

namespace RedMonitor.Core.Abstractions;

/// <summary>
/// Provides real-time process-attributed network telemetry events (e.g., via Windows ETW).
/// </summary>
public interface INetworkTelemetryProvider : IAsyncDisposable
{
    /// <summary>
    /// Starts collecting network telemetry and invokes <paramref name="onSample"/> for each observed sample.
    /// </summary>
    Task StartAsync(Action<TrafficSample> onSample, CancellationToken cancellationToken);

    /// <summary>
    /// Total number of telemetry events reported as lost by the underlying provider since start.
    /// </summary>
    long LostEventCount { get; }
}

/// <summary>
/// Queries network interface metadata and 64-bit octet counters (e.g., via IP Helper GetIfTable2).
/// </summary>
public interface IInterfaceStatisticsProvider
{
    IReadOnlyList<NetworkAdapterInfo> GetAdapters();

    IReadOnlyList<InterfaceCounters> GetCounters();
}

/// <summary>
/// Enumerates active TCP and UDP connections and their owning process IDs.
/// </summary>
public interface IConnectionEnumerator
{
    IReadOnlyList<ActiveConnection> GetActiveConnections();
}

/// <summary>
/// Manages RedMonitor-owned application firewall rules (e.g., via Windows Filtering Platform).
/// </summary>
public interface IFirewallManager
{
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken);

    Task ApplyRuleAsync(FirewallRuleRecord rule, CancellationToken cancellationToken);

    Task RemoveRuleAsync(Guid ruleId, CancellationToken cancellationToken);

    Task<int> RemoveAllRedMonitorRulesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Persists aggregated traffic statistics, application identities, and configuration.
/// </summary>
public interface ITrafficStore
{
    Task InitializeAsync(CancellationToken cancellationToken);

    Task SaveTrafficBatchAsync(
        IReadOnlyList<AdapterTrafficBucket> adapterBuckets,
        IReadOnlyList<AppTrafficBucket> appBuckets,
        IReadOnlyList<ApplicationIdentity> applications,
        CancellationToken cancellationToken);

    Task<UsageTotals> GetUsageTotalsAsync(
        DateTimeOffset utcNow,
        int billingStartDay,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<StoredApplicationRecord>> GetApplicationsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<AdapterTrafficBucket>> GetAdapterBucketsAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        ulong? interfaceLuid,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AppTrafficBucket>> GetAppBucketsAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        string? searchFilter,
        CancellationToken cancellationToken);

    Task<DataUsageSettings> GetUsageSettingsAsync(CancellationToken cancellationToken);

    Task SaveUsageSettingsAsync(DataUsageSettings settings, CancellationToken cancellationToken);

    Task AddAlertsAsync(IReadOnlyList<AlertRecord> alerts, CancellationToken cancellationToken);

    Task<IReadOnlyList<AlertRecord>> GetAlertsAsync(int maxCount, CancellationToken cancellationToken);

    Task AcknowledgeAllAlertsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<FirewallRuleRecord>> GetFirewallRulesAsync(CancellationToken cancellationToken);

    Task UpsertFirewallRuleAsync(FirewallRuleRecord rule, CancellationToken cancellationToken);

    Task DeleteFirewallRuleAsync(Guid ruleId, CancellationToken cancellationToken);

    Task<int> PruneOldBucketsAsync(DateTimeOffset olderThanUtc, CancellationToken cancellationToken);

    Task BackupDatabaseAsync(string destinationPath, CancellationToken cancellationToken);
}
