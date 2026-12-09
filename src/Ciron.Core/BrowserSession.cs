using Ciron.Core.Navigation;
using Ciron.Engine;
using Ciron.Shield;

namespace Ciron.Core;

/// <summary>
/// One browsing session over <see cref="IBrowserEngine"/>, gated by the Shield: it never starts a
/// navigation unless the Shield is Active (RF-ESC-01, RF-ESC-03). Fase 0 version with a single tab;
/// P1.1 adds tabs and containers.
/// </summary>
public sealed class BrowserSession
{
    private readonly IBrowserEngine _engine;

    public BrowserSession(IBrowserEngine engine, ShieldController shield)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(shield);

        _engine = engine;
        Shield = shield;

        _engine.NavigationCompleted += (_, e) => NavigationCompleted?.Invoke(this, e);
        _engine.ConsoleMessage += (_, e) =>
        {
            if (e.Message == DiagnosticScripts.ProbeMarker)
            {
                ProbeReceived?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    public ShieldController Shield { get; }

    /// <summary>Raised when the document-start probe ran in a top-level page (P0.2).</summary>
    public event EventHandler? ProbeReceived;

    public event EventHandler<NavigationCompletedEventArgs>? NavigationCompleted;

    /// <summary>
    /// Registers the probe (after the Shield's own scripts), connects the Shield and, only if it is
    /// Active, opens <paramref name="home"/>. Returns false when the Shield is not Active.
    /// </summary>
    public async Task<bool> StartAsync(Uri home, CancellationToken cancellationToken = default)
    {
        try
        {
            _engine.AddDocumentStartScript(DiagnosticScripts.DocumentStartProbe);
        }
        catch (NotSupportedException)
        {
            // The engine cannot inject at document start: the Shield is already unable to become
            // Active (no uniform profile), so it reports the reason itself. Never navigate.
            await Shield.StartAsync(cancellationToken);
            return false;
        }

        if (!await Shield.StartAsync(cancellationToken))
        {
            return false;
        }

        await _engine.InitializeAsync(cancellationToken);

        // Nothing of a previous session survives, even after a forced close (PV-09, RF-PES-02).
        await _engine.ClearAllDataAsync(cancellationToken);
        return await NavigateAsync(home, cancellationToken);
    }

    /// <summary>Navigates to what the user typed. False if the address is invalid or the Shield is not Active.</summary>
    public Task<bool> NavigateAsync(string address, CancellationToken cancellationToken = default)
        => AddressInput.TryParse(address, out var uri)
            ? NavigateAsync(uri, cancellationToken)
            : Task.FromResult(false);

    private async Task<bool> NavigateAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (Shield.Status != ShieldStatus.Active)
        {
            return false;
        }

        await _engine.NavigateAsync(uri, cancellationToken);
        return true;
    }
}
