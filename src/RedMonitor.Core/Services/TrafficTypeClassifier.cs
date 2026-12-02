using RedMonitor.Core.Models;

namespace RedMonitor.Core.Services;

/// <summary>
/// Maps transport protocol and port numbers to human-readable service/traffic types.
/// </summary>
public static class TrafficTypeClassifier
{
    public static string Classify(TransportProtocol protocol, int remotePort, int localPort)
    {
        int port = remotePort > 0 ? remotePort : localPort;
        return (protocol, port) switch
        {
            (TransportProtocol.Tcp, 443) => "HTTPS (TLS)",
            (TransportProtocol.Udp, 443) => "QUIC / HTTP3",
            (TransportProtocol.Tcp, 80) => "HTTP",
            (_, 53) => "DNS",
            (TransportProtocol.Udp, 5353) => "mDNS",
            (TransportProtocol.Udp, 123) => "NTP",
            (TransportProtocol.Udp, 1900) => "SSDP / UPnP",
            (TransportProtocol.Udp, 137 or 138) => "NetBIOS",
            (TransportProtocol.Tcp, 139 or 445) => "SMB",
            (TransportProtocol.Tcp, 22) => "SSH",
            (TransportProtocol.Tcp, 3389) => "RDP",
            (TransportProtocol.Tcp, 21) => "FTP",
            (TransportProtocol.Tcp, 25 or 465 or 587) => "SMTP",
            (TransportProtocol.Tcp, 143 or 993) => "IMAP",
            (TransportProtocol.Udp, 3478 or 19302) => "STUN / WebRTC",
            (TransportProtocol.Tcp, _) => "Other TCP",
            (TransportProtocol.Udp, _) => "Other UDP",
            _ => "Other"
        };
    }
}
