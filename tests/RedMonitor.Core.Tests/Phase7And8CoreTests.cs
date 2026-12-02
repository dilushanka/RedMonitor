using System.Net;
using RedMonitor.Core.Models;
using RedMonitor.Core.Services;
using Xunit;

namespace RedMonitor.Core.Tests;

public sealed class Phase7And8CoreTests
{
    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("10.0.0.1", true)]
    [InlineData("172.16.5.4", true)]
    [InlineData("192.168.1.100", true)]
    [InlineData("169.254.1.1", true)]
    [InlineData("100.64.0.1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("1.1.1.1", false)]
    [InlineData("::1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("fd00::1", true)]
    [InlineData("2606:4700:4700::1111", false)]
    public void IpAddressClassifier_ClassifiesPrivateAndPublicAddresses(string ipString, bool expectedPrivate)
    {
        IPAddress ip = IPAddress.Parse(ipString);
        Assert.Equal(expectedPrivate, IpAddressClassifier.IsPrivateOrLocal(ip));
    }

    [Fact]
    public void BandwidthCalculator_HandlesLarge64BitCountersWithoutOverflow()
    {
        DateTimeOffset t0 = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset t1 = t0.AddSeconds(1);

        ulong prevIn = ulong.MaxValue - 5_000;
        ulong currIn = ulong.MaxValue - 1_000;

        InterfaceCounters prev = new(1, t0, prevIn, 100);
        InterfaceCounters curr = new(1, t1, currIn, 600);

        BandwidthRate rate = BandwidthCalculator.Calculate(prev, curr);

        Assert.False(rate.CounterResetDetected);
        Assert.Equal(4_000UL, rate.DeltaInBytes);
        Assert.Equal(500UL, rate.DeltaOutBytes);
    }
}
