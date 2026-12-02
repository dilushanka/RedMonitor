using RedMonitor.Core.Models;

namespace RedMonitor.Core.Services;

/// <summary>
/// Computes bandwidth rates from successive 64-bit interface counter snapshots.
/// </summary>
public static class BandwidthCalculator
{
    /// <summary>
    /// Computes download and upload rates between <paramref name="previous"/> and <paramref name="current"/>.
    /// Handles counter resets (e.g., adapter disable/enable or driver reset) without producing negative or wrapped deltas.
    /// </summary>
    public static BandwidthRate Calculate(InterfaceCounters previous, InterfaceCounters current)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(current);

        if (previous.InterfaceLuid != current.InterfaceLuid)
        {
            throw new ArgumentException(
                $"Cannot compare counters from different interfaces ({previous.InterfaceLuid} vs {current.InterfaceLuid}).",
                nameof(current));
        }

        TimeSpan elapsed = current.TimestampUtc - previous.TimestampUtc;
        if (elapsed <= TimeSpan.Zero)
        {
            return new BandwidthRate(0, 0, 0, 0, TimeSpan.Zero, CounterResetDetected: false);
        }

        bool inReset = current.InOctets < previous.InOctets;
        bool outReset = current.OutOctets < previous.OutOctets;
        bool resetDetected = inReset || outReset;

        ulong deltaIn = inReset ? current.InOctets : current.InOctets - previous.InOctets;
        ulong deltaOut = outReset ? current.OutOctets : current.OutOctets - previous.OutOctets;

        double seconds = elapsed.TotalSeconds;
        return new BandwidthRate(
            DownloadBytesPerSecond: deltaIn / seconds,
            UploadBytesPerSecond: deltaOut / seconds,
            DeltaInBytes: deltaIn,
            DeltaOutBytes: deltaOut,
            Elapsed: elapsed,
            CounterResetDetected: resetDetected);
    }
}
