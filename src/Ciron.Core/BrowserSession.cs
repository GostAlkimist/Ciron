using Ciron.Core.Navigation;
using Ciron.Core.Tabs;
using Ciron.Engine;
using Ciron.Shield;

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

    public BrowserSession(IBrowserEngineFactory factory, ShieldController shield, AddressBarInterpreter interpreter)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(shield);
        ArgumentNullException.ThrowIfNull(interpreter);

        _factory = factory;
        _interpreter = interpreter;
        Shield = shield;
        Tabs = new TabService(factory);
    }

    public ShieldController Shield { get; }

    public TabService Tabs { get; }

    /// <summary>Raised when a main-frame navigation of any tab finishes.</summary>
    public event EventHandler<NavigationCompletedEventArgs>? NavigationCompleted;

    /// <summary>
    /// Connects the Shield and, only if it is Active, deletes what earlier sessions left and opens
    /// the first tab at <paramref name="home"/>. Returns false when the Shield is not Active.
    /// </summary>
    public async Task<bool> StartAsync(Uri home, CancellationToken cancellationToken = default)
    {
        if (!await Shield.StartAsync(cancellationToken))
        {
            return false;
        }

        // Nothing of a previous session survives, even after a forced close (RF-PES-03, PV-09).
        await _factory.DeleteAllDataAsync(cancellationToken);
        return await OpenTabAsync(home, cancellationToken) is not null;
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
        if (e.Uri.Scheme != Uri.UriSchemeHttp)
        {
            return;
        }

        var wasAlreadyBlocked = e.Block;
        e.Block = true;
        if (e.IsMainFrame && !wasAlreadyBlocked && Shield.Status == ShieldStatus.Active)
        {
            _ = tab.Engine.NavigateAsync(AddressBarInterpreter.UpgradeToHttps(e.Uri));
        }
    }

    private void OnNavigationCompleted(BrowserTab tab, NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess && e.Uri is not null)
        {
            // Ciron's own page instead of the engine's (RF-NAV-04). No way to skip certificate errors.
            _ = tab.Engine.ShowLocalPageAsync(ErrorPage.Build(e.Failure, e.Uri), e.Uri);
        }

        NavigationCompleted?.Invoke(this, e);
    }
}
