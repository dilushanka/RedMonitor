using System.Globalization;

namespace RedMonitor.Core.Services;

/// <summary>
/// Human-readable formatting helpers for byte counts and network speeds.
/// </summary>
public static class ByteFormatter
{
    public static string FormatBytes(ulong bytes)
    {
        return bytes switch
        {
            >= 1_099_511_627_776UL => string.Format(CultureInfo.InvariantCulture, "{0:F2} TB", bytes / 1_099_511_627_776.0),
            >= 1_073_741_824UL => string.Format(CultureInfo.InvariantCulture, "{0:F2} GB", bytes / 1_073_741_824.0),
            >= 1_048_576UL => string.Format(CultureInfo.InvariantCulture, "{0:F2} MB", bytes / 1_048_576.0),
            >= 1_024UL => string.Format(CultureInfo.InvariantCulture, "{0:F1} KB", bytes / 1_024.0),
            _ => string.Format(CultureInfo.InvariantCulture, "{0} B", bytes)
        };
    }

    public static string FormatSpeed(double bytesPerSecond)
    {
        if (bytesPerSecond <= 0)
        {
            return "0 B/s";
        }

        return bytesPerSecond switch
        {
            >= 1_073_741_824.0 => string.Format(CultureInfo.InvariantCulture, "{0:F2} GB/s", bytesPerSecond / 1_073_741_824.0),
            >= 1_048_576.0 => string.Format(CultureInfo.InvariantCulture, "{0:F2} MB/s", bytesPerSecond / 1_048_576.0),
            >= 1_024.0 => string.Format(CultureInfo.InvariantCulture, "{0:F1} KB/s", bytesPerSecond / 1_024.0),
            _ => string.Format(CultureInfo.InvariantCulture, "{0:F0} B/s", bytesPerSecond)
        };
    }
}
