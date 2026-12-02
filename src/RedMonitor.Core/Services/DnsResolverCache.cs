using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace RedMonitor.Core.Services;

/// <summary>
/// Asynchronous, non-blocking reverse-DNS cache for remote IP addresses.
/// Never blocks callers; returns cached hostnames immediately or triggers background lookup.
/// </summary>
public sealed class DnsResolverCache
{
    private readonly ConcurrentDictionary<IPAddress, CacheEntry> _cache = new();
    private readonly ConcurrentDictionary<IPAddress, byte> _inFlight = new();
    private readonly TimeSpan _ttl;
    private readonly Func<IPAddress, CancellationToken, Task<string?>> _lookupFunc;

    public DnsResolverCache(
        TimeSpan? ttl = null,
        Func<IPAddress, CancellationToken, Task<string?>>? lookupFunc = null)
    {
        _ttl = ttl ?? TimeSpan.FromMinutes(15);
        _lookupFunc = lookupFunc ?? DefaultLookupAsync;
    }

    public string? TryGetCached(IPAddress address, DateTimeOffset nowUtc)
    {
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        {
            return null;
        }

        if (_cache.TryGetValue(address, out CacheEntry? entry) && nowUtc - entry.ResolvedAtUtc < _ttl)
        {
            return entry.Hostname;
        }

        return null;
    }

    /// <summary>
    /// Returns cached hostname if available and fresh; otherwise schedules a background lookup.
    /// </summary>
    public string? GetOrScheduleResolve(IPAddress address, DateTimeOffset nowUtc)
    {
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        {
            return null;
        }

        if (_cache.TryGetValue(address, out CacheEntry? entry) && nowUtc - entry.ResolvedAtUtc < _ttl)
        {
            return entry.Hostname;
        }

        if (_inFlight.TryAdd(address, 0))
        {
            _ = ResolveInBackgroundAsync(address);
        }

        return entry?.Hostname;
    }

    private async Task ResolveInBackgroundAsync(IPAddress address)
    {
        try
        {
            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(2));
            string? hostname = await _lookupFunc(address, cts.Token).ConfigureAwait(false);
            _cache[address] = new CacheEntry(hostname, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            _cache[address] = new CacheEntry(null, DateTimeOffset.UtcNow);
        }
        finally
        {
            _inFlight.TryRemove(address, out _);
        }
    }

    private static async Task<string?> DefaultLookupAsync(IPAddress address, CancellationToken cancellationToken)
    {
        IPHostEntry entry = await Dns.GetHostEntryAsync(address.ToString(), cancellationToken).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(entry.HostName) ? null : entry.HostName;
    }

    private sealed record CacheEntry(string? Hostname, DateTimeOffset ResolvedAtUtc);
}
