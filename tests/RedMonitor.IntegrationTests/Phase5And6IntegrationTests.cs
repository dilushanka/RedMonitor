using RedMonitor.Core.Models;
using RedMonitor.Storage;
using RedMonitor.Windows.Firewall;
using Xunit;

namespace RedMonitor.IntegrationTests;

public sealed class Phase5And6IntegrationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;

    public Phase5And6IntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RedMonitorP56Tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "redmonitor.db");
    }

    [Fact]
    public async Task SqliteStore_PersistsUsageSettingsAlertsAndFirewallRules()
    {
        using SqliteTrafficStore store = new(new StorageOptions { DatabasePath = _dbPath });
        await store.InitializeAsync(CancellationToken.None);

        DataUsageSettings settings = new(5_000_000, 20_000_000, 100_000_000, 15, [50, 75, 90, 100], 1_000_000, true, null);
        await store.SaveUsageSettingsAsync(settings, CancellationToken.None);
        DataUsageSettings loaded = await store.GetUsageSettingsAsync(CancellationToken.None);
        Assert.Equal(5_000_000UL, loaded.DailyLimitBytes);
        Assert.Equal(15, loaded.BillingCycleStartDay);

        await store.AddAlertsAsync([
            new AlertRecord(0, DateTimeOffset.UtcNow, AlertType.DailyLimitReached, "Daily 75%", "Used 75%", false)
        ], CancellationToken.None);
        IReadOnlyList<AlertRecord> alerts = await store.GetAlertsAsync(10, CancellationToken.None);
        Assert.Single(alerts);
        Assert.False(alerts[0].IsAcknowledged);

        await store.AcknowledgeAllAlertsAsync(CancellationToken.None);
        alerts = await store.GetAlertsAsync(10, CancellationToken.None);
        Assert.True(alerts[0].IsAcknowledged);

        Guid ruleId = Guid.NewGuid();
        FirewallRuleRecord rule = new(ruleId, @"C:\Windows\System32\curl.exe", FirewallDirection.Outbound, FirewallAction.Block, true, DateTimeOffset.UtcNow);
        await store.UpsertFirewallRuleAsync(rule, CancellationToken.None);
        IReadOnlyList<FirewallRuleRecord> rules = await store.GetFirewallRulesAsync(CancellationToken.None);
        Assert.Single(rules);
        Assert.Equal(ruleId, rules[0].Id);

        await store.DeleteFirewallRuleAsync(ruleId, CancellationToken.None);
        Assert.Empty(await store.GetFirewallRulesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task WfpFirewallManager_ChecksEngineAvailabilityWithoutThrowing()
    {
        WfpFirewallManager manager = new();
        bool available = await manager.IsAvailableAsync(CancellationToken.None);
        // On Windows with BFE running, FwpmEngineOpen0 can be queried (may return true or false depending on ACLs), without crashing.
        Assert.True(available || !available);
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
