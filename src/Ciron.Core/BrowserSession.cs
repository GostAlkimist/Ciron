using Ciron.Core.Downloads;
using Ciron.Core.Extensions;
using Ciron.Core.History;
using Ciron.Core.Navigation;
using Ciron.Core.Sites;
using Ciron.Core.Tabs;
using Ciron.Engine;
using Ciron.Shield;
using Ciron.Shield.Identity;
using Ciron.Shield.Network;
using Ciron.Shield.Qr;
using Ciron.Shield.Trackers;

namespace Ciron.Core;

/// <summary>
/// The browsing session: tabs over <see cref="IBrowserEngine"/>, gated by the Shield. It never
/// starts a navigation unless the Shield is Active (RF-ESC-01, RF-ESC-03) and it shows Ciron's own
/// error pages (RF-NAV-04). Call it from the UI thread.
/// </summary>
public sealed class BrowserSession
{
    private readonly IBrowserEngineFactory _factory;
    private readonly AddressBarInterpreter _interpreter;
    private Func<HomePage?>? _homeProvider;
    private bool _pageDarkening;
    private int _dataSaverBlocked;
    private IPageExtensions? _pageExtensions;
    private readonly HashSet<Guid> _extensionTabs = [];
    private bool _oldDataDeleted;

    private readonly IShieldNetworkConfigurator? _network;
    private readonly TrackerShield? _trackers;
    private readonly IVisibleIpSource? _visibleIp;

    public BrowserSession(
        IBrowserEngineFactory factory,
        ShieldController shield,
        AddressBarInterpreter interpreter,
        IShieldNetworkConfigurator? network = null,
        TrackerShield? trackers = null,
        IVisibleIpSource? visibleIp = null)
    {
        _network = network;
        _trackers = trackers;
        _visibleIp = visibleIp;
        if (trackers is not null)
        {
            trackers.IsSiteRelaxed = SiteShield.IsRelaxed;
            trackers.Blocked += (_, _) => TrackerBlocked?.Invoke(this, EventArgs.Empty);
        }

        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(shield);
        ArgumentNullException.ThrowIfNull(interpreter);

        _factory = factory;
        _interpreter = interpreter;
        Shield = shield;
        Tabs = new TabService(factory);
        Shield.StatusChanged += (_, _) => OnShieldStatusChanged();
    }

    public ShieldController Shield { get; }

    /// <summary>Local link and QR analyzer (RF-QR-02). It never touches the network (RF-QR-04).</summary>
    public LinkAnalyzer Links { get; set; } = new(LinkAnalyzer.LoadBuiltInMaliciousList());

    /// <summary>Verdict for a link or QR content, before anything is requested (RF-QR-03).</summary>
    public LinkVerdict AnalyzeLink(string? content) => LinkDetector?.Invoke(content) ?? Links.Analyze(content);

    /// <summary>
    /// The detector that gives the verdict when it runs as an extension that is part of Ciron
    /// (RF-QR-06). Null: <see cref="Links"/> answers directly. It works on the device only.
    /// </summary>
    public Func<string?, LinkVerdict>? LinkDetector { get; set; }

    /// <summary>
    /// Opens an analyzed link in a new tab, once the user decided to (RF-QR-03). Only the clean
    /// address is used; a dangerous verdict is never opened.
    /// </summary>
    public async Task<bool> OpenLinkAsync(LinkVerdict verdict, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(verdict);
        if (!verdict.CanOpen || verdict.CleanUri is null)
        {
            return false;
        }

        return await OpenTabAsync(verdict.CleanUri, cancellationToken) is not null;
    }

    public TabService Tabs { get; }

    /// <summary>Per-site Shield choice (RF-ESC-19): sites where the user reduced protection.</summary>
    public SiteShieldStore SiteShield { get; } = new();

