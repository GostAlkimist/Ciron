using Ciron.Extensions.Management;
using Ciron.Extensions.Manifest;
using Ciron.Extensions.Resources;

namespace Ciron.Extensions.Network;

public enum NetworkDenial
{
    None,
    ExtensionDisabled,
    NoPermission,
    NotHttps,
    HostNotAllowed,
    TunnelNotReady,
}

/// <summary>An attempt to use the network that Ciron refused (RF-EXT-08, PV-14). Only the host is kept.</summary>
public sealed record BlockedRequest(DateTimeOffset When, string ExtensionId, string ExtensionName, string Host, NetworkDenial Reason);

public sealed record NetworkDecision(NetworkDenial Denial, string? Message)
{
    public bool Allowed => Denial == NetworkDenial.None;
}

/// <summary>
/// The only door extensions have to the network (RF-EXT-08, RI-COM-01). A request goes out only
/// when the extension has the "network" permission, the address is https, the host is among the
/// sites it declared and the user accepted, and the Shield's tunnel is ready; then it travels
/// through the tunnel and nowhere else. Everything else is refused and logged. There is no direct
/// path: without a tunnel the answer is no (fail closed).
/// </summary>
public sealed class ExtensionNetworkGate
{
    public const int MaxLogEntries = 200;

    private readonly Func<HttpClient?> _tunnelClient;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Queue<BlockedRequest> _log = new();

    /// <param name="tunnelClient">Gives an HTTP client that goes through the Shield's tunnel, or null when the tunnel is not ready.</param>
    public ExtensionNetworkGate(Func<HttpClient?> tunnelClient, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(tunnelClient);
        _tunnelClient = tunnelClient;
        _time = time ?? TimeProvider.System;
    }

    public event EventHandler<BlockedRequest>? Blocked;

    public IReadOnlyList<BlockedRequest> BlockedLog
    {
        get
        {
            lock (_gate)
            {
                return [.. _log];
            }
        }
    }

    /// <summary>Decides, without touching the network. A refusal is logged.</summary>
    public NetworkDecision Check(InstalledExtension extension, Uri? uri)
    {
        ArgumentNullException.ThrowIfNull(extension);
        var denial = Evaluate(extension, uri);
        return denial == NetworkDenial.None ? new NetworkDecision(denial, null) : Deny(extension, uri, denial);
    }

    private NetworkDecision Deny(InstalledExtension extension, Uri? uri, NetworkDenial denial)
    {
        var entry = new BlockedRequest(_time.GetUtcNow(), extension.Id, extension.Manifest.Name, uri is { IsAbsoluteUri: true } ? uri.IdnHost : string.Empty, denial);
        lock (_gate)
        {
            _log.Enqueue(entry);
            while (_log.Count > MaxLogEntries)
            {
                _log.Dequeue();
            }
        }

        Blocked?.Invoke(this, entry);
        return new NetworkDecision(denial, denial switch
        {
            NetworkDenial.ExtensionDisabled => ExtensionStrings.Net_Disabled,
            NetworkDenial.NoPermission => ExtensionStrings.Net_NoPermission,
            NetworkDenial.NotHttps => ExtensionStrings.Net_NotHttps,
            NetworkDenial.HostNotAllowed => ExtensionStrings.Net_HostNotAllowed,
            _ => ExtensionStrings.Net_NoTunnel,
        });
    }

    /// <summary>
    /// Sends a request for an extension through the tunnel, or returns null with the refusal.
    /// No cookies, no credentials and no redirects to hosts the extension may not reach.
    /// </summary>
    public async Task<(HttpResponseMessage? Response, NetworkDecision Decision)> SendAsync(
        InstalledExtension extension,
        HttpRequestMessage request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var decision = Check(extension, request.RequestUri);
        if (!decision.Allowed)
        {
            return (null, decision);
        }

        var client = _tunnelClient();
        if (client is null)
        {
            // No tunnel, no request: there is no direct path (fail closed).
            return (null, Deny(extension, request.RequestUri, NetworkDenial.TunnelNotReady));
        }

        // The tunnel client follows no redirects and keeps no cookies: a redirect comes back to the
        // extension, and asking for the new address passes through this gate again.
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        return (response, decision);
    }

    private NetworkDenial Evaluate(InstalledExtension extension, Uri? uri)
    {
        if (!extension.Enabled)
        {
            return NetworkDenial.ExtensionDisabled;
        }

        if (!extension.Manifest.Has(ManifestParser.NetworkPermission))
        {
            return NetworkDenial.NoPermission;
        }

        if (uri is null || !uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps)
        {
            return NetworkDenial.NotHttps;
        }

        if (!extension.Manifest.HostPermissions.Any(p => p.MatchesHost(uri.IdnHost))
            || (extension.SiteAccess == SiteAccessMode.SelectedSites
                && !extension.SelectedSites.Any(s => uri.IdnHost.Equals(s, StringComparison.OrdinalIgnoreCase) || uri.IdnHost.EndsWith("." + s, StringComparison.OrdinalIgnoreCase))))
        {
            return NetworkDenial.HostNotAllowed;
        }

        return NetworkDenial.None;
    }
}
