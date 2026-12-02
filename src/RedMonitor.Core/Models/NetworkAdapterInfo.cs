namespace RedMonitor.Core.Models;

/// <summary>
/// Represents a network adapter discovered on the local machine.
/// </summary>
public sealed record NetworkAdapterInfo(
    ulong InterfaceLuid,
    uint InterfaceIndex,
    string Name,
    string Description,
    AdapterKind Kind,
    AdapterOperationalStatus Status,
    bool IsVirtual);

/// <summary>
/// Point-in-time 64-bit byte and packet counters for a single network interface.
/// </summary>
public sealed record InterfaceCounters(
    ulong InterfaceLuid,
    DateTimeOffset TimestampUtc,
    ulong InOctets,
    ulong OutOctets);

/// <summary>
/// Calculated bandwidth rates (bytes per second) for an interface or application.
/// </summary>
public sealed record BandwidthRate(
    double DownloadBytesPerSecond,
    double UploadBytesPerSecond,
    ulong DeltaInBytes,
    ulong DeltaOutBytes,
    TimeSpan Elapsed,
    bool CounterResetDetected);
