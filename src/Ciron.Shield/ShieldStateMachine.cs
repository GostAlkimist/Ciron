namespace Ciron.Shield;

/// <summary>A state of the Shield and, when Blocked, the user-facing reason.</summary>
public readonly record struct ShieldState(ShieldStatus Status, string? Reason = null);

/// <summary>
/// The states of the Escudo Espejo and the only transitions allowed between them
/// (RF-ESC-01, RF-ESC-03, RNF-FIA-03):
///
///   Inactive | Blocked -> Connecting   (start or retry)
///   Active             -> Connecting   (restart, e.g. the user changes the network level)
///   Connecting         -> Active       (the protected network is ready)
///   any state          -> Blocked      (any failure; the safe state is "do not navigate")
///
/// There is no transition into Active other than from Connecting, so a failure reported while
/// connecting can never be overwritten by a late "ready". Thread-safe. Observers are notified in
/// order, inside the lock: they must be quick and must not block.
/// </summary>
public sealed class ShieldStateMachine : IObservable<ShieldState>
{
    private readonly object _gate = new();
    private readonly List<IObserver<ShieldState>> _observers = [];
    private ShieldState _current = new(ShieldStatus.Inactive);

    public ShieldState Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <summary>True only in <see cref="ShieldStatus.Active"/>: the single condition to navigate.</summary>
    public bool AllowsNavigation => Current.Status == ShieldStatus.Active;

    /// <summary>Inactive or Blocked -> Connecting. False (and no change) from any other state.</summary>
    public bool TryBeginConnecting()
        => TryMove(s => s is ShieldStatus.Inactive or ShieldStatus.Blocked, new ShieldState(ShieldStatus.Connecting));

    /// <summary>
    /// Any state but Connecting -> Connecting: also leaves Active, to apply another network.
    /// Navigation stays closed until the new network is ready.
    /// </summary>
    public bool TryRestart()
        => TryMove(s => s is not ShieldStatus.Connecting, new ShieldState(ShieldStatus.Connecting));

    /// <summary>Connecting -> Active. False (and no change) from any other state.</summary>
    public bool TryActivate()
        => TryMove(s => s is ShieldStatus.Connecting, new ShieldState(ShieldStatus.Active));

    /// <summary>Any state -> Blocked with a reason. Always succeeds: failing closed has no precondition.</summary>
    public void Block(string reason)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);
        TryMove(_ => true, new ShieldState(ShieldStatus.Blocked, reason));
    }

    /// <summary>Subscribes to state changes. The current state is delivered immediately.</summary>
    public IDisposable Subscribe(IObserver<ShieldState> observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        lock (_gate)
        {
            _observers.Add(observer);
            observer.OnNext(_current);
        }

        return new Subscription(this, observer);
    }

    private bool TryMove(Func<ShieldStatus, bool> allowedFrom, ShieldState next)
    {
        lock (_gate)
        {
            if (!allowedFrom(_current.Status))
            {
                return false;
            }

            _current = next;
            foreach (var observer in _observers.ToArray())
            {
                observer.OnNext(next);
            }

            return true;
        }
    }

    private sealed class Subscription(ShieldStateMachine owner, IObserver<ShieldState> observer) : IDisposable
    {
        public void Dispose()
        {
            lock (owner._gate)
            {
                owner._observers.Remove(observer);
            }
        }
    }
}
