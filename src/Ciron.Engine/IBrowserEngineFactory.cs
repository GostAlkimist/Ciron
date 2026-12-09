namespace Ciron.Engine;

/// <summary>
/// Creates one engine per tab, each inside its own isolated container of cookies, cache and
/// storage (RF-PES-02). Implemented by the platform project.
/// </summary>
public interface IBrowserEngineFactory
{
    /// <summary>
    /// Null when tabs can be isolated; otherwise a user-facing reason why this device cannot
    /// (the browser then refuses to open tabs instead of sharing data between them).
    /// </summary>
    string? IsolationUnavailableReason { get; }

    /// <summary>Creates an engine whose data lives only in the container <paramref name="containerId"/>.</summary>
    IBrowserEngine Create(string containerId);

    /// <summary>Deletes every container and all web data left by earlier sessions (RF-PES-03, PV-09).</summary>
    Task DeleteAllDataAsync(CancellationToken cancellationToken = default);
}
