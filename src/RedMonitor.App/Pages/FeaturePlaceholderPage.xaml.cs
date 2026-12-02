using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace RedMonitor.App.Pages;

public sealed partial class FeaturePlaceholderPage : Page
{
    public FeaturePlaceholderPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        string tag = e.Parameter as string ?? string.Empty;
        (string title, string desc) = tag switch
        {
            "traffic" => ("Traffic Monitor", "Detailed live traffic breakdown will be implemented in Phase 4."),
            "applications" => ("Applications", "Per-application usage, search, sorting, and history will be implemented in Phase 4."),
            "connections" => ("Connections", "Active TCP/UDP connections with asynchronous DNS resolution will be implemented in Phase 4."),
            "usage" => ("Data Usage", "Daily, weekly, and monthly limits with custom billing cycles will be implemented in Phase 5."),
            "history" => ("Network History", "Historical search and CSV/JSON exports will be implemented in Phase 4."),
            "firewall" => ("Firewall", "Windows Filtering Platform (WFP) application-level rules will be implemented in Phase 6."),
            "alerts" => ("Alerts", "Bandwidth, data-limit, and new-application alerts will be implemented in Phase 5."),
            _ => ("RedMonitor", "This section is scheduled for an upcoming phase.")
        };

        TitleText.Text = title;
        DescriptionText.Text = desc;
    }
}
