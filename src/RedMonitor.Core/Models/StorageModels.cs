namespace RedMonitor.Core.Models;

/// <summary>
/// Persisted application identity and cumulative traffic totals.
/// </summary>
public sealed record StoredApplicationRecord(
    long Id,
    string ProcessName,
    string? ExecutablePath,
    string? Publisher,
    DateTimeOffset FirstSeenUtc,
    DateTimeOffset LastSeenUtc,
    ulong TotalInboundBytes,
    ulong TotalOutboundBytes);

/// <summary>
/// Minute-level aggregated traffic bucket for a network adapter.
/// </summary>
public sealed record AdapterTrafficBucket(
    DateTimeOffset BucketStartUtc,
    ulong InterfaceLuid,
    ulong InboundBytes,
    ulong OutboundBytes);

/// <summary>
/// Minute-level aggregated traffic bucket for an application.
/// </summary>
public sealed record AppTrafficBucket(
    DateTimeOffset BucketStartUtc,
    string ProcessName,
    string? ExecutablePath,
    ulong InboundBytes,
    ulong OutboundBytes,
    bool IncludesEstimated);

/// <summary>
/// Aggregated data usage totals across all-time, today, and current billing month.
/// </summary>
public sealed record UsageTotals(
    ulong TotalInboundBytes,
    ulong TotalOutboundBytes,
    ulong TodayInboundBytes,
    ulong TodayOutboundBytes,
    ulong MonthInboundBytes,
    ulong MonthOutboundBytes);
