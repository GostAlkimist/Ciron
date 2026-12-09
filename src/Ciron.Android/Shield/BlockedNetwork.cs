using Ciron.Shield.Network;

namespace Ciron.Android.Shield;

/// <summary>A protected network that can never start: keeps the Shield Blocked with a reason (RNF-FIA-03).</summary>
internal sealed class BlockedNetwork(string reason) : IShieldNetwork
{
    public string DisplayName => "Tor (Arti)";

    public event EventHandler<string>? Failed
    {
        add { }
        remove { }
    }

    public Task StopAsync() => Task.CompletedTask;

    public Task StartAsync(CancellationToken cancellationToken)
        => Task.FromException(new ShieldNetworkException(reason));
}
