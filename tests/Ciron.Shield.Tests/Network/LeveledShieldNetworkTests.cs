using System.Net;
using Ciron.Shield.Network;

namespace Ciron.Shield.Tests.Network;

/// <summary>
/// The three network levels (RF-ESC-02, RF-ESC-04, RF-ESC-05, CU-07): the level only changes when
/// configured, a proxy that does not answer blocks, and there is never a step down.
/// </summary>
public class LeveledShieldNetworkTests
{
    private readonly FakeShieldNetwork _tor = new();
    private readonly FakeEngineProxy _engine = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private LeveledShieldNetwork Create()
        => new(_tor, _engine, () => new RelayAndConnectorTests.FixedResolver(IPAddress.Loopback));

    [Fact]
    public async Task Default_IsMaximum_AndDelegatesToTor()
    {
        await using var network = Create();
        _tor.CompleteStart();

        await network.StartAsync(Token);

        Assert.Equal(ShieldLevel.Maximum, network.Settings.Level);
        Assert.Equal(1, _tor.StartCalls);
        Assert.Empty(_engine.Applied); // Tor applies its own proxy.
        Assert.Equal(_tor.DisplayName, network.DisplayName);
    }

    [Fact]
    public async Task Maximum_TorFails_ThrowsAndDoesNotTryAnotherLevel()
    {
        await using var network = Create();
        _tor.FailStart(new ShieldNetworkException("Tor no responde."));

        await Assert.ThrowsAsync<ShieldNetworkException>(() => network.StartAsync(Token));

        Assert.Empty(_engine.Applied);
        Assert.Equal(ShieldLevel.Maximum, network.Settings.Level);
    }

    [Fact]
    public async Task Standard_PointsEngineAtRelayThatTunnelsThroughTheUserProxy()
    {
        using var echo = new EchoServer();
        using var upstream = new FakeUpstreamProxy(socks: true, echo.Port);
        await using var network = Create();
        network.Configure(new ShieldNetworkSettings(ShieldLevel.Standard, new ProxySettings(ProxyKind.Socks5, "127.0.0.1", upstream.Port)));

        await network.StartAsync(Token);

        var (scheme, port) = Assert.Single(_engine.Applied);
        Assert.Equal(EngineProxyScheme.Http, scheme);
        var (status, client) = await TunnelClient.ConnectAsync(port, "CONNECT sitio.example:443 HTTP/1.1", Token);
        using (client)
        {
            Assert.StartsWith("HTTP/1.1 200", status, StringComparison.Ordinal);
            Assert.Equal("eco", await TunnelClient.EchoAsync(client, "eco", Token));
        }

        Assert.Contains("sitio.example", upstream.RequestedHosts);
        Assert.Equal(0, _tor.StartCalls);
    }

    [Fact]
    public async Task Standard_ProxyDoesNotAnswer_ThrowsAndAppliesNothing()
    {
        int deadPort;
        using (var echo = new EchoServer())
        {
            deadPort = echo.Port;
        }

        await using var network = Create();
        network.Configure(new ShieldNetworkSettings(ShieldLevel.Standard, new ProxySettings(ProxyKind.Http, "127.0.0.1", deadPort)));

        await Assert.ThrowsAsync<ShieldNetworkException>(() => network.StartAsync(Token));

        Assert.Empty(_engine.Applied);
    }

    [Fact]
    public async Task Reduced_PointsEngineAtRelay_AndRefusesLocalNetworkTargets()
    {
        using var echo = new EchoServer();
        await using var network = Create();
        network.Configure(new ShieldNetworkSettings(ShieldLevel.Reduced));

        await network.StartAsync(Token);

        var (_, port) = Assert.Single(_engine.Applied);
        var (status, client) = await TunnelClient.ConnectAsync(port, $"CONNECT router.example:{echo.Port} HTTP/1.1", Token);
        client.Dispose();
        Assert.StartsWith("HTTP/1.1 502", status, StringComparison.Ordinal); // Resolves to 127.0.0.1: refused.
    }

    [Fact]
    public async Task EngineCannotBeProxied_ThrowsWithReason()
    {
        _engine.UnavailableReason = "Actualiza WebView.";
        await using var network = Create();
        network.Configure(new ShieldNetworkSettings(ShieldLevel.Reduced));

        var ex = await Assert.ThrowsAsync<ShieldNetworkException>(() => network.StartAsync(Token));

        Assert.Equal("Actualiza WebView.", ex.Message);
    }

