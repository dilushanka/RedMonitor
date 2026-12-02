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

    [Fact]
    public void TrafficTypeClassifier_MapsCommonPorts()
    {
        Assert.Equal("HTTPS (TLS)", TrafficTypeClassifier.Classify(TransportProtocol.Tcp, 443, 50000));
        Assert.Equal("QUIC / HTTP3", TrafficTypeClassifier.Classify(TransportProtocol.Udp, 443, 50000));
        Assert.Equal("DNS", TrafficTypeClassifier.Classify(TransportProtocol.Udp, 53, 50000));
        Assert.Equal("mDNS", TrafficTypeClassifier.Classify(TransportProtocol.Udp, 5353, 5353));
    }

    [Fact]
    public async Task GeoIpLookupCache_NeverQueriesWhenDisabledOrPrivate()
    {
        int calls = 0;
        GeoIpLookupCache cache = new((_, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult<GeoLocationInfo?>(new GeoLocationInfo("United States", "US", 37.7, -122.4));
        });

        // Private IP always returns Local Network without calling lookup
        GeoLocationInfo? local = cache.GetOrSchedule(IPAddress.Parse("192.168.1.1"), isGeoIpEnabled: true);
        Assert.Equal("Local Network", local?.Country);
        Assert.Equal(0, calls);

        // Public IP when disabled returns null without calling lookup
        IPAddress pub = IPAddress.Parse("8.8.8.8");
        Assert.Null(cache.GetOrSchedule(pub, isGeoIpEnabled: false));
        Assert.Equal(0, calls);

        // Public IP when enabled triggers lookup and caches result
        Assert.Null(cache.GetOrSchedule(pub, isGeoIpEnabled: true));
        await Task.Delay(50);
        GeoLocationInfo? resolved = cache.GetOrSchedule(pub, isGeoIpEnabled: true);
        Assert.Equal("United States", resolved?.Country);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task GitHubUpdateChecker_DetectsNewerVersionAndInstallerAsset()
    {
        const string sampleJson =
            """
            {
              "tag_name": "v0.2.0",
              "html_url": "https://github.com/dilushanka/RedMonitor/releases/tag/v0.2.0",
              "assets": [
                {
                  "name": "RedMonitor-Setup-0.2.0-x64.exe",
                  "browser_download_url": "https://github.com/dilushanka/RedMonitor/releases/download/v0.2.0/RedMonitor-Setup-0.2.0-x64.exe"
                }
              ]
            }
            """;

        GitHubUpdateChecker checker = new((_, _) => Task.FromResult(sampleJson));
        UpdateCheckResult newer = await checker.CheckForUpdatesAsync(new Version(0, 1, 0));

        Assert.True(newer.UpdateAvailable);
        Assert.Equal("0.1.0", newer.CurrentVersion);
        Assert.Equal("0.2.0", newer.LatestVersion);
        Assert.EndsWith(".exe", newer.InstallerDownloadUrl, StringComparison.Ordinal);

        UpdateCheckResult same = await checker.CheckForUpdatesAsync(new Version(0, 2, 0));
        Assert.False(same.UpdateAvailable);
    }
}
