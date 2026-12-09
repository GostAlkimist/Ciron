using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Ciron.Shield.Network;

/// <summary>The user's proxy rejected the user or password.</summary>
public sealed class ProxyAuthenticationException() : IOException("The proxy rejected the user or password.");

/// <summary>Opens the outgoing connection of the local relay for one host and port.</summary>
public interface IUpstreamConnector
{
    /// <summary>
    /// Connects to <paramref name="host"/> (a DNS name or an IP literal) and returns the stream.
    /// Throws <see cref="IOException"/> or <see cref="SocketException"/> on failure; it never
    /// falls back to another route.
    /// </summary>
    Task<Stream> ConnectAsync(string host, int port, CancellationToken cancellationToken);
}

/// <summary>
/// SOCKS5 (RFC 1928) with optional user/password (RFC 1929). The host name is sent to the proxy,
/// so it is resolved there and never by the device (RF-ESC-05).
/// </summary>
public sealed class Socks5Connector(ProxySettings proxy) : IUpstreamConnector
{
    public async Task<Stream> ConnectAsync(string host, int port, CancellationToken cancellationToken)
    {
        var hostBytes = Encoding.ASCII.GetBytes(host);
        if (hostBytes.Length is 0 or > 255)
        {
            throw new IOException("Invalid host name.");
        }

        var stream = await UpstreamTcp.OpenAsync(proxy.Host, proxy.Port, cancellationToken).ConfigureAwait(false);
        try
        {
            // Greeting: offer "no auth" and, when configured, "user/password".
            byte[] greeting = proxy.HasCredentials ? [5, 2, 0, 2] : [5, 1, 0];
            await stream.WriteAsync(greeting, cancellationToken).ConfigureAwait(false);
            var choice = new byte[2];
            await stream.ReadExactlyAsync(choice, cancellationToken).ConfigureAwait(false);
            if (choice[0] != 5)
            {
                throw new IOException("The proxy is not SOCKS5.");
            }

            if (choice[1] == 2 && proxy.HasCredentials)
            {
                var user = Encoding.UTF8.GetBytes(proxy.UserName!);
                var pass = Encoding.UTF8.GetBytes(proxy.Password ?? string.Empty);
                if (user.Length > 255 || pass.Length > 255)
                {
                    throw new IOException("Proxy credentials are too long.");
                }

                byte[] auth = [1, (byte)user.Length, .. user, (byte)pass.Length, .. pass];
                await stream.WriteAsync(auth, cancellationToken).ConfigureAwait(false);
                var authReply = new byte[2];
                await stream.ReadExactlyAsync(authReply, cancellationToken).ConfigureAwait(false);
                if (authReply[1] != 0)
                {
                    throw new ProxyAuthenticationException();
                }
            }
            else if (choice[1] != 0)
            {
                throw new IOException("The proxy requires an authentication Ciron cannot provide.");
            }

            // CONNECT with a domain name (ATYP 3): remote DNS.
            var portBytes = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(portBytes, (ushort)port);
            byte[] request = [5, 1, 0, 3, (byte)hostBytes.Length, .. hostBytes, .. portBytes];
            await stream.WriteAsync(request, cancellationToken).ConfigureAwait(false);

            var head = new byte[4];
            await stream.ReadExactlyAsync(head, cancellationToken).ConfigureAwait(false);
            if (head[0] != 5 || head[1] != 0)
            {
                throw new IOException($"The proxy could not reach the site (SOCKS5 code {head[1]}).");
            }

            // Skip the bound address.
            var skip = head[3] switch
            {
                1 => 4,
                4 => 16,
                3 => -1,
                _ => throw new IOException("Malformed SOCKS5 reply."),
            };
            if (skip < 0)
            {
                var length = new byte[1];
                await stream.ReadExactlyAsync(length, cancellationToken).ConfigureAwait(false);
                skip = length[0];
            }

            await stream.ReadExactlyAsync(new byte[skip + 2], cancellationToken).ConfigureAwait(false);
            return stream;
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}

/// <summary>HTTP proxy with CONNECT and optional Basic authentication. The proxy resolves the name.</summary>
public sealed class HttpConnectConnector(ProxySettings proxy) : IUpstreamConnector
{
    public async Task<Stream> ConnectAsync(string host, int port, CancellationToken cancellationToken)
    {
        var target = host.Contains(':', StringComparison.Ordinal) ? $"[{host}]:{port}" : $"{host}:{port}";
        var request = new StringBuilder()
            .Append("CONNECT ").Append(target).Append(" HTTP/1.1\r\n")
            .Append("Host: ").Append(target).Append("\r\n");
        if (proxy.HasCredentials)
        {
            var token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{proxy.UserName}:{proxy.Password}"));
            request.Append("Proxy-Authorization: Basic ").Append(token).Append("\r\n");
        }

        request.Append("\r\n");

        var stream = await UpstreamTcp.OpenAsync(proxy.Host, proxy.Port, cancellationToken).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes(request.ToString()), cancellationToken).ConfigureAwait(false);
            var header = await HttpHeaderReader.ReadAsync(stream, cancellationToken).ConfigureAwait(false);
            var parts = header.Split(' ', 3);
            if (parts.Length < 2 || !parts[0].StartsWith("HTTP/1.", StringComparison.Ordinal))
            {
                throw new IOException("The proxy is not an HTTP proxy.");
            }

            if (parts[1] == "407")
            {
                throw new ProxyAuthenticationException();
            }

            if (parts[1] != "200")
            {
                throw new IOException($"The proxy could not reach the site (HTTP {parts[1]}).");
            }

            return stream;
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}

/// <summary>
/// Direct connection for level Reducido. Names are resolved only by DNS over HTTPS, never by the
/// system resolver (RF-ESC-05). Addresses of the local network are refused, so a page cannot use
/// the browser to reach the router or other devices.
/// </summary>
public sealed class DirectDohConnector(IDohResolver resolver) : IUpstreamConnector
{
    public async Task<Stream> ConnectAsync(string host, int port, CancellationToken cancellationToken)
    {
        IReadOnlyList<IPAddress> addresses = IPAddress.TryParse(host, out var literal)
            ? [literal]
            : await resolver.ResolveAsync(host, cancellationToken).ConfigureAwait(false);

        Exception? last = null;
        foreach (var address in addresses)
        {
            if (!IsPublic(address))
            {
                last = new IOException("Local network addresses are not reachable from pages.");
                continue;
            }

            try
            {
                return await UpstreamTcp.OpenAsync(address, port, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                last = ex;
            }
        }

        throw last ?? new IOException("The name does not exist.");
    }

    /// <summary>False for loopback, private, link-local, CGNAT, multicast and unspecified addresses.</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        {
            return false;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return !(b[0] == 10
                     || b[0] == 0
                     || (b[0] == 172 && b[1] is >= 16 and <= 31)
                     || (b[0] == 192 && b[1] == 168)
                     || (b[0] == 169 && b[1] == 254)
                     || (b[0] == 100 && b[1] is >= 64 and <= 127)
                     || b[0] >= 224);
        }

        var bytes = address.GetAddressBytes();
        return !(address.IsIPv6LinkLocal
                 || address.IsIPv6SiteLocal
                 || address.IsIPv6Multicast
                 || (bytes[0] & 0xFE) == 0xFC); // fc00::/7 unique local
    }
}

internal static class UpstreamTcp
{
    public static async Task<Stream> OpenAsync(string host, int port, CancellationToken cancellationToken)
    {
        // The proxy's own address is the only name the system resolver ever sees, and only when
        // the user typed a name instead of an IP for it.
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public static async Task<Stream> OpenAsync(IPAddress address, int port, CancellationToken cancellationToken)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(address, port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

internal static class HttpHeaderReader
{
    private const int MaxHeaderBytes = 8192;

    /// <summary>Reads up to the blank line that ends an HTTP header block and returns the block.</summary>
    public static async Task<string> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        // Byte by byte so nothing after the header (tunnel data) is consumed.
        var buffer = new byte[MaxHeaderBytes];
        var one = new byte[1];
        var length = 0;
        while (length < MaxHeaderBytes)
        {
            if (await stream.ReadAsync(one, cancellationToken).ConfigureAwait(false) == 0)
            {
                throw new IOException("Connection closed before the header ended.");
            }

            buffer[length++] = one[0];
            if (length >= 4 && buffer[length - 1] == '\n' && buffer[length - 2] == '\r'
                && buffer[length - 3] == '\n' && buffer[length - 4] == '\r')
            {
                return Encoding.ASCII.GetString(buffer, 0, length);
            }
        }

        throw new IOException("Header too large.");
    }
}