    [Fact]
    public async Task SwitchingLevel_StopsThePreviousNetwork()
    {
        await using var network = Create();
        _tor.CompleteStart();
        await network.StartAsync(Token);
        network.Configure(new ShieldNetworkSettings(ShieldLevel.Reduced));

        await network.StartAsync(Token);
        var relayPort = _engine.Applied[^1].Port;
        network.Configure(ShieldNetworkSettings.Default);
        _tor.Reset();
        _tor.CompleteStart();
        await network.StartAsync(Token);

        Assert.Equal(1, _tor.StopCalls);
        Assert.Equal(2, _tor.StartCalls);
        using var client = new System.Net.Sockets.TcpClient();
        await Assert.ThrowsAnyAsync<System.Net.Sockets.SocketException>(() => client.ConnectAsync(IPAddress.Loopback, relayPort, Token).AsTask());
    }

    [Fact]
    public async Task TorFailure_IsReportedOnlyWhileMaximumIsRunning()
    {
        await using var network = Create();
        var failures = new List<string>();
        network.Failed += (_, reason) => failures.Add(reason);
        network.Configure(new ShieldNetworkSettings(ShieldLevel.Reduced));
        await network.StartAsync(Token);

        _tor.FailLater("Arti se detuvo.");
        Assert.Empty(failures);

        network.Configure(ShieldNetworkSettings.Default);
        _tor.CompleteStart();
        await network.StartAsync(Token);
        _tor.FailLater("Arti se detuvo.");
        Assert.Equal(["Arti se detuvo."], failures);
    }

    [Fact]
    public void Configure_StandardWithoutValidProxy_Throws()
    {
        var network = Create();

        Assert.Throws<ArgumentException>(() => network.Configure(new ShieldNetworkSettings(ShieldLevel.Standard)));
        Assert.Throws<ArgumentException>(() => network.Configure(new ShieldNetworkSettings(ShieldLevel.Standard, new ProxySettings(ProxyKind.Http, "", 0))));
        Assert.Equal(ShieldLevel.Maximum, network.Settings.Level);
    }

    [Fact]
    public async Task TestProxyAsync_DeadProxy_FailsWithMessageAndAppliesNothing()
    {
        int deadPort;
        using (var echo = new EchoServer())
        {
            deadPort = echo.Port;
        }

        await using var network = Create();

        var result = await network.TestProxyAsync(new ProxySettings(ProxyKind.Socks5, "127.0.0.1", deadPort), "sitio.example", Token);

        Assert.False(result.Succeeded);
        Assert.Equal(ProxyTestFailure.Unreachable, result.Failure);
        Assert.False(string.IsNullOrEmpty(result.Message));
        Assert.Empty(_engine.Applied);
        Assert.Equal(ShieldLevel.Maximum, network.Settings.Level);
    }

    [Fact]
    public async Task TestProxyAsync_TunnelWithoutRealTls_Fails()
    {
        using var echo = new EchoServer(); // Echoes the TLS hello back: not a valid handshake.
        using var upstream = new FakeUpstreamProxy(socks: false, echo.Port);
        await using var network = Create();

        var result = await network.TestProxyAsync(new ProxySettings(ProxyKind.Http, "127.0.0.1", upstream.Port), "sitio.example", Token);

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task TestProxyAsync_WrongPassword_SaysSo()
    {
        using var echo = new EchoServer();
        using var upstream = new FakeUpstreamProxy(socks: true, echo.Port, "ana", "clave");
        await using var network = Create();

        var result = await network.TestProxyAsync(new ProxySettings(ProxyKind.Socks5, "127.0.0.1", upstream.Port, "ana", "mala"), "sitio.example", Token);

        Assert.False(result.Succeeded);
        Assert.Equal(ProxyTestFailure.Authentication, result.Failure);
    }

    private sealed class FakeEngineProxy : IEngineProxy
    {
        public List<(EngineProxyScheme Scheme, int Port)> Applied { get; } = [];

        public string? UnavailableReason { get; set; }

        public Task ApplyAsync(EngineProxyScheme scheme, int loopbackPort, CancellationToken cancellationToken)
        {
            Applied.Add((scheme, loopbackPort));
            return Task.CompletedTask;
        }
    }
}
