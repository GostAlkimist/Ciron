namespace Ciron.Shield.Tests;

/// <summary>
/// Every transition of the Shield (RF-ESC-01, RF-ESC-03, RNF-FIA-03): the only way into Active is
/// from Connecting, and any failure ends in Blocked.
/// </summary>
public class ShieldStateMachineTests
{
    private static ShieldStateMachine In(ShieldStatus status)
    {
        var machine = new ShieldStateMachine();
        switch (status)
        {
            case ShieldStatus.Connecting:
                machine.TryBeginConnecting();
                break;
            case ShieldStatus.Active:
                machine.TryBeginConnecting();
                machine.TryActivate();
                break;
            case ShieldStatus.Blocked:
                machine.Block("motivo");
                break;
        }

        Assert.Equal(status, machine.Current.Status);
        return machine;
    }

    [Fact]
    public void NewMachine_IsInactiveAndDoesNotAllowNavigation()
    {
        var machine = new ShieldStateMachine();

        Assert.Equal(new ShieldState(ShieldStatus.Inactive), machine.Current);
        Assert.False(machine.AllowsNavigation);
    }

    [Theory]
    [InlineData(ShieldStatus.Inactive, true)]
    [InlineData(ShieldStatus.Blocked, true)]
    [InlineData(ShieldStatus.Connecting, false)]
    [InlineData(ShieldStatus.Active, false)]
    public void TryBeginConnecting_OnlyFromInactiveOrBlocked(ShieldStatus from, bool allowed)
    {
        var machine = In(from);

        Assert.Equal(allowed, machine.TryBeginConnecting());
        Assert.Equal(allowed ? ShieldStatus.Connecting : from, machine.Current.Status);
    }

    [Theory]
    [InlineData(ShieldStatus.Inactive, true)]
    [InlineData(ShieldStatus.Blocked, true)]
    [InlineData(ShieldStatus.Active, true)]
    [InlineData(ShieldStatus.Connecting, false)]
    public void TryRestart_FromAnyStateButConnecting_ClosesNavigation(ShieldStatus from, bool allowed)
    {
        var machine = In(from);

        Assert.Equal(allowed, machine.TryRestart());
        Assert.Equal(ShieldStatus.Connecting, machine.Current.Status);
        Assert.False(machine.AllowsNavigation);
    }

    [Theory]
    [InlineData(ShieldStatus.Connecting, true)]
    [InlineData(ShieldStatus.Inactive, false)]
    [InlineData(ShieldStatus.Blocked, false)]
    [InlineData(ShieldStatus.Active, false)]
    public void TryActivate_OnlyFromConnecting(ShieldStatus from, bool allowed)
    {
        var machine = In(from);

        Assert.Equal(allowed, machine.TryActivate());
        Assert.Equal(allowed ? ShieldStatus.Active : from, machine.Current.Status);
    }

    [Theory]
    [InlineData(ShieldStatus.Inactive)]
    [InlineData(ShieldStatus.Connecting)]
    [InlineData(ShieldStatus.Active)]
    [InlineData(ShieldStatus.Blocked)]
    public void Block_FromAnyState_EndsBlockedWithReason(ShieldStatus from)
    {
        var machine = In(from);

        machine.Block("Tor se detuvo.");

        Assert.Equal(new ShieldState(ShieldStatus.Blocked, "Tor se detuvo."), machine.Current);
        Assert.False(machine.AllowsNavigation);
    }

    [Fact]
    public void AllowsNavigation_OnlyInActive()
    {
        Assert.False(In(ShieldStatus.Inactive).AllowsNavigation);
        Assert.False(In(ShieldStatus.Connecting).AllowsNavigation);
        Assert.False(In(ShieldStatus.Blocked).AllowsNavigation);
        Assert.True(In(ShieldStatus.Active).AllowsNavigation);
    }

    [Fact]
    public void FailureWhileConnecting_CannotBeOverwrittenByLateReady()
    {
        var machine = In(ShieldStatus.Connecting);

        machine.Block("falló");

        Assert.False(machine.TryActivate());
        Assert.Equal(ShieldStatus.Blocked, machine.Current.Status);
    }

    [Fact]
    public void LeavingBlocked_ClearsTheReason()
    {
        var machine = In(ShieldStatus.Blocked);

        machine.TryBeginConnecting();

        Assert.Null(machine.Current.Reason);
    }

    [Fact]
    public void Subscribe_ReplaysCurrentStateThenEveryChangeInOrder()
    {
        var machine = new ShieldStateMachine();
        var seen = new List<ShieldStatus>();

        using (machine.Subscribe(new Recorder(seen)))
        {
            machine.TryBeginConnecting();
            machine.TryActivate();
            machine.TryActivate(); // Refused: not notified.
            machine.Block("x");
        }

        machine.TryBeginConnecting(); // After unsubscribing: not seen.

        Assert.Equal(
            [ShieldStatus.Inactive, ShieldStatus.Connecting, ShieldStatus.Active, ShieldStatus.Blocked],
            seen);
    }

    [Fact]
    public async Task ConcurrentFailuresAndReady_NeverEndActive()
    {
        for (var i = 0; i < 200; i++)
        {
            var machine = In(ShieldStatus.Connecting);

            await Task.WhenAll(
                Task.Run(() => machine.Block("falló"), TestContext.Current.CancellationToken),
                Task.Run(() => machine.TryActivate(), TestContext.Current.CancellationToken));

            Assert.Equal(ShieldStatus.Blocked, machine.Current.Status);
        }
    }

    private sealed class Recorder(List<ShieldStatus> seen) : IObserver<ShieldState>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(ShieldState value) => seen.Add(value.Status);
    }
}
