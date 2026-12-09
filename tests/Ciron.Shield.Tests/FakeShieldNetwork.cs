using Ciron.Shield.Network;

namespace Ciron.Shield.Tests;

/// <summary>Protected network whose start result the test controls.</summary>
internal sealed class FakeShieldNetwork : IShieldNetwork
{
    private readonly TaskCompletionSource _start = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string DisplayName => "Prueba";

    public event EventHandler<string>? Failed;

    public Task StartAsync(CancellationToken cancellationToken) => _start.Task.WaitAsync(cancellationToken);

    public void CompleteStart() => _start.SetResult();

    public void FailStart(Exception ex) => _start.SetException(ex);

    public void FailLater(string reason) => Failed?.Invoke(this, reason);
}
