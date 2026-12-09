namespace Ciron.Core.Extensions;

/// <summary>What the extensions want done with a request the Shield already let through.</summary>
/// <param name="Block">Stop the request.</param>
/// <param name="RedirectTo">For a page: load this https address instead.</param>
public readonly record struct PageRequestVerdict(bool Block, Uri? RedirectTo = null)
{
    public static PageRequestVerdict Allow => default;
}

/// <summary>
/// The extension system as the browser session sees it (RF-EXT-05, RF-EXT-07). The session asks
/// what to inject and whether to block; extensions get no handle on tabs, the engine or the Shield.
/// An answer here can only make a request stricter, never let through what the Shield blocked.
/// </summary>
public interface IPageExtensions
{
    /// <summary>Name of the message object pages use to reach extensions.</summary>
    string BridgeName { get; }

    /// <summary>Scripts for a tab, to run at document start after the uniform profile script.</summary>
    IReadOnlyList<string> DocumentStartScripts(Guid tabId);

    /// <summary>A message from a page of that tab; the answer goes back to the page (null = none).</summary>
    Task<string?> OnMessageAsync(Guid tabId, string? body, string? sourceOrigin, bool isMainFrame);

    PageRequestVerdict CheckRequest(Guid tabId, Uri request, bool isMainFrame, Uri? page);

    /// <summary>The user took the tab to another address.</summary>
    void OnUserNavigation(Guid tabId);

    void OnTabClosed(Guid tabId);

    /// <summary>
    /// Names of the extensions changing this tab's page with a content script now; empty when none.
    /// When not empty, the uniform fingerprint is no longer guaranteed there (RF-ESC-20).
    /// </summary>
    IReadOnlyList<string> PageAlteringExtensions(Guid tabId);

    /// <summary>The scripts changed for every tab: the session registers them again.</summary>
    event EventHandler? Changed;
}
