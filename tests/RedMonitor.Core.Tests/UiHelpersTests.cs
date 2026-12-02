using RedMonitor.Core.Services;
using Xunit;

namespace RedMonitor.Core.Tests;

public sealed class UiHelpersTests
{
    [Fact]
    public void ByteFormatter_FormatsBytesAndSpeedsAccurately()
    {
        Assert.Equal("512 B", ByteFormatter.FormatBytes(512));
        Assert.Equal("2.0 KB", ByteFormatter.FormatBytes(2048));
        Assert.Equal("1.50 MB", ByteFormatter.FormatBytes(1_572_864));
        Assert.Equal("0 B/s", ByteFormatter.FormatSpeed(0));
        Assert.Equal("1.50 MB/s", ByteFormatter.FormatSpeed(1_572_864));
    }

    [Fact]
    public void LiveGraphBuffer_RespectsPauseResumeAndClear()
    {
        LiveGraphBuffer buffer = new(maxPoints: 10);
        DateTimeOffset t0 = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

        buffer.AddPoint(t0, 100, 50);
        Assert.Equal(1, buffer.Count);

        buffer.Pause();
        buffer.AddPoint(t0.AddSeconds(1), 200, 100);
        Assert.Equal(1, buffer.Count);

        buffer.Resume();
        buffer.AddPoint(t0.AddSeconds(2), 300, 150);
        Assert.Equal(2, buffer.Count);

        IReadOnlyList<GraphDataPoint> window = buffer.GetWindow(TimeSpan.FromSeconds(1), t0.AddSeconds(2));
        Assert.Single(window);
        Assert.Equal(300, window[0].DownloadBytesPerSecond);

        buffer.Clear();
        Assert.Equal(0, buffer.Count);
    }
}
