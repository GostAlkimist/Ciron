using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ciron.Extensions.Management;
using Ciron.Extensions.Network;

namespace Ciron.Extensions.Runtime;

/// <summary>An extension Ciron stopped because its background script exceeded a limit (RF-EXT-06).</summary>
public sealed record ExtensionSuspension(string ExtensionId, string ExtensionName, string Reason, DateTimeOffset When);

/// <summary>Something an extension offers for the current page: its popup, or running where the user must activate it.</summary>
public sealed record ExtensionAction(string ExtensionId, string Title, bool HasPopup, bool NeedsActivation);

/// <summary>A popup ready to show: one self-contained local page.</summary>
public sealed record ExtensionPopup(string ExtensionId, string Title, string Html);

/// <summary>
/// Runs the active extensions (RF-EXT-05..07): their background scripts, the scripts they inject
/// in pages, their blocking rules, their menus and the messages between those parts. It knows
/// nothing about the Shield and holds nothing that could change it: the browser asks this class
/// what to inject and whether an extension wants a request blocked, never the other way round.
/// </summary>
public sealed class ExtensionRuntime : IDisposable
{
    /// <summary>Name of the native object pages talk through. The page runtime removes it before any page script runs.</summary>
    public const string BridgeName = "__cironExtensions";

    public const int MaxMessageBytes = 1024 * 1024;

    private readonly Lock _gate = new();
    private readonly ExtensionManager _manager;
    private readonly IExtensionDataStore _data;
    private readonly ExtensionNetworkGate? _network;
    private readonly BackgroundLimits _limits;
    private readonly string _handoff = "__c" + RandomToken(8);
    private readonly Dictionary<string, Running> _running = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TokenContext> _tokens = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PopupTab> _popupTabs = new(StringComparer.Ordinal);
    private readonly HashSet<(string Tab, string Extension, string Host)> _activations = [];
    private readonly List<ExtensionSuspension> _suspensions = [];
    private readonly Dictionary<string, (string Permission, Func<JsonNode?, JsonNode?> Function)> _internalFunctions = new(StringComparer.Ordinal);
    private bool _started;
    private bool _disposed;

    public ExtensionRuntime(ExtensionManager manager, IExtensionDataStore data, ExtensionNetworkGate? network, BackgroundLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(data);
        _manager = manager;
        _data = data;
        _network = network;
        _limits = limits ?? BackgroundLimits.Default;
    }

    /// <summary>
    /// Offers a function of Ciron to extensions that are part of Ciron and hold
    /// <paramref name="permission"/> (one of <see cref="Manifest.ManifestParser.InternalPermissions"/>).
    /// Extensions installed by the user can never hold such a permission, so they never reach it.
    /// Register before the built-in extension is added.
    /// </summary>
    public void RegisterInternalFunction(string permission, string name, Func<JsonNode?, JsonNode?> function)
    {
        ArgumentException.ThrowIfNullOrEmpty(permission);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(function);
        if (!Manifest.ManifestParser.InternalPermissions.Contains(permission))
        {
            throw new ArgumentException("Not an internal permission.", nameof(permission));
        }

        lock (_gate)
        {
            _internalFunctions[name] = (permission, function);
        }
    }

    /// <summary>Fires an internal event in a built-in extension and returns its answer (null: none, or not running).</summary>
    public Task<JsonNode?> RaiseInternalAsync(string extensionId, string eventName, JsonNode? payload, CancellationToken cancellationToken = default)
    {
        Running? running;
        lock (_gate)
        {
            _running.TryGetValue(extensionId, out running);
        }

        return running is { Extension.IsBuiltIn: true, Host: { IsRunning: true } host }
            ? host.RaiseInternalAsync(eventName, payload, cancellationToken)
            : Task.FromResult<JsonNode?>(null);
    }

    /// <summary>True while that extension is active (installed, enabled and not suspended).</summary>
    public bool IsRunning(string extensionId)
    {
        lock (_gate)
        {
            return _running.TryGetValue(extensionId, out var running) && running.Host is null or { IsRunning: true };
        }
    }

