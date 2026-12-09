namespace Ciron.Engine;

/// <summary>
/// The only door to web content (RES-02). Views and ViewModels never touch the platform web
/// control: every capability goes through this interface first and then through each platform
/// implementation. A platform that cannot honour a capability throws
/// <see cref="NotSupportedException"/> and the Shield decides (it fails closed).
/// </summary>
public interface IBrowserEngine
{
    /// <summary>True once the native control exists and can navigate.</summary>
    bool IsInitialized { get; }

    /// <summary>Waits until the native web control exists and every document-start script is applied.</summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts loading <paramref name="uri"/> in the main frame.</summary>
    Task NavigateAsync(Uri uri, CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers a script that runs at document start in every frame (iframes included), before any
    /// script of the site (RF-ESC-08). Scripts run in registration order: the uniform profile is
    /// registered first and extension scripts after it (CLAUDE.md rule 5).
    /// </summary>
    /// <exception cref="NotSupportedException">The platform web control cannot inject at document start.</exception>
    void AddDocumentStartScript(string script);

    /// <summary>Sets the User-Agent sent by the engine (RF-ESC-10).</summary>
    void SetUserAgent(string userAgent);

    /// <summary>Deletes cookies, cache, web storage and history of the engine (RF-ESC-07, PV-09).</summary>
    Task ClearAllDataAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Raised before every request the engine lets the host see, possibly on a background thread.
    /// Handlers set <see cref="RequestStartingEventArgs.Block"/> to stop the request.
    /// </summary>
    event EventHandler<RequestStartingEventArgs>? RequestStarting;

    /// <summary>Raised when a main-frame navigation finishes (successfully or not).</summary>
    event EventHandler<NavigationCompletedEventArgs>? NavigationCompleted;

    /// <summary>Raised for console messages written by pages. Never logged with the page URL.</summary>
    event EventHandler<ConsoleMessageEventArgs>? ConsoleMessage;
}
