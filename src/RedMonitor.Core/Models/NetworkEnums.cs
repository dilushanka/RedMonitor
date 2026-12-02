namespace RedMonitor.Core.Models;

/// <summary>
/// Transport-layer protocol observed for a network flow or connection.
/// </summary>
public enum TransportProtocol
{
    Unknown = 0,
    Tcp = 6,
    Udp = 17
}

/// <summary>
/// Direction of network traffic relative to the local host.
/// </summary>
public enum TrafficDirection
{
    Unknown = 0,
    Inbound = 1,
    Outbound = 2
}

/// <summary>
/// Categorized physical or virtual network adapter kind.
/// </summary>
public enum AdapterKind
{
    Unknown = 0,
    Ethernet = 1,
    Wireless = 2,
    Vpn = 3,
    Virtual = 4,
    Loopback = 5
}

/// <summary>
/// Operational state of a network adapter.
/// </summary>
public enum AdapterOperationalStatus
{
    Unknown = 0,
    Up = 1,
    Down = 2,
    Dormant = 3
}

/// <summary>
/// TCP connection states aligned with Windows MIB_TCP_STATE values.
/// </summary>
public enum TcpConnectionState
{
    Unknown = 0,
    Closed = 1,
    Listen = 2,
    SynSent = 3,
    SynReceived = 4,
    Established = 5,
    FinWait1 = 6,
    FinWait2 = 7,
    CloseWait = 8,
    Closing = 9,
    LastAck = 10,
    TimeWait = 11,
    DeleteTcb = 12
}
