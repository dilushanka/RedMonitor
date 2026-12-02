using RedMonitor.Core.Models;
using RedMonitor.Storage;
using RedMonitor.Windows.IpHelper;
using Xunit;

namespace RedMonitor.IntegrationTests;

public sealed class Phase7And8IntegrationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;

    public Phase7And8IntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RedMonitorP78Tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "redmonitor.db");
    }

    [Fact]
    public void ArpDeviceScanner_EnumeratesNeighborsWithoutThrowing()
    {
        IReadOnlyList<LanDeviceInfo> devices = ArpDeviceScanner.GetNeighborDevices();
        Assert.NotNull(devices);
    }

    [Fact]
    public async Task SqliteStore_PruneOldBucketsAsync_DeletesOnlyExpiredBuckets()
    {
        using SqliteTrafficStore store = new(new StorageOptions { DatabasePath = _dbPath });
        await store.InitializeAsync(CancellationToken.None);

        DateTimeOffset now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset oldTs = now.AddDays(-40);

        await store.SaveTrafficBatchAsync(
            adapterBuckets:
            [
                new AdapterTrafficBucket(oldTs, 1, 1_000, 500),
                new AdapterTrafficBucket(now, 1, 2_000, 800)
            ],
            appBuckets:
            [
                new AppTrafficBucket(oldTs, "old.exe", null, 1_000, 500, false),
                new AppTrafficBucket(now, "new.exe", null, 2_000, 800, false)
            ],
            applications: [],
            CancellationToken.None);

        int deleted = await store.PruneOldBucketsAsync(now.AddDays(-30), CancellationToken.None);
        Assert.Equal(2, deleted);

        IReadOnlyList<AdapterTrafficBucket> remaining = await store.GetAdapterBucketsAsync(oldTs.AddDays(-1), now.AddDays(1), null, CancellationToken.None);
        AdapterTrafficBucket kept = Assert.Single(remaining);
        Assert.Equal(2_000UL, kept.InboundBytes);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
            // Ignore transient SQLite file lock on test cleanup.
        }
    }
}
