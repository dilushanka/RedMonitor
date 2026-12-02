using System.Net;
using RedMonitor.Core.Models;
using RedMonitor.Core.Services;
using Xunit;

namespace RedMonitor.Core.Tests;

public sealed class Phase4CoreTests
{
    [Fact]
    public async Task DnsResolverCache_ResolvesAsynchronouslyAndCaches()
    {
        int callCount = 0;
        DnsResolverCache cache = new(
            TimeSpan.FromMinutes(5),
            (ip, _) =>
            {
                Interlocked.Increment(ref callCount);
                return Task.FromResult<string?>("example.com");
            });

        IPAddress ip = IPAddress.Parse("93.184.216.34");
        DateTimeOffset now = DateTimeOffset.UtcNow;

        Assert.Null(cache.GetOrScheduleResolve(ip, now));
        await Task.Delay(50);

        Assert.Equal("example.com", cache.GetOrScheduleResolve(ip, now));
        Assert.Equal(1, callCount);
    }

    [Fact]
    public void ReportExporter_FormatsCsvWithEscapingAndJson()
    {
        DateTimeOffset ts = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        StoredApplicationRecord[] apps =
        [
            new(1, "app.exe", @"C:\Program Files\Test, Inc\app.exe", "Test, Inc.", ts, ts, 1024, 512)
        ];

        string csv = ReportExporter.ExportApplicationsToCsv(apps);
        Assert.Contains("ProcessName,ExecutablePath,Publisher", csv, StringComparison.Ordinal);
        Assert.Contains("\"C:\\Program Files\\Test, Inc\\app.exe\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"Test, Inc.\"", csv, StringComparison.Ordinal);

        string json = ReportExporter.ExportToJson(apps);
        Assert.Contains("\"processName\": \"app.exe\"", json, StringComparison.Ordinal);
    }
}
