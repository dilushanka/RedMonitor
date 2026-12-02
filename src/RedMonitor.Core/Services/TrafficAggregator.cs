using System.Collections.Concurrent;
using RedMonitor.Core.Models;

namespace RedMonitor.Core.Services;

/// <summary>
/// Thread-safe accumulator for per-process and unattributed traffic samples,
/// supporting optional socket-table fallback correlation for unattributed UDP/TCP samples.
/// </summary>
public sealed class TrafficAggregator
{
    private readonly ConcurrentDictionary<int, ProcessTrafficAccumulator> _byProcess = new();
    private readonly ConcurrentDictionary<(TransportProtocol Protocol, int LocalPort), int> _portToPid = new();

    private long _unattributedInboundBytes;
    private long _unattributedOutboundBytes;
    private long _totalEvents;

    /// <summary>
    /// Updates the socket-to-PID fallback table from the latest connection snapshot.
    /// </summary>
    public void UpdateConnectionTable(IReadOnlyList<ActiveConnection> connections)
    {
        ArgumentNullException.ThrowIfNull(connections);

        _portToPid.Clear();
        foreach (ActiveConnection conn in connections)
        {
            if (conn.ProcessId > 0 && conn.LocalPort > 0)
            {
                _portToPid.TryAdd((conn.Protocol, conn.LocalPort), conn.ProcessId);
            }
        }
    }

    /// <summary>
    /// Records a single traffic sample, falling back to the socket table if <see cref="TrafficSample.ProcessId"/> is null.
    /// </summary>
    public void RecordSample(TrafficSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        Interlocked.Increment(ref _totalEvents);

        int? pid = sample.ProcessId;
        bool isEstimated = sample.IsEstimated;

        if (pid is null && sample.LocalPort > 0 && _portToPid.TryGetValue((sample.Protocol, sample.LocalPort), out int mappedPid))
        {
            pid = mappedPid;
            isEstimated = true;
        }

        if (pid is null or <= 0)
        {
            if (sample.Direction == TrafficDirection.Inbound)
            {
                Interlocked.Add(ref _unattributedInboundBytes, (long)sample.ByteCount);
            }
            else if (sample.Direction == TrafficDirection.Outbound)
            {
                Interlocked.Add(ref _unattributedOutboundBytes, (long)sample.ByteCount);
            }

            return;
        }

        ProcessTrafficAccumulator acc = _byProcess.GetOrAdd(pid.Value, static _ => new ProcessTrafficAccumulator());
        acc.Add(sample.Direction, sample.ByteCount, isEstimated);
    }

    /// <summary>
    /// Returns a point-in-time snapshot of all recorded traffic totals.
    /// </summary>
    public TrafficSnapshot GetSnapshot()
    {
        List<ProcessTrafficTotal> processes = new(_byProcess.Count);
        foreach ((int pid, ProcessTrafficAccumulator acc) in _byProcess)
        {
            processes.Add(acc.ToTotal(pid));
        }

        processes.Sort(static (a, b) => (b.InboundBytes + b.OutboundBytes).CompareTo(a.InboundBytes + a.OutboundBytes));

        return new TrafficSnapshot(
            TotalEvents: Interlocked.Read(ref _totalEvents),
            UnattributedInboundBytes: (ulong)Math.Max(0, Interlocked.Read(ref _unattributedInboundBytes)),
            UnattributedOutboundBytes: (ulong)Math.Max(0, Interlocked.Read(ref _unattributedOutboundBytes)),
            Processes: processes);
    }

    private sealed class ProcessTrafficAccumulator
    {
        private long _inbound;
        private long _outbound;
        private int _hasEstimated;

        public void Add(TrafficDirection direction, ulong bytes, bool isEstimated)
        {
            if (direction == TrafficDirection.Inbound)
            {
                Interlocked.Add(ref _inbound, (long)bytes);
            }
            else if (direction == TrafficDirection.Outbound)
            {
                Interlocked.Add(ref _outbound, (long)bytes);
            }

            if (isEstimated)
            {
                Interlocked.Exchange(ref _hasEstimated, 1);
            }
        }

        public ProcessTrafficTotal ToTotal(int processId) => new(
            ProcessId: processId,
            InboundBytes: (ulong)Math.Max(0, Interlocked.Read(ref _inbound)),
            OutboundBytes: (ulong)Math.Max(0, Interlocked.Read(ref _outbound)),
            IncludesEstimated: Volatile.Read(ref _hasEstimated) == 1);
    }
}

/// <summary>
/// Aggregated traffic totals for a single process ID.
/// </summary>
public sealed record ProcessTrafficTotal(
    int ProcessId,
    ulong InboundBytes,
    ulong OutboundBytes,
    bool IncludesEstimated);

/// <summary>
/// Snapshot of attributed and unattributed traffic totals.
/// </summary>
public sealed record TrafficSnapshot(
    long TotalEvents,
    ulong UnattributedInboundBytes,
    ulong UnattributedOutboundBytes,
    IReadOnlyList<ProcessTrafficTotal> Processes);
