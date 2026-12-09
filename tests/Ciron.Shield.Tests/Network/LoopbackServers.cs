using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Ciron.Shield.Tests.Network;

/// <summary>Echo server on 127.0.0.1: stands in for "the site".</summary>
internal sealed class EchoServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    public EchoServer()
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = RunAsync();
    }

    public int Port { get; }

    public void Dispose() => _listener.Stop();

    private async Task RunAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync();
                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            var stream = client.GetStream();
                            await stream.CopyToAsync(stream);
                        }
                        catch (IOException)
                        {
                        }
                    }
                });
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
        }
    }
}

/// <summary>
/// Minimal SOCKS5 or HTTP CONNECT proxy for tests. It records the host it was asked for (to prove
/// the name travelled to the proxy) and always connects to the echo server.
/// </summary>
internal sealed class FakeUpstreamProxy : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly bool _socks;
    private readonly int _echoPort;
    private readonly string? _user;
    private readonly string? _password;

    public FakeUpstreamProxy(bool socks, int echoPort, string? user = null, string? password = null)
    {
        _socks = socks;
        _echoPort = echoPort;
        _user = user;
        _password = password;
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = RunAsync();
    }

    public int Port { get; }

    public List<string> RequestedHosts { get; } = [];

    public void Dispose() => _listener.Stop();

    private async Task RunAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync();
                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            var stream = client.GetStream();
                            if (!(_socks ? await SocksHandshakeAsync(stream) : await HttpHandshakeAsync(stream)))
                            {
                                return;
                            }

                            using var echo = new TcpClient();
                            await echo.ConnectAsync(IPAddress.Loopback, _echoPort);
                            var a = stream.CopyToAsync(echo.GetStream());
                            var b = echo.GetStream().CopyToAsync(stream);
                            await Task.WhenAny(a, b);
                        }
                        catch (Exception ex) when (ex is IOException or SocketException or EndOfStreamException)
                        {
                        }
                    }
                });
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
        }
    }

    private async Task<bool> SocksHandshakeAsync(NetworkStream stream)
    {
        var head = new byte[2];
        await stream.ReadExactlyAsync(head);
        var methods = new byte[head[1]];
        await stream.ReadExactlyAsync(methods);
        if (_user is not null)
        {
            if (!methods.Contains((byte)2))
            {
                await stream.WriteAsync(new byte[] { 5, 0xFF });
                return false;
            }

            await stream.WriteAsync(new byte[] { 5, 2 });
            var ver = new byte[2];
            await stream.ReadExactlyAsync(ver);
            var user = new byte[ver[1]];
            await stream.ReadExactlyAsync(user);
            var plen = new byte[1];
            await stream.ReadExactlyAsync(plen);
            var pass = new byte[plen[0]];
            await stream.ReadExactlyAsync(pass);
            var ok = Encoding.UTF8.GetString(user) == _user && Encoding.UTF8.GetString(pass) == _password;
            await stream.WriteAsync(new byte[] { 1, (byte)(ok ? 0 : 1) });
            if (!ok)
            {
                return false;
            }
        }
        else
        {
            await stream.WriteAsync(new byte[] { 5, 0 });
        }

        var request = new byte[5];
        await stream.ReadExactlyAsync(request);
        if (request[3] != 3)
        {
            await stream.WriteAsync(new byte[] { 5, 8, 0, 1, 0, 0, 0, 0, 0, 0 });
            return false;
        }

        var host = new byte[request[4] + 2];
        await stream.ReadExactlyAsync(host);
        lock (RequestedHosts)
        {
            RequestedHosts.Add(Encoding.ASCII.GetString(host, 0, host.Length - 2));
        }

        await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 });
        return true;
    }

    private async Task<bool> HttpHandshakeAsync(NetworkStream stream)
    {
        var builder = new StringBuilder();
        var one = new byte[1];
        while (!builder.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            await stream.ReadExactlyAsync(one);
            builder.Append((char)one[0]);
        }

        var header = builder.ToString();
        if (_user is not null)
        {
            var expected = "Proxy-Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_user}:{_password}"));
            if (!header.Contains(expected, StringComparison.Ordinal))
            {
                await stream.WriteAsync("HTTP/1.1 407 Proxy Authentication Required\r\n\r\n"u8.ToArray());
                return false;
            }
        }

        var target = header.Split(' ')[1];
        lock (RequestedHosts)
        {
            RequestedHosts.Add(target[..target.LastIndexOf(':')]);
        }

        await stream.WriteAsync("HTTP/1.1 200 OK\r\n\r\n"u8.ToArray());
        return true;
    }
}

internal static class TunnelClient
{
    /// <summary>Asks the relay for a tunnel and returns the status line plus the stream.</summary>
    public static async Task<(string Status, TcpClient Client)> ConnectAsync(int relayPort, string requestLine, CancellationToken token)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, relayPort, token);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(requestLine + "\r\nHost: x\r\n\r\n"), token);
        var builder = new StringBuilder();
        var one = new byte[1];
        while (!builder.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            await stream.ReadExactlyAsync(one, token);
            builder.Append((char)one[0]);
        }

        return (builder.ToString().Split("\r\n")[0], client);
    }

    public static async Task<string> EchoAsync(TcpClient client, string text, CancellationToken token)
    {
        var stream = client.GetStream();
        var bytes = Encoding.ASCII.GetBytes(text);
        await stream.WriteAsync(bytes, token);
        var back = new byte[bytes.Length];
        await stream.ReadExactlyAsync(back, token);
        return Encoding.ASCII.GetString(back);
    }
}
