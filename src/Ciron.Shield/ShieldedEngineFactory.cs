using Ciron.Engine;
using Ciron.Shield.Fingerprint;
using Ciron.Shield.Trackers;

namespace Ciron.Shield;

/// <summary>
/// Wraps the platform factory so that every engine (one per tab) is born behind the Shield:
/// gated until Active (RF-ESC-01) and with the uniform profile as its FIRST document-start script
/// (RF-ESC-08, CLAUDE.md rule 5) and with tracker blocking (RF-ESC-15). All tabs of a session
/// share the same noise seed.
/// </summary>
public sealed class ShieldedEngineFactory(
    IBrowserEngineFactory inner,
    ShieldController shield,
    FingerprintShield fingerprint,
    TrackerShield? trackers = null) : IBrowserEngineFactory
{
    public string? IsolationUnavailableReason => inner.IsolationUnavailableReason;

    public IBrowserEngine Create(string containerId)
    {
        var engine = inner.Create(containerId);
        shield.Protect(engine);
        fingerprint.Apply(engine);
        trackers?.Protect(engine);
        return engine;
    }

    public Task DeleteAllDataAsync(CancellationToken cancellationToken = default)
        => inner.DeleteAllDataAsync(cancellationToken);
}
