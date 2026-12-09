using Ciron.Engine;
using Ciron.Shield;

namespace Ciron.Core.Tests;

/// <summary>The session never navigates unless the Shield is Active (RF-ESC-01, RF-ESC-03, PV-04/PV-05 unit level).</summary>
public class BrowserSessionTests
{
    [Fact]
    public async Task StartAsync_RegistersProbeAfterShieldScripts()
    {
        var engine = new FakeBrowserEngine();
        var network = new FakeShieldNetwork();
        var shield = new ShieldController(network, engine);
        engine.AddDocumentStartScript("/* shield */");
        var session = new BrowserSession(engine, shield);
        network.CompleteStart();

        await session.StartAsync(new Uri("https://example.org/"), TestContext.Current.CancellationToken);

        Assert.Equal(["/* shield */", DiagnosticScripts.DocumentStartProbe], engine.Scripts);
    }

    [Fact]
    public async Task StartAsync_ShieldBlocked_DoesNotNavigate()
    {
        var engine = new FakeBrowserEngine();
        var network = new FakeShieldNetwork();
        var session = new BrowserSession(engine, new ShieldController(network, engine));
        network.FailStart(new Shield.Network.ShieldNetworkException("sin red"));

        var started = await session.StartAsync(new Uri("https://example.org/"), TestContext.Current.CancellationToken);

        Assert.False(started);
        Assert.Empty(engine.Navigations);
    }

    [Fact]
    public async Task NavigateAsync_BeforeShieldActive_DoesNotNavigate()
    {
        var engine = new FakeBrowserEngine();
        var session = new BrowserSession(engine, new ShieldController(new FakeShieldNetwork(), engine));

        var navigated = await session.NavigateAsync("example.org", TestContext.Current.CancellationToken);

        Assert.False(navigated);
        Assert.Empty(engine.Navigations);
    }

    [Fact]
    public async Task NavigateAsync_ShieldActive_NavigatesToHttpsAddress()
    {
        var engine = new FakeBrowserEngine();
        var network = new FakeShieldNetwork();
        var session = new BrowserSession(engine, new ShieldController(network, engine));
        network.CompleteStart();
        await session.StartAsync(new Uri("https://example.org/"), TestContext.Current.CancellationToken);

        var navigated = await session.NavigateAsync("ejemplo.co", TestContext.Current.CancellationToken);

        Assert.True(navigated);
        Assert.Equal(new Uri("https://ejemplo.co/"), engine.Navigations[^1]);
    }

    [Fact]
    public void ProbeMarker_RaisesProbeReceived_OtherMessagesDoNot()
    {
        var engine = new FakeBrowserEngine();
        var session = new BrowserSession(engine, new ShieldController(new FakeShieldNetwork(), engine));
        var received = 0;
        session.ProbeReceived += (_, _) => received++;

        engine.RaiseConsole("hola");
        engine.RaiseConsole(DiagnosticScripts.ProbeMarker);

        Assert.Equal(1, received);
    }

    [Fact]
    public async Task StartAsync_ClearsPreviousSessionDataBeforeFirstNavigation()
    {
        var engine = new FakeBrowserEngine();
        var network = new FakeShieldNetwork();
        var session = new BrowserSession(engine, new ShieldController(network, engine));
        network.CompleteStart();

        await session.StartAsync(new Uri("https://example.org/"), TestContext.Current.CancellationToken);

        Assert.Equal([0], engine.ClearCalls);
        Assert.Single(engine.Navigations);
    }

    [Fact]
    public async Task StartAsync_EngineWithoutDocumentStart_NeverNavigates()
    {
        var engine = new FakeBrowserEngine { SupportsDocumentStart = false };
        var network = new FakeShieldNetwork();
        var session = new BrowserSession(engine, new ShieldController(network, engine));
        network.FailStart(new Shield.Network.ShieldNetworkException("sin perfil uniforme"));

        var started = await session.StartAsync(new Uri("https://example.org/"), TestContext.Current.CancellationToken);

        Assert.False(started);
        Assert.Empty(engine.Navigations);
        Assert.Equal(ShieldStatus.Blocked, session.Shield.Status);
    }
}
