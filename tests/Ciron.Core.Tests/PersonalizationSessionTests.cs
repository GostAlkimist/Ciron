using Ciron.Core.Navigation;
using Ciron.Shield;

namespace Ciron.Core.Tests;

/// <summary>RF-PER-02, RF-PER-03, RF-PER-05, RF-PER-06 and RF-NAV-07 at session level.</summary>
public class PersonalizationSessionTests
{
    private readonly FakeEngineFactory _factory = new();
    private readonly FakeShieldNetwork _network = new();
    private readonly BrowserSession _session;

    public PersonalizationSessionTests()
    {
        _session = new BrowserSession(
            _factory,
            new ShieldController(_network),
            new AddressBarInterpreter(new SearchEngine("Prueba", "https://buscar.example/?q=%s")));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task StartAsync(Func<HomePage?>? home = null)
    {
        _network.CompleteStart();
        Assert.True(await _session.StartAsync(home ?? (() => HomePage.Local(StartPage.BuildBlank())), Token));
    }

    [Fact]
    public async Task Local_home_page_is_shown_without_any_navigation()
    {
        await StartAsync(() => HomePage.Local(StartPage.BuildQuickLinks([("Wiki", "https://es.wikipedia.org/")])));

        var engine = Assert.Single(_factory.Created);
        Assert.Empty(engine.Navigations);
        Assert.Contains("https://es.wikipedia.org/", engine.LocalPage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Home_is_decided_each_time_a_home_tab_opens()
    {
        var home = HomePage.Local(StartPage.BuildBlank());
        await StartAsync(() => home);

        home = HomePage.At(new Uri("https://inicio.example/"));
        await _session.OpenHomeTabAsync(Token);

        Assert.Equal(new Uri("https://inicio.example/"), _factory.Created[^1].Navigations[^1]);
    }

    [Fact]
    public async Task Search_engine_change_applies_to_the_next_search()
    {
        await StartAsync();

        _session.SetSearchEngine(new SearchEngine("Otro", "https://otro.example/s?q=%s"));
        await _session.NavigateAsync("gatos naranjas", Token);

        Assert.Equal("otro.example", _factory.Created[^1].Navigations[^1].Host);
    }

    [Fact]
    public async Task Data_saver_blocks_fonts_media_and_heavy_images_but_never_pages()
    {
        await StartAsync();
        var engine = _factory.Created[^1];

        Assert.False(engine.FireRequest("https://sitio.example/fuente.woff2", isMainFrame: false));

        _session.DataSaver = true;

        Assert.True(engine.FireRequest("https://sitio.example/fuente.woff2", isMainFrame: false));
        Assert.True(engine.FireRequest("https://sitio.example/v/intro.mp4?x=1", isMainFrame: false));
        Assert.True(engine.FireRequest("https://sitio.example/anim.GIF", isMainFrame: false));
        Assert.False(engine.FireRequest("https://sitio.example/foto.jpg", isMainFrame: false));
        Assert.False(engine.FireRequest("https://sitio.example/app.js", isMainFrame: false));
        Assert.False(engine.FireRequest("https://sitio.example/descarga.mp4", isMainFrame: true));
        Assert.Equal(3, _session.DataSaverBlockedCount);
    }

    [Fact]
    public void PV_RF_PER_05_test_page_downloads_at_least_40_percent_less()
    {
        // The resources of tests/leak-pages/ahorro.html with their sizes in bytes.
        (string Url, int Bytes)[] page =
        [
            ("https://sitio.example/ahorro.html", 6_000),
            ("https://sitio.example/estilo.css", 14_000),
            ("https://sitio.example/app.js", 60_000),
            ("https://sitio.example/foto1.jpg", 120_000),
            ("https://sitio.example/foto2.webp", 90_000),
            ("https://sitio.example/fuentes/titulo.woff2", 45_000),
            ("https://sitio.example/fuentes/texto.woff2", 48_000),
            ("https://sitio.example/animacion.gif", 380_000),
            ("https://sitio.example/video/portada.mp4", 900_000),
        ];

        var total = page.Sum(r => r.Bytes);
        var saved = page.Skip(1).Where(r => DataSaverFilter.ShouldBlock(new Uri(r.Url), isMainFrame: false)).Sum(r => r.Bytes);

        Assert.True(saved >= total * 0.4, $"saved {saved} of {total}");
    }

    [Fact]
    public async Task Page_darkening_reaches_open_and_new_tabs()
    {
        await StartAsync();

        _session.PageDarkening = true;
        await _session.OpenHomeTabAsync(Token);

        Assert.All(_factory.Created, e => Assert.True(e.PageDarkening));

        _session.PageDarkening = false;
        Assert.All(_factory.Created, e => Assert.False(e.PageDarkening));
    }

    [Fact]
    public async Task Reader_mode_shows_only_text_from_the_page()
    {
        await StartAsync(() => HomePage.At(new Uri("https://diario.example/nota")));
        var engine = _factory.Created[^1];
        var paragraph = new string('a', 200);
        engine.ScriptResult = $$"""
            {"title":"Titular <script>alert(1)</script>","blocks":[
              {"t":"p","x":"{{paragraph}}"},
              {"t":"h","x":"Sección"},
              {"t":"p","x":"<img src=x onerror=alert(1)> {{paragraph}}"},
              {"t":"li","x":"uno"},{"t":"li","x":"dos"}]}
            """;

        Assert.True(await _session.ShowReaderAsync(Token));

        Assert.Equal(ReaderPage.ExtractionScript, Assert.Single(engine.EvaluatedScripts));
        Assert.DoesNotContain("<script>", engine.LocalPage, StringComparison.Ordinal);
        Assert.DoesNotContain("<img", engine.LocalPage, StringComparison.Ordinal);
        Assert.Contains("&lt;img src=x", engine.LocalPage, StringComparison.Ordinal);
        Assert.Contains("<h2>Secci", engine.LocalPage, StringComparison.Ordinal);
        Assert.Contains("<ul><li>uno</li>", engine.LocalPage, StringComparison.Ordinal);
        Assert.Contains("default-src 'none'", engine.LocalPage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("not json")]
    [InlineData("{\"title\":\"x\",\"blocks\":[{\"t\":\"p\",\"x\":\"corto\"}]}")]
    [InlineData("{\"title\":\"x\",\"blocks\":\"nope\"}")]
    public async Task Reader_mode_refuses_pages_without_an_article(string? result)
    {
        await StartAsync(() => HomePage.At(new Uri("https://diario.example/")));
        var engine = _factory.Created[^1];
        engine.ScriptResult = result;

        Assert.False(await _session.ShowReaderAsync(Token));
        Assert.Null(engine.LocalPage);
    }

    [Fact]
    public void Reader_accepts_a_result_wrapped_in_a_json_string()
    {
        var inner = "{\"title\":\"T\",\"blocks\":[{\"t\":\"p\",\"x\":\"" + new string('b', 300) + "\"}]}";
        var wrapped = System.Text.Json.JsonSerializer.Serialize(inner);

        Assert.NotNull(ReaderPage.Build(wrapped, new Uri("https://diario.example/")));
    }

    [Fact]
    public void Start_page_leaves_out_links_that_are_not_https_and_encodes_titles()
    {
        var html = StartPage.BuildQuickLinks([("<b>X</b>", "https://a.example/"), ("Malo", "javascript:alert(1)"), ("Viejo", "http://b.example/")]);

        Assert.Contains("&lt;b&gt;X&lt;/b&gt;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("javascript:", html, StringComparison.Ordinal);
        Assert.DoesNotContain("http://b.example", html, StringComparison.Ordinal);
    }
}
