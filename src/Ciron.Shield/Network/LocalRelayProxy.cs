using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Ciron.Shield.Network;

/// <summary>
/// A small HTTP proxy on 127.0.0.1 that the web engine uses in levels Estándar and Reducido.
/// It only accepts CONNECT (HTTPS tunnels; plain HTTP never leaves, RI-COM-02) and opens every
/// tunnel through its <see cref="IUpstreamConnector"/>: the user's proxy or a direct connection
/// with DNS over HTTPS. It has no other route: if the connector fails, the tunnel fails
/// (RF-ESC-03). It never logs hosts.
/// </summary>
public sealed class LocalRelayProxy : IAsyncDisposable
{
    private static readonly byte[] Established = "HTTP/1.1 200 Connection Established\r\n\r\n"u8.ToArray();
    private static readonly byte[] BadGateway = "HTTP/1.1 502 Bad Gateway\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"u8.ToArray();
    private static readonly byte[] Forbidden = "HTTP/1.1 403 Forbidden\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"u8.ToArray();

    private readonly IUpstreamConnector _connector;
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private Task? _acceptLoop;

    public LocalRelayProxy(IUpstreamConnector connector)
    {
        ArgumentNullException.ThrowIfNull(connector);
        _connector = connector;
    }

    /// <summary>Loopback port, valid after <see cref="Start"/>.</summary>
    public int Port { get; private set; }

    /// <summary>Raised once if the listener stops by itself.</summary>
    public event EventHandler? Stopped;

    public void Start()
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = AcceptLoopAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        if (_acceptLoop is not null)
        {
            await _acceptLoop.ConfigureAwait(false);
        }

        _stop.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        var token = _stop.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                _ = ServeAsync(client, token);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // Disposed on purpose.
        }
        catch (SocketException)
        {
            if (!token.IsCancellationRequested)
            {
                Stopped?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private async Task ServeAsync(TcpClient client, CancellationToken token)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                var browser = client.GetStream();
                var header = await HttpHeaderReader.ReadAsync(browser, token).ConfigureAwait(false);
                if (!TryParseConnect(header, out var host, out var port))
                {
                    await browser.WriteAsync(Forbidden, token).ConfigureAwait(false);
                    return;
                }

                Stream upstream;
                try
                {
                    upstream = await _connector.ConnectAsync(host, port, token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or SocketException)
                {
                    await browser.WriteAsync(BadGateway, token).ConfigureAwait(false);
                    return;
                }

                await using (upstream.ConfigureAwait(false))
                {
                    await browser.WriteAsync(Established, token).ConfigureAwait(false);
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(token);
                    var up = browser.CopyToAsync(upstream, linked.Token);
                    var down = upstream.CopyToAsync(browser, linked.Token);
                    await Task.WhenAny(up, down).ConfigureAwait(false);
                    await linked.CancelAsync().ConfigureAwait(false);
                    try
                    {
                        await Task.WhenAll(up, down).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
                    {
                        // One side closed: the tunnel is over.
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // A broken client or a shutdown: nothing to report and nothing to log.
            }
        }
    }

    /// <summary>Parses "CONNECT host:port HTTP/1.x". Anything else is refused.</summary>
    public static bool TryParseConnect(string header, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        var lineEnd = header.IndexOf("\r\n", StringComparison.Ordinal);
        var parts = (lineEnd < 0 ? header : header[..lineEnd]).Split(' ');
        if (parts.Length != 3 || parts[0] != "CONNECT" || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
        {
            return false;
        }

        var target = parts[1];
        var colon = target.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(target.AsSpan(colon + 1), out port) || port is <= 0 or > 65535)
        {
            return false;
        }

        host = target[..colon].Trim('[', ']');
        return host.Length > 0
               && host.Length <= 255
               && Uri.CheckHostName(host) != UriHostNameType.Unknown
               && Encoding.ASCII.GetByteCount(host) == host.Length;
    }
}
