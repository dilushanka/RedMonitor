using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
using RedMonitor.Core.Abstractions;
using RedMonitor.Core.Models;

namespace RedMonitor.Windows.IpHelper;

/// <summary>
/// Enumerates active IPv4 and IPv6 TCP and UDP connections with owning process IDs
/// using <c>GetExtendedTcpTable</c> and <c>GetExtendedUdpTable</c>.
/// </summary>
public sealed class IpHelperConnectionEnumerator : IConnectionEnumerator
{
    /// <inheritdoc />
    public IReadOnlyList<ActiveConnection> GetActiveConnections()
    {
        DateTimeOffset observedAt = DateTimeOffset.UtcNow;
        List<ActiveConnection> connections = [];

        ReadTcp4Connections(connections, observedAt);
        ReadTcp6Connections(connections, observedAt);
        ReadUdp4Connections(connections, observedAt);
        ReadUdp6Connections(connections, observedAt);

        return connections;
    }

    private static void ReadTcp4Connections(List<ActiveConnection> results, DateTimeOffset observedAt)
    {
        IntPtr buffer = ReadTableBuffer(
            (IntPtr ptr, ref int size) => IpHelperNative.GetExtendedTcpTable(
                ptr, ref size, order: true, IpHelperNative.AfInet, IpHelperNative.TcpTableClass.TcpTableOwnerPidAll, 0));

        if (buffer == IntPtr.Zero)
        {
            return;
        }

        try
        {
            int count = Marshal.ReadInt32(buffer);
            IntPtr rowPtr = IntPtr.Add(buffer, 4);
            int rowSize = Marshal.SizeOf<IpHelperNative.MibTcpRowOwnerPid>();

            for (int i = 0; i < count; i++)
            {
                IpHelperNative.MibTcpRowOwnerPid row = Marshal.PtrToStructure<IpHelperNative.MibTcpRowOwnerPid>(rowPtr);
                results.Add(new ActiveConnection(
                    ProcessId: row.OwningPid,
                    Protocol: TransportProtocol.Tcp,
                    LocalAddress: new IPAddress(row.LocalAddr),
                    LocalPort: IpHelperNative.ConvertPort(row.LocalPort),
                    RemoteAddress: new IPAddress(row.RemoteAddr),
                    RemotePort: IpHelperNative.ConvertPort(row.RemotePort),
                    State: Enum.IsDefined(typeof(TcpConnectionState), (int)row.State)
                        ? (TcpConnectionState)row.State
                        : TcpConnectionState.Unknown,
                    ObservedAtUtc: observedAt));
                rowPtr = IntPtr.Add(rowPtr, rowSize);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void ReadTcp6Connections(List<ActiveConnection> results, DateTimeOffset observedAt)
    {
        IntPtr buffer = ReadTableBuffer(
            (IntPtr ptr, ref int size) => IpHelperNative.GetExtendedTcpTable(
                ptr, ref size, order: true, IpHelperNative.AfInet6, IpHelperNative.TcpTableClass.TcpTableOwnerPidAll, 0));

        if (buffer == IntPtr.Zero)
        {
            return;
        }

        try
        {
            int count = Marshal.ReadInt32(buffer);
            IntPtr rowPtr = IntPtr.Add(buffer, 4);
            int rowSize = Marshal.SizeOf<IpHelperNative.MibTcp6RowOwnerPid>();

            for (int i = 0; i < count; i++)
            {
                IpHelperNative.MibTcp6RowOwnerPid row = Marshal.PtrToStructure<IpHelperNative.MibTcp6RowOwnerPid>(rowPtr);
                results.Add(new ActiveConnection(
                    ProcessId: row.OwningPid,
                    Protocol: TransportProtocol.Tcp,
                    LocalAddress: new IPAddress(row.LocalAddr, row.LocalScopeId),
                    LocalPort: IpHelperNative.ConvertPort(row.LocalPort),
                    RemoteAddress: new IPAddress(row.RemoteAddr, row.RemoteScopeId),
                    RemotePort: IpHelperNative.ConvertPort(row.RemotePort),
                    State: Enum.IsDefined(typeof(TcpConnectionState), (int)row.State)
                        ? (TcpConnectionState)row.State
                        : TcpConnectionState.Unknown,
                    ObservedAtUtc: observedAt));
                rowPtr = IntPtr.Add(rowPtr, rowSize);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void ReadUdp4Connections(List<ActiveConnection> results, DateTimeOffset observedAt)
    {
        IntPtr buffer = ReadTableBuffer(
            (IntPtr ptr, ref int size) => IpHelperNative.GetExtendedUdpTable(
                ptr, ref size, order: true, IpHelperNative.AfInet, IpHelperNative.UdpTableClass.UdpTableOwnerPid, 0));

        if (buffer == IntPtr.Zero)
        {
            return;
        }

        try
        {
            int count = Marshal.ReadInt32(buffer);
            IntPtr rowPtr = IntPtr.Add(buffer, 4);
            int rowSize = Marshal.SizeOf<IpHelperNative.MibUdpRowOwnerPid>();

            for (int i = 0; i < count; i++)
            {
                IpHelperNative.MibUdpRowOwnerPid row = Marshal.PtrToStructure<IpHelperNative.MibUdpRowOwnerPid>(rowPtr);
                results.Add(new ActiveConnection(
                    ProcessId: row.OwningPid,
                    Protocol: TransportProtocol.Udp,
                    LocalAddress: new IPAddress(row.LocalAddr),
                    LocalPort: IpHelperNative.ConvertPort(row.LocalPort),
                    RemoteAddress: IPAddress.Any,
                    RemotePort: 0,
                    State: TcpConnectionState.Unknown,
                    ObservedAtUtc: observedAt));
                rowPtr = IntPtr.Add(rowPtr, rowSize);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void ReadUdp6Connections(List<ActiveConnection> results, DateTimeOffset observedAt)
    {
        IntPtr buffer = ReadTableBuffer(
            (IntPtr ptr, ref int size) => IpHelperNative.GetExtendedUdpTable(
                ptr, ref size, order: true, IpHelperNative.AfInet6, IpHelperNative.UdpTableClass.UdpTableOwnerPid, 0));

        if (buffer == IntPtr.Zero)
        {
            return;
        }

        try
        {
            int count = Marshal.ReadInt32(buffer);
            IntPtr rowPtr = IntPtr.Add(buffer, 4);
            int rowSize = Marshal.SizeOf<IpHelperNative.MibUdp6RowOwnerPid>();

            for (int i = 0; i < count; i++)
            {
                IpHelperNative.MibUdp6RowOwnerPid row = Marshal.PtrToStructure<IpHelperNative.MibUdp6RowOwnerPid>(rowPtr);
                results.Add(new ActiveConnection(
                    ProcessId: row.OwningPid,
                    Protocol: TransportProtocol.Udp,
                    LocalAddress: new IPAddress(row.LocalAddr, row.LocalScopeId),
                    LocalPort: IpHelperNative.ConvertPort(row.LocalPort),
                    RemoteAddress: IPAddress.IPv6Any,
                    RemotePort: 0,
                    State: TcpConnectionState.Unknown,
                    ObservedAtUtc: observedAt));
                rowPtr = IntPtr.Add(rowPtr, rowSize);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private delegate uint TableQueryDelegate(IntPtr buffer, ref int size);

    private static IntPtr ReadTableBuffer(TableQueryDelegate query)
    {
        int bufferSize = 0;
        uint result = query(IntPtr.Zero, ref bufferSize);
        if (result == IpHelperNative.NoError || bufferSize <= 0)
        {
            return IntPtr.Zero;
        }

        if (result != IpHelperNative.ErrorInsufficientBuffer)
        {
            throw new Win32Exception((int)result, $"IP Helper table query failed with error code {result}.");
        }

        // Retry loop in case table grows between size query and data copy.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            IntPtr buffer = Marshal.AllocHGlobal(bufferSize);
            result = query(buffer, ref bufferSize);
            if (result == IpHelperNative.NoError)
            {
                return buffer;
            }

            Marshal.FreeHGlobal(buffer);
            if (result != IpHelperNative.ErrorInsufficientBuffer)
            {
                throw new Win32Exception((int)result, $"IP Helper table query failed with error code {result}.");
            }
        }

        throw new Win32Exception(IpHelperNative.ErrorInsufficientBuffer, "IP Helper table grew repeatedly during enumeration.");
    }
}
