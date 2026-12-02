using System.Net;
using RedMonitor.Core.Models;
using RedMonitor.Core.Services;
using Xunit;

namespace RedMonitor.Core.Tests;

public sealed class TrafficAggregatorTests
{
    [Fact]
    public void RecordSample_AggregatesInboundAndOutboundPerProcess()
    {
        TrafficAggregator aggregator = new();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        aggregator.RecordSample(new TrafficSample(now, 1234, TransportProtocol.Tcp, TrafficDirection.Outbound, IPAddress.Loopback, 50000, IPAddress.Parse("93.184.216.34"), 443, 512, false));
        aggregator.RecordSample(new TrafficSample(now, 1234, TransportProtocol.Tcp, TrafficDirection.Inbound, IPAddress.Loopback, 50000, IPAddress.Parse("93.184.216.34"), 443, 2048, false));

        TrafficSnapshot snap = aggregator.GetSnapshot();

        Assert.Equal(2, snap.TotalEvents);
        ProcessTrafficTotal proc = Assert.Single(snap.Processes);
        Assert.Equal(1234, proc.ProcessId);
        Assert.Equal(2048UL, proc.InboundBytes);
        Assert.Equal(512UL, proc.OutboundBytes);
        Assert.False(proc.IncludesEstimated);
    }

    [Fact]
    public void RecordSample_UsesSocketTableFallback_ForUnattributedUdpPacket()
    {
        TrafficAggregator aggregator = new();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        aggregator.UpdateConnectionTable([
            new ActiveConnection(4567, TransportProtocol.Udp, IPAddress.Any, 5353, IPAddress.Any, 0, TcpConnectionState.Unknown, now)
        ]);

        aggregator.RecordSample(new TrafficSample(now, null, TransportProtocol.Udp, TrafficDirection.Inbound, IPAddress.Any, 5353, IPAddress.Parse("192.168.1.1"), 53, 128, false));

        TrafficSnapshot snap = aggregator.GetSnapshot();
        ProcessTrafficTotal proc = Assert.Single(snap.Processes);
        Assert.Equal(4567, proc.ProcessId);
        Assert.Equal(128UL, proc.InboundBytes);
        Assert.True(proc.IncludesEstimated);
        Assert.Equal(0UL, snap.UnattributedInboundBytes);
    }

    [Fact]
    public void RecordSample_TracksUnattributedTraffic_WhenNoPidOrSocketMatch()
    {
        TrafficAggregator aggregator = new();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        aggregator.RecordSample(new TrafficSample(now, null, TransportProtocol.Udp, TrafficDirection.Inbound, IPAddress.Any, 9999, IPAddress.Parse("8.8.8.8"), 53, 64, false));

        TrafficSnapshot snap = aggregator.GetSnapshot();
        Assert.Empty(snap.Processes);
        Assert.Equal(64UL, snap.UnattributedInboundBytes);
    }
}
