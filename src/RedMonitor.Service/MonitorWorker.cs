using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RedMonitor.Core.Abstractions;
using RedMonitor.Core.Ipc;
using RedMonitor.Core.Models;
using RedMonitor.Core.Services;
using RedMonitor.Windows.Etw;
using RedMonitor.Windows.Processes;

namespace RedMonitor.Service;

/// <summary>
/// Background worker that coordinates ETW telemetry, IP Helper adapter counters,
/// socket enumeration, bounded queuing, and batched SQLite persistence.
/// </summary>
public sealed partial class MonitorWorker : BackgroundService
{
    private const int SampleQueueCapacity = 16_384;
    private const int FlushIntervalTicks = 5;

    private readonly IInterfaceStatisticsProvider _statsProvider;
    private readonly IConnectionEnumerator _connectionEnumerator;
    private readonly ProcessResolver _processResolver;
    private readonly ITrafficStore _store;
    private readonly AlertEngine _alertEngine;
    private readonly MonitoringState _state;
    private readonly ILogger<MonitorWorker> _logger;

    private readonly Channel<TrafficSample> _sampleChannel;
    private long _droppedSamples;

    public MonitorWorker(
        IInterfaceStatisticsProvider statsProvider,
        IConnectionEnumerator connectionEnumerator,
        ProcessResolver processResolver,
        ITrafficStore store,
        AlertEngine alertEngine,
        MonitoringState state,
        ILogger<MonitorWorker> logger)
    {
        _statsProvider = statsProvider;
        _connectionEnumerator = connectionEnumerator;
        _processResolver = processResolver;
        _store = store;
        _alertEngine = alertEngine;
        _state = state;
        _logger = logger;

        _sampleChannel = Channel.CreateBounded<TrafficSample>(new BoundedChannelOptions(SampleQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        await _store.InitializeAsync(stoppingToken).ConfigureAwait(false);
        LogServiceInitialized(_logger, startedAt);

        await using EtwNetworkTelemetryProvider etwProvider = new();
        bool etwActive = false;
        Task? etwTask = null;

        if (EtwNetworkTelemetryProvider.IsElevated())
        {
            etwActive = true;
            etwTask = etwProvider.StartAsync(EnqueueSample, stoppingToken);
            LogEtwStarted(_logger);
        }
        else
        {
            LogEtwUnavailable(_logger);
        }

        Dictionary<ulong, InterfaceCounters> prevCounters = _statsProvider.GetCounters().ToDictionary(c => c.InterfaceLuid);
        Dictionary<(DateTimeOffset Bucket, ulong Luid), (ulong In, ulong Out)> pendingAdapterBuckets = [];
        Dictionary<(DateTimeOffset Bucket, string AppKey), (string Name, string? Path, ulong In, ulong Out, bool Est)> pendingAppBuckets = [];
        Dictionary<string, ApplicationIdentity> pendingApps = [];

        int tickCount = 0;
        TrafficAggregator tickAggregator = new();

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            DateTimeOffset minuteBucket = TruncateToMinute(now);

            IReadOnlyList<NetworkAdapterInfo> adapters = _statsProvider.GetAdapters();
            Dictionary<ulong, NetworkAdapterInfo> adapterMap = adapters.ToDictionary(a => a.InterfaceLuid);
            IReadOnlyList<InterfaceCounters> currentCountersList = _statsProvider.GetCounters();
            IReadOnlyList<ActiveConnection> connections = _connectionEnumerator.GetActiveConnections();

            tickAggregator = new TrafficAggregator();
            tickAggregator.UpdateConnectionTable(connections);

            while (_sampleChannel.Reader.TryRead(out TrafficSample? sample))
            {
                tickAggregator.RecordSample(sample);
            }

            (double totalDownBps, double totalUpBps, List<AdapterRateDto> adapterRates) = ComputeAdapterRates(
                adapters,
                adapterMap,
                prevCounters,
                currentCountersList,
                minuteBucket,
                pendingAdapterBuckets);

            prevCounters = currentCountersList.ToDictionary(c => c.InterfaceLuid);

            List<ProcessRateDto> topProcesses = AccumulateProcessBuckets(
                tickAggregator.GetSnapshot(),
                minuteBucket,
                pendingAppBuckets,
                pendingApps);

            tickCount++;
            if (tickCount % FlushIntervalTicks == 0)
            {
                await FlushPendingAsync(pendingAdapterBuckets, pendingAppBuckets, pendingApps, stoppingToken).ConfigureAwait(false);
            }

            DataUsageSettings usageSettings = await _store.GetUsageSettingsAsync(stoppingToken).ConfigureAwait(false);
            UsageTotals usageTotals = await _store.GetUsageTotalsAsync(now, usageSettings.BillingCycleStartDay, stoppingToken).ConfigureAwait(false);

            IReadOnlyList<AlertRecord> triggeredAlerts = _alertEngine.Evaluate(usageSettings, usageTotals, totalDownBps + totalUpBps, now);
            if (triggeredAlerts.Count > 0)
            {
                await _store.AddAlertsAsync(triggeredAlerts, stoppingToken).ConfigureAwait(false);
            }

            LiveSnapshotDto snapshot = new(
                TimestampUtc: now,
                DownloadBytesPerSecond: totalDownBps,
                UploadBytesPerSecond: totalUpBps,
                UsageTotals: usageTotals,
                Adapters: adapterRates,
                TopProcesses: topProcesses,
                ActiveConnections: connections.Count,
                ActiveApplications: topProcesses.Count,
                IsEtwActive: etwActive);

            ServiceStatusDto status = new(
                IsEtwActive: etwActive,
                EtwLostEvents: etwProvider.LostEventCount,
                DroppedSamples: Interlocked.Read(ref _droppedSamples),
                StartedAtUtc: startedAt,
                TimestampUtc: now,
                ActiveAdapterCount: adapters.Count(a => a.Status == AdapterOperationalStatus.Up),
                ActiveConnectionCount: connections.Count);

            _state.Update(snapshot, status, adapters, connections);
        }

        // Flush any remaining buffered telemetry before exiting.
        await FlushPendingAsync(pendingAdapterBuckets, pendingAppBuckets, pendingApps, CancellationToken.None).ConfigureAwait(false);

        if (etwTask is not null)
        {
            try
            {
                await etwTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown.
            }
        }
    }

    private void EnqueueSample(TrafficSample sample)
    {
        if (!_sampleChannel.Writer.TryWrite(sample))
        {
            Interlocked.Increment(ref _droppedSamples);
        }
    }

    private static (double DownBps, double UpBps, List<AdapterRateDto> Rates) ComputeAdapterRates(
        IReadOnlyList<NetworkAdapterInfo> adapters,
        Dictionary<ulong, NetworkAdapterInfo> adapterMap,
        Dictionary<ulong, InterfaceCounters> prevCounters,
        IReadOnlyList<InterfaceCounters> currentCountersList,
        DateTimeOffset minuteBucket,
        Dictionary<(DateTimeOffset, ulong), (ulong In, ulong Out)> pendingAdapterBuckets)
    {
        double totalDownBps = 0;
        double totalUpBps = 0;
        List<AdapterRateDto> rates = new(adapters.Count);

        foreach (InterfaceCounters curr in currentCountersList)
        {
            if (!adapterMap.TryGetValue(curr.InterfaceLuid, out NetworkAdapterInfo? info))
            {
                continue;
            }

            double downBps = 0;
            double upBps = 0;

            if (prevCounters.TryGetValue(curr.InterfaceLuid, out InterfaceCounters? prev))
            {
                BandwidthRate rate = BandwidthCalculator.Calculate(prev, curr);
                downBps = rate.DownloadBytesPerSecond;
                upBps = rate.UploadBytesPerSecond;

                if (info.Kind != AdapterKind.Loopback && !info.IsVirtual)
                {
                    totalDownBps += downBps;
                    totalUpBps += upBps;

                    if (rate.DeltaInBytes > 0 || rate.DeltaOutBytes > 0)
                    {
                        (DateTimeOffset, ulong) key = (minuteBucket, curr.InterfaceLuid);
                        pendingAdapterBuckets.TryGetValue(key, out (ulong In, ulong Out) existing);
                        pendingAdapterBuckets[key] = (existing.In + rate.DeltaInBytes, existing.Out + rate.DeltaOutBytes);
                    }
                }
            }

            rates.Add(new AdapterRateDto(info, downBps, upBps));
        }

        return (totalDownBps, totalUpBps, rates);
    }

    private List<ProcessRateDto> AccumulateProcessBuckets(
        TrafficSnapshot snap,
        DateTimeOffset minuteBucket,
        Dictionary<(DateTimeOffset, string), (string Name, string? Path, ulong In, ulong Out, bool Est)> pendingAppBuckets,
        Dictionary<string, ApplicationIdentity> pendingApps)
    {
        List<ProcessRateDto> topProcesses = new(snap.Processes.Count);

        foreach (ProcessTrafficTotal proc in snap.Processes)
        {
            ApplicationIdentity id = _processResolver.Resolve(proc.ProcessId);
            string appKey = Storage.SqliteTrafficStore.BuildAppKey(id.ProcessName, id.ExecutablePath);
            pendingApps[appKey] = id;

            (DateTimeOffset, string) bucketKey = (minuteBucket, appKey);
            pendingAppBuckets.TryGetValue(bucketKey, out (string Name, string? Path, ulong In, ulong Out, bool Est) existing);
            pendingAppBuckets[bucketKey] = (
                id.ProcessName,
                id.ExecutablePath,
                existing.In + proc.InboundBytes,
                existing.Out + proc.OutboundBytes,
                existing.Est || proc.IncludesEstimated);

            topProcesses.Add(new ProcessRateDto(
                proc.ProcessId,
                id.ProcessName,
                id.ExecutablePath,
                id.Publisher,
                proc.InboundBytes,
                proc.OutboundBytes,
                proc.InboundBytes,
                proc.OutboundBytes,
                proc.IncludesEstimated));
        }

        return topProcesses;
    }

    private async Task FlushPendingAsync(
        Dictionary<(DateTimeOffset Bucket, ulong Luid), (ulong In, ulong Out)> pendingAdapterBuckets,
        Dictionary<(DateTimeOffset Bucket, string AppKey), (string Name, string? Path, ulong In, ulong Out, bool Est)> pendingAppBuckets,
        Dictionary<string, ApplicationIdentity> pendingApps,
        CancellationToken cancellationToken)
    {
        if (pendingAdapterBuckets.Count == 0 && pendingAppBuckets.Count == 0 && pendingApps.Count == 0)
        {
            return;
        }

        List<AdapterTrafficBucket> adapterBuckets = pendingAdapterBuckets
            .Select(kvp => new AdapterTrafficBucket(kvp.Key.Bucket, kvp.Key.Luid, kvp.Value.In, kvp.Value.Out))
            .ToList();

        List<AppTrafficBucket> appBuckets = pendingAppBuckets
            .Select(kvp => new AppTrafficBucket(kvp.Key.Bucket, kvp.Value.Name, kvp.Value.Path, kvp.Value.In, kvp.Value.Out, kvp.Value.Est))
            .ToList();

        List<ApplicationIdentity> apps = pendingApps.Values.ToList();

        pendingAdapterBuckets.Clear();
        pendingAppBuckets.Clear();
        pendingApps.Clear();

        try
        {
            await _store.SaveTrafficBatchAsync(adapterBuckets, appBuckets, apps, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFlushFailed(_logger, ex);
        }
    }

    private static DateTimeOffset TruncateToMinute(DateTimeOffset timestamp)
    {
        DateTime utc = timestamp.UtcDateTime;
        return new DateTimeOffset(new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, 0, DateTimeKind.Utc));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "RedMonitor Service initialized at {Time}.")]
    private static partial void LogServiceInitialized(ILogger logger, DateTimeOffset time);

    [LoggerMessage(Level = LogLevel.Information, Message = "Kernel ETW network telemetry started.")]
    private static partial void LogEtwStarted(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Kernel ETW requires elevation/LocalSystem; running with IP Helper adapter and socket monitoring only.")]
    private static partial void LogEtwUnavailable(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to flush telemetry batch to SQLite.")]
    private static partial void LogFlushFailed(ILogger logger, Exception ex);
}
