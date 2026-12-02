using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace RedMonitor.Core.Services;

public sealed record GeoLocationInfo(
    string Country,
    string CountryCode,
    double Latitude,
    double Longitude);

/// <summary>
/// Optional, privacy-gated GeoIP cache. Disabled by default; never queries private,
/// loopback, or link-local IP addresses.
/// </summary>
public sealed class GeoIpLookupCache
{
    private readonly ConcurrentDictionary<IPAddress, GeoLocationInfo?> _cache = new();
    private readonly ConcurrentDictionary<IPAddress, byte> _inFlight = new();
    private readonly Func<IPAddress, CancellationToken, Task<GeoLocationInfo?>> _lookupFunc;

    public GeoIpLookupCache(Func<IPAddress, CancellationToken, Task<GeoLocationInfo?>>? lookupFunc = null)
    {
        _lookupFunc = lookupFunc ?? DefaultLookupAsync;
    }

    public GeoLocationInfo? GetOrSchedule(IPAddress address, bool isGeoIpEnabled)
    {
        if (IpAddressClassifier.IsPrivateOrLocal(address))
        {
            return new GeoLocationInfo("Local Network", "LAN", 0, 0);
        }

        if (!isGeoIpEnabled)
        {
            return null;
        }

        if (_cache.TryGetValue(address, out GeoLocationInfo? cached))
        {
            return cached;
        }

        if (_inFlight.TryAdd(address, 0))
        {
            _ = ResolveAsync(address);
        }

        return null;
    }

    private async Task ResolveAsync(IPAddress address)
    {
        try
        {
            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(3));
            GeoLocationInfo? result = await _lookupFunc(address, cts.Token).ConfigureAwait(false);
            _cache[address] = result;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _cache[address] = null;
        }
        finally
        {
            _inFlight.TryRemove(address, out _);
        }
    }

    private static async Task<GeoLocationInfo?> DefaultLookupAsync(IPAddress address, CancellationToken cancellationToken)
    {
        using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(3) };
        string url = $"http://ip-api.com/json/{address}?fields=status,country,countryCode,lat,lon";
        using HttpResponseMessage response = await client.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using JsonDocument doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        JsonElement root = doc.RootElement;

        if (!root.TryGetProperty("status", out JsonElement statusEl) || statusEl.GetString() != "success")
        {
            return null;
        }

        string country = root.TryGetProperty("country", out JsonElement c) ? (c.GetString() ?? "Unknown") : "Unknown";
        string code = root.TryGetProperty("countryCode", out JsonElement cc) ? (cc.GetString() ?? "??") : "??";
        double lat = root.TryGetProperty("lat", out JsonElement la) ? la.GetDouble() : 0;
        double lon = root.TryGetProperty("lon", out JsonElement lo) ? lo.GetDouble() : 0;

        return new GeoLocationInfo(country, code, lat, lon);
    }
}
