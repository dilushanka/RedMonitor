using System.Diagnostics;
using RedMonitor.Core.Models;
using RedMonitor.Windows.IpHelper;
using RedMonitor.Windows.Processes;
using Xunit;

namespace RedMonitor.IntegrationTests;

public sealed class IpHelperAndProcessTests
{
    [Fact]
    public void GetAdaptersAndCounters_ReturnConsistentNonEmptyResults()
    {
        IpHelperStatisticsProvider provider = new();

        IReadOnlyList<NetworkAdapterInfo> adapters = provider.GetAdapters();
        IReadOnlyList<InterfaceCounters> counters = provider.GetCounters();

        Assert.NotEmpty(adapters);
        Assert.Equal(adapters.Count, counters.Count);
        Assert.Contains(adapters, a => a.Kind == AdapterKind.Loopback);
    }

    [Fact]
    public void GetActiveConnections_EnumeratesTcpAndUdpSockets()
    {
        IpHelperConnectionEnumerator enumerator = new();

        IReadOnlyList<ActiveConnection> connections = enumerator.GetActiveConnections();

        Assert.NotEmpty(connections);
        Assert.Contains(connections, c => c.Protocol == TransportProtocol.Tcp);
        Assert.Contains(connections, c => c.Protocol == TransportProtocol.Udp);
    }

    [Fact]
    public void ProcessResolver_ResolvesCurrentProcessAndSystemPids()
    {
        ProcessResolver resolver = new();

        ApplicationIdentity self = resolver.Resolve(Environment.ProcessId);
        ApplicationIdentity system = resolver.Resolve(4);
        ApplicationIdentity exited = resolver.Resolve(int.MaxValue - 1);

        Assert.Equal(Environment.ProcessId, self.ProcessId);
        Assert.False(string.IsNullOrWhiteSpace(self.ProcessName));
        Assert.NotNull(self.ExecutablePath);
        Assert.Equal("System", system.ProcessName);
        Assert.StartsWith("Exited", exited.ProcessName, StringComparison.Ordinal);
    }
}
