namespace Ciron.Shield.Network;

/// <summary>
/// The protected network of the Shield (Tor through Arti, own proxy, DoH). A platform implementation
/// starts the tunnel AND applies it to the web engine; it only returns once both are done.
/// It must never fall back to a direct connection (RF-ESC-03).
/// </summary>
public interface IShieldNetwork
{
    /// <summary>Short, user-facing name of the network, e.g. "Tor (Arti)".</summary>
    string DisplayName { get; }

    /// <summary>
    /// Starts the tunnel and routes the engine through it.
    /// Throws <see cref="ShieldNetworkException"/> with a user-facing reason on any failure.
    /// </summary>
    Task StartAsync(CancellationToken cancellationToken);

    /// <summary>Stops the tunnel, if any. The engine keeps pointing at it, so loads fail closed.</summary>
    Task StopAsync();

    /// <summary>Raised (on any thread) when a started tunnel stops working. The argument is a user-facing reason.</summary>
    event EventHandler<string>? Failed;
}

/// <summary>A failure of the protected network, with a reason in plain language for the UI.</summary>
public sealed class ShieldNetworkException : Exception
{
    public ShieldNetworkException(string userMessage)
        : base(userMessage)
    {
    }

    public ShieldNetworkException(string userMessage, Exception innerException)
        : base(userMessage, innerException)
    {
    }
}
