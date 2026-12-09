using System.Diagnostics;
using Ciron.Engine;
using Ciron.Shield.Network;

namespace Ciron.Shield;

/// <summary>
/// Fase 0 controller of the Shield: starts the protected network, gates every engine request on
/// <see cref="ShieldStatus.Active"/> and goes to <see cref="ShieldStatus.Blocked"/> on any failure.
/// It never falls back to a direct connection (RF-ESC-01, RF-ESC-03, RNF-FIA-03).
/// P1.2 grows this into the full ShieldStateMachine.
/// </summary>
public sealed class ShieldController
{
    private readonly IShieldNetwork _network;
    private readonly object _gate = new();
    private volatile ShieldStatus _status = ShieldStatus.Inactive;

    public ShieldController(IShieldNetwork network, IBrowserEngine engine)
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(engine);

        _network = network;
        _network.Failed += (_, reason) => Block(reason);

        // Fail closed: nothing leaves the engine unless the Shield is Active (RF-ESC-01).
        engine.RequestStarting += (_, e) =>
        {
            if (_status != ShieldStatus.Active)
            {
                e.Block = true;
            }
        };
    }

    public ShieldStatus Status => _status;

    /// <summary>User-facing reason of the last block, if any.</summary>
    public string? BlockReason { get; private set; }

    /// <summary>Time from <see cref="StartAsync"/> to Active (RNF-REN-02).</summary>
    public TimeSpan? TimeToActive { get; private set; }

    public string NetworkName => _network.DisplayName;

    /// <summary>Raised on any thread after every status change.</summary>
    public event EventHandler? StatusChanged;

    /// <summary>Connects the protected network. Returns true when the Shield is Active.</summary>
    public async Task<bool> StartAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_status is ShieldStatus.Connecting or ShieldStatus.Active)
            {
                return _status == ShieldStatus.Active;
            }

            BlockReason = null;
            TimeToActive = null;
            _status = ShieldStatus.Connecting;
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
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
            Block("La conexión protegida se canceló.");
            return false;
        }
        catch (Exception)
        {
            // Unknown errors also mean "do not navigate" (RNF-FIA-03). No details: they may hold addresses.
            Block("La conexión protegida falló por un error inesperado.");
            return false;
        }

        lock (_gate)
        {
            if (_status != ShieldStatus.Connecting)
            {
                return false; // The tunnel failed while it was being applied.
            }

            TimeToActive = clock.Elapsed;
            _status = ShieldStatus.Active;
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void Block(string reason)
    {
        lock (_gate)
        {
            BlockReason = reason;
            _status = ShieldStatus.Blocked;
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}
