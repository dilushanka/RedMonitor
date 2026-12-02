using System.Runtime.InteropServices;

namespace RedMonitor.Windows.IpHelper;

/// <summary>
/// Native P/Invoke declarations for Windows IP Helper (<c>iphlpapi.dll</c>).
/// </summary>
internal static partial class IpHelperNative
{
    public const int AfInet = 2;
    public const int AfInet6 = 23;
    public const int ErrorInsufficientBuffer = 122;
    public const int NoError = 0;

    public const uint IfTypeEthernetCsmacd = 6;
    public const uint IfTypeSoftwareLoopback = 24;
    public const uint IfTypePpp = 23;
    public const uint IfTypeIeee80211 = 71;
    public const uint IfTypeTunnel = 131;
    public const uint IfTypePropVirtual = 53;

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    public static extern int GetIfTable2(out IntPtr table);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    public static extern void FreeMibTable(IntPtr memory);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    public static extern uint GetExtendedTcpTable(
        IntPtr tcpTable,
        ref int size,
        [MarshalAs(UnmanagedType.Bool)] bool order,
        int ulAf,
        TcpTableClass tableClass,
        uint reserved);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    public static extern uint GetExtendedUdpTable(
        IntPtr udpTable,
        ref int size,
        [MarshalAs(UnmanagedType.Bool)] bool order,
        int ulAf,
        UdpTableClass tableClass,
        uint reserved);

    public enum TcpTableClass
    {
        TcpTableOwnerPidAll = 5
    }

    public enum UdpTableClass
    {
        UdpTableOwnerPid = 1
    }

    public enum IfOperStatus
    {
        Up = 1,
        Down = 2,
        Testing = 3,
        Unknown = 4,
        Dormant = 5,
        NotPresent = 6,
        LowerLayerDown = 7
    }

    public enum NdisPhysicalMedium
    {
        Unspecified = 0,
        WirelessLan = 1,
        Native802_11 = 9,
        Bluetooth = 10,
        Wireline802_3 = 14
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MibIfRow2
    {
        public ulong InterfaceLuid;
        public uint InterfaceIndex;
        public Guid InterfaceGuid;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)]
        public string Alias;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)]
        public string Description;

        public uint PhysicalAddressLength;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] PhysicalAddress;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] PermanentPhysicalAddress;

        public uint Mtu;
        public uint Type;
        public uint TunnelType;
        public uint MediaType;
        public NdisPhysicalMedium PhysicalMediaType;
        public uint AccessType;
        public uint DirectionType;
        public byte InterfaceAndOperStatusFlags;
        public IfOperStatus OperStatus;
        public uint AdminStatus;
        public uint MediaConnectState;
        public Guid NetworkGuid;
        public uint ConnectionType;
        public ulong TransmitLinkSpeed;
        public ulong ReceiveLinkSpeed;
        public ulong InOctets;
        public ulong InUcastPkts;
        public ulong InNUcastPkts;
        public ulong InDiscards;
        public ulong InErrors;
        public ulong InUnknownProtos;
        public ulong InUcastOctets;
        public ulong InMulticastOctets;
        public ulong InBroadcastOctets;
        public ulong OutOctets;
        public ulong OutUcastPkts;
        public ulong OutNUcastPkts;
        public ulong OutDiscards;
        public ulong OutErrors;
        public ulong OutUcastOctets;
        public ulong OutMulticastOctets;
        public ulong OutBroadcastOctets;
        public ulong OutQLen;

        public readonly bool IsHardwareInterface => (InterfaceAndOperStatusFlags & 0x01) != 0;
        public readonly bool IsFilterInterface => (InterfaceAndOperStatusFlags & 0x02) != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MibTcpRowOwnerPid
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;
        public uint RemoteAddr;
        public uint RemotePort;
        public int OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MibTcp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] LocalAddr;
        public uint LocalScopeId;
        public uint LocalPort;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] RemoteAddr;
        public uint RemoteScopeId;
        public uint RemotePort;
        public uint State;
        public int OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MibUdpRowOwnerPid
    {
        public uint LocalAddr;
        public uint LocalPort;
        public int OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MibUdp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] LocalAddr;
        public uint LocalScopeId;
        public uint LocalPort;
        public int OwningPid;
    }

    public static int ConvertPort(uint networkOrderPort)
    {
        ushort port = (ushort)networkOrderPort;
        return ((port & 0x00FF) << 8) | ((port & 0xFF00) >> 8);
    }
}
