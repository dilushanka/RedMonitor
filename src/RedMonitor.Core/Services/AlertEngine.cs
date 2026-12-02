using RedMonitor.Core.Models;

namespace RedMonitor.Core.Services;

/// <summary>
/// Evaluates data usage limits, bandwidth spikes, and application/adapter changes
/// with deduplication and snooze support to prevent notification spam.
/// </summary>
public sealed class AlertEngine
{
    private readonly Dictionary<string, DateTimeOffset> _lastFired = [];
    private readonly TimeSpan _cooldown;

    public AlertEngine(TimeSpan? cooldown = null)
    {
        _cooldown = cooldown ?? TimeSpan.FromMinutes(15);
    }

    public static UsagePeriodProgress ComputeProgress(
        string periodName,
        ulong inboundBytes,
        ulong outboundBytes,
        ulong limitBytes)
    {
        ulong used = inboundBytes + outboundBytes;
        ulong remaining = limitBytes > used ? limitBytes - used : 0;
        double pct = limitBytes > 0 ? Math.Min(100.0, (used * 100.0) / limitBytes) : 0.0;

        return new UsagePeriodProgress(periodName, used, limitBytes, remaining, pct, inboundBytes, outboundBytes);
    }

    public IReadOnlyList<AlertRecord> Evaluate(
        DataUsageSettings settings,
        UsageTotals totals,
        double currentTotalBytesPerSec,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(totals);

        if (!settings.AlertsEnabled ||
            (settings.SnoozedUntilUtc.HasValue && nowUtc < settings.SnoozedUntilUtc.Value))
        {
            return [];
        }

        List<AlertRecord> alerts = [];

        if (settings.DailyLimitBytes > 0)
        {
            ulong todayUsed = totals.TodayInboundBytes + totals.TodayOutboundBytes;
            EvaluateThresholds(
                alerts,
                "daily",
                "Daily Data Usage",
                todayUsed,
                settings.DailyLimitBytes,
                settings.ThresholdPercentages,
                AlertType.DailyLimitReached,
                nowUtc);
        }

        if (settings.MonthlyLimitBytes > 0)
        {
            ulong monthUsed = totals.MonthInboundBytes + totals.MonthOutboundBytes;
            EvaluateThresholds(
                alerts,
                "monthly",
                "Monthly Data Usage",
                monthUsed,
                settings.MonthlyLimitBytes,
                settings.ThresholdPercentages,
                AlertType.MonthlyLimitApproaching,
                nowUtc);
        }

        if (settings.UnusualBandwidthBytesPerSec > 0 &&
            currentTotalBytesPerSec >= settings.UnusualBandwidthBytesPerSec &&
            CanFire("bandwidth_spike", nowUtc))
        {
            alerts.Add(new AlertRecord(
                0,
                nowUtc,
                AlertType.UnusualBandwidth,
                "High Bandwidth Activity",
                $"Current transfer rate ({ByteFormatter.FormatSpeed(currentTotalBytesPerSec)}) exceeded configured threshold.",
                false));
        }

        return alerts;
    }

    private void EvaluateThresholds(
        List<AlertRecord> alerts,
        string scopeKey,
        string label,
        ulong usedBytes,
        ulong limitBytes,
        int[] thresholds,
        AlertType alertType,
        DateTimeOffset nowUtc)
    {
        double pct = (usedBytes * 100.0) / limitBytes;
        foreach (int threshold in thresholds.OrderDescending())
        {
            if (pct >= threshold)
            {
                string key = $"{scopeKey}_{threshold}";
                if (CanFire(key, nowUtc))
                {
                    alerts.Add(new AlertRecord(
                        0,
                        nowUtc,
                        alertType,
                        $"{label} ({threshold}%)",
                        $"Used {ByteFormatter.FormatBytes(usedBytes)} of {ByteFormatter.FormatBytes(limitBytes)} ({pct:F1}%).",
                        false));
                }

                break;
            }
        }
    }

    private bool CanFire(string key, DateTimeOffset nowUtc)
    {
        if (_lastFired.TryGetValue(key, out DateTimeOffset last) && nowUtc - last < _cooldown)
        {
            return false;
        }

        _lastFired[key] = nowUtc;
        return true;
    }
}
