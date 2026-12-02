namespace RedMonitor.Core.Models;

public enum AlertType
{
    NewApplication = 1,
    NewAdapter = 2,
    AdapterDisconnected = 3,
    UnusualBandwidth = 4,
    DailyLimitReached = 5,
    MonthlyLimitApproaching = 6,
    ApplicationBlocked = 7,
    ApplicationAllowed = 8,
    ServiceStopped = 9
}

public sealed record AlertRecord(
    long Id,
    DateTimeOffset CreatedUtc,
    AlertType Type,
    string Title,
    string Message,
    bool IsAcknowledged);

public sealed record DataUsageSettings(
    ulong DailyLimitBytes,
    ulong WeeklyLimitBytes,
    ulong MonthlyLimitBytes,
    int BillingCycleStartDay,
    int[] ThresholdPercentages,
    double UnusualBandwidthBytesPerSec,
    bool AlertsEnabled,
    DateTimeOffset? SnoozedUntilUtc);

public sealed record UsagePeriodProgress(
    string PeriodName,
    ulong UsedBytes,
    ulong LimitBytes,
    ulong RemainingBytes,
    double PercentageUsed,
    ulong InboundBytes,
    ulong OutboundBytes);

public enum FirewallDirection
{
    Outbound = 1,
    Inbound = 2,
    Both = 3
}

public enum FirewallAction
{
    Block = 1,
    Allow = 2
}

public sealed record FirewallRuleRecord(
    Guid Id,
    string ExecutablePath,
    FirewallDirection Direction,
    FirewallAction Action,
    bool Enabled,
    DateTimeOffset CreatedUtc);
