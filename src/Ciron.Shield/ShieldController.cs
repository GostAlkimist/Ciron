using System.Diagnostics;
using Ciron.Engine;
using Ciron.Shield.Network;
using Ciron.Shield.Resources;

namespace Ciron.Shield;

/// <summary>
/// Drives the Shield: starts the protected network, gates every engine request on
/// <see cref="ShieldStatus.Active"/> and goes to <see cref="ShieldStatus.Blocked"/> on any failure.
/// It never falls back to a direct connection (RF-ESC-01, RF-ESC-03, RNF-FIA-03).
/// The states and their transitions live in <see cref="ShieldStateMachine"/>.
/// </summary>
public sealed class ShieldController
{
    private readonly IShieldNetwork _network;
    private readonly ShieldStateMachine _machine = new();

    public ShieldController(IShieldNetwork network)
    {
        ArgumentNullException.ThrowIfNull(network);

        _network = network;
        _network.Failed += (_, reason) => Block(reason);
        _machine.Subscribe(new Relay(this));
    }

    public ShieldController(IShieldNetwork network, IBrowserEngine engine)
        : this(network)
    {
        Protect(engine);
    }

    /// <summary>
    /// Puts an engine behind the Shield: nothing leaves it unless the Shield is Active (RF-ESC-01).
    /// Every engine (one per tab) must be protected before its first navigation.
    /// </summary>
    public void Protect(IBrowserEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        engine.RequestStarting += OnRequestStarting;
    }

    /// <summary>Stops gating an engine that is being destroyed.</summary>
    public void Release(IBrowserEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        engine.RequestStarting -= OnRequestStarting;
    }

    private void OnRequestStarting(object? sender, RequestStartingEventArgs e)
    {
        // Fail closed (RNF-FIA-03).
        if (!_machine.AllowsNavigation)
        {
            e.Block = true;
        }
    }

    public ShieldStatus Status => _machine.Current.Status;

    /// <summary>User-facing reason of the current block, if any.</summary>
    public string? BlockReason => _machine.Current.Reason;

    /// <summary>The state as an observable, for the UI indicator. Replays the current state on subscribe.</summary>
    public IObservable<ShieldState> States => _machine;

    /// <summary>Time from <see cref="StartAsync"/> to Active (RNF-REN-02).</summary>
    public TimeSpan? TimeToActive { get; private set; }

    public string NetworkName => _network.DisplayName;

    /// <summary>Raised on any thread after every status change. Handlers must not block.</summary>
    public event EventHandler? StatusChanged;

    /// <summary>
    /// Connects the protected network, or reconnects it after a block. Returns true when the
    /// Shield is Active. While another start is in progress it returns false at once.
    /// </summary>
    public Task<bool> StartAsync(CancellationToken cancellationToken = default)
        => ConnectAsync(restart: false, cancellationToken);

    /// <summary>
    /// Connects again even when Active, to apply a network that was reconfigured. Nothing leaves
    /// while it connects, and a failure ends Blocked: the previous network is never kept as fallback.
    /// </summary>
    public Task<bool> RestartAsync(CancellationToken cancellationToken = default)
        => ConnectAsync(restart: true, cancellationToken);

    private async Task<bool> ConnectAsync(bool restart, CancellationToken cancellationToken)
    {
        if (!(restart ? _machine.TryRestart() : _machine.TryBeginConnecting()))
        {
            return _machine.AllowsNavigation;
        }

        TimeToActive = null;
        var clock = Stopwatch.StartNew();

        try
        {
            await _network.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ShieldNetworkException ex)
        {
            Block(ex.Message);
            return false;
        }
        catch (OperationCanceledException)
        {
            Block(ShieldStrings.Block_Cancelled);
            return false;
        }
        catch (Exception)
        {
            // Unknown errors also mean "do not navigate" (RNF-FIA-03). No details: they may hold addresses.
            Block(ShieldStrings.Block_Unexpected);
            return false;
        }

        // False when the tunnel failed while it was being applied: the block stays.
        TimeToActive = clock.Elapsed;
        return _machine.TryActivate();
    }

    private void Block(string reason)
        => _machine.Block(string.IsNullOrEmpty(reason) ? ShieldStrings.Block_Unexpected : reason);

    private sealed class Relay(ShieldController owner) : IObserver<ShieldState>
    {
        private bool _first = true;

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(ShieldState value)
        {
            if (_first)
            {
                _first = false; // The replay of the initial state is not a change.
                return;
            }

            owner.StatusChanged?.Invoke(owner, EventArgs.Empty);
        }
    }
}
