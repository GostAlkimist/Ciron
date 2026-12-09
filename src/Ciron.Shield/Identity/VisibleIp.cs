using System.Net;
using System.Text.Json;

namespace Ciron.Shield.Identity;

/// <summary>What a site sees as the visitor's address, for the Shield panel (RF-ESC-18).</summary>
/// <param name="Address">The IP address sites see.</param>
/// <param name="IsTor">True when that address is a Tor exit.</param>
/// <param name="CountryCode">ISO 3166 two-letter code, or null when no country table is installed.</param>
public sealed record VisibleIpInfo(IPAddress Address, bool IsTor, string? CountryCode);

public interface IVisibleIpSource
{
    /// <summary>Asks, through the Shield's tunnel, which address sites see. Null when it cannot be known.</summary>
    Task<VisibleIpInfo?> GetAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads the visible address from the Tor Project's own checker (check.torproject.org/api/ip),
/// always through the tunnel of the level in use, with no cookies or identifiers. It only runs
/// when the user asks for it in the panel. The country comes from an offline table, never from
/// an online lookup service.
/// </summary>
public sealed class TorCheckIpSource(Func<HttpClient?> tunnelHttp, GeoIpCountryTable? countries = null) : IVisibleIpSource
{
    public static readonly Uri Endpoint = new("https://check.torproject.org/api/ip");

    public async Task<VisibleIpInfo?> GetAsync(CancellationToken cancellationToken = default)
    {
        using var http = tunnelHttp();
        if (http is null)
        {
            return null; // No tunnel: nothing is asked.
        }

        try
        {
            using var response = await http.GetAsync(Endpoint, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return Parse(json, countries);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException
                                   || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    /// <summary>Parses {"IsTor":true,"IP":"185.220.101.1"}.</summary>
    public static VisibleIpInfo? Parse(string json, GeoIpCountryTable? countries = null)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("IP", out var ip) || ip.ValueKind != JsonValueKind.String
                || !IPAddress.TryParse(ip.GetString(), out var address))
            {
                return null;
            }

            var isTor = root.TryGetProperty("IsTor", out var tor) && tor.ValueKind == JsonValueKind.True;
            return new VisibleIpInfo(address, isTor, countries?.Lookup(address));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
