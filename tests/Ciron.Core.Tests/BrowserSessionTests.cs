using Ciron.Core.Navigation;
using Ciron.Engine;
using Ciron.Shield;
using Ciron.Shield.Identity;
using Ciron.Shield.Network;
using Ciron.Shield.Trackers;

namespace Ciron.Core.Tests;

/// <summary>
/// The session never navigates unless the Shield is Active (RF-ESC-01, RF-ESC-03; PV-04/PV-05 at
/// unit level), wipes old data first (PV-09) and shows its own error pages (RF-NAV-04).
/// </summary>
public class BrowserSessionTests
{
    private static readonly Uri Home = new("https://inicio.example/");

    private readonly FakeEngineFactory _factory = new();
    private readonly FakeShieldNetwork _network = new();
    private readonly FakeNetworkConfigurator _configurator = new();
    private readonly TrackerShield _trackers = new(TrackerList.Parse("rastreador.example"));
    private readonly FakeVisibleIp _visibleIp = new();
    private readonly BrowserSession _session;

    public BrowserSessionTests()
    {
        _session = new BrowserSession(
            _factory,
            new ShieldController(_network),
            new AddressBarInterpreter(new SearchEngine("Prueba", "https://buscar.example/?q=%s")),
            _configurator,
            _trackers,
            _visibleIp);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task StartActiveAsync()
    {
        _network.CompleteStart();
        Assert.True(await _session.StartAsync(Home, Token));
    }

    [Fact]
    public async Task StartAsync_ShieldBlocked_OpensNoTabAndDeletesNothing()
    {
        _network.FailStart(new ShieldNetworkException("sin red"));

        var started = await _session.StartAsync(Home, Token);

        Assert.False(started);
        Assert.Empty(_factory.Created);
        Assert.Empty(_session.Tabs.Tabs);
    }

    [Fact]
    public async Task StartAsync_ShieldActive_WipesOldDataBeforeOpeningFirstTab()
    {
        await StartActiveAsync();

        Assert.Equal([0], _factory.DeleteAllCalls); // Wiped while no engine existed yet.
        Assert.Equal([Home], _factory.Created.Single().Navigations);
    }

    [Fact]
    public async Task OpenTabAsync_BeforeShieldActive_ReturnsNull()
    {
        Assert.Null(await _session.OpenTabAsync(Home, Token));
        Assert.Empty(_factory.Created);
    }

    [Fact]
    public async Task NavigateAsync_Address_LoadsItOverHttpsInActiveTab()
    {
        await StartActiveAsync();

        var kind = await _session.NavigateAsync("http://ejemplo.co", Token);

        Assert.Equal(AddressKind.Url, kind);
        Assert.Equal(new Uri("https://ejemplo.co/"), _factory.Created[0].Navigations[^1]);
    }

    [Fact]
    public async Task NavigateAsync_Words_LoadsSearch()
    {
        await StartActiveAsync();

        var kind = await _session.NavigateAsync("clima cali", Token);

        Assert.Equal(AddressKind.Search, kind);
        Assert.Equal(new Uri("https://buscar.example/?q=clima%20cali"), _factory.Created[0].Navigations[^1]);
    }

    [Fact]
    public async Task NavigateAsync_RefusedScheme_LoadsNothing()
    {
        await StartActiveAsync();

        var kind = await _session.NavigateAsync("javascript:alert(1)", Token);

        Assert.Equal(AddressKind.Invalid, kind);
        Assert.Single(_factory.Created[0].Navigations);
    }

    [Fact]
    public async Task NavigateAsync_AfterTunnelFails_LoadsNothing()
    {
        await StartActiveAsync();
        _network.FailLater("Arti se detuvo.");

        var kind = await _session.NavigateAsync("example.org", Token);

        Assert.Equal(AddressKind.Invalid, kind);
        Assert.Single(_factory.Created[0].Navigations);
        Assert.Null(await _session.OpenTabAsync(Home, Token));
    }

    [Fact]
    public async Task BackForwardStopReload_GoToActiveTabOnly()
    {
        await StartActiveAsync();
        await _session.OpenTabAsync(new Uri("https://dos.example/"), Token);

        await _session.GoBackAsync();
        await _session.GoForwardAsync();
        await _session.StopAsync();
        await _session.ReloadAsync();

        Assert.Empty(_factory.Created[0].Actions);
        Assert.Equal(["back", "forward", "stop", "reload"], _factory.Created[1].Actions);
    }

    [Fact]
    public async Task ReopenClosedTabAsync_OpensLastClosedAddressInNewContainer()
    {
        await StartActiveAsync();
        var second = await _session.OpenTabAsync(new Uri("https://dos.example/"), Token);
        await _session.Tabs.CloseAsync(second!);

        var reopened = await _session.ReopenClosedTabAsync(Token);

        Assert.NotNull(reopened);
        Assert.NotEqual(second!.ContainerId, reopened.ContainerId);
        Assert.Equal([new Uri("https://dos.example/")], _factory.Created[2].Navigations);
    }

    [Fact]
    public async Task HttpPageRequest_IsBlockedAndAskedAgainOverHttps()
    {
        await StartActiveAsync();
        var engine = _factory.Created[0];

        var blocked = engine.FireRequest("http://viejo.example/pagina?x=1");

        Assert.True(blocked);
        Assert.Equal(new Uri("https://viejo.example/pagina?x=1"), engine.Navigations[^1]);
    }

    [Fact]
    public async Task HttpResourceRequest_IsBlockedWithoutNavigating()
    {
        await StartActiveAsync();
        var engine = _factory.Created[0];

        var blocked = engine.FireRequest("http://cdn.example/a.js", isMainFrame: false);

        Assert.True(blocked);
        Assert.Single(engine.Navigations);
    }

    [Fact]
    public async Task HttpsRequest_IsNotBlocked()
    {
        await StartActiveAsync();

        Assert.False(_factory.Created[0].FireRequest("https://seguro.example/"));
    }

    [Theory]
    [InlineData(NavigationFailure.Network)]
    [InlineData(NavigationFailure.Certificate)]
    public async Task FailedNavigation_ShowsCironErrorPage(NavigationFailure failure)
    {
        await StartActiveAsync();
        var engine = _factory.Created[0];

        engine.RaiseNavigationCompleted(new Uri("https://roto.example/secreto?token=1"), success: false, failure);

        Assert.NotNull(engine.LocalPage);
        Assert.Contains("roto.example", engine.LocalPage, StringComparison.Ordinal);
        Assert.DoesNotContain("token=1", engine.LocalPage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShieldBlocks_StopsEveryTabAndShowsReconnectingPageWithReason()
    {
        await StartActiveAsync();
        await _session.OpenTabAsync(new Uri("https://dos.example/"), Token);

        _network.FailLater("Arti se detuvo.");

        Assert.All(_factory.Created, engine =>
        {
            Assert.Equal(["stop", "local-page"], engine.Actions);
            Assert.Contains("Arti se detuvo.", engine.LocalPage, StringComparison.Ordinal);
            Assert.True(engine.FireRequest()); // And nothing leaves any more.
        });
    }

    [Fact]
    public async Task RetryShieldAsync_AfterBlock_ReloadsBlockedTabsWithoutWipingAgain()
    {
        await StartActiveAsync();
        _network.FailLater("Arti se detuvo.");
        _network.Reset();
        _network.CompleteStart();

        var active = await _session.RetryShieldAsync(Token);

        Assert.True(active);
        Assert.Equal("reload", _factory.Created[0].Actions[^1]);
        Assert.Single(_factory.DeleteAllCalls);
        Assert.Single(_factory.Created);
    }

    [Fact]
    public async Task RetryShieldAsync_StillFailing_KeepsTabsBlocked()
    {
        await StartActiveAsync();
        _network.FailLater("Arti se detuvo.");
        _network.Reset();
        _network.FailStart(new ShieldNetworkException("Sin red."));

        var active = await _session.RetryShieldAsync(Token);

        Assert.False(active);
        Assert.DoesNotContain("reload", _factory.Created[0].Actions);
        Assert.Contains("Sin red.", _factory.Created[0].LocalPage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetryShieldAsync_AfterFailedStart_WipesOldDataAndOpensHome()
    {
        _network.FailStart(new ShieldNetworkException("sin red"));
        Assert.False(await _session.StartAsync(Home, Token));
        _network.Reset();
        _network.CompleteStart();

        var active = await _session.RetryShieldAsync(Token);

        Assert.True(active);
        Assert.Equal([0], _factory.DeleteAllCalls);
        Assert.Equal([Home], _factory.Created.Single().Navigations);
    }

    [Fact]
    public async Task FailedNavigation_WhileShieldBlocked_ShowsReconnectingPageNotSiteError()
    {
        await StartActiveAsync();
        var engine = _factory.Created[0];
        _network.FailLater("Arti se detuvo.");

        engine.RaiseNavigationCompleted(new Uri("https://sitio.example/"), success: false, NavigationFailure.Network);

        Assert.Contains("Arti se detuvo.", engine.LocalPage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChangeNetworkAsync_ClosesTabsWipesDataReconnectsAndOpensHome()
    {
        await StartActiveAsync();
        await _session.OpenTabAsync(new Uri("https://dos.example/"), Token);
        _network.Reset();
        _network.CompleteStart();
        var settings = new ShieldNetworkSettings(ShieldLevel.Reduced);

        var active = await _session.ChangeNetworkAsync(settings, Token);

        Assert.True(active);
        Assert.Same(settings, _configurator.Settings);
        Assert.True(_factory.Created[0].Disposed);
        Assert.True(_factory.Created[1].Disposed);
        Assert.Equal(2, _factory.DeleteAllCalls.Count);
        Assert.Equal([Home], _factory.Created[2].Navigations);
        Assert.False(_session.Tabs.CanReopenClosed); // Old addresses do not cross to the new network.
        Assert.Equal(2, _network.StartCalls);
    }

    [Fact]
    public async Task ChangeNetworkAsync_NewNetworkFails_StaysBlockedWithNoTabs()
    {
        await StartActiveAsync();
        _network.Reset();
        _network.FailStart(new ShieldNetworkException("Proxy caído."));

        var active = await _session.ChangeNetworkAsync(new ShieldNetworkSettings(ShieldLevel.Reduced), Token);

        Assert.False(active);
        Assert.Equal(ShieldStatus.Blocked, _session.Shield.Status);
        Assert.Empty(_session.Tabs.Tabs);
        Assert.Null(await _session.OpenTabAsync(Home, Token));
    }

    [Fact]
    public async Task ChangeNetworkAsync_InvalidSettings_ChangesNothing()
    {
        await StartActiveAsync();

        var active = await _session.ChangeNetworkAsync(new ShieldNetworkSettings(ShieldLevel.Standard), Token);

        Assert.False(active);
        Assert.Single(_session.Tabs.Tabs);
        Assert.Equal(ShieldLevel.Maximum, _configurator.Settings.Level);
        Assert.Equal(ShieldStatus.Active, _session.Shield.Status);
    }

    [Fact]
    public async Task TestProxyAsync_UsesTheSearchEngineHostAsTestSite()
    {
        var proxy = new ProxySettings(ProxyKind.Socks5, "proxy.example", 1080);

        var result = await _session.TestProxyAsync(proxy, Token);

        Assert.True(result.Succeeded);
        Assert.Equal((proxy, "buscar.example"), _configurator.Tests.Single());
    }

    [Fact]
    public async Task PermissionRequest_IsDeniedUnlessTheUserGrantedItToThatSite()
    {
        await StartActiveAsync();
        var engine = _factory.Created[0];

        Assert.False(engine.AskPermission("https://mapas.example", SitePermission.Location));

        _session.Permissions.Set(new Uri("https://mapas.example/"), SitePermission.Location, granted: true);

        Assert.True(engine.AskPermission("https://mapas.example", SitePermission.Location));
        Assert.False(engine.AskPermission("https://mapas.example", SitePermission.Location, SitePermission.Camera));
        Assert.False(engine.AskPermission("https://otro.example", SitePermission.Location));
        Assert.False(engine.AskPermission(null, SitePermission.Location));
    }

    [Fact]
    public async Task ShutdownAsync_DestroysEveryContainerAndWipesData_PV09()
    {
        await StartActiveAsync();
        var second = await _session.OpenTabAsync(new Uri("https://dos.example/"), Token);
        await _session.Tabs.CloseAsync(second!);
        await _session.OpenTabAsync(new Uri("https://tres.example/"), Token);

        await _session.ShutdownAsync(Token);

        Assert.All(_factory.Created, engine => Assert.True(engine.Disposed));
        Assert.Empty(_session.Tabs.Tabs);
        Assert.False(_session.Tabs.CanReopenClosed);
        Assert.Equal(2, _factory.DeleteAllCalls.Count); // At start and at close.
    }

    [Fact]
    public async Task NavigateAsync_RemovesTrackingParametersBeforeLoading_PV11()
    {
        await StartActiveAsync();

        await _session.NavigateAsync("https://tienda.example/p?id=5&utm_source=x&fbclid=y", Token);

        Assert.Equal(new Uri("https://tienda.example/p?id=5"), _factory.Created[0].Navigations[^1]);
    }

    [Fact]
    public async Task LinkWithTrackingParameters_IsBlockedAndLoadedClean_PV11()
    {
        await StartActiveAsync();
        var engine = _factory.Created[0];

        var blocked = engine.FireRequest("https://tienda.example/p?id=5&gclid=abc");

        Assert.True(blocked);
        Assert.Equal(new Uri("https://tienda.example/p?id=5"), engine.Navigations[^1]);
        Assert.False(engine.FireRequest("https://tienda.example/p?id=5"));
    }

    [Fact]
    public async Task ResourceWithTrackingParameters_IsLeftAlone()
    {
        await StartActiveAsync();
        var engine = _factory.Created[0];

        Assert.False(engine.FireRequest("https://cdn.example/a.js?utm_source=x", isMainFrame: false));
        Assert.Single(engine.Navigations);
    }

    [Fact]
    public async Task GetShareableUri_HasNoTrackingParameters_PV11()
    {
        await StartActiveAsync();
        _factory.Created[0].CurrentUri = new Uri("https://tienda.example/p?id=5&utm_source=x");

        Assert.Equal(new Uri("https://tienda.example/p?id=5"), _session.GetShareableUri());
    }

    [Fact]
    public void GetShareableUri_WithoutPage_IsNull()
    {
        Assert.Null(_session.GetShareableUri());
    }

    [Fact]
    public async Task TrackersBlockedInActiveTab_CountsOnlyTheActiveTab_AndRaisesEvent()
    {
        await StartActiveAsync();
        var first = _factory.Created[0];
        _trackers.Protect(first); // In the app ShieldedEngineFactory does this for every engine.
        var events = 0;
        _session.TrackerBlocked += (_, _) => events++;

        first.FireRequest("https://px.rastreador.example/p.gif", isMainFrame: false);

        Assert.Equal(1, _session.TrackersBlockedInActiveTab);
        Assert.Equal(1, events);
        await _session.OpenTabAsync(new Uri("https://dos.example/"), Token);
        Assert.Equal(0, _session.TrackersBlockedInActiveTab);
    }

    [Fact]
    public async Task SiteShield_RelaxingOneSite_OnlyAffectsThatSite_RF_ESC_19()
    {
        await StartActiveAsync();
        var engine = _factory.Created[0];
        _trackers.Protect(engine);
        _session.SiteShield.SetRelaxed(new Uri("https://roto.example/pagina"), relaxed: true);

        engine.CurrentUri = new Uri("https://roto.example/");
        Assert.False(engine.FireRequest("https://px.rastreador.example/p.gif", isMainFrame: false));

        engine.CurrentUri = new Uri("https://otro.example/");
        Assert.True(engine.FireRequest("https://px.rastreador.example/p.gif", isMainFrame: false));

        _session.SiteShield.SetRelaxed(new Uri("https://roto.example/"), relaxed: false);
        engine.CurrentUri = new Uri("https://roto.example/");
        Assert.True(engine.FireRequest("https://px.rastreador.example/p.gif", isMainFrame: false));
    }

    [Fact]
    public void SiteShield_NothingIsRelaxedByDefault_AndOnlyHttpsSitesCanBe()
    {
        Assert.False(_session.SiteShield.IsRelaxed("cualquiera.example"));
        Assert.False(_session.SiteShield.SetRelaxed(new Uri("http://inseguro.example/"), relaxed: true));
        Assert.False(_session.SiteShield.SetRelaxed(null, relaxed: true));
        Assert.Empty(_session.SiteShield.Snapshot());
    }

    [Fact]
    public async Task CheckVisibleIpAsync_OnlyAsksWhileTheShieldIsActive()
    {
        Assert.Null(await _session.CheckVisibleIpAsync(Token));
        Assert.Equal(0, _visibleIp.Calls);

        await StartActiveAsync();

        Assert.NotNull(await _session.CheckVisibleIpAsync(Token));
        Assert.Equal(1, _visibleIp.Calls);
    }

    private sealed class FakeVisibleIp : IVisibleIpSource
    {
        public int Calls { get; private set; }

        public Task<VisibleIpInfo?> GetAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult<VisibleIpInfo?>(new VisibleIpInfo(System.Net.IPAddress.Parse("203.0.113.7"), true, null));
        }
    }
    [Fact]
    public async Task NewIdentityAsync_ClosesTabsClearsDataRenewsCircuitsAndReopensHome_RF_ESC_07()
    {
        await StartActiveAsync();
        await _session.OpenTabAsync(new Uri("https://otra.example/"), Token);
        _session.Permissions.Set(new Uri("https://otra.example/"), SitePermission.Camera, granted: true);
        Assert.True(_session.Tabs.Tabs.Count >= 2);
        var startsBefore = _network.StartCalls;
        var deletesBefore = _factory.DeleteAllCalls.Count;
        var raised = false;
        _session.NewIdentity += (_, _) => raised = true;

        Assert.True(await _session.NewIdentityAsync(Token));

        Assert.True(raised);
        Assert.True(_network.StartCalls > startsBefore); // Circuits renewed (network restarted).
        Assert.True(_factory.DeleteAllCalls.Count > deletesBefore); // Containers cleared.
        Assert.Single(_session.Tabs.Tabs); // One fresh home tab.
        Assert.Equal(Home, _session.Tabs.Active!.Uri);
        Assert.False(_session.Permissions.IsGranted(new Uri("https://otra.example/"), SitePermission.Camera)); // Session permissions reset.
    }
}
