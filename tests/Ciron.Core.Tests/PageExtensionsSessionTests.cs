using Ciron.Core.Extensions;
using Ciron.Core.Navigation;
using Ciron.Core.Tabs;
using Ciron.Shield;

namespace Ciron.Core.Tests;

/// <summary>How the session gives extensions their place: after the Shield, never above it (RF-EXT-05, RF-EXT-07, CLAUDE.md rules 5 and 6).</summary>
public class PageExtensionsSessionTests
{
    private sealed class FakeExtensions : IPageExtensions
    {
        public List<string> Scripts { get; set; } = ["runtime", "cleanup"];

        public List<(Guid Tab, string? Body, string? Origin, bool Main)> Messages { get; } = [];

        public List<Uri> Checked { get; } = [];

        public List<Guid> UserNavigations { get; } = [];

        public List<Guid> Closed { get; } = [];

        public Func<Uri, bool, PageRequestVerdict> Verdict { get; set; } = (_, _) => PageRequestVerdict.Allow;

        public event EventHandler? Changed;

        public string BridgeName => "__puente";

        public IReadOnlyList<string> DocumentStartScripts(Guid tabId) => [.. Scripts, "tab:" + tabId];

        public List<string> Altering { get; set; } = [];

        public IReadOnlyList<string> PageAlteringExtensions(Guid tabId) => Altering;

        public Task<string?> OnMessageAsync(Guid tabId, string? body, string? sourceOrigin, bool isMainFrame)
        {
            Messages.Add((tabId, body, sourceOrigin, isMainFrame));
            return Task.FromResult<string?>("respuesta");
        }

        public PageRequestVerdict CheckRequest(Guid tabId, Uri request, bool isMainFrame, Uri? page)
        {
            Checked.Add(request);
            return Verdict(request, isMainFrame);
        }

        public void OnUserNavigation(Guid tabId) => UserNavigations.Add(tabId);

        public void OnTabClosed(Guid tabId) => Closed.Add(tabId);

        public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
    }

    private readonly FakeEngineFactory _factory = new();
    private readonly FakeShieldNetwork _network = new();
    private readonly FakeExtensions _extensions = new();
    private readonly BrowserSession _session;

    public PageExtensionsSessionTests()
    {
        _session = new BrowserSession(_factory, new ShieldController(_network), new AddressBarInterpreter(SearchEngine.ProvisionalDefault));
        _session.AttachPageExtensions(_extensions);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task StartAsync()
    {
        _network.CompleteStart();
        Assert.True(await _session.StartAsync(new Uri("https://inicio.example/"), Token));
    }

    [Fact]
    public async Task Every_tab_gets_the_extension_scripts_and_the_message_object_and_updates_reach_all_tabs()
    {
        await StartAsync();
        await _session.OpenTabAsync(new Uri("https://dos.example/"), Token);

        Assert.Equal(2, _factory.Created.Count);
        foreach (var (engine, tab) in _factory.Created.Zip(_session.Tabs.Tabs))
        {
            Assert.Equal(["runtime", "cleanup", "tab:" + tab.Id], engine.ExtensionScripts);
            Assert.Equal("__puente", engine.MessageObjectName);
            Assert.DoesNotContain("runtime", engine.Scripts); // Not mixed with the Shield's own scripts.
        }

        _extensions.Scripts = ["runtime", "extensión nueva", "cleanup"];
        _extensions.RaiseChanged();
        Assert.All(_factory.Created, e => Assert.Contains("extensión nueva", e.ExtensionScripts));

        var second = _session.Tabs.Tabs[1];
        Assert.Equal("respuesta", await _factory.Created[1].PostFromPage("hola", "https://dos.example"));
        Assert.Equal((second.Id, "hola", "https://dos.example", true), Assert.Single(_extensions.Messages));
    }

    [Fact]
    public async Task Extension_rules_can_block_and_redirect_pages()
    {
        await StartAsync();
        var engine = _factory.Created[0];
        _extensions.Verdict = (uri, main) => uri.Host switch
        {
            "bloqueado.example" => new PageRequestVerdict(Block: true),
            "viejo.example" => new PageRequestVerdict(Block: true, new Uri("https://nuevo.example/?utm_source=x")),
            _ => PageRequestVerdict.Allow,
        };

        Assert.False(engine.FireRequest("https://libre.example/a.js", isMainFrame: false));
        Assert.True(engine.FireRequest("https://bloqueado.example/a.js", isMainFrame: false));
        var before = engine.Navigations.Count;
        Assert.True(engine.FireRequest("https://viejo.example/"));
        Assert.Equal(new Uri("https://nuevo.example/"), engine.Navigations[^1]); // Cleaned like any other address (RF-ESC-16).
        Assert.Equal(before + 1, engine.Navigations.Count);
        Assert.True(engine.FireRequest("https://viejo.example/imagen.png", isMainFrame: false)); // A resource is only blocked.
        Assert.Equal(before + 1, engine.Navigations.Count);
    }

    [Fact]
    public async Task Extensions_are_never_asked_about_what_the_Shield_or_https_only_already_stopped()
    {
        await StartAsync();
        var engine = _factory.Created[0];
        _extensions.Verdict = (_, _) => PageRequestVerdict.Allow; // An extension saying "allow" changes nothing.

        Assert.True(engine.FireRequest("http://claro.example/a.js", isMainFrame: false)); // RF-NAV-03
        Assert.DoesNotContain(_extensions.Checked, u => u.Host == "claro.example");

        _network.FailLater("sin red");
        Assert.NotEqual(ShieldStatus.Active, _session.Shield.Status);
        _extensions.Checked.Clear();
        Assert.True(engine.FireRequest("https://libre.example/a.js", isMainFrame: false)); // RF-ESC-01: fail closed.
        Assert.Empty(_extensions.Checked);
    }

    [Fact]
    public async Task Local_page_tabs_user_navigation_and_closed_tabs_are_reported()
    {
        await StartAsync();
        _extensions.UserNavigations.Clear();
        BrowserTab? seen = null;
        var tab = await _session.OpenLocalPageTabAsync(t => { seen = t; _extensions.Scripts = ["runtime", "popup", "cleanup"]; return "<p>panel</p>"; }, Token);

        Assert.NotNull(tab);
        Assert.Same(tab, seen);
        var engine = _factory.Created[^1];
        Assert.Contains("popup", engine.ExtensionScripts); // Scripts decided after the page knew its tab.
        Assert.Equal("<p>panel</p>", engine.LocalPage);
        Assert.Empty(engine.Navigations);
        Assert.Empty(_extensions.UserNavigations);

        await _session.NavigateAsync("https://destino.example/", Token);
        Assert.Equal([tab.Id], _extensions.UserNavigations);

        await _session.Tabs.CloseAsync(tab);
        Assert.Equal([tab.Id], _extensions.Closed);

        Assert.Null(await _session.OpenLocalPageTabAsync(_ => null, Token));
        Assert.Single(_session.Tabs.Tabs);
    }

    [Fact]
    public async Task Selected_text_is_read_from_the_active_page()
    {
        await StartAsync();
        _factory.Created[0].ScriptResult = "\"texto elegido\"";
        Assert.Equal("texto elegido", await _session.GetSelectedTextAsync(Token));
        _factory.Created[0].ScriptResult = "\"\"";
        Assert.Null(await _session.GetSelectedTextAsync(Token));
        _factory.Created[0].ScriptResult = null;
        Assert.Null(await _session.GetSelectedTextAsync(Token));
    }
}
