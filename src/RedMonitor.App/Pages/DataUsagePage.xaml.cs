using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RedMonitor.Core.Ipc;
using RedMonitor.Core.Models;
using RedMonitor.Core.Services;

namespace RedMonitor.App.Pages;

public sealed partial class DataUsagePage : Page
{
    private const ulong BytesPerGb = 1_073_741_824UL;
    private DataUsageSettings? _settings;

    public DataUsagePage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _settings = await App.Session.QueryUsageSettingsAsync();
        if (_settings is not null)
        {
            DailyLimitGbBox.Value = _settings.DailyLimitBytes / (double)BytesPerGb;
            MonthlyLimitGbBox.Value = _settings.MonthlyLimitBytes / (double)BytesPerGb;
            BillingDayBox.Value = _settings.BillingCycleStartDay;
        }

        LiveSnapshotDto? snap = App.Session.LatestSnapshot;
        if (snap is null || _settings is null)
        {
            return;
        }

        UsagePeriodProgress daily = AlertEngine.ComputeProgress(
            "Daily",
            snap.UsageTotals.TodayInboundBytes,
            snap.UsageTotals.TodayOutboundBytes,
            _settings.DailyLimitBytes);

        DailyProgressBar.Value = daily.PercentageUsed;
        DailySummaryText.Text = daily.LimitBytes > 0
            ? $"{ByteFormatter.FormatBytes(daily.UsedBytes)} / {ByteFormatter.FormatBytes(daily.LimitBytes)} ({daily.PercentageUsed:F1}%)"
            : $"{ByteFormatter.FormatBytes(daily.UsedBytes)} used (no limit)";
        DailyBreakdownText.Text = $"Down: {ByteFormatter.FormatBytes(daily.InboundBytes)} · Up: {ByteFormatter.FormatBytes(daily.OutboundBytes)}";

        UsagePeriodProgress monthly = AlertEngine.ComputeProgress(
            "Monthly",
            snap.UsageTotals.MonthInboundBytes,
            snap.UsageTotals.MonthOutboundBytes,
            _settings.MonthlyLimitBytes);

        MonthlyProgressBar.Value = monthly.PercentageUsed;
        MonthlySummaryText.Text = monthly.LimitBytes > 0
            ? $"{ByteFormatter.FormatBytes(monthly.UsedBytes)} / {ByteFormatter.FormatBytes(monthly.LimitBytes)} ({monthly.PercentageUsed:F1}%)"
            : $"{ByteFormatter.FormatBytes(monthly.UsedBytes)} used (no limit)";
        MonthlyBreakdownText.Text = $"Down: {ByteFormatter.FormatBytes(monthly.InboundBytes)} · Up: {ByteFormatter.FormatBytes(monthly.OutboundBytes)}";
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        DataUsageSettings updated = (_settings ?? new DataUsageSettings(0, 0, 0, 1, [50, 75, 90, 100], 0, true, null)) with
        {
            DailyLimitBytes = (ulong)(Math.Max(0, DailyLimitGbBox.Value) * BytesPerGb),
            MonthlyLimitBytes = (ulong)(Math.Max(0, MonthlyLimitGbBox.Value) * BytesPerGb),
            BillingCycleStartDay = Math.Clamp((int)BillingDayBox.Value, 1, 28)
        };

        bool ok = await App.Session.SaveUsageSettingsAsync(updated);
        StatusInfoBar.Severity = ok ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
        StatusInfoBar.Title = ok ? "Saved" : "Service Offline";
        StatusInfoBar.Message = ok ? "Data usage limits updated." : "Connect to RedMonitor.Service to save settings.";
        StatusInfoBar.IsOpen = true;
        await LoadAsync();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await LoadAsync();
}
