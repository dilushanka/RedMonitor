using RedMonitor.Core.Models;
using RedMonitor.Storage;
using Xunit;

namespace RedMonitor.IntegrationTests;

public sealed class SqliteTrafficStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;

    public SqliteTrafficStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RedMonitorTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "redmonitor.db");
    }

    [Fact]
    public async Task InitializeAndSaveBatch_PersistsAndQueriesUsageCorrectly()
    {
        SqliteTrafficStore store = new(new StorageOptions { DatabasePath = _dbPath });
        await store.InitializeAsync(CancellationToken.None);
        // Verify migration idempotency.
        await store.InitializeAsync(CancellationToken.None);

        DateTimeOffset now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset olderMonth = now.AddMonths(-2);

        await store.SaveTrafficBatchAsync(
            adapterBuckets:
            [
                new AdapterTrafficBucket(olderMonth, 1001, 5_000, 1_000),
                new AdapterTrafficBucket(now, 1001, 2_000, 500)
            ],
            appBuckets:
            [
                new AppTrafficBucket(now, "curl", @"C:\Windows\System32\curl.exe", 2_000, 500, false)
            ],
            applications:
            [
                new ApplicationIdentity(999, "curl", @"C:\Windows\System32\curl.exe", "Microsoft Corporation", now)
            ],
            CancellationToken.None);

        UsageTotals totals = await store.GetUsageTotalsAsync(now, billingStartDay: 1, CancellationToken.None);
        Assert.Equal(7_000UL, totals.TotalInboundBytes);
        Assert.Equal(1_500UL, totals.TotalOutboundBytes);
        Assert.Equal(2_000UL, totals.TodayInboundBytes);
        Assert.Equal(500UL, totals.TodayOutboundBytes);
        Assert.Equal(2_000UL, totals.MonthInboundBytes);
        Assert.Equal(500UL, totals.MonthOutboundBytes);

        IReadOnlyList<StoredApplicationRecord> apps = await store.GetApplicationsAsync(CancellationToken.None);
        StoredApplicationRecord app = Assert.Single(apps);
        Assert.Equal("curl", app.ProcessName);
        Assert.Equal(2_000UL, app.TotalInboundBytes);
        Assert.Equal(500UL, app.TotalOutboundBytes);

        string backupPath = Path.Combine(_tempDir, "backup.db");
        await store.BackupDatabaseAsync(backupPath, CancellationToken.None);
        Assert.True(File.Exists(backupPath));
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
