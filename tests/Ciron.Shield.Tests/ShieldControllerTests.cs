using Ciron.Shield.Network;

namespace Ciron.Shield.Tests;

/// <summary>
/// Fail-closed behaviour of the Shield at unit level: PV-04 (nothing before Active) and
/// PV-05 (tunnel failure blocks navigation). RF-ESC-01, RF-ESC-03, RNF-FIA-03.
/// </summary>
public class ShieldControllerTests
{
    [Fact]
    public void Request_BeforeStart_IsBlocked()
    {
        var engine = new FakeBrowserEngine();
        var shield = new ShieldController(new FakeShieldNetwork(), engine);

        Assert.Equal(ShieldStatus.Inactive, shield.Status);
        Assert.True(engine.FireRequest());
    }

    [Fact]
    public async Task Request_WhileConnecting_IsBlocked()
    {
        var engine = new FakeBrowserEngine();
        var network = new FakeShieldNetwork();
        var shield = new ShieldController(network, engine);

        var start = shield.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(ShieldStatus.Connecting, shield.Status);
        Assert.True(engine.FireRequest());

        network.CompleteStart();
        Assert.True(await start);
    }

    [Fact]
    public async Task StartAsync_NetworkReady_BecomesActiveAndLetsRequestsThrough()
    {
        var engine = new FakeBrowserEngine();
        var network = new FakeShieldNetwork();
        var shield = new ShieldController(network, engine);

        network.CompleteStart();
        var active = await shield.StartAsync(TestContext.Current.CancellationToken);

        Assert.True(active);
        Assert.Equal(ShieldStatus.Active, shield.Status);
        Assert.NotNull(shield.TimeToActive);
        Assert.False(engine.FireRequest());
    }

    [Fact]
    public async Task StartAsync_NetworkFails_BecomesBlockedWithReason()
    {
        var engine = new FakeBrowserEngine();
        var network = new FakeShieldNetwork();
        var shield = new ShieldController(network, engine);

        network.FailStart(new ShieldNetworkException("Tor no responde."));
        var active = await shield.StartAsync(TestContext.Current.CancellationToken);

        Assert.False(active);
        Assert.Equal(ShieldStatus.Blocked, shield.Status);
        Assert.Equal("Tor no responde.", shield.BlockReason);
        Assert.True(engine.FireRequest());
    }

    [Fact]
    public async Task StartAsync_UnexpectedError_BecomesBlockedWithoutDetails()
    {
        var engine = new FakeBrowserEngine();
        var network = new FakeShieldNetwork();
        var shield = new ShieldController(network, engine);

        network.FailStart(new InvalidOperationException("127.0.0.1:9150 refused"));
        await shield.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(ShieldStatus.Blocked, shield.Status);
        Assert.DoesNotContain("127.0.0.1", shield.BlockReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TunnelFailsAfterActive_BecomesBlockedAndBlocksRequests()
    {
        var engine = new FakeBrowserEngine();
        var network = new FakeShieldNetwork();
        var shield = new ShieldController(network, engine);
        network.CompleteStart();
        await shield.StartAsync(TestContext.Current.CancellationToken);

        network.FailLater("Arti se detuvo.");

        Assert.Equal(ShieldStatus.Blocked, shield.Status);
        Assert.Equal("Arti se detuvo.", shield.BlockReason);
        Assert.True(engine.FireRequest());
    }

    [Fact]
    public async Task TunnelFailsWhileConnecting_NeverBecomesActive()
    {
        var engine = new FakeBrowserEngine();
        var network = new FakeShieldNetwork();
        var shield = new ShieldController(network, engine);

        var start = shield.StartAsync(TestContext.Current.CancellationToken);
        network.FailLater("Arti se detuvo.");
        network.CompleteStart();

        Assert.False(await start);
        Assert.Equal(ShieldStatus.Blocked, shield.Status);
    }
}
