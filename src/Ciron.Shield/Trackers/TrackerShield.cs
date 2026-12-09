using System.Reflection;
using System.Runtime.CompilerServices;
using Ciron.Engine;

namespace Ciron.Shield.Trackers;

/// <summary>
/// Layer 5 of the Escudo Espejo: blocks requests to tracker domains (RF-ESC-15) and counts them
/// per tab for the Shield panel (RF-ESC-18). It never blocks the page the user asked for, nor a
/// tracker company's own site talking to itself; only third-party requests. No host is logged.
/// </summary>
public sealed class TrackerShield
{
    private readonly ConditionalWeakTable<IBrowserEngine, Counter> _counters = [];
    private volatile TrackerList _list;

    public TrackerShield(TrackerList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        _list = list;
    }

    /// <summary>The list in use. Replaced as a whole after a verified update (RF-ESC-17).</summary>
    public TrackerList List
    {
        get => _list;
        set => _list = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>When false nothing is blocked (per-user choice in a later prompt); default true.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Says whether the user relaxed protection for the site of a page host (RF-ESC-19). Pages of
    /// such a site load their trackers; every other site keeps full blocking.
    /// </summary>
    public Func<string?, bool>? IsSiteRelaxed { get; set; }

    /// <summary>Raised (on the engine's thread) after a request was blocked in that engine.</summary>
    public event EventHandler<IBrowserEngine>? Blocked;

    /// <summary>The list shipped inside the app.</summary>
    public static TrackerList LoadBuiltInList()
    {
        const string name = "Ciron.Shield.Trackers.lists.ciron-base.txt";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new FileNotFoundException($"Embedded resource '{name}' not found.");
        using var reader = new StreamReader(stream);
        return TrackerList.Parse(reader.ReadToEnd());
    }

    public void Protect(IBrowserEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _counters.GetOrCreateValue(engine);
        engine.RequestStarting += OnRequestStarting;
    }

    /// <summary>Trackers blocked in the page this engine is showing.</summary>
    public int BlockedCount(IBrowserEngine engine)
        => _counters.TryGetValue(engine, out var counter) ? Volatile.Read(ref counter.Value) : 0;

    /// <summary>
    /// True when a request to <paramref name="requestHost"/> made by a page of
    /// <paramref name="pageHost"/> must be blocked.
    /// </summary>
    public bool ShouldBlock(string? requestHost, string? pageHost)
    {
        if (!Enabled || _list.Match(requestHost) is not { } listed || IsSiteRelaxed?.Invoke(pageHost) == true)
        {
            return false;
        }

        // First party: the page itself belongs to the listed domain.
        return !(pageHost is not null
                 && (pageHost.Equals(listed, StringComparison.OrdinalIgnoreCase)
                     || pageHost.EndsWith("." + listed, StringComparison.OrdinalIgnoreCase)));
    }

    private void OnRequestStarting(object? sender, RequestStartingEventArgs e)
    {
        if (sender is not IBrowserEngine engine)
        {
            return;
        }

        if (e.IsMainFrame)
        {
            // A new page starts: its count starts at zero. The page itself is never blocked here.
            if (_counters.TryGetValue(engine, out var reset))
            {
                Volatile.Write(ref reset.Value, 0);
            }

            return;
        }

        if (e.Block || !ShouldBlock(e.Uri.IdnHost, engine.CurrentUri?.IdnHost))
        {
            return;
        }

        e.Block = true;
        Interlocked.Increment(ref _counters.GetOrCreateValue(engine).Value);
        Blocked?.Invoke(this, engine);
    }

    private sealed class Counter
    {
        public int Value;
    }
}
