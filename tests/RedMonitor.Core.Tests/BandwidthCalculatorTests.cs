using RedMonitor.Core.Models;
using RedMonitor.Core.Services;
using Xunit;

namespace RedMonitor.Core.Tests;

public sealed class BandwidthCalculatorTests
{
    [Fact]
    public void Calculate_ReturnsExpectedRates_ForNormalCounterIncrement()
    {
        DateTimeOffset t0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset t1 = t0.AddSeconds(2);

        InterfaceCounters prev = new(1001, t0, InOctets: 1_000, OutOctets: 500);
        InterfaceCounters curr = new(1001, t1, InOctets: 5_000, OutOctets: 2_500);

        BandwidthRate rate = BandwidthCalculator.Calculate(prev, curr);

        Assert.Equal(4_000UL, rate.DeltaInBytes);
        Assert.Equal(2_000UL, rate.DeltaOutBytes);
        Assert.Equal(2_000.0, rate.DownloadBytesPerSecond, precision: 3);
        Assert.Equal(1_000.0, rate.UploadBytesPerSecond, precision: 3);
        Assert.False(rate.CounterResetDetected);
    }

    [Fact]
    public void Calculate_DetectsCounterReset_WithoutUnderflow()
    {
        DateTimeOffset t0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset t1 = t0.AddSeconds(1);

        InterfaceCounters prev = new(1001, t0, InOctets: 10_000, OutOctets: 5_000);
        InterfaceCounters curr = new(1001, t1, InOctets: 250, OutOctets: 100);

        BandwidthRate rate = BandwidthCalculator.Calculate(prev, curr);

        Assert.True(rate.CounterResetDetected);
        Assert.Equal(250UL, rate.DeltaInBytes);
        Assert.Equal(100UL, rate.DeltaOutBytes);
    }

    [Fact]
    public void Calculate_ThrowsOnMismatchedInterfaceLuid()
    {
        DateTimeOffset t0 = DateTimeOffset.UtcNow;
        InterfaceCounters prev = new(1001, t0, 100, 100);
        InterfaceCounters curr = new(2002, t0.AddSeconds(1), 200, 200);

        Assert.Throws<ArgumentException>(() => BandwidthCalculator.Calculate(prev, curr));
    }

    [Fact]
    public void Calculate_ReturnsZeroRates_WhenElapsedIsZeroOrNegative()
    {
        DateTimeOffset t0 = DateTimeOffset.UtcNow;
        InterfaceCounters prev = new(1001, t0, 100, 100);
        InterfaceCounters curr = new(1001, t0, 500, 500);

        BandwidthRate rate = BandwidthCalculator.Calculate(prev, curr);

        Assert.Equal(0.0, rate.DownloadBytesPerSecond);
        Assert.Equal(0.0, rate.UploadBytesPerSecond);
        Assert.Equal(TimeSpan.Zero, rate.Elapsed);
    }
}
