using Ciron.Engine;

namespace Ciron.Core.Tabs;

/// <summary>One tab: an engine inside its own isolated container (RF-PES-01, RF-PES-02).</summary>
public sealed class BrowserTab
{
    internal BrowserTab(IBrowserEngine engine, string containerId)
    {
        Engine = engine;
        ContainerId = containerId;
    }

    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>The engine of this tab. Only Ciron.Core and the platform surface use it (RES-02).</summary>
    public IBrowserEngine Engine { get; }

    /// <summary>Random, per-tab, in-memory only; never written to disk by Ciron.</summary>
    public string ContainerId { get; }

    public Uri? Uri => Engine.CurrentUri ?? PendingUri;

    public string? Title => Engine.Title;

    public bool IsLoading => Engine.IsLoading;

    /// <summary>True while the tab shows "Escudo reconectando" instead of its page.</summary>
    internal bool ShowsShieldPage { get; set; }

    /// <summary>Address requested before the engine reports one.</summary>
    internal Uri? PendingUri { get; set; }
}
