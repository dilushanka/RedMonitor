using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace RedMonitor.Windows.IpHelper;

public sealed record LanDeviceInfo(
    string IpAddress,
    string MacAddress,
    string State,
    uint InterfaceIndex);

/// <summary>
/// Discovers local network devices from the Windows IPv4/IPv6 neighbor (ARP/NDP) cache
/// using <c>GetIpNetTable2</c> without generating active network scan traffic.
/// </summary>
public static class ArpDeviceScanner
{
    private const int AfUnspec = 0;

    public static IReadOnlyList<LanDeviceInfo> GetNeighborDevices()
    {
        int result = GetIpNetTable2(AfUnspec, out IntPtr tablePtr);
        if (result != 0)
        {
            throw new Win32Exception(result, $"GetIpNetTable2 failed with error code {result}.");
        }

        try
        {
            int numEntries = Marshal.ReadInt32(tablePtr);
            IntPtr rowPtr = IntPtr.Add(tablePtr, 8);
            int rowSize = Marshal.SizeOf<MibIpNetRow2>();

            List<LanDeviceInfo> devices = [];
            for (int i = 0; i < numEntries; i++)
            {
                MibIpNetRow2 row = Marshal.PtrToStructure<MibIpNetRow2>(rowPtr);
                rowPtr = IntPtr.Add(rowPtr, rowSize);

                if (row.PhysicalAddressLength == 0 || row.State is NlNeighborState.Unreachable or NlNeighborState.Incomplete)
                {
                    continue;
                }

                IPAddress? ip = ExtractIpAddress(row.Address);
                if (ip is null || IPAddress.IsLoopback(ip) || ip.IsIPv6Multicast)
                {
                    continue;
                }

                // Skip IPv4 multicast / broadcast (224.0.0.0/4, 255.255.255.255)
                if (ip.AddressFamily == AddressFamily.InterNetwork)
                {
                    byte first = ip.GetAddressBytes()[0];
                    if (first >= 224)
                    {
                        continue;
                    }
                }

                string mac = BitConverter.ToString(row.PhysicalAddress, 0, (int)Math.Min(row.PhysicalAddressLength, 8));
                devices.Add(new LanDeviceInfo(ip.ToString(), mac, row.State.ToString(), row.InterfaceIndex));
            }

            return devices
                .DistinctBy(d => (d.IpAddress, d.MacAddress))
                .OrderBy(d => d.IpAddress, StringComparer.Ordinal)
                .ToList();
        }
        finally
        {
            IpHelperNative.FreeMibTable(tablePtr);
        }
    }

    private static IPAddress? ExtractIpAddress(SockaddrInet addr)
    {
        return addr.Family switch
        {
            IpHelperNative.AfInet => new IPAddress(addr.Data.AsSpan(2, 4)),
            IpHelperNative.AfInet6 => new IPAddress(addr.Data.AsSpan(6, 16)),
            _ => null
        };
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int GetIpNetTable2(int family, out IntPtr table);

    private enum NlNeighborState
    {
        Unreachable = 0,
        Incomplete = 1,
        Probe = 2,
        Delay = 3,
        Stale = 4,
        Reachable = 5,
        Permanent = 6
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SockaddrInet
    {
        public ushort Family;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 26)]
        public byte[] Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibIpNetRow2
    {
        public SockaddrInet Address;
        public uint InterfaceIndex;
        public ulong InterfaceLuid;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] PhysicalAddress;

        public uint PhysicalAddressLength;
        public NlNeighborState State;
        public byte Flags;
        public uint ReachabilityTime;
    }
}
