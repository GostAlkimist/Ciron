using Ciron.Shield.Trackers;

namespace Ciron.Shield.Tests.Trackers;

/// <summary>Third-party requests to trackers are blocked and counted (RF-ESC-15, RF-ESC-18, PV-10).</summary>
public class TrackerShieldTests
{
    private static (TrackerShield Shield, FakeBrowserEngine Engine) Create(string page = "https://noticias.example/")
    {
        var shield = new TrackerShield(TrackerShield.LoadBuiltInList());
        var engine = new FakeBrowserEngine { CurrentUri = new Uri(page) };
        shield.Protect(engine);
        return (shield, engine);
    }

    [Fact]
    public void PV10_TenKnownTrackers_AtLeastNineAreBlocked()
    {
        var (shield, engine) = Create();
        string[] trackers =
        [
            "https://www.google-analytics.com/analytics.js",
            "https://www.googletagmanager.com/gtm.js?id=GTM-X",
            "https://stats.g.doubleclick.net/j/collect",
            "https://connect.facebook.net/en_US/fbevents.js",
            "https://static.hotjar.com/c/hotjar-1.js",
            "https://sb.scorecardresearch.com/beacon.js",
            "https://bat.bing.com/bat.js",
            "https://static.criteo.net/js/ld/ld.js",
            "https://cdn.taboola.com/libtrc/loader.js",
            "https://c.amazon-adsystem.com/aax2/apstag.js",
        ];

        var blocked = trackers.Count(url => engine.FireRequest(url, isMainFrame: false));

        Assert.True(blocked >= 9, $"Only {blocked} of 10 blocked");
        Assert.Equal(blocked, shield.BlockedCount(engine));
    }

    [Theory]
    [InlineData("https://noticias.example/estilo.css")]
    [InlineData("https://cdn.jsdelivr.net/npm/x.js")]
    [InlineData("https://upload.wikimedia.org/a.png")]
    public void OrdinaryRequests_AreNotBlocked(string url)
    {
        var (shield, engine) = Create();

        Assert.False(engine.FireRequest(url, isMainFrame: false));
        Assert.Equal(0, shield.BlockedCount(engine));
    }

    [Fact]
    public void ThePageTheUserAskedFor_IsNeverBlocked()
    {
        var (_, engine) = Create();

        Assert.False(engine.FireRequest("https://www.hotjar.com/", isMainFrame: true));
    }

    [Fact]
    public void FirstPartyRequests_OfAListedSite_AreNotBlocked()
    {
        var (_, engine) = Create("https://www.hotjar.com/pricing");

        Assert.False(engine.FireRequest("https://static.hotjar.com/app.js", isMainFrame: false));
        Assert.True(engine.FireRequest("https://www.google-analytics.com/analytics.js", isMainFrame: false));
    }

    [Fact]
    public void Count_RestartsWithEachPage_AndIsPerTab()
    {
        var (shield, engine) = Create();
        var other = new FakeBrowserEngine { CurrentUri = new Uri("https://otra.example/") };
        shield.Protect(other);
        engine.FireRequest("https://www.google-analytics.com/a.js", isMainFrame: false);
        engine.FireRequest("https://bat.bing.com/bat.js", isMainFrame: false);

        Assert.Equal(2, shield.BlockedCount(engine));
        Assert.Equal(0, shield.BlockedCount(other));

        engine.FireRequest("https://siguiente.example/", isMainFrame: true);

        Assert.Equal(0, shield.BlockedCount(engine));
    }

    [Fact]
    public void Disabled_BlocksNothing()
    {
        var (shield, engine) = Create();
        shield.Enabled = false;

        Assert.False(engine.FireRequest("https://www.google-analytics.com/a.js", isMainFrame: false));
    }

    [Fact]
    public void ReplacingTheList_TakesEffectAtOnce()
    {
        var (shield, engine) = Create();

        shield.List = shield.List.Union(TrackerList.Parse("nuevo-rastreador.example"));

        Assert.True(engine.FireRequest("https://px.nuevo-rastreador.example/p.gif", isMainFrame: false));
    }

    [Fact]
    public void SiteWithReducedProtection_LoadsItsTrackers_OtherSitesDoNot()
    {
        var (shield, engine) = Create("https://roto.example/");
        var other = new FakeBrowserEngine { CurrentUri = new Uri("https://noticias.example/") };
        shield.Protect(other);
        shield.IsSiteRelaxed = host => host == "roto.example";

        Assert.False(engine.FireRequest("https://www.google-analytics.com/a.js", isMainFrame: false));
        Assert.True(other.FireRequest("https://www.google-analytics.com/a.js", isMainFrame: false));
    }
}
