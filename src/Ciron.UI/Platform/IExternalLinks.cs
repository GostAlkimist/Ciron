namespace Ciron.UI.Platform;

/// <summary>
/// Links handed to Ciron by other apps (RF-QR-05). Off by default; while on, every link received
/// goes through the detector before anything is requested.
/// </summary>
public interface IExternalLinks
{
    bool IsEnabled { get; set; }

    /// <summary>Raised (on any thread) when another app hands a link over.</summary>
    event EventHandler? LinkReceived;

    /// <summary>The link waiting to be analyzed, if any. Reading it removes it.</summary>
    string? TakePending();
}
