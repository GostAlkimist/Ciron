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

    [Fact]
    public async Task StartAsync_AfterBlock_ReconnectsAndBecomesActiveAgain()
    {
        var engine = new FakeBrowserEngine();
        var network = new FakeShieldNetwork();
        var shield = new ShieldController(network, engine);
        network.FailStart(new ShieldNetworkException("Tor no responde."));
        Assert.False(await shield.StartAsync(TestContext.Current.CancellationToken));

        network.Reset();
        network.CompleteStart();
        var active = await shield.StartAsync(TestContext.Current.CancellationToken);

        Assert.True(active);
        Assert.Null(shield.BlockReason);
        Assert.Equal(2, network.StartCalls);
        Assert.False(engine.FireRequest());
    }

    [Fact]
    public async Task StartAsync_WhileConnecting_DoesNotStartTheNetworkTwice()
    {
        var network = new FakeShieldNetwork();
        var shield = new ShieldController(network);
        var first = shield.StartAsync(TestContext.Current.CancellationToken);

        var second = await shield.StartAsync(TestContext.Current.CancellationToken);

        Assert.False(second);
        Assert.Equal(1, network.StartCalls);
        network.CompleteStart();
        Assert.True(await first);
    }

    [Fact]
    public async Task TunnelFailsWhileConnecting_StaysBlockedEvenIfStartThenSucceeds()
    {
        var engine = new FakeBrowserEngine();
        var network = new FakeShieldNetwork();
        var shield = new ShieldController(network, engine);
        var start = shield.StartAsync(TestContext.Current.CancellationToken);

        network.FailLater("Arti se detuvo.");
        network.CompleteStart();

        Assert.False(await start);
        Assert.Equal(ShieldStatus.Blocked, shield.Status);
        Assert.True(engine.FireRequest());
    }

    [Fact]
    public async Task RestartAsync_WhileActive_BlocksRequestsUntilTheNewNetworkIsReady()
    {
        var engine = new FakeBrowserEngine();
        var network = new FakeShieldNetwork();
        var shield = new ShieldController(network, engine);
        network.CompleteStart();
        await shield.StartAsync(TestContext.Current.CancellationToken);
        network.Reset();

        var restart = shield.RestartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(ShieldStatus.Connecting, shield.Status);
        Assert.True(engine.FireRequest());
        network.CompleteStart();
        Assert.True(await restart);
        Assert.False(engine.FireRequest());
    }

    [Fact]
    public async Task RestartAsync_NewNetworkFails_EndsBlockedNotActive()
    {
        var engine = new FakeBrowserEngine();
        var network = new FakeShieldNetwork();
        var shield = new ShieldController(network, engine);
        network.CompleteStart();
        await shield.StartAsync(TestContext.Current.CancellationToken);
        network.Reset();
        network.FailStart(new ShieldNetworkException("Proxy caído."));

        var active = await shield.RestartAsync(TestContext.Current.CancellationToken);

        Assert.False(active);
        Assert.Equal(ShieldStatus.Blocked, shield.Status);
        Assert.Equal("Proxy caído.", shield.BlockReason);
        Assert.True(engine.FireRequest());
    }

    [Fact]
    public async Task States_ObservableReportsEveryStateWithReason()
    {
        var network = new FakeShieldNetwork();
        var shield = new ShieldController(network);
        var seen = new List<ShieldState>();
        using var subscription = shield.States.Subscribe(new Recorder(seen));

        network.CompleteStart();
        await shield.StartAsync(TestContext.Current.CancellationToken);
        network.FailLater("Arti se detuvo.");

        Assert.Equal(
            [
                new ShieldState(ShieldStatus.Inactive),
                new ShieldState(ShieldStatus.Connecting),
                new ShieldState(ShieldStatus.Active),
                new ShieldState(ShieldStatus.Blocked, "Arti se detuvo."),
            ],
            seen);
    }

    private sealed class Recorder(List<ShieldState> seen) : IObserver<ShieldState>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(ShieldState value) => seen.Add(value);
    }
}
