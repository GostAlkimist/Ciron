using Ciron.Engine;

namespace Ciron.Core.Tabs;

/// <summary>
/// Open, close, switch and reopen tabs (RF-PES-01, RF-PES-04). Every tab gets a new engine in a
/// new container; closing a tab destroys its container (RF-PES-02). Closed tabs are remembered
/// only in memory, for the current session, and only by address (no cookies survive).
/// Call it from the UI thread; only <see cref="Snapshot"/> may be called from any thread.
/// </summary>
public sealed class TabService(IBrowserEngineFactory factory)
{
    public const int MaxClosedTabs = 10;

    private readonly List<BrowserTab> _tabs = [];
    private readonly List<Uri> _closed = [];
    private readonly object _gate = new();

    public IReadOnlyList<BrowserTab> Tabs => _tabs;

    public BrowserTab? Active { get; private set; }

    public bool CanReopenClosed => _closed.Count > 0;

    /// <summary>Raised after the list of tabs or the state of any tab changes.</summary>
    public event EventHandler? TabsChanged;

    /// <summary>Raised after <see cref="Active"/> changes (possibly to null).</summary>
    public event EventHandler? ActiveChanged;

    /// <summary>Opens a new tab in a new container and makes it the active one.</summary>
    public BrowserTab Open()
    {
        if (factory.IsolationUnavailableReason is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        var containerId = "tab-" + Guid.NewGuid().ToString("N");
        var tab = new BrowserTab(factory.Create(containerId), containerId);
        tab.Engine.StateChanged += (_, _) => TabsChanged?.Invoke(this, EventArgs.Empty);
        lock (_gate)
        {
            _tabs.Add(tab);
        }

        SetActive(tab);
        TabsChanged?.Invoke(this, EventArgs.Empty);
        return tab;
    }

    public void Activate(BrowserTab tab)
    {
        if (_tabs.Contains(tab) && !ReferenceEquals(Active, tab))
        {
            SetActive(tab);
        }
    }

    /// <summary>Closes a tab and destroys its container. The neighbour tab becomes active.</summary>
    public async Task CloseAsync(BrowserTab tab)
    {
        var index = _tabs.IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        if (tab.Uri is { } uri)
        {
            _closed.Add(uri);
            if (_closed.Count > MaxClosedTabs)
            {
                _closed.RemoveAt(0);
            }
        }

        lock (_gate)
        {
            _tabs.RemoveAt(index);
        }

        if (ReferenceEquals(Active, tab))
        {
            SetActive(_tabs.Count == 0 ? null : _tabs[Math.Min(index, _tabs.Count - 1)]);
        }

        TabsChanged?.Invoke(this, EventArgs.Empty);
        await tab.Engine.DisposeAsync();
    }

    /// <summary>Takes the most recently closed address (RF-PES-04), or null if there is none.</summary>
    public Uri? TakeLastClosed()
    {
        if (_closed.Count == 0)
        {
            return null;
        }

        var uri = _closed[^1];
        _closed.RemoveAt(_closed.Count - 1);
        return uri;
    }

    /// <summary>Closes every tab and forgets the closed ones (RF-PES-03, RF-ESC-07).</summary>
    public async Task CloseAllAsync()
    {
        var tabs = Snapshot();
        lock (_gate)
        {
            _tabs.Clear();
        }

        _closed.Clear();
        SetActive(null);
        TabsChanged?.Invoke(this, EventArgs.Empty);
        foreach (var tab in tabs)
        {
            await tab.Engine.DisposeAsync();
        }
    }

    /// <summary>A copy of the open tabs; safe from any thread (the Shield blocks from its own).</summary>
    public IReadOnlyList<BrowserTab> Snapshot()
    {
        lock (_gate)
        {
            return _tabs.ToArray();
        }
    }

    private void SetActive(BrowserTab? tab)
    {
        Active = tab;
        ActiveChanged?.Invoke(this, EventArgs.Empty);
    }
}
