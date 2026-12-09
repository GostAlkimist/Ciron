using System.Net.Http;

namespace Ciron.Shield.Network;

/// <summary>
/// HTTP client for Ciron's own downloads (lists, extension catalogue, updates). Every connection
/// is opened by the Shield's tunnel connector, so it leaves exactly like page traffic
/// (RI-COM-01, RF-ESC-17) and names are resolved inside the tunnel. No cookies, no redirects,
/// no User-Agent, no identifiers (RI-COM-04). HTTPS only.
/// </summary>
public static class TunnelHttp
{
    /// <summary>Creates a client bound to the route in use now; null when no network is running (fail closed).</summary>
    public static HttpClient? Create(ITunnelConnectorProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (provider.TunnelConnector is not { } connector)
        {
            return null;
        }

        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            UseCookies = false,
            AllowAutoRedirect = false,
            ConnectCallback = async (context, cancellationToken)
                => await connector.ConnectAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, cancellationToken).ConfigureAwait(false),
        };
        return new HttpClient(new HttpsOnlyHandler(handler)) { Timeout = TimeSpan.FromMinutes(2) };
    }

    private sealed class HttpsOnlyHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => request.RequestUri?.Scheme == Uri.UriSchemeHttps
                ? base.SendAsync(request, cancellationToken)
                : throw new HttpRequestException("Only https is allowed.");
    }
}
