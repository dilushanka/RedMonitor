using System.ComponentModel;
using System.Runtime.InteropServices;
using RedMonitor.Core.Abstractions;
using RedMonitor.Core.Models;

namespace RedMonitor.Windows.IpHelper;

/// <summary>
/// Queries network adapter metadata and 64-bit byte counters using Windows IP Helper (<c>GetIfTable2</c>).
/// </summary>
public sealed class IpHelperStatisticsProvider : IInterfaceStatisticsProvider
{
    /// <inheritdoc />
    public IReadOnlyList<NetworkAdapterInfo> GetAdapters()
    {
        List<IpHelperNative.MibIfRow2> rows = ReadIfTable2Rows();
        List<NetworkAdapterInfo> adapters = new(rows.Count);

        foreach (IpHelperNative.MibIfRow2 row in rows)
        {
            // Skip NDIS filter lightweight interfaces to avoid double-counting traffic with underlying NICs.
            if (row.IsFilterInterface)
            {
                continue;
            }

            AdapterKind kind = ClassifyAdapterKind(row);
            bool isVirtual = !row.IsHardwareInterface || kind is AdapterKind.Loopback or AdapterKind.Virtual or AdapterKind.Vpn;

            adapters.Add(new NetworkAdapterInfo(
                InterfaceLuid: row.InterfaceLuid,
                InterfaceIndex: row.InterfaceIndex,
                Name: row.Alias ?? string.Empty,
                Description: row.Description ?? string.Empty,
                Kind: kind,
                Status: MapOperStatus(row.OperStatus),
                IsVirtual: isVirtual));
        }

        return adapters;
    }

    /// <inheritdoc />
    public IReadOnlyList<InterfaceCounters> GetCounters()
    {
        DateTimeOffset timestamp = DateTimeOffset.UtcNow;
        List<IpHelperNative.MibIfRow2> rows = ReadIfTable2Rows();
        List<InterfaceCounters> counters = new(rows.Count);

        foreach (IpHelperNative.MibIfRow2 row in rows)
        {
            if (row.IsFilterInterface)
            {
                continue;
            }

            counters.Add(new InterfaceCounters(
                InterfaceLuid: row.InterfaceLuid,
                TimestampUtc: timestamp,
                InOctets: row.InOctets,
                OutOctets: row.OutOctets));
        }

        return counters;
    }

    private static List<IpHelperNative.MibIfRow2> ReadIfTable2Rows()
    {
        int result = IpHelperNative.GetIfTable2(out IntPtr tablePtr);
        if (result != IpHelperNative.NoError)
        {
            throw new Win32Exception(result, $"GetIfTable2 failed with error code {result}.");
        }

        try
        {
            int numEntries = Marshal.ReadInt32(tablePtr);
            // MIB_IF_TABLE2: ULONG NumEntries (4 bytes) + 4 bytes padding on 64-bit before MIB_IF_ROW2 Table[1] (8-byte aligned).
            IntPtr rowPtr = IntPtr.Add(tablePtr, 8);
            int rowSize = Marshal.SizeOf<IpHelperNative.MibIfRow2>();

            List<IpHelperNative.MibIfRow2> rows = new(numEntries);
            for (int i = 0; i < numEntries; i++)
            {
                IpHelperNative.MibIfRow2 row = Marshal.PtrToStructure<IpHelperNative.MibIfRow2>(rowPtr);
                rows.Add(row);
                rowPtr = IntPtr.Add(rowPtr, rowSize);
            }

            return rows;
        }
        finally
        {
            IpHelperNative.FreeMibTable(tablePtr);
        }
    }

    private static AdapterKind ClassifyAdapterKind(IpHelperNative.MibIfRow2 row)
    {
        if (row.Type == IpHelperNative.IfTypeSoftwareLoopback)
        {
            return AdapterKind.Loopback;
        }

        if (row.Type is IpHelperNative.IfTypeTunnel or IpHelperNative.IfTypePpp)
        {
            return AdapterKind.Vpn;
        }

        if (row.Type == IpHelperNative.IfTypeIeee80211 ||
            row.PhysicalMediaType is IpHelperNative.NdisPhysicalMedium.WirelessLan or IpHelperNative.NdisPhysicalMedium.Native802_11)
        {
            return AdapterKind.Wireless;
        }

        if (row.Type == IpHelperNative.IfTypePropVirtual)
        {
            return AdapterKind.Virtual;
        }

        if (row.Type == IpHelperNative.IfTypeEthernetCsmacd)
        {
            if (row.Description?.Contains("VPN", StringComparison.OrdinalIgnoreCase) == true ||
                row.Description?.Contains("WireGuard", StringComparison.OrdinalIgnoreCase) == true ||
                row.Description?.Contains("TAP-Windows", StringComparison.OrdinalIgnoreCase) == true ||
                row.Description?.Contains("OpenVPN", StringComparison.OrdinalIgnoreCase) == true)
            {
                return AdapterKind.Vpn;
            }

            return row.IsHardwareInterface ? AdapterKind.Ethernet : AdapterKind.Virtual;
        }

        return row.IsHardwareInterface ? AdapterKind.Unknown : AdapterKind.Virtual;
    }

    private static AdapterOperationalStatus MapOperStatus(IpHelperNative.IfOperStatus status)
    {
        return status switch
        {
            IpHelperNative.IfOperStatus.Up => AdapterOperationalStatus.Up,
            IpHelperNative.IfOperStatus.Down or IpHelperNative.IfOperStatus.NotPresent or IpHelperNative.IfOperStatus.LowerLayerDown => AdapterOperationalStatus.Down,
            IpHelperNative.IfOperStatus.Dormant => AdapterOperationalStatus.Dormant,
            _ => AdapterOperationalStatus.Unknown
        };
    }
}
