using System.Globalization;
using System.Net.Http;
using RedMonitor.Core.Models;
using RedMonitor.Core.Services;
using RedMonitor.Windows.Etw;
using RedMonitor.Windows.IpHelper;
using RedMonitor.Windows.Processes;

namespace RedMonitor.Cli;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        int durationSeconds = ParseDuration(args);
        bool runTransferTest = args.Contains("--transfer-test", StringComparer.OrdinalIgnoreCase);

        Console.WriteLine("RedMonitor Phase 1 — Network Monitoring Prototype");
        Console.WriteLine("=================================================");

        IpHelperStatisticsProvider statsProvider = new();
        IpHelperConnectionEnumerator connectionEnumerator = new();
        ProcessResolver processResolver = new();
        TrafficAggregator aggregator = new();

        IReadOnlyList<NetworkAdapterInfo> adapters = statsProvider.GetAdapters();
        Dictionary<ulong, NetworkAdapterInfo> adapterMap = adapters.ToDictionary(a => a.InterfaceLuid);

        Console.WriteLine($"\nDiscovered {adapters.Count} non-filter network interfaces:");
        foreach (NetworkAdapterInfo adapter in adapters.Where(a => a.Status == AdapterOperationalStatus.Up))
        {
            Console.WriteLine($"  [{adapter.InterfaceIndex,2}] {adapter.Name,-24} Kind={adapter.Kind,-8} Virtual={adapter.IsVirtual,-5} ({adapter.Description})");
        }

        IReadOnlyList<ActiveConnection> initialConnections = connectionEnumerator.GetActiveConnections();
        aggregator.UpdateConnectionTable(initialConnections);
        Console.WriteLine($"\nInitial active socket entries: {initialConnections.Count} (TCP+UDP, IPv4+IPv6)");

        Dictionary<ulong, InterfaceCounters> startCounters = statsProvider.GetCounters().ToDictionary(c => c.InterfaceLuid);
        Dictionary<ulong, InterfaceCounters> prevCounters = new(startCounters);

        using CancellationTokenSource cts = new();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        await using EtwNetworkTelemetryProvider etwProvider = new();
        bool etwActive = false;
        Task? etwTask = null;

        if (EtwNetworkTelemetryProvider.IsElevated())
        {
            etwActive = true;
            etwTask = etwProvider.StartAsync(aggregator.RecordSample, cts.Token);
            Console.WriteLine("ETW Kernel NetworkTCPIP session: ACTIVE (elevated).");
        }
        else
        {
            Console.WriteLine("ETW Kernel NetworkTCPIP session: UNAVAILABLE (requires Administrator privileges).");
            Console.WriteLine("Continuing with IP Helper adapter counters and socket enumeration only.");
        }

        if (runTransferTest)
        {
            _ = Task.Run(() => RunControlledTransferAsync(cts.Token), cts.Token);
        }

        Console.WriteLine($"\nMonitoring for {(durationSeconds > 0 ? $"{durationSeconds}s" : "unlimited (Ctrl+C to stop)")}...\n");

        DateTimeOffset deadline = durationSeconds > 0
            ? DateTimeOffset.UtcNow.AddSeconds(durationSeconds)
            : DateTimeOffset.MaxValue;

        while (!cts.IsCancellationRequested && DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            aggregator.UpdateConnectionTable(connectionEnumerator.GetActiveConnections());
            Dictionary<ulong, InterfaceCounters> current = statsProvider.GetCounters().ToDictionary(c => c.InterfaceLuid);

            double totalDownBps = 0;
            double totalUpBps = 0;
            foreach ((ulong luid, InterfaceCounters curr) in current)
            {
                if (!adapterMap.TryGetValue(luid, out NetworkAdapterInfo? info) || info.Kind == AdapterKind.Loopback || info.IsVirtual)
                {
                    continue;
                }

                if (prevCounters.TryGetValue(luid, out InterfaceCounters? prev))
                {
                    BandwidthRate rate = BandwidthCalculator.Calculate(prev, curr);
                    totalDownBps += rate.DownloadBytesPerSecond;
                    totalUpBps += rate.UploadBytesPerSecond;
                }
            }

            prevCounters = current;
            TrafficSnapshot snap = aggregator.GetSnapshot();
            Console.WriteLine(
                $"[{DateTime.Now:HH:mm:ss}] Physical NIC Down: {FormatBytesPerSec(totalDownBps),11} | Up: {FormatBytesPerSec(totalUpBps),11} | ETW Events: {snap.TotalEvents,7} | Lost: {etwProvider.LostEventCount}");
        }

        cts.Cancel();
        if (etwTask is not null)
        {
            try
            {
                await etwTask;
            }
            catch (OperationCanceledException)
            {
                // Expected shutdown.
            }
        }

        Dictionary<ulong, InterfaceCounters> endCounters = statsProvider.GetCounters().ToDictionary(c => c.InterfaceLuid);
        PrintFinalSummary(adapterMap, startCounters, endCounters, aggregator.GetSnapshot(), processResolver, etwActive, etwProvider.LostEventCount);
        return 0;
    }

    private static async Task RunControlledTransferAsync(CancellationToken cancellationToken)
    {
        try
        {
            using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(15) };
            using HttpResponseMessage response = await client.GetAsync("https://example.com/", cancellationToken);
            byte[] data = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            Console.WriteLine($"[TransferTest] HTTP {(int)response.StatusCode} from example.com: {data.Length} payload bytes.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Console.WriteLine($"[TransferTest] Skipped or failed: {ex.Message}");
        }
    }

    private static void PrintFinalSummary(
        Dictionary<ulong, NetworkAdapterInfo> adapterMap,
        Dictionary<ulong, InterfaceCounters> startCounters,
        Dictionary<ulong, InterfaceCounters> endCounters,
        TrafficSnapshot snapshot,
        ProcessResolver processResolver,
        bool etwActive,
        long lostEvents)
    {
        Console.WriteLine("\n=== Adapter Counter Deltas (GetIfTable2) ===");
        ulong physicalIn = 0;
        ulong physicalOut = 0;

        foreach ((ulong luid, InterfaceCounters end) in endCounters)
        {
            if (!startCounters.TryGetValue(luid, out InterfaceCounters? start) || !adapterMap.TryGetValue(luid, out NetworkAdapterInfo? info))
            {
                continue;
            }

            BandwidthRate delta = BandwidthCalculator.Calculate(start, end);
            if (delta.DeltaInBytes == 0 && delta.DeltaOutBytes == 0)
            {
                continue;
            }

            Console.WriteLine($"  {info.Name,-24} ({info.Kind,-8}, Virtual={info.IsVirtual,-5}): In={FormatBytes(delta.DeltaInBytes),10}, Out={FormatBytes(delta.DeltaOutBytes),10}");
            if (info.Kind != AdapterKind.Loopback && !info.IsVirtual)
            {
                physicalIn += delta.DeltaInBytes;
                physicalOut += delta.DeltaOutBytes;
            }
        }

        Console.WriteLine($"  Physical NIC Total: In={FormatBytes(physicalIn)}, Out={FormatBytes(physicalOut)}");

        Console.WriteLine("\n=== Process Telemetry Summary (ETW) ===");
        if (!etwActive)
        {
            Console.WriteLine("  ETW was not active (unelevated process). Run as Administrator to capture per-process ETW events.");
            return;
        }

        ulong attributedIn = 0;
        ulong attributedOut = 0;
        foreach (ProcessTrafficTotal proc in snapshot.Processes.Take(15))
        {
            attributedIn += proc.InboundBytes;
            attributedOut += proc.OutboundBytes;
            ApplicationIdentity id = processResolver.Resolve(proc.ProcessId);
            string estTag = proc.IncludesEstimated ? " [est]" : string.Empty;
            Console.WriteLine($"  PID {proc.ProcessId,6} {id.ProcessName,-24}{estTag,-6} In={FormatBytes(proc.InboundBytes),10} Out={FormatBytes(proc.OutboundBytes),10}");
        }

        Console.WriteLine($"  Attributed Total : In={FormatBytes(attributedIn)}, Out={FormatBytes(attributedOut)}");
        Console.WriteLine($"  Unattributed     : In={FormatBytes(snapshot.UnattributedInboundBytes)}, Out={FormatBytes(snapshot.UnattributedOutboundBytes)}");
        Console.WriteLine($"  ETW Lost Events  : {lostEvents}");
    }

    private static int ParseDuration(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--duration", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds) &&
                seconds >= 0)
            {
                return seconds;
            }
        }

        return 5;
    }

    private static string FormatBytes(ulong bytes) => bytes switch
    {
        >= 1_048_576 => $"{bytes / 1_048_576.0:F2} MB",
        >= 1_024 => $"{bytes / 1_024.0:F2} KB",
        _ => $"{bytes} B"
    };

    private static string FormatBytesPerSec(double bps) => bps switch
    {
        >= 1_048_576 => $"{bps / 1_048_576.0:F2} MB/s",
        >= 1_024 => $"{bps / 1_024.0:F2} KB/s",
        _ => $"{bps:F0} B/s"
    };
}