    /// <summary>
    /// Names of the extensions changing the active tab's page now (RF-ESC-20). When not empty, the
    /// uniform fingerprint is no longer guaranteed on that page and the Shield panel says so.
    /// </summary>
    public IReadOnlyList<string> ActiveTabPageAlteringExtensions
        => _pageExtensions is { } ext && Tabs.Active is { } tab ? ext.PageAlteringExtensions(tab.Id) : [];

    /// <summary>Trackers blocked in the page of the active tab (RF-ESC-18).</summary>
    public int TrackersBlockedInActiveTab
        => _trackers is not null && Tabs.Active is { } tab ? _trackers.BlockedCount(tab.Engine) : 0;

    /// <summary>Raised (on an engine thread) when a tracker was blocked in some tab.</summary>
    public event EventHandler? TrackerBlocked;

    /// <summary>
    /// Asks which address sites see, through the tunnel in use (RF-ESC-18). Only on the user's
    /// request. Null when unknown or while the Shield is not Active.
    /// </summary>
    public Task<VisibleIpInfo?> CheckVisibleIpAsync(CancellationToken cancellationToken = default)
        => _visibleIp is not null && Shield.Status == ShieldStatus.Active
            ? _visibleIp.GetAsync(cancellationToken)
            : Task.FromResult<VisibleIpInfo?>(null);

    /// <summary>Per-site permissions; empty means everything is denied (RF-ESC-14).</summary>
    public SitePermissionStore Permissions { get; } = new();

    /// <summary>Raised when a main-frame navigation of any tab finishes.</summary>
    public event EventHandler<NavigationCompletedEventArgs>? NavigationCompleted;

    /// <summary>
    /// Connects the Shield and, only if it is Active, deletes what earlier sessions left and opens
    /// the first tab at <paramref name="home"/>. Returns false when the Shield is not Active.
    /// </summary>
    public Task<bool> StartAsync(Uri home, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(home);
        return StartAsync(() => HomePage.At(home), cancellationToken);
    }

    /// <summary>
    /// Same, with the home decided each time a home tab opens (RF-PER-03): an address or a page
    /// generated by Ciron, according to the user's preferences at that moment.
    /// </summary>
    public Task<bool> StartAsync(Func<HomePage?> home, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(home);
        _homeProvider = home;
        return ConnectAsync(cancellationToken);
    }

    /// <summary>Browsing history, when the platform has an encrypted store (RF-FAV-02). Off by default.</summary>
    public HistoryStore? History { get; set; }

    /// <summary>Handles files the page asks to download (RF-NAV-08); null when downloads are not set up.</summary>
    public DownloadManager? Downloads { get; set; }

    /// <summary>Raised after the network level or proxy changed and the Shield is Active with it.</summary>
    public event EventHandler? NetworkChanged;

    /// <summary>
    /// Raised when the active tab scrolls vertically, with the new offset in pixels (0 at the top).
    /// The UI uses it to hide the toolbar while reading and show it on scroll up (RNF-USA-02).
    /// </summary>
    public event EventHandler<int>? PageScrolled;

    /// <summary>Raised by <see cref="EraseEverythingAsync"/> so every store goes back to a fresh install.</summary>
    public event EventHandler? Erasing;

    /// <summary>
    /// Applies the network settings kept from the previous run, before the Shield starts. Ignored
    /// once the Shield is connecting or active (use <see cref="ChangeNetworkAsync"/> then).
    /// </summary>
    public bool RestoreNetwork(ShieldNetworkSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (_network is null || !settings.IsValid || Shield.Status != ShieldStatus.Inactive)
        {
            return false;
        }

        _network.Configure(settings);
        return true;
    }

