using System.Net;
using System.Net.Sockets;
using Ciron.Shield.Network;

namespace Ciron.Shield.Tests.Network;

/// <summary>
/// Local relay and its routes (RF-ESC-04, RF-ESC-05): names travel to the user's proxy, plain
/// HTTP is refused and a failing route never becomes another route (RF-ESC-03).
/// </summary>
public class RelayAndConnectorTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true, null, null)]
    [InlineData(true, "ana", "clave")]
    [InlineData(false, null, null)]
    [InlineData(false, "ana", "clave")]
    public async Task Relay_ThroughUserProxy_TunnelsAndSendsTheNameToTheProxy(bool socks, string? user, string? password)
    {
        using var echo = new EchoServer();
        using var upstream = new FakeUpstreamProxy(socks, echo.Port, user, password);
        var settings = new ProxySettings(socks ? ProxyKind.Socks5 : ProxyKind.Http, "127.0.0.1", upstream.Port, user, password);
        await using var relay = new LocalRelayProxy(socks ? new Socks5Connector(settings) : new HttpConnectConnector(settings));
        relay.Start();

        var (status, client) = await TunnelClient.ConnectAsync(relay.Port, "CONNECT sitio.example:443 HTTP/1.1", Token);
        using (client)
        {
            Assert.StartsWith("HTTP/1.1 200", status, StringComparison.Ordinal);
            Assert.Equal("hola", await TunnelClient.EchoAsync(client, "hola", Token));
        }

        Assert.Equal(["sitio.example"], upstream.RequestedHosts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Relay_WrongProxyPassword_AnswersBadGateway(bool socks)
    {
        using var echo = new EchoServer();
        using var upstream = new FakeUpstreamProxy(socks, echo.Port, "ana", "clave");
        var settings = new ProxySettings(socks ? ProxyKind.Socks5 : ProxyKind.Http, "127.0.0.1", upstream.Port, "ana", "otra");
        await using var relay = new LocalRelayProxy(socks ? new Socks5Connector(settings) : new HttpConnectConnector(settings));
        relay.Start();

        var (status, client) = await TunnelClient.ConnectAsync(relay.Port, "CONNECT sitio.example:443 HTTP/1.1", Token);
        client.Dispose();

        Assert.StartsWith("HTTP/1.1 502", status, StringComparison.Ordinal);
        Assert.Empty(upstream.RequestedHosts);
    }

    [Fact]
    public async Task Relay_ProxyDown_AnswersBadGatewayAndNeverGoesDirect()
    {
        using var echo = new EchoServer();
        int deadPort;
        using (var probe = new FakeUpstreamProxy(true, echo.Port))
        {
            deadPort = probe.Port;
        }

        await using var relay = new LocalRelayProxy(new Socks5Connector(new ProxySettings(ProxyKind.Socks5, "127.0.0.1", deadPort)));
        relay.Start();

        // The target is a live local server: a direct fallback would answer 200.
        var (status, client) = await TunnelClient.ConnectAsync(relay.Port, $"CONNECT 127.0.0.1:{echo.Port} HTTP/1.1", Token);
        client.Dispose();

        Assert.StartsWith("HTTP/1.1 502", status, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GET http://sitio.example/ HTTP/1.1")]
    [InlineData("POST http://sitio.example/x HTTP/1.1")]
    [InlineData("CONNECT sitio.example HTTP/1.1")]
    [InlineData("CONNECT sitio.example:0 HTTP/1.1")]
    public async Task Relay_AnythingButConnect_IsForbidden(string requestLine)
    {
        await using var relay = new LocalRelayProxy(new ThrowingConnector());
        relay.Start();

        var (status, client) = await TunnelClient.ConnectAsync(relay.Port, requestLine, Token);
        client.Dispose();

        Assert.StartsWith("HTTP/1.1 403", status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Relay_AfterDispose_RefusesConnections()
    {
        var relay = new LocalRelayProxy(new ThrowingConnector());
        relay.Start();
        var port = relay.Port;

        await relay.DisposeAsync();

        using var client = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => client.ConnectAsync(IPAddress.Loopback, port, Token).AsTask());
    }

    [Theory]
    [InlineData("CONNECT example.org:443 HTTP/1.1\r\n\r\n", true, "example.org", 443)]
    [InlineData("CONNECT [2001:db8::1]:8443 HTTP/1.1\r\n\r\n", true, "2001:db8::1", 8443)]
    [InlineData("CONNECT 93.184.216.34:443 HTTP/1.0\r\n\r\n", true, "93.184.216.34", 443)]
    [InlineData("CONNECT example.org:99999 HTTP/1.1\r\n\r\n", false, "", 0)]
    [InlineData("CONNECT bad host:443 HTTP/1.1\r\n\r\n", false, "", 0)]
    [InlineData("GET / HTTP/1.1\r\n\r\n", false, "", 0)]
    public void TryParseConnect_AcceptsOnlyWellFormedTargets(string header, bool ok, string host, int port)
    {
        var parsed = LocalRelayProxy.TryParseConnect(header, out var actualHost, out var actualPort);

        Assert.Equal(ok, parsed);
        if (ok)
        {
            Assert.Equal(host, actualHost);
            Assert.Equal(port, actualPort);
        }
    }

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.16.0.1", false)]
    [InlineData("172.32.0.1", true)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.1.1", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("93.184.216.34", true)]
    [InlineData("::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("::ffff:192.168.0.1", false)]
    [InlineData("2606:4700::1111", true)]
    public void DirectConnector_IsPublic_RefusesLocalNetworkAddresses(string address, bool expected)
    {
        Assert.Equal(expected, DirectDohConnector.IsPublic(IPAddress.Parse(address)));
    }

    [Fact]
    public async Task DirectConnector_NameThatResolvesToLocalNetwork_IsRefused()
    {
        using var echo = new EchoServer();
        var connector = new DirectDohConnector(new FixedResolver(IPAddress.Loopback));

        await Assert.ThrowsAsync<IOException>(() => connector.ConnectAsync("rebind.example", echo.Port, Token));
    }

    [Fact]
    public void ProxySettings_ToString_NeverShowsThePassword()
    {
        var settings = new ProxySettings(ProxyKind.Socks5, "proxy.example", 1080, "ana", "secreto");

        Assert.DoesNotContain("secreto", settings.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("ana", settings.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("proxy.example", 1080, true)]
    [InlineData("10.0.0.2", 3128, true)]
    [InlineData("", 1080, false)]
    [InlineData("proxy example", 1080, false)]
    [InlineData("proxy.example", 0, false)]
    [InlineData("proxy.example", 70000, false)]
    public void ProxySettings_IsValid_ChecksHostAndPort(string host, int port, bool expected)
    {
        Assert.Equal(expected, new ProxySettings(ProxyKind.Http, host, port).IsValid);
    }

    private sealed class ThrowingConnector : IUpstreamConnector
    {
        public Task<Stream> ConnectAsync(string host, int port, CancellationToken cancellationToken)
            => throw new IOException("no route");
    }

    internal sealed class FixedResolver(params IPAddress[] addresses) : IDohResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<IPAddress>>(addresses);
    }
}
