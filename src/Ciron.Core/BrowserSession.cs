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
    private Uri? _home;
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
    public LinkVerdict AnalyzeLink(string? content) => Links.Analyze(content);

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
        _home = home;
        return ConnectAsync(cancellationToken);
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
        return await ConnectAsync(cancellationToken, restart: true);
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
            return _home is null || await OpenTabAsync(_home, cancellationToken) is not null;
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
        tab.Engine.NavigationCompleted += (_, e) => OnNavigationCompleted(tab, e);
        tab.Engine.RequestStarting += (_, e) => OnRequestStarting(tab, e);
        tab.Engine.PermissionRequested += (_, e) => e.Grant = Permissions.AreAllGranted(e.Origin, e.Permissions);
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
            ? tab.Uri is { } uri && tab.Engine.CurrentUri is null ? NavigateAsync(tab, uri, CancellationToken.None) : tab.Engine.ReloadAsync()
            : Task.CompletedTask;

    private async Task<bool> NavigateAsync(BrowserTab tab, Uri uri, CancellationToken cancellationToken)
    {
        if (Shield.Status != ShieldStatus.Active)
        {
            return false;
        }

        uri = TrackingParameterCleaner.Clean(uri); // RF-ESC-16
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
    private void OnRequestStarting(BrowserTab tab, RequestStartingEventArgs e)
    {
        if (Shield.Status != ShieldStatus.Active)
        {
            // Second lock on top of the Shield's own gate: fail closed (RF-ESC-01, RNF-FIA-03).
            e.Block = true;
            return;
        }

        if (e.Uri.Scheme != Uri.UriSchemeHttp)
        {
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

        NavigationCompleted?.Invoke(this, e);
    }
}