    private (bool Found, JsonNode? Value) CallInternal(InstalledExtension extension, string name, JsonNode? args)
    {
        Func<JsonNode?, JsonNode?>? function = null;
        lock (_gate)
        {
            if (extension.IsBuiltIn && _internalFunctions.TryGetValue(name, out var entry) && extension.Manifest.Has(entry.Permission))
            {
                function = entry.Function;
            }
        }

        return function is null ? (false, null) : (true, function(args));
    }

    /// <summary>What pages get injected, the menus or the rules changed: the browser should refresh.</summary>
    public event EventHandler? Changed;

    public event EventHandler<ExtensionSuspension>? Suspended;

    public IReadOnlyList<ExtensionSuspension> Suspensions
    {
        get
        {
            lock (_gate)
            {
                return [.. _suspensions];
            }
        }
    }

    /// <summary>Starts the active extensions and follows the manager from here on.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_started || _disposed)
            {
                return;
            }

            _started = true;
        }

        _manager.Changed += OnManagerChanged;
        _manager.Removed += OnRemoved;
        Reconcile(firstRun: true);
    }

    public void Dispose()
    {
        List<Running> running;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            running = [.. _running.Values];
            _running.Clear();
            _tokens.Clear();
        }

        _manager.Changed -= OnManagerChanged;
        _manager.Removed -= OnRemoved;
        foreach (var item in running)
        {
            item.Host?.Dispose();
        }
    }

    // ---------------------------------------------------------------- pages

    /// <summary>
    /// The document-start scripts for a tab, in order. The browser registers them after the uniform
    /// profile script (CLAUDE.md rule 5). The first and the last are always there, extensions or not.
    /// </summary>
    /// <summary>
    /// Names of the enabled extensions injecting a content script into <paramref name="tabId"/> right
    /// now. When this is not empty, an extension is changing the page, so Ciron can no longer promise
    /// the fingerprint stays uniform there (RF-ESC-20). A popup tab shows only its own extension's
    /// page and counts as none.
    /// </summary>
    public IReadOnlyList<string> ContentScriptExtensions(string tabId)
    {
        var names = new List<string>();
        lock (_gate)
        {
            if (_popupTabs.ContainsKey(tabId))
            {
                return names;
            }

            foreach (var running in _running.Values.OrderBy(r => r.Extension.Manifest.Name, StringComparer.Ordinal))
            {
                var hosts = AllowedHosts(running.Extension, tabId);
                if (hosts is { Count: 0 })
                {
                    continue;
                }

                if (PageScripts.ContentScripts(running.Extension, running.ContentToken, _handoff, hosts) is not null)
                {
                    names.Add(running.Extension.Manifest.Name);
                }
            }
        }

        return names;
    }

    public IReadOnlyList<string> DocumentStartScripts(string tabId)
    {
        var scripts = new List<string> { PageScripts.Runtime(BridgeName, _handoff) };
        lock (_gate)
        {
            if (_popupTabs.TryGetValue(tabId, out var popup) && _running.TryGetValue(popup.ExtensionId, out var owner))
            {
                // A popup tab shows only its extension's page: no content scripts there.
                scripts.Add(PageScripts.PopupApi(owner.Extension, popup.Token, _handoff));
            }
            else
            {
                foreach (var running in _running.Values.OrderBy(r => r.Extension.Manifest.Name, StringComparer.Ordinal))
                {
                    var hosts = AllowedHosts(running.Extension, tabId);
                    if (hosts is { Count: 0 })
                    {
                        continue;
                    }

                    if (PageScripts.ContentScripts(running.Extension, running.ContentToken, _handoff, hosts) is { } script)
                    {
                        scripts.Add(script);
                    }
                }
            }
        }

        scripts.Add(PageScripts.Cleanup(_handoff));
        return scripts;
    }

    /// <summary>
    /// A message from a page through the bridge. Every message is checked: a known token, an enabled
    /// extension, the top frame, and an origin that extension may act on. Returns the reply (JSON),
    /// or null when the message deserves none.
    /// </summary>
    public async Task<string?> HandleMessageAsync(string tabId, string? body, string? sourceOrigin, bool isMainFrame, CancellationToken cancellationToken = default)
    {
        if (body is null || body.Length > MaxMessageBytes)
        {
            return null;
        }

        JsonNode? message;
        try
        {
            message = JsonNode.Parse(body, documentOptions: new JsonDocumentOptions { MaxDepth = 32 });
        }
        catch (JsonException)
        {
            return null;
        }

        if (message is not JsonObject request || request["id"] is not JsonValue idValue || !idValue.TryGetValue<long>(out var id)
            || request["t"] is not JsonValue tokenValue || !tokenValue.TryGetValue<string>(out var token)
            || request["op"] is not JsonValue opValue || !opValue.TryGetValue<string>(out var op))
        {
            return null;
        }

        TokenContext? context;
        Running? running = null;
        lock (_gate)
        {
            if (_tokens.TryGetValue(token, out context))
            {
                _running.TryGetValue(context.ExtensionId, out running);
            }
        }

        if (context is null || running is null || !isMainFrame)
        {
            return Refuse(id, "not allowed");
        }

        Uri? origin = null;
        if (context.PopupTab is not null)
        {
            // A popup only speaks from its own tab and from Ciron's local page, never from a site.
            if (context.PopupTab != tabId || (sourceOrigin is not null && sourceOrigin.StartsWith("http", StringComparison.OrdinalIgnoreCase)))
            {
                return Refuse(id, "not allowed");
            }
        }
        else if (!Uri.TryCreate(sourceOrigin, UriKind.Absolute, out origin) || origin.Scheme != Uri.UriSchemeHttps
                 || !MayActOnHost(running.Extension, origin.IdnHost, tabId))
        {
            return Refuse(id, "not allowed");
        }

        var extension = running.Extension;
        var args = request["a"];
        switch (op)
        {
            case "storage.get" or "storage.set" or "storage.remove" or "storage.clear" when !extension.Manifest.Has("storage"):
                return Refuse(id, "storage permission is missing");
            case "storage.get":
                return Reply(id, running.Storage.GetAll());
            case "storage.set":
                return running.Storage.Set(args) is { } error ? Refuse(id, error) : Reply(id, null);
            case "storage.remove":
                running.Storage.Remove(args);
                return Reply(id, null);
            case "storage.clear":
                running.Storage.Clear();
                return Reply(id, null);
            case "runtime.sendMessage":
                if (running.Host is not { IsRunning: true } host)
                {
                    return Refuse(id, "Could not establish connection. Receiving end does not exist.");
                }

                var sender = new JsonObject { ["id"] = extension.Id };
                if (origin is not null)
                {
                    sender["origin"] = origin.GetLeftPart(UriPartial.Authority);
                    sender["url"] = origin.GetLeftPart(UriPartial.Authority) + "/";
                    sender["tab"] = new JsonObject { ["url"] = origin.GetLeftPart(UriPartial.Authority) + "/" };
                }

                return Reply(id, await host.SendMessageAsync(args, sender, cancellationToken));
            case "runtime.getPageInfo" when context.PopupTab is not null:
                PopupTab? popup;
                lock (_gate)
                {
                    _popupTabs.TryGetValue(tabId, out popup);
                }

                return popup?.Opener is { } page && MayActOnPage(extension, page, popup.OpenerTab)
                    ? Reply(id, new JsonObject { ["url"] = page.AbsoluteUri, ["host"] = page.IdnHost, ["title"] = popup.OpenerTitle })
                    : Reply(id, null);
            default:
                return Refuse(id, "unknown operation");
        }
    }

    /// <summary>Asks the extensions' rules about a request the Shield already let through. Never loosens anything.</summary>
    public RuleVerdict CheckRequest(Uri request, bool isMainFrame, Uri? page)
    {
        Running[] running;
        lock (_gate)
        {
            if (_running.Count == 0)
            {
                return RuleVerdict.None;
            }

            running = [.. _running.Values];
        }

        RuleVerdict? redirect = null;
        foreach (var item in running)
        {
            var verdict = item.Rules.Evaluate(request, isMainFrame, page);
            if (verdict.Action == RuleAction.Block)
            {
                return verdict with { ExtensionId = item.Extension.Id }; // Any extension that blocks, blocks.
            }

            if (verdict.Action == RuleAction.Redirect && item.Extension.Manifest.HostPermissions.Any(p => p.MatchesHost(request.IdnHost)))
            {
                redirect ??= verdict with { ExtensionId = item.Extension.Id };
            }
        }

        return redirect ?? RuleVerdict.None;
    }

    /// <summary>True for a tab that shows an extension popup: it must not load anything from the network by itself.</summary>
    public bool IsPopupTab(string tabId)
    {
        lock (_gate)
        {
            return _popupTabs.ContainsKey(tabId);
        }
    }

    // ---------------------------------------------------------------- menus, popups, activation

    public IReadOnlyList<ContextMenuItem> MenuItems(Uri? page, bool hasSelection, bool hasLink = false)
    {
        Running[] running;
        lock (_gate)
        {
            running = [.. _running.Values];
        }

        return [.. running
            .Where(r => r.Host is { IsRunning: true } && r.Extension.Manifest.Has("contextMenus"))
            .OrderBy(r => r.Extension.Manifest.Name, StringComparer.CurrentCultureIgnoreCase)
            .SelectMany(r => r.Host!.Menus)
            .Where(m => m.AppliesTo(hasSelection, hasLink))];
    }

    /// <summary>
    /// The user chose a menu entry. The page address and the selected text reach the extension only
    /// if it may act on that page; otherwise it just learns that its entry was chosen.
    /// </summary>
    public void ClickMenu(ContextMenuItem item, string tabId, Uri? page, string? selection, Uri? link = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        Running? running;
        lock (_gate)
        {
            _running.TryGetValue(item.ExtensionId, out running);
        }

        if (running?.Host is not { IsRunning: true } host)
        {
            return;
        }

        var allowed = page is not null && MayActOnPage(running.Extension, page, tabId);
        if (selection is { Length: > 20000 })
        {
            selection = selection[..20000];
        }

        _ = Task.Run(() => host.ClickMenu(item.Id, allowed ? selection : null, allowed ? page : null, allowed ? link : null));
    }

    public IReadOnlyList<ExtensionAction> Actions(string tabId, Uri? page)
    {
        Running[] running;
        lock (_gate)
        {
            running = [.. _running.Values];
        }

        var actions = new List<ExtensionAction>();
        foreach (var item in running.OrderBy(r => r.Extension.Manifest.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var extension = item.Extension;
            var hasPopup = extension.Manifest.PopupPage is not null;
            var needsActivation = extension.SiteAccess == SiteAccessMode.OnClick && page is not null
                                  && extension.Manifest.HostPermissions.Any(p => p.IsMatch(page))
                                  && !IsActivated(tabId, extension.Id, page.IdnHost);
            if (hasPopup || needsActivation)
            {
                actions.Add(new ExtensionAction(extension.Id, extension.Manifest.ActionTitle ?? extension.Manifest.Name, hasPopup, needsActivation));
            }
        }

        return actions;
    }

    /// <summary>
    /// "Only when I activate it" (RF-EXT-04): lets the extension act on this site in this tab until
    /// the tab closes. The page must be loaded again for its scripts to run. False if not applicable.
    /// </summary>
    public bool Activate(string extensionId, string tabId, Uri? page)
    {
        lock (_gate)
        {
            if (page is null || !_running.TryGetValue(extensionId, out var running)
                || !running.Extension.Manifest.HostPermissions.Any(p => p.IsMatch(page)))
            {
                return false;
            }

            _activations.Add((tabId, extensionId, page.IdnHost.ToLowerInvariant()));
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Prepares an extension's popup for a tab that will show it. Call before loading the page in
    /// that tab, then refresh the tab's document-start scripts.
    /// </summary>
    public ExtensionPopup? OpenPopup(string extensionId, string popupTabId, string? openerTabId, Uri? openerPage, string? openerTitle)
    {
        lock (_gate)
        {
            if (!_running.TryGetValue(extensionId, out var running) || PageScripts.PopupHtml(running.Extension) is not { } html)
            {
                return null;
            }

            var token = RandomToken(24);
            _tokens[token] = new TokenContext(extensionId, popupTabId);
            _popupTabs[popupTabId] = new PopupTab(extensionId, token, openerTabId, openerPage, openerTitle);
            return new ExtensionPopup(extensionId, running.Extension.Manifest.ActionTitle ?? running.Extension.Manifest.Name, html);
        }
    }

    /// <summary>The tab closed, or the user took it somewhere else: it is no longer a popup and its activations end.</summary>
    public void ForgetTab(string tabId, bool closed = true)
    {
        var changed = false;
        lock (_gate)
        {
            if (_popupTabs.Remove(tabId, out var popup))
            {
                _tokens.Remove(popup.Token);
                changed = true;
            }

            if (closed)
            {
                _activations.RemoveWhere(a => a.Tab == tabId);
            }
        }

        if (changed && !closed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public IReadOnlyList<BackgroundLogEntry> LogOf(string extensionId)
    {
        lock (_gate)
        {
            return _running.TryGetValue(extensionId, out var running) && running.Host is { } host ? host.Log : [];
        }
    }

    // ---------------------------------------------------------------- internals

    private static string Reply(long id, JsonNode? value)
        => new JsonObject { ["id"] = id, ["ok"] = true, ["v"] = value?.DeepClone() }.ToJsonString();

    private static string Refuse(long id, string error)
        => new JsonObject { ["id"] = id, ["ok"] = false, ["e"] = error }.ToJsonString();

    private static string RandomToken(int bytes) => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(bytes));

    private bool IsActivated(string tabId, string extensionId, string host)
    {
        lock (_gate)
        {
            return _activations.Contains((tabId, extensionId, host.ToLowerInvariant()));
        }
    }

    /// <summary>Null = wherever the manifest says; a list = only those hosts (empty = nowhere).</summary>
    private List<string>? AllowedHosts(InstalledExtension extension, string tabId) => extension.SiteAccess switch
    {
        SiteAccessMode.Requested => null,
        SiteAccessMode.SelectedSites => [.. extension.SelectedSites],
        _ => [.. _activations.Where(a => a.Tab == tabId && a.Extension == extension.Id).Select(a => a.Host)],
    };

    private bool MayActOnHost(InstalledExtension extension, string host, string tabId)
    {
        if (!extension.Enabled || !extension.Manifest.HostPermissions.Any(p => p.MatchesHost(host)))
        {
            return false;
        }

        return extension.SiteAccess switch
        {
            SiteAccessMode.Requested => true,
            SiteAccessMode.SelectedSites => extension.SelectedSites.Any(site =>
                host.Equals(site, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + site, StringComparison.OrdinalIgnoreCase)),
            _ => IsActivated(tabId, extension.Id, host),
        };
    }

    private bool MayActOnPage(InstalledExtension extension, Uri page, string? tabId)
        => extension.CanAccess(page, tabId is not null && IsActivated(tabId, extension.Id, page.IdnHost));

    private void OnManagerChanged(object? sender, EventArgs e) => Reconcile(firstRun: false);

    private void OnRemoved(object? sender, string extensionId) => _data.Clear(extensionId); // Uninstalling takes its data along.

    private void Reconcile(bool firstRun)
    {
        var toDispose = new List<BackgroundHost>();
        var toStart = new List<(Running Running, string Reason)>();
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var active = _manager.Active.ToDictionary(e => e.Id, StringComparer.Ordinal);
            foreach (var id in _running.Keys.Where(id => !active.ContainsKey(id)).ToList())
            {
                if (_running.Remove(id, out var gone))
                {
                    Forget(gone);
                    if (gone.Host is not null)
                    {
                        toDispose.Add(gone.Host);
                    }
                }
            }

            foreach (var extension in active.Values)
            {
                _running.TryGetValue(extension.Id, out var current);
                if (current is not null && current.Extension.ContentHash == extension.ContentHash)
                {
                    current.Extension = extension; // Same code; settings such as site access may have changed.
                    continue;
                }

                if (current is not null)
                {
                    Forget(current);
                    if (current.Host is not null)
                    {
                        toDispose.Add(current.Host);
                    }
                }

                var storage = new ExtensionStorageArea(_data, extension.Id);
                var running = new Running(extension, storage, DeclarativeRuleSet.Load(extension), RandomToken(24));
                if (extension.Manifest.BackgroundScript is not null)
                {
                    running.Host = new BackgroundHost(extension, storage, _network, _limits)
                    {
                        InternalFunctions = extension.IsBuiltIn ? (name, args) => CallInternal(extension, name, args) : null,
                        InternalApis = extension.IsBuiltIn
                            ? [.. extension.Manifest.Permissions.Where(Manifest.ManifestParser.InternalPermissions.Contains)]
                            : [],
                    };
                    running.Host.Suspended += (_, reason) => OnSuspended(extension, reason);
                    running.Host.MenusChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
                }

                _running[extension.Id] = running;
                _tokens[running.ContentToken] = new TokenContext(extension.Id, null);
                _suspensions.RemoveAll(s => s.ExtensionId == extension.Id);
                toStart.Add((running, firstRun ? "startup" : current is null ? "install" : "update"));
            }
        }

        foreach (var host in toDispose)
        {
            host.Dispose();
        }

        foreach (var (running, reason) in toStart)
        {
            running.Host?.Start(reason);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Called inside the gate: drops every token and popup of an extension that stopped running.</summary>
    private void Forget(Running running)
    {
        foreach (var token in _tokens.Where(t => t.Value.ExtensionId == running.Extension.Id).Select(t => t.Key).ToList())
        {
            _tokens.Remove(token);
        }

        foreach (var tab in _popupTabs.Where(p => p.Value.ExtensionId == running.Extension.Id).Select(p => p.Key).ToList())
        {
            _popupTabs.Remove(tab);
        }

        _activations.RemoveWhere(a => a.Extension == running.Extension.Id);
    }

    private void OnSuspended(InstalledExtension extension, string reason)
    {
        var suspension = new ExtensionSuspension(extension.Id, extension.Manifest.Name, reason, DateTimeOffset.UtcNow);

        // Suspended means stopped everywhere: turned off like the user would, until they turn it on again.
        _manager.SetEnabled(extension.Id, false);
        lock (_gate)
        {
            _suspensions.RemoveAll(s => s.ExtensionId == extension.Id);
            _suspensions.Add(suspension);
        }

        Suspended?.Invoke(this, suspension);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed record TokenContext(string ExtensionId, string? PopupTab);

    private sealed record PopupTab(string ExtensionId, string Token, string? OpenerTab, Uri? Opener, string? OpenerTitle);

    private sealed class Running(InstalledExtension extension, ExtensionStorageArea storage, DeclarativeRuleSet rules, string contentToken)
    {
        public InstalledExtension Extension { get; set; } = extension;

        public ExtensionStorageArea Storage { get; } = storage;

        public DeclarativeRuleSet Rules { get; } = rules;

        public string ContentToken { get; } = contentToken;

        public BackgroundHost? Host { get; set; }
    }
}
