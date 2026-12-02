using RedMonitor.Core.Models;
using RedMonitor.Core.Services;
using Xunit;

namespace RedMonitor.Core.Tests;

public sealed class Phase5CoreTests
{
    [Fact]
    public void AlertEngine_TriggersThresholdAndRespectsCooldownAndSnooze()
    {
        AlertEngine engine = new(TimeSpan.FromMinutes(10));
        DataUsageSettings settings = new(
            DailyLimitBytes: 1_000,
            WeeklyLimitBytes: 0,
            MonthlyLimitBytes: 10_000,
            BillingCycleStartDay: 1,
            ThresholdPercentages: [50, 75, 90, 100],
            UnusualBandwidthBytesPerSec: 5_000,
            AlertsEnabled: true,
            SnoozedUntilUtc: null);

        DateTimeOffset t0 = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        UsageTotals totals = new(800, 0, 800, 0, 800, 0);

        IReadOnlyList<AlertRecord> first = engine.Evaluate(settings, totals, 100, t0);
        AlertRecord alert = Assert.Single(first);
        Assert.Equal(AlertType.DailyLimitReached, alert.Type);
        Assert.Contains("75%", alert.Title, StringComparison.Ordinal);

        // Within cooldown: should not re-fire.
        Assert.Empty(engine.Evaluate(settings, totals, 100, t0.AddMinutes(2)));

        // Snoozed: should not fire even after cooldown.
        DataUsageSettings snoozed = settings with { SnoozedUntilUtc = t0.AddHours(1) };
        Assert.Empty(engine.Evaluate(snoozed, totals, 10_000, t0.AddMinutes(20)));
    }
}
