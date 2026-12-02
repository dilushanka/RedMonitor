using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RedMonitor.Core.Abstractions;
using RedMonitor.Core.Services;
using RedMonitor.Service.Ipc;
using RedMonitor.Storage;
using RedMonitor.Windows.Firewall;
using RedMonitor.Windows.IpHelper;
using RedMonitor.Windows.Processes;

namespace RedMonitor.Service;

public static class Program
{
    public static void Main(string[] args)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddWindowsService(options =>
        {
            options.ServiceName = "RedMonitorService";
        });

        builder.Services.AddSingleton(new StorageOptions());
        builder.Services.AddSingleton<ITrafficStore, SqliteTrafficStore>();
        builder.Services.AddSingleton<IInterfaceStatisticsProvider, IpHelperStatisticsProvider>();
        builder.Services.AddSingleton<IConnectionEnumerator, IpHelperConnectionEnumerator>();
        builder.Services.AddSingleton<IFirewallManager, WfpFirewallManager>();
        builder.Services.AddSingleton<ProcessResolver>();
        builder.Services.AddSingleton<DnsResolverCache>();
        builder.Services.AddSingleton<AlertEngine>();
        builder.Services.AddSingleton<MonitoringState>();

        builder.Services.AddHostedService<MonitorWorker>();
        builder.Services.AddHostedService<NamedPipeIpcServer>();

        IHost host = builder.Build();
        host.Run();
    }
}
