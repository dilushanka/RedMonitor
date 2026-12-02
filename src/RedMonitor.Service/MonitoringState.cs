using RedMonitor.Core.Ipc;
using RedMonitor.Core.Models;

namespace RedMonitor.Service;

/// <summary>
/// Thread-safe, lock-free snapshot store shared between <see cref="MonitorWorker"/> and <see cref="Ipc.NamedPipeIpcServer"/>.
/// </summary>
public sealed class MonitoringState
{
    private LiveSnapshotDto _liveSnapshot = new(
        DateTimeOffset.UtcNow,
        0,
        0,
        new UsageTotals(0, 0, 0, 0, 0, 0),
        [],
        [],
        0,
        0,
        false);

    private ServiceStatusDto _status = new(
        false,
        0,
        0,
        DateTimeOffset.UtcNow,
        DateTimeOffset.UtcNow,
        0,
        0);

    private IReadOnlyList<NetworkAdapterInfo> _adapters = [];
    private IReadOnlyList<ActiveConnection> _connections = [];

    public LiveSnapshotDto GetLiveSnapshot() => Volatile.Read(ref _liveSnapshot);

    public ServiceStatusDto GetStatus() => Volatile.Read(ref _status);

    public IReadOnlyList<NetworkAdapterInfo> GetAdapters() => Volatile.Read(ref _adapters);

    public IReadOnlyList<ActiveConnection> GetConnections() => Volatile.Read(ref _connections);

    public void Update(
        LiveSnapshotDto snapshot,
        ServiceStatusDto status,
        IReadOnlyList<NetworkAdapterInfo> adapters,
        IReadOnlyList<ActiveConnection> connections)
    {
        Volatile.Write(ref _liveSnapshot, snapshot);
        Volatile.Write(ref _status, status);
        Volatile.Write(ref _adapters, adapters);
        Volatile.Write(ref _connections, connections);
    }
}
