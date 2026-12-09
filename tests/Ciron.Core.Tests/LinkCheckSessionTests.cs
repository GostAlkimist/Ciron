using Ciron.Core.Navigation;
using Ciron.Shield;
using Ciron.Shield.Qr;

namespace Ciron.Core.Tests;

/// <summary>
/// The verdict comes before any request (RF-QR-03) and the analysis asks nothing of the network
/// or the engine (RF-QR-04, PV-12 "cero peticiones").
/// </summary>
public class LinkCheckSessionTests
{
    private readonly FakeEngineFactory _factory = new();
    private readonly FakeShieldNetwork _network = new();
    private readonly BrowserSession _session;

    public LinkCheckSessionTests()
    {
        _session = new BrowserSession(
            _factory,
            new ShieldController(_network),
            new AddressBarInterpreter(new SearchEngine("Prueba", "https://buscar.example/?q=%s")));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Analysis_makes_no_request_and_creates_no_engine()
    {
        var verdict = _session.AnalyzeLink("https://tienda.example/?utm_source=qr");

        Assert.Equal(LinkVerdictLevel.Safe, verdict.Level);
        Assert.Empty(_factory.Created);
        Assert.Equal(0, _network.StartCalls);
    }

    [Fact]
    public async Task Analysis_with_the_shield_active_requests_nothing()
    {
        _network.CompleteStart();
        await _session.StartAsync(new Uri("https://inicio.example/"), Token);
        var before = _factory.Created.Sum(e => e.Actions.Count + e.Navigations.Count);

        _session.AnalyzeLink("https://bit.ly/abc");
        _session.AnalyzeLink("https://paypa1.example/");

        Assert.Equal(before, _factory.Created.Sum(e => e.Actions.Count + e.Navigations.Count));
    }

    [Fact]
    public async Task Dangerous_link_is_never_opened()
    {
        _network.CompleteStart();
        await _session.StartAsync(new Uri("https://inicio.example/"), Token);
        var tabs = _session.Tabs.Tabs.Count;

        var opened = await _session.OpenLinkAsync(_session.AnalyzeLink("https://paypa1.example/"), Token);

        Assert.False(opened);
        Assert.Equal(tabs, _session.Tabs.Tabs.Count);
    }

    [Fact]
    public async Task Accepted_link_opens_the_clean_address_in_a_new_tab()
    {
        _network.CompleteStart();
        await _session.StartAsync(new Uri("https://inicio.example/"), Token);

        var opened = await _session.OpenLinkAsync(_session.AnalyzeLink("http://tienda.example/p?id=1&fbclid=x"), Token);

        Assert.True(opened);
        Assert.Equal(new Uri("https://tienda.example/p?id=1"), _factory.Created[^1].Navigations[^1]);
    }

    [Fact]
    public async Task Link_is_not_opened_while_the_shield_is_not_active()
    {
        var opened = await _session.OpenLinkAsync(_session.AnalyzeLink("https://example.org/"), Token);

        Assert.False(opened);
        Assert.Empty(_factory.Created);
    }
}
