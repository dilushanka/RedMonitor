using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RedMonitor.Core.Ipc;
using RedMonitor.Core.Models;

namespace RedMonitor.App.Pages;

public sealed partial class FirewallPage : Page
{
    private IReadOnlyList<FirewallRuleRecord> _rules = [];

    public FirewallPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _rules = await App.Session.QueryFirewallRulesAsync();
        RulesListView.ItemsSource = _rules.Select(r => new FirewallRuleItem(r)).ToList();
    }

    private async void AddRuleButton_Click(object sender, RoutedEventArgs e)
    {
        string exePath = ExePathBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            ShowStatus(InfoBarSeverity.Warning, "Invalid Input", "Enter a valid executable path.");
            return;
        }

        FirewallDirection dir = ((DirectionBox.SelectedItem as ComboBoxItem)?.Tag as string) switch
        {
            "Inbound" => FirewallDirection.Inbound,
            "Both" => FirewallDirection.Both,
            _ => FirewallDirection.Outbound
        };

        FirewallAction action = (ActionBox.SelectedItem as ComboBoxItem)?.Tag as string == "Allow"
            ? FirewallAction.Allow
            : FirewallAction.Block;

        FirewallRuleRecord rule = new(Guid.NewGuid(), exePath, dir, action, Enabled: true, DateTimeOffset.UtcNow);
        IpcResponse<bool> resp = await App.Session.UpsertFirewallRuleAsync(rule);
        ShowStatus(resp.Success ? InfoBarSeverity.Success : InfoBarSeverity.Error, resp.Success ? "Rule Applied" : "Failed", resp.Error ?? "WFP rule updated.");
        await LoadAsync();
    }

    private async void ToggleRuleButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id })
        {
            FirewallRuleRecord? existing = _rules.FirstOrDefault(r => r.Id == id);
            if (existing is not null)
            {
                IpcResponse<bool> resp = await App.Session.UpsertFirewallRuleAsync(existing with { Enabled = !existing.Enabled });
                ShowStatus(resp.Success ? InfoBarSeverity.Success : InfoBarSeverity.Error, resp.Success ? "Rule Updated" : "Failed", resp.Error ?? "WFP rule toggled.");
                await LoadAsync();
            }
        }
    }

    private async void DeleteRuleButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id })
        {
            IpcResponse<bool> resp = await App.Session.DeleteFirewallRuleAsync(id);
            ShowStatus(resp.Success ? InfoBarSeverity.Success : InfoBarSeverity.Error, resp.Success ? "Rule Removed" : "Failed", resp.Error ?? "WFP rule removed.");
            await LoadAsync();
        }
    }

    private async void RecoverButton_Click(object sender, RoutedEventArgs e)
    {
        IpcResponse<int> resp = await App.Session.RecoverFirewallRulesAsync();
        ShowStatus(
            resp.Success ? InfoBarSeverity.Success : InfoBarSeverity.Error,
            resp.Success ? "WFP Recovery Complete" : "Recovery Failed",
            resp.Success ? $"Removed {resp.Data} RedMonitor WFP filter(s)." : resp.Error ?? "Unknown error.");
        await LoadAsync();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void ShowStatus(InfoBarSeverity severity, string title, string message)
    {
        StatusInfoBar.Severity = severity;
        StatusInfoBar.Title = title;
        StatusInfoBar.Message = message;
        StatusInfoBar.IsOpen = true;
    }

    private sealed class FirewallRuleItem
    {
        public Guid RuleId { get; }
        public string ExecutablePath { get; }
        public string DirectionDisplay { get; }
        public string ActionDisplay { get; }
        public string EnabledDisplay { get; }

        public FirewallRuleItem(FirewallRuleRecord r)
        {
            RuleId = r.Id;
            ExecutablePath = r.ExecutablePath;
            DirectionDisplay = r.Direction.ToString();
            ActionDisplay = r.Action.ToString();
            EnabledDisplay = r.Enabled ? "Enabled" : "Disabled";
        }
    }
}
