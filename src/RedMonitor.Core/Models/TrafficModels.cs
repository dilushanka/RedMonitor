using System.Net;

namespace RedMonitor.Core.Models;

/// <summary>
/// Identifies an application executable and process instance.
/// </summary>
public sealed record ApplicationIdentity(
    int ProcessId,
    string ProcessName,
    string? ExecutablePath,
    string? Publisher,
    DateTimeOffset? ProcessStartTimeUtc);

/// <summary>
/// Represents a single attributed or unattributed network traffic observation.
/// </summary>
public sealed record TrafficSample(
    DateTimeOffset TimestampUtc,
    int? ProcessId,
    TransportProtocol Protocol,
    TrafficDirection Direction,
    IPAddress LocalAddress,
    int LocalPort,
    IPAddress RemoteAddress,
    int RemotePort,
    ulong ByteCount,
    bool IsEstimated);

/// <summary>
/// Snapshot of an active TCP or UDP socket/connection.
/// </summary>
public sealed record ActiveConnection(
    int ProcessId,
    TransportProtocol Protocol,
    IPAddress LocalAddress,
    int LocalPort,
    IPAddress RemoteAddress,
    int RemotePort,
    TcpConnectionState State,
    DateTimeOffset ObservedAtUtc);
