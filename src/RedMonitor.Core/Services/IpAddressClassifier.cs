using System.Net;
using System.Net.Sockets;

namespace RedMonitor.Core.Services;

/// <summary>
/// Classifies IP addresses (loopback, private/RFC1918, link-local, CGNAT, public)
/// so private addresses are never sent to optional external lookups.
/// </summary>
public static class IpAddressClassifier
{
    public static bool IsPrivateOrLocal(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            byte[] b = address.GetAddressBytes();
            return b[0] == 10 ||
                   (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                   (b[0] == 192 && b[1] == 168) ||
                   (b[0] == 169 && b[1] == 254) || // Link-local
                   (b[0] == 100 && b[1] >= 64 && b[1] <= 127); // CGNAT
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.IsIPv6LinkLocal ||
                   address.IsIPv6SiteLocal ||
                   address.IsIPv6UniqueLocal ||
                   address.IsIPv6Multicast;
        }

        return false;
    }
}