    /// <summary>
    /// "Borrar todo" (RF-FAV-03): closes every tab, deletes every container, forgets per-site
    /// settings and tells every store to erase itself (<see cref="Erasing"/>: favorites, history,
    /// preferences, extensions). The network goes back to level Máximo. Ciron is left as freshly
    /// installed, with one home tab if the Shield is Active.
    /// </summary>
    public async Task EraseEverythingAsync(CancellationToken cancellationToken = default)
    {
        await Tabs.CloseAllAsync();
        await _factory.DeleteAllDataAsync(cancellationToken);
        Permissions.Clear();
        SiteShield.Clear();
        Erasing?.Invoke(this, EventArgs.Empty);
        DataSaver = false;
        PageDarkening = false;

        if (_network is not null && _network.Settings != ShieldNetworkSettings.Default && Shield.Status != ShieldStatus.Connecting)
        {
            _network.Configure(ShieldNetworkSettings.Default);
            _oldDataDeleted = false;
            await ConnectAsync(cancellationToken, restart: true);
            NetworkChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (Shield.Status == ShieldStatus.Active)
        {
            await OpenHomeTabAsync(cancellationToken);
        }
    }

    /// <summary>
    /// "Nueva identidad" (RF-ESC-07, CU-06): cierra todas las pestañas, borra los contenedores
    /// (cookies, caché y almacenamiento de cada pestaña) y renueva los circuitos del túnel
    /// reiniciando la red. No toca favoritos, historial ni extensiones. Al terminar, el indicador
    /// vuelve a "Activo" con una pestaña de inicio nueva. Mientras la red se reinicia, no se navega
    /// (regla 2). El sitio verá después otra salida y ninguna cookie previa.
    /// </summary>
    public async Task<bool> NewIdentityAsync(CancellationToken cancellationToken = default)
    {
        await Tabs.CloseAllAsync();
        await _factory.DeleteAllDataAsync(cancellationToken);
        Permissions.Clear();
        NewIdentity?.Invoke(this, EventArgs.Empty);

        // Renews circuits (RF-ESC-07) and, when Active, reopens a fresh home tab.
        return await ConnectAsync(cancellationToken, restart: true);
    }

    /// <summary>Raised when a new identity is being created, before the network restarts (e.g. to rotate the fingerprint seed).</summary>
    public event EventHandler? NewIdentity;

    /// <summary>Do not download fonts, media or heavy image formats (RF-PER-05).</summary>
    public bool DataSaver { get; set; }

    /// <summary>Requests declined by the data saver since Ciron started.</summary>
    public int DataSaverBlockedCount => _dataSaverBlocked;

    /// <summary>Darkens pages from outside them, in every tab (RF-PER-06).</summary>
    public bool PageDarkening
    {
        get => _pageDarkening;
        set
        {
            _pageDarkening = value;
            foreach (var tab in Tabs.Snapshot())
            {
                tab.Engine.SetPageDarkening(value);
            }
        }
    }

    /// <summary>Changes the search engine used by the address bar (RF-PER-02).</summary>
    public void SetSearchEngine(SearchEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _interpreter.SearchEngine = engine;
    }

    /// <summary>
    /// Connects the extension system (RF-EXT-05, RF-EXT-07). From here on every tab gets the
    /// extension scripts after the uniform profile script, pages can message extensions, and
    /// extension rules may block requests the Shield let through.
    /// </summary>
    public void AttachPageExtensions(IPageExtensions extensions)
    {
        ArgumentNullException.ThrowIfNull(extensions);
        _pageExtensions = extensions;
        extensions.Changed += (_, _) =>
        {
            foreach (var tab in Tabs.Snapshot())
            {
                ApplyExtensionScripts(tab);
            }
        };
        Tabs.TabsChanged += (_, _) =>
        {
            var open = Tabs.Snapshot().Select(t => t.Id).ToHashSet();
            List<Guid> closed;
            lock (_extensionTabs)
            {
                closed = [.. _extensionTabs.Where(id => !open.Contains(id))];
                _extensionTabs.ExceptWith(closed);
            }

            foreach (var id in closed)
            {
                extensions.OnTabClosed(id);
            }
        };
        foreach (var tab in Tabs.Snapshot())
        {
            ConnectExtensions(tab);
        }
    }

    /// <summary>
    /// Opens a tab that shows a local page of Ciron (an extension popup). <paramref name="page"/>
    /// receives the new tab and returns the HTML, or null to give up.
    /// </summary>
    public async Task<BrowserTab?> OpenLocalPageTabAsync(Func<BrowserTab, string?> page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        var tab = await OpenTabAsync(null, cancellationToken);
        if (tab is null)
        {
            return null;
        }

        if (page(tab) is not { } html)
        {
            await Tabs.CloseAsync(tab);
            return null;
        }

        ApplyExtensionScripts(tab);
        await tab.Engine.InitializeAsync(cancellationToken);
        await tab.Engine.ShowLocalPageAsync(html, StartPage.Address);
        return tab;
    }

    /// <summary>The text selected in the active page, or null (for extension menu entries).</summary>
    public async Task<string?> GetSelectedTextAsync(CancellationToken cancellationToken = default)
    {
        if (Shield.Status != ShieldStatus.Active || Tabs.Active is not { } tab)
        {
            return null;
        }

        var json = await tab.Engine.EvaluateScriptAsync("String(window.getSelection ? window.getSelection() : '').slice(0, 20000)", cancellationToken);
        try
        {
            return json is null ? null : System.Text.Json.JsonSerializer.Deserialize<string>(json) is { Length: > 0 } text ? text : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private void ConnectExtensions(BrowserTab tab)
    {
        if (_pageExtensions is not { } extensions)
        {
            return;
        }

        lock (_extensionTabs)
        {
            _extensionTabs.Add(tab.Id);
        }

        tab.Engine.SetWebMessageHandler(extensions.BridgeName, m => extensions.OnMessageAsync(tab.Id, m.Body, m.SourceOrigin, m.IsMainFrame));
        ApplyExtensionScripts(tab);
    }

    private void ApplyExtensionScripts(BrowserTab tab)
    {
        if (_pageExtensions is { } extensions)
        {
            tab.Engine.SetExtensionScripts(extensions.DocumentStartScripts(tab.Id));
        }
    }

    /// <summary>Opens a new tab with the home page of the user's choice (RF-PER-03).</summary>
    public async Task<BrowserTab?> OpenHomeTabAsync(CancellationToken cancellationToken = default)
    {
        var home = _homeProvider?.Invoke();
        var tab = await OpenTabAsync(home?.Uri, cancellationToken);
        if (tab is not null && home?.LocalHtml is { } html)
        {
            await tab.Engine.InitializeAsync(cancellationToken);
            await tab.Engine.ShowLocalPageAsync(html, StartPage.Address);
        }

        return tab;
    }

    /// <summary>
    /// Reader mode for the active tab (RF-NAV-07). Returns false when the page has no article-like
    /// text. Reloading brings the original page back.
    /// </summary>
    public async Task<bool> ShowReaderAsync(CancellationToken cancellationToken = default)
    {
        if (Shield.Status != ShieldStatus.Active || Tabs.Active is not { Uri: { } uri } tab || StartPage.IsStartPage(uri))
        {
            return false;
        }

        var json = await tab.Engine.EvaluateScriptAsync(ReaderPage.ExtractionScript, cancellationToken);
        if (ReaderPage.Build(json, uri) is not { } page)
        {
            return false;
        }

        await tab.Engine.ShowLocalPageAsync(page, uri);
        return true;
    }

    /// <summary>
    /// Reconnects a blocked Shield at the user's request. Once Active again, the tabs that were
    /// showing "Escudo reconectando" load their page again. Never automatic, never direct (RF-ESC-03).
    /// </summary>
    public Task<bool> RetryShieldAsync(CancellationToken cancellationToken = default)
        => ConnectAsync(cancellationToken);

    /// <summary>The network level and proxy in use, or null when the platform has a single network.</summary>
    public ShieldNetworkSettings? NetworkSettings => _network?.Settings;

    /// <summary>
    /// Changes the network level or the user's proxy (CU-07, RF-ESC-04). Every tab is closed and
    /// every container deleted first, so nothing a site stored under one network identity is seen
    /// under another. Then the Shield reconnects; if it fails, it stays Blocked (no fallback to the
    /// previous network). Returns true when the Shield is Active with the new settings.
    /// </summary>
    public async Task<bool> ChangeNetworkAsync(ShieldNetworkSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (_network is null || !settings.IsValid || Shield.Status == ShieldStatus.Connecting)
        {
            return false;
        }

        await Tabs.CloseAllAsync();
        _network.Configure(settings);
        _oldDataDeleted = false;
        var active = await ConnectAsync(cancellationToken, restart: true);
        if (active)
        {
            NetworkChanged?.Invoke(this, EventArgs.Empty);
        }

        return active;
    }

    /// <summary>Tries a proxy without applying it (CU-07).</summary>
    public Task<ProxyTestResult> TestProxyAsync(ProxySettings proxy, CancellationToken cancellationToken = default)
        => _network is null
            ? Task.FromResult(new ProxyTestResult(false))
            : _network.TestProxyAsync(proxy, _interpreter.SearchEngine.Host, cancellationToken);

    private async Task<bool> ConnectAsync(CancellationToken cancellationToken, bool restart = false)
    {
        if (restart)
        {
            if (!await Shield.RestartAsync(cancellationToken))
            {
                return false;
            }
        }
        else if (Shield.Status is ShieldStatus.Active or ShieldStatus.Connecting
            || !await Shield.StartAsync(cancellationToken))
        {
            return Shield.Status == ShieldStatus.Active;
        }

        if (!_oldDataDeleted)
        {
            // Nothing of a previous session survives, even after a forced close (RF-PES-03, PV-09).
            await _factory.DeleteAllDataAsync(cancellationToken);
            _oldDataDeleted = true;
        }

        var tabs = Tabs.Snapshot();
        if (tabs.Count == 0)
        {
            return _homeProvider is null || await OpenHomeTabAsync(cancellationToken) is not null;
        }

        foreach (var tab in tabs)
        {
            if (tab.ShowsShieldPage)
            {
                tab.ShowsShieldPage = false;
                await tab.Engine.ReloadAsync();
            }
        }

        return true;
    }

    /// <summary>
    /// Closing Ciron: every tab is closed and every container deleted, with its cookies, cache,
    /// web storage, service workers and IndexedDB (RF-PES-03, PV-09). Closed-tab memory goes too.
    /// The same wipe runs at the next start, in case Android killed the app before this finished.
    /// </summary>
    public async Task ShutdownAsync(CancellationToken cancellationToken = default)
    {
        await Tabs.CloseAllAsync();
        await _factory.DeleteAllDataAsync(cancellationToken);
    }

    /// <summary>Opens a new tab, optionally at an address. Null when the Shield is not Active.</summary>
    public async Task<BrowserTab?> OpenTabAsync(Uri? uri = null, CancellationToken cancellationToken = default)
    {
        if (Shield.Status != ShieldStatus.Active)
        {
            return null;
        }

        var tab = Tabs.Open();
        tab.Engine.SetPageDarkening(_pageDarkening);
        tab.Engine.NavigationCompleted += (_, e) => OnNavigationCompleted(tab, e);
        tab.Engine.RequestStarting += (_, e) => OnRequestStarting(tab, e);
        tab.Engine.PermissionRequested += (_, e) => e.Grant = Permissions.AreAllGranted(e.Origin, e.Permissions);
        tab.Engine.DownloadRequested += (_, e) => OnDownloadRequested(e);
        tab.Engine.VerticalScrollChanged += (_, y) =>
        {
            if (Tabs.Active == tab)
            {
                PageScrolled?.Invoke(this, y);
            }
        };
        ConnectExtensions(tab);
        if (uri is not null)
        {
            await NavigateAsync(tab, uri, cancellationToken);
        }

        return tab;
    }

    /// <summary>Reopens the most recently closed tab of this session (RF-PES-04).</summary>
    public async Task<BrowserTab?> ReopenClosedTabAsync(CancellationToken cancellationToken = default)
    {
        if (Shield.Status != ShieldStatus.Active || !Tabs.CanReopenClosed)
        {
            return null;
        }

        return await OpenTabAsync(Tabs.TakeLastClosed(), cancellationToken);
    }

    /// <summary>
    /// Navigates the active tab to what the user typed: an address or a search (RF-NAV-01).
    /// Returns the kind that was understood; nothing is loaded for <see cref="AddressKind.Invalid"/>
    /// or while the Shield is not Active.
    /// </summary>
    public async Task<AddressKind> NavigateAsync(string? text, CancellationToken cancellationToken = default)
    {
        var result = _interpreter.Interpret(text);
        if (result.Uri is null || Tabs.Active is not { } tab)
        {
            return AddressKind.Invalid;
        }

        return await NavigateAsync(tab, result.Uri, cancellationToken) ? result.Kind : AddressKind.Invalid;
    }

    /// <summary>
    /// The address of the active page ready to share: without tracking parameters (RF-NAV-06).
    /// Null when there is no page to share.
    /// </summary>
    public Uri? GetShareableUri()
        => Tabs.Active is { ShowsShieldPage: false, Engine.CurrentUri: { } uri } && uri.Scheme == Uri.UriSchemeHttps
            ? TrackingParameterCleaner.Clean(uri)
            : null;

    public Task GoBackAsync() => Tabs.Active?.Engine.GoBackAsync() ?? Task.CompletedTask;

    public Task GoForwardAsync() => Tabs.Active?.Engine.GoForwardAsync() ?? Task.CompletedTask;

    public Task StopAsync() => Tabs.Active?.Engine.StopAsync() ?? Task.CompletedTask;

    public Task ReloadAsync()
        => Shield.Status == ShieldStatus.Active && Tabs.Active is { } tab
            ? StartPage.IsStartPage(tab.Uri) && _homeProvider?.Invoke()?.LocalHtml is { } start
                ? tab.Engine.ShowLocalPageAsync(start, StartPage.Address)
                : tab.Uri is { } uri && tab.Engine.CurrentUri is null ? NavigateAsync(tab, uri, CancellationToken.None) : tab.Engine.ReloadAsync()
            : Task.CompletedTask;

    private async Task<bool> NavigateAsync(BrowserTab tab, Uri uri, CancellationToken cancellationToken)
    {
        if (Shield.Status != ShieldStatus.Active)
        {
            return false;
        }

        uri = TrackingParameterCleaner.Clean(uri); // RF-ESC-16
        _pageExtensions?.OnUserNavigation(tab.Id);
        tab.PendingUri = uri;
        await tab.Engine.InitializeAsync(cancellationToken);
        await tab.Engine.NavigateAsync(uri, cancellationToken);
        return true;
    }

    /// <summary>
    /// HTTPS only (RF-NAV-03): no request leaves in clear text, whoever started it (a link, a
    /// redirect or a resource of the page). A page asked over http is asked again over https; if the
    /// site has no https, Ciron's error page is shown. May run on an engine thread.
    /// </summary>
    /// <summary>
    /// The page asked to download a file (RF-NAV-08). Ciron takes it so the engine does not download
    /// it directly (which would leave the tunnel): the transfer goes through <see cref="Downloads"/>.
    /// </summary>
    private void OnDownloadRequested(DownloadRequestedEventArgs e)
    {
        if (Downloads is not { } downloads)
        {
            return;
        }

        e.Handled = true;
        _ = downloads.StartAsync(e.Uri, e.SuggestedName);
    }

    private void OnRequestStarting(BrowserTab tab, RequestStartingEventArgs e)
    {
        if (Shield.Status != ShieldStatus.Active)
        {
            // Second lock on top of the Shield's own gate: fail closed (RF-ESC-01, RNF-FIA-03).
            e.Block = true;
            return;
        }

        if (DataSaver && !e.Block && DataSaverFilter.ShouldBlock(e.Uri, e.IsMainFrame))
        {
            e.Block = true; // RF-PER-05
            Interlocked.Increment(ref _dataSaverBlocked);
            return;
        }

        if (e.Uri.Scheme != Uri.UriSchemeHttp)
        {
            // Extension rules (RF-EXT-07) come after the Shield and can only add blocking.
            if (!e.Block && _pageExtensions is { } extensions)
            {
                var verdict = extensions.CheckRequest(tab.Id, e.Uri, e.IsMainFrame, tab.Uri);
                if (verdict.Block || verdict.RedirectTo is not null)
                {
                    e.Block = true;
                    if (e.IsMainFrame && verdict.RedirectTo is { } target && target.Scheme == Uri.UriSchemeHttps)
                    {
                        _ = tab.Engine.NavigateAsync(TrackingParameterCleaner.Clean(target));
                    }

                    return;
                }
            }

            // RF-ESC-16: a link or redirect to a page with tracking parameters is loaded without them.
            if (e.IsMainFrame && !e.Block && e.Method == "GET" && TrackingParameterCleaner.NeedsCleaning(e.Uri))
            {
                e.Block = true;
                _ = tab.Engine.NavigateAsync(TrackingParameterCleaner.Clean(e.Uri));
            }

            return;
        }

        var wasAlreadyBlocked = e.Block;
        e.Block = true;
        if (e.IsMainFrame && !wasAlreadyBlocked)
        {
            _ = tab.Engine.NavigateAsync(TrackingParameterCleaner.Clean(AddressBarInterpreter.UpgradeToHttps(e.Uri)));
        }
    }

    /// <summary>
    /// Any transition to Blocked stops every load and shows "Escudo reconectando" with the reason
    /// in every tab (RF-ESC-03, RNF-FIA-03). May run on the thread that detected the failure.
    /// </summary>
    private void OnShieldStatusChanged()
    {
        if (Shield.Status != ShieldStatus.Blocked)
        {
            return;
        }

        var page = ErrorPage.BuildShieldBlocked(Shield.BlockReason);
        foreach (var tab in Tabs.Snapshot())
        {
            ShowShieldPage(tab, page, tab.Uri);
        }
    }

    private static void ShowShieldPage(BrowserTab tab, string page, Uri? uri)
    {
        _ = tab.Engine.StopAsync();
        if (uri is not null)
        {
            tab.ShowsShieldPage = true;
            _ = tab.Engine.ShowLocalPageAsync(page, uri);
        }
    }

    private void OnNavigationCompleted(BrowserTab tab, NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess && e.Uri is not null && Shield.Status != ShieldStatus.Active)
        {
            // The load failed because the tunnel is down: say so instead of blaming the site.
            ShowShieldPage(tab, ErrorPage.BuildShieldBlocked(Shield.BlockReason), e.Uri);
        }
        else if (!e.IsSuccess && e.Uri is not null)
        {
            // Ciron's own page instead of the engine's (RF-NAV-04). No way to skip certificate errors.
            _ = tab.Engine.ShowLocalPageAsync(ErrorPage.Build(e.Failure, e.Uri), e.Uri);
        }

        else if (e.IsSuccess && e.Uri is not null && !tab.ShowsShieldPage)
        {
            // RF-FAV-02: only when the user turned history on; kept encrypted and local.
            History?.Record(e.Uri, tab.Engine.Title);
        }

        NavigationCompleted?.Invoke(this, e);
    }
}
