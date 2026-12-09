using Ciron.Core.Extensions;
using Ciron.Extensions.Runtime;

namespace Ciron.UI.Composition;

/// <summary>
/// Joins the extension runtime to the browser session without either knowing the other: the
/// session only sees <see cref="IPageExtensions"/>, the runtime only sees tab identifiers.
/// </summary>
public sealed class PageExtensionsAdapter : IPageExtensions
{
    private readonly ExtensionRuntime _runtime;

    public PageExtensionsAdapter(ExtensionRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        _runtime = runtime;
        runtime.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Changed;

    public string BridgeName => ExtensionRuntime.BridgeName;

    public static string Key(Guid tabId) => tabId.ToString("N");

    public IReadOnlyList<string> DocumentStartScripts(Guid tabId) => _runtime.DocumentStartScripts(Key(tabId));

    public IReadOnlyList<string> PageAlteringExtensions(Guid tabId) => _runtime.ContentScriptExtensions(Key(tabId));

    public Task<string?> OnMessageAsync(Guid tabId, string? body, string? sourceOrigin, bool isMainFrame)
        => _runtime.HandleMessageAsync(Key(tabId), body, sourceOrigin, isMainFrame);

    public PageRequestVerdict CheckRequest(Guid tabId, Uri request, bool isMainFrame, Uri? page)
    {
        if (_runtime.IsPopupTab(Key(tabId)))
        {
            return new PageRequestVerdict(Block: true); // A popup loads nothing from the network (RF-EXT-08).
        }

        var verdict = _runtime.CheckRequest(request, isMainFrame, page);
        return verdict.Action switch
        {
            RuleAction.Block => new PageRequestVerdict(Block: true),
            RuleAction.Redirect => new PageRequestVerdict(Block: true, verdict.RedirectTo),
            _ => PageRequestVerdict.Allow,
        };
    }

    public void OnUserNavigation(Guid tabId) => _runtime.ForgetTab(Key(tabId), closed: false);

    public void OnTabClosed(Guid tabId) => _runtime.ForgetTab(Key(tabId));
}
